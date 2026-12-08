using Microsoft.EntityFrameworkCore.Migrations;
#nullable disable
namespace UniHop.Migrations;
public partial class PhaseFourRegistrationAdmin : Migration
{
    protected override void Up(MigrationBuilder m)
    {
        m.AddColumn<string>("ReviewJson", "DriverApplications", nullable:true);
        m.AddColumn<string>("RejectedKind", "DriverApplications", nullable:true);
        m.AddColumn<string>("RejectionReason", "DriverApplications", nullable:true);
        m.AddColumn<string>("RenewalKind","DriverApplications",nullable:true);
        m.AddColumn<string>("RenewalStorageKey","DriverApplications",nullable:true);
        m.AddColumn<string>("RenewalMime","DriverApplications",nullable:true);
        m.AddColumn<DateTime>("RenewalExpiry","DriverApplications",nullable:true);
        m.CreateTable(name:"AdminActivities", columns:t=>new {
            Id=t.Column<int>(nullable:false).Annotation("Sqlite:Autoincrement",true).Annotation("SqlServer:Identity","1, 1"),
            ActorId=t.Column<int>(nullable:false),TargetId=t.Column<int>(nullable:false),
            Action=t.Column<string>(nullable:false),CreatedUtc=t.Column<DateTime>(nullable:false)
        },constraints:t=>t.PrimaryKey("PK_AdminActivities",x=>x.Id));
    }
    protected override void Down(MigrationBuilder m)
    {
        m.DropColumn("RenewalKind","DriverApplications");m.DropColumn("RenewalStorageKey","DriverApplications");m.DropColumn("RenewalMime","DriverApplications");m.DropColumn("RenewalExpiry","DriverApplications");
        m.DropTable("AdminActivities");m.DropColumn("ReviewJson","DriverApplications");
        m.DropColumn("RejectedKind","DriverApplications");m.DropColumn("RejectionReason","DriverApplications");
    }
}
