namespace UniHop.Models;
public sealed class RatingRideVm
{
    public int BookingId { get; set; }
    public int DriverId { get; set; }
    public string DriverName { get; set; } = "";
    public string Vehicle { get; set; } = "";
    public string Origin { get; set; } = "";
    public string Destination { get; set; } = "";
    public DateTime Departure { get; set; }
    public TripReview? Review { get; set; }
}
public sealed class RatingEntryVm
{
    public TripReview Review { get; set; } = new();
    public string DriverName { get; set; } = "";
    public int DriverId { get; set; }
}
public sealed class RatingDashboardVm
{
    public string Heading { get; set; } = "";
    public string Mode { get; set; } = "";
    public List<RatingEntryVm> Reviews { get; set; } = new();
    public List<RatingRideVm> Rides { get; set; } = new();
    public int Completed { get; set; }
    public int Stars { get; set; }
    public int BookingId { get; set; }
}
public static class RatingTags
{
    public static readonly string[] Positive = ["Safe driving", "Friendly driver", "Clean vehicle", "On time", "Comfortable ride", "Good communication"];
    public static readonly string[] Improvement = ["Unsafe driving", "Late arrival", "Poor communication", "Unclean vehicle", "Uncomfortable ride", "Wrong pickup point"];
    public static string[] Read(string? tags) => (tags ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries);
}
