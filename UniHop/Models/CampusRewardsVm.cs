namespace UniHop.Models;
public sealed class CampusRewardsVm
{
    public int Balance {get;set;}
    public int Expiring {get;set;}
    public string Tab {get;set;}="catalogue";
    public string Query {get;set;}="";
    public int Outlet {get;set;}
    public bool Redeemable {get;set;}
    public List<RewardOutlet> Outlets {get;set;}=new();
    public List<Reward> Rewards {get;set;}=new();
    public List<RewardRedemption> Redemptions {get;set;}=new();
    public List<PointsEntry> Ledger {get;set;}=new();
    public Dictionary<int,string> Names {get;set;}=new();
    public Dictionary<int,string> Users {get;set;}=new();
    public Reward? Next {get;set;}
    public int RewardCount {get;set;}
    public int RedeemedCount {get;set;}
    public int Page {get;set;}=1;
    public int Pages {get;set;}=1;
    public int Stock {get;set;}
    public int PointsSpent {get;set;}
    public int UsedCount {get;set;}
    public int Earned {get;set;}
    public int ExpiredPoints {get;set;}
    public List<RewardPopularity> Popular {get;set;}=new();
    public string? VerifyCode {get;set;}
    public RewardRedemption? Verified {get;set;}
    public static string Status(RewardRedemption r) => r.Code==null?"Legacy record":r.UsedAt.HasValue?"Used":r.ValidUntil.GetValueOrDefault().Date<FinancePeriod.Today?"Expired":"Available";
}
public sealed record RewardConfirmVm(Reward Reward, string Outlet, int Balance, string RequestKey);

public sealed record RewardPopularity(string Name,int Count,int Points);
