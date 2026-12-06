using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using UniHop.Data;
using UniHop.Models;
using UniHop.Services;

namespace UniHop.Controllers;

[Authorize(Roles = "Admin")]
public sealed class AdminWithdrawalsController(UniHopDb db, WalletWithdrawalService withdrawals) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index()
    {
        if (!db.Database.IsSqlite())
        {
            TempData["Error"] = "Withdrawal management currently requires the SQLite ledger.";
            return View(new List<WalletWithdrawal>());
        }

        var requests = withdrawals.GetRequests();
        var driverIds = requests.Select(request => request.DriverId).Distinct().ToArray();
        if (driverIds.Length > 0)
        {
            var driverNames = await db.Users.AsNoTracking()
                .Where(user => driverIds.Contains(user.Id))
                .ToDictionaryAsync(user => user.Id, user => user.FullName);

            foreach (var request in requests)
                request.DriverName = driverNames.TryGetValue(request.DriverId, out var name)
                    ? name : $"Driver #{request.DriverId}";
        }
        return View(requests);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Update([FromForm] long id,
        [FromForm(Name = "action")] string? operation, [FromForm] string? note)
    {
        if (!db.Database.IsSqlite())
        {
            TempData["Error"] = "Withdrawal management currently requires the SQLite ledger.";
            return RedirectToAction(nameof(Index));
        }

        // Bind the submitted action field, not the MVC route's action value.
        if (!ModelState.IsValid || id <= 0 || operation is not ("Approve" or "Reject" or "MarkTransferred"))
        {
            TempData["Error"] = "Invalid withdrawal request or operation.";
            return RedirectToAction(nameof(Index));
        }

        if (operation == "MarkTransferred" && (string.IsNullOrWhiteSpace(note) || note.Trim().Length > 200))
        {
            TempData["Error"] = "Enter a valid manual bank transfer reference (maximum 200 characters).";
            return RedirectToAction(nameof(Index));
        }

        var updated = await withdrawals.UpdateStatusAsync(id, operation, note ?? "");
        if (!updated)
        {
            TempData["Error"] = "The withdrawal request was not found or its status has already changed. Please review the current status.";
        }
        else
        {
            TempData["Toast"] = operation switch
            {
                "Approve" => "Withdrawal request approved. No bank transfer has been made by UniHop.",
                "Reject" => "Withdrawal request rejected.",
                _ => "Manual bank transfer recorded. UniHop has not initiated a bank transfer."
            };
        }
        return RedirectToAction(nameof(Index));
    }
}
