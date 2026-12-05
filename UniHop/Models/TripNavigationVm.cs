namespace UniHop.Models;

public sealed class TripNavigationVm
{
    public int BookingId { get; init; }
    public string Status { get; init; } = "";
    public string Pickup { get; init; } = "";
    public string Destination { get; init; } = "";
    public bool IsDriver { get; init; }
    public double[]? PickupPoint { get; set; }
    public double[]? DestinationPoint { get; set; }
    public string Stage => IsDriver && Status == "Confirmed" ? "pickup"
        : IsDriver && Status == "Boarded" ? "destination" : "overview";
}
