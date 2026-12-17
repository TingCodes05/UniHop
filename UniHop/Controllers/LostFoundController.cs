using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using UniHop.Data;
using UniHop.Models;
using UniHop.Services;

namespace UniHop.Controllers;

[Authorize(Roles = "Passenger,Driver,Admin")]
public class LostFoundController(
    LostFoundService service,
    UniHopDb db,
    LostFoundImageStore imageStore) : Controller
{
    private int? CurrentUserId
    {
        get
        {
            string? value = User.FindFirstValue(
                ClaimTypes.NameIdentifier);

            return int.TryParse(value, out int id)
                ? id
                : null;
        }
    }

    private bool IsAdmin => User.IsInRole("Admin");

    private bool IsPassengerOrDriver =>
        User.IsInRole("Passenger") ||
        User.IsInRole("Driver");

    // =========================================================
    // REPORT LIST
    // =========================================================

    [HttpGet]
    public async Task<IActionResult> Index(
        string? search,
        string? type,
        string? category,
        string? status,
        bool mine = false)
    {
        if (CurrentUserId is not int userId)
        {
            return Challenge();
        }

        var model = await service.GetIndexAsync(
            userId,
            search,
            type,
            category,
            status,
            mine,
            IsAdmin);

        Response.Headers.CacheControl = "private, no-store";
        return View(model);
    }

    // =========================================================
    // EXPORT CSV
    // =========================================================

    [HttpGet]
    public async Task<IActionResult> ExportCsv(
        string? search,
        string? type,
        string? category,
        string? status,
        bool mine = false)
    {
        if (CurrentUserId is not int userId)
        {
            return Challenge();
        }

        byte[] csv = await service.ExportReportsCsvAsync(
            userId,
            search,
            type,
            category,
            status,
            IsAdmin,
            mine);

        string fileName =
            $"UniHop_LostFound_Reports_{DateTime.UtcNow:yyyyMMdd_HHmmss}.csv";

        Response.Headers.CacheControl = "no-store";
        Response.Headers["X-Content-Type-Options"] = "nosniff";

        return File(
            csv,
            "text/csv; charset=utf-8",
            fileName);
    }

    // =========================================================
    // REPORT DETAILS
    // =========================================================

    [HttpGet]
    public async Task<IActionResult> Details(int id)
    {
        if (CurrentUserId is not int userId)
        {
            return Challenge();
        }

        var model = await service.GetDetailsAsync(
            id,
            userId,
            IsAdmin);

        if (model is null)
        {
            return NotFound();
        }

        Response.Headers.CacheControl = "private, no-store";
        return View(model);
    }

    // =========================================================
    // CREATE REPORT
    // =========================================================

    [HttpGet]
    public IActionResult Create()
    {
        if (!IsPassengerOrDriver || IsAdmin) return Forbid();
        return View(new LostFoundReportFormVm());
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(
        LostFoundReportFormVm model)
    {
        if (!IsPassengerOrDriver || IsAdmin) return Forbid();
        if (CurrentUserId is not int userId)
        {
            return Challenge();
        }

        if (model.Image is null || model.Image.Length == 0)
        {
            ModelState.AddModelError(
                nameof(model.Image),
                "Please upload a photo of the item.");
        }

        if (model.Image is not null &&
            model.Image.Length > LostFoundImageStore.MaxUploadBytes)
        {
            ModelState.AddModelError(
                nameof(model.Image),
                "The item photo must not exceed 5 MB.");
        }

        if (!ModelState.IsValid)
        {
            return View(model);
        }

        try
        {
            int reportId = await service.CreateReportAsync(
                userId,
                model);

            TempData["Success"] =
                "Your Lost & Found report has been published successfully.";

            return RedirectToAction(
                nameof(Details),
                new { id = reportId });
        }
        catch (InvalidOperationException ex)
        {
            ModelState.AddModelError(
                string.Empty,
                ex.Message);

            return View(model);
        }
        catch (DbUpdateException)
        {
            ModelState.AddModelError(
                string.Empty,
                "Your report could not be saved. Please try again.");

            return View(model);
        }
    }

    // =========================================================
    // EDIT REPORT
    // =========================================================

    [HttpGet]
    public async Task<IActionResult> Edit(int id)
    {
        if (!IsPassengerOrDriver || IsAdmin) return Forbid();
        if (CurrentUserId is not int userId)
        {
            return Challenge();
        }

        var details = await service.GetDetailsAsync(
            id,
            userId,
            IsAdmin);

        if (details is null)
        {
            return NotFound();
        }

        if (!details.CanEdit)
        {
            return Forbid();
        }

        var report = details.Report;

        var model = new LostFoundReportFormVm
        {
            Id = report.Id,
            Type = report.Type,
            ItemName = report.ItemName,
            Category = report.Category,
            Description = report.Description,
            Location = report.Location,
            IncidentDate = report.IncidentDate
        };

        return View(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(
        int id,
        LostFoundReportFormVm model)
    {
        if (!IsPassengerOrDriver || IsAdmin) return Forbid();
        if (CurrentUserId is not int userId)
        {
            return Challenge();
        }

        if (id != model.Id)
        {
            return BadRequest();
        }

        if (model.Image is not null &&
            model.Image.Length > LostFoundImageStore.MaxUploadBytes)
        {
            ModelState.AddModelError(
                nameof(model.Image),
                "The replacement photo must not exceed 5 MB.");
        }

        if (!ModelState.IsValid)
        {
            return View(model);
        }

        try
        {
            bool updated = await service.UpdateReportAsync(
                id,
                userId,
                model);

            if (!updated)
            {
                return Forbid();
            }

            TempData["Success"] =
                "Your report has been updated successfully.";

            return RedirectToAction(
                nameof(Details),
                new { id });
        }
        catch (InvalidOperationException ex)
        {
            ModelState.AddModelError(
                string.Empty,
                ex.Message);

            return View(model);
        }
        catch (DbUpdateException)
        {
            ModelState.AddModelError(
                string.Empty,
                "Your report could not be updated. Please try again.");

            return View(model);
        }
    }

    // =========================================================
    // CLOSE REPORT
    // =========================================================

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Close(int id)
    {
        if (!IsPassengerOrDriver || IsAdmin) return Forbid();
        if (CurrentUserId is not int userId)
        {
            return Challenge();
        }

        bool closed = await service.CloseReportAsync(id, userId);

        TempData[closed ? "Success" : "Error"] = closed
            ? "The report has been closed."
            : "The report could not be closed. Please check its current status.";

        return RedirectToAction(
            nameof(Details),
            new { id });
    }

    // =========================================================
    // PRIVATE REPORT IMAGE
    // =========================================================

    [HttpGet]
    public async Task<IActionResult> Image(int id)
    {
        if (CurrentUserId is not int userId)
        {
            return Challenge();
        }

        // Check report visibility before returning its private image.
        var details = await service.GetDetailsAsync(
            id,
            userId,
            IsAdmin);

        if (details is null)
        {
            return NotFound();
        }

        var result = await service.GetImageAsync(id);

        if (result.Data is null ||
            result.ContentType is null)
        {
            return NotFound();
        }

        Response.Headers.CacheControl = "private, no-store";
        Response.Headers["X-Content-Type-Options"] = "nosniff";

        return File(
            result.Data,
            result.ContentType);
    }

    // =========================================================
    // SUBMIT CLAIM - DISPLAY FORM
    // =========================================================

    [HttpGet]
    public async Task<IActionResult> Claim(int id)
    {
        if (!IsPassengerOrDriver || IsAdmin) return Forbid();
        if (CurrentUserId is not int userId)
        {
            return Challenge();
        }

        var details = await service.GetDetailsAsync(
            id,
            userId,
            IsAdmin);

        if (details is null)
        {
            return NotFound();
        }

        if (!details.CanClaim)
        {
            return Forbid();
        }

        return View(new LostFoundClaimCreateVm
        {
            ReportId = id
        });
    }

    // =========================================================
    // SUBMIT CLAIM - SAVE
    // =========================================================

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Claim(
        LostFoundClaimCreateVm model)
    {
        if (!IsPassengerOrDriver || IsAdmin) return Forbid();
        if (CurrentUserId is not int userId)
        {
            return Challenge();
        }

        // Recheck permission on POST.
        // This prevents users from bypassing the GET form.
        var details = await service.GetDetailsAsync(
            model.ReportId,
            userId,
            IsAdmin);

        if (details is null)
        {
            return NotFound();
        }

        if (!details.CanClaim)
        {
            return Forbid();
        }

        if (model.ProofImage is not null &&
            model.ProofImage.Length > LostFoundImageStore.MaxUploadBytes)
        {
            ModelState.AddModelError(
                nameof(model.ProofImage),
                "The proof photo must not exceed 5 MB.");
        }

        if (!ModelState.IsValid)
        {
            return View(model);
        }

        try
        {
            int recoveryId = await service.SubmitClaimAsync(userId, model);
            TempData["Success"] = "Your claim was submitted. Verify ownership and arrange handover directly in the chat.";
            return RedirectToAction("Index", "LostFoundChat", new { id = recoveryId });
        }
        catch (InvalidOperationException ex)
        {
            ModelState.AddModelError(
                string.Empty,
                ex.Message);

            return View(model);
        }
        catch (DbUpdateException)
        {
            ModelState.AddModelError(
                string.Empty,
                "Your claim could not be saved. Please try again.");

            return View(model);
        }
    }

    // =========================================================
    // PRIVATE CLAIM PROOF IMAGE
    // Only Admin, claimant and report owner can view it.
    // =========================================================

    [HttpGet]
    public async Task<IActionResult> ClaimProofImage(int id)
    {
        if (CurrentUserId is not int userId)
        {
            return Challenge();
        }

        var result = await service.GetClaimProofImageAsync(
            id,
            userId,
            IsAdmin);

        if (result.Data is null ||
            result.ContentType is null)
        {
            // Return the same response for missing images
            // and unauthorized requests.
            return NotFound();
        }

        Response.Headers.CacheControl = "private, no-store";
        Response.Headers["X-Content-Type-Options"] = "nosniff";

        return File(
            result.Data,
            result.ContentType);
    }

    // =========================================================
    // MY CLAIMS
    // =========================================================

    [HttpGet]
    public async Task<IActionResult> MyClaims()
    {
        if (!IsPassengerOrDriver || IsAdmin) return Forbid();
        if (CurrentUserId is not int userId)
        {
            return Challenge();
        }

        var claims = await service.GetMyClaimsAsync(userId);

        return View(claims);
    }

    // =========================================================
// MY CHATS
// Displays existing recovery conversations for the user.
// =========================================================

    [HttpGet]
    public async Task<IActionResult> MyChats()
    {
        if (!IsAdmin && !IsPassengerOrDriver) return Forbid();
        if (CurrentUserId is not int userId) return Challenge();
        await service.ExpireReportsAsync();
        var chats = await service.GetChatsAsync(userId, IsAdmin);
        Response.Headers.CacheControl = "private, no-store";
        return View(chats);
    }

    // =========================================================
    // ADMIN: ALL CLAIMS
    // =========================================================

    [HttpGet]
    public async Task<IActionResult> AdminClaims(
        string? status)
    {
        if (!IsAdmin)
        {
            return Forbid();
        }

        await service.ExpireReportsAsync();
        var claims = await service.GetAllClaimsAsync(status);

        ViewBag.Status = status;
        Response.Headers.CacheControl = "private, no-store";
        return View(claims);
    }

    // =========================================================
    // CONFIRM HANDOVER
    // Reporter and approved claimant must confirm separately.
    // =========================================================

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ConfirmHandover(int id)
    {
        if (!IsPassengerOrDriver || IsAdmin) return Forbid();
        if (CurrentUserId is not int userId)
        {
            return Challenge();
        }

        var handover = await db.LostFoundHandovers
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == id);

        if (handover is null)
        {
            return NotFound();
        }

        bool confirmed = await service.ConfirmHandoverAsync(
            id,
            userId);

        TempData[confirmed ? "Success" : "Error"] = confirmed
            ? "Your handover confirmation has been recorded."
            : "The handover could not be confirmed. Only the reporter and approved claimant can confirm it.";

        return RedirectToAction(
            nameof(Details),
            new { id = handover.ReportId });
    }

    // =========================================================
    // FOUND ITEM - DISPLAY FORM
    // Only Passenger and Driver can submit a found-item report.
    // =========================================================

    [HttpGet]
    public async Task<IActionResult> FoundItem(int id)
    {
        if (!IsPassengerOrDriver || IsAdmin)
        {
            return Forbid();
        }

        if (CurrentUserId is not int userId)
        {
            return Challenge();
        }

        var report = await db.LostFound
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == id);

        if (report is null ||
            report.Type != "Lost" ||
            report.Status is not ("Open" or "Under Review") ||
            report.ReporterId == userId ||
            (report.ExpiresAt.HasValue && report.ExpiresAt.Value <= DateTime.UtcNow) ||
            !await service.CanInteractAsync(report.ReporterId, userId))
        {
            return NotFound();
        }

        bool alreadySubmitted =
            await db.LostFoundRecoveries.AnyAsync(x =>
                x.ReportId == id &&
                x.FinderId == userId);

        if (alreadySubmitted)
        {
            TempData["Error"] =
                "You have already submitted a recovery report for this item.";

            return RedirectToAction(
                nameof(Details),
                new { id });
        }

        return View(new LostFoundRecoveryVm
        {
            ReportId = report.Id,
            ItemName = report.ItemName,
            Category = report.Category,
            Description = report.Description
        });
    }

    // =========================================================
    // FOUND ITEM - SAVE RECOVERY REPORT
    // =========================================================

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> FoundItem(
        LostFoundRecoveryVm model)
    {
        if (!IsPassengerOrDriver || IsAdmin)
        {
            return Forbid();
        }

        if (CurrentUserId is not int userId)
        {
            return Challenge();
        }

        await using var transaction = await db.Database.BeginTransactionAsync();
        var report = await db.LostFound
            .FirstOrDefaultAsync(x =>
                x.Id == model.ReportId);

        if (report is null ||
            report.Type != "Lost" ||
            report.Status is not ("Open" or "Under Review") ||
            report.ReporterId == userId ||
            (report.ExpiresAt.HasValue && report.ExpiresAt.Value <= DateTime.UtcNow) ||
            !await service.CanInteractAsync(report.ReporterId, userId))
        {
            return NotFound();
        }

        bool alreadySubmitted =
            await db.LostFoundRecoveries.AnyAsync(x =>
                x.ReportId == model.ReportId &&
                x.FinderId == userId);

        if (alreadySubmitted)
        {
            TempData["Error"] =
                "You have already submitted a recovery report for this item.";

            return RedirectToAction(
                nameof(Details),
                new { id = model.ReportId });
        }

        if (model.ProofImage is null ||
            model.ProofImage.Length <= 0)
        {
            ModelState.AddModelError(
                nameof(model.ProofImage),
                "Please upload a proof photo.");

            RestoreFoundItemDisplay(model, report);

            return View(model);
        }

        if (model.ProofImage.Length >
            LostFoundImageStore.MaxUploadBytes)
        {
            ModelState.AddModelError(
                nameof(model.ProofImage),
                "The proof photo must not exceed 5 MB.");

            RestoreFoundItemDisplay(model, report);

            return View(model);
        }

        if (!ModelState.IsValid)
        {
            RestoreFoundItemDisplay(model, report);

            return View(model);
        }

        string? imageKey = null;

        try
        {
            imageKey = await imageStore.SaveAsync(
                model.ProofImage);

            var recovery = new LostFoundRecovery
            {
                ReportId = report.Id,
                FinderId = userId,
                OwnerId = report.ReporterId,
                ProofImageKey = imageKey,
                Status = "Pending",
                CreatedAt = DateTime.UtcNow
            };

            db.LostFoundRecoveries.Add(recovery);
            report.Status = "Under Review";
            db.LostFoundActivities.Add(new LostFoundActivity
            {
                ReportId = report.Id, ActorId = userId, Action = "Recovery Chat Opened",
                Details = "A finder submitted proof and opened a direct conversation.", CreatedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
            await transaction.CommitAsync();

            TempData["Success"] =
                "Your found-item report has been submitted. You can now contact the owner.";

            return RedirectToAction(
                "Index",
                "LostFoundChat",
                new { id = recovery.Id });
        }
        catch (InvalidOperationException ex)
        {
            await TryDeleteUploadedImageAsync(imageKey);

            ModelState.AddModelError(
                string.Empty,
                ex.Message);

            RestoreFoundItemDisplay(model, report);

            return View(model);
        }
        catch (DbUpdateException)
        {
            await TryDeleteUploadedImageAsync(imageKey);

            ModelState.AddModelError(
                string.Empty,
                "The recovery report could not be saved. It may already have been submitted. Please refresh and try again.");

            RestoreFoundItemDisplay(model, report);

            return View(model);
        }
    }

    // =========================================================
    // SAFE UPLOAD CLEANUP
    // Avoid masking the original database/upload error.
    // =========================================================

    private async Task TryDeleteUploadedImageAsync(
        string? imageKey)
    {
        if (string.IsNullOrWhiteSpace(imageKey))
        {
            return;
        }

        try
        {
            await imageStore.DeleteAsync(imageKey);
        }
        catch (IOException)
        {
            // Keep the original operation error.
        }
        catch (UnauthorizedAccessException)
        {
            // Keep the original operation error.
        }
        catch (InvalidOperationException)
        {
            // Keep the original operation error.
        }
    }

    // =========================================================
    // RESTORE FOUND-ITEM FORM DISPLAY DATA
    // =========================================================

    private static void RestoreFoundItemDisplay(
        LostFoundRecoveryVm model,
        LostFoundReport report)
    {
        model.ItemName = report.ItemName;
        model.Category = report.Category;
        model.Description = report.Description;
    }
}