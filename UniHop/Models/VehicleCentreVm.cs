namespace UniHop.Models;
public sealed class VehicleCentreVm
{
    public List<VehicleCentreRow> Rows {get;set;}=[];
    public int Total {get;set;}
    public int Active {get;set;}
    public int Valid {get;set;}
    public int Expiring {get;set;}
    public int Pending {get;set;}
    public string Search {get;set;}="";
    public string Filter {get;set;}="All";
}
public sealed class VehicleCentreRow
{
    public Vehicle Vehicle {get;set;}=new();
    public string Owner {get;set;}="";
    public bool Primary {get;set;}
    public bool Default {get;set;}
    public bool Eligible {get;set;}
    public DateTime? LicenceExpiry {get;set;}
    public string Status {get;set;}="Unverified";
    public HashSet<string> Documents {get;set;}=[];
    public string Version {get;set;}="";
    public List<AdminActivity> History {get;set;}=[];
}
public sealed class VehicleEditVm
{
    public int Id {get;set;}
    public string PlateNumber {get;set;}="";
    public string Make {get;set;}="";
    public string Model {get;set;}="";
    public string Colour {get;set;}="";
    public int PassengerCapacity {get;set;}=4;
    public DateTime InsuranceExpiry {get;set;}=FinancePeriod.Today.AddYears(1);
    public DateTime RoadTaxExpiry {get;set;}=FinancePeriod.Today.AddYears(1);
    public bool Primary {get;set;}
    public bool Resubmit {get;set;}
    public string Status {get;set;}="";
}
