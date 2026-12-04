using System.Collections.Concurrent;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using UniHop.Data;

namespace UniHop.Hubs;

// Voice signaling plus server-side call-event audit. The audio stream is never stored.
[Authorize(Roles = "Passenger,Driver")]
public sealed class RideVoiceHub(UniHopDb db, IServiceScopeFactory scopes) : Hub
{
    private int Uid => int.TryParse(Context.User?.FindFirstValue(ClaimTypes.NameIdentifier),out int id)?id:0;
    private string Role => Context.User?.FindFirstValue(ClaimTypes.Role)??"";
    private static string Group(int id)=>$"ride-voice-{id}";
    private sealed class Session(string id,int rideId,int caller,int callee)
    {
        public string Id {get;}=id;
        public int RideId {get;}=rideId;
        public int Caller {get;}=caller;
        public string CallerConnection {get;set;}="";
        public string CalleeConnection {get;set;}="";
        public int Callee {get;}=callee;
        public DateTime Started {get;}=DateTime.UtcNow;
        public DateTime? ConnectedUtc {get;set;}
        public bool Accepted {get;set;}
    }
    private static readonly ConcurrentDictionary<int,Session> Active=new();
    private static readonly object Sync=new();
    private async Task<int> Other(int id)
    {
        var r=await db.PassengerRideRequests.AsNoTracking().FirstOrDefaultAsync(x=>x.Id==id&&x.Status=="Accepted"&&x.BookingId!=null);
        if(r==null||Uid==0)throw new HubException("This ride is not available for voice calls.");
        if(Role=="Driver"&&r.AcceptedDriverId==Uid)return r.PassengerId;
        if(Role=="Passenger"&&r.PassengerId==Uid&&r.AcceptedDriverId.HasValue)return r.AcceptedDriverId.Value;
        throw new HubException("Not authorized for this ride.");
    }
    public async Task JoinRide(int id){await Other(id);await Groups.AddToGroupAsync(Context.ConnectionId,Group(id));await Clients.GroupExcept(Group(id),Context.ConnectionId).SendAsync("PeerOnline",Uid);}
    public async Task LeaveRide(int id){await Other(id);await Groups.RemoveFromGroupAsync(Context.ConnectionId,Group(id));}
    private async Task Relay(int id,string evt,object? payload=null){int other=await Other(id);await Clients.User(other.ToString()).SendAsync(evt,id,Uid,payload);}

