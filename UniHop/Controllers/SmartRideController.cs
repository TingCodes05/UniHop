using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using UniHop.Data;
using UniHop.Services;
namespace UniHop.Controllers;
[Authorize]
[ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
public sealed class SmartRideController(UniHopDb db,DriverDocumentStore store,RideAlertDelivery delivery):Controller
{
    private int Uid=>int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    [HttpGet]
    public async Task<IActionResult> Photo(int id)
    {
        var allowed=User.IsInRole("Admin") || Uid==id || (User.IsInRole("Passenger") && await (from b in db.Bookings join r in db.RideOffers on b.RideOfferId equals r.Id where b.PassengerId==Uid && r.DriverId==id && b.Status!="Cancelled" select b.Id).AnyAsync());
        if(!allowed)return Forbid();
        var doc=await db.DriverDocuments.AsNoTracking().SingleOrDefaultAsync(d=>d.DriverId==id && d.Kind=="ProfilePicture");
        if(doc==null || !store.TryGetFile(doc.StorageKey,out var path)) return File(System.Text.Encoding.UTF8.GetBytes("<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 80 80'><rect width='80' height='80' rx='40' fill='#eedce8'/><circle cx='40' cy='29' r='13' fill='#a65a85'/><path d='M14 70c0-29 52-29 52 0' fill='#a65a85'/></svg>"),"image/svg+xml");
        Response.Headers["X-Content-Type-Options"]="nosniff";
        return PhysicalFile(path,doc.ContentType);
    }
    [Authorize(Roles="Driver,Passenger")][HttpGet]
    public async Task<IActionResult> Summary(int id)
    {
        var trip=await (from b in db.Bookings.AsNoTracking() join r in db.RideOffers on b.RideOfferId equals r.Id join u in db.Users on r.DriverId equals u.Id join v in db.Vehicles on r.VehicleId equals v.Id where b.Id==id && (User.IsInRole("Driver")?r.DriverId==Uid:b.PassengerId==Uid) select new {b.Id,b.Status,b.TotalFare,b.PassengerId,r.DriverId,driver=u.FullName,car=v.Make+" "+v.Model,plate=v.PlateNumber,colour=v.Colour,pickup=b.PickupPoint==""?r.Origin:b.PickupPoint,r.Destination}).SingleOrDefaultAsync();
        if(trip==null)return NotFound();
        var payment=await db.Payments.AsNoTracking().Where(p=>p.BookingId==id && p.Status!="Void").OrderByDescending(p=>p.Status=="Paid").ThenByDescending(p=>p.Id).FirstOrDefaultAsync();
        var ratings=await (from review in db.Reviews join b in db.Bookings on review.BookingId equals b.Id join r in db.RideOffers on b.RideOfferId equals r.Id where r.DriverId==trip.DriverId && review.ReviewerId==b.PassengerId select review.Rating).ToListAsync();
        var arrived=await db.RideAlerts.AnyAsync(a=>a.RideRequestId==-id && a.Kind=="Arrived" && a.RecipientId==trip.PassengerId);
        bool driver=User.IsInRole("Driver"), paid=payment?.Status=="Paid";
        return Json(new {trip,arrived,online=SmartRideAlerts.IsOnline(trip.DriverId),rating=ratings.Count==0?(double?)null:ratings.Average(),ratingCount=ratings.Count,paymentStatus=payment?.Status??"Unpaid",paymentMethod=payment?.Method,paymentId=paid?payment?.Id:null,commission=driver&&paid?CommissionCalculator.Commission(payment!.Amount):(decimal?)null,net=driver&&paid?CommissionCalculator.DriverShare(payment!.Amount):(decimal?)null,walletCredited=driver&&paid&&payment!.Method=="UniHop QR"});
    }
    [Authorize(Roles="Driver")][HttpPost][ValidateAntiForgeryToken]
    public async Task<IActionResult> Arrived(int id)
    {
        var booking=await (from b in db.Bookings join r in db.RideOffers on b.RideOfferId equals r.Id where b.Id==id && r.DriverId==Uid && b.Status=="Confirmed" select b).SingleOrDefaultAsync();
        if(booking==null)return Forbid();
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        if(!await db.RideAlerts.AnyAsync(a=>a.RideRequestId==-id && a.Kind=="Arrived" && a.RecipientId==booking.PassengerId)){
            db.RideAlerts.Add(RideAlertDelivery.New(booking.PassengerId,-id,"Arrived",User.Identity?.Name??"Driver","Your driver has marked arrival at the pickup point."));await db.SaveChangesAsync();
        }
        await tx.CommitAsync();await delivery.Changed(new[]{booking.PassengerId});TempData["Toast"]="Passenger notified of your arrival.";return Redirect("/ride-requests");
    }
}
