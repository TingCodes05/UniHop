namespace UniHop.Services;

// Money amounts are rounded to the nearest sen (away from zero) consistently.
// Gateway charges and refunds are NOT included in these calculations.
public static class CommissionCalculator
{
    public const int CommissionPercent = 10;
    public static decimal Commission(decimal gross) =>
        decimal.Round(gross * CommissionPercent / 100m, 2, MidpointRounding.AwayFromZero);
    public static decimal DriverShare(decimal gross) => gross - Commission(gross);
}
