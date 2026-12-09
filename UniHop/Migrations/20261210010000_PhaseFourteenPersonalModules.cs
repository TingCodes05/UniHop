using System;
using Microsoft.EntityFrameworkCore.Migrations;
#nullable disable
namespace UniHop.Migrations;
public partial class PhaseFourteenPersonalModules : Migration
{
    protected override void Up(MigrationBuilder m)
    {
        m.AddColumn<DateTime>(name:"ConfirmedAt",table:"Payments",nullable:true);
        m.AddColumn<string>(name:"CorrectionNote",table:"Payments",maxLength:200,nullable:true);
        m.AddColumn<string>(name:"CancellationReason",table:"PassengerRideRequests",maxLength:200,nullable:true);
        m.AddColumn<DateTime>(name:"UpdatedAt",table:"PassengerRideRequests",nullable:true);
        m.AddColumn<DateTime>(name:"CancelledAt",table:"PassengerRideRequests",nullable:true);
        m.CreateTable(name:"SavedEarningsReports",columns:t=>new { Id=t.Column<int>(nullable:false).Annotation("Sqlite:Autoincrement",true).Annotation("SqlServer:Identity","1, 1"),DriverId=t.Column<int>(nullable:false),Title=t.Column<string>(maxLength:100,nullable:false),Start=t.Column<DateTime>(nullable:false),End=t.Column<DateTime>(nullable:false),Method=t.Column<string>(maxLength:10,nullable:false),CreatedAt=t.Column<DateTime>(nullable:false),UpdatedAt=t.Column<DateTime>(nullable:false)},constraints:t=>{t.PrimaryKey("PK_SavedEarningsReports",x=>x.Id);t.ForeignKey("FK_SavedEarningsReports_Users_DriverId",x=>x.DriverId,"Users","Id",onDelete:ReferentialAction.Restrict);});
        m.CreateIndex(name:"IX_SavedEarningsReports_DriverId",table:"SavedEarningsReports",column:"DriverId");
        m.CreateTable(name:"RideRequestActivities",columns:t=>new { Id=t.Column<int>(nullable:false).Annotation("Sqlite:Autoincrement",true).Annotation("SqlServer:Identity","1, 1"),PassengerId=t.Column<int>(nullable:false),RequestId=t.Column<int>(nullable:false),Action=t.Column<string>(maxLength:20,nullable:false),Detail=t.Column<string>(maxLength:350,nullable:false),At=t.Column<DateTime>(nullable:false)},constraints:t=>{t.PrimaryKey("PK_RideRequestActivities",x=>x.Id);t.ForeignKey("FK_RideRequestActivities_Users_PassengerId",x=>x.PassengerId,"Users","Id",onDelete:ReferentialAction.Restrict);});
        m.CreateIndex(name:"IX_RideRequestActivities_PassengerId_RequestId",table:"RideRequestActivities",columns:new[]{"PassengerId","RequestId"});
    }
    protected override void Down(MigrationBuilder m)
    {
        m.DropTable("SavedEarningsReports");m.DropTable("RideRequestActivities");
        m.DropColumn(name:"ConfirmedAt",table:"Payments");m.DropColumn(name:"CorrectionNote",table:"Payments");
        m.DropColumn(name:"CancellationReason",table:"PassengerRideRequests");m.DropColumn(name:"UpdatedAt",table:"PassengerRideRequests");m.DropColumn(name:"CancelledAt",table:"PassengerRideRequests");
    }
}