    public async Task Invite(int id)
    {
        int other=await Other(id);
        Session s;
        lock(Sync)
        {
            if(Active.ContainsKey(id))throw new HubException("A call is already in progress for this ride.");
            s=new Session(Guid.NewGuid().ToString("N"),id,Uid,other){CallerConnection=Context.ConnectionId};
            if(!Active.TryAdd(id,s))throw new HubException("Another call is in progress.");
        }
        try
        {
            await RideCallLogStore.Insert(db,s.Id,id,Uid,s.Started);
            await Clients.User(other.ToString()).SendAsync("VoiceInvite",id,Uid,null);
            _=ExpireAfterThirtySeconds(s);
        }
        catch{lock(Sync){if(Active.TryGetValue(id,out var active)&&ReferenceEquals(active,s))Active.TryRemove(id,out _);}throw;}
    }
    private async Task ExpireAfterThirtySeconds(Session s)
    {
        await Task.Delay(TimeSpan.FromSeconds(30));
        bool timedOut=false;
        lock(Sync){if(Active.TryGetValue(s.RideId,out var current)&&ReferenceEquals(current,s)&&!s.Accepted){Active.TryRemove(s.RideId,out _);timedOut=true;}}
        if(!timedOut)return;
        try
        {
            using var scope=scopes.CreateScope();var database=scope.ServiceProvider.GetRequiredService<UniHopDb>();
            await RideCallLogStore.Finished(database,s.Id,"Missed",DateTime.UtcNow,0);
            await Clients.User(s.Caller.ToString()).SendAsync("VoiceEnded",s.RideId,s.Callee,null);
            await Clients.User(s.Callee.ToString()).SendAsync("VoiceEnded",s.RideId,s.Caller,null);
        }catch{/* Browser polling will still recover recorded call state. */}
    }
    private async Task<Session> SessionFor(int rideId)
    {
        await Other(rideId);
        if(!Active.TryGetValue(rideId,out var s)|| (Uid!=s.Caller&&Uid!=s.Callee))throw new HubException("No active call for this ride.");
        return s;
    }
    public async Task Ready(int id)
    {
        var s=await SessionFor(id);
        if(Uid!=s.Callee)throw new HubException("Only the recipient can accept.");
        lock(Sync){s.Accepted=true;s.CalleeConnection=Context.ConnectionId;}
        await RideCallLogStore.Accepted(db,s.Id);
        await Relay(id,"VoiceReady");
    }
    // Both browsers report actual WebRTC 'connected'. Idempotent database update.
    public async Task Connected(int id)
    {
        var s=await SessionFor(id);
        if(!s.Accepted)throw new HubException("Call has not been accepted.");
        lock(Sync){s.ConnectedUtc??=DateTime.UtcNow;}
        await RideCallLogStore.Connected(db,s.Id,s.ConnectedUtc.Value);
    }
    private async Task Finish(int id,string reason)
    {
        var s=await SessionFor(id);
        string result;int seconds;
        lock(Sync)
        {
            if(!Active.TryGetValue(id,out var current)||!ReferenceEquals(s,current))return;
            Active.TryRemove(id,out _);
            result=s.ConnectedUtc.HasValue?"Ended":reason;
            seconds=s.ConnectedUtc.HasValue?Math.Max(0,(int)(DateTime.UtcNow-s.ConnectedUtc.Value).TotalSeconds):0;
        }
        await RideCallLogStore.Finished(db,s.Id,result,DateTime.UtcNow,seconds);
        await Relay(id,result=="Declined"?"VoiceDeclined":"VoiceEnded");
    }
    public Task Decline(int id)=>Finish(id,"Declined");
    public async Task End(int id)
    {
        var s=await SessionFor(id);
        await Finish(id,s.Accepted?"Failed":Uid==s.Caller?"Cancelled":"Declined");
    }
    public Task Failed(int id)=>Finish(id,"Failed");
    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        var sessions=Active.Values.Where(s=>s.CallerConnection==Context.ConnectionId || s.CalleeConnection==Context.ConnectionId).ToArray();
        foreach(var s in sessions)
        {
            bool removed=false;
            lock(Sync){if(Active.TryGetValue(s.RideId,out var current)&&ReferenceEquals(s,current)){Active.TryRemove(s.RideId,out _);removed=true;}}
            if(!removed)continue;
            try
            {
                using var scope=scopes.CreateScope();var database=scope.ServiceProvider.GetRequiredService<UniHopDb>();
                string result=s.ConnectedUtc.HasValue?"Ended":s.Accepted?"Failed":s.CallerConnection==Context.ConnectionId?"Cancelled":"Declined";
                int seconds=s.ConnectedUtc.HasValue?Math.Max(0,(int)(DateTime.UtcNow-s.ConnectedUtc.Value).TotalSeconds):0;
                await RideCallLogStore.Finished(database,s.Id,result,DateTime.UtcNow,seconds);
                int other=s.CallerConnection==Context.ConnectionId?s.Callee:s.Caller;
                await Clients.User(other.ToString()).SendAsync("VoiceEnded",s.RideId,Uid,null);
            }catch{/* Disconnect should not crash the hub. */}
        }
        await base.OnDisconnectedAsync(exception);
    }
    public async Task Offer(int id,string sdp){await SessionFor(id);if(sdp==null||sdp.Length>100000)throw new HubException("Invalid SDP");await Relay(id,"VoiceOffer",sdp);}
    public async Task Answer(int id,string sdp){await SessionFor(id);if(sdp==null||sdp.Length>100000)throw new HubException("Invalid SDP");await Relay(id,"VoiceAnswer",sdp);}
    public async Task Ice(int id,string json){await SessionFor(id);if(json==null||json.Length>20000)throw new HubException("Invalid ICE candidate");await Relay(id,"VoiceIce",json);}
}
