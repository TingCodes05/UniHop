using System.Globalization;

namespace UniHop.Models;

public readonly record struct MapPin(double Latitude, double Longitude)
{
    public string Coordinates => FormattableString.Invariant($"{Latitude:0.#######},{Longitude:0.#######}");
    public double[] ToArray() => [Latitude, Longitude];

    public static MapPin? Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var parts = value.Split(',', StringSplitOptions.TrimEntries);
        if (parts.Length != 2 ||
            !double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var lat) ||
            !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var lon) ||
            !(lat is >= -90 and <= 90 && lon is >= -180 and <= 180)) return null;
        return new MapPin(lat, lon);
    }
}
