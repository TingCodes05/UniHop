using System.Security.Claims;
using System.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using UniHop.Data;
using UniHop.Models;
namespace UniHop.Controllers;
[Authorize(Roles="Passenger,Driver,Admin")]
[Route("ride-ratings")]
[ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
public sealed class RideRatingsController(UniHopDb db):Controller
{
    private int Uid => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier),out var id)?id:0;
    private IQueryable<RatingRideVm> Eligible() =>
        from b in db.Bookings.AsNoTracking()
        join r in db.RideOffers.AsNoTracking() on b.RideOfferId equals r.Id
        join d in db.Users.AsNoTracking() on r.DriverId equals d.Id
        join v in db.Vehicles.AsNoTracking() on r.VehicleId equals v.Id
        join review in db.Reviews.AsNoTracking().Where(x=>x.ReviewerId==Uid) on b.Id equals review.BookingId into reviewRows
        from review in reviewRows.DefaultIfEmpty()
        where b.PassengerId==Uid && b.Status=="Completed" && db.Payments.Any(p=>p.BookingId==b.Id && p.Status=="Paid")
        orderby b.Id descending
        select new RatingRideVm { BookingId=b.Id, DriverId=d.Id, DriverName=d.FullName, Vehicle=v.Make+" "+v.Model+" · "+v.PlateNumber,
            Origin=string.IsNullOrEmpty(b.PickupPoint)?r.Origin:b.PickupPoint, Destination=r.Destination, Departure=r.Departure,
            Review=review };
    private IQueryable<RatingEntryVm> Received() =>
        from x in db.Reviews.AsNoTracking() join b in db.Bookings.AsNoTracking() on x.BookingId equals b.Id
        join r in db.RideOffers.AsNoTracking() on b.RideOfferId equals r.Id
        join d in db.Users.AsNoTracking() on r.DriverId equals d.Id
        where x.ReviewerId==b.PassengerId && b.Status=="Completed" && db.Payments.Any(p=>p.BookingId==b.Id&&p.Status=="Paid")
        select new RatingEntryVm { Review=x, DriverName=d.FullName, DriverId=d.Id };
    [HttpGet("")]
    public async Task<IActionResult> Index(int stars=0)
    {
        if(User.IsInRole("Passenger")) return View(new RatingDashboardVm{Mode="Passenger",Heading="My Ride Reviews",Rides=await Eligible().ToListAsync()});
        var admin=User.IsInRole("Admin");
        var query=Received();
        if(!admin)query=query.Where(x=>x.DriverId==Uid&&!x.Review.IsHidden);
        var reviews=await query.OrderByDescending(x=>x.Review.CreatedAt).ToListAsync();
        return View(new RatingDashboardVm{Mode=admin?"Admin":"Driver",Heading=admin?"Rating & Review Management":"My Ratings & Reviews",Reviews=reviews,Stars=stars is >=1 and <=5?stars:0});
    }
    [Authorize(Roles="Passenger")][HttpGet("pending")]
    public async Task<IActionResult> Pending()
    {
        var rides=await db.Bookings.AsNoTracking().Where(b=>b.PassengerId==Uid&&b.Status=="Completed"&&db.Payments.Any(p=>p.BookingId==b.Id&&p.Status=="Paid")).OrderByDescending(b=>b.Id).Select(b=>new {b.Id,Reviewed=db.Reviews.Any(x=>x.BookingId==b.Id&&x.ReviewerId==Uid)}).ToListAsync();
        return Json(new {id=rides.Where(x=>!x.Reviewed).Select(x=>(int?)x.Id).FirstOrDefault(),eligible=rides});
    }
    [Authorize(Roles="Passenger")][HttpGet("rate/{id:int}")]
    public async Task<IActionResult> Rate(int id,bool popup=false)
    {
        var ride=await Eligible().FirstOrDefaultAsync(x=>x.BookingId==id);
        if(ride==null)return NotFound();
        if(popup&&ride.Review!=null)return NoContent();
        return popup?PartialView("_RateForm",ride):View(ride);
    }
    [Authorize(Roles="Passenger")][HttpPost("rate/{id:int}")][ValidateAntiForgeryToken]
    public async Task<IActionResult> Save(int id,int rating,string[] tags,string? comment)
    {
        comment=(comment??"").Trim();
        var allowed=rating>=4?RatingTags.Positive:RatingTags.Improvement;
        tags=(tags??Array.Empty<string>()).Distinct().ToArray();
        if(rating<1||rating>5||comment.Length>300||tags.Any(t=>!allowed.Contains(t)))
            return BadRequest("Select 1–5 stars, valid tags and a comment of up to 300 characters.");
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        if(db.Database.IsSqlServer())await db.Database.ExecuteSqlInterpolatedAsync($"SELECT Id FROM Bookings WITH (UPDLOCK) WHERE Id={id} AND PassengerId={Uid}");
        if(!await db.Bookings.AnyAsync(b=>b.Id==id&&b.PassengerId==Uid&&b.Status=="Completed"&&db.Payments.Any(p=>p.BookingId==id&&p.Status=="Paid")))return NotFound();
        var review=await db.Reviews.SingleOrDefaultAsync(x=>x.BookingId==id&&x.ReviewerId==Uid);
        if(review==null){review=new TripReview{BookingId=id,ReviewerId=Uid};db.Reviews.Add(review);}
        review.Rating=rating;review.Comment=comment;review.Tags=string.Join('|',tags);
        // A passenger edit cannot bypass administrator moderation.
        try{await db.SaveChangesAsync();await tx.CommitAsync();}
        catch(DbUpdateException){return Conflict("The review could not be saved. Please reopen the ride and try again.");}
        TempData["Toast"]="Thank you for your feedback! Your review has been saved.";
        return RedirectToAction(nameof(Index));
    }
    [Authorize(Roles="Passenger")][HttpGet("driver/{id:int}")]
    public async Task<IActionResult> Driver(int id)
    {
        var trip=await (from b in db.Bookings.AsNoTracking() join r in db.RideOffers.AsNoTracking() on b.RideOfferId equals r.Id
            join d in db.Users.AsNoTracking() on r.DriverId equals d.Id
            where b.Id==id&&b.PassengerId==Uid&&b.Status!="Cancelled"
            select new {d.Id,d.FullName}).FirstOrDefaultAsync();
        if(trip==null)return NotFound();
        var reviews=await Received().Where(x=>x.DriverId==trip.Id&&!x.Review.IsHidden).OrderByDescending(x=>x.Review.CreatedAt).ToListAsync();
        var completed=await (from b in db.Bookings join r in db.RideOffers on b.RideOfferId equals r.Id where r.DriverId==trip.Id&&b.Status=="Completed" select b.Id).CountAsync();
        return View("Index",new RatingDashboardVm{Mode="Public",Heading=trip.FullName+" · Driver Reviews",Reviews=reviews,Completed=completed,BookingId=id});
    }
    [Authorize(Roles="Passenger")][HttpGet("summary/{id:int}")]
    public async Task<IActionResult> Summary(int id)
    {
        var driverId=await (from b in db.Bookings join r in db.RideOffers on b.RideOfferId equals r.Id where b.Id==id&&b.PassengerId==Uid&&b.Status!="Cancelled" select (int?)r.DriverId).FirstOrDefaultAsync();
        if(driverId==null)return NotFound();
        var values=await Received().Where(x=>x.DriverId==driverId&&!x.Review.IsHidden).Select(x=>x.Review.Rating).ToListAsync();
        return Json(new {count=values.Count,average=values.Count==0?(double?)null:Math.Round(values.Average(),1)});
    }
    [Authorize(Roles="Admin")][HttpPost("moderate/{id:int}")][ValidateAntiForgeryToken]
    public async Task<IActionResult> Moderate(int id,bool hide)
    {
        var row=await db.Reviews.FindAsync(id);if(row==null)return NotFound();
        row.IsHidden=hide;
        db.AdminActivities.Add(new AdminActivity{ActorId=Uid,TargetId=row.ReviewerId,Action=(hide?"Hide":"Restore")+" trip review #"+id});
        await db.SaveChangesAsync();TempData["Toast"]=hide?"Review hidden from driver and passenger summaries.":"Review restored.";
        return RedirectToAction(nameof(Index));
    }
}
