namespace UniHop.Models;
public sealed class OutstandingFareVm
{
    public int BookingId { get; set; }
    public string Passenger { get; set; } = "";
    public string Driver { get; set; } = "";
    public string Pickup { get; set; } = "";
    public string Destination { get; set; } = "";
    public int? DistanceMetres { get; set; }
    public int? ActualMinutes => BoardedUtc.HasValue && CompletedUtc.HasValue && CompletedUtc.Value >= BoardedUtc.Value ? (int)Math.Ceiling((CompletedUtc.Value-BoardedUtc.Value).TotalMinutes) : null;
    public DateTime? BoardedUtc { get; set; }
    public decimal Fare { get; set; }
    public DateTime? CompletedUtc { get; set; }
    public int? PaymentId { get; set; }
    public string Status { get; set; } = "Unpaid";
    public string ActionUrl => PaymentId.HasValue ? $"/my-payments/details/{PaymentId.Value}" : $"/TripPayment/Checkout/{BookingId}";
}
