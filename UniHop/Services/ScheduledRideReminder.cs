using Microsoft.EntityFrameworkCore;
using UniHop.Data;

namespace UniHop.Services;

public sealed class ScheduledRideReminder(IServiceScopeFactory scopes, RideAlertDelivery delivery, ILogger<ScheduledRideReminder> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await Check(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogWarning(ex, "Scheduled ride reminder check failed; will retry."); }
            try { await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
        }
    }

    private async Task Check(CancellationToken token)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<UniHopDb>();
        var now = RideTiming.Now;
        var limit = now.AddMinutes(30);
        var recipients = new HashSet<int>();
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, token);
        var trips = await (from q in db.PassengerRideRequests.AsNoTracking()
                           join b in db.Bookings on q.BookingId equals (int?)b.Id
                           join r in db.RideOffers on b.RideOfferId equals r.Id
                           where !q.IsImmediate && q.Status == "Accepted" && b.Status == "Confirmed" && r.Status == "Scheduled"
                              && r.Departure > now && r.Departure <= limit
                           select new { BookingId=b.Id, b.PassengerId, r.DriverId, r.Departure }).Distinct().ToListAsync(token);
        foreach (var trip in trips)
        {
            foreach (var id in new[] { trip.PassengerId, trip.DriverId }.Distinct())
            {
                if (!await db.Users.AnyAsync(u=>u.Id==id && u.Status=="Active",token)) continue;
                if (await db.RideAlerts.AnyAsync(a=>a.RecipientId==id && a.RideRequestId==-trip.BookingId && a.Kind=="ScheduledReminder",token)) continue;
                db.RideAlerts.Add(RideAlertDelivery.New(id,-trip.BookingId,"ScheduledReminder","UniHop",
                    $"Your scheduled ride B-{trip.BookingId} departs at {trip.Departure:dd MMM, h:mm tt} (Malaysia time). Please get ready."));
                recipients.Add(id);
            }
        }
        await db.SaveChangesAsync(token);
        await tx.CommitAsync(token);
        if (recipients.Count > 0) await delivery.Changed(recipients);
    }
}
