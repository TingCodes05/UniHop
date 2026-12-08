using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using UniHop.Data;
using UniHop.Models;
using UniHop.Services;
namespace UniHop.Controllers;
[Authorize(Roles="Admin")]
public sealed class AdminOperationsController(UniHopDb db):Controller
{
    public async Task<IActionResult> Index()
    {
        var today=FinancePeriod.Today;var threshold=today.AddDays(30);
        var vehicles=await db.Vehicles.AsNoTracking().ToListAsync();
        var apps=await db.DriverApplications.AsNoTracking().ToListAsync();
        ViewBag.TotalUsers=await db.Users.CountAsync();ViewBag.ActiveDrivers=await db.Users.CountAsync(u=>u.Role=="Driver"&&u.Status=="Active");
        ViewBag.Completed=await db.Bookings.CountAsync(b=>b.Status=="Completed");
        ViewBag.Renewals=apps.Count(a=>a.RenewalKind!=null);
        ViewBag.Pending=await db.Users.CountAsync(u=>u.Role=="Driver"&&u.Status=="Pending");
        ViewBag.Expiry=vehicles.Count(v=>v.InsuranceExpiry.Date<=threshold||v.RoadTaxExpiry.Date<=threshold||apps.Any(a=>a.VehicleId==v.Id&&a.DriverId==v.OwnerId&&a.LicenceExpiry.Date<=threshold));
        ViewBag.Safety=await db.SafetyReports.CountAsync(r=>r.Status=="Open");ViewBag.Referrals=await db.Referrals.CountAsync(r=>r.Status=="Pending");
        var report=await FinanceReports.Build(db,null,new FinancePeriod("all",new DateTime(2000,1,1),today),null);ViewBag.Commission=report.Commission;
        var start=today.AddDays(-6);var startUtc=start.AddHours(-8);var endUtc=today.AddDays(1).AddHours(-8);
        var recent=await db.Bookings.AsNoTracking().Where(b=>b.BookedAt>=startUtc&&b.BookedAt<endUtc).Select(b=>new{b.BookedAt,b.Status}).ToListAsync();
        ViewBag.Days=Enumerable.Range(0,7).Select(i=>start.AddDays(i)).ToArray();
        ViewBag.CompletedDays=Enumerable.Range(0,7).Select(i=>recent.Count(b=>FinancePeriod.Local(b.BookedAt).Date==start.AddDays(i)&&b.Status=="Completed")).ToArray();
        ViewBag.CancelledDays=Enumerable.Range(0,7).Select(i=>recent.Count(b=>FinancePeriod.Local(b.BookedAt).Date==start.AddDays(i)&&b.Status=="Cancelled")).ToArray();
        return View();
    }
    public async Task<IActionResult> Activity()
    {
        ViewBag.Actors=await db.Users.AsNoTracking().Where(u=>u.Role=="Admin").ToDictionaryAsync(u=>u.Id,u=>u.FullName);
        return View(await db.AdminActivities.AsNoTracking().OrderByDescending(a=>a.Id).Take(200).ToListAsync());
    }
}
