using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using UniHop.Data;
using UniHop.Models;

namespace UniHop.Controllers;
public class HomeController(UniHopDb db):Controller
{
    [AllowAnonymous]
    public IActionResult Landing()
    {
        if (User.Identity?.IsAuthenticated == true)
        {
            return Redirect("/Home/Index");
        }

        return View();
    }
    private int Id=>int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier),out var x)?x:0;
    [Authorize] public IActionResult Index()
    {
        var role=User.FindFirstValue(ClaimTypes.Role)??"Passenger";
        var uid=Id;
        ViewBag.Role=role;
        var now = DateTime.Now;
        var scheduled = db.RideOffers.Where(ride => ride.Status == "Scheduled");
        var upcoming = scheduled.Where(ride => ride.Departure > now);
        if (role == "Driver")
        {
            var myRideIds = db.UpcomingDriverBookings(uid, now).Select(booking => booking.RideOfferId);
            upcoming = scheduled.Where(ride => myRideIds.Contains(ride.Id));
        }
        ViewBag.Rides = role == "Driver" ? upcoming.Count() : scheduled.Count();
        ViewBag.Requests=role=="Passenger" ? db.PassengerRideRequests.Count(x=>x.PassengerId==uid && x.Status!="Cancelled") : 0;
        ViewBag.Bookings=role=="Admin" ? db.Bookings.Count()
            : role=="Driver" ? db.Bookings.Count(x=>db.RideOffers.Any(r=>r.Id==x.RideOfferId && r.DriverId==uid))
            : db.Bookings.Count(x=>x.PassengerId==uid);
        ViewBag.Vehicles=role=="Admin"?db.Vehicles.Count():db.Vehicles.Count(x=>x.OwnerId==uid);
        ViewBag.OpenReports=db.LostFound.Count(x=>x.Status=="Open");
        var expiryThreshold=DateTime.Today.AddDays(30);
        var vehiclesForExpiry=db.Vehicles.Where(x=>role=="Admin"||x.OwnerId==uid).ToList();
        var driverIdsForExpiry=vehiclesForExpiry.Select(x=>x.OwnerId).Distinct().ToList();
        var licenceExpiryByVehicle=db.DriverApplications.Where(x=>driverIdsForExpiry.Contains(x.DriverId))
            .GroupBy(x=>x.VehicleId).ToDictionary(g=>g.Key,g=>g.Max(a=>a.LicenceExpiry));
        ViewBag.Alerts=role is "Driver" or "Admin"
            ? vehiclesForExpiry.Count(vehicle=>vehicle.InsuranceExpiry<=expiryThreshold ||
                vehicle.RoadTaxExpiry<=expiryThreshold ||
                (licenceExpiryByVehicle.TryGetValue(vehicle.Id,out var licenceExpiry)&&licenceExpiry<=expiryThreshold))
            : 0;
        ViewBag.Points=db.Users.Find(uid)?.Points??0;
        ViewBag.PendingDrivers=role=="Admin"?db.Users.Count(x=>x.Role=="Driver"&&x.Status=="Pending"):0;
        ViewBag.TotalPassengers=role=="Admin"?db.Users.Count(x=>x.Role=="Passenger"):0;
        return View(upcoming.OrderBy(ride => ride.Departure).ThenBy(ride => ride.Id).Take(5).ToList());
    }
    [Authorize] public IActionResult Explore(string? origin,string? destination,DateTime? date)
    {
        // A Driver account offers rides, while a Passenger account searches for rides.
        if(!User.IsInRole("Passenger"))return RedirectToAction(nameof(Denied));
        // Hide inactive drivers and expired vehicle paperwork from passenger search.
        var query=db.RideOffers.Where(x=>x.Status=="Scheduled"&&x.Departure>DateTime.Now &&
            db.Users.Any(u=>u.Id==x.DriverId&&u.Role=="Driver"&&u.Status=="Active") &&
            db.Vehicles.Any(v=>v.Id==x.VehicleId&&v.OwnerId==x.DriverId&&
                v.InsuranceExpiry>=DateTime.Today&&v.RoadTaxExpiry>=DateTime.Today) &&
            !db.DriverApplications.Any(a=>a.DriverId==x.DriverId &&
                (a.VehicleId!=x.VehicleId || a.LicenceExpiry<DateTime.Today)));
        if(!string.IsNullOrWhiteSpace(origin))query=query.Where(x=>x.Origin.Contains(origin));
        if(!string.IsNullOrWhiteSpace(destination))query=query.Where(x=>x.Destination.Contains(destination));
        if(date.HasValue)query=query.Where(x=>x.Departure.Date==date.Value.Date);
        var rides=query.OrderBy(x=>x.Departure).ToList();
        ViewBag.Used=db.Bookings.Where(x=>x.Status!="Cancelled").ToList().GroupBy(x=>x.RideOfferId).ToDictionary(x=>x.Key,x=>x.Sum(y=>y.Seats));
        ViewBag.Drivers=db.Users.ToDictionary(x=>x.Id,x=>x.FullName);
        ViewBag.Vehicles=db.Vehicles.ToDictionary(x=>x.Id);
        ViewBag.ApprovedDrivers=db.DriverApplications
            .Where(a=>a.LicenceExpiry>=DateTime.Today)
            .Select(a=>a.DriverId).ToHashSet();
        return View(rides);
    }
    [AllowAnonymous] public IActionResult Denied()=>View();
    [AllowAnonymous] public IActionResult Error()=>View();
}
