namespace UniHop.Models;
public sealed class PassengerRideCentreRow
{
    public PassengerRideRequest? Request { get; set; }
    public Booking? Booking { get; set; }
    public RideOffer? Ride { get; set; }
    public Vehicle? Vehicle { get; set; }
    public string DriverName { get; set; } = "";
    public PaymentRecord? Payment { get; set; }
    public bool Reviewed { get; set; }
    public bool Arrived { get; set; }
    public double? Rating { get; set; }
    public int RatingCount { get; set; }
    public string Status { get; set; } = "Unavailable";
    public string Category => Status switch { "Pending" or "Requested" => "pending", "Accepted" or "Driver arrived" or "In Progress" => "active", "Awaiting Payment" or "Payment Pending" or "Payment Needs Attention" => "payment", "Completed" => "completed", "Cancelled" => "cancelled", "Expired" => "expired", _ => "other" };
    public bool Active => Booking?.Status is "Confirmed" or "Boarded";
    public bool Paid => Payment?.Status == "Paid";
    public string Origin => !string.IsNullOrWhiteSpace(Booking?.PickupPoint) ? Booking!.PickupPoint : Ride?.Origin ?? Request?.Origin ?? "Unavailable";
    public string Destination => Ride?.Destination ?? Request?.Destination ?? "Unavailable";
    public DateTime Departure => Ride?.Departure ?? Request?.Departure ?? default;
    public DateTime Created => Request?.CreatedAt ?? Booking?.BookedAt ?? default;
    public decimal Fare => Booking?.TotalFare ?? Request?.TotalFare ?? 0;
    public int Seats => Booking?.Seats ?? Request?.Seats ?? 1;
    public string RideType => Request?.IsImmediate == true ? "now" : "scheduled";
    public bool CanRepeat => Category is "completed" or "cancelled" or "expired";
    public static string ResolveStatus(string? requestStatus, string? bookingStatus, bool paid, bool paymentPending, bool arrived, bool expired) => bookingStatus switch
    {
        "Cancelled" => "Cancelled", "Completed" => paid ? "Completed" : paymentPending ? "Payment Pending" : "Awaiting Payment",
        "Boarded" => "In Progress", "Confirmed" => arrived ? "Driver arrived" : "Accepted", "Requested" => "Requested",
        null => requestStatus == "Cancelled" ? "Cancelled" : requestStatus == "Open" ? (expired ? "Expired" : "Pending") : "Unavailable",
        _ => "Unavailable"
    };
}
public sealed class PassengerRideCentreVm
{
    public bool Bookings { get; set; }
    public int CompletedTrips {get;set;}
    public long CompletedDistanceMetres {get;set;}
    public List<PassengerRideCentreRow> Rows { get; set; } = new();
    public Dictionary<string,int> Counts { get; set; } = new();
    public string Tab { get; set; } = "all";
    public string Search { get; set; } = "";
    public string Type { get; set; } = "all";
    public string Sort { get; set; } = "new";
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
    public int Page { get; set; }
    public int PageCount { get; set; }
    public int MatchingCount { get; set; }
    public string Url => Bookings ? "/m/bookings" : "/ride-requests";
}
