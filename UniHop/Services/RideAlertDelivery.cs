using System.Globalization;
using Microsoft.AspNetCore.SignalR;
using UniHop.Hubs;
using UniHop.Models;

namespace UniHop.Services;

public sealed class RideAlertDelivery(IHubContext<RideVoiceHub> hub, ILogger<RideAlertDelivery> logger)
{
    public static RideAlert New(int recipient, int ride, string kind, string sender, string detail) => new()
    {
        RecipientId = recipient, RideRequestId = ride, Kind = kind,
        SenderName = sender[..Math.Min(sender.Length, 150)],
        Detail = detail[..Math.Min(detail.Length, 260)]
    };

    public async Task Changed(IEnumerable<int> recipients)
    {
        var ids = recipients.Distinct().Select(x => x.ToString(CultureInfo.InvariantCulture)).ToArray();
        if (ids.Length == 0) return;
        try { await hub.Clients.Users(ids).SendAsync("RideAlertsChanged"); }
        catch (Exception ex) { logger.LogWarning(ex, "Ride alert push unavailable. The inbox will retrieve the committed changes."); }
    }
}
