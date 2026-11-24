using Microsoft.EntityFrameworkCore;
using UniHop.Data;
using UniHop.Models;

namespace UniHop.Services;

/// <summary>
/// Reconciles an existing PointsLedger using earliest-expiring-points-first spending.
/// Legacy positive entries without an expiration date receive one-year validity.
/// No background job is needed: the authenticated-request filter applies expiry
/// before reward screens and redemption actions run.
/// </summary>
public sealed class PointsExpiryService(UniHopDb db)
{
    private const string ExpiryMarker = "Expired points for entry #";

    private sealed class Lot(PointsEntry entry)
    {
        public PointsEntry Entry { get; } = entry;
        public int Unused { get; set; } = entry.Delta;
        public DateTime ExpiresAt { get; } = (entry.ExpiresAt ?? entry.RecordedAt.AddYears(1));
    }

    public async Task SyncUserAsync(int userId, CancellationToken cancellationToken = default)
    {
        if (userId <= 0) return;
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);
        if (user is null) return;

        var ledger = await db.PointsLedger
            .Where(p => p.UserId == userId)
            .OrderBy(p => p.RecordedAt).ThenBy(p => p.Id)
            .ToListAsync(cancellationToken);

        // The old demo database seeded some users with Points but no ledger rows.
        // Preserve their opening balance once rather than silently setting it to zero.
        if (ledger.Count == 0 && user.Points > 0)
        {
            var opening = new PointsEntry
            {
                UserId = userId,
                Delta = user.Points,
                RemainingPoints = user.Points,
                Reason = "Opening balance imported for points expiry",
                RecordedAt = DateTime.UtcNow,
                ExpiresAt = DateTime.UtcNow.AddYears(1)
            };
            db.PointsLedger.Add(opening);
            await db.SaveChangesAsync(cancellationToken);
            ledger.Add(opening);
        }

        var lots = new List<Lot>();
        foreach (var entry in ledger)
        {
            if (entry.Delta > 0)
            {
                entry.ExpiresAt ??= entry.RecordedAt.AddYears(1);
                lots.Add(new Lot(entry));
                continue;
            }
            if (entry.Delta >= 0) continue;
            var amount = -(long)entry.Delta;

            // Expiry debits are tied to a specific original earning batch.
            // Do not also consume another batch via FIFO.
            if (entry.Reason.StartsWith(ExpiryMarker, StringComparison.Ordinal) &&
                int.TryParse(entry.Reason[ExpiryMarker.Length..], out var expiredId))
            {
                var expiredLot = lots.FirstOrDefault(x => x.Entry.Id == expiredId);
                if (expiredLot is not null)
                    expiredLot.Unused -= (int)Math.Min(amount, expiredLot.Unused);
                continue;
            }

            // Existing reward redemption rows have Delta < 0. Match them to
            // the earliest-expiring *available at the time* earning batch.
            foreach (var lot in lots
                .Where(x => x.Unused > 0 && x.ExpiresAt > entry.RecordedAt)
                .OrderBy(x => x.ExpiresAt).ThenBy(x => x.Entry.Id))
            {
                if (amount == 0) break;
                var consumed = (int)Math.Min(amount, lot.Unused);
                lot.Unused -= consumed;
                amount -= consumed;
            }
        }

        var utcNow = DateTime.UtcNow;
        var totalAvailable = 0L;
        foreach (var lot in lots)
        {
            if (lot.ExpiresAt <= utcNow && lot.Unused > 0)
            {
                db.PointsLedger.Add(new PointsEntry
                {
                    UserId = userId,
                    Delta = -lot.Unused,
                    RemainingPoints = 0,
                    RecordedAt = utcNow,
                    Reason = ExpiryMarker + lot.Entry.Id
                });
                lot.Unused = 0;
            }
            lot.Entry.RemainingPoints = lot.Unused;
            if (lot.ExpiresAt > utcNow) totalAvailable += lot.Unused;
        }
        user.Points = (int)Math.Min(int.MaxValue, totalAvailable);
        await db.SaveChangesAsync(cancellationToken);
    }
}
