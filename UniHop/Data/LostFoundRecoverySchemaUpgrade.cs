using System.Data;
using Microsoft.EntityFrameworkCore;

namespace UniHop.Data;

/// <summary>
/// Creates and upgrades the Lost & Found recovery and private chat tables.
///
/// This upgrade is safe to run repeatedly. It also consolidates duplicate
/// recovery records before creating the unique ReportId + FinderId + OwnerId index.
/// Chat messages belonging to duplicate recovery records are preserved and
/// moved to the retained recovery record.
/// </summary>
public static class LostFoundRecoverySchemaUpgrade
{
    public static void Apply(UniHopDb db)
    {
        ArgumentNullException.ThrowIfNull(db);

        if (!db.Database.IsSqlite())
        {
            throw new NotSupportedException(
                "LostFoundRecoverySchemaUpgrade currently supports SQLite only.");
        }

        if (!SqliteTableExists(db, "LostFound"))
        {
            throw new InvalidOperationException(
                "The LostFound table does not exist. " +
                "Run db.Database.EnsureCreated() and " +
                "LostFoundSchemaUpgrade.Apply(db) before this upgrade.");
        }

        if (!SqliteTableExists(db, "Users"))
        {
            throw new InvalidOperationException(
                "The Users table does not exist. " +
                "Run db.Database.EnsureCreated() before this upgrade.");
        }

        using var transaction = db.Database.BeginTransaction();

        // ------------------------------------------------------------
        // 1. Create the recovery table.
        // ------------------------------------------------------------

        db.Database.ExecuteSqlRaw(
            """
            CREATE TABLE IF NOT EXISTS "LostFoundRecoveries"
            (
                "Id" INTEGER NOT NULL
                    CONSTRAINT "PK_LostFoundRecoveries"
                    PRIMARY KEY AUTOINCREMENT,

                "ReportId" INTEGER NOT NULL,
                "FinderId" INTEGER NOT NULL,
                "OwnerId" INTEGER NOT NULL,
                "ProofImageKey" TEXT NOT NULL,
                "Status" TEXT NOT NULL,
                "CreatedAt" TEXT NOT NULL,
                "FinderConfirmedAt" TEXT NULL,
                "OwnerConfirmedAt" TEXT NULL,

                CONSTRAINT "FK_LostFoundRecoveries_LostFound_ReportId"
                    FOREIGN KEY ("ReportId")
                    REFERENCES "LostFound" ("Id")
                    ON DELETE RESTRICT,

                CONSTRAINT "FK_LostFoundRecoveries_Users_FinderId"
                    FOREIGN KEY ("FinderId")
                    REFERENCES "Users" ("Id")
                    ON DELETE RESTRICT,

                CONSTRAINT "FK_LostFoundRecoveries_Users_OwnerId"
                    FOREIGN KEY ("OwnerId")
                    REFERENCES "Users" ("Id")
                    ON DELETE RESTRICT
            );
            """);

        // ------------------------------------------------------------
        // 2. Create the private chat table.
        // ------------------------------------------------------------

        db.Database.ExecuteSqlRaw(
            """
            CREATE TABLE IF NOT EXISTS "UniHopLostFoundChatMessages"
            (
                "Id" INTEGER NOT NULL
                    CONSTRAINT "PK_UniHopLostFoundChatMessages"
                    PRIMARY KEY AUTOINCREMENT,

                "RecoveryId" INTEGER NOT NULL,
                "SenderId" INTEGER NOT NULL,
                "Message" TEXT NOT NULL,
                "SentUtc" TEXT NOT NULL,

                CONSTRAINT
                    "FK_UniHopLostFoundChatMessages_Recovery"
                    FOREIGN KEY ("RecoveryId")
                    REFERENCES "LostFoundRecoveries" ("Id")
                    ON DELETE RESTRICT,

                CONSTRAINT
                    "FK_UniHopLostFoundChatMessages_Users"
                    FOREIGN KEY ("SenderId")
                    REFERENCES "Users" ("Id")
                    ON DELETE RESTRICT
            );
            """);

        // ------------------------------------------------------------
        // 3. Move chat messages from duplicate recovery records.
        //
        // The lowest recovery ID is retained for each ReportId + FinderId + OwnerId.
        // ORDER BY + LIMIT 1 avoids the SQLite correlated MIN() issue.
        // ------------------------------------------------------------

        db.Database.ExecuteSqlRaw(
            """
            UPDATE "UniHopLostFoundChatMessages"
            SET "RecoveryId" =
            (
                SELECT retained."Id"
                FROM "LostFoundRecoveries" AS duplicate
                INNER JOIN "LostFoundRecoveries" AS retained
                    ON retained."ReportId" = duplicate."ReportId"
                   AND retained."FinderId" = duplicate."FinderId"
                   AND retained."OwnerId" = duplicate."OwnerId"
                WHERE duplicate."Id" =
                    "UniHopLostFoundChatMessages"."RecoveryId"
                ORDER BY retained."Id" ASC
                LIMIT 1
            )
            WHERE EXISTS
            (
                SELECT 1
                FROM "LostFoundRecoveries" AS duplicate
                WHERE duplicate."Id" =
                    "UniHopLostFoundChatMessages"."RecoveryId"
                  AND EXISTS
                  (
                      SELECT 1
                      FROM "LostFoundRecoveries" AS other
                      WHERE other."ReportId" = duplicate."ReportId"
                        AND other."FinderId" = duplicate."FinderId"
                        AND other."OwnerId" = duplicate."OwnerId"
                        AND other."Id" < duplicate."Id"
                  )
            );
            """);

        // Remove duplicate recovery records only after their chat messages
        // have been moved to the retained recovery record.
        //
        // This uses NOT EXISTS instead of MIN() for SQLite compatibility.

        db.Database.ExecuteSqlRaw(
            """
            DELETE FROM "LostFoundRecoveries"
            WHERE EXISTS
            (
                SELECT 1
                FROM "LostFoundRecoveries" AS retained
                WHERE retained."ReportId" =
                    "LostFoundRecoveries"."ReportId"
                  AND retained."FinderId" =
                    "LostFoundRecoveries"."FinderId"
                  AND retained."OwnerId" =
                    "LostFoundRecoveries"."OwnerId"
                  AND retained."Id" <
                    "LostFoundRecoveries"."Id"
            );
            """);

        // ------------------------------------------------------------
        // 4. Enforce one recovery record per report and finder/owner pair.
        // ------------------------------------------------------------

        db.Database.ExecuteSqlRaw(
            """
            DROP INDEX IF EXISTS
                "IX_LostFoundRecoveries_ReportId_FinderId";
            """);

        db.Database.ExecuteSqlRaw(
            """
            CREATE INDEX IF NOT EXISTS "IX_LostFoundRecoveries_ReportId_FinderId"
            ON "LostFoundRecoveries" ("ReportId", "FinderId");
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_LostFoundRecoveries_ReportId_FinderId_OwnerId"
            ON "LostFoundRecoveries" ("ReportId", "FinderId", "OwnerId");
            """);

        // ------------------------------------------------------------
        // 5. Add indexes for efficient retrieval.
        // ------------------------------------------------------------

        db.Database.ExecuteSqlRaw(
            """
            CREATE INDEX IF NOT EXISTS
                "IX_UniHopLostFoundChatMessages_RecoveryId_Id"
            ON "UniHopLostFoundChatMessages"
                ("RecoveryId", "Id");
            """);

        db.Database.ExecuteSqlRaw(
            """
            CREATE INDEX IF NOT EXISTS
                "IX_LostFoundRecoveries_OwnerId_Status"
            ON "LostFoundRecoveries" ("OwnerId", "Status");
            """);

        // Existing unsettled claims can be handled directly without admin approval.
        // Preserve previously scheduled legacy handovers and historical closed claims.
        db.Database.ExecuteSqlRaw(
            """
            INSERT OR IGNORE INTO "LostFoundRecoveries"
                ("ReportId","FinderId","OwnerId","ProofImageKey","Status","CreatedAt")
            SELECT r."Id",
                   CASE WHEN r."Type"='Found' THEN r."ReporterId" ELSE c."ClaimantId" END,
                   CASE WHEN r."Type"='Found' THEN c."ClaimantId" ELSE r."ReporterId" END,
                   COALESCE(c."ProofImageKey",''),'Pending',c."CreatedAt"
            FROM "LostFoundClaims" c
            JOIN "LostFound" r ON r."Id"=c."ReportId"
            JOIN "Users" reporter ON reporter."Id"=r."ReporterId"
            JOIN "Users" claimant ON claimant."Id"=c."ClaimantId"
            WHERE c."Status" IN ('Pending','Approved')
              AND r."Status" IN ('Open','Under Review','Matched')
              AND ((reporter."Role"='Driver' AND claimant."Role"='Passenger')
                OR (reporter."Role"='Passenger' AND claimant."Role"='Driver'))
              AND NOT EXISTS (SELECT 1 FROM "LostFoundHandovers" h
                  WHERE h."ClaimId"=c."Id" AND h."Status" IN ('Scheduled','Completed'))
            ORDER BY c."Id" DESC;
            """);

        transaction.Commit();
    }

    /// <summary>
    /// Checks whether a SQLite table exists.
    /// </summary>
    private static bool SqliteTableExists(
        UniHopDb db,
        string tableName)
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
                  AND name = $tableName;
                """;

            var parameter = command.CreateParameter();
            parameter.ParameterName = "$tableName";
            parameter.Value = tableName;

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
}