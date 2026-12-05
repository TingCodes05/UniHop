using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using UniHop.Data;
using UniHop.Models;

namespace UniHop.Services;

// Project-only manual payout ledger. Never presents local statuses as actual bank transfers.
// Default SQLite provider only. Do not use this service for production money movement.
public sealed class WalletWithdrawalService(UniHopDb db)
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private SqliteConnection Connect()
    {
        if (!db.Database.IsSqlite())
            throw new InvalidOperationException("The project wallet withdrawal ledger currently requires SQLite.");
        var connection = new SqliteConnection(db.Database.GetConnectionString());
        connection.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS WalletWithdrawalRequests (
              Id INTEGER PRIMARY KEY AUTOINCREMENT,
              DriverId INTEGER NOT NULL,
              AmountCents INTEGER NOT NULL CHECK(AmountCents > 0),
              Status TEXT NOT NULL CHECK(Status IN ('Pending','Approved','Transferred','Rejected')),
              BankName TEXT NOT NULL,
              AccountName TEXT NOT NULL,
              AccountLast4 TEXT NOT NULL,
              RequestedAt TEXT NOT NULL,
              ProcessedAt TEXT NULL,
              Note TEXT NOT NULL DEFAULT ''
            );
            CREATE INDEX IF NOT EXISTS IX_WalletWithdrawals_Driver ON WalletWithdrawalRequests(DriverId);
            """;
        cmd.ExecuteNonQuery();
        return connection;
    }
    public async Task<long> EarnedCentsAsync(int driverId)
    {
        var payments = await (from p in db.Payments.AsNoTracking()
                              join b in db.Bookings.AsNoTracking() on p.BookingId equals b.Id
                              join r in db.RideOffers.AsNoTracking() on b.RideOfferId equals r.Id
                              where r.DriverId == driverId && b.Status == "Completed" && p.Status == "Paid" && p.Method != "Cash" && p.Method != "DuitNow QR" && p.Method != "UniHop QR (Demo)"
                              select new { p.Amount, p.Id, p.BookingId }).ToListAsync();
        // Prevent multiple local payment rows for one booking from inflating the withdrawal ledger:
        // distinct payment rows are legitimate only when the payment design supports installments.
        return payments.GroupBy(p => p.BookingId).Sum(g =>
        {
            var p = g.OrderByDescending(x => x.Id).First();
            return (long)decimal.Round((p.Amount - decimal.Round(p.Amount * .10m, 2, MidpointRounding.AwayFromZero)) * 100m, 0);
        });
    }
    private static List<WalletWithdrawal> Read(SqliteConnection con, int? driverId)
    {
        using var cmd = con.CreateCommand();
        cmd.CommandText = "SELECT Id, DriverId, AmountCents, Status, BankName, AccountName, AccountLast4, RequestedAt, ProcessedAt, Note FROM WalletWithdrawalRequests" +
                          (driverId.HasValue ? " WHERE DriverId = $driver" : "") + " ORDER BY Id DESC";
        if (driverId.HasValue) cmd.Parameters.AddWithValue("$driver", driverId.Value);
        using var reader = cmd.ExecuteReader();
        var result = new List<WalletWithdrawal>();
        while (reader.Read()) result.Add(new WalletWithdrawal
        {
            Id = reader.GetInt64(0), DriverId = reader.GetInt32(1), AmountCents = reader.GetInt64(2),
            Status = reader.GetString(3), BankName = reader.GetString(4), AccountName = reader.GetString(5),
            AccountLast4 = reader.GetString(6), RequestedAt = DateTime.Parse(reader.GetString(7), System.Globalization.CultureInfo.InvariantCulture),
            ProcessedAt = reader.IsDBNull(8) ? null : DateTime.Parse(reader.GetString(8), System.Globalization.CultureInfo.InvariantCulture),
            Note = reader.GetString(9)
        });
        return result;
    }
    public List<WalletWithdrawal> GetRequests(int? driverId = null)
    {
        using var con = Connect();
        return Read(con, driverId);
    }
    public async Task<(bool ok, string message)> RequestAsync(int driverId, decimal amount, DriverPayoutInfo bank)
    {
        if (amount <= 0 || amount != decimal.Round(amount, 2) || amount > 100000m)
            return (false, "Enter a valid withdrawal amount (maximum RM 100,000.00).");
        if (string.IsNullOrWhiteSpace(bank.BankName) || string.IsNullOrWhiteSpace(bank.AccountName) ||
            !System.Text.RegularExpressions.Regex.IsMatch(bank.AccountNumber ?? "", @"^[0-9\- ]{6,40}$"))
            return (false, "Save your bank name, account holder name and valid account number first.");
        await Gate.WaitAsync();
        try
        {
            // One-server project safeguard; not a substitute for a production ledger and settlement reconciliation.
            var earned = await EarnedCentsAsync(driverId);
            using var con = Connect();
            using var tx = con.BeginTransaction(System.Data.IsolationLevel.Serializable);
            using var used = con.CreateCommand();
            used.Transaction = tx;
            used.CommandText = "SELECT COALESCE(SUM(AmountCents),0) FROM WalletWithdrawalRequests WHERE DriverId=$d AND Status IN ('Pending','Approved','Transferred')";
            used.Parameters.AddWithValue("$d", driverId);
            var reserved = Convert.ToInt64(used.ExecuteScalar());
            var cents = (long)(amount * 100m);
            if (cents > earned - reserved) return (false, "Insufficient available recorded electronic earnings.");
            using var cmd = con.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO WalletWithdrawalRequests (DriverId, AmountCents, Status, BankName, AccountName, AccountLast4, RequestedAt, Note)
                VALUES ($driver, $amount, 'Pending', $bank, $name, $last4, $date, '')
                """;
            cmd.Parameters.AddWithValue("$driver", driverId);
            cmd.Parameters.AddWithValue("$amount", cents);
            cmd.Parameters.AddWithValue("$bank", bank.BankName.Trim());
            cmd.Parameters.AddWithValue("$name", bank.AccountName.Trim());
            var digits = new string(bank.AccountNumber!.Where(char.IsDigit).ToArray());
            cmd.Parameters.AddWithValue("$last4", digits.Length <= 4 ? digits : digits[^4..]);
            cmd.Parameters.AddWithValue("$date", DateTime.UtcNow.ToString("O"));
            cmd.ExecuteNonQuery();
            tx.Commit();
            return (true, "Withdrawal request submitted for administrator review. No bank transfer has occurred.");
        }
        finally { Gate.Release(); }
    }
    public async Task<bool> UpdateStatusAsync(long requestId, string action, string note)
    {
        var transition = action switch
        {
            "Approve" => (from: "Pending", to: "Approved"),
            "Reject" => (from: "Pending", to: "Rejected"),
            "MarkTransferred" => (from: "Approved", to: "Transferred"),
            _ => (from: "", to: "")
        };
        if (transition.from == "") return false;
        if (action == "MarkTransferred" && string.IsNullOrWhiteSpace(note)) return false;
        await Gate.WaitAsync();
        try
        {
            using var con = Connect();
            using var cmd = con.CreateCommand();
            cmd.CommandText = """
                UPDATE WalletWithdrawalRequests SET Status=$new, ProcessedAt=$now, Note=$note
                WHERE Id=$id AND Status=$old
                """;
            cmd.Parameters.AddWithValue("$new", transition.to);
            cmd.Parameters.AddWithValue("$old", transition.from);
            cmd.Parameters.AddWithValue("$id", requestId);
            cmd.Parameters.AddWithValue("$note", (note ?? "").Trim()[..Math.Min((note ?? "").Trim().Length, 200)]);
            cmd.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
            return cmd.ExecuteNonQuery() == 1;
        }
        finally { Gate.Release(); }
    }
}
