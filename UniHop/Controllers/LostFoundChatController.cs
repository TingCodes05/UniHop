using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using UniHop.Data;
using UniHop.Models;
using UniHop.Services;

namespace UniHop.Controllers;

[Authorize(Roles = "Driver,Passenger,Admin")]
[Route("lost-found-chat")]
public sealed class LostFoundChatController(
    UniHopDb db, LostFoundImageStore imageStore, RideAlertDelivery delivery,
    LostFoundService service) : Controller
{
    private int CurrentUserId => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out int id) ? id : 0;
    private bool IsAdmin => User.IsInRole("Admin");
    private bool IsParticipantRole => !IsAdmin && (User.IsInRole("Driver") || User.IsInRole("Passenger"));

    // Admin can inspect any conversation; only its two participants can act.
    private Task<LostFoundRecovery?> AuthorizedRecovery(int id, bool allowAdmin = false)
    {
        if (CurrentUserId <= 0) return Task.FromResult<LostFoundRecovery?>(null);
        return db.LostFoundRecoveries.FirstOrDefaultAsync(x => x.Id == id &&
            ((allowAdmin && IsAdmin) || x.FinderId == CurrentUserId || x.OwnerId == CurrentUserId));
    }

    private async Task<bool> CanAct(LostFoundRecovery recovery, LostFoundReport report) =>
        IsParticipantRole &&
        (recovery.FinderId == CurrentUserId || recovery.OwnerId == CurrentUserId) &&
        recovery.Status == "Pending" &&
        (report.Status is "Open" or "Under Review" or "Matched") &&
        (!report.ExpiresAt.HasValue || report.ExpiresAt.Value > DateTime.UtcNow || report.Status == "Matched") &&
        await service.CanInteractAsync(recovery.FinderId, recovery.OwnerId) &&
        !await db.LostFoundHandovers.AnyAsync(h => h.ReportId == report.Id && h.Status == "Scheduled");

    private void PrivateResponse()
    {
        Response.Headers.CacheControl = "private, no-store";
        Response.Headers.Pragma = "no-cache";
    }

    private async Task<LostFoundClaim?> RelatedClaim(LostFoundRecovery recovery, LostFoundReport report, bool noTracking = false)
    {
        int claimantId = report.Type == "Found" ? recovery.OwnerId : recovery.FinderId;
        var query = noTracking ? db.LostFoundClaims.AsNoTracking() : db.LostFoundClaims.AsQueryable();
        return await query.Where(c => c.ReportId == report.Id && c.ClaimantId == claimantId)
            .OrderByDescending(c => c.Id).FirstOrDefaultAsync();
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> Index(int id)
    {
        await service.ExpireReportsAsync();
        var recovery = await AuthorizedRecovery(id, allowAdmin: true);
        if (recovery is null) return NotFound();
        var report = await db.LostFound.AsNoTracking().FirstOrDefaultAsync(x => x.Id == recovery.ReportId);
        if (report is null) return NotFound();
        var parties = await db.Users.AsNoTracking()
            .Where(x => x.Id == recovery.FinderId || x.Id == recovery.OwnerId).ToListAsync();
        var finder = parties.FirstOrDefault(x => x.Id == recovery.FinderId);
        var owner = parties.FirstOrDefault(x => x.Id == recovery.OwnerId);
        bool canAct = await CanAct(recovery, report);
        ViewBag.RecoveryId = recovery.Id;
        ViewBag.ReportId = report.Id;
        ViewBag.ItemName = report.ItemName;
        ViewBag.FinderName = finder?.FullName ?? "Finder";
        ViewBag.OwnerName = owner?.FullName ?? "Owner";
        ViewBag.FinderRole = finder?.Role ?? "";
        ViewBag.OwnerRole = owner?.Role ?? "";
        ViewBag.ProofImageUrl = string.IsNullOrWhiteSpace(recovery.ProofImageKey)
            ? null : $"/lost-found-chat/{recovery.Id}/proof";
        ViewBag.IsFinder = CurrentUserId == recovery.FinderId;
        ViewBag.IsAdmin = IsAdmin;
        ViewBag.CanAct = canAct;
        ViewBag.CanDecline = canAct && report.ReporterId == CurrentUserId;
        ViewBag.FinderConfirmedAt = recovery.FinderConfirmedAt;
        ViewBag.OwnerConfirmedAt = recovery.OwnerConfirmedAt;
        ViewBag.RecoveryStatus = recovery.Status;
        ViewBag.ReportStatus = report.Status;
        ViewBag.CreatedAt = recovery.CreatedAt;
        ViewBag.Claim = await RelatedClaim(recovery, report, noTracking: true);
        if (IsAdmin || report.ReporterId == CurrentUserId)
        {
            ViewBag.RecordedDate = report.IncidentDate;
            ViewBag.RecordedLocation = report.Location;
        }
        PrivateResponse();
        return View();
    }

    [HttpGet("{id:int}/messages")]
    public async Task<IActionResult> Messages(int id)
    {
        var recovery = await AuthorizedRecovery(id, allowAdmin: true);
        if (recovery is null) return NotFound();
        var messages = new List<object>();
        var connection = db.Database.GetDbConnection();
        bool openedHere = connection.State != System.Data.ConnectionState.Open;
        if (openedHere) await connection.OpenAsync();
        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = """
                SELECT m.Id, m.SenderId, m.Message, m.SentUtc, u.FullName, u.Role
                FROM UniHopLostFoundChatMessages m
                JOIN Users u ON u.Id = m.SenderId
                WHERE m.RecoveryId = @rid
                ORDER BY m.Id DESC
                """ + (IsAdmin ? "" : db.Database.IsSqlServer()
                    ? " OFFSET 0 ROWS FETCH NEXT 100 ROWS ONLY" : " LIMIT 100");
            AddParameter(command, "@rid", id);
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                messages.Add(new
                {
                    id = Convert.ToInt64(reader.GetValue(0)),
                    mine = !IsAdmin && Convert.ToInt32(reader.GetValue(1)) == CurrentUserId,
                    content = reader.GetString(2),
                    at = Convert.ToString(reader.GetValue(3)) ?? "",
                    sender = reader.GetString(4),
                    role = reader.GetString(5)
                });
            }
        }
        finally { if (openedHere) await connection.CloseAsync(); }
        messages.Reverse();
        PrivateResponse();
        return Json(messages);
    }

    [HttpGet("{id:int}/state")]
    public async Task<IActionResult> State(int id)
    {
        await service.ExpireReportsAsync();
        var recovery = await AuthorizedRecovery(id, allowAdmin: true);
        if (recovery is null) return NotFound();
        var report = await db.LostFound.AsNoTracking().FirstOrDefaultAsync(x => x.Id == recovery.ReportId);
        if (report is null) return NotFound();
        PrivateResponse();
        return Json(new { recoveryStatus = recovery.Status, reportStatus = report.Status,
            finderConfirmed = recovery.FinderConfirmedAt.HasValue, ownerConfirmed = recovery.OwnerConfirmedAt.HasValue,
            canAct = await CanAct(recovery, report) });
    }

    [HttpPost("{id:int}/send"), ValidateAntiForgeryToken, Authorize(Roles = "Driver,Passenger")]
    public async Task<IActionResult> Send(int id, [FromForm] string? message)
    {
        if (!IsParticipantRole) return Forbid();
        message = message?.Trim();
        if (string.IsNullOrWhiteSpace(message) || message.Length > 1000)
            return BadRequest("Enter a message of up to 1000 characters.");
        await using var transaction = await db.Database.BeginTransactionAsync();
        var recovery = await AuthorizedRecovery(id);
        if (recovery is null) return NotFound();
        var report = await db.LostFound.FirstOrDefaultAsync(x => x.Id == recovery.ReportId);
        if (report is null || !await CanAct(recovery, report)) return Forbid();

        int recipientId = CurrentUserId == recovery.FinderId ? recovery.OwnerId : recovery.FinderId;
        await using (var command = db.Database.GetDbConnection().CreateCommand())
        {
            command.Transaction = transaction.GetDbTransaction();
            command.CommandText = db.Database.IsSqlServer()
                ? "INSERT INTO UniHopLostFoundChatMessages (RecoveryId,SenderId,Message,SentUtc) VALUES (@rid,@sender,@msg,SYSUTCDATETIME())"
                : "INSERT INTO UniHopLostFoundChatMessages (RecoveryId,SenderId,Message,SentUtc) VALUES (@rid,@sender,@msg,strftime('%Y-%m-%dT%H:%M:%fZ','now'))";
            AddParameter(command, "@rid", id);
            AddParameter(command, "@sender", CurrentUserId);
            AddParameter(command, "@msg", message);
            await command.ExecuteNonQueryAsync();
        }
        db.RideAlerts.Add(RideAlertDelivery.New(recipientId, -id, "LostFoundMessage",
            User.Identity?.Name ?? "UniHop user", message));
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        await delivery.Changed(new[] { recipientId });
        return Ok(new { success = true });
    }

    [HttpGet("{id:int}/proof")]
    public async Task<IActionResult> Proof(int id)
    {
        var recovery = await AuthorizedRecovery(id, allowAdmin: true);
        if (recovery is null) return NotFound();
        var result = await imageStore.GetAsync(recovery.ProofImageKey);
        if (result.Data is null || result.ContentType is null) return NotFound();
        PrivateResponse();
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return File(result.Data, result.ContentType);
    }

    [HttpPost("{id:int}/confirm"), ValidateAntiForgeryToken, Authorize(Roles = "Driver,Passenger")]
    public async Task<IActionResult> Confirm(int id)
    {
        if (!IsParticipantRole) return Forbid();
        await using var transaction = await db.Database.BeginTransactionAsync();
        var recovery = await AuthorizedRecovery(id);
        if (recovery is null) return NotFound();
        var report = await db.LostFound.FirstOrDefaultAsync(x => x.Id == recovery.ReportId);
        if (report is null || !await CanAct(recovery, report)) return Forbid();

        DateTime now = DateTime.UtcNow;
        bool finder = CurrentUserId == recovery.FinderId;
        if ((finder && recovery.FinderConfirmedAt.HasValue) || (!finder && recovery.OwnerConfirmedAt.HasValue))
        {
            TempData["Success"] = "Your confirmation was already recorded.";
            return RedirectToAction(nameof(Index), new { id });
        }
        if (finder) recovery.FinderConfirmedAt = now;
        else recovery.OwnerConfirmedAt = now;

        bool complete = recovery.FinderConfirmedAt.HasValue && recovery.OwnerConfirmedAt.HasValue;
        var claim = await RelatedClaim(recovery, report);
        if (complete)
        {
            recovery.Status = "Completed";
            report.Status = "Returned";
            report.ClosedAt = now;
            if (claim != null)
            {
                claim.Status = "Completed";
                claim.UpdatedAt = now;
                claim.ReviewNote = "Both parties confirmed the item return.";
            }
            // The same item cannot be returned to two different claimants.
            var otherChats = await db.LostFoundRecoveries
                .Where(x => x.ReportId == report.Id && x.Id != recovery.Id && x.Status == "Pending").ToListAsync();
            foreach (var other in otherChats) other.Status = "Cancelled";
            var otherClaims = await db.LostFoundClaims
                .Where(x => x.ReportId == report.Id && (x.Status == "Pending" || x.Status == "Approved")).ToListAsync();
            foreach (var other in otherClaims.Where(x => claim == null || x.Id != claim.Id))
            {
                other.Status = "Cancelled";
                other.UpdatedAt = now;
                other.ReviewNote = "The item was returned in another conversation.";
            }
        }
        db.LostFoundActivities.Add(new LostFoundActivity
        {
            ReportId = report.Id, ClaimId = claim?.Id, ActorId = CurrentUserId,
            Action = complete ? "Item Successfully Returned" : finder ? "Finder Confirmed Return" : "Owner Confirmed Return",
            Details = complete ? "Both parties confirmed item return." : "One participant confirmed the handover.",
            CreatedAt = now
        });
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        TempData["Success"] = complete ? "Both parties confirmed. The item is marked as returned."
            : "Your confirmation was recorded. Waiting for the other party.";
        return RedirectToAction(nameof(Index), new { id });
    }

    // Only the person who posted the report may decline a false or unrelated match.
    [HttpPost("{id:int}/decline"), ValidateAntiForgeryToken, Authorize(Roles = "Driver,Passenger")]
    public async Task<IActionResult> Decline(int id)
    {
        if (!IsParticipantRole) return Forbid();
        await using var transaction = await db.Database.BeginTransactionAsync();
        var recovery = await AuthorizedRecovery(id);
        if (recovery is null) return NotFound();
        var report = await db.LostFound.FirstOrDefaultAsync(x => x.Id == recovery.ReportId);
        if (report is null || report.ReporterId != CurrentUserId || !await CanAct(recovery, report))
            return Forbid();
        recovery.Status = "Rejected";
        var claim = await RelatedClaim(recovery, report);
        var now = DateTime.UtcNow;
        if (claim != null)
        {
            claim.Status = "Rejected";
            claim.UpdatedAt = now;
            claim.ReviewNote = "The report poster declined this match.";
        }
        bool otherActive = await db.LostFoundRecoveries.AnyAsync(x =>
            x.ReportId == report.Id && x.Id != id && x.Status == "Pending");
        if (!otherActive && (report.Status is "Open" or "Under Review" or "Matched")) report.Status = "Open";
        db.LostFoundActivities.Add(new LostFoundActivity
        {
            ReportId = report.Id, ClaimId = claim?.Id, ActorId = CurrentUserId,
            Action = "Match Declined", Details = "The report poster declined this conversation.", CreatedAt = now
        });
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        TempData["Success"] = "The match was declined. The conversation remains available as a record.";
        return RedirectToAction(nameof(Index), new { id });
    }

    private static void AddParameter(System.Data.Common.DbCommand command, string name, object value)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value;
        command.Parameters.Add(parameter);
    }
}
