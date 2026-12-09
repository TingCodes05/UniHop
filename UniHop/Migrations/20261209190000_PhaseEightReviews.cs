using Microsoft.EntityFrameworkCore.Migrations;
#nullable disable
namespace UniHop.Migrations;
public partial class PhaseEightReviews : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(name: "Tags", table: "Reviews", maxLength: 300, nullable: true);
        migrationBuilder.AddColumn<bool>(name: "IsHidden", table: "Reviews", nullable: false, defaultValue: false);
        migrationBuilder.DropIndex(name: "IX_Reviews_BookingId", table: "Reviews");
        migrationBuilder.CreateIndex(name: "IX_Reviews_BookingId_ReviewerId", table: "Reviews", columns: new[] { "BookingId", "ReviewerId" }, unique: true);
    }
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(name: "IX_Reviews_BookingId_ReviewerId", table: "Reviews");
        migrationBuilder.CreateIndex(name: "IX_Reviews_BookingId", table: "Reviews", column: "BookingId", unique: true);
        migrationBuilder.DropColumn(name: "Tags", table: "Reviews");
        migrationBuilder.DropColumn(name: "IsHidden", table: "Reviews");
    }
}
