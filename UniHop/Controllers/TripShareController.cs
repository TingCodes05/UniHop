using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using UniHop.Data;
using UniHop.Models;

namespace UniHop.Controllers;

// Time-limited share links. Only the driver may initiate browser location updates.
// No background tracking occurs when the driver closes the page or stops sharing.
[Authorize]
public sealed class TripShareController(UniHopDb db) : Controller
{
    private int Uid => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0;
    private static bool Eligible(Booking b) => b.Status is "Requested" or "Confirmed" or "Boarded";
    private SqliteConnection Connect()
    {
        if (!db.Database.IsSqlite())
            throw new InvalidOperationException("Trip sharing in this project currently requires SQLite.");
        var connection = new SqliteConnection(db.Database.GetConnectionString());
        connection.Open();
        using var c = connection.CreateCommand();
        c.CommandText = """
            CREATE TABLE IF NOT EXISTS TripShareLinks (
              Token TEXT PRIMARY KEY,
              BookingId INTEGER NOT NULL,
              PassengerId INTEGER NOT NULL,
              DriverId INTEGER NOT NULL,
              CreatedUtc TEXT NOT NULL,
              ExpiresUtc TEXT NOT NULL,
              Active INTEGER NOT NULL DEFAULT 1,
              Latitude REAL NULL,
              Longitude REAL NULL,
              LocationUpdatedUtc TEXT NULL
            );
            CREATE INDEX IF NOT EXISTS IX_TripShare_Booking ON TripShareLinks(BookingId);
            """;
        c.ExecuteNonQuery();
        return connection;
    }
    private static DateTime ReadUtc(string s) => DateTime.Parse(s, System.Globalization.CultureInfo.InvariantCulture,
        System.Globalization.DateTimeStyles.RoundtripKind);
    private static void Param(SqliteCommand c, string key, object? val) =>
        c.Parameters.AddWithValue(key, val ?? DBNull.Value);
    private Booking? OwnedBooking(int bookingId) => db.Bookings.FirstOrDefault(x => x.Id == bookingId && x.PassengerId == Uid);
    private bool Driving(int bookingId) => db.RideOffers.Any(r =>
        r.DriverId == Uid && db.Bookings.Any(b => b.Id == bookingId && b.RideOfferId == r.Id));

