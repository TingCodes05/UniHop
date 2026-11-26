using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;

namespace UniHop.Services;

public sealed record GoogleFareQuote(decimal TotalFare, decimal Kilometres, decimal Minutes,
    decimal CongestionMinutes, decimal FarePerSeat, int PayingSeats);

// Uses the configured Google Routes API. No fabricated distance, ETA or congestion.
// This is UniHop's configurable cost sharing estimate, NOT Grab's proprietary pricing.
public sealed class GoogleRouteFareService(HttpClient http, IConfiguration configuration)
{
    public bool IsConfigured => !string.IsNullOrWhiteSpace(configuration["GoogleMaps:RoutesApiKey"]);

    public async Task<GoogleFareQuote> Quote(string origin,string destination,int payers)
    {
        if(!IsConfigured) throw new InvalidOperationException("Google Routes API key is not configured.");
        if(string.IsNullOrWhiteSpace(origin)||string.IsNullOrWhiteSpace(destination))
            throw new InvalidOperationException("Pickup and destination are required.");
        if(payers<1||payers>10)throw new InvalidOperationException("Invalid number of paying seats.");
        using var request = new HttpRequestMessage(HttpMethod.Post,
            "https://routes.googleapis.com/directions/v2:computeRoutes");
        request.Headers.TryAddWithoutValidation("X-Goog-Api-Key",configuration["GoogleMaps:RoutesApiKey"]);
        request.Headers.TryAddWithoutValidation("X-Goog-FieldMask","routes.distanceMeters,routes.duration,routes.staticDuration");
        request.Content=JsonContent.Create(new {
            origin=new {address=origin},destination=new {address=destination},
            travelMode="DRIVE",routingPreference="TRAFFIC_AWARE_OPTIMAL",
            computeAlternativeRoutes=false
        });
        using var response=await http.SendAsync(request);
        if(!response.IsSuccessStatusCode)
            throw new InvalidOperationException("Google Routes could not calculate this journey. Check API access, billing and locations.");
        using var json=JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        if(!json.RootElement.TryGetProperty("routes",out var routes)||routes.GetArrayLength()==0)
            throw new InvalidOperationException("No driving route found for these locations.");
        var route=routes[0];
        var km=route.GetProperty("distanceMeters").GetDecimal()/1000m;
        static decimal Seconds(JsonElement e,string name)
        {
            var s=e.GetProperty(name).GetString()??"0s";
            if(!s.EndsWith('s') || !decimal.TryParse(s[..^1],NumberStyles.Number,CultureInfo.InvariantCulture,out var sec))
                throw new InvalidOperationException("Google returned an invalid route duration.");
            return sec;
        }
        var mins=Seconds(route,"duration")/60m;
        var staticMins=route.TryGetProperty("staticDuration",out _) ? Seconds(route,"staticDuration")/60m : mins;
        var delay=Math.Max(0m,mins-staticMins);
        // Transparent UniHop policy; starting example rates, NOT comparable to Grab's private fares.
        var baseFare=3.00m;var kilometreRate=1.00m;var minuteRate=.08m;var congestionRate=.20m;
        var gross=Math.Max(5.00m,baseFare+km*kilometreRate+mins*minuteRate+delay*congestionRate);
        gross=decimal.Round(gross,2,MidpointRounding.AwayFromZero);
        var perSeat=decimal.Round(gross/payers,2,MidpointRounding.AwayFromZero);
        // Chargeable total is the sum of the advertised per-seat price (exactly how RideOffer calculates it).
        gross=perSeat*payers;
        return new GoogleFareQuote(gross,decimal.Round(km,2),decimal.Round(mins,1),
            decimal.Round(delay,1),perSeat,payers);
    }
}
