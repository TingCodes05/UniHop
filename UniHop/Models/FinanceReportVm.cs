namespace UniHop.Models;

public sealed record FinancePeriod(string Key, DateTime Start, DateTime End)
{
    // Payment timestamps are stored in UTC. Display and filter using Malaysia time.
    public static DateTime Local(DateTime utc) => DateTime.SpecifyKind(utc, DateTimeKind.Utc).AddHours(8);
    public static DateTime Today => Local(DateTime.UtcNow).Date;
    public static FinancePeriod Resolve(string? period, DateTime? start, DateTime? end, int? year = null, int? month = null)
    {
        var today = Today;
        if (period == "year") { var y=year is >= 2020 and <= 2100 ? year.Value : today.Year; return new("year",new DateTime(y,1,1),new DateTime(y,12,31)); }
        if (period == "lastweek") { var monday=today.AddDays(-(((int)today.DayOfWeek+6)%7));return new("lastweek",monday.AddDays(-7),monday.AddDays(-1)); }
        if (period == "today") return new("today", today, today);
        if (period == "week") return new("week", today.AddDays(-(((int)today.DayOfWeek + 6) % 7)), today);
        if (period == "custom" && start.HasValue && end.HasValue && start.Value.Year >= 2020 && end.Value.Year <= 2100 && end.Value.Date >= start.Value.Date && (end.Value.Date - start.Value.Date).TotalDays <= 366)
            return new("custom", start.Value.Date, end.Value.Date);
        var first = new DateTime(year is >= 2020 and <= 2100 ? year.Value : today.Year, month is >= 1 and <= 12 ? month.Value : today.Month, 1);
        return new("month", first, first.AddMonths(1).AddDays(-1));
    }
    public bool Includes(DateTime utc) { var date = Local(utc).Date; return date >= Start && date <= End; }
}
public sealed record FinanceRow(int PaymentId, int BookingId, int RideId, string Driver, string Route, string Method, decimal Gross, decimal Commission, DateTime RecordedAt)
{
    public decimal Net => Gross - Commission;
    public string Channel => Method == "Cash" ? "cash" : Method == "UniHop QR" ? "qr" : "other";
}
public sealed class FinanceReportVm
{
    public required FinancePeriod Period { get; init; }
    public string Method { get; init; } = "all";
    public bool IsAdmin { get; init; }
    public List<FinanceRow> Rows { get; init; } = new();
    public decimal LifetimeNet { get; init; }
    public decimal Gross => Rows.Sum(r => r.Gross);
    public decimal Commission => Rows.Sum(r => r.Commission);
    public decimal Net => Rows.Sum(r => r.Net);
    public decimal Average => Rows.Count == 0 ? 0 : Net / Rows.Count;
    public List<FinanceChartPoint> Trend => FinanceChartPoint.Build(Period, Rows.Select(r => (r.RecordedAt, r.Channel, IsAdmin ? r.Commission : r.Net)));
}
public sealed record FinanceChartPoint(string Label, decimal Cash, decimal Qr, decimal Other)
{
    public decimal Total => Cash + Qr + Other;
    public static List<FinanceChartPoint> Build(FinancePeriod period, IEnumerable<(DateTime At, string Channel, decimal Amount)> entries)
    {
        var data = entries.ToList();
        int days = (period.End - period.Start).Days + 1;
        int step = days <= 31 ? 1 : (int)Math.Ceiling(days / 12m);
        var output = new List<FinanceChartPoint>();
        for (var day = period.Start; day <= period.End; day = day.AddDays(step))
        {
            var finish = day.AddDays(step - 1) > period.End ? period.End : day.AddDays(step - 1);
            var group = data.Where(r => FinancePeriod.Local(r.At).Date >= day && FinancePeriod.Local(r.At).Date <= finish).ToList();
            output.Add(new(step == 1 ? day.ToString("dd MMM") : day.ToString("dd MMM") + "–" + finish.ToString("dd MMM"), group.Where(r=>r.Channel=="cash").Sum(r=>r.Amount), group.Where(r=>r.Channel=="qr").Sum(r=>r.Amount), group.Where(r=>r.Channel!="cash"&&r.Channel!="qr").Sum(r=>r.Amount)));
        }
        return output;
    }
}
