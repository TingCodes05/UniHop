namespace UniHop.Models;

public class PointsExpiryVm
{
    public int AvailablePoints { get; set; }
    public int ExpiringIn7Days { get; set; }
    public int ExpiringIn30Days { get; set; }
    public List<PointsExpiryRowVm> Rows { get; set; } = new();
}

public class PointsExpiryRowVm
{
    public int LedgerId { get; set; }
    public string Reason { get; set; } = "";
    public DateTime EarnedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public int RemainingPoints { get; set; }
    public int DaysLeft { get; set; }
}
