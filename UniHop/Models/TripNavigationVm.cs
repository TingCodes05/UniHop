namespace UniHop.Models;

public sealed class TripNavigationVm
{
    public int BookingId { get; init; }
    public string Status { get; init; } = "";
    public string Pickup { get; init; } = "";
    public string Destination { get; init; } = "";
    public int? RideRequestId { get; set; }
    public bool AutoLaunch { get; set; }
    public bool HasWazePin { get; set; }
    public string WazeUrl { get; set; } = "";
    public bool IsDriver { get; init; }
    public string? SavedPickupPin { get; set; }
    public string? SavedDestinationPin { get; set; }
    public string Stage => IsDriver && Status == "Confirmed" ? "pickup"
        : IsDriver && Status == "Boarded" ? "destination" : "overview";
}
