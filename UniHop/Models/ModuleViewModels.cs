namespace UniHop.Models;
public class SelectChoice(string value, string label)
{
    public string Value { get; set; } = value;
    public string Label { get; set; } = label;
}
public class FieldVm
{
    public string Name { get; set; } = "";
    public string Label { get; set; } = "";
    public string Type { get; set; } = "text";
    public string Value { get; set; } = "";
    public bool Required { get; set; }
    public string Help { get; set; } = "";
    public List<SelectChoice> Options { get; set; } = [];
}
public class RowVm
{
    public int Id { get; set; }
    public bool AllowEdit { get; set; } = true;
    public bool AllowDelete { get; set; } = true;
    public int? RideRequestId { get; set; }
    public bool CanRecordPayment { get; set; }
    public bool CanMarkPaid { get; set; }
    public bool CanComplete { get; set; }
    public bool CanRedeem { get; set; }
    public string ActionHint { get; set; } = "";
    public List<string> Cells { get; set; } = [];
}
public class RedemptionHistoryVm
{
    public string RewardName { get; set; } = "";
    public int PointsSpent { get; set; }
    public DateTime RedeemedAt { get; set; }
}
public class ModuleVm
{
    public string Slug { get; set; } = "";
    public bool UpcomingOnly { get; init; }
    public string Title { get; set; } = "";
    public string Subtitle { get; set; } = "";
    public List<string> Headers { get; set; } = [];
    public List<RowVm> Rows { get; set; } = [];
    public bool CanCreate { get; set; }
    public bool CanManage { get; set; }
    public int AvailablePoints { get; set; }
    public List<RedemptionHistoryVm> RedemptionHistory { get; set; } = [];
}
public class ModuleFormVm
{
    public string Slug { get; set; } = "";
    public string Title { get; set; } = "";
    public int? Id { get; set; }
    public string Error { get; set; } = "";
    public bool Readonly { get; set; }
    public int VehicleOwnerId { get; set; }
    public bool PrimaryApplicationVehicle { get; set; }
    public bool HasInsuranceProof { get; set; }
    public bool HasRoadTaxProof { get; set; }
    public List<FieldVm> Fields { get; set; } = [];
    public BookingRideVm? BookingRide { get; set; }
}

// Summary only: sensitive document files are never exposed to passengers.
public class BookingRideVm
{
    public int RideId { get; set; }
    public string Origin { get; set; } = "";
    public string Destination { get; set; } = "";
    public DateTime Departure { get; set; }
    public decimal FarePerSeat { get; set; }
    public string DriverName { get; set; } = "";
    public string VehicleName { get; set; } = "";
    public string PlateNumber { get; set; } = "";
    public string VehicleColour { get; set; } = "";
    public int SeatsAvailable { get; set; }
    public bool HasApplication { get; set; }
    public bool VerifiedByAdmin { get; set; }
    public bool InsuranceValid { get; set; }
    public bool RoadTaxValid { get; set; }
    public string Status { get; set; } = "";
}
