using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.EntityFrameworkCore;
namespace UniHop.Data;
public static class TeacherRequirementsSchemaUpgrade
{
    public static void Apply(UniHopDb db)
    {
        if(db.Database.IsSqlite())
        {
            db.Database.ExecuteSqlRaw("""CREATE TABLE IF NOT EXISTS "PassengerRideRequests" ("Id" INTEGER PRIMARY KEY AUTOINCREMENT, "PassengerId" INTEGER NOT NULL, "Origin" TEXT NOT NULL, "Destination" TEXT NOT NULL, "Departure" TEXT NOT NULL, "Seats" INTEGER NOT NULL, "TotalFare" TEXT NOT NULL, "Status" TEXT NOT NULL, "AcceptedDriverId" INTEGER NULL, "BookingId" INTEGER NULL, "CreatedAt" TEXT NOT NULL, FOREIGN KEY ("PassengerId") REFERENCES "Users" ("Id") ON DELETE RESTRICT);""");
            db.Database.ExecuteSqlRaw("""CREATE INDEX IF NOT EXISTS "IX_PassengerRideRequests_Status_Departure" ON "PassengerRideRequests" ("Status","Departure");""");
            db.Database.ExecuteSqlRaw("""CREATE TABLE IF NOT EXISTS "OfferLetterDocuments" ("Id" INTEGER PRIMARY KEY AUTOINCREMENT, "UserId" INTEGER NOT NULL, "StorageKey" TEXT NOT NULL, "ContentType" TEXT NOT NULL, "UploadedAt" TEXT NOT NULL, FOREIGN KEY ("UserId") REFERENCES "Users" ("Id") ON DELETE RESTRICT);""");
            db.Database.ExecuteSqlRaw("""CREATE UNIQUE INDEX IF NOT EXISTS "IX_OfferLetterDocuments_UserId" ON "OfferLetterDocuments" ("UserId");""");
            // New activity tracking leaves all existing account records in place.
            using var cmd=db.Database.GetDbConnection().CreateCommand();
            cmd.CommandText="PRAGMA table_info(Users)";
            if(cmd.Connection!.State!=System.Data.ConnectionState.Open)cmd.Connection.Open();
            var cols=new List<string>();
            using(var reader=cmd.ExecuteReader()){while(reader.Read())cols.Add(reader.GetString(1));}
            if(!cols.Contains("LastActivityAt")) db.Database.ExecuteSqlRaw("""ALTER TABLE "Users" ADD COLUMN "LastActivityAt" TEXT NULL;""");

            // Existing installations may already have this table without the saved route pins.
            using var pinUpgrade = db.Database.BeginTransaction(System.Data.IsolationLevel.Serializable);
            cmd.Transaction = pinUpgrade.GetDbTransaction();
            cmd.CommandText = "PRAGMA table_info(PassengerRideRequests)";
            cols.Clear();
            using (var reader = cmd.ExecuteReader()) { while (reader.Read()) cols.Add(reader.GetString(1)); }
            if (!cols.Contains("OriginPin"))
                db.Database.ExecuteSqlRaw("""ALTER TABLE "PassengerRideRequests" ADD COLUMN "OriginPin" TEXT NULL;""");
            if (!cols.Contains("DestinationPin"))
                db.Database.ExecuteSqlRaw("""ALTER TABLE "PassengerRideRequests" ADD COLUMN "DestinationPin" TEXT NULL;""");
            pinUpgrade.Commit();
        }
        else if(db.Database.IsSqlServer())
        {
            db.Database.ExecuteSqlRaw("""IF OBJECT_ID('dbo.PassengerRideRequests','U') IS NULL CREATE TABLE dbo.PassengerRideRequests (Id int IDENTITY(1,1) PRIMARY KEY, PassengerId int NOT NULL REFERENCES dbo.Users(Id), Origin nvarchar(110) NOT NULL, Destination nvarchar(110) NOT NULL, Departure datetime2 NOT NULL, Seats int NOT NULL, TotalFare decimal(18,2) NOT NULL, Status nvarchar(max) NOT NULL, AcceptedDriverId int NULL, BookingId int NULL, CreatedAt datetime2 NOT NULL);""");
            db.Database.ExecuteSqlRaw("""IF OBJECT_ID('dbo.OfferLetterDocuments','U') IS NULL CREATE TABLE dbo.OfferLetterDocuments (Id int IDENTITY(1,1) PRIMARY KEY, UserId int NOT NULL UNIQUE REFERENCES dbo.Users(Id), StorageKey nvarchar(42) NOT NULL, ContentType nvarchar(40) NOT NULL, UploadedAt datetime2 NOT NULL);""");
            db.Database.ExecuteSqlRaw("""IF COL_LENGTH('dbo.PassengerRideRequests','OriginPin') IS NULL ALTER TABLE dbo.PassengerRideRequests ADD OriginPin nvarchar(52) NULL;""");
            db.Database.ExecuteSqlRaw("""IF COL_LENGTH('dbo.PassengerRideRequests','DestinationPin') IS NULL ALTER TABLE dbo.PassengerRideRequests ADD DestinationPin nvarchar(52) NULL;""");
            db.Database.ExecuteSqlRaw("""IF COL_LENGTH('dbo.Users','LastActivityAt') IS NULL ALTER TABLE dbo.Users ADD LastActivityAt datetime2 NULL;""");
        }
    }
}
