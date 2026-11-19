using Microsoft.EntityFrameworkCore;

namespace UniHop.Data;

/// <summary>
/// EnsureCreated does not update existing databases. Add one new table without deleting
/// unihop.db or modifying existing user, booking, payment and ride records.
/// </summary>
public static class StudentIdSchemaUpgrade
{
    public static void Apply(UniHopDb db)
    {
        if (db.Database.IsSqlite())
        {
            db.Database.ExecuteSqlRaw("""
                CREATE TABLE IF NOT EXISTS "StudentIdDocuments" (
                    "Id" INTEGER NOT NULL CONSTRAINT "PK_StudentIdDocuments" PRIMARY KEY AUTOINCREMENT,
                    "UserId" INTEGER NOT NULL,
                    "StorageKey" TEXT NOT NULL,
                    "ContentType" TEXT NOT NULL,
                    "UploadedAt" TEXT NOT NULL,
                    CONSTRAINT "FK_StudentIdDocuments_Users_UserId" FOREIGN KEY ("UserId") REFERENCES "Users" ("Id") ON DELETE RESTRICT
                );
                """);
            db.Database.ExecuteSqlRaw("""CREATE UNIQUE INDEX IF NOT EXISTS "IX_StudentIdDocuments_UserId" ON "StudentIdDocuments" ("UserId");""");
        }
        else if (db.Database.IsSqlServer())
        {
            db.Database.ExecuteSqlRaw("""
                IF OBJECT_ID(N'[dbo].[StudentIdDocuments]', N'U') IS NULL
                BEGIN
                    CREATE TABLE [dbo].[StudentIdDocuments] (
                        [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_StudentIdDocuments] PRIMARY KEY,
                        [UserId] int NOT NULL,
                        [StorageKey] nvarchar(42) NOT NULL,
                        [ContentType] nvarchar(30) NOT NULL,
                        [UploadedAt] datetime2 NOT NULL,
                        CONSTRAINT [FK_StudentIdDocuments_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [dbo].[Users]([Id])
                    );
                    CREATE UNIQUE INDEX [IX_StudentIdDocuments_UserId] ON [dbo].[StudentIdDocuments] ([UserId]);
                END
                """);
        }
    }
}
