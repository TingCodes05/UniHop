using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using UniHop.Data;
using UniHop.Hubs;
using UniHop.Services;

namespace UniHop.Controllers;

[Authorize(Roles = "Driver,Passenger")]
[Route("ride-alerts")]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class RideAlertsController(UniHopDb db, RideAlertDelivery delivery) : Controller
{
    private int Uid => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0;

    [HttpGet("")]
    public async Task<IActionResult> Inbox()
    {
        var id = Uid;
        var driver = User.IsInRole("Driver");
        var now = DateTime.Now;
        var unread = from a in db.RideAlerts.AsNoTracking()
                     join r in db.PassengerRideRequests on a.RideRequestId equals r.Id
                     where a.RecipientId == id && a.ReadUtc == null &&
                         (a.Kind == "Request" ? driver && r.Status == "Open" && r.Departure > now :
                          r.Status == "Accepted" && (driver ? r.AcceptedDriverId == id : r.PassengerId == id))
                     select new { a.Id, a.RideRequestId, a.Kind, a.SenderName, Detail = a.Kind == "Request" ? r.Origin + " → " + r.Destination : a.Detail };
        var count = await unread.CountAsync();
        var items = await unread.OrderByDescending(a => a.Id).Take(40)
            .ToListAsync();
        return Json(new { count, items, incoming = RideVoiceHub.RingingFor(id) });
    }

    [HttpPost("read-chat/{ride:int}")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ReadChat(int ride, [FromForm] long through)
    {
        var uid = Uid;
        var changed = await db.RideAlerts.Where(a => a.RecipientId == uid && a.RideRequestId == ride &&
            (a.Kind == "Message" || a.Kind == "MissedCall") && a.Id <= through && a.ReadUtc == null)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.ReadUtc, DateTime.UtcNow));
        if (changed != 0) await delivery.Changed(new[] { uid });
        return NoContent();
    }

    [HttpPost("read/{id:long}")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Read(long id)
    {
        var uid = Uid;
        var changed = await db.RideAlerts.Where(a => a.Id == id && a.RecipientId == uid && a.ReadUtc == null)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.ReadUtc, DateTime.UtcNow));
        if (changed != 0) await delivery.Changed(new[] { uid });
        return NoContent();
    }
}
