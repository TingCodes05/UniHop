namespace UniHop.Models;

public sealed class WalletWithdrawal
{
    public long Id { get; set; }
    public int DriverId { get; set; }
    public string DriverName { get; set; } = "";
    public long AmountCents { get; set; }
    public decimal Amount => AmountCents / 100m;
    public string Status { get; set; } = "Pending";
    public string BankName { get; set; } = "";
    public string AccountName { get; set; } = "";
    public string AccountNumber { get; set; } = "";
    public string AccountLast4 { get; set; } = "";
    public DateTime RequestedAt { get; set; }
    public DateTime? ProcessedAt { get; set; }
    public string Note { get; set; } = "";
}
