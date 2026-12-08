using Microsoft.EntityFrameworkCore.Migrations;
#nullable disable
namespace UniHop.Migrations;
public partial class PhaseOneDashboard : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(name: "EstimatedDurationSeconds", table: "PassengerRideRequests", nullable: true);
        migrationBuilder.AddColumn<bool>(name: "AcceptingRideRequests", table: "Users", nullable: false, defaultValue: true);
    }
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(name: "EstimatedDurationSeconds", table: "PassengerRideRequests");
        migrationBuilder.DropColumn(name: "AcceptingRideRequests", table: "Users");
    }
}