    [HttpGet, Authorize(Roles = "Passenger")]
    public IActionResult Manage(int bookingId)
    {
        var booking = OwnedBooking(bookingId);
        if (booking == null) return NotFound();
        ViewBag.Ride = db.RideOffers.Find(booking.RideOfferId);
        using var connection = Connect();
        using var c = connection.CreateCommand();
        c.CommandText = "SELECT Token,ExpiresUtc FROM TripShareLinks WHERE BookingId=$b AND PassengerId=$p AND Active=1 ORDER BY CreatedUtc DESC LIMIT 1";
        Param(c,"$b",bookingId); Param(c,"$p",Uid);
        using var reader = c.ExecuteReader();
        if (reader.Read() && ReadUtc(reader.GetString(1)) > DateTime.UtcNow)
        {
            ViewBag.Token = reader.GetString(0);
            ViewBag.ExpiresUtc = ReadUtc(reader.GetString(1));
        }
        return View(booking);
    }
    [HttpPost, Authorize(Roles = "Passenger"), ValidateAntiForgeryToken]
    public IActionResult Create(int bookingId)
    {
        var booking = OwnedBooking(bookingId);
        if (booking == null || !Eligible(booking))
        {
            TempData["Error"] = "Only a current booking may be shared.";
            return RedirectToAction(nameof(Manage), new { bookingId });
        }
        var ride = db.RideOffers.Find(booking.RideOfferId);
        if (ride == null) return NotFound();
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        var now = DateTime.UtcNow;
        var until = now.AddHours(24);
        using var connection = Connect();
        using var transaction = connection.BeginTransaction();
        using (var close = connection.CreateCommand())
        {
            close.Transaction=transaction;
            close.CommandText = "UPDATE TripShareLinks SET Active=0 WHERE BookingId=$b AND PassengerId=$p";
            Param(close,"$b",bookingId); Param(close,"$p",Uid); close.ExecuteNonQuery();
        }
        using (var c = connection.CreateCommand())
        {
            c.Transaction=transaction;
            c.CommandText = "INSERT INTO TripShareLinks(Token,BookingId,PassengerId,DriverId,CreatedUtc,ExpiresUtc,Active) VALUES($t,$b,$p,$d,$now,$until,1)";
            Param(c,"$t",token);Param(c,"$b",bookingId);Param(c,"$p",Uid);Param(c,"$d",ride.DriverId);
            Param(c,"$now",now.ToString("O"));Param(c,"$until",until.ToString("O"));c.ExecuteNonQuery();
        }
        transaction.Commit();
        TempData["Toast"] = "A 24-hour trip sharing link was created. The driver must enable location sharing separately.";
        return RedirectToAction(nameof(Manage),new { bookingId });
    }
    [HttpPost, Authorize(Roles = "Passenger"), ValidateAntiForgeryToken]
    public IActionResult Revoke(int bookingId)
    {
        if (OwnedBooking(bookingId) == null) return NotFound();
        using var connection = Connect();using var c=connection.CreateCommand();
        c.CommandText="UPDATE TripShareLinks SET Active=0,Latitude=NULL,Longitude=NULL WHERE BookingId=$b AND PassengerId=$p";
        Param(c,"$b",bookingId);Param(c,"$p",Uid);c.ExecuteNonQuery();
        TempData["Toast"]="Trip tracking link revoked.";
        return RedirectToAction(nameof(Manage),new { bookingId });
    }
    [HttpGet, Authorize(Roles="Driver")]
    public IActionResult Driver(int bookingId)
    {
        if (!Driving(bookingId)) return Forbid();
        var booking=db.Bookings.Find(bookingId);
        if(booking==null)return NotFound();
        ViewBag.Ride=db.RideOffers.Find(booking.RideOfferId);
        return View(booking);
    }
    [HttpPost, Authorize(Roles="Driver"), ValidateAntiForgeryToken]
    public IActionResult UpdateLocation(int bookingId, double latitude, double longitude)
    {
        if(!double.IsFinite(latitude)||!double.IsFinite(longitude)||Math.Abs(latitude)>90||Math.Abs(longitude)>180)
            return BadRequest(new { error="Invalid coordinates" });
        if(!Driving(bookingId))return Forbid();
        var booking=db.Bookings.Find(bookingId);
        if(booking==null || booking.Status is not ("Confirmed" or "Boarded"))
            return BadRequest(new { error="Location sharing is only available during an accepted or boarded ride." });
        using var connection=Connect();using var c=connection.CreateCommand();
        c.CommandText="UPDATE TripShareLinks SET Latitude=$lat,Longitude=$lng,LocationUpdatedUtc=$now WHERE BookingId=$b AND DriverId=$d AND Active=1 AND ExpiresUtc>$now";
        Param(c,"$lat",latitude);Param(c,"$lng",longitude);Param(c,"$now",DateTime.UtcNow.ToString("O"));Param(c,"$b",bookingId);Param(c,"$d",Uid);
        var count=c.ExecuteNonQuery();
        Response.Headers["Cache-Control"]="no-store";
        return Json(new { updated=count });
    }
    [HttpPost, Authorize(Roles="Driver"), ValidateAntiForgeryToken]
    public IActionResult StopLocation(int bookingId)
    {
        if(!Driving(bookingId))return Forbid();
        using var connection=Connect();using var c=connection.CreateCommand();
        c.CommandText="UPDATE TripShareLinks SET Latitude=NULL,Longitude=NULL,LocationUpdatedUtc=NULL WHERE BookingId=$b AND DriverId=$d";
        Param(c,"$b",bookingId);Param(c,"$d",Uid);c.ExecuteNonQuery();
        return Json(new { stopped=true });
    }
    [AllowAnonymous, HttpGet]
    public IActionResult Watch(string token)
    {
        Response.Headers["Cache-Control"]="no-store";
        Response.Headers["Referrer-Policy"]="no-referrer";
        if(string.IsNullOrWhiteSpace(token)||token.Length!=64||token.Any(c=>!Uri.IsHexDigit(c)))return NotFound();
        using var connection=Connect();using var c=connection.CreateCommand();
        c.CommandText="SELECT BookingId,ExpiresUtc FROM TripShareLinks WHERE Token=$t AND Active=1";
        Param(c,"$t",token);using var reader=c.ExecuteReader();
        if(!reader.Read() || ReadUtc(reader.GetString(1))<=DateTime.UtcNow)return NotFound();
        ViewBag.Token=token;ViewBag.BookingId=reader.GetInt32(0);
        return View();
    }
    [AllowAnonymous, HttpGet]
    public IActionResult State(string token)
    {
        Response.Headers["Cache-Control"]="no-store";
        Response.Headers["Referrer-Policy"]="no-referrer";
        if(string.IsNullOrWhiteSpace(token)||token.Length!=64||token.Any(c=>!Uri.IsHexDigit(c)))return NotFound();
        using var connection=Connect();using var c=connection.CreateCommand();
        c.CommandText="SELECT BookingId,ExpiresUtc,Latitude,Longitude,LocationUpdatedUtc FROM TripShareLinks WHERE Token=$t AND Active=1";
        Param(c,"$t",token);
        using var reader=c.ExecuteReader();
        if(!reader.Read() || ReadUtc(reader.GetString(1))<=DateTime.UtcNow)return NotFound();
        int id=reader.GetInt32(0);
        double? lat=reader.IsDBNull(2)?null:reader.GetDouble(2);
        double? lng=reader.IsDBNull(3)?null:reader.GetDouble(3);
        DateTime? updated=reader.IsDBNull(4)?null:ReadUtc(reader.GetString(4));
        reader.Close();
        var booking=db.Bookings.AsNoTracking().FirstOrDefault(b=>b.Id==id);
        if(booking==null)return NotFound();
        var ride=db.RideOffers.AsNoTracking().FirstOrDefault(r=>r.Id==booking.RideOfferId);
        if(ride==null)return NotFound();
        bool current=booking.Status is "Confirmed" or "Boarded";
        bool fresh=updated.HasValue && updated.Value >= DateTime.UtcNow.AddSeconds(-90);
        return Json(new { bookingId=id, bookingStatus=booking.Status, origin=ride.Origin,destination=ride.Destination,
            latitude=current&&fresh?lat:null,longitude=current&&fresh?lng:null,
            updatedAt=current&&fresh?updated:null, sharing=current&&fresh&&lat.HasValue&&lng.HasValue });
    }
}
