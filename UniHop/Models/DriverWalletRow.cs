namespace UniHop.Models;

// Read-only local accounting projection. NOT a stored-value balance or proof of settlement.
public sealed class DriverWalletRow
{
    public int PaymentId {get;set;}
    public int BookingId {get;set;}
    public string Method {get;set;}="";
    public string Channel => Method.Trim() switch
    {
        var method when method.Equals("Cash", StringComparison.OrdinalIgnoreCase) => "cash",
        var method when method.Equals("UniHop QR", StringComparison.OrdinalIgnoreCase) => "qr",
        var method when method.Equals("DuitNow QR", StringComparison.OrdinalIgnoreCase) => "directqr",
        _ => "other"
    };
    public decimal Gross {get;set;}
    public decimal Commission {get;set;}
    public decimal DriverShare=>Gross-Commission;
    public System.DateTime RecordedAt {get;set;}
}
