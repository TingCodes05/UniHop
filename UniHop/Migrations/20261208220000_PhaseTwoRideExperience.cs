using Microsoft.EntityFrameworkCore.Migrations;
#nullable disable
namespace UniHop.Migrations;
public partial class PhaseTwoRideExperience : Migration
{
    protected override void Up(MigrationBuilder m)
    {
        m.AddColumn<bool>("IsImmediate", "PassengerRideRequests", nullable: false, defaultValue: false);
        m.AddColumn<int>("DefaultVehicleId", "Users", nullable: true);
        m.AddColumn<string>("FavouritePlacesJson", "Users", nullable: true);
        m.AddColumn<DateTime>("BoardedUtc", "Bookings", nullable: true);
        m.AddColumn<DateTime>("CompletedUtc", "Bookings", nullable: true);
    }
    protected override void Down(MigrationBuilder m)
    {
        m.DropColumn("IsImmediate", "PassengerRideRequests"); m.DropColumn("DefaultVehicleId", "Users");
        m.DropColumn("FavouritePlacesJson", "Users"); m.DropColumn("BoardedUtc", "Bookings"); m.DropColumn("CompletedUtc", "Bookings");
    }
}
