
using Microsoft.EntityFrameworkCore;

namespace UniHop.Data;

public static class LostFoundRecoverySchemaUpgrade
{
    public static void Apply(UniHopDb db)
    {
        ArgumentNullException.ThrowIfNull(db);

        if (!db.Database.IsSqlite())
        {
            throw new NotSupportedException(
                "This schema upgrade currently supports SQLite only."
            );
        }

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

        db.Database.ExecuteSqlRaw(
            """
            CREATE INDEX IF NOT EXISTS
                "IX_LostFoundRecoveries_ReportId_FinderId"
            ON "LostFoundRecoveries" ("ReportId", "FinderId");
            """);

        // Create the private chat message table.
        db.Database.ExecuteSqlRaw(
            """
            CREATE TABLE IF NOT EXISTS
                "UniHopLostFoundChatMessages"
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

        db.Database.ExecuteSqlRaw(
            """
            CREATE INDEX IF NOT EXISTS
                "IX_UniHopLostFoundChatMessages_RecoveryId_Id"
            ON "UniHopLostFoundChatMessages"
                ("RecoveryId", "Id");
            """);
    }
}

