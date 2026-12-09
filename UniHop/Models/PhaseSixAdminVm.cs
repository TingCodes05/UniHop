namespace UniHop.Models;

public sealed record PhaseSixMetric(string Label, string Value, string Icon, string Detail);
public sealed record PhaseSixTask(string Label, int Count, string Icon, string Url);
public sealed record PhaseSixEvent(string Title, string Detail, DateTime At, string Icon, string Url);
public sealed record PhaseSixDay(DateTime Date, int Completed, int Cancelled);
public sealed record PhaseSixCount(string Label, int Count, string Color);
public sealed class PhaseSixAdminVm
{
    public string Period { get; init; } = "week";
    public string PeriodLabel { get; init; } = "";
    public List<PhaseSixMetric> Totals { get; init; } = new();
    public List<PhaseSixMetric> Today { get; init; } = new();
    public List<PhaseSixMetric> Analytics { get; init; } = new();
    public List<PhaseSixTask> Tasks { get; init; } = new();
    public List<PhaseSixEvent> Events { get; init; } = new();
    public List<PhaseSixDay> Days { get; init; } = new();
    public List<PhaseSixCount> Statuses { get; init; } = new();
    public List<PhaseSixCount> Payments { get; init; } = new();
    public int PendingRequests { get; init; }
    public int BookingCount { get; init; }
    public int CompletedCount { get; init; }
}
