using System.ComponentModel.DataAnnotations;

namespace UniHop.Models;

public class AppUser
{
    public int Id { get; set; }
    [Required, StringLength(100)] public string FullName { get; set; } = "";
    [Required, EmailAddress, StringLength(140)] public string Email { get; set; } = "";
    [StringLength(30)] public string StudentId { get; set; } = "";
    [Phone, StringLength(30)] public string Phone { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    [Required] public string Role { get; set; } = "Passenger";
    [Required] public string Status { get; set; } = "Active";
    public string ReferralCode { get; set; } = "";
    public int Points { get; set; }
    public DateTime JoinedAt { get; set; } = DateTime.UtcNow;
    public DateTime? LastActivityAt { get; set; }
    public bool AcceptingRideRequests { get; set; } = true;
    public int? DefaultVehicleId { get; set; }
    public string? FavouritePlacesJson { get; set; }
    public string EmergencyContactName { get; set; } = "";
    public string EmergencyContactPhone { get; set; } = "";
}
// Uploaded campus ID images are stored outside wwwroot. Only the generated file key is in the database.
public class StudentIdDocument
{
    public int Id { get; set; }
    public int UserId { get; set; }
    [Required, StringLength(42)] public string StorageKey { get; set; } = "";
    [Required, StringLength(30)] public string ContentType { get; set; } = "";
    public DateTime UploadedAt { get; set; } = DateTime.UtcNow;
}

// A Driver's verification is distinct from the role/account status and retains the submitted vehicle identity.
public class DriverApplication
{
    public int Id { get; set; }
    public int DriverId { get; set; }
    public int VehicleId { get; set; }
    [Required, StringLength(35)] public string LicenceNumber { get; set; } = "";
    public DateTime LicenceExpiry { get; set; }
    public DateTime SubmittedAt { get; set; } = DateTime.UtcNow;
    public string? ReviewJson { get; set; }
    public string? RejectedKind { get; set; }
    public string? RejectionReason { get; set; }
    public string? RenewalKind { get; set; }
    public string? RenewalStorageKey { get; set; }
    public string? RenewalMime { get; set; }
    public DateTime? RenewalExpiry { get; set; }
}

// Private files: car photo, driver's licence, insurance proof and road tax proof.
public class DriverDocument
{
    public int Id { get; set; }
    public int DriverId { get; set; }
    [Required, StringLength(35)] public string Kind { get; set; } = "";
    [Required, StringLength(42)] public string StorageKey { get; set; } = "";
    [Required, StringLength(30)] public string ContentType { get; set; } = "";
    public DateTime UploadedAt { get; set; } = DateTime.UtcNow;
}

public class Vehicle
{
    public int Id { get; set; }
    public int OwnerId { get; set; } 
    [Required, StringLength(16)] public string PlateNumber { get; set; } = "";
    [Required, StringLength(60)] public string Make { get; set; } = "";
    [Required, StringLength(70)] public string Model { get; set; } = "";
    [StringLength(35)] public string Colour { get; set; } = "";
    [Range(1,10)] public int PassengerCapacity { get; set; } = 3;
    public DateTime InsuranceExpiry { get; set; } = DateTime.Today.AddYears(1);
    public DateTime RoadTaxExpiry { get; set; } = DateTime.Today.AddYears(1);
    [StringLength(20)] public string? VerificationStatus { get; set; }
    public bool IsDisabled { get; set; }
    [StringLength(180)] public string? VerificationReason { get; set; }
    [StringLength(20)] public string? PendingRenewalKind { get; set; }
    public DateTime? PendingRenewalExpiry { get; set; }
    [StringLength(42)] public string? PendingRenewalKey { get; set; }
    [StringLength(30)] public string? PendingRenewalMime { get; set; }
}
public class RideOffer
{
    public int Id { get; set; }
    public int DriverId { get; set; }
    public int VehicleId { get; set; }
    [Required, StringLength(110)] public string Origin { get; set; } = "";
    [Required, StringLength(110)] public string Destination { get; set; } = "";
    public DateTime Departure { get; set; } = DateTime.Now.AddDays(1);
    [Range(1,10)] public int SeatsOffered { get; set; } = 3;
    [Range(0.01,10000)] public decimal EstimatedTripCost { get; set; } = 18m;
    public string Status { get; set; } = "Scheduled";
    [StringLength(350)] public string Notes { get; set; } = "";
    public decimal FarePerSeat => SeatsOffered > 0 ? Math.Round(EstimatedTripCost / SeatsOffered, 2) : 0;
}
public class Booking
{
    public int Id { get; set; }
    public int RideOfferId { get; set; }
    public int PassengerId { get; set; }
    [Range(1,10)] public int Seats { get; set; } = 1;
    [StringLength(110)] public string PickupPoint { get; set; } = "";
    public string Status { get; set; } = "Confirmed";
    public DateTime BookedAt { get; set; } = DateTime.UtcNow;
    public DateTime? BoardedUtc { get; set; }
    public DateTime? CompletedUtc { get; set; }
    public decimal TotalFare { get; set; }
}
public class PaymentRecord
{
    public int Id { get; set; }
    public int BookingId { get; set; }
    public decimal Amount { get; set; }
    [Required] public string Method { get; set; } = "Cash";
    [StringLength(80)] public string Reference { get; set; } = "";
    public string Status { get; set; } = "Pending";
    public DateTime RecordedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ConfirmedAt { get; set; }
    [StringLength(200)] public string? CorrectionNote { get; set; }
}
public class TripReview
{
    public int Id { get; set; }
    public int BookingId { get; set; }
    public int ReviewerId { get; set; }
    [Range(1,5)] public int Rating { get; set; } = 5;
    [StringLength(500)] public string Comment { get; set; } = "";
    [StringLength(300)] public string? Tags { get; set; }
    public bool IsHidden { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
public class Reward
{
    public int? OutletId { get; set; }
    [Range(1,1000)] public int? VoucherValue { get; set; }
    [StringLength(40)] public string? ImageKey { get; set; }
    public int Id { get; set; }
    [Required, StringLength(90)] public string Title { get; set; } = "";
    [StringLength(300)] public string Description { get; set; } = "";
    [Range(1,100000)] public int PointsRequired { get; set; } = 100;
    [Range(0,10000)] public int Quantity { get; set; } = 10;
    public DateTime ValidUntil { get; set; } = DateTime.Today.AddMonths(6);
    public bool Active { get; set; } = true;
}
public class RewardRedemption
{
    [StringLength(36)] public string? RequestKey { get; set; }
    [StringLength(40)] public string? Code { get; set; }
    [StringLength(90)] public string? RewardTitle { get; set; }
    [StringLength(90)] public string? OutletName { get; set; }
    public int? VoucherValue { get; set; }
    public DateTime? ValidUntil { get; set; }
    public DateTime? UsedAt { get; set; }
    public int? UsedById { get; set; }
    public int Id { get; set; }
    public int UserId { get; set; }
    public int RewardId { get; set; }
    public int PointsSpent { get; set; }
    public DateTime RedeemedAt { get; set; } = DateTime.UtcNow;
}
public class LostFoundReport
{
    public int Id { get; set; }
    public int ReporterId { get; set; }
    [Required] public string Type { get; set; } = "Lost";
    [Required, StringLength(100)] public string ItemName { get; set; } = "";
    [Required] public string Category { get; set; } = "Other";
    [StringLength(600)] public string Description { get; set; } = "";
    [Required, StringLength(140)] public string Location { get; set; } = "";
    public DateTime IncidentDate { get; set; } = DateTime.Today;
    public string Status { get; set; } = "Open";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public string? ImageKey { get; set; }
    public DateTime? ExpiresAt { get; set; }
    public DateTime? ClosedAt { get; set; }
}
public class SafetyReport
{
    public int Id { get; set; }
    public int ReporterId { get; set; }
    public int RideOfferId { get; set; }
    public string Concern { get; set; } = "";
    public string Status { get; set; } = "Open";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
public class SosDemoRecord
{
    public int Id { get; set; }
    public int ReporterId { get; set; }
    public int BookingId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public string Status { get; set; } = "Demo only - no emergency services contacted";
}
public class Referral
{
    public int Id { get; set; }
    public int ReferrerId { get; set; }
    public int NewUserId { get; set; }
    public string Status { get; set; } = "Pending";
    public int RewardPoints { get; set; } = 50;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
public class PointsEntry
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public int? BookingId { get; set; }
    public int Delta { get; set; }
    public string Reason { get; set; } = "";
    public DateTime RecordedAt { get; set; } = DateTime.UtcNow;

    public DateTime? ExpiresAt { get; set; }
    public int RemainingPoints { get; set; }

}
public class LostFoundClaim
{
    public int Id { get; set; }
    public int ReportId { get; set; }
    public int ClaimantId { get; set; }

    [Required, StringLength(1000)]
    public string ClaimDetails { get; set; } = "";

    [StringLength(1000)]
    public string? ProofDetails { get; set; }

    // Optional private proof photo. The actual file is stored outside wwwroot.
    [StringLength(42)]
    public string? ProofImageKey { get; set; }

    public string Status { get; set; } = "Pending";
    public int? ReviewedById { get; set; }

    [StringLength(600)]
    public string? ReviewNote { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ReviewedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}

public class LostFoundRecovery
{
    public int Id { get; set; }
    public int ReportId { get; set; }
    public int FinderId { get; set; }
    public int OwnerId { get; set; }
    public string ProofImageKey { get; set; } = "";
    public string Status { get; set; } = "Pending";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? FinderConfirmedAt { get; set; }
    public DateTime? OwnerConfirmedAt { get; set; }
}
public class LostFoundHandover
{
    public int Id { get; set; }
    public int ReportId { get; set; }
    public int ClaimId { get; set; }
    public DateTime ScheduledAt { get; set; }
    [Required, StringLength(200)]
    public string Location { get; set; } = "";
    [StringLength(600)]
    public string? Notes { get; set; }
    public string Status { get; set; } = "Scheduled";
    public DateTime? ReporterConfirmedAt { get; set; }
    public DateTime? ClaimantConfirmedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? UpdatedAt { get; set; }
}
public class LostFoundActivity
{
    public int Id { get; set; }
    public int ReportId { get; set; }
    public int? ClaimId { get; set; }
    public int ActorId { get; set; }
    [Required, StringLength(100)]
    public string Action { get; set; } = "";
    [StringLength(1000)]
    public string? Details { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

// Passenger-initiated requests. Drivers pick suitable requests; accepted requests
// create an ordinary RideOffer and Booking so existing payments/SOS/rewards still work.
public class PassengerRideRequest
{
    public int Id { get; set; }
    public int PassengerId { get; set; }
    [Required, StringLength(110)] public string Origin { get; set; } = "";
    [Required, StringLength(110)] public string Destination { get; set; } = "";
    [StringLength(52)] public string? OriginPin { get; set; }
    [StringLength(52)] public string? DestinationPin { get; set; }
    [StringLength(200)] public string? PickupNotes { get; set; }
    [StringLength(200)] public string? CancellationReason { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public DateTime? CancelledAt { get; set; }
    public DateTime Departure { get; set; }
    [Range(1,7)] public int Seats { get; set; } = 1;
    public decimal TotalFare { get; set; }
    // Server-quoted road distance, in metres (rounded by the quote to 10 m). Null for older requests.
    public int? DistanceMetres { get; set; }
    // Route service estimate in seconds; null for historical requests.
    public int? EstimatedDurationSeconds { get; set; }
    public bool IsImmediate { get; set; }
    public string Status { get; set; } = "Open";
    public int? AcceptedDriverId { get; set; }
    public int? BookingId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
public class OfferLetterDocument
{
    public int Id { get; set; }
    public int UserId { get; set; }
    [Required, StringLength(42)] public string StorageKey { get; set; } = "";
    [Required, StringLength(40)] public string ContentType { get; set; } = "";
    public DateTime UploadedAt { get; set; } = DateTime.UtcNow;
}
