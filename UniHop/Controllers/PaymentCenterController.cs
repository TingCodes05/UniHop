using System.Security.Claims;
using System.Net;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using UniHop.Data;
using UniHop.Models;

namespace UniHop.Controllers;

[Authorize(Roles = "Admin,Passenger,Driver")]
[Route("PaymentCenter")]
[ResponseCache(NoStore=true, Location=ResponseCacheLocation.None)]
public sealed class PaymentCenterController(UniHopDb db) : Controller
{
    private int UserId => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : -1;
    private bool IsAdmin => User.IsInRole("Admin");
    private bool IsDriver => User.IsInRole("Driver");

    [HttpGet("")]
    public async Task<IActionResult> Index(string? status, string? method, string? q, DateTime? start, DateTime? end)
    {
        if(UserId<=0)return Forbid();
        if(User.IsInRole("Passenger"))return RedirectToAction("Index","PassengerPayments",new {status,method,q,from=start,to=end});
        var uid=UserId; var admin=IsAdmin; var driver=IsDriver;
        var records = await (from payment in db.Payments.AsNoTracking()
                             join booking in db.Bookings.AsNoTracking() on payment.BookingId equals booking.Id
                             join ride in db.RideOffers.AsNoTracking() on booking.RideOfferId equals ride.Id
                             join passenger in db.Users.AsNoTracking() on booking.PassengerId equals passenger.Id
                             where admin || (driver ? ride.DriverId == uid : booking.PassengerId == uid)
                             select new PaymentCenterRow { Id=payment.Id, BookingId=booking.Id, Passenger=passenger.FullName,
                                 Route=ride.Origin+" → "+ride.Destination, Amount=payment.Amount, Status=payment.Status,
                                 Method=payment.Method, RecordedAt=payment.RecordedAt }).ToListAsync();
        // Unpaid is a booking with no active payment record, not a fabricated payment.
        var unpaid = await (from b in db.Bookings.AsNoTracking()
                            join r in db.RideOffers.AsNoTracking() on b.RideOfferId equals r.Id
                            join passenger in db.Users.AsNoTracking() on b.PassengerId equals passenger.Id
                            where (admin || (driver ? r.DriverId==uid : b.PassengerId==uid)) && (b.Status=="Boarded" || b.Status=="Completed") &&
                                  !db.Payments.Any(p=>p.BookingId==b.Id && p.Status!="Void")
                            select new PaymentCenterRow { BookingId=b.Id, Passenger=passenger.FullName, Route=r.Origin+" → "+r.Destination, Amount=b.TotalFare,
                                Status="Unpaid", Method="—", RecordedAt=b.BookedAt }).ToListAsync();
        records.AddRange(unpaid);
        var chosenStatus=status is "Paid" or "Pending" or "Void" or "Unpaid" or "Rejected" or "Disputed"?status:"All";
        var chosenMethod=method is "Cash" or "UniHop QR" or "Other"?method:"All";
        q=(q??"").Trim(); if(q.Length>150)q=q[..150];
        var filtered=records.Where(r=>(chosenStatus=="All"||r.Status==chosenStatus) && (chosenMethod=="All"|| (chosenMethod=="Other"?r.Id>0 && r.Method is not ("Cash" or "UniHop QR"):r.Method==chosenMethod)) &&
            (!start.HasValue||FinancePeriod.Local(r.RecordedAt).Date>=start.Value.Date) && (!end.HasValue||FinancePeriod.Local(r.RecordedAt).Date<=end.Value.Date) &&
            (q.Length==0 || ($"P-{r.Id} B-{r.BookingId} {r.Route} {r.Method} {r.Passenger}").Contains(q,StringComparison.OrdinalIgnoreCase))).OrderByDescending(r=>r.RecordedAt).ThenByDescending(r=>r.Id).ToList();
        ViewBag.Status=chosenStatus;ViewBag.Method=chosenMethod;ViewBag.Search=q;ViewBag.Start=start?.ToString("yyyy-MM-dd");ViewBag.End=end?.ToString("yyyy-MM-dd");
        ViewData["Title"]="Payment Center";
        return View(new PaymentCenterVm { IsAdmin=admin, Records=filtered });
    }

