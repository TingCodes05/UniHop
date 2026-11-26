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
        return View();
    }

    // A screenshot is a payment claim, not bank settlement. The receiver must confirm funds.
    [Authorize(Roles="Passenger")]
    [HttpPost("Checkout/{bookingId:int}")][ValidateAntiForgeryToken]
    public async Task<IActionResult> Submit(int bookingId,string method,IFormFile? receiptImage)
    {
        var b=await db.Bookings.FirstOrDefaultAsync(x=>x.Id==bookingId && x.PassengerId==UserId && (x.Status=="Boarded" || x.Status=="Completed"));
        if(b==null)return NotFound();
        if(method!="Cash"&&method!="Bank Transfer"&&method!="DuitNow QR")return BadRequest("Unsupported payment method.");
        if(method!="Cash")return BadRequest("UniHop wallet online payment is not configured. Bank/QR requires an approved payment gateway and confirmed settlement.");
        var ride=await db.RideOffers.FindAsync(b.RideOfferId);if(ride==null)return NotFound();
        var payout=files.GetDriver(ride.DriverId);
        if(method=="Bank Transfer"&&(string.IsNullOrWhiteSpace(payout.AccountName)||string.IsNullOrWhiteSpace(payout.AccountNumber)))
        {TempData["Error"]="Driver has not supplied bank details.";return RedirectToAction(nameof(Checkout),new{bookingId});}
        if(method=="DuitNow QR"&&string.IsNullOrWhiteSpace(payout.QrFile))
        {TempData["Error"]="Driver has not uploaded a QR.";return RedirectToAction(nameof(Checkout),new{bookingId});}
        if(method!="Cash"&&(receiptImage==null||receiptImage.Length==0))
        {TempData["Error"]="Upload your transaction receipt image.";return RedirectToAction(nameof(Checkout),new{bookingId});}
        if(await db.Payments.AnyAsync(p=>p.BookingId==bookingId&&p.Status!="Void"))
        {TempData["Error"]="A payment record already exists for this booking.";return RedirectToAction(nameof(Checkout),new{bookingId});}
        string key="";
        try{if(method!="Cash")key=await files.SaveImage(receiptImage!);}
        catch(InvalidOperationException ex){TempData["Error"]=ex.Message;return RedirectToAction(nameof(Checkout),new{bookingId});}
        db.Payments.Add(new PaymentRecord{BookingId=bookingId,Amount=b.TotalFare,Method=method,Reference=key,Status="Pending",RecordedAt=DateTime.UtcNow});
        await db.SaveChangesAsync();
        TempData["Toast"]=method=="Cash"?"Cash payment selected. The driver must confirm receiving it.":"Receipt uploaded. Payment is awaiting driver's bank receipt verification.";
        return Redirect("/m/payments");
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
