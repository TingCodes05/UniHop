namespace UniHop.Models;

/// <summary>
/// Stores all information displayed on the Rewards Points Expiry Alerts page.
/// </summary>
public class PointsExpiryVm
{
    // Total loyalty points currently available for redemption.
    public int AvailablePoints { get; set; }.

    // Total remaining points that will expire within the next 7 days.
    public int ExpiringIn7Days { get; set; }

    // Total remaining points that will expire within the next 30 days.
    // This amount includes points expiring within the next 7 days.
    public int ExpiringIn30Days { get; set; }

    // Number of reward items the passenger can currently redeem.
    public int EligibleRewardItems { get; set; }

    // Detailed list of the passenger's active, unexpired point batches.
    public List<PointsExpiryRowVm> Rows { get; set; } = new();

    // Indicates whether any points are due to expire within 30 days.
    public bool HasExpiringPoints => ExpiringIn30Days > 0;

    // Indicates whether any points are due to expire within 7 days.
    public bool HasUrgentExpiringPoints => ExpiringIn7Days > 0;
}

/// <summary>
/// Represents one individual points batch in the expiry schedule.
/// </summary>
public class PointsExpiryRowVm
{
    // Unique PointsLedger record ID.
    public int LedgerId { get; set; }

    // Activity that generated the points, for example, Completed trip B-1019.
    public string Reason { get; set; } = "";

    // Date when the points were originally earned.
    public DateTime EarnedAt { get; set; }

    // Date when the remaining points in this batch expire.
    public DateTime ExpiresAt { get; set; }

    // Number of points from this batch that have not been spent.
    public int RemainingPoints { get; set; }

    // Number of calendar days remaining until expiry.
    public int DaysLeft { get; set; }
}
