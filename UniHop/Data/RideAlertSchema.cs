using Microsoft.EntityFrameworkCore;

namespace UniHop.Data;

public static class RideAlertSchema
{
    public static void Apply(UniHopDb db)
    {
        if (db.Database.IsSqlite())
            db.Database.ExecuteSqlRaw("""
                CREATE TABLE IF NOT EXISTS RideAlerts (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT, RecipientId INTEGER NOT NULL, RideRequestId INTEGER NOT NULL,
                    Kind TEXT NOT NULL, SenderName TEXT NOT NULL, Detail TEXT NOT NULL, CreatedUtc TEXT NOT NULL, ReadUtc TEXT NULL
                );
                CREATE INDEX IF NOT EXISTS IX_RideAlerts_RecipientId_ReadUtc_Id ON RideAlerts(RecipientId, ReadUtc, Id);
                """);
        else if (db.Database.IsSqlServer())
            db.Database.ExecuteSqlRaw("""
                IF OBJECT_ID(N'dbo.RideAlerts', N'U') IS NULL
                BEGIN
                    CREATE TABLE dbo.RideAlerts (
                        Id bigint IDENTITY(1,1) PRIMARY KEY, RecipientId int NOT NULL, RideRequestId int NOT NULL,
                        Kind nvarchar(16) NOT NULL, SenderName nvarchar(150) NOT NULL, Detail nvarchar(260) NOT NULL,
                        CreatedUtc datetime2 NOT NULL, ReadUtc datetime2 NULL
                    );
                END;
                IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name=N'IX_RideAlerts_RecipientId_ReadUtc_Id' AND object_id=OBJECT_ID(N'dbo.RideAlerts'))
                    CREATE INDEX IX_RideAlerts_RecipientId_ReadUtc_Id ON dbo.RideAlerts(RecipientId, ReadUtc, Id);
                """);
    }
}
