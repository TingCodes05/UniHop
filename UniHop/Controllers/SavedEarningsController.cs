using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using UniHop.Data;
using UniHop.Models;
using UniHop.Services;
namespace UniHop.Controllers;
[Authorize(Roles="Driver")]
[Route("earnings-reports")]
[ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
public sealed class SavedEarningsController(UniHopDb db) : Controller
{
    private int Uid=>int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier),out var id)?id:0;
    private IQueryable<SavedEarningsReport> Own=>db.SavedEarningsReports.Where(r=>r.DriverId==Uid);
    [HttpGet("")]
    public async Task<IActionResult> Index(string? q,string? method,int page=1)
    {
        if(Uid<=0)return Forbid();q=(q??"").Trim();if(q.Length>100)q=q[..100];
        method=method is "cash" or "qr" or "other" or "all"?method:"any";
        var rows=Own.AsNoTracking();if(q.Length>0)rows=rows.Where(r=>r.Title.Contains(q));if(method!="any")rows=rows.Where(r=>r.Method==method);
        var pages=Math.Max(1,(await rows.CountAsync()+7)/8);page=Math.Clamp(page,1,pages);ViewBag.Query=q;ViewBag.Method=method;ViewBag.Page=page;ViewBag.Pages=pages;
        return View(await rows.OrderByDescending(r=>r.UpdatedAt).ThenByDescending(r=>r.Id).Skip((page-1)*8).Take(8).ToListAsync());
    }
    [HttpGet("new")]
    public IActionResult Create(DateTime? start,DateTime? end,string? method,string? preset)
    {
        if(Uid<=0)return Forbid();var period=FinancePeriod.Resolve(preset,null,null);
        return View("Form",new SavedEarningsReport{Title=preset switch{"week"=>"Weekly Earnings","month"=>"Monthly Earnings","year"=>"Annual Earnings",_=>""},Start=start??period.Start,End=end??period.End,Method=method is "cash" or "qr" or "other"?method:"all"});
    }
    [HttpGet("edit/{id:int}")]
    public async Task<IActionResult> Edit(int id){if(Uid<=0)return Forbid();var row=await Own.AsNoTracking().SingleOrDefaultAsync(r=>r.Id==id);return row==null?NotFound():View("Form",row);}
    [HttpPost("save")][ValidateAntiForgeryToken]
    public async Task<IActionResult> Save(int id,string? title,DateTime? start,DateTime? end,string? method)
    {
        if(Uid<=0)return Forbid();
        var row=id==0?new SavedEarningsReport{DriverId=Uid}:await Own.SingleOrDefaultAsync(r=>r.Id==id);
        if(row==null)return NotFound();
        title=(title??"").Trim();
        if(title.Length is <1 or >100 || !start.HasValue || !end.HasValue || start.Value.Year<2020 || end.Value.Year>2100 || end.Value.Date<start.Value.Date || (end.Value.Date-start.Value.Date).TotalDays>366 || method is not ("all" or "cash" or "qr" or "other"))
        {ModelState.AddModelError("","Enter a title, a valid date range of at most 367 days and a supported payment method.");row.Title=title;row.Start=start??FinancePeriod.Today;row.End=end??FinancePeriod.Today;row.Method=method??"all";return View("Form",row);}
        row.Title=title;row.Start=start.Value.Date;row.End=end.Value.Date;row.Method=method;row.UpdatedAt=DateTime.UtcNow;
        if(id==0)db.SavedEarningsReports.Add(row);
        await db.SaveChangesAsync();TempData["Toast"]="Earnings report saved.";return RedirectToAction(nameof(Index));
    }
    [HttpPost("delete/{id:int}")][ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id){if(Uid<=0)return Forbid();var deleted=await Own.Where(r=>r.Id==id).ExecuteDeleteAsync();if(deleted==0)return NotFound();TempData["Toast"]="Saved report deleted. Payment records are unchanged.";return RedirectToAction(nameof(Index));}
    [HttpGet("view/{id:int}")]
    public async Task<IActionResult> Details(int id){if(Uid<=0)return Forbid();var row=await Own.AsNoTracking().SingleOrDefaultAsync(r=>r.Id==id);if(row==null)return NotFound();ViewBag.SavedReport=row;return View(await FinanceReports.Build(db,Uid,new FinancePeriod("custom",row.Start,row.End),row.Method));}
    [HttpGet("print/{id:int}")]
    public async Task<IActionResult> Print(int id){if(Uid<=0)return Forbid();var row=await Own.AsNoTracking().SingleOrDefaultAsync(r=>r.Id==id);if(row==null)return NotFound();ViewBag.SavedReport=row;return View(await FinanceReports.Build(db,Uid,new FinancePeriod("custom",row.Start,row.End),row.Method));}
    [HttpGet("pdf/{id:int}")]
    public async Task<IActionResult> Pdf(int id){if(Uid<=0)return Forbid();var row=await Own.AsNoTracking().SingleOrDefaultAsync(r=>r.Id==id);if(row==null)return NotFound();var report=await FinanceReports.Build(db,Uid,new FinancePeriod("custom",row.Start,row.End),row.Method);return File(EarningsReportPdf.Create(row.Title,report),"application/pdf",$"UniHop-earnings-{id}.pdf");}
}
