using System.Globalization;
namespace UniHop.Models;

public sealed class PassengerPaymentRow
{
    public int Id { get; init; }
    public int BookingId { get; init; }
    public string Passenger { get; init; } = "";
    public string Driver { get; init; } = "";
    public string Vehicle { get; init; } = "";
    public string Plate { get; init; } = "";
    public string Pickup { get; init; } = "";
    public string Destination { get; init; } = "";
    public string BookingStatus { get; init; } = "";
    public string Method { get; init; } = "";
    public string Status { get; init; } = "";
    public decimal Amount { get; init; }
    public DateTime RecordedAt { get; init; }
    public bool HasProof { get; init; }
    public DateTime? ConfirmedAt {get;init;}
    public string? CorrectionNote {get;init;}
    public int Seats {get;init;}=1;
    public DateTime EffectiveDate=>ConfirmedAt??RecordedAt;
    public string ConfirmedLabel=>ConfirmedAt.HasValue?FinancePeriod.Local(ConfirmedAt.Value).ToString("dd MMM yyyy · hh:mm tt",CultureInfo.InvariantCulture):"Not available for legacy payments";
    public bool Paid => Status == "Paid";
    public string PaymentNumber => Id > 0 ? $"P-{Id}" : "Not submitted";
    public string LocalDate => FinancePeriod.Local(RecordedAt).ToString("dd MMM yyyy · hh:mm tt", CultureInfo.InvariantCulture);
}
public sealed record PassengerSpendingPoint(string Label, decimal Amount);
public sealed class PassengerPaymentHistoryVm
{
    public List<PassengerPaymentRow> Rows { get; init; } = new();
    public decimal TotalPaid { get; init; }
    public decimal Cash { get; init; }
    public decimal Qr { get; init; }
    public decimal Other { get; init; }
    public int PaidCount { get; init; }
    public int PendingCount { get; init; }
    public int UnpaidCount { get; init; }
    public int VoidCount { get; init; }
    public int RejectedCount {get;init;}
    public int DisputedCount {get;init;}
    public int TotalCount { get; init; }
    public string Status { get; init; } = "All";
    public string Method { get; init; } = "All";
    public string Search { get; init; } = "";
    public string Period { get; init; } = "week";
    public DateTime? From { get; init; }
    public DateTime? To { get; init; }
    public List<PassengerSpendingPoint> Trend { get; init; } = new();
    public decimal PeriodTotal => Trend.Sum(x => x.Amount);
    public int Page { get; init; }
    public int PageCount { get; init; }
    public int MatchingCount { get; init; }
}
