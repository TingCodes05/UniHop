namespace UniHop.Models;

public sealed class PhaseOneDashboardVm
{
    public string Name { get; set; } = "";
    public bool IsDriver { get; set; }
    public bool Online { get; set; }
    public int? DefaultVehicleId { get; set; }
    public int Points { get; set; }
    public int UpcomingCount { get; set; }
    public int CompletedCount { get; set; }
    public int OpenCount { get; set; }
    public int Alerts { get; set; }
    public decimal TodayEarnings { get; set; }
    public decimal? WalletBalance { get; set; }
    public List<Vehicle> Vehicles { get; set; } = new();
    public List<PhaseOneRequestVm> Requests { get; set; } = new();
    public List<PassengerRideRequest> Recent { get; set; } = new();
    public PhaseOneTripVm? Next { get; set; }
}
public sealed class PhaseOneRequestVm
{
    public PassengerRideRequest Request { get; set; } = new();
    public string PassengerName { get; set; } = "Passenger";
}
public sealed class PhaseOneTripVm
{
    public Booking Booking { get; set; } = new();
    public RideOffer Ride { get; set; } = new();
    public AppUser Peer { get; set; } = new();
    public Vehicle Vehicle { get; set; } = new();
    public PassengerRideRequest? Request { get; set; }
}
