using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using UniHop.Data;
using UniHop.Services;

namespace UniHop.Hubs;

public sealed record IncomingRideCall(string CallId, int RideId, string SenderName, DateTime ExpiresUtc);

[Authorize(Roles = "Passenger,Driver")]
public sealed class RideVoiceHub(UniHopDb db, IHubContext<RideVoiceHub> bus, IServiceScopeFactory scopes,
    RideAlertDelivery alerts, ILogger<RideVoiceHub> logger) : Hub
{
    private int Uid => int.TryParse(Context.UserIdentifier, out var id) ? id : 0;
    private static readonly object Gate = new();
    private static readonly Dictionary<int, Session> Active = new();
    private sealed class Session(int ride, string key, int caller, int callee, string callerName, string connection)
    {
        public IncomingRideCall Invite { get; } = new(key, ride, callerName, DateTime.UtcNow.AddSeconds(30));
        public int Caller { get; } = caller;
        public int Callee { get; } = callee;
        public string CallerConnection { get; } = connection;
        public string? CalleeConnection { get; set; }
        public DateTime? Connected { get; set; }
        public bool Published { get; set; }
        public bool Owns(int uid) => Caller == uid || Callee == uid;
    }

    public static IncomingRideCall? RingingFor(int uid)
    {
        lock (Gate) return Active.Values.FirstOrDefault(s => s.Callee == uid && s.Published &&
            s.CalleeConnection == null && s.Invite.ExpiresUtc > DateTime.UtcNow)?.Invite;
    }

    private Session Find(int ride, string key)
    {
        if (!Active.TryGetValue(ride, out var s) || s.Invite.CallId != key || !s.Owns(Uid) || !s.Published)
            throw new HubException("This call has ended.");
        return s;
    }

    public async Task Invite(int ride, string key)
    {
        if (!Guid.TryParseExact(key, "N", out _)) throw new HubException("Invalid call id.");
        var r = await db.PassengerRideRequests.AsNoTracking().Where(x => x.Id == ride && x.Status == "Accepted" && x.BookingId != null)
            .Select(x => new { x.PassengerId, x.AcceptedDriverId }).SingleOrDefaultAsync();
        if (r?.AcceptedDriverId is not int driver) throw new HubException("Ride unavailable.");
        var other = Context.User!.IsInRole("Driver") && driver == Uid ? r.PassengerId
            : Context.User.IsInRole("Passenger") && r.PassengerId == Uid ? driver : 0;
        if (other == 0 || other == Uid) throw new HubException("This is not your ride.");
        if (await db.Users.AsNoTracking().CountAsync(u=>(u.Id==Uid || u.Id==other) && u.Status=="Active") != 2)
            throw new HubException("A ride participant is unavailable.");
        var s = new Session(ride, key, Uid, other, Context.User.Identity?.Name ?? "Ride partner", Context.ConnectionId);
        lock (Gate)
        {
            if (Active.Values.Any(a => a.Owns(Uid) || a.Owns(other))) throw new HubException("One of you is already on a call.");
            Active.Add(ride, s);
        }
        try { await RideCallLogStore.Insert(db, key, ride, Uid, DateTime.UtcNow); }
        catch { lock (Gate) Active.Remove(ride); throw; }
        lock (Gate) s.Published = true;
        // The timer uses a fresh database scope and a long-lived hub context, including after this invocation ends.
        _ = Expire(s, scopes, bus, alerts, logger);
        if (Context.ConnectionAborted.IsCancellationRequested) { await Close(s, "Cancelled", false); return; }
        await bus.Clients.User(other.ToString()).SendAsync("VoiceInvite", s.Invite);
    }

    public async Task Ready(int ride, string key)
    {
        Session s;
        lock (Gate)
        {
            s = Find(ride, key);
            if (Uid != s.Callee || s.Invite.ExpiresUtc <= DateTime.UtcNow || s.CalleeConnection != null)
                throw new HubException("This call is no longer ringing.");
            s.CalleeConnection = Context.ConnectionId;
        }
        try
        {
            if (await db.Users.AsNoTracking().CountAsync(u=>(u.Id==s.Caller || u.Id==s.Callee) && u.Status=="Active") != 2)
                throw new HubException("A ride participant is unavailable.");
            await RideCallLogStore.Accepted(db, key);
            await bus.Clients.User(Uid.ToString()).SendAsync("VoiceAnswered", key, Context.ConnectionId);
            await bus.Clients.Client(s.CallerConnection).SendAsync("VoiceReady", ride, key);
        }
        catch
        {
            await Close(s, "Failed", false);
            throw;
        }
    }

    private string Peer(int ride, string key, bool? byCaller = null)
    {
        lock (Gate)
        {
            var s = Find(ride, key);
            var caller = Uid == s.Caller && Context.ConnectionId == s.CallerConnection;
            var callee = Uid == s.Callee && Context.ConnectionId == s.CalleeConnection;
            if ((!caller && !callee) || s.CalleeConnection == null || (byCaller.HasValue && byCaller != caller))
                throw new HubException("This call is on another device.");
            return caller ? s.CalleeConnection : s.CallerConnection;
        }
    }

    public Task Offer(int ride, string key, string sdp) => Signal(ride, key, sdp, "VoiceOffer", 100000, true);
    public Task Answer(int ride, string key, string sdp) => Signal(ride, key, sdp, "VoiceAnswer", 100000, false);
    public Task Ice(int ride, string key, string json) => Signal(ride, key, json, "VoiceIce", 20000, null);
    private Task Signal(int ride, string key, string data, string evt, int limit, bool? caller)
    {
        if (string.IsNullOrEmpty(data) || data.Length > limit) throw new HubException("Invalid call data.");
        return bus.Clients.Client(Peer(ride, key, caller)).SendAsync(evt, ride, key, data);
    }

    public async Task Connected(int ride, string key)
    {
        DateTime now;
        lock (Gate)
        {
            Peer(ride, key);
            var s = Find(ride, key);
            if (s.Connected.HasValue) return;
            now = DateTime.UtcNow; s.Connected = now;
        }
        await RideCallLogStore.Connected(db, key, now);
    }

    public Task Decline(int ride, string key)
    {
        Session s;
        lock (Gate) {
            s = Find(ride, key);
            if (Uid != s.Callee || s.CalleeConnection != null) throw new HubException("Call is no longer ringing.");
        }
        return Close(s, "Declined", true);
    }

    public Task End(int ride, string key)
    {
        Session s; string reason;
        lock (Gate) {
            s = Find(ride, key);
            if (s.CallerConnection != Context.ConnectionId && s.CalleeConnection != Context.ConnectionId)
                throw new HubException("This call is on another device.");
            reason = s.CalleeConnection == null ? "Cancelled" : "Ended";
        }
        return Close(s, reason, false);
    }

    private static bool Remove(Session s, bool onlyRinging)
    {
        lock (Gate)
        {
            if (!Active.TryGetValue(s.Invite.RideId, out var current) || current != s || (onlyRinging && s.CalleeConnection != null)) return false;
            Active.Remove(s.Invite.RideId);
            return true;
        }
    }

    private Task Close(Session s, string reason, bool onlyRinging) => Remove(s, onlyRinging)
        ? PersistEnd(s, reason, scopes, bus, alerts) : Task.CompletedTask;

    private static async Task Expire(Session s, IServiceScopeFactory scopeFactory, IHubContext<RideVoiceHub> hub,
        RideAlertDelivery delivery, ILogger log)
    {
        try {
            var delay = s.Invite.ExpiresUtc - DateTime.UtcNow;
            if (delay > TimeSpan.Zero) await Task.Delay(delay);
            if (Remove(s, true)) await PersistEnd(s, "Missed", scopeFactory, hub, delivery);
        } catch (Exception ex) { log.LogError(ex, "Could not complete an expired UniHop voice call."); }
    }

    private static async Task PersistEnd(Session s, string reason, IServiceScopeFactory scopeFactory,
        IHubContext<RideVoiceHub> hub, RideAlertDelivery delivery)
    {
        var end = DateTime.UtcNow;
        var status = s.Connected.HasValue ? "Ended" : reason;
        try
        {
            using var scope = scopeFactory.CreateScope();
            var database = scope.ServiceProvider.GetRequiredService<UniHopDb>();
            await using var tx = await database.Database.BeginTransactionAsync();
            var seconds = s.Connected.HasValue ? Math.Max(0, (int)(end - s.Connected.Value).TotalSeconds) : 0;
            var changed = await RideCallLogStore.Finished(database, s.Invite.CallId, status, end, seconds);
            if (changed == 1 && (status == "Missed" || status == "Cancelled")) {
                database.RideAlerts.Add(RideAlertDelivery.New(s.Callee, s.Invite.RideId, "MissedCall", s.Invite.SenderName, ""));
                await database.SaveChangesAsync();
            }
            await tx.CommitAsync();
        }
        finally {
            await hub.Clients.Users(new[] { s.Caller.ToString(), s.Callee.ToString() }).SendAsync("VoiceFinished",s.Invite.CallId,status);
            await delivery.Changed(new[] {s.Callee});
        }
    }

    public override async Task OnDisconnectedAsync(Exception? error)
    {
        Session? s;
        lock (Gate) s = Active.Values.FirstOrDefault(a => a.Published &&
            (a.CallerConnection == Context.ConnectionId || a.CalleeConnection == Context.ConnectionId));
        if (s != null) {
            try { await Close(s, s.CalleeConnection == null ? "Cancelled" : "Failed", false); }
            catch (Exception ex) { logger.LogWarning(ex, "Call could not be closed on disconnect."); }
        }
        await base.OnDisconnectedAsync(error);
    }
}
