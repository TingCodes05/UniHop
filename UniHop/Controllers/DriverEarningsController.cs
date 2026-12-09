using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using UniHop.Data;
using UniHop.Models;
using UniHop.Services;
namespace UniHop.Controllers;
[Authorize(Roles="Driver")]
[ResponseCache(NoStore=true, Location=ResponseCacheLocation.None)]
public class DriverEarningsController(UniHopDb db) : Controller
{
    private int CurrentDriverId => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier),out var id)?id:0;
    [HttpGet]
    public async Task<IActionResult> Index(string? period, DateTime? start, DateTime? end, string? method, int? year, int? month)
    {
        if(CurrentDriverId<=0)return Forbid();
        var current=FinancePeriod.Resolve(period,start,end,year,month);
        var report=await FinanceReports.Build(db,CurrentDriverId,current,method);
        var length=(current.End-current.Start).Days+1;
        ViewBag.PreviousNet=(await FinanceReports.Build(db,CurrentDriverId,new FinancePeriod("custom",current.Start.AddDays(-length),current.Start.AddDays(-1)),method)).Net;
        var walletRows=await db.Payments.AsNoTracking().Where(p=>p.Status=="Paid" && p.Method=="UniHop QR" && db.Bookings.Any(b=>b.Id==p.BookingId && b.Status=="Boarded" && db.RideOffers.Any(r=>r.Id==b.RideOfferId && r.DriverId==CurrentDriverId))).Select(p=>new {p.BookingId,p.Id,p.Amount}).ToListAsync();
        ViewBag.BoardedQrShare=walletRows.GroupBy(x=>x.BookingId).Select(g=>g.OrderByDescending(x=>x.Id).First()).Sum(x=>CommissionCalculator.DriverShare(x.Amount));
        return View(report);
    }
    [HttpGet]
    public async Task<IActionResult> Export(string? period, DateTime? start, DateTime? end, string? method, int? year, int? month)
    {
        if(CurrentDriverId<=0)return Forbid();
        var report=await FinanceReports.Build(db,CurrentDriverId,FinancePeriod.Resolve(period,start,end,year,month),method);
        return File(FinanceReports.Csv(report),"text/csv",$"unihop-driver-earnings-{report.Period.Start:yyyyMMdd}-{report.Period.End:yyyyMMdd}.csv");
    }
}
