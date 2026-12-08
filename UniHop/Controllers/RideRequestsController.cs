using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using UniHop.Data;
using UniHop.Models;
using UniHop.Services;

namespace UniHop.Controllers;
[Authorize]
[Route("ride-requests")]
public sealed class RideRequestsController(UniHopDb db, GoogleRouteFareService fareService, RideAlertDelivery delivery):Controller
{
    private int Uid => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id)?id:0;
    private string Role => User.FindFirstValue(ClaimTypes.Role)??"";
    private IActionResult Denied()=>RedirectToAction("Denied","Home");
    [HttpGet("")]
    public async Task<IActionResult> Index(int? requestId)
    {
        if(Role is not ("Passenger" or "Driver" or "Admin"))return Denied();
        var requests=db.PassengerRideRequests.AsNoTracking().AsQueryable();
        if(Role=="Passenger")requests=requests.Where(x=>x.PassengerId==Uid);
        else if(Role=="Driver")
        {
            var available = await db.Users.AnyAsync(u=>u.Id==Uid && u.Status=="Active" && u.AcceptingRideRequests);
            ViewBag.AcceptingRideRequests = available;
            requests=requests.Where(x=>(available && x.Status=="Open") || x.AcceptedDriverId==Uid);
        }
        ViewBag.Role=Role;
        ViewBag.Vehicles=Role=="Driver"?await db.Vehicles.Where(v=>v.OwnerId==Uid && v.InsuranceExpiry.Date>=DateTime.Today && v.RoadTaxExpiry.Date>=DateTime.Today).ToListAsync():new List<Vehicle>();
        ViewBag.Passengers=await db.Users.AsNoTracking().ToDictionaryAsync(u=>u.Id,u=>u.FullName);
        var bookings = db.Bookings.AsNoTracking();
        ViewBag.BookingStatuses = Role switch
        {
            "Driver" => await bookings.Where(b => db.RideOffers.Any(r => r.Id == b.RideOfferId && r.DriverId == Uid))
                                      .ToDictionaryAsync(b => b.Id, b => b.Status),
            "Passenger" => await bookings.Where(b => b.PassengerId == Uid).ToDictionaryAsync(b => b.Id, b => b.Status),
            _ => new Dictionary<int, string>()
        };
        return View(await requests.OrderByDescending(x=>x.Id == requestId).ThenByDescending(x=>x.CreatedAt).Take(200).ToListAsync());
    }
    [Authorize(Roles = "Driver,Passenger")]
    [HttpGet("navigate/{id:int}")]
    public async Task<IActionResult> Navigate(int id)
    {
        var driver = Role == "Driver";
        var bookingId = await db.PassengerRideRequests.AsNoTracking()
            .Where(r => r.Id == id && r.Status == "Accepted" &&
                        (driver ? r.AcceptedDriverId == Uid : r.PassengerId == Uid))
            .Select(r => r.BookingId).SingleOrDefaultAsync();
        if (!bookingId.HasValue) return NotFound();
        return RedirectToAction(nameof(BookingNavigation), new { bookingId = bookingId.Value, launch = driver });
    }

    [Authorize(Roles = "Driver,Passenger")]
    [HttpGet("navigation/booking/{bookingId:int}")]
    public async Task<IActionResult> BookingNavigation(int bookingId, bool launch = false)
    {
        var trip = await FindTripAsync(bookingId);
        if (trip == null) return NotFound();
        var pickup = trip.Stage == "pickup";
        var address = pickup ? trip.Pickup : trip.Destination;
        var pin = MapPin.Parse(pickup ? trip.SavedPickupPin : trip.SavedDestinationPin)
            ?? MapPin.Parse(address) ?? GoogleRouteFareService.KnownPlacePin(address);
        // Old address-only bookings get a named Waze search if the original location cannot be recovered.
        if (!pin.HasValue && !string.IsNullOrWhiteSpace(address))
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(HttpContext.RequestAborted);
            limit.CancelAfter(TimeSpan.FromSeconds(3));
            pin = await fareService.NavigationPointAsync(address, limit.Token);
        }
        var driverLeg = trip.Stage is "pickup" or "destination";
        trip.AutoLaunch = driverLeg && launch;
        const string waze = "https://waze.com/ul?utm_source=unihop";
        trip.HasWazePin = pin.HasValue;
        trip.WazeUrl = pin is { } target
            ? waze + "&ll=" + Uri.EscapeDataString(target.Coordinates) + (driverLeg ? "&navigate=yes" : "")
            : waze + "&q=" + Uri.EscapeDataString(address);
        return View("Navigate", trip);
    }

    private async Task<TripNavigationVm?> FindTripAsync(int bookingId)
    {
        var isDriver = Role == "Driver";
        var trip = await (from b in db.Bookings.AsNoTracking()
                          join r in db.RideOffers on b.RideOfferId equals r.Id
                          where b.Id == bookingId && (isDriver ? r.DriverId == Uid : b.PassengerId == Uid) &&
                              (b.Status == "Boarded" || b.Status == "Completed" || (isDriver && b.Status == "Confirmed"))
                          select new TripNavigationVm
                          {
                              BookingId = b.Id, Status = b.Status,
                              Pickup = b.PickupPoint.Trim() != "" ? b.PickupPoint : r.Origin,
                              Destination = r.Destination, IsDriver = isDriver
                          }).SingleOrDefaultAsync();
        if (trip == null) return null;

        var saved = await db.PassengerRideRequests.AsNoTracking()
            .Where(q => q.BookingId == bookingId && q.Status == "Accepted")
            .Select(q => new { q.Id, q.Origin, q.Destination, q.OriginPin, q.DestinationPin }).FirstOrDefaultAsync();
        // If the booking has since been edited, use its current address instead of a stale pin.
        trip.RideRequestId = saved?.Id;
        trip.SavedPickupPin = saved?.Origin == trip.Pickup ? saved?.OriginPin : null;
        trip.SavedDestinationPin = saved?.Destination == trip.Destination ? saved?.DestinationPin : null;
        return trip;
    }

    [Authorize(Roles = "Passenger,Driver")]
    [HttpGet("place-name")]
    public async Task<IActionResult> PlaceName(string pin)
    {
        if (MapPin.Parse(pin) is not { } point) return BadRequest();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(HttpContext.RequestAborted);
        limit.CancelAfter(TimeSpan.FromSeconds(5));
        var name = await fareService.PlaceNameAsync(point, limit.Token);
        return Json(new { name });
    }

    [HttpGet("new")]
    public IActionResult Create()=>Role=="Passenger"?View():Denied();
    private static bool IsCampus(string s)
    {
        if (s.Contains("TARUMT", StringComparison.OrdinalIgnoreCase) ||
            s.Contains("TAR UMT", StringComparison.OrdinalIgnoreCase) ||
            s.Contains("Tunku Abdul Rahman University", StringComparison.OrdinalIgnoreCase)) return true;
        // A campus pin selected on the free map is represented as latitude,longitude.
        // Accept only coordinates near TAR UMT Sabah Branch, not an arbitrary point.
        if (MapPin.Parse(s) is not { } pin) return false;
        double x = (pin.Longitude - 116.12928d) * 111320d * Math.Cos(6.02849d * Math.PI / 180d);
        double y = (pin.Latitude - 6.02849d) * 111320d;
        return x*x + y*y <= 350d*350d;
    }
    [HttpPost("new")][ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(string origin,string destination,DateTime departure,int seats, string? originPin, string? destinationPin)
    {
        if(Role!="Passenger")return Denied();
        origin=(origin??"").Trim();destination=(destination??"").Trim();
        ViewBag.Origin = origin;
        ViewBag.Destination = destination;
        ViewBag.Departure = departure == default ? "" : departure.ToString("yyyy-MM-ddTHH:mm");
        ViewBag.Seats = seats;
        ViewBag.OriginPin = originPin; ViewBag.DestinationPin = destinationPin;
        var start = MapPin.Parse(originPin);
        var end = MapPin.Parse(destinationPin);
        string? error = null;
        if ((!string.IsNullOrWhiteSpace(originPin) && start == null) ||
            (!string.IsNullOrWhiteSpace(destinationPin) && end == null))
            error = "Select the map location again or enter an address.";
        else if (origin.Length is < 3 or > 110) error = "Please select a valid pickup location.";
        else if (destination.Length is < 3 or > 110) error = "Please select a valid destination.";
        else if ((start?.Coordinates ?? origin).Equals(end?.Coordinates ?? destination, StringComparison.OrdinalIgnoreCase)) error = "Pickup and destination must be different locations.";
        else if (!IsCampus(start?.Coordinates ?? origin) && !IsCampus(end?.Coordinates ?? destination)) error = "Pickup or destination must be TAR UMT Sabah Branch.";
        else if (departure == default) error = "Please select a departure date and time.";
        else if (departure <= DateTime.Now) error = "Please select a future departure date and time.";
        else if (seats is < 1 or > 7) error = "Passenger seats must be between 1 and 7.";
        if (error != null) { ViewBag.Error=error; return View(); }
        try
        {
            var quote=await fareService.Quote(start?.Coordinates ?? origin, end?.Coordinates ?? destination, seats);
            var request = new PassengerRideRequest { PassengerId=Uid, Origin=origin, Destination=destination,
                OriginPin=quote.OriginPin, DestinationPin=quote.DestinationPin, Departure=departure, Seats=seats,
                TotalFare=quote.TotalFare, DistanceMetres=(int)(quote.Kilometres*1000m), EstimatedDurationSeconds=((int)decimal.Ceiling(quote.Minutes)*60), Status="Open" };
            await using var tx = await db.Database.BeginTransactionAsync();
            db.PassengerRideRequests.Add(request);
            await db.SaveChangesAsync();
            var drivers = await db.Users.Where(u => u.Role == "Driver" && u.Status == "Active" && u.AcceptingRideRequests && u.Id != Uid)
                .Select(u => u.Id).ToListAsync();
            db.RideAlerts.AddRange(drivers.Select(d => RideAlertDelivery.New(d, request.Id, "Request",
                User.Identity?.Name ?? "Passenger", origin + " → " + destination)));
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            await delivery.Changed(drivers);
            TempData["Toast"]="Ride request posted. Drivers can now choose to accept it.";
            return RedirectToAction(nameof(Index));
        }
        catch(InvalidOperationException ex){ViewBag.Error=ex.Message;return View();}
    }
    // Only the passenger who owns an unaccepted request may edit it.
    [HttpGet("edit/{id:int}")]
    public async Task<IActionResult> Edit(int id)
    {
        if (Role != "Passenger") return Denied();
        var request = await db.PassengerRideRequests.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == id && x.PassengerId == Uid);
        if (request == null) return NotFound();
        if (request.Status != "Open")
        {
            TempData["Error"] = "This request has already been accepted or closed and cannot be edited.";
            return RedirectToAction(nameof(Index));
        }
        ViewBag.EditId = request.Id;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(HttpContext.RequestAborted);
        limit.CancelAfter(TimeSpan.FromSeconds(6));
        async Task<string> EditLabel(string value) => MapPin.Parse(value) is { } pin
            ? await fareService.PlaceNameAsync(pin, limit.Token) ?? "" : value;
        var labels = await Task.WhenAll(EditLabel(request.Origin), EditLabel(request.Destination));
        ViewBag.Origin = labels[0]; ViewBag.Destination = labels[1];
        ViewBag.OriginPin = request.OriginPin ?? MapPin.Parse(request.Origin)?.Coordinates;
        ViewBag.DestinationPin = request.DestinationPin ?? MapPin.Parse(request.Destination)?.Coordinates;
        ViewBag.Departure = request.Departure.ToString("yyyy-MM-ddTHH:mm");
        ViewBag.Seats = request.Seats;
        return View("Create");
    }
    [HttpPost("edit/{id:int}")][ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, string origin, string destination, DateTime departure, int seats, string? originPin, string? destinationPin)
    {
        if (Role != "Passenger") return Denied();
        var request = await db.PassengerRideRequests
            .FirstOrDefaultAsync(x => x.Id == id && x.PassengerId == Uid);
        if (request == null) return NotFound();
        if (request.Status != "Open")
        {
            TempData["Error"] = "Accepted requests cannot be edited.";
            return RedirectToAction(nameof(Index));
        }
        origin = (origin ?? "").Trim(); destination = (destination ?? "").Trim();
        ViewBag.EditId = id;
        ViewBag.Origin = origin; ViewBag.Destination = destination;
        ViewBag.Departure = departure == default ? "" : departure.ToString("yyyy-MM-ddTHH:mm");
        ViewBag.Seats = seats;
        ViewBag.OriginPin = originPin; ViewBag.DestinationPin = destinationPin;
        var start = MapPin.Parse(originPin);
        var end = MapPin.Parse(destinationPin);
        string? error = null;
        if ((!string.IsNullOrWhiteSpace(originPin) && start == null) ||
            (!string.IsNullOrWhiteSpace(destinationPin) && end == null))
            error = "Select the map location again or enter an address.";
        else if (origin.Length is < 3 or > 110) error = "Please select a valid pickup location.";
        else if (destination.Length is < 3 or > 110) error = "Please select a valid destination.";
        else if ((start?.Coordinates ?? origin).Equals(end?.Coordinates ?? destination, StringComparison.OrdinalIgnoreCase)) error = "Pickup and destination must be different.";
        else if (!IsCampus(start?.Coordinates ?? origin) && !IsCampus(end?.Coordinates ?? destination)) error = "Pickup or destination must be TAR UMT Sabah Branch.";
        else if (departure <= DateTime.Now) error = "Please select a future departure time.";
        else if (seats is < 1 or > 7) error = "Passenger seats must be between 1 and 7.";
        if (error != null) { ViewBag.Error = error; return View("Create"); }
        try
        {
            var quote = await fareService.Quote(start?.Coordinates ?? origin, end?.Coordinates ?? destination, seats);
            // An acceptance and an edit cannot commit competing stop information.
            var updated = await db.PassengerRideRequests
                .Where(r => r.Id == id && r.PassengerId == Uid && r.Status == "Open")
                .ExecuteUpdateAsync(update => update
                    .SetProperty(r => r.Origin, origin).SetProperty(r => r.Destination, destination)
                    .SetProperty(r => r.OriginPin, quote.OriginPin).SetProperty(r => r.DestinationPin, quote.DestinationPin)
                    .SetProperty(r => r.Departure, departure).SetProperty(r => r.Seats, seats)
                    .SetProperty(r => r.TotalFare, quote.TotalFare)
                    .SetProperty(r => r.DistanceMetres, (int?)(int)(quote.Kilometres*1000m))
                    .SetProperty(r => r.EstimatedDurationSeconds, (int?)((int)decimal.Ceiling(quote.Minutes)*60)));
            if (updated == 0)
            {
                TempData["Error"] = "This request was accepted or closed before the changes could be saved.";
                return RedirectToAction(nameof(Index));
            }
            TempData["Toast"] = "Your ride request has been updated.";
            return RedirectToAction(nameof(Index));
        }
        catch (InvalidOperationException ex) { ViewBag.Error = ex.Message; return View("Create"); }
    }
    [HttpPost("cancel/{id:int}")][ValidateAntiForgeryToken]
    public async Task<IActionResult> Cancel(int id)
    {
        if(Role!="Passenger")return Denied();
        var request=await db.PassengerRideRequests.FirstOrDefaultAsync(r=>r.Id==id && r.PassengerId==Uid);
        if(request==null)return NotFound();
        if(request.Status!="Open"){TempData["Error"]="Only open requests may be cancelled.";return RedirectToAction(nameof(Index));}
        var changed = await db.PassengerRideRequests.Where(r => r.Id == id && r.PassengerId == Uid && r.Status == "Open")
            .ExecuteUpdateAsync(update => update.SetProperty(r => r.Status, "Cancelled"));
        if (changed == 0) TempData["Error"] = "This request was already accepted or closed.";
        var recipients = await db.RideAlerts.Where(a => a.RideRequestId == id && a.Kind == "Request" && a.ReadUtc == null)
            .Select(a => a.RecipientId).ToListAsync();
        await delivery.Changed(recipients);
        return RedirectToAction(nameof(Index));
    }
    [HttpPost("accept/{id:int}")][ValidateAntiForgeryToken]
    public async Task<IActionResult> Accept(int id,int vehicleId)
    {
        if(Role!="Driver")return Denied();
        var user=await db.Users.AsNoTracking().FirstOrDefaultAsync(x=>x.Id==Uid && x.Status=="Active" && x.Role=="Driver" && x.AcceptingRideRequests);
        var vehicle=await db.Vehicles.AsNoTracking().FirstOrDefaultAsync(v=>v.Id==vehicleId && v.OwnerId==Uid && v.InsuranceExpiry.Date>=DateTime.Today && v.RoadTaxExpiry.Date>=DateTime.Today);
        if(user==null||vehicle==null){TempData["Error"]="Switch Online on your dashboard and select a vehicle with valid documents.";return RedirectToAction(nameof(Index));}
        if(!await db.DriverApplications.AnyAsync(a=>a.DriverId==Uid && a.VehicleId==vehicleId && a.LicenceExpiry.Date>=DateTime.Today)) {TempData["Error"]="Driver application approval is required.";return RedirectToAction(nameof(Index));}
        await using var transaction=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        try
        {
            if (!await db.Users.AnyAsync(u=>u.Id==Uid && u.Status=="Active" && u.AcceptingRideRequests))
            { TempData["Error"]="You are offline for new requests."; return RedirectToAction(nameof(Index)); }
            var request=await db.PassengerRideRequests.FirstOrDefaultAsync(x=>x.Id==id && x.Status=="Open");
            if (request == null)
            {
                var ownBooking = await db.PassengerRideRequests.AsNoTracking()
                    .Where(r => r.Id == id && r.Status == "Accepted" && r.AcceptedDriverId == Uid).Select(r => r.BookingId).SingleOrDefaultAsync();
                if (ownBooking.HasValue) return RedirectToAction(nameof(BookingNavigation), new { bookingId=ownBooking.Value, launch=true });
            }
            if(request==null || request.PassengerId==Uid || request.Departure<=DateTime.Now || request.Seats>vehicle.PassengerCapacity){TempData["Error"]="Request unavailable or your vehicle has insufficient seats.";return RedirectToAction(nameof(Index));}
            // Reject overlapping commitments for this driver/vehicle.
            var min=request.Departure.AddHours(-2);var max=request.Departure.AddHours(2);
            if(await db.RideOffers.AnyAsync(x=>x.Status=="Scheduled" && (x.DriverId==Uid || x.VehicleId==vehicleId) && x.Departure>=min && x.Departure<=max))
            {TempData["Error"]="Driver or vehicle already has a ride near this departure time.";return RedirectToAction(nameof(Index));}
            var ride=new RideOffer{DriverId=Uid,VehicleId=vehicleId,Origin=request.Origin,Destination=request.Destination,Departure=request.Departure,SeatsOffered=request.Seats,EstimatedTripCost=request.TotalFare,Status="Scheduled"};
            db.RideOffers.Add(ride);await db.SaveChangesAsync();
            var booking=new Booking{RideOfferId=ride.Id,PassengerId=request.PassengerId,Seats=request.Seats,PickupPoint=request.Origin,Status="Confirmed",TotalFare=request.TotalFare};
            db.Bookings.Add(booking);await db.SaveChangesAsync();
            request.Status="Accepted";request.AcceptedDriverId=Uid;request.BookingId=booking.Id;
            db.RideAlerts.Add(RideAlertDelivery.New(request.PassengerId, id, "Accepted", user.FullName, "Your driver accepted your ride request."));
            await db.SaveChangesAsync();
            var recipients = await db.RideAlerts.Where(a => a.RideRequestId == id && a.ReadUtc == null)
                .Select(a => a.RecipientId).Distinct().ToListAsync();
            await transaction.CommitAsync();
            await delivery.Changed(recipients);
            return RedirectToAction(nameof(BookingNavigation), new { bookingId=booking.Id, launch=true });
        }
        catch(DbUpdateException){TempData["Error"]="The request has already been accepted or could not be saved. Please refresh.";}
        catch(Microsoft.Data.Sqlite.SqliteException){TempData["Error"]="Another driver may have accepted this request. Please refresh.";}
        return RedirectToAction(nameof(Index));
    }
}
