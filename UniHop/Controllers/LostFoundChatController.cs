using System.Data;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using UniHop.Data;
using UniHop.Models;
using UniHop.Services;

namespace UniHop.Controllers;

[Authorize]
[Route("lost-found-chat")]
public sealed class LostFoundChatController(
    UniHopDb db,
    LostFoundImageStore imageStore,
    RideAlertDelivery delivery) : Controller
{
    private int CurrentUserId
    {
        get
        {
            return int.TryParse(
                User.FindFirstValue(ClaimTypes.NameIdentifier),
                out int id)
                ? id
                : 0;
        }
    }

    // =========================================================
    // RECOVERY ACCESS
    // Only the finder and original item owner can access a chat.
    // =========================================================

    private async Task<LostFoundRecovery?> AuthorizedRecovery(
        int recoveryId)
    {
        int userId = CurrentUserId;

        if (userId <= 0)
        {
            return null;
        }

        return await db.LostFoundRecoveries
            .FirstOrDefaultAsync(x =>
                x.Id == recoveryId &&
                (x.FinderId == userId ||
                 x.OwnerId == userId));
    }

    // =========================================================
    // OPEN CHAT
    // =========================================================

    [HttpGet("{id:int}")]
    public async Task<IActionResult> Index(int id)
    {
        var recovery = await AuthorizedRecovery(id);

        if (recovery is null)
        {
            return NotFound();
        }

        var report = await db.LostFound
            .AsNoTracking()
            .FirstOrDefaultAsync(x =>
                x.Id == recovery.ReportId);

        if (report is null)
        {
            return NotFound();
        }

        int otherUserId = CurrentUserId == recovery.FinderId
            ? recovery.OwnerId
            : recovery.FinderId;

        var otherUser = await db.Users
            .AsNoTracking()
            .FirstOrDefaultAsync(x =>
                x.Id == otherUserId);

        ViewBag.RecoveryId = recovery.Id;
        ViewBag.ItemName = report.ItemName;
        ViewBag.OtherParty = otherUser?.FullName ?? "UniHop User";
        ViewBag.ProofImageUrl =
            $"/lost-found-chat/{recovery.Id}/proof";

        ViewBag.IsFinder =
            CurrentUserId == recovery.FinderId;

        ViewBag.FinderConfirmed =
            recovery.FinderConfirmedAt is not null;

        ViewBag.OwnerConfirmed =
            recovery.OwnerConfirmedAt is not null;

        ViewBag.RecoveryStatus = recovery.Status;

        ViewBag.ChatCompleted =
            recovery.Status == "Completed";

        ViewBag.ReportStatus = report.Status;

        return View();
    }

    // =========================================================
    // RETRIEVE CHAT MESSAGES
    // Only the latest 100 messages are returned.
    // =========================================================

    [HttpGet("{id:int}/messages")]
    public async Task<IActionResult> Messages(int id)
    {
        var recovery = await AuthorizedRecovery(id);

        if (recovery is null)
        {
            return NotFound();
        }

        var messages = new List<object>();

        var connection = db.Database.GetDbConnection();

        bool openedHere = connection.State != ConnectionState.Open;

        if (openedHere)
        {
            await connection.OpenAsync();
        }

        try
        {
            await using var command = connection.CreateCommand();

            command.CommandText =
                "SELECT Id, SenderId, Message, SentUtc " +
                "FROM UniHopLostFoundChatMessages " +
                "WHERE RecoveryId = @rid " +
                "ORDER BY Id DESC " +
                (db.Database.IsSqlServer()
                    ? "OFFSET 0 ROWS FETCH NEXT 100 ROWS ONLY"
                    : "LIMIT 100");

            var parameter = command.CreateParameter();
            parameter.ParameterName = "@rid";
            parameter.Value = id;

            command.Parameters.Add(parameter);

            await using var reader =
                await command.ExecuteReaderAsync();

            while (await reader.ReadAsync())
            {
                messages.Add(new
                {
                    id = Convert.ToInt64(reader.GetValue(0)),
                    mine = Convert.ToInt32(reader.GetValue(1))
                        == CurrentUserId,
                    content = reader.GetString(2),
                    at = Convert.ToString(reader.GetValue(3)) ?? ""
                });
            }
        }
        finally
        {
            if (openedHere)
            {
                await connection.CloseAsync();
            }
        }

        messages.Reverse();

        Response.Headers.CacheControl = "no-store";
        Response.Headers.Pragma = "no-cache";

        return Json(messages);
    }

    // =========================================================
    // SEND MESSAGE
    // =========================================================

    [HttpPost("{id:int}/send")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Send(
        int id,
        [FromForm] string? message)
    {
        var recovery = await AuthorizedRecovery(id);

        if (recovery is null)
        {
            return NotFound();
        }

        if (recovery.Status == "Completed")
        {
            return BadRequest(
                "This conversation has been completed. New messages are disabled.");
        }

        message = message?.Trim();

        if (string.IsNullOrWhiteSpace(message))
        {
            return BadRequest(
                "Please enter a message.");
        }

        if (message.Length > 1000)
        {
            return BadRequest(
                "Messages cannot exceed 1000 characters.");
        }

        int senderId = CurrentUserId;

        int recipientId = senderId == recovery.FinderId
            ? recovery.OwnerId
            : recovery.FinderId;

        var connection = db.Database.GetDbConnection();

        bool openedHere = connection.State != ConnectionState.Open;

        if (openedHere)
        {
            await connection.OpenAsync();
        }

        try
        {
            await using var command = connection.CreateCommand();

            command.CommandText = db.Database.IsSqlServer()
                ? """
                  INSERT INTO UniHopLostFoundChatMessages
                      (RecoveryId, SenderId, Message, SentUtc)
                  VALUES
                      (@rid, @sender, @msg, SYSUTCDATETIME())
                  """
                : """
                  INSERT INTO UniHopLostFoundChatMessages
                      (RecoveryId, SenderId, Message, SentUtc)
                  VALUES
                      (@rid, @sender, @msg,
                       strftime('%Y-%m-%dT%H:%M:%fZ','now'))
                  """;

            AddParameter(command, "@rid", id);
            AddParameter(command, "@sender", senderId);
            AddParameter(command, "@msg", message);

            await command.ExecuteNonQueryAsync();
        }
        finally
        {
            if (openedHere)
            {
                await connection.CloseAsync();
            }
        }

        // Save a notification for the other conversation participant.
        db.RideAlerts.Add(
            RideAlertDelivery.New(
                recipientId,
                -id,
                "LostFoundMessage",
                User.Identity?.Name ?? "UniHop user",
                message));

        await db.SaveChangesAsync();

        // Notify the recipient's connected clients.
        await delivery.Changed(new[] { recipientId });

        return Ok(new
        {
            success = true
        });
    }

    // =========================================================
    // VIEW PROOF IMAGE
    // Only the finder and item owner can access the image.
    // =========================================================

    [HttpGet("{id:int}/proof")]
    public async Task<IActionResult> Proof(int id)
    {
        var recovery = await AuthorizedRecovery(id);

        if (recovery is null)
        {
            return NotFound();
        }

        var result = await imageStore.GetAsync(
            recovery.ProofImageKey);

        if (result.Data is null ||
            result.ContentType is null)
        {
            return NotFound();
        }

        Response.Headers.CacheControl = "private, no-store";
        Response.Headers.Pragma = "no-cache";

        return File(
            result.Data,
            result.ContentType);
    }

    // =========================================================
    // CONFIRM ITEM RETURN
    // Both parties must confirm before the report becomes Returned.
    // =========================================================

    [HttpPost("{id:int}/confirm")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Confirm(int id)
    {
        await using var transaction =
            await db.Database.BeginTransactionAsync();

        var recovery = await db.LostFoundRecoveries
            .FirstOrDefaultAsync(x =>
                x.Id == id &&
                (x.FinderId == CurrentUserId ||
                 x.OwnerId == CurrentUserId));

        if (recovery is null)
        {
            return NotFound();
        }

        if (recovery.Status == "Completed")
        {
            await transaction.RollbackAsync();

            TempData["Success"] =
                "The item return has already been completed.";

            return RedirectToAction(
                nameof(Index),
                new { id });
        }

        var report = await db.LostFound
            .FirstOrDefaultAsync(x =>
                x.Id == recovery.ReportId);

        if (report is null)
        {
            return NotFound();
        }

        if (report.Status == "Returned" ||
            report.Status == "Closed" ||
            report.Status == "Expired")
        {
            await transaction.RollbackAsync();

            TempData["Error"] =
                "This report is no longer available for return confirmation.";

            return RedirectToAction(
                nameof(Index),
                new { id });
        }

        DateTime now = DateTime.UtcNow;
        int actorId = CurrentUserId;

        string action;
        string details;

        if (actorId == recovery.FinderId)
        {
            if (recovery.FinderConfirmedAt is not null)
            {
                await transaction.RollbackAsync();

                TempData["Error"] =
                    "You have already confirmed the item handover.";

                return RedirectToAction(
                    nameof(Index),
                    new { id });
            }

            recovery.FinderConfirmedAt = now;

            action = "Finder Confirmed Return";
            details = "The finder confirmed handing over the item.";
        }
        else if (actorId == recovery.OwnerId)
        {
            if (recovery.OwnerConfirmedAt is not null)
            {
                await transaction.RollbackAsync();

                TempData["Error"] =
                    "You have already confirmed receiving the item.";

                return RedirectToAction(
                    nameof(Index),
                    new { id });
            }

            recovery.OwnerConfirmedAt = now;

            action = "Owner Confirmed Return";
            details = "The original owner confirmed receiving the item.";
        }
        else
        {
            await transaction.RollbackAsync();
            return Forbid();
        }

        // Complete the recovery only when both parties have confirmed.
        if (recovery.FinderConfirmedAt is not null &&
            recovery.OwnerConfirmedAt is not null)
        {
            recovery.Status = "Completed";

            report.Status = "Returned";
            report.ClosedAt = now;

            action = "Item Successfully Returned";

            details =
                "Both the finder and original owner confirmed the item return.";
        }

        db.LostFoundActivities.Add(new LostFoundActivity
        {
            ReportId = report.Id,
            ClaimId = null,
            ActorId = actorId,
            Action = action,
            Details = details,
            CreatedAt = now
        });

        await db.SaveChangesAsync();

        await transaction.CommitAsync();

        TempData["Success"] =
            recovery.Status == "Completed"
                ? "Both parties have confirmed. The item has been marked as returned."
                : "Your confirmation has been recorded. Waiting for the other party.";

        return RedirectToAction(
            nameof(Index),
            new { id });
    }

    // =========================================================
    // DATABASE PARAMETER HELPER
    // =========================================================

    private static void AddParameter(
        System.Data.Common.DbCommand command,
        string name,
        object value)
    {
        var parameter = command.CreateParameter();

        parameter.ParameterName = name;
        parameter.Value = value;

        command.Parameters.Add(parameter);
    }
}