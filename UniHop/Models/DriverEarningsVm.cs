namespace UniHop.Models;

public class DriverEarningsRowVm
{
    public int PaymentId { get; set; }
    public int BookingId { get; set; }
    public int RideId { get; set; }
    public string Route { get; set; } = "";
    // Gross fare and its contractual 10% / 90% split.
    public decimal GrossFare { get; set; }
    public decimal PlatformCommission { get; set; }
    public decimal Amount { get; set; }
    public DateTime RecordedAt { get; set; }
}

public class DriverEarningsVm
{
    public int Year { get; set; }
    public int Month { get; set; }
    public decimal TotalEarnings { get; set; }
    public decimal MonthlyEarnings { get; set; }
    public int CompletedPaidBookings { get; set; }
    public List<DriverEarningsRowVm> Rows { get; set; } = new();
}
