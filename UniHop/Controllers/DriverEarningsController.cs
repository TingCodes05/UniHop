using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using UniHop.Data;
using UniHop.Models;
using UniHop.Services;

namespace UniHop.Controllers;

[Authorize(Roles = "Admin")]
public class DriverEarningsController(UniHopDb db) : Controller
{
    private int CurrentDriverId => int.TryParse(
        User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0;

    // Calculated 90% share from locally marked Paid/Completed records;
    // not a bank payout and not a gateway-confirmed settlement.
    private List<DriverEarningsRowVm> PaidCompletedRecords()
    {
        int driverId = CurrentDriverId;
        return (from payment in db.Payments.AsNoTracking()
                join booking in db.Bookings.AsNoTracking()
                    on payment.BookingId equals booking.Id
                join ride in db.RideOffers.AsNoTracking()
                    on booking.RideOfferId equals ride.Id
                where ride.DriverId == driverId
                      && ride.Status == "Completed"
                      && booking.Status == "Completed"
                      && payment.Status == "Paid"
                select new DriverEarningsRowVm
                {
                    PaymentId = payment.Id,
                    BookingId = booking.Id,
                    RideId = ride.Id,
                    Route = ride.Origin + " → " + ride.Destination,
                    GrossFare = payment.Amount,
                    PlatformCommission = CommissionCalculator.Commission(payment.Amount),
                    Amount = CommissionCalculator.DriverShare(payment.Amount),
                    RecordedAt = payment.RecordedAt
                }).OrderByDescending(x => x.RecordedAt).ToList();
    }

    private static (int year, int month) ResolvePeriod(int? year, int? month)
    {
        int y = year is >= 2020 and <= 2100 ? year.Value : DateTime.Today.Year;
        int m = month is >= 1 and <= 12 ? month.Value : DateTime.Today.Month;
        return (y, m);
    }

    [HttpGet]
    public IActionResult Index(int? year, int? month)
    {
        var period = ResolvePeriod(year, month);
        if (!User.IsInRole("Driver") && !User.IsInRole("Admin")))
            return Forbid();
        
        var all = PaidCompletedRecords(
            User.IsInRole("Admin") ? null : CurrentDriverId
        );
        var monthly = all.Where(x => x.RecordedAt.Year == period.year &&
                                     x.RecordedAt.Month == period.month).ToList();
        return View(new DriverEarningsVm
        {
            Year = period.year,
            Month = period.month,
            TotalEarnings = all.Sum(x => x.Amount),
            MonthlyEarnings = monthly.Sum(x => x.Amount),
            CompletedPaidBookings = all.Count,
            Rows = monthly
        });
    }

    [HttpGet]
    public IActionResult Export(int? year, int? month)
    {
        var period = ResolvePeriod(year, month);
        var rows = PaidCompletedRecords(null)
            .Where(x => x.RecordedAt.Year == period.year && x.RecordedAt.Month == period.month);
        static string Csv(string text) => "\"" + text.Replace("\"", "\"\"") + "\"";
        var lines = new List<string> { "PaymentId,BookingId,RideId,Route,GrossFareRM,UniHopCommissionRM_10Percent,DriverShareRM_90Percent,PaymentRecordedDate" };
        foreach (var r in rows)
        {
            lines.Add(string.Join(",", r.PaymentId, r.BookingId, r.RideId,
                Csv(r.Route),
                r.GrossFare.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture),
                r.PlatformCommission.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture),
                r.Amount.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture),
                Csv(r.RecordedAt.ToString("yyyy-MM-dd HH:mm:ss"))));
        }
        return File(new UTF8Encoding(true).GetBytes(string.Join("\r\n", lines)),
            "text/csv", $"unihop-driver-earnings-{period.year:D4}-{period.month:D2}.csv");
    }
}
