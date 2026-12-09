using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Mvc;
using UniHop.Data;
using UniHop.Models;
using UniHop.Services;

namespace UniHop.Controllers;
[Authorize]
public class FeaturesController(UniHopDb db, RideAlertDelivery delivery):Controller
{
    private int Uid=>int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier),out var x)?x:0;
    private string Role=>User.FindFirstValue(ClaimTypes.Role)??"Passenger";
    public IActionResult ExpiryAlerts()
    {
        if(Role is not ("Driver" or "Admin"))return RedirectToAction("Denied","Home");
        var threshold=FinancePeriod.Today.AddDays(30);
        var vehicles=db.Vehicles.AsNoTracking()
            .Where(v=>Role=="Admin"||v.OwnerId==Uid)
            .ToList();
        var ownerIds=vehicles.Select(v=>v.OwnerId).Distinct().ToList();
        var driverContacts=Role=="Admin"
            ? db.Users.AsNoTracking().Where(u=>ownerIds.Contains(u.Id)).ToDictionary(u=>u.Id)
            : new Dictionary<int,AppUser>();
        ViewBag.DriverContacts=driverContacts;
        var driverIds=vehicles.Select(v=>v.OwnerId).Distinct().ToList();
        var licenceByDriver=db.DriverApplications.AsNoTracking()
            .Where(a=>driverIds.Contains(a.DriverId))
            .ToList().GroupBy(a=>a.DriverId).ToDictionary(g=>g.Key,g=>g.First().LicenceExpiry);
        var licenceDates=vehicles.Where(v=>licenceByDriver.ContainsKey(v.OwnerId)).ToDictionary(v=>v.Id,v=>licenceByDriver[v.OwnerId]);
        ViewBag.LicenceDates=licenceDates;
        var expiringVehicles=vehicles.Where(v=>v.InsuranceExpiry<=threshold || v.RoadTaxExpiry<=threshold ||
            (licenceDates.TryGetValue(v.Id,out var licenceExpiry)&&licenceExpiry<=threshold))
            .OrderBy(v=>v.InsuranceExpiry).ToList();
        return View(expiringVehicles);
    }
    public IActionResult FareCalculator(int? rideId)
    {
        if(Role is not ("Driver" or "Admin"))return RedirectToAction("Denied","Home");
        var rides=db.RideOffers.Where(x=>x.Status=="Scheduled").OrderBy(x=>x.Departure).ToList();
        ViewBag.Rides=rides;ViewBag.Selected=rideId.HasValue?rides.FirstOrDefault(x=>x.Id==rideId):rides.FirstOrDefault();
        return View();
    }
    public IActionResult Safety()
    {
        ViewBag.Bookings=db.Bookings.Where(x=>x.PassengerId==Uid&&x.Status!="Cancelled").OrderByDescending(x=>x.Id).ToList();
        ViewBag.DriverBookings=db.Bookings.Where(x=>x.Status=="Confirmed" || x.Status=="Boarded").Where(x=>db.RideOffers.Any(r=>r.Id==x.RideOfferId&&r.DriverId==Uid)).OrderByDescending(x=>x.Id).ToList();
        ViewBag.AlertCount=db.SosRecords.Count(x=>x.ReporterId==Uid);
        ViewBag.SafetyReports=db.SafetyReports.Where(x=>Role=="Admin"||x.ReporterId==Uid).OrderByDescending(x=>x.Id).Take(20).ToList();
        ViewBag.Rides=db.RideOffers.OrderByDescending(x=>x.Id).Take(50).ToList();
        return View();
    }
    [HttpPost][ValidateAntiForgeryToken]
    public async Task<IActionResult> Sos(int bookingId)
    {
        var booking=db.Bookings.FirstOrDefault(x=>x.Id==bookingId&&x.PassengerId==Uid&&x.Status!="Cancelled");
        if(booking==null){TempData["Error"]="Choose one of your current bookings.";return RedirectToAction(nameof(Safety));}
        db.SosRecords.Add(new SosDemoRecord{ReporterId=Uid,BookingId=booking.Id});await db.SaveChangesAsync();
        await SmartRideAlerts.Booking(db,delivery,booking.Id,"Safety",User.Identity?.Name??"Passenger","Passenger submitted an in-app SOS record. No emergency services have been contacted.","driver");
        TempData["Toast"]="SOS record saved. Assigned driver notified in UniHop; no emergency services or external contacts contacted.";
        return RedirectToAction(nameof(Safety));
    }
    [HttpPost][ValidateAntiForgeryToken]
    public async Task<IActionResult> ReportSafety(int rideOfferId,string concern)
    {
        if(!db.RideOffers.Any(x=>x.Id==rideOfferId)||string.IsNullOrWhiteSpace(concern)||concern.Length>600){TempData["Error"]="Choose a valid ride and enter a concern under 600 characters.";return RedirectToAction(nameof(Safety));}
        db.SafetyReports.Add(new SafetyReport{ReporterId=Uid,RideOfferId=rideOfferId,Concern=concern.Trim()});await db.SaveChangesAsync();
        TempData["Toast"]="Safety report recorded for review.";return RedirectToAction(nameof(Safety));
    }
    [HttpPost][ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateSafetyStatus(int reportId,string nextStatus)
    {
        if(Role!="Admin")return RedirectToAction("Denied","Home");
        var report=await db.SafetyReports.FindAsync(reportId);
        if(report==null||!new[]{"Reviewed","Resolved"}.Contains(nextStatus)||
            (report.Status=="Open"&&nextStatus!="Reviewed")||
            (report.Status=="Reviewed"&&nextStatus!="Resolved"))
        {
            TempData["Error"]="The requested status transition is not valid.";
            return RedirectToAction(nameof(Safety));
        }
        report.Status=nextStatus;
        await db.SaveChangesAsync();
        TempData["Toast"]="Safety report status updated.";
        return RedirectToAction(nameof(Safety));
    }
    public IActionResult ShareTrip(int bookingId)
    {
        var booking=db.Bookings.FirstOrDefault(x=>x.Id==bookingId&&x.PassengerId==Uid);
        if(booking==null)return RedirectToAction("Denied","Home");
        return RedirectToAction("Manage", "TripShare", new { bookingId });
    }
    public IActionResult Referrals()
    {
        if(Role is not ("Passenger" or "Admin"))return RedirectToAction("Denied","Home");
        var user=db.Users.Find(Uid);if(user==null)return RedirectToAction("Login","Account");
        ViewBag.UserInfo=user;
        var referrals=db.Referrals.Where(x=>Role=="Admin"||x.ReferrerId==Uid).OrderByDescending(x=>x.Id).ToList();
        ViewBag.Users=db.Users.ToDictionary(x=>x.Id,x=>x.FullName);
        ViewBag.Ledger=db.PointsLedger.Where(x=>x.UserId==Uid).OrderByDescending(x=>x.RecordedAt).Take(12).ToList();
        ViewBag.Redemptions=db.Redemptions.Where(x=>x.UserId==Uid).ToList();
        ViewBag.Rewards=db.Rewards.ToDictionary(x=>x.Id,x=>x.Title);
        return View(referrals);
    }
    [HttpPost][ValidateAntiForgeryToken]
    public async Task<IActionResult> VerifyReferral(int referralId)
    {
        if(Role!="Admin")return RedirectToAction("Denied","Home");
        var item=db.Referrals.Find(referralId);
        if(item==null||item.Status!="Pending") {TempData["Error"]="Referral not found or already processed.";return RedirectToAction(nameof(Referrals));}
        var referrer=db.Users.Find(item.ReferrerId);
        if(referrer==null||!db.Users.Any(x=>x.Id==item.NewUserId&&x.Status=="Active"))
        {TempData["Error"]="Both accounts must be valid and active.";return RedirectToAction(nameof(Referrals));}
        item.Status="Approved";referrer.Points+=item.RewardPoints;
        db.PointsLedger.Add(new PointsEntry{UserId=referrer.Id,Delta=item.RewardPoints,Reason="Verified referral #"+item.Id});
        await db.SaveChangesAsync();TempData["Toast"]="Referral verified; points awarded once.";return RedirectToAction(nameof(Referrals));
    }
    [HttpPost][ValidateAntiForgeryToken]
    public async Task<IActionResult> RejectReferral(int referralId)
    {
        if(Role!="Admin")return RedirectToAction("Denied","Home");
        var item=await db.Referrals.FindAsync(referralId);
        if(item==null||item.Status!="Pending")
        {
            TempData["Error"]="Referral not found or already processed.";
            return RedirectToAction(nameof(Referrals));
        }
        item.Status="Rejected";
        await db.SaveChangesAsync();
        TempData["Toast"]="Referral rejected. No points were awarded.";
        return RedirectToAction(nameof(Referrals));
    }
    [HttpPost][ValidateAntiForgeryToken]
    public async Task<IActionResult> Redeem(int rewardId)
    {
        if(Role!="Passenger")return RedirectToAction("Denied","Home");
        var reward=db.Rewards.Find(rewardId);var user=db.Users.Find(Uid);
        if(user==null||reward==null||!reward.Active||reward.Quantity<=0||reward.ValidUntil.Date<DateTime.Today||user.Points<reward.PointsRequired)
        {TempData["Error"]="Reward not available or not enough points.";return Redirect("/m/rewards");}
        user.Points-=reward.PointsRequired;reward.Quantity--;
        db.Redemptions.Add(new RewardRedemption{UserId=user.Id,RewardId=reward.Id,PointsSpent=reward.PointsRequired});
        db.PointsLedger.Add(new PointsEntry{UserId=user.Id,Delta=-reward.PointsRequired,Reason="Redeemed: "+reward.Title});
        await db.SaveChangesAsync();TempData["Toast"]="Reward redeemed successfully. Your redemption is listed below.";return Redirect("/m/rewards");
    }
}
