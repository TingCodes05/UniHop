using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using UniHop.Data;
using UniHop.Models;
using UniHop.Services;

namespace UniHop.Controllers;

[Authorize]
public class LostFoundController(LostFoundService service, UniHopDb db, LostFoundImageStore imageStore) : Controller
{
    private int? CurrentUserId
    {
        get
        {
            string? value = User.FindFirstValue(ClaimTypes.NameIdentifier);
            return int.TryParse(value, out int id) ? id : null;
        }
    }

    private bool IsAdmin => User.IsInRole("Admin");

    // =====================================================
    // REPORT LIST
    // =====================================================

    [HttpGet]
    public async Task<IActionResult> Index(
        string? search,
        string? type,
        string? category,
        string? status,
        bool mine = false)
    {
        if (CurrentUserId is not int userId)
            return Challenge();

        var model = await service.GetIndexAsync(
            userId,
            search,
            type,
            category,
            status,
            mine,
            IsAdmin);

        return View(model);
    }

    // =====================================================
    // EXPORT REPORTS TO CSV
    // =====================================================

    [HttpGet]
    public async Task<IActionResult> ExportCsv(
        string? search,
        string? type,
        string? category,
        string? status,
        bool mine = false)
    {
        if (CurrentUserId is not int userId)
            return Challenge();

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

        return File(
            csv,
            "text/csv; charset=utf-8",
            fileName);
    }

    // =====================================================
    // REPORT DETAILS
    // =====================================================

    [HttpGet]
    public async Task<IActionResult> Details(int id)
    {
        if (CurrentUserId is not int userId)
            return Challenge();

        var model = await service.GetDetailsAsync(id, userId, IsAdmin);

        if (model is null)
            return NotFound();

        return View(model);
    }

    // =====================================================
    // CREATE REPORT
    // =====================================================

