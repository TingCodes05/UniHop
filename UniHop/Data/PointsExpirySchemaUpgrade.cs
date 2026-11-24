using System.Data;
using Microsoft.EntityFrameworkCore;

namespace UniHop.Data;

/// <summary>
/// Add two PointsLedger columns to existing databases without dropping tables,
/// re-seeding users, or removing the student's rides, bookings and payments.
/// Execute after EnsureCreated() and before DemoSeeder.Seed().
/// </summary>
public static class PointsExpirySchemaUpgrade
{
    public static void Apply(UniHopDb db)
    {
        if (db.Database.IsSqlite())
        {
            var conn = db.Database.GetDbConnection();
            var wasClosed = conn.State != ConnectionState.Open;
            if (wasClosed) conn.Open();
            HashSet<string> columns = new(StringComparer.OrdinalIgnoreCase);
            try
            {
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "PRAGMA table_info(\"PointsLedger\");";
                using var reader = cmd.ExecuteReader();
                while (reader.Read()) columns.Add(reader.GetString(1));
            }
            finally { if (wasClosed) conn.Close(); }
            if (!columns.Contains("ExpiresAt"))
                db.Database.ExecuteSqlRaw("ALTER TABLE \"PointsLedger\" ADD COLUMN \"ExpiresAt\" TEXT NULL;");
            if (!columns.Contains("RemainingPoints"))
                db.Database.ExecuteSqlRaw("ALTER TABLE \"PointsLedger\" ADD COLUMN \"RemainingPoints\" INTEGER NOT NULL DEFAULT 0;");
        }
        else if (db.Database.IsSqlServer())
        {
            db.Database.ExecuteSqlRaw("IF COL_LENGTH('dbo.PointsLedger','ExpiresAt') IS NULL ALTER TABLE [dbo].[PointsLedger] ADD [ExpiresAt] datetime2 NULL;");
            db.Database.ExecuteSqlRaw("IF COL_LENGTH('dbo.PointsLedger','RemainingPoints') IS NULL ALTER TABLE [dbo].[PointsLedger] ADD [RemainingPoints] int NOT NULL CONSTRAINT [DF_PointsLedger_RemainingPoints] DEFAULT 0;");
        }
    }
}
