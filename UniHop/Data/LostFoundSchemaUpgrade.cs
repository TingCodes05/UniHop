using System.Data;
using Microsoft.EntityFrameworkCore;

namespace UniHop.Data;

/// <summary>
/// Creates and upgrades the Lost & Found database schema.
/// Safe to run repeatedly because all table, index and column
/// creation operations check whether the objects already exist.
/// </summary>
public static class LostFoundSchemaUpgrade
{
    public static void Apply(UniHopDb db)
    {
        ArgumentNullException.ThrowIfNull(db);

        if (!db.Database.IsSqlite())
        {
            throw new NotSupportedException(
                "LostFoundSchemaUpgrade currently supports SQLite only.");
        }

        // EnsureCreated() must run before this upgrade.
        if (!SqliteTableExists(db, "LostFound"))
        {
            throw new InvalidOperationException(
                "The LostFound table does not exist. " +
                "Make sure db.Database.EnsureCreated() runs before " +
                "LostFoundSchemaUpgrade.Apply(db).");
        }

        using var transaction = db.Database.BeginTransaction();

        // Add new columns to the existing LostFound table.
        AddColumnIfMissing(
            db,
            "LostFound",
            "ImageKey",
            """ALTER TABLE "LostFound" ADD COLUMN "ImageKey" TEXT NULL;""");

        AddColumnIfMissing(
            db,
            "LostFound",
            "ExpiresAt",
            """ALTER TABLE "LostFound" ADD COLUMN "ExpiresAt" TEXT NULL;""");

        AddColumnIfMissing(
            db,
            "LostFound",
            "ClosedAt",
            """ALTER TABLE "LostFound" ADD COLUMN "ClosedAt" TEXT NULL;""");

        // Create claims table.
        db.Database.ExecuteSqlRaw(
            """
            CREATE TABLE IF NOT EXISTS "LostFoundClaims"
            (
                "Id" INTEGER NOT NULL
                    CONSTRAINT "PK_LostFoundClaims"
                    PRIMARY KEY AUTOINCREMENT,

                "ReportId" INTEGER NOT NULL,
                "ClaimantId" INTEGER NOT NULL,
                "ClaimDetails" TEXT NOT NULL,
                "ProofDetails" TEXT NULL,
                "Status" TEXT NOT NULL,
                "ReviewedById" INTEGER NULL,
                "ReviewNote" TEXT NULL,
                "CreatedAt" TEXT NOT NULL,
                "ReviewedAt" TEXT NULL,
                "UpdatedAt" TEXT NULL,

                CONSTRAINT "FK_LostFoundClaims_LostFound_ReportId"
                    FOREIGN KEY ("ReportId")
                    REFERENCES "LostFound" ("Id")
                    ON DELETE RESTRICT,

                CONSTRAINT "FK_LostFoundClaims_Users_ClaimantId"
                    FOREIGN KEY ("ClaimantId")
                    REFERENCES "Users" ("Id")
                    ON DELETE RESTRICT,

                CONSTRAINT "FK_LostFoundClaims_Users_ReviewedById"
                    FOREIGN KEY ("ReviewedById")
                    REFERENCES "Users" ("Id")
                    ON DELETE RESTRICT
            );
            """);

        // Create handover table.
        db.Database.ExecuteSqlRaw(
            """
            CREATE TABLE IF NOT EXISTS "LostFoundHandovers"
            (
                "Id" INTEGER NOT NULL
                    CONSTRAINT "PK_LostFoundHandovers"
                    PRIMARY KEY AUTOINCREMENT,

                "ReportId" INTEGER NOT NULL,
                "ClaimId" INTEGER NOT NULL,
                "ScheduledAt" TEXT NOT NULL,
                "Location" TEXT NOT NULL,
                "Notes" TEXT NULL,
                "Status" TEXT NOT NULL,
                "ReporterConfirmedAt" TEXT NULL,
                "ClaimantConfirmedAt" TEXT NULL,
                "CompletedAt" TEXT NULL,
                "CreatedAt" TEXT NOT NULL,
                "UpdatedAt" TEXT NULL,

                CONSTRAINT "FK_LostFoundHandovers_LostFound_ReportId"
                    FOREIGN KEY ("ReportId")
                    REFERENCES "LostFound" ("Id")
                    ON DELETE RESTRICT,

                CONSTRAINT "FK_LostFoundHandovers_LostFoundClaims_ClaimId"
                    FOREIGN KEY ("ClaimId")
                    REFERENCES "LostFoundClaims" ("Id")
                    ON DELETE RESTRICT
            );
            """);

        // Create activity history table.
        db.Database.ExecuteSqlRaw(
            """
            CREATE TABLE IF NOT EXISTS "LostFoundActivities"
            (
                "Id" INTEGER NOT NULL
                    CONSTRAINT "PK_LostFoundActivities"
                    PRIMARY KEY AUTOINCREMENT,

                "ReportId" INTEGER NOT NULL,
                "ClaimId" INTEGER NULL,
                "ActorId" INTEGER NOT NULL,
                "Action" TEXT NOT NULL,
                "Details" TEXT NULL,
                "CreatedAt" TEXT NOT NULL,

                CONSTRAINT "FK_LostFoundActivities_LostFound_ReportId"
                    FOREIGN KEY ("ReportId")
                    REFERENCES "LostFound" ("Id")
                    ON DELETE RESTRICT,

                CONSTRAINT "FK_LostFoundActivities_LostFoundClaims_ClaimId"
                    FOREIGN KEY ("ClaimId")
                    REFERENCES "LostFoundClaims" ("Id")
                    ON DELETE RESTRICT,

                CONSTRAINT "FK_LostFoundActivities_Users_ActorId"
                    FOREIGN KEY ("ActorId")
                    REFERENCES "Users" ("Id")
                    ON DELETE RESTRICT
            );
            """);

        // Claim indexes.
        db.Database.ExecuteSqlRaw(
            """
            CREATE INDEX IF NOT EXISTS
                "IX_LostFoundClaims_ReportId_Status"
            ON "LostFoundClaims" ("ReportId", "Status");
            """);

        db.Database.ExecuteSqlRaw(
            """
            CREATE INDEX IF NOT EXISTS
                "IX_LostFoundClaims_ClaimantId_CreatedAt"
            ON "LostFoundClaims" ("ClaimantId", "CreatedAt");
            """);

        // Handover indexes.
        db.Database.ExecuteSqlRaw(
            """
            CREATE UNIQUE INDEX IF NOT EXISTS
                "IX_LostFoundHandovers_ClaimId"
            ON "LostFoundHandovers" ("ClaimId");
            """);

        db.Database.ExecuteSqlRaw(
            """
            CREATE INDEX IF NOT EXISTS
                "IX_LostFoundHandovers_ReportId_Status"
            ON "LostFoundHandovers" ("ReportId", "Status");
            """);

        // Activity history index.
        db.Database.ExecuteSqlRaw(
            """
            CREATE INDEX IF NOT EXISTS
                "IX_LostFoundActivities_ReportId_CreatedAt"
            ON "LostFoundActivities" ("ReportId", "CreatedAt");
            """);

        transaction.Commit();
    }

