using Microsoft.Data.Sqlite;
using Microsoft.Data.SqlClient;
using System.Data.Common;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using UniHop.Data;
using UniHop.Models;

namespace UniHop.Services;

// Project-only payout ledger with self-service simulated withdrawals and legacy manual requests.
// A simulated withdrawal never initiates a bank transfer.
// Supports the project SQLite and SQL Server databases; not for production money movement.
public sealed class WalletWithdrawalService(UniHopDb db, IDataProtectionProvider protection)
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static readonly object SchemaGate = new();
    private IDataProtector Protector => protection.CreateProtector("UniHop.Withdrawal.BankDestination.v1");
    private static void Add(DbCommand cmd, string name, object value)
    {
        var p = cmd.CreateParameter(); p.ParameterName = name; p.Value = value; cmd.Parameters.Add(p);
    }
    private DbConnection Connect()
    {
        DbConnection con = db.Database.IsSqlite()
            ? new SqliteConnection(db.Database.GetConnectionString())
            : new SqlConnection(db.Database.GetConnectionString());
        try
        {
            con.Open();
            lock (SchemaGate)
            {
                using var cmd = con.CreateCommand();
                cmd.CommandText = db.Database.IsSqlite() ? """
                    CREATE TABLE IF NOT EXISTS WalletWithdrawalRequests (
                      Id INTEGER PRIMARY KEY AUTOINCREMENT, DriverId INTEGER NOT NULL,
                      AmountCents INTEGER NOT NULL CHECK(AmountCents > 0),
                      Status TEXT NOT NULL CHECK(Status IN ('Pending','Approved','Transferred','Rejected')),
                      BankName TEXT NOT NULL, AccountName TEXT NOT NULL, AccountLast4 TEXT NOT NULL,
                      RequestedAt TEXT NOT NULL, ProcessedAt TEXT NULL, Note TEXT NOT NULL DEFAULT '',
                      AccountProtected TEXT NOT NULL DEFAULT '', DemoRequestKey TEXT NULL
                    );
                    CREATE INDEX IF NOT EXISTS IX_WalletWithdrawals_Driver ON WalletWithdrawalRequests(DriverId);
                    """ : """
                    IF OBJECT_ID(N'dbo.WalletWithdrawalRequests', N'U') IS NULL
                    BEGIN
                      CREATE TABLE dbo.WalletWithdrawalRequests (
                        Id BIGINT IDENTITY(1,1) PRIMARY KEY, DriverId INT NOT NULL,
                        AmountCents BIGINT NOT NULL CHECK(AmountCents > 0),
                        Status NVARCHAR(20) NOT NULL CHECK(Status IN ('Pending','Approved','Transferred','Rejected')),
                        BankName NVARCHAR(80) NOT NULL, AccountName NVARCHAR(100) NOT NULL,
                        AccountLast4 NVARCHAR(4) NOT NULL, RequestedAt NVARCHAR(40) NOT NULL,
                        ProcessedAt NVARCHAR(40) NULL, Note NVARCHAR(200) NOT NULL DEFAULT '',
                        AccountProtected NVARCHAR(MAX) NOT NULL DEFAULT '', DemoRequestKey NVARCHAR(32) NULL
                      );
                      CREATE INDEX IX_WalletWithdrawals_Driver ON dbo.WalletWithdrawalRequests(DriverId);
                    END;
                    IF COL_LENGTH('dbo.WalletWithdrawalRequests','AccountProtected') IS NULL
                      ALTER TABLE dbo.WalletWithdrawalRequests ADD AccountProtected NVARCHAR(MAX) NOT NULL DEFAULT '';
                    IF COL_LENGTH('dbo.WalletWithdrawalRequests','DemoRequestKey') IS NULL
                      ALTER TABLE dbo.WalletWithdrawalRequests ADD DemoRequestKey NVARCHAR(32) NULL;
                    """;
                cmd.ExecuteNonQuery();
                if (db.Database.IsSqlite())
                {
                    cmd.CommandText = "PRAGMA table_info(WalletWithdrawalRequests)";
                    var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    using (var reader = cmd.ExecuteReader())
                        while (reader.Read()) columns.Add(reader.GetString(1));
                    if (!columns.Contains("AccountProtected"))
                    {
                        cmd.CommandText = "ALTER TABLE WalletWithdrawalRequests ADD COLUMN AccountProtected TEXT NOT NULL DEFAULT ''";
                        cmd.ExecuteNonQuery();
                    }
                    if (!columns.Contains("DemoRequestKey"))
                    {
                        cmd.CommandText = "ALTER TABLE WalletWithdrawalRequests ADD COLUMN DemoRequestKey TEXT NULL";
                        cmd.ExecuteNonQuery();
                    }
                }
            }
            return con;
        }
        catch { con.Dispose(); throw; }
    }

    public async Task<List<DriverWalletRow>> PaidRowsAsync(int driverId)
    {
        var payments = await (from p in db.Payments.AsNoTracking()
                              join b in db.Bookings.AsNoTracking() on p.BookingId equals b.Id
                              join r in db.RideOffers.AsNoTracking() on b.RideOfferId equals r.Id
                              where r.DriverId == driverId && (b.Status == "Boarded" || b.Status == "Completed") && p.Status == "Paid"
                              select new { p.Id, p.BookingId, p.Amount, p.Method, p.RecordedAt }).ToListAsync();
        return payments.Where(p => p.Amount > 0 && p.Method != "UniHop QR (Demo)")
            .GroupBy(p => p.BookingId).Select(g => g.OrderByDescending(p => p.Id).First())
            .OrderByDescending(p => p.RecordedAt).ThenByDescending(p => p.Id)
            .Select(p => new DriverWalletRow { PaymentId = p.Id, BookingId = p.BookingId, Method = p.Method,
                Gross = p.Amount, Commission = CommissionCalculator.Commission(p.Amount), RecordedAt = p.RecordedAt }).ToList();
    }
    public async Task<long> EarnedCentsAsync(int driverId) => (await PaidRowsAsync(driverId))
        .Where(p => p.Method == "UniHop QR").Sum(p => (long)decimal.Round(p.DriverShare * 100m, 0, MidpointRounding.AwayFromZero));
    private List<WalletWithdrawal> Read(DbConnection con, int? driverId, bool showAccount)
    {
        using var cmd = con.CreateCommand();
        cmd.CommandText = "SELECT Id, DriverId, AmountCents, Status, BankName, AccountName, AccountLast4, RequestedAt, ProcessedAt, Note, AccountProtected, DemoRequestKey FROM WalletWithdrawalRequests" +
                          (driverId.HasValue ? " WHERE DriverId = @driver" : "") + " ORDER BY Id DESC";
        if (driverId.HasValue) Add(cmd, "@driver", driverId.Value);
        using var reader = cmd.ExecuteReader();
        var result = new List<WalletWithdrawal>();
        while (reader.Read()) result.Add(new WalletWithdrawal
        {
            Id = reader.GetInt64(0), DriverId = reader.GetInt32(1), AmountCents = reader.GetInt64(2),
            Status = reader.GetString(3), BankName = reader.GetString(4), AccountName = reader.GetString(5),
            AccountLast4 = reader.GetString(6), RequestedAt = DateTime.Parse(reader.GetString(7), System.Globalization.CultureInfo.InvariantCulture),
            ProcessedAt = reader.IsDBNull(8) ? null : DateTime.Parse(reader.GetString(8), System.Globalization.CultureInfo.InvariantCulture),
            Note = reader.GetString(9),
            IsSimulated = !reader.IsDBNull(11),
            AccountNumber = showAccount && reader.GetString(3) is ("Pending" or "Approved") ? DecodeAccount(reader.GetString(10)) : ""
        });
        return result;
    }
    private string DecodeAccount(string value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        try { return Protector.Unprotect(value); }
        catch (System.Security.Cryptography.CryptographicException) { return ""; }
    }
    public List<WalletWithdrawal> GetRequests(int? driverId = null, bool showAccount = false)
    {
        using var con = Connect();
        return Read(con, driverId, showAccount);
    }
    public async Task<(bool ok, string message)> WithdrawDemoAsync(int driverId, decimal amount, DriverPayoutInfo bank, Guid requestToken)
    {
        if (driverId <= 0 || requestToken == Guid.Empty) return (false, "Invalid withdrawal request. Reload the wallet and try again.");
        if (amount <= 0 || amount != decimal.Round(amount, 2) || amount > 100000m)
            return (false, "Enter a valid withdrawal amount (maximum RM 100,000.00).");
        if (string.IsNullOrWhiteSpace(bank.BankName) || bank.BankName.Length > 80 || string.IsNullOrWhiteSpace(bank.AccountName) || bank.AccountName.Length > 100 ||
            !System.Text.RegularExpressions.Regex.IsMatch(bank.AccountNumber ?? "", @"^[0-9\- ]{6,40}$"))
            return (false, "Save your bank name, account holder name and valid account number first.");
        if (bank.AccountNumber.Count(char.IsDigit) < 6) return (false, "Enter a valid account number.");
        await Gate.WaitAsync();
        try
        {
            // One-server project safeguard; not a substitute for a production ledger and settlement reconciliation.
            var earned = await EarnedCentsAsync(driverId);
            using var con = Connect();
            using var tx = con.BeginTransaction(System.Data.IsolationLevel.Serializable);
            var requestKey = requestToken.ToString("N");
            using (var existing = con.CreateCommand())
            {
                existing.Transaction = tx;
                existing.CommandText = "SELECT COUNT(*) FROM WalletWithdrawalRequests WHERE DriverId=@d AND DemoRequestKey=@key";
                Add(existing, "@d", driverId);
                Add(existing, "@key", requestKey);
                if (Convert.ToInt64(existing.ExecuteScalar()) > 0)
                    return (true, "This simulated withdrawal was already recorded. No bank transfer has occurred.");
            }
            using var used = con.CreateCommand();
            used.Transaction = tx;
            used.CommandText = "SELECT COALESCE(SUM(AmountCents),0) FROM WalletWithdrawalRequests WHERE DriverId=@d AND Status IN ('Pending','Approved','Transferred')";
            Add(used, "@d", driverId);
            var reserved = Convert.ToInt64(used.ExecuteScalar());
            var cents = (long)(amount * 100m);
            if (cents > earned - reserved) return (false, "Insufficient available UniHop QR earnings.");
            using var cmd = con.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO WalletWithdrawalRequests (DriverId, AmountCents, Status, BankName, AccountName, AccountLast4, RequestedAt, ProcessedAt, Note, AccountProtected, DemoRequestKey)
                VALUES (@driver, @amount, 'Transferred', @bank, @name, @last4, @date, @date, @note, @account, @key)
                """;
            Add(cmd, "@driver", driverId);
            Add(cmd, "@amount", cents);
            Add(cmd, "@bank", bank.BankName.Trim());
            Add(cmd, "@name", bank.AccountName.Trim());
            var digits = new string(bank.AccountNumber!.Where(char.IsDigit).ToArray());
            Add(cmd, "@last4", digits.Length <= 4 ? digits : digits[^4..]);
            Add(cmd, "@date", DateTime.UtcNow.ToString("O"));
            Add(cmd, "@account", Protector.Protect(digits));
            // The legacy schema uses Transferred for consumed balances. DemoRequestKey explicitly
            // distinguishes simulation from a real manual transfer in every displayed status.
            Add(cmd, "@key", requestKey);
            Add(cmd, "@note", "Self-service demo withdrawal. No bank transfer occurred.");
            cmd.ExecuteNonQuery();
            tx.Commit();
            return (true, "Demo withdrawal completed. Your available wallet balance has been reduced. No bank transfer has occurred.");
        }
        finally { Gate.Release(); }
    }
    public async Task<bool> CancelPendingAsync(int driverId, long requestId)
    {
        if (driverId <= 0 || requestId <= 0) return false;
        await Gate.WaitAsync();
        try
        {
            using var con = Connect();
            using var cmd = con.CreateCommand();
            cmd.CommandText = """
                UPDATE WalletWithdrawalRequests SET Status='Rejected', ProcessedAt=@now, Note=@note
                WHERE Id=@id AND DriverId=@driver AND Status='Pending' AND DemoRequestKey IS NULL
                """;
            Add(cmd, "@now", DateTime.UtcNow.ToString("O"));
            Add(cmd, "@note", WalletWithdrawal.DriverCancelledNote);
            Add(cmd, "@id", requestId);
            Add(cmd, "@driver", driverId);
            return cmd.ExecuteNonQuery() == 1;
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
                UPDATE WalletWithdrawalRequests SET Status=@new, ProcessedAt=@now, Note=@note
                WHERE Id=@id AND Status=@old AND DemoRequestKey IS NULL
                """;
            Add(cmd, "@new", transition.to);
            Add(cmd, "@old", transition.from);
            Add(cmd, "@id", requestId);
            Add(cmd, "@note", (note ?? "").Trim()[..Math.Min((note ?? "").Trim().Length, 200)]);
            Add(cmd, "@now", DateTime.UtcNow.ToString("O"));
            return cmd.ExecuteNonQuery() == 1;
        }
        finally { Gate.Release(); }
    }
}
