namespace UniHop.Models;

public sealed class DriverPaymentConfirmationVm
{
    public List<DriverPaymentConfirmationRow> Rows { get; init; } = new();
    public string Tab { get; init; } = "pending";
    public string Search { get; init; } = "";
    public string Method { get; init; } = "All";
    public int Page { get; init; }
    public int PageCount { get; init; }
    public int MatchingCount { get; init; }
    public int PendingCount { get; init; }
    public int ReadyCount { get; init; }
    public int HistoryCount { get; init; }
    public decimal PendingAmount { get; init; }
    public decimal PaidCash { get; init; }
    public decimal PaidQrShare { get; init; }
}

public sealed class DriverPaymentConfirmationRow
{
    public int Id { get; init; }
    public int BookingId { get; init; }
    public int PassengerId { get; init; }
    public string Passenger { get; init; } = "";
    public string Pickup { get; init; } = "";
    public string Destination { get; init; } = "";
    public string BookingStatus { get; init; } = "";
    public decimal Fare { get; init; }
    public decimal Amount { get; init; }
    public string Method { get; init; } = "";
    public string Status { get; init; } = "";
    public bool HasReference { get; init; }
    public bool OtherPaid { get; init; }
    public DateTime RecordedAt { get; init; }
    public DateTime? ConfirmedAt {get;init;}
    public string? CorrectionNote {get;init;}
    public bool IsTransfer => Method is "UniHop QR" or "Bank Transfer" or "DuitNow QR";
    public string? HoldReason => Status != "Pending" ? "This payment is no longer pending."
        : BookingStatus is not ("Boarded" or "Completed") ? "The passenger must be marked as boarded first."
        : Amount <= 0 || Amount != Fare ? "Payment amount does not match the booking fare."
        : OtherPaid ? "Another payment has already been confirmed for this booking."
        : Method != "Cash" && !IsTransfer ? "This payment method is not supported for driver confirmation."
        : IsTransfer && !HasReference ? "A payment receipt is required."
        : null;
    public bool CanConfirm => HoldReason == null;
}
