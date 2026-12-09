using Microsoft.EntityFrameworkCore;
using UniHop.Models;
namespace UniHop.Data;

public class UniHopDb(DbContextOptions<UniHopDb> options) : DbContext(options)
{
    public DbSet<AdminActivity> AdminActivities => Set<AdminActivity>();
    public DbSet<RideAlert> RideAlerts => Set<RideAlert>();
    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<PassengerRideRequest> PassengerRideRequests => Set<PassengerRideRequest>();
    public DbSet<OfferLetterDocument> OfferLetterDocuments => Set<OfferLetterDocument>();
    public DbSet<PasswordRecovery> PasswordRecoveries => Set<PasswordRecovery>();
    public DbSet<StudentIdDocument> StudentIdDocuments => Set<StudentIdDocument>();
    public DbSet<Vehicle> Vehicles => Set<Vehicle>();
    public DbSet<DriverApplication> DriverApplications => Set<DriverApplication>();
    public DbSet<DriverDocument> DriverDocuments => Set<DriverDocument>();
    public DbSet<RideOffer> RideOffers => Set<RideOffer>();
    public DbSet<Booking> Bookings => Set<Booking>();
    public DbSet<PaymentRecord> Payments => Set<PaymentRecord>();
    public DbSet<SavedEarningsReport> SavedEarningsReports => Set<SavedEarningsReport>();
    public DbSet<RideRequestActivity> RideRequestActivities => Set<RideRequestActivity>();
    public DbSet<TripReview> Reviews => Set<TripReview>();
    public DbSet<RewardOutlet> RewardOutlets => Set<RewardOutlet>();
    public DbSet<Reward> Rewards => Set<Reward>();
    public DbSet<RewardRedemption> Redemptions => Set<RewardRedemption>();
    public DbSet<LostFoundReport> LostFound => Set<LostFoundReport>();
    public DbSet<SafetyReport> SafetyReports => Set<SafetyReport>();
    public DbSet<SosDemoRecord> SosRecords => Set<SosDemoRecord>();
    public DbSet<Referral> Referrals => Set<Referral>();
    public DbSet<PointsEntry> PointsLedger => Set<PointsEntry>();
    public DbSet<LostFoundClaim> LostFoundClaims => Set<LostFoundClaim>();
    public DbSet<LostFoundRecovery> LostFoundRecoveries => Set<LostFoundRecovery>();
    public DbSet<LostFoundHandover> LostFoundHandovers => Set<LostFoundHandover>();
    public DbSet<LostFoundActivity> LostFoundActivities => Set<LostFoundActivity>();
    public IQueryable<Booking> UpcomingDriverBookings(int driverId, DateTime now) =>
        from booking in Bookings.AsNoTracking()
        join ride in RideOffers on booking.RideOfferId equals ride.Id
        where ride.DriverId == driverId && ride.Status == "Scheduled" &&
            (booking.Status == "Boarded" || (booking.Status == "Confirmed" && (ride.Departure >= now || PassengerRideRequests.Any(q=>q.BookingId==booking.Id && q.IsImmediate && q.Status=="Accepted"))))
        orderby ride.Departure, booking.Id
        select booking;

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<AppUser>().HasIndex(x=>x.Email).IsUnique();
        b.Entity<PassengerRideRequest>().HasIndex(x=>new {x.Status,x.Departure});
        b.Entity<PassengerRideRequest>().HasOne<AppUser>().WithMany().HasForeignKey(x=>x.PassengerId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<OfferLetterDocument>().HasIndex(x=>x.UserId).IsUnique();
        b.Entity<OfferLetterDocument>().HasOne<AppUser>().WithMany().HasForeignKey(x=>x.UserId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<AppUser>().HasIndex(x=>x.ReferralCode).IsUnique();
        b.Entity<StudentIdDocument>().HasIndex(x=>x.UserId).IsUnique();
        b.Entity<StudentIdDocument>().HasOne<AppUser>().WithMany().HasForeignKey(x=>x.UserId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<RideAlert>().HasIndex(a => new { a.RecipientId, a.ReadUtc, a.Id });
        b.Entity<Vehicle>().HasIndex(x=>x.PlateNumber).IsUnique();
        b.Entity<DriverApplication>().HasIndex(x=>x.DriverId).IsUnique();
        b.Entity<DriverApplication>().HasOne<AppUser>().WithMany().HasForeignKey(x=>x.DriverId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<DriverApplication>().HasOne<Vehicle>().WithMany().HasForeignKey(x=>x.VehicleId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<DriverDocument>().HasIndex(x=>new {x.DriverId,x.Kind}).IsUnique();
        b.Entity<DriverDocument>().HasOne<AppUser>().WithMany().HasForeignKey(x=>x.DriverId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Referral>().HasIndex(x=>x.NewUserId).IsUnique();
        b.Entity<TripReview>().HasIndex(x=>new {x.BookingId,x.ReviewerId}).IsUnique();
        b.Entity<RideOffer>().Ignore(x=>x.FarePerSeat);
        b.Entity<Vehicle>().HasOne<AppUser>().WithMany().HasForeignKey(x=>x.OwnerId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<RideOffer>().HasOne<AppUser>().WithMany().HasForeignKey(x=>x.DriverId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<RideOffer>().HasOne<Vehicle>().WithMany().HasForeignKey(x=>x.VehicleId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Booking>().HasOne<AppUser>().WithMany().HasForeignKey(x=>x.PassengerId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Booking>().HasOne<RideOffer>().WithMany().HasForeignKey(x=>x.RideOfferId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<SavedEarningsReport>().HasOne<AppUser>().WithMany().HasForeignKey(x=>x.DriverId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<RideRequestActivity>().HasIndex(x=>new {x.PassengerId,x.RequestId});
        b.Entity<RideRequestActivity>().HasOne<AppUser>().WithMany().HasForeignKey(x=>x.PassengerId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<PaymentRecord>().HasOne<Booking>().WithMany().HasForeignKey(x=>x.BookingId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<TripReview>().HasOne<Booking>().WithMany().HasForeignKey(x=>x.BookingId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<TripReview>().HasOne<AppUser>().WithMany().HasForeignKey(x=>x.ReviewerId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<LostFoundReport>().HasOne<AppUser>().WithMany().HasForeignKey(x=>x.ReporterId).OnDelete(DeleteBehavior.Restrict);
        // Lost & Found Claim relationships
        b.Entity<LostFoundClaim>().HasOne<LostFoundReport>().WithMany().HasForeignKey(x => x.ReportId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<LostFoundClaim>().HasOne<AppUser>().WithMany().HasForeignKey(x => x.ClaimantId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<LostFoundClaim>().HasOne<AppUser>().WithMany().HasForeignKey(x => x.ReviewedById).OnDelete(DeleteBehavior.Restrict);
        b.Entity<LostFoundClaim>().HasIndex(x => new { x.ReportId, x.Status });
        b.Entity<LostFoundClaim>().HasIndex(x => new { x.ClaimantId, x.CreatedAt });
        // Lost & Found Handover relationships
        b.Entity<LostFoundHandover>().HasOne<LostFoundReport>().WithMany().HasForeignKey(x => x.ReportId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<LostFoundHandover>().HasOne<LostFoundClaim>().WithMany().HasForeignKey(x => x.ClaimId).OnDelete(DeleteBehavior.Restrict);
        // One claim can have at most one handover record.
        b.Entity<LostFoundHandover>().HasIndex(x => x.ClaimId).IsUnique();
        b.Entity<LostFoundHandover>().HasIndex(x => new { x.ReportId, x.Status });
        // Lost & Found Activity relationships
        b.Entity<LostFoundActivity>().HasOne<LostFoundReport>().WithMany().HasForeignKey(x => x.ReportId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<LostFoundActivity>().HasOne<LostFoundClaim>().WithMany().HasForeignKey(x => x.ClaimId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<LostFoundActivity>().HasOne<AppUser>().WithMany().HasForeignKey(x => x.ActorId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<LostFoundActivity>().HasIndex(x => new { x.ReportId, x.CreatedAt });
        b.Entity<LostFoundRecovery>().HasOne<LostFoundReport>().WithMany().HasForeignKey(x => x.ReportId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<LostFoundRecovery>().HasOne<AppUser>().WithMany().HasForeignKey(x => x.FinderId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<LostFoundRecovery>().HasOne<AppUser>().WithMany().HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<LostFoundRecovery>().HasIndex(x => new { x.ReportId, x.FinderId });
        b.Entity<Reward>().HasOne<RewardOutlet>().WithMany().HasForeignKey(x=>x.OutletId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<RewardRedemption>().HasIndex(x=>x.Code).IsUnique().HasFilter("[Code] IS NOT NULL");
        b.Entity<RewardRedemption>().HasIndex(x=>x.RequestKey).IsUnique().HasFilter("[RequestKey] IS NOT NULL");
        b.Entity<RewardRedemption>().HasOne<Reward>().WithMany().HasForeignKey(x=>x.RewardId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<RewardRedemption>().HasOne<AppUser>().WithMany().HasForeignKey(x=>x.UserId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Referral>().HasOne<AppUser>().WithMany().HasForeignKey(x=>x.ReferrerId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Referral>().HasOne<AppUser>().WithMany().HasForeignKey(x=>x.NewUserId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<PointsEntry>().HasOne<AppUser>().WithMany().HasForeignKey(x=>x.UserId).OnDelete(DeleteBehavior.Restrict);
    }
}
