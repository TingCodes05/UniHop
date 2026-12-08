using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using UniHop.Data;
using UniHop.Models;
using UniHop.Services;
using Microsoft.EntityFrameworkCore;

namespace UniHop.Controllers;
public class HomeController(UniHopDb db, WalletWithdrawalService withdrawals):Controller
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
    [Authorize] public async Task<IActionResult> Index()
    {
        var role=User.FindFirstValue(ClaimTypes.Role)??"Passenger";
        var uid=Id;
        ViewBag.Role=role;
        if(role is "Driver" or "Passenger")
            return View("PhaseOne", await BuildDashboard(uid, role == "Driver"));
        if(role=="Admin")return RedirectToAction("Index","AdminOperations");
        var now = RideTiming.Now;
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
    [Authorize(Roles="Driver")]
    [HttpPost][ValidateAntiForgeryToken]
    public async Task<IActionResult> Availability(bool online)
    {
        if(!ModelState.IsValid) return BadRequest();
        var updated = await db.Users.Where(u=>u.Id==Id && u.Role=="Driver" && u.Status=="Active")
            .ExecuteUpdateAsync(s=>s.SetProperty(u=>u.AcceptingRideRequests,online));
        if(updated==0) TempData["Error"]="Only active drivers can change availability.";
        return RedirectToAction(nameof(Index));
    }

    private async Task<PhaseOneDashboardVm> BuildDashboard(int uid, bool driver)
    {
        var user = await db.Users.AsNoTracking().FirstAsync(u=>u.Id==uid);
        // Departure times in the existing project are campus-local. Payment timestamps are UTC.
        var now = RideTiming.Now;
        var localDay = DateTime.UtcNow.AddHours(8).Date;
        var vm = new PhaseOneDashboardVm { Name=user.FullName, IsDriver=driver, Points=user.Points,
            Online=driver && user.Status=="Active" && user.AcceptingRideRequests, DefaultVehicleId=user.DefaultVehicleId };
        var trips = from b in db.Bookings.AsNoTracking()
                    join r in db.RideOffers.AsNoTracking() on b.RideOfferId equals r.Id
                    where driver ? r.DriverId==uid : b.PassengerId==uid
                    select new { Booking=b, Ride=r };
        var upcoming = trips.Where(x=>x.Booking.Status=="Boarded" ||
            (x.Booking.Status=="Confirmed" && (x.Ride.Departure>=now || db.PassengerRideRequests.Any(q=>q.BookingId==x.Booking.Id && q.IsImmediate && q.Status=="Accepted"))));
        vm.UpcomingCount=await upcoming.CountAsync();
        vm.CompletedCount=await trips.CountAsync(x=>x.Booking.Status=="Completed" && (!driver ||
            (x.Ride.Departure>=localDay && x.Ride.Departure<localDay.AddDays(1))));
        var next=await (from t in upcoming
            join peer in db.Users.AsNoTracking() on (driver ? t.Booking.PassengerId : t.Ride.DriverId) equals peer.Id
            join v in db.Vehicles.AsNoTracking() on t.Ride.VehicleId equals v.Id
            orderby t.Booking.Status=="Boarded" descending, t.Ride.Departure, t.Booking.Id
            select new PhaseOneTripVm { Booking=t.Booking, Ride=t.Ride, Peer=peer, Vehicle=v }).FirstOrDefaultAsync();
        if(next!=null)
            next.Request=await db.PassengerRideRequests.AsNoTracking().FirstOrDefaultAsync(q=>q.BookingId==next.Booking.Id && q.Status=="Accepted");
        vm.Next=next;
        if(!driver)
        {
            var cutoff=now.AddMinutes(-RideTiming.ImmediateMinutes);
            vm.OpenCount=await db.PassengerRideRequests.CountAsync(q=>q.PassengerId==uid && q.Status=="Open" && (q.IsImmediate?q.Departure>=cutoff:q.Departure>now));
            // Only the current passenger's history; no other users' places are exposed.
            var recent=await db.PassengerRideRequests.AsNoTracking().Where(q=>q.PassengerId==uid)
                .OrderByDescending(q=>q.CreatedAt).ThenByDescending(q=>q.Id).Take(40).ToListAsync();
            vm.Recent=recent.DistinctBy(q=>(q.Origin,q.Destination,q.OriginPin,q.DestinationPin)).Take(3).ToList();
        }
        else
        {
            vm.Vehicles=await db.Vehicles.AsNoTracking().Where(v=>v.OwnerId==uid && v.InsuranceExpiry.Date>=now.Date && v.RoadTaxExpiry.Date>=now.Date &&
                db.DriverApplications.Any(a=>a.DriverId==uid && a.VehicleId==v.Id && a.LicenceExpiry.Date>=now.Date)).ToListAsync();
            var threshold=now.Date.AddDays(30);
            vm.Alerts=await db.Vehicles.CountAsync(v=>v.OwnerId==uid && (v.InsuranceExpiry<=threshold || v.RoadTaxExpiry<=threshold ||
                db.DriverApplications.Any(a=>a.DriverId==uid && a.VehicleId==v.Id && a.LicenceExpiry<=threshold)));
            if(vm.Online)
            {
                var cutoff=now.AddMinutes(-RideTiming.ImmediateMinutes);
                var open=db.PassengerRideRequests.AsNoTracking().Where(q=>q.Status=="Open" && (q.IsImmediate?q.Departure>=cutoff:q.Departure>now) && q.PassengerId!=uid);
                vm.OpenCount=await open.CountAsync();
                vm.Requests=await (from q in open join u in db.Users.AsNoTracking() on q.PassengerId equals u.Id
                    orderby q.IsImmediate descending, q.Departure, q.Id select new PhaseOneRequestVm { Request=q, PassengerName=u.FullName }).Take(5).ToListAsync();
            }
            var paid=await withdrawals.PaidRowsAsync(uid);
            vm.TodayEarnings=paid.Where(row=>row.RecordedAt.AddHours(8).Date==localDay).Sum(row=>row.DriverShare);
            if(db.Database.IsSqlite() || db.Database.IsSqlServer())
            {
                try
                {
                    var cents=paid.Where(row=>row.Method=="UniHop QR").Sum(row=>(long)decimal.Round(row.DriverShare*100m,0,MidpointRounding.AwayFromZero));
                    var reserved=withdrawals.GetRequests(uid).Where(w=>w.Status is "Pending" or "Approved" or "Transferred").Sum(w=>w.AmountCents);
                    vm.WalletBalance=Math.Max(0m,(cents-reserved)/100m);
                }
                catch(System.Data.Common.DbException) { vm.WalletBalance=null; }
            }
        }
        return vm;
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
