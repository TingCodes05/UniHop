using System.Globalization;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using UniHop.Data;
using UniHop.Models;
using UniHop.Services;

namespace UniHop.Controllers;

[Authorize(Roles = "Passenger")]
[Route("my-payments")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class PassengerPaymentsController(UniHopDb db) : Controller
{
    private int Uid => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0;
    // Project only passenger-facing fields; never expose raw storage keys or financial split data.
    private IQueryable<PassengerPaymentRow> Payments(int uid) =>
        from p in db.Payments.AsNoTracking()
        join b in db.Bookings.AsNoTracking() on p.BookingId equals b.Id
        join r in db.RideOffers.AsNoTracking() on b.RideOfferId equals r.Id
        join u in db.Users.AsNoTracking() on b.PassengerId equals u.Id
        join d in db.Users.AsNoTracking() on r.DriverId equals d.Id into drivers
        from d in drivers.DefaultIfEmpty()
        join v in db.Vehicles.AsNoTracking() on r.VehicleId equals v.Id into vehicles
        from v in vehicles.DefaultIfEmpty()
        where b.PassengerId == uid
        select new PassengerPaymentRow
        {
            Id=p.Id, BookingId=b.Id, Passenger=u.FullName, Driver=d==null?"Unavailable":d.FullName,
            Vehicle=v==null?"Unavailable":v.Make+" "+v.Model, Plate=v==null?"":v.PlateNumber,
            Pickup=b.PickupPoint==null || b.PickupPoint==""?r.Origin:b.PickupPoint, Destination=r.Destination,
            BookingStatus=b.Status, Method=p.Method, Status=p.Status, Amount=p.Amount, RecordedAt=p.RecordedAt, ConfirmedAt=p.ConfirmedAt,CorrectionNote=p.CorrectionNote,Seats=b.Seats,
            HasProof=p.Reference!=null && p.Reference.Trim()!="" && (p.Method=="UniHop QR" || p.Method=="DuitNow QR" || p.Method=="Bank Transfer")
        };
    private async Task<List<PassengerPaymentRow>> Load(int uid)
    {
        var rows = await Payments(uid).ToListAsync();
        var unpaid = await (from b in db.Bookings.AsNoTracking()
            join r in db.RideOffers.AsNoTracking() on b.RideOfferId equals r.Id
            join d in db.Users.AsNoTracking() on r.DriverId equals d.Id into drivers
            from d in drivers.DefaultIfEmpty()
            where b.PassengerId==uid && (b.Status=="Boarded" || b.Status=="Completed") &&
                !db.Payments.Any(p=>p.BookingId==b.Id && p.Status!="Void")
            select new PassengerPaymentRow { BookingId=b.Id, Driver=d==null?"Unavailable":d.FullName,
                Pickup=b.PickupPoint==null || b.PickupPoint==""?r.Origin:b.PickupPoint, Destination=r.Destination,
                BookingStatus=b.Status, Status="Unpaid", Method="—", Amount=b.TotalFare, RecordedAt=b.BookedAt }).ToListAsync();
        rows.AddRange(unpaid);
        return rows;
    }
    private static string StatusFilter(string? status) => status is "Paid" or "Pending" or "Unpaid" or "Void" or "Rejected" or "Disputed" or "Other" ? status : "All";
    private static string MethodFilter(string? method) => method is "Cash" or "UniHop QR" or "Other" ? method : "All";
    private static string SearchFilter(string? q) { var s=(q??"").Trim(); return s.Length>150?s[..150]:s; }
    private static bool OtherMethod(PassengerPaymentRow x) => x.Id>0 && x.Method is not ("Cash" or "UniHop QR");
    private static List<PassengerPaymentRow> Filter(IEnumerable<PassengerPaymentRow> rows,string status,string method,string q,DateTime? from,DateTime? to) => rows
        .Where(x => (status=="All" || (status=="Other"?x.Status is not ("Paid" or "Pending" or "Unpaid" or "Void" or "Rejected" or "Disputed"):x.Status==status))
            && (method=="All" || (method=="Other"?OtherMethod(x):x.Method==method))
            && (!from.HasValue || FinancePeriod.Local(x.EffectiveDate).Date>=from.Value.Date)
            && (!to.HasValue || FinancePeriod.Local(x.EffectiveDate).Date<=to.Value.Date)
            && (q.Length==0 || PassengerRideCentre.English($"P-{x.Id} B-{x.BookingId} {x.Pickup} {x.Destination} {x.Driver} {x.Method} {x.Status}").Contains(q,StringComparison.OrdinalIgnoreCase)))
        .OrderByDescending(x=>x.EffectiveDate).ThenByDescending(x=>x.Id).ThenByDescending(x=>x.BookingId).ToList();
    private static List<PassengerSpendingPoint> Trend(List<PassengerPaymentRow> paid, string period)
    {
        var today=FinancePeriod.Today;
        var monday=today.AddDays(-(((int)today.DayOfWeek+6)%7));
        var start=period=="month"?new DateTime(today.Year,today.Month,1):period=="lastweek"?monday.AddDays(-7):monday;
        var end=period=="month"?start.AddMonths(1).AddDays(-1):start.AddDays(6);
        var result=new List<PassengerSpendingPoint>();
        for(var date=start;date<=end;date=date.AddDays(period=="month"?7:1))
        {
            var last=period=="month"?date.AddDays(6):date;
            if(last>end)last=end;
            var label=date.ToString("dd MMM",CultureInfo.InvariantCulture)+(last==date?"":"–"+last.ToString("dd MMM",CultureInfo.InvariantCulture));
            result.Add(new(label,paid.Where(x=>FinancePeriod.Local(x.EffectiveDate).Date>=date && FinancePeriod.Local(x.EffectiveDate).Date<=last).Sum(x=>x.Amount)));
        }
        return result;
    }
    [HttpGet("")]
    public async Task<IActionResult> Index(string? status,string? method,string? q,DateTime? from,DateTime? to,string? period,int page=1)
    {
        if(Uid<=0)return Forbid();
        var rows=await Load(Uid); var paid=rows.Where(x=>x.Paid).ToList();
        var s=StatusFilter(status);var m=MethodFilter(method);var search=SearchFilter(q);
        var chosenPeriod=period is "lastweek" or "month"?period:"week";
        var filtered=Filter(rows,s,m,search,from,to);
        const int size=8;var pages=Math.Max(1,(filtered.Count+size-1)/size);page=Math.Clamp(page,1,pages);
        return View(new PassengerPaymentHistoryVm { Rows=filtered.Skip((page-1)*size).Take(size).ToList(),
            TotalPaid=paid.Sum(x=>x.Amount),Cash=paid.Where(x=>x.Method=="Cash").Sum(x=>x.Amount),
            Qr=paid.Where(x=>x.Method=="UniHop QR").Sum(x=>x.Amount),Other=paid.Where(OtherMethod).Sum(x=>x.Amount),
            PaidCount=paid.Count,PendingCount=rows.Count(x=>x.Status=="Pending"),UnpaidCount=rows.Count(x=>x.Status=="Unpaid"),
            VoidCount=rows.Count(x=>x.Status=="Void"),RejectedCount=rows.Count(x=>x.Status=="Rejected"),DisputedCount=rows.Count(x=>x.Status=="Disputed"),TotalCount=rows.Count,Status=s,Method=m,Search=search,From=from,To=to,
            Period=chosenPeriod,Trend=Trend(paid,chosenPeriod),Page=page,PageCount=pages,MatchingCount=filtered.Count });
    }
    [HttpGet("details/{id:int}")]
    public async Task<IActionResult> Details(int id)
    {
        if(Uid<=0)return Forbid();
        var row=await Payments(Uid).SingleOrDefaultAsync(x=>x.Id==id);
        if(row==null)return NotFound();
        var prefix=$"Payment P-{id}:";
        ViewBag.ReviewHistory=await db.RideAlerts.AsNoTracking().Where(a=>a.RecipientId==Uid&&a.RideRequestId==-row.BookingId&&a.Kind=="PaymentPending"&&a.Detail.StartsWith(prefix)).OrderByDescending(a=>a.Id).Take(30).ToListAsync();
        return View(row);
    }
    [HttpGet("receipt/{id:int}.pdf")]
    public async Task<IActionResult> Download(int id)
    {
        if(Uid<=0)return Forbid();
        var row=await Payments(Uid).SingleOrDefaultAsync(x=>x.Id==id && x.Status=="Paid");
        if(row==null)return NotFound();
        return File(PassengerReceiptPdf.Create(row),"application/pdf",$"UniHop-receipt-P-{id}.pdf");
    }
    [HttpGet("export")]
    public async Task<IActionResult> Export(string? status,string? method,string? q,DateTime? from,DateTime? to)
    {
        if(Uid<=0)return Forbid();
        var rows=Filter(await Load(Uid),StatusFilter(status),MethodFilter(method),SearchFilter(q),from,to);
        static string Escape(string value)
        {
            var trimmed=value.TrimStart();
            if((trimmed.Length>0 && "=+-@".Contains(trimmed[0])) || value.StartsWith('\t') || value.StartsWith('\r') || value.StartsWith('\n'))value="'"+value;
            return "\""+value.Replace("\"","\"\"")+"\"";
        }
        var csv=new StringBuilder("Payment,Booking,Pickup,Destination,Driver,Amount (RM),Method,Status,Recorded (Malaysia time),Confirmed (Malaysia time)\r\n");
        foreach(var x in rows)csv.AppendLine(string.Join(",",new[]{x.PaymentNumber,$"B-{x.BookingId}",PassengerRideCentre.English(x.Pickup),PassengerRideCentre.English(x.Destination),x.Driver,x.Amount.ToString("0.00",CultureInfo.InvariantCulture),x.Method,x.Status,x.LocalDate,x.ConfirmedAt.HasValue?x.ConfirmedLabel:""}.Select(Escape)));
        return File(new UTF8Encoding(true).GetPreamble().Concat(Encoding.UTF8.GetBytes(csv.ToString())).ToArray(),"text/csv; charset=utf-8","UniHop-my-payments.csv");
    }
}
