using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using UniHop.Data;

namespace UniHop.Controllers;

[Authorize(Roles = "Admin,Passenger,Driver")]
[Route("PaymentCenter")]
public sealed class PaymentCenterController(UniHopDb db) : Controller
{
    private int UserId => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : -1;
    private bool IsAdmin => User.IsInRole("Admin");

    [HttpGet("")]
    public async Task<IActionResult> Index()
    {
        var records = await (from payment in db.Payments.AsNoTracking()
                             join booking in db.Bookings.AsNoTracking() on payment.BookingId equals booking.Id
                             join ride in db.RideOffers.AsNoTracking() on booking.RideOfferId equals ride.Id
                             join passenger in db.Users.AsNoTracking() on booking.PassengerId equals passenger.Id
                             where IsAdmin || booking.PassengerId == UserId
                             orderby payment.RecordedAt descending
                             select new PaymentCenterRow
                             {
                                 Id = payment.Id,
                                 BookingId = booking.Id,
                                 Passenger = passenger.FullName,
                                 Route = ride.Origin + " → " + ride.Destination,
                                 Amount = payment.Amount,
                                 Status = payment.Status,
                                 Method = payment.Method,
                                 RecordedAt = payment.RecordedAt
                             }).ToListAsync();
        ViewData["Title"] = "Payment Center";
        return View(new PaymentCenterVm { IsAdmin = IsAdmin, Records = records });
    }

    [HttpGet("Receipt/{id:int}")]
    public async Task<IActionResult> Receipt(int id)
    {
        var receipt = await (from payment in db.Payments.AsNoTracking()
                             join booking in db.Bookings.AsNoTracking() on payment.BookingId equals booking.Id
                             join ride in db.RideOffers.AsNoTracking() on booking.RideOfferId equals ride.Id
                             join passenger in db.Users.AsNoTracking() on booking.PassengerId equals passenger.Id
                             where payment.Id == id && (IsAdmin || booking.PassengerId == UserId)
                             select new PaymentReceiptVm
                             {
                                 Id = payment.Id,
                                 BookingId = booking.Id,
                                 Passenger = passenger.FullName,
                                 Route = ride.Origin + " → " + ride.Destination,
                                 Departure = ride.Departure,
                                 Seats = booking.Seats,
                                 Amount = payment.Amount,
                                 Status = payment.Status,
                                 Method = payment.Method,
                                 Reference = payment.Reference,
                                 RecordedAt = payment.RecordedAt
                             }).SingleOrDefaultAsync();
        if (receipt == null) return NotFound();
        ViewData["Title"] = "Payment Record P-" + receipt.Id;
        return View(receipt);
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
    public DateTime RecordedAt { get; set; }
}
