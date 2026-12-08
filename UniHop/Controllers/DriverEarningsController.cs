using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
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
        return View(await FinanceReports.Build(db,CurrentDriverId,FinancePeriod.Resolve(period,start,end,year,month),method));
    }
    [HttpGet]
    public async Task<IActionResult> Export(string? period, DateTime? start, DateTime? end, string? method, int? year, int? month)
    {
        if(CurrentDriverId<=0)return Forbid();
        var report=await FinanceReports.Build(db,CurrentDriverId,FinancePeriod.Resolve(period,start,end,year,month),method);
        return File(FinanceReports.Csv(report),"text/csv",$"unihop-driver-earnings-{report.Period.Start:yyyyMMdd}-{report.Period.End:yyyyMMdd}.csv");
    }
}