    private static void AddColumnIfMissing(
        UniHopDb db,
        string table,
        string column,
        string alterSql)
    {
        if (SqliteColumnExists(db, table, column))
        {
            return;
        }

        // Only complete, constant SQL statements from Apply are passed here.
        db.Database.ExecuteSqlRaw(alterSql);
    }

    private static bool SqliteTableExists(
        UniHopDb db,
        string table)
    {
        var connection = db.Database.GetDbConnection();
        bool closeAfter = connection.State != ConnectionState.Open;

        if (closeAfter)
        {
            connection.Open();
        }

        try
        {
            using var command = connection.CreateCommand();

            command.CommandText =
                """
                SELECT COUNT(*)
                FROM sqlite_master
                WHERE type = 'table'
                  AND name = $table;
                """;

            var parameter = command.CreateParameter();
            parameter.ParameterName = "$table";
            parameter.Value = table;
            command.Parameters.Add(parameter);

            return Convert.ToInt32(command.ExecuteScalar()) > 0;
        }
        finally
        {
            if (closeAfter)
            {
                connection.Close();
            }
        }
    }

    private static bool SqliteColumnExists(
        UniHopDb db,
        string table,
        string column)
    {
        var connection = db.Database.GetDbConnection();
        bool closeAfter = connection.State != ConnectionState.Open;

        if (closeAfter)
        {
            connection.Open();
        }

        try
        {
            using var command = connection.CreateCommand();

            command.CommandText = $"PRAGMA table_info(\"{table}\");";

            using var reader = command.ExecuteReader();

            while (reader.Read())
            {
                // PRAGMA table_info column 1 contains the column name.
                string existingColumn = reader.GetString(1);

                if (string.Equals(
                    existingColumn,
                    column,
                    StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }
        finally
        {
            if (closeAfter)
            {
                connection.Close();
            }
        }
    }
}