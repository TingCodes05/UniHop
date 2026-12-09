using Microsoft.EntityFrameworkCore.Migrations;
#nullable disable
namespace UniHop.Migrations
{
    public partial class PhaseSevenBookingNotes : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(name: "PickupNotes", table: "PassengerRideRequests", maxLength: 200, nullable: true);
        }
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "PickupNotes", table: "PassengerRideRequests");
        }
    }
}
