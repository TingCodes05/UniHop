using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using UniHop.Data;
using UniHop.Models;
using UniHop.Services;
namespace UniHop.Controllers;

[Authorize(Roles="Driver,Passenger")]
[Route("live-trip")]
[ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
public sealed class LiveTripController(UniHopDb db, ModuleService service, RideAlertDelivery delivery):Controller
{
    private int Uid=>int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    private bool Driver=>User.IsInRole("Driver");
    private Task<PhaseOneTripVm?> Find(int id)=> (from b in db.Bookings.AsNoTracking() join r in db.RideOffers on b.RideOfferId equals r.Id
        join peer in db.Users on (Driver?b.PassengerId:r.DriverId) equals peer.Id
        join v in db.Vehicles on r.VehicleId equals v.Id
        where b.Id==id && (Driver?r.DriverId==Uid:b.PassengerId==Uid)
        select new PhaseOneTripVm{Booking=b,Ride=r,Peer=peer,Vehicle=v}).SingleOrDefaultAsync();
    [HttpGet("{id:int}")]
    public async Task<IActionResult> Index(int id)
    {
        var trip=await Find(id); if(trip==null)return NotFound();
        trip.Request=await db.PassengerRideRequests.AsNoTracking().FirstOrDefaultAsync(q=>q.BookingId==id);
        ViewBag.Driver=Driver;
        ViewBag.Arrived=await db.RideAlerts.AnyAsync(a=>a.RideRequestId==-id && a.Kind=="Arrived" && a.RecipientId==trip.Booking.PassengerId);
        ViewBag.Payment=await db.Payments.AsNoTracking().Where(x=>x.BookingId==id && x.Status!="Void").OrderByDescending(x=>x.Status=="Paid").ThenByDescending(x=>x.Id).FirstOrDefaultAsync();
        return View(trip);
    }
    [Authorize(Roles="Driver")][HttpPost("{id:int}/advance")][ValidateAntiForgeryToken]
    public async Task<IActionResult> Advance(int id,string step)
    {
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        var trip=await Find(id);if(trip==null)return NotFound();
        if(trip.Ride.Status!="Scheduled")return RedirectToAction(nameof(Index),new{id});
        var b=trip.Booking;
        bool arrived=await db.RideAlerts.AnyAsync(a=>a.RideRequestId==-id && a.Kind=="Arrived" && a.RecipientId==b.PassengerId);
        if(step=="arrive" && b.Status=="Confirmed" && !arrived)
        {
            db.RideAlerts.Add(RideAlertDelivery.New(b.PassengerId,-id,"Arrived",User.Identity?.Name??"Driver","Your driver has arrived at the pickup point."));
            await db.SaveChangesAsync();await tx.CommitAsync();await delivery.Changed(new[]{b.PassengerId});
        }
        else if((step=="board" && b.Status=="Confirmed" && arrived) || (step=="complete" && b.Status=="Boarded"))
        {
            var result=step=="board"?await service.DriverBookingAction(id,Uid,"Driver","board"):await service.DriverCompleteDropoff(id,Uid,"Driver");
            if(result.ok){await tx.CommitAsync();await SmartRideAlerts.Booking(db,delivery,id,step=="board"?"Boarded":"TripCompleted",User.Identity?.Name??"Driver",result.message,step=="board"?"passenger":"both");}
            else TempData["Error"]=result.message;
        }
        else TempData["Error"]="This action is no longer available. Review the current trip status.";
        return RedirectToAction(nameof(Index),new{id});
    }
}
