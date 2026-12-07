
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using UniHop.Data;
using UniHop.Models;
using UniHop.Services;

namespace UniHop.Controllers;

[Authorize]
[Route("lost-found-chat")]
public sealed class LostFoundChatController(
    UniHopDb db,
    LostFoundImageStore imageStore, RideAlertDelivery delivery) : Controller
{
    private int Uid =>
        int.TryParse(
            User.FindFirstValue(ClaimTypes.NameIdentifier),
            out var id) ? id : 0;

    // Check whether the logged-in user is allowed
    // to access this recovery conversation.
    private async Task<LostFoundRecovery?> AuthorizedRecovery(int id)
    {
        if (Uid == 0)
            return null;

        return await db.LostFoundRecoveries
            .FirstOrDefaultAsync(x =>
                x.Id == id &&
                (x.FinderId == Uid || x.OwnerId == Uid));
    }

    // Create the chat database table automatically.
    private async Task EnsureChatTable()
    {
        if (db.Database.IsSqlServer())
        {
            await db.Database.ExecuteSqlRawAsync(@"
                IF OBJECT_ID(
                    N'dbo.UniHopLostFoundChatMessages', N'U'
                ) IS NULL
                CREATE TABLE dbo.UniHopLostFoundChatMessages (
                    Id INTEGER IDENTITY(1,1) PRIMARY KEY,
                    RecoveryId INTEGER NOT NULL,
                    SenderId INTEGER NOT NULL,
                    Message NVARCHAR(1000) NOT NULL,
                    SentUtc DATETIME2 NOT NULL
                        DEFAULT SYSUTCDATETIME()
                );
            ");
        }
        else if (db.Database.IsSqlite())
        {
            await db.Database.ExecuteSqlRawAsync(@"
                CREATE TABLE IF NOT EXISTS
                UniHopLostFoundChatMessages (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    RecoveryId INTEGER NOT NULL,
                    SenderId INTEGER NOT NULL,
                    Message TEXT NOT NULL,
                    SentUtc TEXT NOT NULL DEFAULT
                        (strftime('%Y-%m-%dT%H:%M:%fZ','now'))
                );
            ");
        }
        else
        {
            throw new NotSupportedException(
                "Lost & Found chat requires SQL Server or SQLite."
            );
        }
    }

    // Open conversation.
    [HttpGet("{id:int}")]
    public async Task<IActionResult> Index(int id)
    {
        var recovery = await AuthorizedRecovery(id);

        if (recovery == null)
            return Forbid();

        var report = await db.LostFound
            .FirstOrDefaultAsync(x => x.Id == recovery.ReportId);

        if (report == null)
            return NotFound();

        var otherUserId = Uid == recovery.FinderId
            ? recovery.OwnerId
            : recovery.FinderId;

        var otherUser = await db.Users
            .FirstOrDefaultAsync(x => x.Id == otherUserId);

        ViewBag.RecoveryId = id;
        ViewBag.ItemName = report.ItemName;
        ViewBag.OtherParty = otherUser?.FullName ?? "UniHop User";
        ViewBag.ProofImageUrl = $"/lost-found-chat/{id}/proof";

        ViewBag.IsFinder = Uid == recovery.FinderId;
        ViewBag.FinderConfirmed =
            recovery.FinderConfirmedAt != null;
        ViewBag.OwnerConfirmed =
            recovery.OwnerConfirmedAt != null;

        return View();
    }

    // Retrieve messages.
    [HttpGet("{id:int}/messages")]
    public async Task<IActionResult> Messages(int id)
    {
        if (await AuthorizedRecovery(id) == null)
            return Forbid();

        await EnsureChatTable();

        var messages = new List<object>();

        var connection = db.Database.GetDbConnection();

        await connection.OpenAsync();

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

            var p = command.CreateParameter();
            p.ParameterName = "@rid";
            p.Value = id;
            command.Parameters.Add(p);

            await using var reader =
                await command.ExecuteReaderAsync();

            while (await reader.ReadAsync())
            {
                messages.Add(new
                {
                    id = Convert.ToInt64(reader.GetValue(0)),
                    mine = Convert.ToInt32(reader.GetValue(1)) == Uid,
                    content = reader.GetString(2),
                    at = Convert.ToString(reader.GetValue(3)) ?? ""
                });
            }
        }
        finally
        {
            await connection.CloseAsync();
        }

        messages.Reverse();

        Response.Headers.CacheControl = "no-store";

        return Json(messages);
    }

    // Send a message.
    [HttpPost("{id:int}/send")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Send(
        int id,
        [FromForm] string message)
    {
        var recovery=await AuthorizedRecovery(id);
        if (recovery == null) return Forbid();

        message = (message ?? "").Trim();

        if (message.Length == 0 || message.Length > 1000)
            return BadRequest("Message must be 1–1000 characters.");

        await EnsureChatTable();

        var connection = db.Database.GetDbConnection();

        await connection.OpenAsync();

        try
        {
            await using var command = connection.CreateCommand();

            command.CommandText = db.Database.IsSqlServer()
                ? @"INSERT INTO UniHopLostFoundChatMessages
                    (RecoveryId, SenderId, Message, SentUtc)
                    VALUES (@rid, @sender, @msg, SYSUTCDATETIME())"
                : @"INSERT INTO UniHopLostFoundChatMessages
                    (RecoveryId, SenderId, Message, SentUtc)
                    VALUES (@rid, @sender, @msg,
                    strftime('%Y-%m-%dT%H:%M:%fZ','now'))";

            foreach (var (key, value) in new[]
            {
                ("@rid", (object)id),
                ("@sender", Uid),
                ("@msg", message)
            })
            {
                var p = command.CreateParameter();
                p.ParameterName = key;
                p.Value = value;
                command.Parameters.Add(p);
            }

            await command.ExecuteNonQueryAsync();
        }
        finally
        {
            await connection.CloseAsync();
        }

        var recipient=Uid==recovery.FinderId?recovery.OwnerId:recovery.FinderId;
        db.RideAlerts.Add(RideAlertDelivery.New(recipient,-id,"LostFoundMessage",User.Identity?.Name??"UniHop user",message));
        await db.SaveChangesAsync();await delivery.Changed(new[]{recipient});
        return Ok(new { success = true });
    }

    // Display proof image to conversation participants only.
    [HttpGet("{id:int}/proof")]
    public async Task<IActionResult> Proof(int id)
    {
        var recovery = await AuthorizedRecovery(id);

        if (recovery == null)
            return Forbid();

        var result = await imageStore.GetAsync(
            recovery.ProofImageKey
        );

        if (result.Data == null || result.ContentType == null)
            return NotFound();

        return File(result.Data, result.ContentType);
    }

    [HttpPost("{id:int}/confirm")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Confirm(int id)
    {
        var recovery = await AuthorizedRecovery(id);

        if (recovery == null)
            return Forbid();

        if (recovery.Status == "Completed")
            return RedirectToAction(nameof(Index), new { id });

        if (Uid == recovery.FinderId)
        {
            if (recovery.FinderConfirmedAt == null)
            {
                recovery.FinderConfirmedAt = DateTime.UtcNow;
            }
        }
        else if (Uid == recovery.OwnerId)
        {
            if (recovery.OwnerConfirmedAt == null)
            {
                recovery.OwnerConfirmedAt = DateTime.UtcNow;
            }
        }
        else
        {
            return Forbid();
        }

        // Only mark the item as returned after
        // both participants have confirmed.
        if (recovery.FinderConfirmedAt != null &&
            recovery.OwnerConfirmedAt != null)
        {
            var report = await db.LostFound
                .FirstOrDefaultAsync(
                    x => x.Id == recovery.ReportId
                );

            if (report == null)
                return NotFound();

            report.Status = "Returned";
            report.ClosedAt = DateTime.UtcNow;

            recovery.Status = "Completed";
        }

        await db.SaveChangesAsync();

        return RedirectToAction(nameof(Index), new { id });
    }

}