    private async Task<PaymentReceiptVm?> FindReceipt(int id)
    {
        var uid=UserId; var admin=IsAdmin; var driver=IsDriver;
        return await (from p in db.Payments.AsNoTracking()
                      join b in db.Bookings.AsNoTracking() on p.BookingId equals b.Id
                      join r in db.RideOffers.AsNoTracking() on b.RideOfferId equals r.Id
                      join passenger in db.Users.AsNoTracking() on b.PassengerId equals passenger.Id
                      where p.Id==id && (admin || (driver ? r.DriverId==uid : b.PassengerId==uid))
                      select new PaymentReceiptVm { Id=p.Id, BookingId=b.Id, Passenger=passenger.FullName, Route=r.Origin+" → "+r.Destination,
                          Departure=r.Departure, Seats=b.Seats, Amount=p.Amount, Status=p.Status, Method=p.Method, Reference=p.Reference, RecordedAt=p.RecordedAt, CorrectionNote=p.CorrectionNote }).SingleOrDefaultAsync();
    }
    [HttpGet("Receipt/{id:int}")]
    public async Task<IActionResult> Receipt(int id)
    {
        if(UserId<=0)return Forbid();
        if(User.IsInRole("Passenger"))return RedirectToAction("Details","PassengerPayments",new {id});
        var receipt=await FindReceipt(id); if(receipt==null)return NotFound();
        ViewData["Title"]="Payment Record P-"+receipt.Id;
        return View(receipt);
    }
    [HttpGet("Download/{id:int}")]
    public async Task<IActionResult> Download(int id)
    {
        if(UserId<=0)return Forbid();
        if(User.IsInRole("Passenger"))return RedirectToAction("Download","PassengerPayments",new {id});
        var r=await FindReceipt(id); if(r==null || r.Status!="Paid")return NotFound();
        string H(string value)=>WebUtility.HtmlEncode(value);
        var html=$"<!doctype html><html lang='en'><meta charset='utf-8'><title>UniHop Receipt P-{r.Id}</title><style>body{{font:16px system-ui;max-width:640px;margin:40px auto;padding:24px}}h1{{color:#98446f}}dt{{font-weight:bold}}dd{{margin:0 0 12px}}</style><h1>UniHop Payment Receipt</h1><h2>P-{r.Id} · Booking B-{r.BookingId}</h2><dl><dt>Passenger</dt><dd>{H(r.Passenger)}</dd><dt>Route</dt><dd>{H(r.Route)}</dd><dt>Payment method</dt><dd>{H(r.Method)}</dd><dt>Amount</dt><dd>RM {r.Amount:0.00}</dd><dt>Recorded (Malaysia time)</dt><dd>{FinancePeriod.Local(r.RecordedAt):yyyy-MM-dd HH:mm}</dd><dt>Status</dt><dd>Paid</dd></dl><p>Confirmed within UniHop. This is not a bank-issued receipt or LHDN-validated e-Invoice.</p></html>";
        return File(Encoding.UTF8.GetBytes(html),"text/html; charset=utf-8",$"unihop-receipt-P-{r.Id}.html");
    }
}
public sealed class PaymentCenterVm
{
    public bool IsAdmin { get; set; }
    public List<PaymentCenterRow> Records { get; set; } = new();
}
public sealed class PaymentCenterRow
{
    public int Id { get; set; }
    public int BookingId { get; set; }
    public string Passenger { get; set; } = "";
    public string Route { get; set; } = "";
    public decimal Amount { get; set; }
    public string Status { get; set; } = "";
    public string Method { get; set; } = "";
    public DateTime RecordedAt { get; set; }
}
public sealed class PaymentReceiptVm
{
    public int Id { get; set; }
    public int BookingId { get; set; }
    public string Passenger { get; set; } = "";
    public string Route { get; set; } = "";
    public DateTime Departure { get; set; }
    public int Seats { get; set; }
    public decimal Amount { get; set; }
    public string Status { get; set; } = "";
    public string Method { get; set; } = "";
    public string Reference { get; set; } = "";
    public string? CorrectionNote {get;set;}
    public DateTime RecordedAt { get; set; }
}
