using Microsoft.EntityFrameworkCore;
using UniHop.Models;
namespace UniHop.Data;

public class UniHopDb(DbContextOptions<UniHopDb> options) : DbContext(options)
{
    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<StudentIdDocument> StudentIdDocuments => Set<StudentIdDocument>();
    public DbSet<Vehicle> Vehicles => Set<Vehicle>();
    public DbSet<DriverApplication> DriverApplications => Set<DriverApplication>();
    public DbSet<DriverDocument> DriverDocuments => Set<DriverDocument>();
    public DbSet<RideOffer> RideOffers => Set<RideOffer>();
    public DbSet<Booking> Bookings => Set<Booking>();
    public DbSet<PaymentRecord> Payments => Set<PaymentRecord>();
    public DbSet<TripReview> Reviews => Set<TripReview>();
    public DbSet<Reward> Rewards => Set<Reward>();
    public DbSet<RewardRedemption> Redemptions => Set<RewardRedemption>();
    public DbSet<LostFoundReport> LostFound => Set<LostFoundReport>();
    public DbSet<SafetyReport> SafetyReports => Set<SafetyReport>();
    public DbSet<SosDemoRecord> SosRecords => Set<SosDemoRecord>();
    public DbSet<Referral> Referrals => Set<Referral>();
    public DbSet<PointsEntry> PointsLedger => Set<PointsEntry>();
    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<AppUser>().HasIndex(x=>x.Email).IsUnique();
        b.Entity<AppUser>().HasIndex(x=>x.ReferralCode).IsUnique();
        b.Entity<StudentIdDocument>().HasIndex(x=>x.UserId).IsUnique();
        b.Entity<StudentIdDocument>().HasOne<AppUser>().WithMany().HasForeignKey(x=>x.UserId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Vehicle>().HasIndex(x=>x.PlateNumber).IsUnique();
        b.Entity<DriverApplication>().HasIndex(x=>x.DriverId).IsUnique();
        b.Entity<DriverApplication>().HasOne<AppUser>().WithMany().HasForeignKey(x=>x.DriverId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<DriverApplication>().HasOne<Vehicle>().WithMany().HasForeignKey(x=>x.VehicleId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<DriverDocument>().HasIndex(x=>new {x.DriverId,x.Kind}).IsUnique();
        b.Entity<DriverDocument>().HasOne<AppUser>().WithMany().HasForeignKey(x=>x.DriverId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Referral>().HasIndex(x=>x.NewUserId).IsUnique();
        b.Entity<TripReview>().HasIndex(x=>x.BookingId).IsUnique();
        b.Entity<RideOffer>().Ignore(x=>x.FarePerSeat);
        b.Entity<Vehicle>().HasOne<AppUser>().WithMany().HasForeignKey(x=>x.OwnerId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<RideOffer>().HasOne<AppUser>().WithMany().HasForeignKey(x=>x.DriverId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<RideOffer>().HasOne<Vehicle>().WithMany().HasForeignKey(x=>x.VehicleId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Booking>().HasOne<AppUser>().WithMany().HasForeignKey(x=>x.PassengerId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Booking>().HasOne<RideOffer>().WithMany().HasForeignKey(x=>x.RideOfferId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<PaymentRecord>().HasOne<Booking>().WithMany().HasForeignKey(x=>x.BookingId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<TripReview>().HasOne<Booking>().WithMany().HasForeignKey(x=>x.BookingId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<TripReview>().HasOne<AppUser>().WithMany().HasForeignKey(x=>x.ReviewerId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<LostFoundReport>().HasOne<AppUser>().WithMany().HasForeignKey(x=>x.ReporterId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<RewardRedemption>().HasOne<Reward>().WithMany().HasForeignKey(x=>x.RewardId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<RewardRedemption>().HasOne<AppUser>().WithMany().HasForeignKey(x=>x.UserId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Referral>().HasOne<AppUser>().WithMany().HasForeignKey(x=>x.ReferrerId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Referral>().HasOne<AppUser>().WithMany().HasForeignKey(x=>x.NewUserId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<PointsEntry>().HasOne<AppUser>().WithMany().HasForeignKey(x=>x.UserId).OnDelete(DeleteBehavior.Restrict);
    }
}
