using Microsoft.Extensions.Caching.Memory;
using UniHop.Models;
using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace UniHop.Services;

// The record name and constructor signature are retained to avoid changing the rest of UniHop.
public sealed record GoogleFareQuote(decimal TotalFare, decimal Kilometres, decimal Minutes,
    decimal CongestionMinutes, decimal FarePerSeat, int PayingSeats)
{
    internal string OriginPin { get; init; } = "";
    internal string DestinationPin { get; init; } = "";
    public double[][]? RouteGeometry { get; init; }
}

// Free OSM/Nominatim geocoding + public OSRM routing for low-volume educational use.
// No API key, billing account or live-traffic information is needed or provided.
// Public services can be unavailable or throttled; never fabricate a route or fare.
public sealed class GoogleRouteFareService(HttpClient http)
{
    private static readonly MemoryCache PlaceNames = new(new MemoryCacheOptions { SizeLimit = 2000 });
    private const decimal RatePerKm = 1.50m;
    // Shared across all users/requests, respecting public Nominatim's 1 req/sec maximum.
    private static readonly SemaphoreSlim PublicApiGate = new(1, 1);
    private static DateTimeOffset _lastPublicRequest = DateTimeOffset.MinValue;
    private static readonly ConcurrentDictionary<string, (double Lat, double Lon, DateTimeOffset Expires)> GeocodingCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, (double Metres, double Seconds, double[][]? Geometry, DateTimeOffset Expires)> RouteCache = new(StringComparer.OrdinalIgnoreCase);

    // ModuleService already checks IsConfigured; the free provider needs no credentials.
    public bool IsConfigured => true;

    private static string Normalise(string s) => string.Join(' ', s.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private async Task<JsonDocument> GetJson(string url, CancellationToken cancellationToken)
    {
        await PublicApiGate.WaitAsync(cancellationToken);
        try
        {
            var delay = _lastPublicRequest + TimeSpan.FromMilliseconds(1150) - DateTimeOffset.UtcNow;
            if (delay > TimeSpan.Zero) await Task.Delay(delay, cancellationToken);
            _lastPublicRequest = DateTimeOffset.UtcNow;

            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.UserAgent.ParseAdd("UniHopCampusCarpooling/1.0 (+https://github.com/TingCodes05/UniHop; academic route-fare demo)");
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            using var response = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
                throw new InvalidOperationException("Free map server is busy (rate limit). Please try again shortly.");
            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException("Free map server could not calculate this route. Please try again.");
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            return await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw new InvalidOperationException("Free route service timed out. Please retry.");
        }
        catch (HttpRequestException)
        {
            throw new InvalidOperationException("Cannot connect to the free route service. Check internet access and try again.");
        }
        finally { PublicApiGate.Release(); }
    }

    private static bool IsSabahCampusAddress(string address)
    {
        // Only match recognised TAR UMT Sabah Campus aliases, not arbitrary
        // nearby addresses or other TAR UMT branches in Malaysia.
        var a = Normalise(address);
        bool isTarUmt = a.Contains("TAR UMT", StringComparison.OrdinalIgnoreCase)
            || a.Contains("TARUMT", StringComparison.OrdinalIgnoreCase)
            || a.Contains("Tunku Abdul Rahman University", StringComparison.OrdinalIgnoreCase);
        bool isSabahCampus = a.Contains("Sabah", StringComparison.OrdinalIgnoreCase)
            || a.Contains("Alamesra", StringComparison.OrdinalIgnoreCase)
            || a.Contains("Kota Kinabalu", StringComparison.OrdinalIgnoreCase);
        return isTarUmt && isSabahCampus;
    }

    internal async Task<string?> PlaceNameAsync(MapPin pin, CancellationToken token)
    {
        if (PlaceNames.TryGetValue(pin.Coordinates, out string? cached)) return cached;
        var query = FormattableString.Invariant($"lat={pin.Latitude:R}&lon={pin.Longitude:R}");
        try
        {
            using var result = await GetJson("https://nominatim.openstreetmap.org/reverse?format=jsonv2&addressdetails=1&zoom=18&accept-language=en&" + query, token);
            if (!result.RootElement.TryGetProperty("display_name", out var value) ||
                value.ValueKind != JsonValueKind.String) return null;
            var address = value.GetString();
            if (string.IsNullOrWhiteSpace(address) || MapPin.Parse(address).HasValue) return null;
            // Keep full place components that fit in the application's existing address fields.
            var parts = address.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            var label = "";
            foreach (var part in parts)
            {
                var candidate = label.Length == 0 ? part : label + ", " + part;
                if (candidate.Length > 110) break;
                label = candidate;
            }
            if (label.Length == 0) label = address[..Math.Min(address.Length, 110)].Trim();
            PlaceNames.Set(pin.Coordinates, label, new MemoryCacheEntryOptions().SetSize(1).SetAbsoluteExpiration(TimeSpan.FromDays(14)));
            return label;
        }
        catch (InvalidOperationException) { return null; }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return null; }
        catch (JsonException) { return null; }
    }