    [HttpGet]
    public IActionResult Create()
    {
        return View(new LostFoundReportFormVm());
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(LostFoundReportFormVm model)
    {
        if (CurrentUserId is not int userId)
            return Challenge();

        if (model.Image == null || model.Image.Length == 0)
        {
            ModelState.AddModelError(
                nameof(model.Image),
                "An item photo is required."
            );
        }

        if (!ModelState.IsValid)
            return View(model);

        try
        {
            int reportId = await service.CreateReportAsync(userId, model);

            TempData["Success"] =
                "Your Lost & Found report has been published.";

            return RedirectToAction(nameof(Details), new { id = reportId });
        }
        catch (InvalidOperationException ex)
        {
            ModelState.AddModelError(string.Empty, ex.Message);
            return View(model);
        }
    }

    // =====================================================
    // EDIT REPORT
    // =====================================================

    [HttpGet]
    public async Task<IActionResult> Edit(int id)
    {
        if (CurrentUserId is not int userId)
            return Challenge();

        var details = await service.GetDetailsAsync(id, userId, IsAdmin);

        if (details is null)
            return NotFound();

        if (!details.CanEdit)
            return Forbid();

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
        if (CurrentUserId is not int userId)
            return Challenge();

        if (id != model.Id)
            return BadRequest();

        if (!ModelState.IsValid)
            return View(model);

        try
        {
            bool updated = await service.UpdateReportAsync(id, userId, model);

            if (!updated)
                return Forbid();

            TempData["Success"] = "Your report has been updated.";

            return RedirectToAction(nameof(Details), new { id });
        }
        catch (InvalidOperationException ex)
        {
            ModelState.AddModelError(string.Empty, ex.Message);
            return View(model);
        }
    }

    // =====================================================
    // CLOSE REPORT
    // =====================================================

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Close(int id)
    {
        if (CurrentUserId is not int userId)
            return Challenge();

        bool closed = await service.CloseReportAsync(id, userId, IsAdmin);

        TempData[closed ? "Success" : "Error"] = closed
            ? "The report has been closed."
            : "The report could not be closed.";

        return RedirectToAction(nameof(Details), new { id });
    }

    // =====================================================
    // PRIVATE REPORT IMAGE
    // =====================================================

    [HttpGet]
    public async Task<IActionResult> Image(int id)
    {
        if (CurrentUserId is null)
            return Challenge();

        var result = await service.GetImageAsync(id);

        if (result.Data is null || result.ContentType is null)
            return NotFound();

        return File(result.Data, result.ContentType);
    }

    // =====================================================
    // SUBMIT CLAIM
    // =====================================================

    [HttpGet]
    public async Task<IActionResult> Claim(int id)
    {
        if (CurrentUserId is not int userId)
            return Challenge();

        var details = await service.GetDetailsAsync(id, userId, IsAdmin);

        if (details is null)
            return NotFound();

        if (!details.CanClaim)
            return Forbid();

        return View(new LostFoundClaimCreateVm { ReportId = id });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Claim(LostFoundClaimCreateVm model)
    {
        if (CurrentUserId is not int userId)
            return Challenge();

        if (!ModelState.IsValid)
            return View(model);

        try
        {
            await service.SubmitClaimAsync(userId, model);

            TempData["Success"] =
                "Your claim has been submitted for review.";

            return RedirectToAction(nameof(MyClaims));
        }
        catch (InvalidOperationException ex)
        {
            ModelState.AddModelError(string.Empty, ex.Message);
            return View(model);
        }
    }

    // =====================================================
    // MY CLAIMS
    // =====================================================

    [HttpGet]
    public async Task<IActionResult> MyClaims()
    {
        if (CurrentUserId is not int userId)
            return Challenge();

        var claims = await service.GetMyClaimsAsync(userId);

        return View(claims);
    }

    // =====================================================
    // ADMIN: ALL CLAIMS
    // =====================================================

    [HttpGet]
    public async Task<IActionResult> AdminClaims(string? status)
    {
        if (!IsAdmin)
            return Forbid();

        var claims = await service.GetAllClaimsAsync(status);

        ViewBag.Status = status;

        return View(claims);
    }

    // =====================================================
    // ADMIN: REVIEW CLAIM - DISPLAY FORM
    // =====================================================

    [HttpGet]
    public async Task<IActionResult> ReviewClaim(int id)
    {
        if (!IsAdmin)
            return Forbid();

        var claims = await service.GetAllClaimsAsync();

        var claim = claims.FirstOrDefault(x => x.Id == id);

        if (claim is null)
            return NotFound();

        if (claim.Status != "Pending")
            return BadRequest("This claim has already been reviewed.");

        var model = new LostFoundClaimReviewVm
        {
            ClaimId = claim.Id,
            Status = "Approved"
        };

        ViewBag.ClaimDetails = claim.ClaimDetails;
        ViewBag.ProofDetails = claim.ProofDetails;
        ViewBag.ItemName = claim.ItemName;
        ViewBag.ClaimantName = claim.ClaimantName;

        return View(model);
    }

    // =====================================================
    // ADMIN: REVIEW CLAIM - SAVE DECISION
    // =====================================================

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ReviewClaim(
        int id,
        LostFoundClaimReviewVm model)
    {
        if (!IsAdmin)
            return Forbid();

        if (id != model.ClaimId)
            return BadRequest();

        if (!ModelState.IsValid)
        {
            TempData["Error"] =
                "Please provide a valid claim decision.";

            return RedirectToAction(nameof(AdminClaims));
        }

        if (CurrentUserId is not int adminId)
            return Challenge();

        try
        {
            bool reviewed = await service.ReviewClaimAsync(
                id, adminId, model);

            TempData[reviewed ? "Success" : "Error"] = reviewed
                ? "The claim has been reviewed."
                : "The claim could not be reviewed.";
        }
        catch (InvalidOperationException ex)
        {
            TempData["Error"] = ex.Message;
        }

        return RedirectToAction(nameof(AdminClaims));
    }

    // =====================================================
    // ADMIN: SCHEDULE HANDOVER
    // =====================================================

    [HttpGet]
    public IActionResult ScheduleHandover(int claimId)
    {
        if (!IsAdmin)
            return Forbid();

        return View(new LostFoundHandoverScheduleVm
        {
            ClaimId = claimId,
            ScheduledAt = DateTime.Now.AddDays(1)
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ScheduleHandover(
        LostFoundHandoverScheduleVm model)
    {
        if (!IsAdmin)
            return Forbid();

        if (!ModelState.IsValid)
            return View(model);

        if (CurrentUserId is not int adminId)
            return Challenge();

        try
        {
            await service.ScheduleHandoverAsync(
                model.ClaimId, adminId, model);

            TempData["Success"] =
                "The handover has been scheduled.";
        }
        catch (InvalidOperationException ex)
        {
            ModelState.AddModelError(string.Empty, ex.Message);
            return View(model);
        }

        return RedirectToAction(nameof(AdminClaims));
    }

    // =====================================================
    // CONFIRM HANDOVER
    // =====================================================

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ConfirmHandover(int id)
    {
        if (CurrentUserId is not int userId)
            return Challenge();

        bool confirmed = await service.ConfirmHandoverAsync(id, userId);

        TempData[confirmed ? "Success" : "Error"] = confirmed
            ? "Your handover confirmation has been recorded."
            : "The handover could not be confirmed.";

        return RedirectToAction(nameof(Index));
    }

    // =====================================================
    // ADMIN: CANCEL HANDOVER
    // =====================================================

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CancelHandover(int id)
    {
        if (!IsAdmin)
            return Forbid();

        if (CurrentUserId is not int adminId)
            return Challenge();

        bool cancelled = await service.CancelHandoverAsync(id, adminId);

        TempData[cancelled ? "Success" : "Error"] = cancelled
            ? "The handover has been cancelled."
            : "The handover could not be cancelled.";

        return RedirectToAction(nameof(AdminClaims));
    }
    [HttpGet]
    public async Task<IActionResult> FoundItem(int id)
    {
        if (CurrentUserId is not int userId)
            return Challenge();

        var report = await db.LostFound
            .FirstOrDefaultAsync(x => x.Id == id);

        if (report == null ||
            report.Type != "Lost" ||
            report.Status != "Open" ||
            report.ReporterId == userId)
        {
            return NotFound();
        }

        return View(new LostFoundRecoveryVm
        {
            ReportId = id
        });
    }
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> FoundItem(
    LostFoundRecoveryVm model)
    {
        if (CurrentUserId is not int userId)
            return Challenge();

        var report = await db.LostFound
            .FirstOrDefaultAsync(x =>
                x.Id == model.ReportId);

        if (report == null ||
            report.Type != "Lost" ||
            report.Status != "Open" ||
            report.ReporterId == userId)
        {
            return NotFound();
        }

        if (model.ProofImage == null ||
            model.ProofImage.Length == 0)
        {
            ModelState.AddModelError(
                nameof(model.ProofImage),
                "Please upload a proof photo."
            );

            return View(model);
        }

        try
        {
            string imageKey = await imageStore.SaveAsync(
                model.ProofImage
            );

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

            await db.SaveChangesAsync();

            return RedirectToAction(
                "Index",
                "LostFoundChat",
                new { id = recovery.Id }
            );
        }
        catch (InvalidOperationException ex)
        {
            ModelState.AddModelError(
                nameof(model.ProofImage),
                ex.Message
            );

            return View(model);
        }
    }
}