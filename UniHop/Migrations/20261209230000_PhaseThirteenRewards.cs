using System;
using Microsoft.EntityFrameworkCore.Migrations;
#nullable disable
namespace UniHop.Migrations;
public partial class PhaseThirteenRewards : Migration
{
    protected override void Up(MigrationBuilder m)
    {
        m.CreateTable(name:"RewardOutlets", columns:t=>new { Id=t.Column<int>(nullable:false).Annotation("Sqlite:Autoincrement",true).Annotation("SqlServer:Identity","1, 1"), Name=t.Column<string>(maxLength:90,nullable:false), Active=t.Column<bool>(nullable:false), ImageKey=t.Column<string>(maxLength:40,nullable:true) }, constraints:t=>t.PrimaryKey("PK_RewardOutlets",x=>x.Id));
        m.AddColumn<int>(name:"OutletId",table:"Rewards",nullable:true);
        m.AddColumn<int>(name:"VoucherValue",table:"Rewards",nullable:true);
        m.AddColumn<string>(name:"ImageKey",table:"Rewards",maxLength:40,nullable:true);
        m.AddColumn<string>(name:"RequestKey",table:"Redemptions",maxLength:36,nullable:true);
        m.AddColumn<string>(name:"Code",table:"Redemptions",maxLength:40,nullable:true);
        m.AddColumn<string>(name:"RewardTitle",table:"Redemptions",maxLength:90,nullable:true);
        m.AddColumn<string>(name:"OutletName",table:"Redemptions",maxLength:90,nullable:true);
        m.AddColumn<int>(name:"VoucherValue",table:"Redemptions",nullable:true);
        m.AddColumn<DateTime>(name:"ValidUntil",table:"Redemptions",nullable:true);
        m.AddColumn<DateTime>(name:"UsedAt",table:"Redemptions",nullable:true);
        m.AddColumn<int>(name:"UsedById",table:"Redemptions",nullable:true);
        m.CreateIndex(name:"IX_Rewards_OutletId",table:"Rewards",column:"OutletId");
        m.AddForeignKey(name:"FK_Rewards_RewardOutlets_OutletId",table:"Rewards",column:"OutletId",principalTable:"RewardOutlets",principalColumn:"Id",onDelete:ReferentialAction.Restrict);
        m.CreateIndex(name:"IX_Redemptions_Code",table:"Redemptions",column:"Code",unique:true,filter:"[Code] IS NOT NULL");
        m.CreateIndex(name:"IX_Redemptions_RequestKey",table:"Redemptions",column:"RequestKey",unique:true,filter:"[RequestKey] IS NOT NULL");
        // Keep old reward/redemption rows. Retire only the two original sample entries.
        m.Sql("UPDATE [Rewards] SET [Active]=0 WHERE ([Title]='Campus Café Voucher' AND [Description]='Demo redemption voucher') OR ([Title]='Priority Pickup Badge' AND [Description]='Non-cash demo reward')");
        m.InsertData(table:"RewardOutlets",columns:new[]{"Id","Name","Active"},values:new object[,]{{1,"Menu Lee",true},{2,"Nasi Anje",true},{3,"Campus Bakery",true}});
        // No explicit reward IDs: keep existing identity sequence and history intact.
        foreach(var (outlet,title,value,points) in new (int,string,int,int)[]{(1,"Menu Lee RM2 Voucher",2,100),(1,"Menu Lee RM5 Voucher",5,250),(2,"Nasi Anje RM2 Voucher",2,100),(2,"Nasi Anje RM5 Voucher",5,250),(3,"Campus Bakery RM1 Voucher",1,50),(3,"Campus Bakery RM3 Voucher",3,150)})
        {
            m.Sql($"INSERT INTO [Rewards] ([OutletId],[Title],[Description],[VoucherValue],[PointsRequired],[Quantity],[ValidUntil],[Active]) VALUES ({outlet},'{title}','Campus project sample voucher. Admin simulation only; not an authorised store discount.',{value},{points},20,'2027-12-31 00:00:00',1)");
        }
    }
    protected override void Down(MigrationBuilder m)
    {
        // Existing redemption history must not be deleted. Rolling back removes new voucher metadata.
        m.DropForeignKey(name:"FK_Rewards_RewardOutlets_OutletId",table:"Rewards");
        m.DropIndex(name:"IX_Rewards_OutletId",table:"Rewards");
        m.DropIndex(name:"IX_Redemptions_Code",table:"Redemptions");
        m.DropIndex(name:"IX_Redemptions_RequestKey",table:"Redemptions");
        foreach(var c in new[]{"OutletId","VoucherValue","ImageKey"})m.DropColumn(name:c,table:"Rewards");
        foreach(var c in new[]{"RequestKey","Code","RewardTitle","OutletName","VoucherValue","ValidUntil","UsedAt","UsedById"})m.DropColumn(name:c,table:"Redemptions");
        m.DropTable(name:"RewardOutlets");
    }
}
