using System.Data;
using UniHop.Hubs;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using UniHop.Data;
using UniHop.Models;

namespace UniHop.Controllers;

// Private chat between an accepted passenger and their assigned driver only.
[Authorize(Roles = "Passenger,Driver")]
[Route("ride-chat")]
public sealed class RideChatController(UniHopDb db) : Controller
{
    private int Uid => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0;
    private string Role => User.FindFirstValue(ClaimTypes.Role) ?? "";

    private async Task<PassengerRideRequest?> AuthorizedRide(int id)
    {
        var r = await db.PassengerRideRequests.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.Status == "Accepted" && x.BookingId != null);
        if (r == null) return null;
        return (Role == "Passenger" && r.PassengerId == Uid) || (Role == "Driver" && r.AcceptedDriverId == Uid) ? r : null;
    }

    // Minimal schema upgrade on first use; no changes to existing Booking/Payment tables.
    private async Task EnsureChatTable()
    {
        if (db.Database.IsSqlServer())
        {
            await db.Database.ExecuteSqlRawAsync(@"IF OBJECT_ID(N'dbo.UniHopRideChatMessages', N'U') IS NULL
            CREATE TABLE dbo.UniHopRideChatMessages (
              Id INTEGER IDENTITY(1,1) PRIMARY KEY,
              RideRequestId INTEGER NOT NULL,
              SenderId INTEGER NOT NULL,
              Message NVARCHAR(1000) NOT NULL,
              SentUtc DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME()
            );");
        }
        else if (db.Database.IsSqlite())
        {
            await db.Database.ExecuteSqlRawAsync(@"CREATE TABLE IF NOT EXISTS UniHopRideChatMessages (
              Id INTEGER PRIMARY KEY AUTOINCREMENT,
              RideRequestId INTEGER NOT NULL,
              SenderId INTEGER NOT NULL,
              Message TEXT NOT NULL,
              SentUtc TEXT NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%fZ','now'))
            );");
        }
        else throw new NotSupportedException("In-app chat requires SQL Server or SQLite.");
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> Index(int id)
    {
        var r = await AuthorizedRide(id);
        if (r == null) return Forbid();
        ViewBag.RequestId = id;
        ViewBag.OtherParty = Role == "Driver" ? "Passenger" : "Driver";
        ViewBag.MyId = Uid;
        return View();
    }

    [HttpGet("{id:int}/messages")]
    public async Task<IActionResult> Messages(int id)
    {
        if (await AuthorizedRide(id) == null) return Forbid();
        await EnsureChatTable();
        var messages = new List<object>();
        await using var connection = db.Database.GetDbConnection();
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, SenderId, Message, SentUtc FROM UniHopRideChatMessages WHERE RideRequestId = @rid ORDER BY Id DESC" + (db.Database.IsSqlServer() ? " OFFSET 0 ROWS FETCH NEXT 100 ROWS ONLY" : " LIMIT 100");
        var p = command.CreateParameter(); p.ParameterName = "@rid"; p.Value = id; command.Parameters.Add(p);
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            messages.Add(new { id = Convert.ToInt64(reader.GetValue(0)), mine = Convert.ToInt32(reader.GetValue(1)) == Uid,
                content = reader.GetString(2), at = Convert.ToString(reader.GetValue(3)) ?? "" });
        }
        messages.Reverse();
        Response.Headers.CacheControl = "no-store";
        return Json(messages);
    }

    [HttpGet("{id:int}/calls")]
    public async Task<IActionResult> Calls(int id)
    {
        if (await AuthorizedRide(id) == null) return Forbid();
        await RideCallLogStore.EnsureTable(db);
        var rows = new List<object>();
        await using var connection = db.Database.GetDbConnection();
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT CallId, CallerId, Status, StartedUtc, EndedUtc, DurationSeconds FROM UniHopRideCallHistory WHERE RideRequestId=@rid AND EndedUtc IS NOT NULL ORDER BY StartedUtc DESC" +
            (db.Database.IsSqlServer() ? " OFFSET 0 ROWS FETCH NEXT 100 ROWS ONLY" : " LIMIT 100");
        var parameter=command.CreateParameter();parameter.ParameterName="@rid";parameter.Value=id;command.Parameters.Add(parameter);
        await using var reader=await command.ExecuteReaderAsync();
        while(await reader.ReadAsync())
        {
            rows.Add(new { id=reader.GetString(0), mine=Convert.ToInt32(reader.GetValue(1))==Uid,
                status=reader.GetString(2), started=reader.GetString(3), ended=reader.IsDBNull(4)?"":reader.GetString(4),
                duration=Convert.ToInt32(reader.GetValue(5)) });
        }
        rows.Reverse();
        Response.Headers.CacheControl="no-store";
        return Json(rows);
    }

    [HttpPost("{id:int}/send")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Send(int id, [FromForm] string message)
    {
        if (await AuthorizedRide(id) == null) return Forbid();
        message = (message ?? "").Trim();
        if (message.Length == 0 || message.Length > 1000) return BadRequest("Message must be 1–1000 characters.");
        await EnsureChatTable();
        await using var connection = db.Database.GetDbConnection();
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = db.Database.IsSqlServer()
           ? "INSERT INTO UniHopRideChatMessages (RideRequestId, SenderId, Message, SentUtc) VALUES (@rid, @sender, @msg, SYSUTCDATETIME())"
           : "INSERT INTO UniHopRideChatMessages (RideRequestId, SenderId, Message, SentUtc) VALUES (@rid, @sender, @msg, strftime('%Y-%m-%dT%H:%M:%fZ','now'))";
        foreach (var (key,val) in new (string,object)[] { ("@rid",id), ("@sender",Uid), ("@msg",message) })
        { var p = command.CreateParameter(); p.ParameterName = key; p.Value = val; command.Parameters.Add(p); }
        await command.ExecuteNonQueryAsync();
        return Ok(new { success = true });
    }
}
