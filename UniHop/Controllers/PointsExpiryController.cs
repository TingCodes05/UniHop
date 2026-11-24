using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using UniHop.Data;
using UniHop.Models;
using UniHop.Services;

namespace UniHop.Controllers;

[Authorize(Roles = "Passenger,Driver")]
public class PointsExpiryController(UniHopDb db, PointsExpiryService expiry) : Controller
{
    private int CurrentUserId => int.TryParse(
        User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0;

    [HttpGet]
    public async Task<IActionResult> Index()
    {
        int uid = CurrentUserId;
        if (uid <= 0) return RedirectToAction("Login", "Account");

        await expiry.SyncUserAsync(uid, HttpContext.RequestAborted);
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == uid);
        if (user == null) return RedirectToAction("Login", "Account");

        var utcNow = DateTime.UtcNow;
        var rows = (await db.PointsLedger.AsNoTracking()
                .Where(x => x.UserId == uid && x.Delta > 0 && x.RemainingPoints > 0)
                .ToListAsync())
            .Where(x => x.ExpiresAt.HasValue && x.ExpiresAt.Value > utcNow)
            .Select(x => new PointsExpiryRowVm
            {
                LedgerId = x.Id,
                Reason = x.Reason,
                EarnedAt = x.RecordedAt,
                ExpiresAt = x.ExpiresAt!.Value,
                RemainingPoints = x.RemainingPoints,
                DaysLeft = Math.Max(0, (int)Math.Ceiling((x.ExpiresAt.Value - utcNow).TotalDays))
            }).OrderBy(x => x.ExpiresAt).ToList();

        var sevenDays = utcNow.AddDays(7);
        var thirtyDays = utcNow.AddDays(30);
        return View(new PointsExpiryVm
        {
            AvailablePoints = user.Points,
            ExpiringIn7Days = rows.Where(x => x.ExpiresAt <= sevenDays).Sum(x => x.RemainingPoints),
            ExpiringIn30Days = rows.Where(x => x.ExpiresAt <= thirtyDays).Sum(x => x.RemainingPoints),
            Rows = rows
        });
    }
}
