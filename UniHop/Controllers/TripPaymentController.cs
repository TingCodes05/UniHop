using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using UniHop.Data;
using UniHop.Models;

namespace UniHop.Controllers;

[Authorize]
[Route("TripPayment")]
public sealed class TripPaymentController(UniHopDb db,UniHop.Services.PrivatePaymentFiles files) : Controller
{
    private static readonly SemaphoreSlim PaymentGate = new(1, 1);
    private int UserId => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier),out var id)?id:0;

    [Authorize(Roles="Passenger")]
    [HttpGet("Checkout/{bookingId:int}")]
    public async Task<IActionResult> Checkout(int bookingId)
    {
        var b=await db.Bookings.AsNoTracking().FirstOrDefaultAsync(x=>x.Id==bookingId&&x.PassengerId==UserId);
        if(b==null)return NotFound();
        if(b.Status is not ("Boarded" or "Completed"))return BadRequest("Payments can be initiated only after boarding.");
        var ride=await db.RideOffers.FindAsync(b.RideOfferId);
        if(ride==null)return NotFound();
        ViewBag.Booking=b;ViewBag.Route=ride.Origin+" → "+ride.Destination;ViewBag.DriverId=ride.DriverId;ViewBag.Payout=files.GetDriver(ride.DriverId);
        ViewBag.Existing=await db.Payments.AsNoTracking().FirstOrDefaultAsync(x=>x.BookingId==bookingId && x.Status!="Void");
        ViewBag.HasDriverQr=!string.IsNullOrWhiteSpace(files.GetDriver(ride.DriverId).QrFile);
        return View();
    }

    // Payment is made externally using the actual QR uploaded by the assigned driver.
    // UniHop only records the receipt; driver verifies arrival before marking Paid.
    [Authorize(Roles="Passenger")]
    [HttpGet("WalletQR/{bookingId:int}")]
    public async Task<IActionResult> WalletQr(int bookingId)
    {
        var booking = await db.Bookings.AsNoTracking().FirstOrDefaultAsync(b => b.Id == bookingId && b.PassengerId == UserId);
        if (booking == null) return NotFound();
        if (booking.Status is not ("Boarded" or "Completed")) return BadRequest("QR checkout opens after boarding.");
        var ride = await db.RideOffers.AsNoTracking().FirstOrDefaultAsync(r => r.Id == booking.RideOfferId);
        if (ride == null) return NotFound();
        ViewBag.Booking = booking;
        ViewBag.Route = ride.Origin + " → " + ride.Destination;
        ViewBag.DriverName = await db.Users.AsNoTracking().Where(u => u.Id == ride.DriverId).Select(u => u.FullName).FirstOrDefaultAsync() ?? "Assigned driver";
        ViewBag.DriverId = ride.DriverId;
        ViewBag.HasDriverQr = !string.IsNullOrWhiteSpace(files.GetDriver(ride.DriverId).QrFile);
        ViewBag.Existing = await db.Payments.AsNoTracking().FirstOrDefaultAsync(p => p.BookingId == bookingId && p.Status != "Void");
        return View();
    }

    // Cash and QR payment both stay Pending until the assigned driver confirms receipt.
    [Authorize(Roles="Passenger")]
    [HttpPost("Checkout/{bookingId:int}")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Submit(int bookingId, string method, IFormFile? receiptImage)
    {
        if (method is not ("Cash" or "DuitNow QR"))
            return BadRequest("Choose Cash or UniHop QR.");

        await PaymentGate.WaitAsync();
        try
        {
            var booking = await db.Bookings.FirstOrDefaultAsync(b => b.Id == bookingId && b.PassengerId == UserId);
            if (booking == null) return NotFound();
            if (booking.Status is not ("Boarded" or "Completed"))
                return BadRequest("Payments are available only after boarding.");
            var ride = await db.RideOffers.AsNoTracking().FirstOrDefaultAsync(r => r.Id == booking.RideOfferId);
            if (ride == null) return NotFound();
            if (!await db.Users.AnyAsync(u => u.Id == ride.DriverId && u.Role == "Driver"))
                return BadRequest("This booking does not have an assigned driver.");
            if (await db.Payments.AnyAsync(p => p.BookingId == bookingId && p.Status != "Void"))
            {
                TempData["Error"] = "This booking already has a payment record. Payment cannot be submitted twice.";
                return RedirectToAction(nameof(Checkout), new { bookingId });
            }

            bool isQr = method == "DuitNow QR";
            string reference = "";
            if (isQr)
            {
                if (string.IsNullOrWhiteSpace(files.GetDriver(ride.DriverId).QrFile))
                    return BadRequest("The driver must upload a real DuitNow QR before accepting QR payments.");
                if (receiptImage == null || receiptImage.Length == 0)
                {
                    TempData["Error"] = "Upload the bank transfer receipt after paying the driver's QR.";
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
                BookingId = booking.Id,
                Amount = booking.TotalFare,
                Method = method,
                Reference = reference,
                Status = "Pending",
                RecordedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
            TempData["Toast"] = isQr
                ? "QR transfer receipt submitted. Your driver must verify the actual funds received before payment is marked Paid."
                : "Cash selected. Your driver must confirm receiving the cash before it is marked Paid.";
            return Redirect("/m/payments");
        }
        finally { PaymentGate.Release(); }
    }

    [Authorize(Roles="Passenger,Driver,Admin")]
    [HttpGet("Proof/{paymentId:int}")]
    public async Task<IActionResult> Proof(int paymentId)
    {
        var p=await db.Payments.FindAsync(paymentId);if(p==null)return NotFound();
        var booking=await db.Bookings.FindAsync(p.BookingId);if(booking==null)return NotFound();
        var ride=await db.RideOffers.FindAsync(booking.RideOfferId);
        int uid=UserId;var role=User.FindFirstValue(ClaimTypes.Role);
        if(role!="Admin"&&booking.PassengerId!=uid&&ride?.DriverId!=uid)return Forbid();
        var blob=files.ReadImage(p.Reference);return blob is null?NotFound():File(blob.Value.Item1,blob.Value.Item2);
    }
    [Authorize(Roles="Passenger,Driver,Admin")]
    [HttpGet("DriverQr/{driverId:int}")]
    public IActionResult DriverQr(int driverId)
    {
        var role=User.FindFirstValue(ClaimTypes.Role);
        // Only authenticated users with an active booking involving this driver, or driver/admin, can view.
        if(role!="Admin"&&driverId!=UserId&&!db.Bookings.Any(b=>b.PassengerId==UserId&&b.Status!="Cancelled"&&db.RideOffers.Any(r=>r.Id==b.RideOfferId&&r.DriverId==driverId)))return Forbid();
        var blob=files.ReadImage(files.GetDriver(driverId).QrFile);return blob is null?NotFound():File(blob.Value.Item1,blob.Value.Item2);
    }
}
