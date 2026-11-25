using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using UniHop.Data;
using UniHop.Services;

namespace UniHop.Controllers;

// Internal reporting only. These figures are NOT gateway-confirmed settlements.
[Authorize(Roles = "Admin")]
public class CommissionReportController(UniHopDb db) : Controller
{
    [HttpGet]
    public IActionResult Index()
    {
        var rows = (from payment in db.Payments.AsNoTracking()
                    join booking in db.Bookings.AsNoTracking() on payment.BookingId equals booking.Id
                    join ride in db.RideOffers.AsNoTracking() on booking.RideOfferId equals ride.Id
                    join driver in db.Users.AsNoTracking() on ride.DriverId equals driver.Id
                    where payment.Status == "Paid" && booking.Status == "Completed" && ride.Status == "Completed"
                    select new { payment.Id, payment.BookingId, payment.Amount, payment.RecordedAt, Driver = driver.FullName, ride.Origin, ride.Destination })
                   .ToList().OrderByDescending(x => x.RecordedAt)
                   .Select(x => new CommissionRowVm(x.Id, x.BookingId, x.Driver,
                       x.Origin + " → " + x.Destination, x.Amount,
                       CommissionCalculator.Commission(x.Amount),
                       CommissionCalculator.DriverShare(x.Amount), x.RecordedAt)).ToList();
        return View(new CommissionReportVm(rows));
    }
}

public sealed record CommissionRowVm(int PaymentId, int BookingId, string Driver,
    string Route, decimal Gross, decimal Commission, decimal DriverShare, DateTime RecordedAt);
public sealed record CommissionReportVm(List<CommissionRowVm> Rows)
{
    public decimal TotalGross => Rows.Sum(x => x.Gross);
    public decimal TotalCommission => Rows.Sum(x => x.Commission);
    public decimal TotalDriverShare => Rows.Sum(x => x.DriverShare);
}
