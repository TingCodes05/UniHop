using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using UniHop.Data;
using UniHop.Models;
using UniHop.Services;
namespace UniHop.Controllers;
[Authorize(Roles="Admin")]
[ResponseCache(NoStore=true, Location=ResponseCacheLocation.None)]
public class CommissionReportController(UniHopDb db) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(string? period, DateTime? start, DateTime? end, string? method, int? year, int? month)
        => View(await FinanceReports.Build(db,null,FinancePeriod.Resolve(period,start,end,year,month),method));
    [HttpGet]
    public async Task<IActionResult> Export(string? period, DateTime? start, DateTime? end, string? method, int? year, int? month)
    {
        var report=await FinanceReports.Build(db,null,FinancePeriod.Resolve(period,start,end,year,month),method);
        return File(FinanceReports.Csv(report),"text/csv",$"unihop-commission-{report.Period.Start:yyyyMMdd}-{report.Period.End:yyyyMMdd}.csv");
    }
}
