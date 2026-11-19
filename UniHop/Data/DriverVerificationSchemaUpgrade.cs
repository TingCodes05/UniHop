using Microsoft.EntityFrameworkCore;

namespace UniHop.Data;

/// <summary>Non-destructive schema extension. Keep all existing unihop.db data and its original records.</summary>
public static class DriverVerificationSchemaUpgrade
{
    public static void Apply(UniHopDb db)
    {
        if (db.Database.IsSqlite())
        {
            db.Database.ExecuteSqlRaw("""
                CREATE TABLE IF NOT EXISTS "DriverApplications" (
                  "Id" INTEGER NOT NULL CONSTRAINT "PK_DriverApplications" PRIMARY KEY AUTOINCREMENT,
                  "DriverId" INTEGER NOT NULL,
                  "VehicleId" INTEGER NOT NULL,
                  "LicenceNumber" TEXT NOT NULL,
                  "LicenceExpiry" TEXT NOT NULL,
                  "SubmittedAt" TEXT NOT NULL,
                  FOREIGN KEY ("DriverId") REFERENCES "Users" ("Id") ON DELETE RESTRICT,
                  FOREIGN KEY ("VehicleId") REFERENCES "Vehicles" ("Id") ON DELETE RESTRICT
                );
                """);
            db.Database.ExecuteSqlRaw("""CREATE UNIQUE INDEX IF NOT EXISTS "IX_DriverApplications_DriverId" ON "DriverApplications" ("DriverId");""");
            db.Database.ExecuteSqlRaw("""CREATE INDEX IF NOT EXISTS "IX_DriverApplications_VehicleId" ON "DriverApplications" ("VehicleId");""");
            db.Database.ExecuteSqlRaw("""
                CREATE TABLE IF NOT EXISTS "DriverDocuments" (
                  "Id" INTEGER NOT NULL CONSTRAINT "PK_DriverDocuments" PRIMARY KEY AUTOINCREMENT,
                  "DriverId" INTEGER NOT NULL,
                  "Kind" TEXT NOT NULL,
                  "StorageKey" TEXT NOT NULL,
                  "ContentType" TEXT NOT NULL,
                  "UploadedAt" TEXT NOT NULL,
                  FOREIGN KEY ("DriverId") REFERENCES "Users" ("Id") ON DELETE RESTRICT
                );
                """);
            db.Database.ExecuteSqlRaw("""CREATE UNIQUE INDEX IF NOT EXISTS "IX_DriverDocuments_DriverId_Kind" ON "DriverDocuments" ("DriverId", "Kind");""");
        }
        else if (db.Database.IsSqlServer())
        {
            db.Database.ExecuteSqlRaw("""
                IF OBJECT_ID(N'[dbo].[DriverApplications]', N'U') IS NULL
                BEGIN
                    CREATE TABLE [dbo].[DriverApplications](
                        [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_DriverApplications] PRIMARY KEY,
                        [DriverId] int NOT NULL,
                        [VehicleId] int NOT NULL,
                        [LicenceNumber] nvarchar(35) NOT NULL,
                        [LicenceExpiry] datetime2 NOT NULL,
                        [SubmittedAt] datetime2 NOT NULL,
                        CONSTRAINT [FK_DriverApplications_Users] FOREIGN KEY ([DriverId]) REFERENCES [dbo].[Users]([Id]),
                        CONSTRAINT [FK_DriverApplications_Vehicles] FOREIGN KEY ([VehicleId]) REFERENCES [dbo].[Vehicles]([Id])
                    );
                    CREATE UNIQUE INDEX [IX_DriverApplications_DriverId] ON [dbo].[DriverApplications] ([DriverId]);
                    CREATE INDEX [IX_DriverApplications_VehicleId] ON [dbo].[DriverApplications] ([VehicleId]);
                END
                """);
            db.Database.ExecuteSqlRaw("""
                IF OBJECT_ID(N'[dbo].[DriverDocuments]', N'U') IS NULL
                BEGIN
                    CREATE TABLE [dbo].[DriverDocuments](
                        [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_DriverDocuments] PRIMARY KEY,
                        [DriverId] int NOT NULL,
                        [Kind] nvarchar(35) NOT NULL,
                        [StorageKey] nvarchar(42) NOT NULL,
                        [ContentType] nvarchar(30) NOT NULL,
                        [UploadedAt] datetime2 NOT NULL,
                        CONSTRAINT [FK_DriverDocuments_Users] FOREIGN KEY ([DriverId]) REFERENCES [dbo].[Users]([Id])
                    );
                    CREATE UNIQUE INDEX [IX_DriverDocuments_DriverId_Kind] ON [dbo].[DriverDocuments] ([DriverId], [Kind]);
                END
                """);
        }
    }
}