    internal static MapPin? KnownPlacePin(string address)
    {
        if (address.Equals("TAR UMT", StringComparison.OrdinalIgnoreCase) ||
            address.Equals("TARUMT", StringComparison.OrdinalIgnoreCase) || IsSabahCampusAddress(address))
            return new MapPin(6.02849d, 116.12928d);
        return GeocodingCache.TryGetValue(Normalise(address), out var cached) && cached.Expires > DateTimeOffset.UtcNow
            ? new MapPin(cached.Lat, cached.Lon) : null;
    }

    internal async Task<MapPin?> NavigationPointAsync(string address, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(address)) return null;
        var text = address.Trim();
        if (text.Equals("TAR UMT", StringComparison.OrdinalIgnoreCase) ||
            text.Equals("TARUMT", StringComparison.OrdinalIgnoreCase))
            text = "TAR UMT Sabah Branch";
        try
        {
            var point = await Locate(text, token);
            if (!double.IsFinite(point.Lat) || !double.IsFinite(point.Lon) ||
                Math.Abs(point.Lat) > 90 || Math.Abs(point.Lon) > 180) return null;
            return new MapPin(point.Lat, point.Lon);
        }
        catch (InvalidOperationException) { return null; }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return null; }
        catch (JsonException) { return null; }
        catch (KeyNotFoundException) { return null; }
    }

    private async Task<(double Lat, double Lon)> Locate(string address, CancellationToken cancellationToken)
    {
        var text = Normalise(address);
        // The campus quick-select is a known, fixed destination. Public Nominatim
        // does not reliably recognise the university's current/former name; never
        // approximate it with a city-wide search, which produces a false fare.
        // OSM way 1272668972 (TAR UMT Sabah Branch, Alamesra, Kota Kinabalu).
        if (KnownPlacePin(text) is { } known) return (known.Latitude, known.Longitude);

        // Support a map picker storing raw latitude,longitude (if present).
        if (MapPin.Parse(text) is { } pin) return (pin.Latitude, pin.Longitude);

        // Some Malaysian postal addresses begin with unit and floor identifiers that
        // public Nominatim cannot resolve. Search the original address first, then
        // landmark-based variants; never fall back to an entire city (wrong fares).
        var candidates = AddressCandidates(text);
        foreach (var candidate in candidates)
        {
            var url = "https://nominatim.openstreetmap.org/search?format=jsonv2&limit=1&countrycodes=my&accept-language=en&q=" + Uri.EscapeDataString(candidate);
            using var response = await GetJson(url, cancellationToken);
            if (response.RootElement.ValueKind != JsonValueKind.Array || response.RootElement.GetArrayLength() == 0)
                continue;
            var point = response.RootElement[0];
            if (!double.TryParse(point.GetProperty("lat").GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var lat) ||
                !double.TryParse(point.GetProperty("lon").GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var lon))
                continue;
            GeocodingCache[text] = (lat, lon, DateTimeOffset.UtcNow.AddDays(14));
            return (lat, lon);
        }
        throw new InvalidOperationException("Address could not be found precisely. Click 'Choose Pickup on Map' or 'Choose Destination on Map' to select the exact point. The fare will then be calculated using road distance.");
    }

    // Limit retries (and cache the successful exact original). Avoid misleading city-only matches.
    private static IReadOnlyList<string> AddressCandidates(string address)
    {
        var variants = new List<string> { address };
        var pieces = address.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList();
        bool unitLike(string s) => System.Text.RegularExpressions.Regex.IsMatch(s,
            @"^(?:lot|no\.?|unit|ground floor|floor|level|block|dbkk|ph\s*\d+|\d+[-/])\b",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        var important = pieces.Where(x => !unitLike(x) &&
            !System.Text.RegularExpressions.Regex.IsMatch(x, @"^\d{5}\s+", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            .ToList();
        var city = address.Contains("Kota Kinabalu", StringComparison.OrdinalIgnoreCase)
            ? "Kota Kinabalu, Sabah, Malaysia"
            : address.Contains("Sandakan", StringComparison.OrdinalIgnoreCase)
                ? "Sandakan, Sabah, Malaysia"
                : address.Contains("Tawau", StringComparison.OrdinalIgnoreCase)
                    ? "Tawau, Sabah, Malaysia" : "Sabah, Malaysia";
        foreach (var piece in important)
        {
            var landmark = piece.Trim();
            if (landmark.Length < 5 || landmark.Equals("Malaysia", StringComparison.OrdinalIgnoreCase) ||
                landmark.Equals("Sabah", StringComparison.OrdinalIgnoreCase) ||
                landmark.Contains("Kota Kinabalu", StringComparison.OrdinalIgnoreCase) ||
                landmark.Equals("Luyang", StringComparison.OrdinalIgnoreCase)) continue;
            variants.Add(landmark + ", " + city);
            if (variants.Count >= 5) break;
        }
        return variants.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public async Task<GoogleFareQuote> Quote(string origin, string destination, int payers, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(origin) || string.IsNullOrWhiteSpace(destination))
            throw new InvalidOperationException("Select both pickup and destination before calculating the fare.");
        if (payers < 1 || payers > 10)
            throw new InvalidOperationException("Seats offered must be between 1 and 10.");
        if (Normalise(origin).Equals(Normalise(destination), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Pickup and destination must be different.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        var start = await Locate(origin, timeout.Token);
        var end = await Locate(destination, timeout.Token);
        string coords(double lon, double lat) => lon.ToString("G17", CultureInfo.InvariantCulture) + "," + lat.ToString("G17", CultureInfo.InvariantCulture);
        var routeKey = coords(start.Lon, start.Lat) + ";" + coords(end.Lon, end.Lat);

        double metres, seconds;
        double[][]? geometry;
        if (RouteCache.TryGetValue(routeKey, out var cached) && cached.Expires > DateTimeOffset.UtcNow)
            (metres, seconds, geometry) = (cached.Metres, cached.Seconds, cached.Geometry);
        else
        {
            var url = "https://router.project-osrm.org/route/v1/driving/" + routeKey + "?overview=simplified&geometries=geojson&steps=false";
            using var response = await GetJson(url, timeout.Token);
            var root = response.RootElement;
            if (!root.TryGetProperty("code", out var code) || code.GetString() != "Ok" ||
                !root.TryGetProperty("routes", out var routes) || routes.GetArrayLength() == 0)
                throw new InvalidOperationException("No drivable road route found for the selected places.");
            metres = routes[0].GetProperty("distance").GetDouble();
            seconds = routes[0].GetProperty("duration").GetDouble();
            geometry = null;
            // Optional preview: invalid or absent geometry must not invalidate a valid fare.
            if (routes[0].TryGetProperty("geometry", out var line) && line.ValueKind == JsonValueKind.Object && line.TryGetProperty("coordinates", out var points)
                && points.ValueKind == JsonValueKind.Array && points.GetArrayLength() is >= 2 and <= 20000)
            {
                var path = new List<double[]>();
                foreach (var pt in points.EnumerateArray())
                {
                    if (pt.ValueKind != JsonValueKind.Array || pt.GetArrayLength() < 2 ||
                        pt[0].ValueKind != JsonValueKind.Number || pt[1].ValueKind != JsonValueKind.Number ||
                        !pt[0].TryGetDouble(out var lon) || !pt[1].TryGetDouble(out var lat) ||
                        !double.IsFinite(lat) || !double.IsFinite(lon) || Math.Abs(lat) > 90 || Math.Abs(lon) > 180)
                    { path.Clear(); break; }
                    path.Add(new[] { lat, lon });
                }
                if (path.Count >= 2) geometry = path.ToArray();
            }
            RouteCache[routeKey] = (metres, seconds, geometry, DateTimeOffset.UtcNow.AddMinutes(30));
        }
        if (!double.IsFinite(metres) || !double.IsFinite(seconds) || metres <= 0 || seconds < 0)
            throw new InvalidOperationException("Route service returned an invalid distance.");

        decimal km = (decimal)metres / 1000m;
        var routeFare = decimal.Round(km * RatePerKm, 2, MidpointRounding.AwayFromZero);
        if (routeFare <= 0 || routeFare > 10000m)
            throw new InvalidOperationException("Calculated fare is outside UniHop's supported range.");
        // Match existing RideOffer.FarePerSeat: every occupied seat pays the same 2dp amount.
        var each = decimal.Round(routeFare / payers, 2, MidpointRounding.AwayFromZero);
        var total = each * payers;
        return new GoogleFareQuote(total, decimal.Round(km, 2),
            decimal.Round((decimal)seconds / 60m, 1), 0m, each, payers)
        {
            OriginPin = new MapPin(start.Lat, start.Lon).Coordinates,
            DestinationPin = new MapPin(end.Lat, end.Lon).Coordinates,
            RouteGeometry = geometry
        };
    }
}
