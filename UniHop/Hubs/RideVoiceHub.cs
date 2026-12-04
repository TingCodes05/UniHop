using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using UniHop.Data;

namespace UniHop.Hubs;

// Server only relays encrypted WebRTC signaling, never the voice stream.
// Every operation rechecks that the caller is one of the two participants
// in an accepted ride request. No phone number is disclosed.
[Authorize(Roles = "Passenger,Driver")]
public sealed class RideVoiceHub(UniHopDb db) : Hub
{
    private int Uid => int.TryParse(Context.User?.FindFirstValue(ClaimTypes.NameIdentifier), out int id) ? id : 0;
    private string Role => Context.User?.FindFirstValue(ClaimTypes.Role) ?? "";
    private static string Group(int requestId) => $"ride-voice-{requestId}";
    private async Task<int> OtherParticipant(int rideId)
    {
        var ride = await db.PassengerRideRequests.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == rideId && x.Status == "Accepted" && x.BookingId != null);
        if (ride == null || Uid == 0) throw new HubException("This ride is not available for voice calls.");
        if (Role == "Driver" && ride.AcceptedDriverId == Uid) return ride.PassengerId;
        if (Role == "Passenger" && ride.PassengerId == Uid && ride.AcceptedDriverId.HasValue)
            return ride.AcceptedDriverId.Value;
        throw new HubException("Not authorized for this ride.");
    }
    public async Task JoinRide(int rideId)
    {
        await OtherParticipant(rideId);
        await Groups.AddToGroupAsync(Context.ConnectionId, Group(rideId));
        await Clients.GroupExcept(Group(rideId), Context.ConnectionId).SendAsync("PeerOnline", Uid);
    }
    public async Task LeaveRide(int rideId)
    {
        await OtherParticipant(rideId);
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, Group(rideId));
    }
    private async Task Relay(int rideId, string evt, object? payload = null)
    {
        var other = await OtherParticipant(rideId);
        // Recipient is targeted by authenticated user id, not by an arbitrary caller-supplied id.
        await Clients.User(other.ToString()).SendAsync(evt, rideId, Uid, payload);
    }
    public Task Invite(int rideId) => Relay(rideId, "VoiceInvite");
    public Task Ready(int rideId) => Relay(rideId, "VoiceReady");
    public Task Decline(int rideId) => Relay(rideId, "VoiceDeclined");
    public Task End(int rideId) => Relay(rideId, "VoiceEnded");
    public async Task Offer(int rideId, string sdp)
    {
        if (sdp == null || sdp.Length > 100000) throw new HubException("Invalid SDP.");
        await Relay(rideId, "VoiceOffer", sdp);
    }
    public async Task Answer(int rideId, string sdp)
    {
        if (sdp == null || sdp.Length > 100000) throw new HubException("Invalid SDP.");
        await Relay(rideId, "VoiceAnswer", sdp);
    }
    public async Task Ice(int rideId, string candidateJson)
    {
        if (candidateJson == null || candidateJson.Length > 20000) throw new HubException("Invalid ICE candidate.");
        await Relay(rideId, "VoiceIce", candidateJson);
    }
}
