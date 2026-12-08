using System.Data;
using Microsoft.EntityFrameworkCore;

namespace UniHop.Data;

/// <summary>
/// Creates and upgrades the Lost & Found tables for SQLite.
/// Safe to execute repeatedly during application startup.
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

        if (!SqliteTableExists(db, "LostFound"))
        {
            throw new InvalidOperationException(
                "The LostFound table does not exist. Ensure the database is created before running this upgrade.");
        }

        if (!SqliteTableExists(db, "Users"))
        {
            throw new InvalidOperationException(
                "The Users table does not exist. Ensure the database is created before running this upgrade.");
        }

        using var transaction = db.Database.BeginTransaction();

        AddColumnIfMissing(
            db, "LostFound", "ImageKey",
            "ALTER TABLE \"LostFound\" ADD COLUMN \"ImageKey\" TEXT NULL;");

        AddColumnIfMissing(
            db, "LostFound", "ExpiresAt",
            "ALTER TABLE \"LostFound\" ADD COLUMN \"ExpiresAt\" TEXT NULL;");

        AddColumnIfMissing(
            db, "LostFound", "ClosedAt",
            "ALTER TABLE \"LostFound\" ADD COLUMN \"ClosedAt\" TEXT NULL;");

        CreateClaimsTable(db);
        CreateHandoversTable(db);
        CreateActivitiesTable(db);

        EnsureClaimsColumns(db);
        EnsureHandoversColumns(db);
        EnsureActivitiesColumns(db);

        ConsolidateDuplicateHandovers(db);
        CreateIndexes(db);

        transaction.Commit();
    }

    private static void CreateClaimsTable(UniHopDb db)
    {
        db.Database.ExecuteSqlRaw(
            """
            CREATE TABLE IF NOT EXISTS "LostFoundClaims"
            (
                "Id" INTEGER NOT NULL
                    CONSTRAINT "PK_LostFoundClaims" PRIMARY KEY AUTOINCREMENT,
                "ReportId" INTEGER NOT NULL,
                "ClaimantId" INTEGER NOT NULL,
                "ClaimDetails" TEXT NOT NULL,
                "ProofDetails" TEXT NULL,
                "ProofImageKey" TEXT NULL,
                "Status" TEXT NOT NULL,
                "ReviewedById" INTEGER NULL,
                "ReviewNote" TEXT NULL,
                "CreatedAt" TEXT NOT NULL,
                "ReviewedAt" TEXT NULL,
                "UpdatedAt" TEXT NULL,
                CONSTRAINT "FK_LostFoundClaims_LostFound_ReportId"
                    FOREIGN KEY ("ReportId") REFERENCES "LostFound" ("Id") ON DELETE RESTRICT,
                CONSTRAINT "FK_LostFoundClaims_Users_ClaimantId"
                    FOREIGN KEY ("ClaimantId") REFERENCES "Users" ("Id") ON DELETE RESTRICT,
                CONSTRAINT "FK_LostFoundClaims_Users_ReviewedById"
                    FOREIGN KEY ("ReviewedById") REFERENCES "Users" ("Id") ON DELETE RESTRICT
            );
            """);
    }

    private static void CreateHandoversTable(UniHopDb db)
    {
        db.Database.ExecuteSqlRaw(
            """
            CREATE TABLE IF NOT EXISTS "LostFoundHandovers"
            (
                "Id" INTEGER NOT NULL
                    CONSTRAINT "PK_LostFoundHandovers" PRIMARY KEY AUTOINCREMENT,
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
                    FOREIGN KEY ("ReportId") REFERENCES "LostFound" ("Id") ON DELETE RESTRICT,
                CONSTRAINT "FK_LostFoundHandovers_LostFoundClaims_ClaimId"
                    FOREIGN KEY ("ClaimId") REFERENCES "LostFoundClaims" ("Id") ON DELETE RESTRICT
            );
            """);
    }

    private static void CreateActivitiesTable(UniHopDb db)
    {
        db.Database.ExecuteSqlRaw(
            """
            CREATE TABLE IF NOT EXISTS "LostFoundActivities"
            (
                "Id" INTEGER NOT NULL
                    CONSTRAINT "PK_LostFoundActivities" PRIMARY KEY AUTOINCREMENT,
                "ReportId" INTEGER NOT NULL,
                "ClaimId" INTEGER NULL,
                "ActorId" INTEGER NOT NULL,
                "Action" TEXT NOT NULL,
                "Details" TEXT NULL,
                "CreatedAt" TEXT NOT NULL,
                CONSTRAINT "FK_LostFoundActivities_LostFound_ReportId"
                    FOREIGN KEY ("ReportId") REFERENCES "LostFound" ("Id") ON DELETE RESTRICT,
                CONSTRAINT "FK_LostFoundActivities_LostFoundClaims_ClaimId"
                    FOREIGN KEY ("ClaimId") REFERENCES "LostFoundClaims" ("Id") ON DELETE RESTRICT,
                CONSTRAINT "FK_LostFoundActivities_Users_ActorId"
                    FOREIGN KEY ("ActorId") REFERENCES "Users" ("Id") ON DELETE RESTRICT
            );
            """);
    }

    private static void EnsureClaimsColumns(UniHopDb db)
    {
        AddColumnIfMissing(
            db, "LostFoundClaims", "ProofDetails",
            "ALTER TABLE \"LostFoundClaims\" ADD COLUMN \"ProofDetails\" TEXT NULL;");

        AddColumnIfMissing(
            db, "LostFoundClaims", "ProofImageKey",
            "ALTER TABLE \"LostFoundClaims\" ADD COLUMN \"ProofImageKey\" TEXT NULL;");

        AddColumnIfMissing(
            db, "LostFoundClaims", "ReviewedById",
            "ALTER TABLE \"LostFoundClaims\" ADD COLUMN \"ReviewedById\" INTEGER NULL;");

        AddColumnIfMissing(
            db, "LostFoundClaims", "ReviewNote",
            "ALTER TABLE \"LostFoundClaims\" ADD COLUMN \"ReviewNote\" TEXT NULL;");

        AddColumnIfMissing(
            db, "LostFoundClaims", "ReviewedAt",
            "ALTER TABLE \"LostFoundClaims\" ADD COLUMN \"ReviewedAt\" TEXT NULL;");

        AddColumnIfMissing(
            db, "LostFoundClaims", "UpdatedAt",
            "ALTER TABLE \"LostFoundClaims\" ADD COLUMN \"UpdatedAt\" TEXT NULL;");
    }

    private static void EnsureHandoversColumns(UniHopDb db)
    {
        AddColumnIfMissing(
            db, "LostFoundHandovers", "Notes",
            "ALTER TABLE \"LostFoundHandovers\" ADD COLUMN \"Notes\" TEXT NULL;");

        AddColumnIfMissing(
            db, "LostFoundHandovers", "ReporterConfirmedAt",
            "ALTER TABLE \"LostFoundHandovers\" ADD COLUMN \"ReporterConfirmedAt\" TEXT NULL;");

        AddColumnIfMissing(
            db, "LostFoundHandovers", "ClaimantConfirmedAt",
            "ALTER TABLE \"LostFoundHandovers\" ADD COLUMN \"ClaimantConfirmedAt\" TEXT NULL;");

        AddColumnIfMissing(
            db, "LostFoundHandovers", "CompletedAt",
            "ALTER TABLE \"LostFoundHandovers\" ADD COLUMN \"CompletedAt\" TEXT NULL;");

        AddColumnIfMissing(
            db, "LostFoundHandovers", "UpdatedAt",
            "ALTER TABLE \"LostFoundHandovers\" ADD COLUMN \"UpdatedAt\" TEXT NULL;");
    }

    private static void EnsureActivitiesColumns(UniHopDb db)
    {
        AddColumnIfMissing(
            db, "LostFoundActivities", "ClaimId",
            "ALTER TABLE \"LostFoundActivities\" ADD COLUMN \"ClaimId\" INTEGER NULL;");

        AddColumnIfMissing(
            db, "LostFoundActivities", "Details",
            "ALTER TABLE \"LostFoundActivities\" ADD COLUMN \"Details\" TEXT NULL;");
    }

    private static void ConsolidateDuplicateHandovers(UniHopDb db)
    {
        db.Database.ExecuteSqlRaw(
            """
            DELETE FROM "LostFoundHandovers"
            WHERE "Id" NOT IN
            (
                SELECT "Id"
                FROM
                (
                    SELECT
                        "Id",
                        ROW_NUMBER() OVER
                        (
                            PARTITION BY "ClaimId"
                            ORDER BY
                                CASE WHEN "Status" = 'Completed' THEN 0 ELSE 1 END,
                                COALESCE("UpdatedAt", "CreatedAt") DESC,
                                "Id" DESC
                        ) AS row_number
                    FROM "LostFoundHandovers"
                ) AS ranked
                WHERE row_number = 1
            );
            """);
    }

    private static void CreateIndexes(UniHopDb db)
    {
        db.Database.ExecuteSqlRaw(
            """
            CREATE INDEX IF NOT EXISTS "IX_LostFoundClaims_ReportId_Status"
            ON "LostFoundClaims" ("ReportId", "Status");
            """);

        db.Database.ExecuteSqlRaw(
            """
            CREATE INDEX IF NOT EXISTS "IX_LostFoundClaims_ClaimantId_CreatedAt"
            ON "LostFoundClaims" ("ClaimantId", "CreatedAt");
            """);

        db.Database.ExecuteSqlRaw(
            """
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_LostFoundHandovers_ClaimId"
            ON "LostFoundHandovers" ("ClaimId");
            """);

        db.Database.ExecuteSqlRaw(
            """
            CREATE INDEX IF NOT EXISTS "IX_LostFoundHandovers_ReportId_Status"
            ON "LostFoundHandovers" ("ReportId", "Status");
            """);

        db.Database.ExecuteSqlRaw(
            """
            CREATE INDEX IF NOT EXISTS "IX_LostFoundActivities_ReportId_CreatedAt"
            ON "LostFoundActivities" ("ReportId", "CreatedAt");
            """);

        db.Database.ExecuteSqlRaw(
            """
            CREATE INDEX IF NOT EXISTS "IX_LostFoundActivities_ClaimId"
            ON "LostFoundActivities" ("ClaimId");
            """);
    }

    private static void AddColumnIfMissing(
        UniHopDb db,
        string table,
        string column,
        string alterSql)
    {
        if (!SqliteTableExists(db, table))
        {
            throw new InvalidOperationException(
                $"The required table '{table}' does not exist while adding '{column}'.");
        }

        if (SqliteColumnExists(db, table, column))
        {
            return;
        }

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
                "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = $table;";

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