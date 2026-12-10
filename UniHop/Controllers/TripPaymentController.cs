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
public sealed class TripPaymentController(UniHopDb db, PrivatePaymentFiles files, RideAlertDelivery delivery) : Controller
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
                         select new { Booking = b, r.Origin, r.Destination, r.DriverId, r.VehicleId, d.FullName }).SingleOrDefaultAsync();
        if (row == null) return NotFound();
        if (row.Booking.Status is not ("Boarded" or "Completed")) return BadRequest("Payment opens after boarding.");

        ViewBag.Booking = row.Booking;
        var pickup = string.IsNullOrWhiteSpace(row.Booking.PickupPoint) ? row.Origin : row.Booking.PickupPoint;
        ViewBag.Route = pickup + " → " + row.Destination;
        ViewBag.DriverId = row.DriverId;
        ViewBag.DriverName = row.FullName;
        var vehicle = await db.Vehicles.AsNoTracking().Where(v=>v.Id==row.VehicleId).Select(v=>new {v.Make,v.Model,v.PlateNumber}).SingleOrDefaultAsync();
        ViewBag.Vehicle = vehicle == null ? "Vehicle details unavailable" : vehicle.Make + " " + vehicle.Model + " · " + vehicle.PlateNumber;
        ViewBag.DistanceMetres = await db.PassengerRideRequests.AsNoTracking().Where(q=>q.BookingId==bookingId).Select(q=>q.DistanceMetres).FirstOrDefaultAsync();
        ViewBag.HasPlatformQr = files.GetPlatformQr().HasValue;
        ViewBag.Existing = await db.Payments.AsNoTracking()
            .Where(p => p.BookingId == bookingId && p.Status != "Void")
            .OrderByDescending(p => p.Status == "Paid").ThenByDescending(p => p.Id).FirstOrDefaultAsync();
        return View(view);
    }

    [Authorize(Roles = "Passenger")]
    [HttpPost("Checkout/{bookingId:int}")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Submit(int bookingId, string method, IFormFile? receiptImage)
    {
        if (method is not ("Cash" or "UniHop QR")) return BadRequest("Choose Cash or UniHop QR.");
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
        if (order.TotalFare <= 0) return BadRequest("Invalid booking fare.");
        if (await db.Payments.AnyAsync(p => p.BookingId == bookingId && p.Status != "Void"))
            return RedirectToAction(nameof(Checkout), new { bookingId });

        var reference = "";
        if (method == "UniHop QR")
        {
            if (!files.GetPlatformQr().HasValue)
                return BadRequest("UniHop has not configured its receiving QR yet.");
            if (receiptImage == null || receiptImage.Length == 0)
            {
                TempData["Error"] = "Upload your receipt after paying UniHop.";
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
        await SmartRideAlerts.Booking(db,delivery,bookingId,"PaymentPending",User.Identity?.Name??"Passenger","Payment submitted. Review and confirm the passenger payment.","driver");
        TempData["Toast"] = method == "Cash" ? "Cash selected. Your driver will confirm receipt."
            : "QR receipt submitted. Your assigned driver will review and confirm the payment.";
        return RedirectToAction("Index", "Modules", new { module = "payments" });
    }

    [Authorize(Roles="Passenger")]
    [HttpPost("Correct/{paymentId:int}")][ValidateAntiForgeryToken]
    public async Task<IActionResult> Correct(int paymentId,string operation,bool acknowledge,IFormFile? receiptImage)
    {
        IActionResult Back()=>RedirectToAction("Details","PassengerPayments",new{id=paymentId});
        if(!acknowledge){TempData["Error"]="Confirm the statement before continuing.";return Back();}
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        if(db.Database.IsSqlServer())await db.Database.ExecuteSqlInterpolatedAsync($"SELECT Id FROM Payments WITH (UPDLOCK) WHERE Id={paymentId}");
        var row=await (from p in db.Payments join b in db.Bookings on p.BookingId equals b.Id where p.Id==paymentId && b.PassengerId==UserId select new{Payment=p,Booking=b}).SingleOrDefaultAsync();
        if(row==null)return NotFound();var payment=row.Payment;
        if(payment.Status is not ("Pending" or "Rejected") || row.Booking.Status is not ("Boarded" or "Completed") || await db.Payments.AnyAsync(p=>p.BookingId==payment.BookingId && p.Id!=paymentId && p.Status!="Void")) {TempData["Error"]="Only the current pending or rejected payment can be corrected.";return Back();}
        if(operation=="void-cash" && payment.Status=="Pending" && payment.Method=="Cash" && string.IsNullOrWhiteSpace(payment.Reference)){
            payment.Status="Void";payment.CorrectionNote="Passenger withdrew unpaid cash selection; no cash received declared.";
            await db.SaveChangesAsync();await tx.CommitAsync();await SmartRideAlerts.Booking(db,delivery,payment.BookingId,"PaymentPending",User.Identity?.Name??"Passenger","Cash selection withdrawn. Check the current payment record before collecting payment.","driver");
            TempData["Toast"]="Unpaid cash selection cancelled. Choose the correct payment method.";return RedirectToAction(nameof(Checkout),new{bookingId=payment.BookingId});
        }
        if(operation=="replace-proof" && payment.Method=="UniHop QR" && receiptImage!=null && receiptImage.Length>0){
            string reference;try{reference=await files.SaveImage(receiptImage);}catch(InvalidOperationException ex){TempData["Error"]=ex.Message;return Back();}
            payment.Status="Void";payment.CorrectionNote=JoinNote(payment.CorrectionNote,"Proof superseded; no refund.");
            var replacement=new PaymentRecord{BookingId=payment.BookingId,Amount=payment.Amount,Method=payment.Method,Reference=reference,Status="Pending",RecordedAt=DateTime.UtcNow,CorrectionNote=$"Corrected proof for P-{payment.Id}. Do not pay again."};
            db.Payments.Add(replacement);await db.SaveChangesAsync();await tx.CommitAsync();await SmartRideAlerts.Booking(db,delivery,payment.BookingId,"PaymentPending",User.Identity?.Name??"Passenger","Corrected QR proof submitted. Review the new receipt; do not collect twice.","driver");
            TempData["Toast"]="Corrected proof submitted. Do not pay again.";return RedirectToAction("Details","PassengerPayments",new{id=replacement.Id});
        }
        TempData["Error"]="This correction is not permitted. Actual transfers require manual reconciliation.";return Back();
    }

    private static string JoinNote(string? prior,string note)
    {
        var value=string.IsNullOrWhiteSpace(prior)?note:prior+" | "+note;
        return value.Length<=200?value:note.Length<=200?note:note[..200]; // Full review messages are also recorded as notifications.
    }

    [Authorize(Roles="Driver,Passenger,Admin")]
    [HttpPost("Review/{paymentId:int}")][ValidateAntiForgeryToken]
    public async Task<IActionResult> Review(int paymentId,string operation,string? reason)
    {
        if(UserId<=0)return Forbid();
        var driver=User.IsInRole("Driver");var passenger=User.IsInRole("Passenger");var admin=User.IsInRole("Admin");
        IActionResult Back()=>passenger?RedirectToAction("Details","PassengerPayments",new{id=paymentId}):RedirectToAction("Receipt","PaymentCenter",new{id=paymentId});
        reason=(reason??"").Trim();
        if(reason.Length is <3 or >140){TempData["Error"]="Enter a reason of 3–140 characters.";return Back();}
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        if(db.Database.IsSqlServer())await db.Database.ExecuteSqlInterpolatedAsync($"SELECT Id FROM Payments WITH (UPDLOCK) WHERE Id={paymentId}");
        var row=await (from p in db.Payments join b in db.Bookings on p.BookingId equals b.Id join r in db.RideOffers on b.RideOfferId equals r.Id where p.Id==paymentId select new{Payment=p,Booking=b,r.DriverId}).SingleOrDefaultAsync();
        if(row==null)return NotFound();
        if(!admin && !(driver&&row.DriverId==UserId) && !(passenger&&row.Booking.PassengerId==UserId))return Forbid();
        var pay=row.Payment;
        if(pay.Method!="UniHop QR" || row.Booking.Status is not ("Boarded" or "Completed") || await db.Payments.AnyAsync(p=>p.BookingId==pay.BookingId&&p.Id!=pay.Id&&p.Status!="Void")) {TempData["Error"]="Only the current QR payment can be reviewed.";return Back();}
        string label;
        if(driver&&row.DriverId==UserId&&operation=="reject"&&pay.Status=="Pending") {pay.Status="Rejected";label="Driver rejected proof";}
        else if(passenger&&row.Booking.PassengerId==UserId&&operation=="dispute"&&pay.Status is ("Pending" or "Rejected")){pay.Status="Disputed";label="Passenger requested review";}
        else if(admin&&operation=="resolve"&&pay.Status=="Disputed"){pay.Status="Rejected";label="Admin reviewed; proof correction needed";}
        else if(admin&&operation=="reopen"&&pay.Status=="Disputed"){pay.Status="Pending";label="Admin reopened driver verification";}
        else {TempData["Error"]="This review action is not available for the current status.";return Back();}
        pay.CorrectionNote=JoinNote(pay.CorrectionNote,label+": "+reason);
        if(admin)db.AdminActivities.Add(new AdminActivity{ActorId=UserId,TargetId=pay.Id,Action="Payment P-"+pay.Id+" "+label+": "+reason});
        var recipients=new[]{row.Booking.PassengerId,row.DriverId};
        if(operation=="dispute")recipients=recipients.Concat(await db.Users.Where(u=>u.Role=="Admin"&&u.Status=="Active").Select(u=>u.Id).ToArrayAsync()).Distinct().ToArray();
        foreach(var id in recipients.Distinct())db.RideAlerts.Add(RideAlertDelivery.New(id,-pay.BookingId,"PaymentPending","UniHop",$"Payment P-{pay.Id}: {label}. {reason}"));
        await db.SaveChangesAsync();await tx.CommitAsync();await delivery.Changed(recipients);
        TempData["Toast"]="Payment review recorded. No money was refunded or transferred.";return Back();
    }

    [Authorize(Roles = "Passenger,Admin")]
    [HttpGet("PlatformQr/{bookingId:int}")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> PlatformQr(int bookingId)
    {
        if (!User.IsInRole("Admin") && !await db.Bookings.AnyAsync(b => b.Id == bookingId &&
            b.PassengerId == UserId && (b.Status == "Boarded" || b.Status == "Completed"))) return Forbid();
        var image = files.GetPlatformQr();
        return image.HasValue ? File(image.Value.Item1, image.Value.Item2) : NotFound();
    }

    [Authorize(Roles = "Passenger,Driver,Admin")]
    [HttpGet("Proof/{paymentId:int}")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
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
