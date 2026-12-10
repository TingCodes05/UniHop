using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using UniHop.Data;
using UniHop.Models;
using UniHop.Services;

namespace UniHop.Controllers;
[Authorize(Roles="Passenger,Driver,Admin")]
[Route("outstanding-payments")]
[ResponseCache(NoStore=true, Location=ResponseCacheLocation.None)]
public sealed class OutstandingPaymentsController(UniHopDb db) : Controller
{
    private int Uid => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0;
    private async Task<List<OutstandingFareVm>> Load()
    {
        var role = User.FindFirstValue(ClaimTypes.Role);
        var uid = Uid;
        var query = from b in OutstandingFare.Query(db)
                    join r in db.RideOffers.AsNoTracking() on b.RideOfferId equals r.Id
                    join passenger in db.Users.AsNoTracking() on b.PassengerId equals passenger.Id
                    join driver in db.Users.AsNoTracking() on r.DriverId equals driver.Id
                    where role == "Admin" || (role == "Driver" && r.DriverId == uid) || (role == "Passenger" && b.PassengerId == uid)
                    orderby b.CompletedUtc, b.Id
                    select new OutstandingFareVm {
                        BookingId=b.Id, Passenger=passenger.FullName, Driver=driver.FullName,
                        Pickup=b.PickupPoint==""?r.Origin:b.PickupPoint, Destination=r.Destination,
                        Fare=b.TotalFare, CompletedUtc=b.CompletedUtc, BoardedUtc=b.BoardedUtc,
                        DistanceMetres=db.PassengerRideRequests.Where(q=>q.BookingId==b.Id).Select(q=>q.DistanceMetres).FirstOrDefault(),
                        PaymentId=db.Payments.Where(p=>p.BookingId==b.Id && p.Status!="Void").OrderByDescending(p=>p.Id).Select(p=>(int?)p.Id).FirstOrDefault(),
                        Status=db.Payments.Where(p=>p.BookingId==b.Id && p.Status!="Void").OrderByDescending(p=>p.Id).Select(p=>p.Status).FirstOrDefault()??"Unpaid"
                    };
        return await query.ToListAsync();
    }
    [HttpGet("")]
    public async Task<IActionResult> Index()
    {
        if(Uid<=0)return Forbid();
        return View(await Load());
    }
    [Authorize(Roles="Passenger")][HttpGet("status")]
    public async Task<IActionResult> Status()
    {
        if(Uid<=0)return Forbid();
        var rows=await Load();
        return Json(new { count=rows.Count, total=rows.Sum(x=>x.Fare), first=rows.FirstOrDefault() });
    }
}
