using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using UniHop.Data;
using UniHop.Models;

namespace UniHop.Services;

public static class FinanceReports
{
    public static async Task<FinanceReportVm> Build(UniHopDb db, int? driverId, FinancePeriod period, string? method)
    {
        var isAdmin = !driverId.HasValue;
        var filterDriver = driverId.GetValueOrDefault();
        var raw = await (from p in db.Payments.AsNoTracking()
                         join b in db.Bookings.AsNoTracking() on p.BookingId equals b.Id
                         join r in db.RideOffers.AsNoTracking() on b.RideOfferId equals r.Id
                         join d in db.Users.AsNoTracking() on r.DriverId equals d.Id
                         where p.Status == "Paid" && b.Status == "Completed" && r.Status == "Completed" &&
                               (isAdmin || r.DriverId == filterDriver)
                         select new { p.Id, p.BookingId, RideId = r.Id, d.FullName, r.Origin, r.Destination, p.Method, p.Amount, RecordedAt = p.ConfirmedAt ?? p.RecordedAt }).ToListAsync();
        // Match the wallet's one paid record per booking, and preserve legacy channels separately.
        var all = raw.Where(p=>p.Amount>0 && p.Method!="UniHop QR (Demo)").GroupBy(p=>p.BookingId)
            .Select(g=>g.OrderByDescending(p=>p.Id).First())
            .Select(p=>new FinanceRow(p.Id,p.BookingId,p.RideId,p.FullName,p.Origin+" → "+p.Destination,p.Method,p.Amount,CommissionCalculator.Commission(p.Amount),p.RecordedAt)).ToList();
        var channel = method is "cash" or "qr" or "other" ? method : "all";
        return new FinanceReportVm { Period = period, Method = channel, IsAdmin = !driverId.HasValue,
            LifetimeNet = all.Sum(r=>r.Net), Rows = all.Where(r=>period.Includes(r.RecordedAt) && (channel=="all"||r.Channel==channel)).OrderByDescending(r=>r.RecordedAt).ThenByDescending(r=>r.PaymentId).ToList() };
    }
    public static byte[] Csv(FinanceReportVm report)
    {
        static string Text(string s) { if(s.Length>0 && "=+-@\t\r\n".Contains(s[0])) s="'"+s; return "\""+s.Replace("\"","\"\"")+"\""; }
        static string Money(decimal n) => n.ToString("0.00",CultureInfo.InvariantCulture);
        var output = new List<string> { "PaymentId,BookingId,RideId,Driver,Route,Method,GrossFareRM,CommissionRM,DriverShareRM,ConfirmationOrRecordedMalaysiaTime" };
        foreach(var r in report.Rows) output.Add(string.Join(",",r.PaymentId,r.BookingId,r.RideId,Text(r.Driver),Text(r.Route),Text(r.Method),Money(r.Gross),Money(r.Commission),Money(r.Net),Text(FinancePeriod.Local(r.RecordedAt).ToString("yyyy-MM-dd HH:mm:ss"))));
        return new UTF8Encoding(true).GetBytes(string.Join("\r\n",output));
    }
}
