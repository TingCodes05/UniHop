using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable
namespace UniHop.Migrations;

public partial class AddRideRequestDistance : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(name: "DistanceMetres", table: "PassengerRideRequests", nullable: true);
    }
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(name: "DistanceMetres", table: "PassengerRideRequests");
    }
}
