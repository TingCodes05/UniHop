using System;
using Microsoft.EntityFrameworkCore.Migrations;
#nullable disable
namespace UniHop.Migrations;
public partial class PhaseTenVehicles : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(name: "VerificationStatus", table: "Vehicles", maxLength: 20, nullable: true);
        migrationBuilder.AddColumn<bool>(name: "IsDisabled", table: "Vehicles", nullable: false, defaultValue: false);
        migrationBuilder.AddColumn<string>(name: "VerificationReason", table: "Vehicles", maxLength: 180, nullable: true);
        migrationBuilder.AddColumn<string>(name: "PendingRenewalKind", table: "Vehicles", maxLength: 20, nullable: true);
        migrationBuilder.AddColumn<DateTime>(name: "PendingRenewalExpiry", table: "Vehicles", nullable: true);
        migrationBuilder.AddColumn<string>(name: "PendingRenewalKey", table: "Vehicles", maxLength: 42, nullable: true);
        migrationBuilder.AddColumn<string>(name: "PendingRenewalMime", table: "Vehicles", maxLength: 30, nullable: true);
    }
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(name: "VerificationStatus", table: "Vehicles");
        migrationBuilder.DropColumn(name: "IsDisabled", table: "Vehicles");
        migrationBuilder.DropColumn(name: "VerificationReason", table: "Vehicles");
        migrationBuilder.DropColumn(name: "PendingRenewalKind", table: "Vehicles");
        migrationBuilder.DropColumn(name: "PendingRenewalExpiry", table: "Vehicles");
        migrationBuilder.DropColumn(name: "PendingRenewalKey", table: "Vehicles");
        migrationBuilder.DropColumn(name: "PendingRenewalMime", table: "Vehicles");
    }
}
