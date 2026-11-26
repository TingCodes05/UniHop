using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using UniHop.Data;
using UniHop.Services;

namespace UniHop.Controllers;

[Authorize(Roles = "Admin")]
public sealed class AdminWithdrawalsController(WalletWithdrawalService withdrawals, UniHopDb db) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index()
    {
        var rows = withdrawals.GetRequests();
        var names = await db.Users.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.FullName);
        foreach (var row in rows)
            row.DriverName = names.GetValueOrDefault(row.DriverId, "Driver #" + row.DriverId);
        return View(rows);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Update(long id, string action, string? note)
    {
        if (action == "MarkTransferred" && string.IsNullOrWhiteSpace(note))
        {
            TempData["Error"] = "Enter the manual bank transfer reference before marking Transferred.";
            return RedirectToAction(nameof(Index));
        }
        var success = await withdrawals.UpdateStatusAsync(id, action, note ?? "");
        TempData[success ? "Toast" : "Error"] = success
            ? "Withdrawal status updated. This records a manual action; no bank transfer was initiated by UniHop."
            : "Invalid state transition or request not found.";
        return RedirectToAction(nameof(Index));
    }
}
