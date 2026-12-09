using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using UniHop.Data;
using UniHop.Services;
namespace UniHop.Controllers;

[Authorize(Roles="Driver,Passenger")]
[Route("phase-six")]
[ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
public sealed class PhaseSixController(UniHopDb db):Controller
{
    private int Uid=>int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier),out var id)?id:0;
    [HttpGet("active-trip")]
    public async Task<IActionResult> ActiveTrip()
    {
        var now=RideTiming.Now;
        var driver=User.IsInRole("Driver");
        var trip=await (from b in db.Bookings.AsNoTracking() join r in db.RideOffers.AsNoTracking() on b.RideOfferId equals r.Id
          join u in db.Users.AsNoTracking() on (driver?b.PassengerId:r.DriverId) equals u.Id
          join v in db.Vehicles.AsNoTracking() on r.VehicleId equals v.Id
          where (driver?r.DriverId==Uid:b.PassengerId==Uid) && r.Status=="Scheduled" &&
             (b.Status=="Boarded" || (b.Status=="Confirmed" && (r.Departure>=now.AddHours(-2) && r.Departure<=now.AddHours(2) || db.PassengerRideRequests.Any(q=>q.BookingId==b.Id&&q.IsImmediate&&q.Status=="Accepted"))))
          orderby b.Status=="Boarded" descending,r.Departure,b.Id
          select new {id=b.Id,status=b.Status,peer=u.FullName,vehicle=v.Make+" "+v.Model,destination=r.Destination}).FirstOrDefaultAsync();
        return Json(new {trip});
    }
    [HttpGet("profile-stats")]
    public async Task<IActionResult> ProfileStats()
    {
        var driver=User.IsInRole("Driver");
        var trips=from b in db.Bookings.AsNoTracking() join r in db.RideOffers.AsNoTracking() on b.RideOfferId equals r.Id
                  where b.Status=="Completed"&&(driver?r.DriverId==Uid:b.PassengerId==Uid)
                  select b;
        var completed=await trips.CountAsync();
        var ratings=await (from b in trips join review in db.Reviews.AsNoTracking() on b.Id equals review.BookingId
                           where review.ReviewerId!=Uid && !review.IsHidden && db.Payments.Any(p=>p.BookingId==b.Id&&p.Status=="Paid") select review.Rating).ToListAsync();
        return Json(new {completed,rating=ratings.Count==0?(double?)null:Math.Round(ratings.Average(),1),ratingCount=ratings.Count});
    }
    [Authorize(Roles="Driver")]
    [HttpGet("request/{id:int}")]
    public async Task<IActionResult> RequestDetails(int id)
    {
        var driver=await db.Users.AsNoTracking().SingleOrDefaultAsync(u=>u.Id==Uid&&u.Role=="Driver"&&u.Status=="Active"&&u.AcceptingRideRequests);
        if(driver==null)return NotFound();
        // Only requests actually delivered to this driver; never disclose private contact details or unassigned photos.
        if(!await db.RideAlerts.AnyAsync(a=>a.RecipientId==Uid&&a.Kind=="Request"&&a.RideRequestId==id))return NotFound();
        var now=RideTiming.Now;var cutoff=now.AddMinutes(-RideTiming.ImmediateMinutes);
        var r=await db.PassengerRideRequests.AsNoTracking().SingleOrDefaultAsync(q=>q.Id==id&&q.Status=="Open"&&q.PassengerId!=Uid&&(q.IsImmediate?q.Departure>=cutoff:q.Departure>now));
        if(r==null)return NotFound();
        var vehicles=await db.Vehicles.AsNoTracking().Where(v=>v.OwnerId==Uid&&v.PassengerCapacity>=r.Seats&&v.InsuranceExpiry.Date>=now.Date&&v.RoadTaxExpiry.Date>=now.Date&&db.DriverApplications.Any(a=>a.DriverId==Uid&&a.VehicleId==v.Id&&a.LicenceExpiry.Date>=now.Date)).Select(v=>new{v.Id,v.PlateNumber,v.PassengerCapacity}).ToListAsync();
        var name=await db.Users.AsNoTracking().Where(u=>u.Id==r.PassengerId).Select(u=>u.FullName).SingleOrDefaultAsync();
        return Json(new {id=r.Id,passenger=name??"Passenger",r.Origin,r.Destination,r.Seats,r.IsImmediate,departure=r.Departure.ToString("dd MMM yyyy HH:mm"),r.DistanceMetres,r.EstimatedDurationSeconds,gross=r.TotalFare,net=CommissionCalculator.DriverShare(r.TotalFare),defaultVehicleId=driver.DefaultVehicleId,vehicles});
    }
}
