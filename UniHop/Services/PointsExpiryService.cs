using System.Data;
using Microsoft.EntityFrameworkCore;
using UniHop.Data;
using UniHop.Models;

namespace UniHop.Services;

/// <summary>
/// Manages loyalty points expiration and keeps the user's points balance consistent with the points ledger.
/// </summary>
public sealed class PointsExpiryService(UniHopDb db)
{
    private const int PointsValidityYears = 1;

    private const string ExpiryMarker = "Expired points for entry #";

    /// <summary>
    /// Represents one individual batch of earned loyalty points.
    /// Each batch has its own expiration date and remaining balance.
    /// </summary>
    private sealed class PointsLot(PointsEntry entry)
    {
        public PointsEntry Entry { get; } = entry;

        public int UnusedPoints { get; set; } = Math.Max(0, entry.Delta);

        public DateTime ExpiresAt { get; } =
            entry.ExpiresAt ?? entry.RecordedAt.AddYears(PointsValidityYears);
    }

    /// <summary>
    /// Synchronizes a user's loyalty points before the user accesses an authenticated MVC action.
    ///
    /// The method:
    /// 1. Imports an existing points balance if no ledger exists.
    /// 2. Assigns an expiry date to legacy points.
    /// 3. Reconstructs remaining points from the ledger.
    /// 4. Applies points expiration.
    /// 5. Updates the user's available points balance.
    /// </summary>
    public async Task SyncUserAsync(
        int userId,
        CancellationToken cancellationToken = default)
    {
        if (userId <= 0)
        {
            return;
        }

        // Use a transaction to keep ledger reconciliation and balance updates together.
        await using var transaction = db.Database.CurrentTransaction is null
            ? await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken)
            : null;

        var user = await db.Users
            .FirstOrDefaultAsync(
                u => u.Id == userId,
                cancellationToken);

        if (user is null)
        {
            if (transaction is not null) await transaction.CommitAsync(cancellationToken);
            return;
        }

        // Retrieve all points transactions in chronological order.
        var ledger = await db.PointsLedger
            .Where(p => p.UserId == userId)
            .OrderBy(p => p.RecordedAt)
            .ThenBy(p => p.Id)
            .ToListAsync(cancellationToken);

        // Import an opening balance for legacy accounts that have points but do not yet have any points ledger records.
        if (ledger.Count == 0 && user.Points > 0)
        {
            var openingBalance = new PointsEntry
            {
                UserId = userId,
                Delta = user.Points,
                RemainingPoints = user.Points,
                Reason = "Opening balance imported for points expiry",
                RecordedAt = DateTime.UtcNow,
                ExpiresAt = DateTime.UtcNow.AddYears(PointsValidityYears)
            };

            db.PointsLedger.Add(openingBalance);

            await db.SaveChangesAsync(cancellationToken);

            ledger.Add(openingBalance);
        }

        // Each positive transaction represents an individual points batch with its own expiration date.
        var lots = new List<PointsLot>();

        foreach (var entry in ledger)
        {
            if (entry.Delta > 0)
            {
                // Existing positive points without an expiry date receive the standard one-year validity period.
                if (!entry.ExpiresAt.HasValue)
                {
                    entry.ExpiresAt =
                        entry.RecordedAt.AddYears(PointsValidityYears);
                }

                lots.Add(new PointsLot(entry));

                continue;
            }

            // Ignore zero-value transactions.
            if (entry.Delta == 0)
            {
                continue;
            }

            var deductionAmount = -(long)entry.Delta;

            // Expiration deductions are linked to their original points batch so that they cannot be deducted twice.
            if (entry.Reason.StartsWith(
                    ExpiryMarker,
                    StringComparison.Ordinal) &&
                int.TryParse(
                    entry.Reason[ExpiryMarker.Length..],
                    out var expiredEntryId))
            {
                var expiredLot = lots.FirstOrDefault(
                    lot => lot.Entry.Id == expiredEntryId);

                if (expiredLot is not null)
                {
                    var deducted = Math.Min(
                        deductionAmount,
                        expiredLot.UnusedPoints);

                    expiredLot.UnusedPoints -= (int)deducted;
                }

                continue;
            }

            // Normal negative transactions represent points spent through reward redemption or other deductions.
            //
            // Always consume the earliest-expiring points first.
            foreach (var lot in lots
                .Where(lot =>
                    lot.UnusedPoints > 0 &&
                    lot.ExpiresAt > entry.RecordedAt)
                .OrderBy(lot => lot.ExpiresAt)
                .ThenBy(lot => lot.Entry.Id))
            {
                if (deductionAmount <= 0)
                {
                    break;
                }

                var consumed = (int)Math.Min(
                    deductionAmount,
                    lot.UnusedPoints);

                lot.UnusedPoints -= consumed;
                deductionAmount -= consumed;
            }
        }

        var currentUtcTime = DateTime.UtcNow;

        long totalAvailablePoints = 0;

        // Apply expiration to each points batch.
        foreach (var lot in lots)
        {
            if (lot.ExpiresAt <= currentUtcTime &&
                lot.UnusedPoints > 0)
            {
                // Create one negative ledger entry for the remaining points in this expired batch.
                var expiredPoints = lot.UnusedPoints;

                db.PointsLedger.Add(new PointsEntry
                {
                    UserId = userId,
                    Delta = -expiredPoints,
                    RemainingPoints = 0,
                    Reason = ExpiryMarker + lot.Entry.Id,
                    RecordedAt = currentUtcTime
                });

                // Prevent the expired batch from contributing to the available points balance.
                lot.UnusedPoints = 0;
            }

            // Update the remaining points in the original positive points batch.
            lot.Entry.RemainingPoints = lot.UnusedPoints;

            // Only unexpired points contribute to the user's balance.
            if (lot.ExpiresAt > currentUtcTime)
            {
                totalAvailablePoints += lot.UnusedPoints;
            }
        }

        // Keep the user's available points balance synchronized with the points ledger.
        user.Points = (int)Math.Min(
            int.MaxValue,
            totalAvailablePoints);

        await db.SaveChangesAsync(cancellationToken);

        if (transaction is not null) await transaction.CommitAsync(cancellationToken);
    }
}
