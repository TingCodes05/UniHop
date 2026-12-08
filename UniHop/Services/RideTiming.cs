namespace UniHop.Services;
public static class RideTiming
{
    public static DateTime Now => DateTime.SpecifyKind(DateTime.UtcNow.AddHours(8), DateTimeKind.Unspecified);
    public const int ImmediateMinutes = 30;
    public const int BufferMinutes = 15;
    public static bool Overlaps(DateTime start, int? seconds, DateTime otherStart, int? otherSeconds)
    {
        // For old rides without route times, reserve two hours rather than guess a short trip.
        var end = start.AddSeconds(seconds is > 0 ? seconds.Value : 7200).AddMinutes(BufferMinutes);
        var otherEnd = otherStart.AddSeconds(otherSeconds is > 0 ? otherSeconds.Value : 7200).AddMinutes(BufferMinutes);
        return start < otherEnd && otherStart < end;
    }
}
