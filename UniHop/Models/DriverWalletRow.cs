namespace UniHop.Models;

// Read-only local accounting projection. NOT a stored-value balance or proof of settlement.
public sealed class DriverWalletRow
{
    public int PaymentId {get;set;}
    public int BookingId {get;set;}
    public string Method {get;set;}="";
    public decimal Gross {get;set;}
    public decimal Commission {get;set;}
    public decimal DriverShare=>Gross-Commission;
    public System.DateTime RecordedAt {get;set;}
}
