namespace UniHop.Models;

public class DriverApprovalVm
{
    public HashSet<int> StudentIdDocumentUserIds { get; set; } = [];
    public HashSet<int> CompletedDriverApplicationIds { get; set; } = [];
    public List<AppUser> PendingDrivers { get; set; } = [];
    public List<AppUser> ApprovedDrivers { get; set; } = [];
    public List<AppUser> RejectedDrivers { get; set; } = [];
    public List<AppUser> Passengers { get; set; } = [];
}
