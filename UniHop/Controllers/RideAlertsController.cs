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
        var now = RideTiming.Now; var cutoff=now.AddMinutes(-RideTiming.ImmediateMinutes);
        var accepting = driver && await db.Users.AnyAsync(u=>u.Id==id && u.Status=="Active" && u.AcceptingRideRequests);
        SmartRideAlerts.Touch(id);
        if(driver)
        {
            try {await DocumentExpiryReminder.Check(db,id);}
            catch(Exception ex) when(ex is System.Data.Common.DbException or DbUpdateException or OperationCanceledException) {db.ChangeTracker.Clear();}
        }
        if(!driver)
        {
            try {await RewardExpiryReminder.Check(db,id);}
            catch(Exception ex) when(ex is System.Data.Common.DbException or DbUpdateException or OperationCanceledException) {db.ChangeTracker.Clear();}
        }
        var own=db.RideAlerts.AsNoTracking().Where(a=>a.RecipientId==id);
        var outstanding=OutstandingFare.Query(db);
        var unread=own.Where(a=>a.ReadUtc==null && (a.RideRequestId<=0 || db.PassengerRideRequests.Any(r=>r.Id==a.RideRequestId &&
             (a.Kind=="Request" ? accepting && !outstanding.Any(b=>b.PassengerId==r.PassengerId) && r.Status=="Open" && (r.IsImmediate?r.Departure>=cutoff:r.Departure>now) : r.Status=="Accepted" && (driver?r.AcceptedDriverId==id:r.PassengerId==id)))));
        // Keep the history, but do not keep stale accepted/boarded toasts for completed trips.
        unread=unread.Where(a=>!( (a.Kind=="Accepted" || a.Kind=="BookingAccepted" || a.Kind=="Arrived" || a.Kind=="Boarded") &&
            db.Bookings.Any(b=>b.Status=="Completed" && (a.RideRequestId==-b.Id || db.PassengerRideRequests.Any(r=>r.Id==a.RideRequestId && r.BookingId==b.Id)))));
        var count=await unread.CountAsync();
        var messageCount=await unread.CountAsync(a=>(a.Kind=="Message" || a.Kind=="LostFoundMessage"));
        var items=await unread.OrderByDescending(a=>a.Id).Take(40).Select(a=>new {a.Id,a.RideRequestId,a.Kind,a.SenderName,a.Detail,a.CreatedUtc,a.ReadUtc}).ToListAsync();
        var history=await own.OrderByDescending(a=>a.Id).Take(100).Select(a=>new {a.Id,a.RideRequestId,a.Kind,a.SenderName,a.Detail,a.CreatedUtc,a.ReadUtc}).ToListAsync();
        return Json(new {count,messageCount,items,history,incoming=RideVoiceHub.RingingFor(id)});
    }

    [HttpPost("read-all")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ReadAll()
    {
        var uid=Uid;
        var now=DateTime.UtcNow;
        var changed=await db.RideAlerts.Where(a=>a.RecipientId==uid && a.ReadUtc==null)
            .ExecuteUpdateAsync(s=>s.SetProperty(a=>a.ReadUtc,now));
        if(changed!=0)await delivery.Changed(new[]{uid});
        return NoContent();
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
