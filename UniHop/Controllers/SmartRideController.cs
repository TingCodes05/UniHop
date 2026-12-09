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
        var allowed=User.IsInRole("Admin") || Uid==id || await (
            from b in db.Bookings join r in db.RideOffers on b.RideOfferId equals r.Id
            where b.Status!="Cancelled" && ((b.PassengerId==Uid && r.DriverId==id) || (r.DriverId==Uid && b.PassengerId==id))
            select b.Id).AnyAsync();
        if(!allowed && (User.IsInRole("Passenger") || User.IsInRole("Driver")))
            allowed=await db.PassengerRideRequests.AnyAsync(r=>r.Status=="Accepted" && r.BookingId!=null &&
                ((r.PassengerId==Uid && r.AcceptedDriverId==id) || (r.AcceptedDriverId==Uid && r.PassengerId==id)));
        if(!allowed)return Forbid();
        return await ProfilePhoto(id);
    }
    [Authorize(Roles="Driver,Passenger")][HttpGet]
    public async Task<IActionResult> PeerPhoto(int id)
    {
        var ride=await db.PassengerRideRequests.AsNoTracking().FirstOrDefaultAsync(r=>r.Id==id && r.Status=="Accepted" && r.BookingId!=null);
        if(ride==null || !ride.AcceptedDriverId.HasValue)return NotFound();
        if(User.IsInRole("Passenger") && ride.PassengerId==Uid)return await ProfilePhoto(ride.AcceptedDriverId.Value);
        if(User.IsInRole("Driver") && ride.AcceptedDriverId==Uid)return await ProfilePhoto(ride.PassengerId);
        return Forbid();
    }
    private async Task<IActionResult> ProfilePhoto(int id)
    {
        var doc=await db.DriverDocuments.AsNoTracking().SingleOrDefaultAsync(d=>d.DriverId==id && d.Kind=="ProfilePicture");
        if(doc==null || doc.ContentType is not ("image/jpeg" or "image/png" or "image/webp") || !store.TryGetFile(doc.StorageKey,out var path)) return File(System.Text.Encoding.UTF8.GetBytes("<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 80 80'><rect width='80' height='80' rx='40' fill='#eedce8'/><circle cx='40' cy='29' r='13' fill='#a65a85'/><path d='M14 70c0-29 52-29 52 0' fill='#a65a85'/></svg>"),"image/svg+xml");
        Response.Headers["X-Content-Type-Options"]="nosniff";
        Response.Headers["Cache-Control"]="private, no-store, max-age=0";
        return PhysicalFile(path,doc.ContentType);
    }
    [Authorize(Roles="Driver,Passenger")][HttpGet]
    public async Task<IActionResult> Summary(int id)
    {
        var trip=await (from b in db.Bookings.AsNoTracking() join r in db.RideOffers on b.RideOfferId equals r.Id join u in db.Users on r.DriverId equals u.Id join passenger in db.Users on b.PassengerId equals passenger.Id join v in db.Vehicles on r.VehicleId equals v.Id where b.Id==id && (User.IsInRole("Driver")?r.DriverId==Uid:b.PassengerId==Uid) select new {b.Id,b.Status,b.TotalFare,b.PassengerId,b.BoardedUtc,b.CompletedUtc,r.DriverId,driver=u.FullName,passenger=passenger.FullName,car=v.Make+" "+v.Model,plate=v.PlateNumber,colour=v.Colour,pickup=b.PickupPoint==""?r.Origin:b.PickupPoint,r.Destination}).SingleOrDefaultAsync();
        if(trip==null)return NotFound();
        var payment=await db.Payments.AsNoTracking().Where(p=>p.BookingId==id && p.Status!="Void").OrderByDescending(p=>p.Status=="Paid").ThenByDescending(p=>p.Id).FirstOrDefaultAsync();
        var ratings=await (from review in db.Reviews join b in db.Bookings on review.BookingId equals b.Id join r in db.RideOffers on b.RideOfferId equals r.Id where r.DriverId==trip.DriverId && review.ReviewerId==b.PassengerId && !review.IsHidden && b.Status=="Completed" && db.Payments.Any(p=>p.BookingId==b.Id&&p.Status=="Paid") select review.Rating).ToListAsync();
        var arrived=await db.RideAlerts.AnyAsync(a=>a.RideRequestId==-id && a.Kind=="Arrived" && a.RecipientId==trip.PassengerId);
        bool driver=User.IsInRole("Driver"), paid=payment?.Status=="Paid";
        var route=await db.PassengerRideRequests.AsNoTracking().Where(q=>q.BookingId==id).Select(q=>new {q.DistanceMetres,q.EstimatedDurationSeconds}).FirstOrDefaultAsync();
        var actualMinutes=trip.BoardedUtc.HasValue && trip.CompletedUtc.HasValue && trip.CompletedUtc>=trip.BoardedUtc?(int?)Math.Ceiling((trip.CompletedUtc.Value-trip.BoardedUtc.Value).TotalMinutes):null;
        var rewardPoints = !driver && paid ? (await db.PointsLedger.AsNoTracking().Where(p=>p.BookingId==id && p.UserId==Uid && p.Reason=="Completed trip").Select(p=>p.Delta).ToListAsync()).Sum() : 0;
        return Json(new {trip,route,actualMinutes,rewardPoints,arrived,online=SmartRideAlerts.IsOnline(trip.DriverId),passengerOnline=SmartRideAlerts.IsOnline(trip.PassengerId),rating=ratings.Count==0?(double?)null:ratings.Average(),ratingCount=ratings.Count,paymentStatus=payment?.Status??"Unpaid",paymentMethod=payment?.Method,paymentId=paid?payment?.Id:null,commission=driver&&paid?CommissionCalculator.Commission(payment!.Amount):(decimal?)null,net=driver&&paid?CommissionCalculator.DriverShare(payment!.Amount):(decimal?)null,walletCredited=driver&&paid&&payment!.Method=="UniHop QR"});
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
