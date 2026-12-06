namespace UniHop.Models;

public sealed class TripNavigationVm
{
    public int BookingId { get; init; }
    public string Status { get; init; } = "";
    public string Pickup { get; init; } = "";
    public string Destination { get; init; } = "";
    public bool RetryPlaceNames { get; set; }
    public string PickupLabel { get; set; } = "";
    public string DestinationLabel { get; set; } = "";
    public bool IsDriver { get; init; }
    public string? SavedPickupPin { get; set; }
    public string? SavedDestinationPin { get; set; }
    public double[]? PickupPoint { get; set; }
    public double[]? DestinationPoint { get; set; }
    public string Stage => IsDriver && Status == "Confirmed" ? "pickup"
        : IsDriver && Status == "Boarded" ? "destination" : "overview";
}
