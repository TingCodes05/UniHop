using System.Data;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.EntityFrameworkCore;
using UniHop.Data;

namespace UniHop.Hubs;

// Uses the same SQLite / SQL Server database as chat, with no changes to existing tables.
public static class RideCallLogStore
{
    public static async Task EnsureTable(UniHopDb db)
    {
        if (db.Database.IsSqlite())
            await db.Database.ExecuteSqlRawAsync(@"CREATE TABLE IF NOT EXISTS UniHopRideCallHistory (
                CallId TEXT PRIMARY KEY, RideRequestId INTEGER NOT NULL, CallerId INTEGER NOT NULL,
                Status TEXT NOT NULL, StartedUtc TEXT NOT NULL, AnsweredUtc TEXT NULL,
                EndedUtc TEXT NULL, DurationSeconds INTEGER NOT NULL DEFAULT 0);
                CREATE INDEX IF NOT EXISTS IX_UniHopRideCallHistory_Request ON UniHopRideCallHistory(RideRequestId,StartedUtc);");
        else if (db.Database.IsSqlServer())
            await db.Database.ExecuteSqlRawAsync(@"IF OBJECT_ID(N'dbo.UniHopRideCallHistory', N'U') IS NULL
                BEGIN
                CREATE TABLE dbo.UniHopRideCallHistory (
                    CallId NVARCHAR(32) NOT NULL PRIMARY KEY, RideRequestId INT NOT NULL,
                    CallerId INT NOT NULL, Status NVARCHAR(24) NOT NULL, StartedUtc NVARCHAR(32) NOT NULL,
                    AnsweredUtc NVARCHAR(32) NULL, EndedUtc NVARCHAR(32) NULL,
                    DurationSeconds INT NOT NULL DEFAULT 0);
                CREATE INDEX IX_UniHopRideCallHistory_Request ON dbo.UniHopRideCallHistory(RideRequestId,StartedUtc);
                END");
        else throw new NotSupportedException("Call history requires SQLite or SQL Server.");
    }

    public static async Task Insert(UniHopDb db, string callId, int rideId, int callerId, DateTime started)
    {
        await EnsureTable(db);
        await Write(db, "INSERT INTO UniHopRideCallHistory(CallId,RideRequestId,CallerId,Status,StartedUtc,DurationSeconds) VALUES(@id,@ride,@caller,'Ringing',@start,0)",
           ("@id",callId),("@ride",rideId),("@caller",callerId),("@start",Stamp(started)));
    }
    public static Task Connected(UniHopDb db, string callId, DateTime connected) => Write(db,
        "UPDATE UniHopRideCallHistory SET Status='Connected',AnsweredUtc=@now WHERE CallId=@id AND Status IN ('Ringing','Accepted')",
        ("@now",Stamp(connected)),("@id",callId));
    public static Task Accepted(UniHopDb db, string callId) => Write(db,
        "UPDATE UniHopRideCallHistory SET Status='Accepted' WHERE CallId=@id AND Status='Ringing'", ("@id",callId));
    public static Task<int> Finished(UniHopDb db, string callId, string status, DateTime ended, int seconds) => Write(db,
        "UPDATE UniHopRideCallHistory SET Status=@status,EndedUtc=@end,DurationSeconds=@duration WHERE CallId=@id AND EndedUtc IS NULL",
        ("@status",status),("@end",Stamp(ended)),("@duration",seconds),("@id",callId));
    public static string Stamp(DateTime utc) => utc.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ",System.Globalization.CultureInfo.InvariantCulture);

    private static async Task<int> Write(UniHopDb db, string sql, params (string key, object? value)[] args)
    {
        var connection=db.Database.GetDbConnection();
        if(connection.State!=ConnectionState.Open) await db.Database.OpenConnectionAsync();
        await using var command=connection.CreateCommand();command.CommandText=sql;
        command.Transaction=db.Database.CurrentTransaction?.GetDbTransaction();
        foreach(var (key,value) in args){var p=command.CreateParameter();p.ParameterName=key;p.Value=value??DBNull.Value;command.Parameters.Add(p);}
        return await command.ExecuteNonQueryAsync();
    }
}
