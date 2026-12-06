using System.Data;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using UniHop.Data;
using UniHop.Models;
using UniHop.Services;

namespace UniHop.Controllers;

[Authorize]
[Route("TripPayment")]
public sealed class TripPaymentController(UniHopDb db, PrivatePaymentFiles files) : Controller
{
    private int UserId => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0;

    [Authorize(Roles = "Passenger")]
    [HttpGet("Checkout/{bookingId:int}")]
    public Task<IActionResult> Checkout(int bookingId) => ShowPayment(bookingId, nameof(Checkout));

    [Authorize(Roles = "Passenger")]
    [HttpGet("WalletQR/{bookingId:int}")]
    public Task<IActionResult> WalletQr(int bookingId) => ShowPayment(bookingId, nameof(WalletQr));

    private async Task<IActionResult> ShowPayment(int bookingId, string view)
    {
        var row = await (from b in db.Bookings.AsNoTracking()
                         join r in db.RideOffers on b.RideOfferId equals r.Id
                         join d in db.Users on r.DriverId equals d.Id
                         where b.Id == bookingId && b.PassengerId == UserId && d.Role == "Driver"
                         select new { Booking = b, r.Origin, r.Destination, r.DriverId, d.FullName }).SingleOrDefaultAsync();
        if (row == null) return NotFound();
        if (row.Booking.Status is not ("Boarded" or "Completed")) return BadRequest("Payment opens after boarding.");

        ViewBag.Booking = row.Booking;
        var pickup = string.IsNullOrWhiteSpace(row.Booking.PickupPoint) ? row.Origin : row.Booking.PickupPoint;
        ViewBag.Route = pickup + " → " + row.Destination;
        ViewBag.DriverId = row.DriverId;
        ViewBag.DriverName = row.FullName;
        ViewBag.HasDriverQr = files.GetDriver(row.DriverId).QrFile.Length != 0;
        ViewBag.Existing = await db.Payments.AsNoTracking()
            .Where(p => p.BookingId == bookingId && p.Status != "Void")
            .OrderByDescending(p => p.Id).FirstOrDefaultAsync();
        return View(view);
    }

    [Authorize(Roles = "Passenger")]
    [HttpPost("Checkout/{bookingId:int}")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Submit(int bookingId, string method, IFormFile? receiptImage)
    {
        if (method is not ("Cash" or "DuitNow QR")) return BadRequest("Choose Cash or DuitNow QR.");
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        if (db.Database.IsSqlServer())
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT Id FROM Bookings WITH (UPDLOCK) WHERE Id = {bookingId} AND PassengerId = {UserId}");
        var order = await (from b in db.Bookings.AsNoTracking()
                           join r in db.RideOffers on b.RideOfferId equals r.Id
                           join d in db.Users on r.DriverId equals d.Id
                           where b.Id == bookingId && b.PassengerId == UserId && d.Role == "Driver"
                           select new { b.Status, b.TotalFare, r.DriverId }).SingleOrDefaultAsync();
        if (order == null) return NotFound();
        if (order.Status is not ("Boarded" or "Completed")) return BadRequest("Payment opens after boarding.");
        if (await db.Payments.AnyAsync(p => p.BookingId == bookingId && p.Status != "Void"))
            return RedirectToAction(nameof(Checkout), new { bookingId });

        var reference = "";
        if (method == "DuitNow QR")
        {
            if (files.GetDriver(order.DriverId).QrFile.Length == 0)
                return BadRequest("This driver has not saved a receiving QR yet.");
            if (receiptImage == null || receiptImage.Length == 0)
            {
                TempData["Error"] = "Upload the receipt after paying your driver.";
                return RedirectToAction(nameof(Checkout), new { bookingId });
            }
            try { reference = await files.SaveImage(receiptImage); }
            catch (InvalidOperationException ex)
            {
                TempData["Error"] = ex.Message;
                return RedirectToAction(nameof(Checkout), new { bookingId });
            }
        }
        db.Payments.Add(new PaymentRecord
        {
            BookingId = bookingId, Amount = order.TotalFare, Method = method,
            Reference = reference, Status = "Pending", RecordedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        TempData["Toast"] = method == "Cash" ? "Cash selected. Your driver will confirm receipt."
            : "Payment receipt sent to your driver for confirmation.";
        return RedirectToAction("Index", "Modules", new { module = "payments" });
    }

    [Authorize(Roles = "Passenger,Driver,Admin")]
    [HttpGet("Proof/{paymentId:int}")]
    public async Task<IActionResult> Proof(int paymentId)
    {
        var proof = await (from p in db.Payments.AsNoTracking()
                           join b in db.Bookings on p.BookingId equals b.Id
                           join r in db.RideOffers on b.RideOfferId equals r.Id
                           where p.Id == paymentId
                           select new { p.Reference, b.PassengerId, r.DriverId }).SingleOrDefaultAsync();
        if (proof == null) return NotFound();
        if (!User.IsInRole("Admin") && proof.PassengerId != UserId && proof.DriverId != UserId) return Forbid();
        var image = files.ReadImage(proof.Reference);
        return image.HasValue ? File(image.Value.Item1, image.Value.Item2) : NotFound();
    }

    [Authorize(Roles = "Passenger,Driver,Admin")]
    [HttpGet("DriverQr/{driverId:int}")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> DriverQr(int driverId)
    {
        var ownProfile = User.IsInRole("Driver") && driverId == UserId;
        if (!User.IsInRole("Admin") && !ownProfile &&
            (!User.IsInRole("Passenger") || !await (from b in db.Bookings join r in db.RideOffers on b.RideOfferId equals r.Id
                    where b.PassengerId == UserId && r.DriverId == driverId &&
                          (b.Status == "Boarded" || b.Status == "Completed")
                    select b.Id).AnyAsync())) return Forbid();
        var image = files.ReadImage(files.GetDriver(driverId).QrFile);
        return image.HasValue ? File(image.Value.Item1, image.Value.Item2) : NotFound();
    }
}
