using Microsoft.EntityFrameworkCore;
namespace UniHop.Data;
public static class PasswordRecoverySchemaUpgrade
{
    public static void Apply(UniHopDb db)
    {
        if (db.Database.IsSqlite())
        {
            db.Database.ExecuteSqlRaw("""
                CREATE TABLE IF NOT EXISTS "PasswordRecoveries" (
                    "UserId" INTEGER NOT NULL CONSTRAINT "PK_PasswordRecoveries" PRIMARY KEY,
                    "Question" TEXT NOT NULL,
                    "AnswerHash" TEXT NOT NULL,
                    "FailedAttempts" INTEGER NOT NULL DEFAULT 0,
                    "LockedUntilUtc" TEXT NULL,
                    "ResetTokenHash" TEXT NULL,
                    "ResetExpiresUtc" TEXT NULL
                );
                """);
        }
        else if (db.Database.IsSqlServer())
        {
            db.Database.ExecuteSqlRaw("""
                IF OBJECT_ID(N'[dbo].[PasswordRecoveries]', N'U') IS NULL
                BEGIN
                    CREATE TABLE [dbo].[PasswordRecoveries] (
                        [UserId] int NOT NULL CONSTRAINT [PK_PasswordRecoveries] PRIMARY KEY,
                        [Question] nvarchar(100) NOT NULL,
                        [AnswerHash] nvarchar(max) NOT NULL,
                        [FailedAttempts] int NOT NULL DEFAULT 0,
                        [LockedUntilUtc] datetime2 NULL,
                        [ResetTokenHash] nvarchar(64) NULL,
                        [ResetExpiresUtc] datetime2 NULL
                    );
                END
                """);
        }
    }
}
