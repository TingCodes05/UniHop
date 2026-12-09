using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using UniHop.Data;
using UniHop.Models;

namespace UniHop.Controllers;

[Authorize(Roles = "Passenger")]
public class PointsExpiryController(UniHopDb db) : Controller
{
    private int CurrentUserId =>
        int.TryParse(
            User.FindFirstValue(ClaimTypes.NameIdentifier),
            out var id) ? id : 0;

    [HttpGet]
    public async Task<IActionResult> Index()
    {
        var userId = CurrentUserId;

        if (userId <= 0)
            return RedirectToAction("Login", "Account");

        var cancellationToken = HttpContext.RequestAborted;

        // The global PointsExpiryFilter synchronizes the user's points
        // before this action executes.

        var user = await db.Users
            .AsNoTracking()
            .FirstOrDefaultAsync(
                u => u.Id == userId,
                cancellationToken);

        if (user == null)
            return RedirectToAction("Login", "Account");

        var utcNow = DateTime.UtcNow;
        var sevenDaysLater = utcNow.AddDays(7);
        var thirtyDaysLater = utcNow.AddDays(30);
        var today = FinancePeriod.Today;

        // Retrieve the user's positive points batches that still
        // contain unused points.
        var ledger = await db.PointsLedger
            .AsNoTracking()
            .Where(p =>
                p.UserId == userId &&
                p.Delta > 0 &&
                p.RemainingPoints > 0 &&
                p.ExpiresAt.HasValue)
            .ToListAsync(cancellationToken);

        // Keep only points batches that have not expired.
        var activeBatches = ledger
            .Where(p => p.ExpiresAt!.Value > utcNow)
            .OrderBy(p => p.ExpiresAt)
            .ThenBy(p => p.Id)
            .ToList();

        // Calculate the total remaining points expiring
        // within the next 7 days.
        var expiringIn7Days = activeBatches
            .Where(p => p.ExpiresAt!.Value <= sevenDaysLater)
            .Sum(p => p.RemainingPoints);

        // Calculate the total remaining points expiring
        // within the next 30 days.
        // This includes points expiring within the next 7 days.
        var expiringIn30Days = activeBatches
            .Where(p => p.ExpiresAt!.Value <= thirtyDaysLater)
            .Sum(p => p.RemainingPoints);

        // Count rewards that the current passenger can redeem.
        // A reward must be active, available in stock,
        // not expired and affordable using the current points balance.
        var eligibleRewardItems = await db.Rewards
            .AsNoTracking()
            .CountAsync(
                reward =>
                    reward.Active &&
                    reward.Quantity > 0 &&
                    reward.ValidUntil >= today &&
                    (reward.OutletId == null || db.RewardOutlets.Any(o=>o.Id==reward.OutletId&&o.Active)) &&
                    reward.PointsRequired <= user.Points,
                cancellationToken);

        // Prepare the detailed points expiry schedule.
        var rows = activeBatches
            .Select(p =>
            {
                var expiresAt = p.ExpiresAt!.Value;

                return new PointsExpiryRowVm
                {
                    LedgerId = p.Id,
                    Reason = p.Reason,
                    EarnedAt = p.RecordedAt,
                    ExpiresAt = expiresAt,
                    RemainingPoints = p.RemainingPoints,
                    DaysLeft = Math.Max(
                        0,
                        (int)Math.Ceiling(
                            (expiresAt - utcNow).TotalDays))
                };
            })
            .OrderBy(p => p.ExpiresAt)
            .ThenBy(p => p.LedgerId)
            .ToList();

        // Build the ViewModel for the Points Expiry Alerts page.
        var model = new PointsExpiryVm
        {
            AvailablePoints = user.Points,
            ExpiringIn7Days = expiringIn7Days,
            ExpiringIn30Days = expiringIn30Days,
            EligibleRewardItems = eligibleRewardItems,
            Rows = rows
        };

        return View(model);
    }
}
