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
    public async Task<IActionResult> Index(int? requestId, string? mode, string? tab = null, string? q = null, string? type = null, string? sort = null, DateTime? from = null, DateTime? to = null, int page = 1)
    {
        if(Role is not ("Passenger" or "Driver" or "Admin"))return Denied();
        if(Role=="Passenger")
        {
            if(Uid<=0)return Forbid();
            Response.Headers["Cache-Control"]="private, no-store";
            return View("~/Views/RideRequests/PassengerCentre.cshtml", await PassengerRideCentre.Load(db,Uid,false,tab,q,type,sort,from,to,page,requestId));
        }
        var requests=db.PassengerRideRequests.AsNoTracking().AsQueryable();
        if(Role=="Passenger")requests=requests.Where(x=>x.PassengerId==Uid);
        else if(Role=="Driver")
        {
            var available = await db.Users.AnyAsync(u=>u.Id==Uid && u.Status=="Active" && u.AcceptingRideRequests);
            ViewBag.AcceptingRideRequests = available;
            var now=RideTiming.Now; var cutoff=now.AddMinutes(-RideTiming.ImmediateMinutes);
            var outstanding=OutstandingFare.Query(db);
            requests=requests.Where(x=>(available && !outstanding.Any(b=>b.PassengerId==x.PassengerId) && x.Status=="Open" && (x.IsImmediate ? x.Departure>=cutoff : x.Departure>now)) || x.AcceptedDriverId==Uid);
            ViewBag.DefaultVehicleId=await db.Users.Where(u=>u.Id==Uid).Select(u=>u.DefaultVehicleId).SingleOrDefaultAsync();
            if(mode=="now") requests=requests.Where(x=>x.IsImmediate);
            if(mode=="scheduled") requests=requests.Where(x=>!x.IsImmediate);
            ViewBag.Mode=mode;
        }
        ViewBag.Role=Role;
        ViewBag.Vehicles=Role=="Driver"?await VehicleEligibility.Query(db,RideTiming.Now.Date).Where(v=>v.OwnerId==Uid).ToListAsync():new List<Vehicle>();
        ViewBag.Passengers=await db.Users.AsNoTracking().ToDictionaryAsync(u=>u.Id,u=>u.FullName);
        var bookings = db.Bookings.AsNoTracking();
        ViewBag.BookingStatuses = Role switch
        {
            "Driver" => await bookings.Where(b => db.RideOffers.Any(r => r.Id == b.RideOfferId && r.DriverId == Uid))
                                      .ToDictionaryAsync(b => b.Id, b => b.Status),
            "Passenger" => await bookings.Where(b => b.PassengerId == Uid).ToDictionaryAsync(b => b.Id, b => b.Status),
            _ => new Dictionary<int, string>()
        };
        return View(await requests.OrderByDescending(x=>x.Id == requestId).ThenByDescending(x=>x.Status=="Open" && x.IsImmediate).ThenByDescending(x=>x.CreatedAt).Take(200).ToListAsync());
    }
    [Authorize(Roles="Driver")][HttpGet("open-version")][ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
    public async Task<IActionResult> OpenVersion()
    {
        var now=RideTiming.Now;var cutoff=now.AddMinutes(-RideTiming.ImmediateMinutes);
        var online=await db.Users.AnyAsync(u=>u.Id==Uid && u.Status=="Active" && u.AcceptingRideRequests);
        var debts=OutstandingFare.Query(db);
        var rows=online?await db.PassengerRideRequests.AsNoTracking().Where(q=>!debts.Any(b=>b.PassengerId==q.PassengerId) && q.Status=="Open" && q.PassengerId!=Uid && (q.IsImmediate?q.Departure>=cutoff:q.Departure>now)).OrderBy(q=>q.Id).Select(q=>new {q.Id,q.Origin,q.Destination,q.OriginPin,q.DestinationPin,q.Departure,q.Seats,q.TotalFare,q.IsImmediate,q.DistanceMetres,q.EstimatedDurationSeconds}).ToListAsync():null;
        var version=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(rows)));
        return Json(new {version,count=rows?.Count??0});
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
    public async Task<IActionResult> Create()=>Role!="Passenger"?Denied():await OutstandingFare.Has(db,Uid)?Redirect("/outstanding-payments"):View();
    [Authorize(Roles="Passenger")][HttpGet("repeat")]
    public async Task<IActionResult> Repeat(int? requestId, int? bookingId)
    {
        if(Uid<=0 || (requestId.HasValue==bookingId.HasValue))return NotFound();
        if(await OutstandingFare.Has(db,Uid))return Redirect("/outstanding-payments");
        var request = requestId.HasValue ? await db.PassengerRideRequests.AsNoTracking().FirstOrDefaultAsync(r=>r.Id==requestId && r.PassengerId==Uid)
            : await db.PassengerRideRequests.AsNoTracking().FirstOrDefaultAsync(r=>r.BookingId==bookingId && r.PassengerId==Uid);
        if(requestId.HasValue && request==null)return NotFound();
        bookingId ??=request?.BookingId;
        var trip = bookingId.HasValue ? await (from b in db.Bookings.AsNoTracking() join r in db.RideOffers.AsNoTracking() on b.RideOfferId equals r.Id
            where b.Id==bookingId && b.PassengerId==Uid select new {Booking=b,Ride=r}).SingleOrDefaultAsync() : null;
        if(bookingId.HasValue && trip==null)return NotFound();
        var origin=trip==null?request!.Origin:string.IsNullOrWhiteSpace(trip.Booking.PickupPoint)?trip.Ride.Origin:trip.Booking.PickupPoint;
        var destination=trip?.Ride.Destination??request!.Destination;
        string? originPin=request?.Origin==origin?request?.OriginPin:null;
        string? destinationPin=request?.Destination==destination?request?.DestinationPin:null;
        ViewBag.OriginPin=originPin??MapPin.Parse(origin)?.Coordinates;
        ViewBag.DestinationPin=destinationPin??MapPin.Parse(destination)?.Coordinates;
        var englishOrigin=PassengerRideCentre.English(origin);var englishDestination=PassengerRideCentre.English(destination);
        // Keep a valid original address if translation would exceed the existing schema limit.
        ViewBag.Origin=englishOrigin.Length<=110?englishOrigin:origin;
        ViewBag.Destination=englishDestination.Length<=110?englishDestination:destination;
        ViewBag.Seats=Math.Clamp(trip?.Booking.Seats??request!.Seats,1,7);
        ViewBag.DepartureMode="scheduled";ViewBag.Departure="";ViewBag.PickupNotes="";
        return View("Create");
    }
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
    public async Task<IActionResult> Create(string origin,string destination,DateTime departure,int seats, string? originPin, string? destinationPin, string? departureMode, string? pickupNotes = null)
    {
        if(Role!="Passenger")return Denied();
        if(await OutstandingFare.Has(db,Uid))return Redirect("/outstanding-payments");
        origin=(origin??"").Trim();destination=(destination??"").Trim();
        ViewBag.Origin = origin;
        ViewBag.Destination = destination;
        var immediate = departureMode=="now";
        if(immediate) departure=RideTiming.Now;
        ViewBag.DepartureMode=immediate?"now":"scheduled";
        ViewBag.Departure = departure == default ? "" : departure.ToString("yyyy-MM-ddTHH:mm");
        ViewBag.Seats = seats;
        ViewBag.OriginPin = originPin; ViewBag.DestinationPin = destinationPin;
        pickupNotes = string.IsNullOrWhiteSpace(pickupNotes) ? null : pickupNotes.Trim();
        ViewBag.PickupNotes = pickupNotes;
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
        else if (!immediate && departure <= RideTiming.Now) error = "Please select a future departure date and time.";
        else if (seats is < 1 or > 7) error = "Passenger seats must be between 1 and 7.";
        else if (pickupNotes?.Length > 200) error = "Pickup notes must be 200 characters or less.";
        if (error != null) { ViewBag.Error=error; return View(); }
        try
        {
            var quote=await fareService.Quote(start?.Coordinates ?? origin, end?.Coordinates ?? destination, seats);
            if(!immediate && departure<=RideTiming.Now){ViewBag.Error="Departure has passed. Choose a future time.";return View();}
            var request = new PassengerRideRequest { PassengerId=Uid, Origin=origin, Destination=destination,
                OriginPin=quote.OriginPin, DestinationPin=quote.DestinationPin, PickupNotes=pickupNotes, Departure=immediate?RideTiming.Now:departure, IsImmediate=immediate, Seats=seats,
                TotalFare=quote.TotalFare, DistanceMetres=(int)(quote.Kilometres*1000m), EstimatedDurationSeconds=((int)decimal.Ceiling(quote.Minutes)*60), Status="Open" };
            await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
            if(await OutstandingFare.Has(db,Uid))return Redirect("/outstanding-payments");
            // A repeated browser submission must not create a second identical active request.
            // Immediate departures are generated on the server; allow a two-minute replay window.
            var replayCutoff = DateTime.UtcNow.AddMinutes(-2);
            var duplicate = await db.PassengerRideRequests.AsNoTracking().Where(q => q.PassengerId == Uid &&
                (q.Status == "Open" || q.Status == "Accepted") && q.IsImmediate == immediate && q.Seats == seats &&
                q.Origin == origin && q.Destination == destination && q.OriginPin == quote.OriginPin && q.DestinationPin == quote.DestinationPin &&
                (immediate ? q.CreatedAt >= replayCutoff : q.Departure == departure))
                .OrderByDescending(q => q.Id).Select(q => (int?)q.Id).FirstOrDefaultAsync();
            if (duplicate.HasValue)
            {
                TempData["Toast"] = "This ride request already exists. No duplicate request was created.";
                return RedirectToAction(nameof(Index), new { requestId = duplicate.Value });
            }
            if(await PassengerBookingConflict.Find(db,Uid,request.Departure,request.EstimatedDurationSeconds) is string conflict){ViewBag.Error=$"This time overlaps ride {conflict}. Choose a different departure.";return View();}
            db.PassengerRideRequests.Add(request);
            await db.SaveChangesAsync();
            db.RideRequestActivities.Add(new RideRequestActivity{PassengerId=Uid,RequestId=request.Id,Action="Created",Detail=$"Departure: {request.Departure:dd MMM yyyy HH:mm}; {seats} seat(s)."});
            var drivers = await db.Users.Where(u => u.Role == "Driver" && u.Status == "Active" && u.AcceptingRideRequests && u.Id != Uid)
                .Select(u => u.Id).ToListAsync();
            db.RideAlerts.AddRange(drivers.Select(d => RideAlertDelivery.New(d, request.Id, "Request",
                User.Identity?.Name ?? "Passenger", (immediate?"Ride Now: ":"Scheduled ride: ") + origin + " → " + destination)));
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            await delivery.Changed(drivers);
            TempData["Toast"]="Ride request posted. Drivers can now choose to accept it.";
            return RedirectToAction(nameof(Index));
        }
        catch(InvalidOperationException ex){ViewBag.Error=ex.Message;return View();}
        catch(Exception ex) when(ex is DbUpdateException or System.Data.Common.DbException)
        { ViewBag.Error="The request could not be saved. Check My Ride Requests before retrying."; return View(); }
    }
    // Only the passenger who owns an unaccepted request may edit it.
    [HttpGet("edit/{id:int}")]
    public async Task<IActionResult> Edit(int id)
    {
        if (Role != "Passenger") return Denied();
        if(await OutstandingFare.Has(db,Uid))return Redirect("/outstanding-payments");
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
        ViewBag.DepartureMode=request.IsImmediate?"now":"scheduled";
        ViewBag.Departure = request.Departure.ToString("yyyy-MM-ddTHH:mm");
        ViewBag.Seats = request.Seats;
        ViewBag.PickupNotes = request.PickupNotes;
        return View("Create");
    }
    [HttpPost("edit/{id:int}")][ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, string origin, string destination, DateTime departure, int seats, string? originPin, string? destinationPin, string? departureMode, string? pickupNotes = null)
    {
        if (Role != "Passenger") return Denied();
        if(await OutstandingFare.Has(db,Uid))return Redirect("/outstanding-payments");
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
        var immediate = departureMode=="now";
        if(immediate) departure=RideTiming.Now;
        ViewBag.DepartureMode=immediate?"now":"scheduled";
        ViewBag.Departure = departure == default ? "" : departure.ToString("yyyy-MM-ddTHH:mm");
        ViewBag.Seats = seats;
        ViewBag.OriginPin = originPin; ViewBag.DestinationPin = destinationPin;
        pickupNotes = string.IsNullOrWhiteSpace(pickupNotes) ? null : pickupNotes.Trim();
        ViewBag.PickupNotes = pickupNotes;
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
        else if (!immediate && departure <= RideTiming.Now) error = "Please select a future departure time.";
        else if (seats is < 1 or > 7) error = "Passenger seats must be between 1 and 7.";
        else if (pickupNotes?.Length > 200) error = "Pickup notes must be 200 characters or less.";
        if (error != null) { ViewBag.Error = error; return View("Create"); }
        try
        {
            var quote = await fareService.Quote(start?.Coordinates ?? origin, end?.Coordinates ?? destination, seats);
            if(!immediate && departure<=RideTiming.Now){ViewBag.Error="Departure has passed. Choose a future time.";return View("Create");}
            var savedDeparture=immediate?RideTiming.Now:departure;
            await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
            if(await OutstandingFare.Has(db,Uid))return Redirect("/outstanding-payments");
            var replayCutoff=DateTime.UtcNow.AddMinutes(-2);
            var duplicate=await db.PassengerRideRequests.AsNoTracking().AnyAsync(q=>q.Id!=id && q.PassengerId==Uid &&
                (q.Status=="Open" || q.Status=="Accepted") && q.IsImmediate==immediate && q.Seats==seats &&
                q.Origin==origin && q.Destination==destination && q.OriginPin==quote.OriginPin && q.DestinationPin==quote.DestinationPin &&
                (immediate?q.CreatedAt>=replayCutoff:q.Departure==departure));
            if(duplicate){ViewBag.Error="An identical active request already exists. Your changes were not saved.";return View("Create");}
            if(await PassengerBookingConflict.Find(db,Uid,savedDeparture,(int)decimal.Ceiling(quote.Minutes)*60,id) is string conflict){ViewBag.Error=$"This time overlaps ride {conflict}. Choose a different departure.";return View("Create");}
            // An acceptance and an edit cannot commit competing stop information.
            var updated = await db.PassengerRideRequests
                .Where(r => r.Id == id && r.PassengerId == Uid && r.Status == "Open")
                .ExecuteUpdateAsync(update => update
                    .SetProperty(r => r.Origin, origin).SetProperty(r => r.Destination, destination)
                    .SetProperty(r => r.OriginPin, quote.OriginPin).SetProperty(r => r.DestinationPin, quote.DestinationPin)
                    .SetProperty(r => r.PickupNotes, pickupNotes).SetProperty(r=>r.UpdatedAt,(DateTime?)DateTime.UtcNow)
                    .SetProperty(r => r.Departure, savedDeparture).SetProperty(r => r.IsImmediate, immediate).SetProperty(r => r.Seats, seats)
                    .SetProperty(r => r.TotalFare, quote.TotalFare)
                    .SetProperty(r => r.DistanceMetres, (int?)(int)(quote.Kilometres*1000m))
                    .SetProperty(r => r.EstimatedDurationSeconds, (int?)((int)decimal.Ceiling(quote.Minutes)*60)));
            if (updated == 0)
            {
                TempData["Error"] = "This request was accepted or closed before the changes could be saved.";
                return RedirectToAction(nameof(Index));
            }
            db.RideRequestActivities.Add(new RideRequestActivity{PassengerId=Uid,RequestId=id,Action="Updated",Detail=$"Departure: {savedDeparture:dd MMM yyyy HH:mm}; {seats} seat(s)."});
            await db.SaveChangesAsync();await tx.CommitAsync();
            TempData["Toast"] = "Your ride request has been updated.";
            return RedirectToAction(nameof(Index));
        }
        catch (InvalidOperationException ex) { ViewBag.Error = ex.Message; return View("Create"); }
        catch (Exception ex) when (ex is DbUpdateException or System.Data.Common.DbException)
        { ViewBag.Error = "The changes could not be saved. Check My Ride Requests before retrying."; return View("Create"); }
    }
    [HttpGet("cancel/{id:int}")][Authorize(Roles="Passenger")]
    public async Task<IActionResult> CancelForm(int id)
    {
        var request=await db.PassengerRideRequests.AsNoTracking().SingleOrDefaultAsync(r=>r.Id==id && r.PassengerId==Uid);
        return request==null?NotFound():View("Cancel",request);
    }
    [HttpPost("cancel/{id:int}")][ValidateAntiForgeryToken]
    public async Task<IActionResult> Cancel(int id,string? reason)
    {
        if(Role!="Passenger")return Denied();
        reason=(reason??"").Trim();if(reason.Length is <1 or >200){TempData["Error"]="Enter a cancellation reason (1–200 characters).";return RedirectToAction(nameof(CancelForm),new{id});}
        try{
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        var request=await db.PassengerRideRequests.AsNoTracking().SingleOrDefaultAsync(r=>r.Id==id && r.PassengerId==Uid);
        if(request==null)return NotFound();
        if(request.Status=="Accepted" && request.BookingId is int bid){
            if(db.Database.IsSqlServer())await db.Database.ExecuteSqlInterpolatedAsync($"SELECT Id FROM Bookings WITH (UPDLOCK) WHERE Id={bid}");
            var booking=await db.Bookings.AsNoTracking().SingleOrDefaultAsync(b=>b.Id==bid && b.PassengerId==Uid);
            if(booking==null || booking.Status!="Confirmed" || await db.Payments.AnyAsync(p=>p.BookingId==bid && p.Status!="Void")){
                TempData["Error"]="Only unboarded rides without payment can be cancelled here.";return RedirectToAction(nameof(Index));}
            var changedBooking=await db.Bookings.Where(b=>b.Id==bid && b.PassengerId==Uid && b.Status=="Confirmed").ExecuteUpdateAsync(u=>u.SetProperty(b=>b.Status,"Cancelled"));
            if(changedBooking!=1){TempData["Error"]="The booking status changed.";return RedirectToAction(nameof(Index));}
            if(!await db.Bookings.AnyAsync(b=>b.RideOfferId==booking.RideOfferId && b.Status!="Cancelled"))
                await db.RideOffers.Where(r=>r.Id==booking.RideOfferId && r.Status=="Scheduled").ExecuteUpdateAsync(u=>u.SetProperty(r=>r.Status,"Cancelled"));
        }else if(request.Status!="Open"){TempData["Error"]="This request can no longer be cancelled.";return RedirectToAction(nameof(Index));}
        var changed=await db.PassengerRideRequests.Where(r=>r.Id==id && r.PassengerId==Uid && r.Status==request.Status).ExecuteUpdateAsync(u=>u.SetProperty(r=>r.Status,"Cancelled").SetProperty(r=>r.CancellationReason,reason).SetProperty(r=>r.CancelledAt,(DateTime?)DateTime.UtcNow));
        if(changed!=1){TempData["Error"]="This request was already changed.";return RedirectToAction(nameof(Index));}
        db.RideRequestActivities.Add(new RideRequestActivity{PassengerId=Uid,RequestId=id,Action="Cancelled",Detail=reason});
        var recipients=await db.RideAlerts.Where(a=>a.RideRequestId==id && a.Kind=="Request" && a.ReadUtc==null).Select(a=>a.RecipientId).ToListAsync();
        await db.RideAlerts.Where(a=>a.RideRequestId==id&&a.Kind=="Request"&&a.ReadUtc==null).ExecuteUpdateAsync(a=>a.SetProperty(x=>x.ReadUtc,(DateTime?)DateTime.UtcNow));
        if(request.AcceptedDriverId is int driver){db.RideAlerts.Add(RideAlertDelivery.New(driver,request.BookingId.HasValue?-request.BookingId.Value:id,"RideCancelled",User.Identity?.Name??"Passenger","Passenger cancelled the ride before boarding."));recipients.Add(driver);}
        await db.SaveChangesAsync();await tx.CommitAsync();await delivery.Changed(recipients.Distinct());
        TempData["Toast"]="Ride cancelled.";
        }catch(Exception ex) when(ex is DbUpdateException or System.Data.Common.DbException){TempData["Error"]="The request changed or could not be cancelled. Please refresh.";}
        return RedirectToAction(nameof(Index));
    }
    [HttpGet("activity")][Authorize(Roles="Passenger")]
    public async Task<IActionResult> Activity(string? actionType,int page=1)
    {
        if(Uid<=0 || Role!="Passenger")return Forbid();
        var query=db.RideRequestActivities.AsNoTracking().Where(a=>a.PassengerId==Uid);
        if(actionType is "Created" or "Updated" or "Cancelled" or "Deleted")query=query.Where(a=>a.Action==actionType);else actionType="All";
        var pages=Math.Max(1,(await query.CountAsync()+11)/12);page=Math.Clamp(page,1,pages);
        ViewBag.ActionType=actionType;ViewBag.Page=page;ViewBag.Pages=pages;
        return View(await query.OrderByDescending(a=>a.Id).Skip((page-1)*12).Take(12).ToListAsync());
    }
    [Authorize(Roles="Passenger")][HttpGet("details/{id:int}")]
    public async Task<IActionResult> Details(int id)
    {
        if(Uid<=0)return Forbid();
        var row=await (from b in db.Bookings.AsNoTracking() join r in db.RideOffers.AsNoTracking() on b.RideOfferId equals r.Id join d in db.Users.AsNoTracking() on r.DriverId equals d.Id where b.Id==id&&b.PassengerId==Uid select new PassengerRideCentreRow{Booking=b,Ride=r,DriverName=d.FullName}).SingleOrDefaultAsync();
        if(row==null)return NotFound();
        row.Request=await db.PassengerRideRequests.AsNoTracking().Where(r=>r.BookingId==id&&r.PassengerId==Uid).FirstOrDefaultAsync();
        row.Payment=await db.Payments.AsNoTracking().Where(x=>x.BookingId==id&&x.Status!="Void").OrderByDescending(x=>x.Status=="Paid").ThenByDescending(x=>x.Id).FirstOrDefaultAsync();
        row.Vehicle=await db.Vehicles.AsNoTracking().SingleOrDefaultAsync(v=>v.Id==row.Ride!.VehicleId);
        var arrival=await db.RideAlerts.AsNoTracking().Where(a=>a.RecipientId==Uid&&a.RideRequestId==-id&&a.Kind=="Arrived").OrderBy(a=>a.CreatedUtc).Select(a=>(DateTime?)a.CreatedUtc).FirstOrDefaultAsync();
        row.Arrived=arrival.HasValue;ViewBag.Arrival=arrival;
        row.Status=PassengerRideCentreRow.ResolveStatus(row.Request?.Status,row.Booking!.Status,row.Paid,row.Payment?.Status=="Pending",row.Arrived,false);
        if(row.Booking.Status=="Completed" && row.Payment?.Status is ("Rejected" or "Disputed"))row.Status="Payment Needs Attention";
        return View(row);
    }
    // Physical deletion is limited to never-accepted, cancelled requests owned by the passenger.
    [Authorize(Roles="Passenger")][HttpPost("delete/{id:int}")][ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteCancelled(int id)
    {
        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
            var request = await db.PassengerRideRequests.AsNoTracking().SingleOrDefaultAsync(q=>q.Id==id && q.PassengerId==Uid);
            if(request==null)return NotFound();
            if(request.Status!="Cancelled" || request.BookingId.HasValue || request.AcceptedDriverId.HasValue ||
                await db.RideAlerts.AnyAsync(a=>a.RideRequestId==id && a.Kind!="Request"))
            {
                TempData["Error"]="Only cancelled, never-accepted requests without linked trip activity can be deleted.";
                return RedirectToAction(nameof(Index));
            }
            var recipients=await db.RideAlerts.Where(a=>a.RideRequestId==id && a.Kind=="Request").Select(a=>a.RecipientId).Distinct().ToListAsync();
            var removed=await db.PassengerRideRequests.Where(q=>q.Id==id && q.PassengerId==Uid && q.Status=="Cancelled" && q.BookingId==null && q.AcceptedDriverId==null).ExecuteDeleteAsync();
            if(removed!=1){TempData["Error"]="The request changed. Refresh and try again.";return RedirectToAction(nameof(Index));}
            db.RideRequestActivities.Add(new RideRequestActivity{PassengerId=Uid,RequestId=id,Action="Deleted",Detail="Never-accepted cancelled request removed."});
            await db.SaveChangesAsync();
            // Keep notification history, but prevent obsolete links to a deleted request.
            var readAt=DateTime.UtcNow;
            await db.RideAlerts.Where(a=>a.RideRequestId==id && a.Kind=="Request")
                .ExecuteUpdateAsync(u=>u.SetProperty(a=>a.Kind,"RequestRemoved").SetProperty(a=>a.ReadUtc,a=>a.ReadUtc ?? readAt));
            await tx.CommitAsync();
            await delivery.Changed(recipients);
            TempData["Toast"]="Cancelled ride request deleted.";
        }
        catch(Exception ex) when(ex is DbUpdateException or System.Data.Common.DbException)
        {TempData["Error"]="The request could not be deleted. Linked records or another operation may prevent deletion.";}
        return RedirectToAction(nameof(Index));
    }
    [HttpPost("accept/{id:int}")][ValidateAntiForgeryToken]
    public async Task<IActionResult> Accept(int id,int vehicleId)
    {
        if(Role!="Driver")return Denied();
        var user=await db.Users.AsNoTracking().FirstOrDefaultAsync(x=>x.Id==Uid && x.Status=="Active" && x.Role=="Driver" && x.AcceptingRideRequests);
        var vehicle=await VehicleEligibility.Query(db,RideTiming.Now.Date).AsNoTracking().FirstOrDefaultAsync(v=>v.Id==vehicleId && v.OwnerId==Uid);
        if(user==null||vehicle==null){TempData["Error"]="Switch Online on your dashboard and select a vehicle with valid documents.";return RedirectToAction(nameof(Index));}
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
                if (ownBooking.HasValue) return Redirect($"/live-trip/{ownBooking.Value}");
            }
            var now=RideTiming.Now;
            if(request==null || request.PassengerId==Uid || (request.IsImmediate ? request.Departure<now.AddMinutes(-RideTiming.ImmediateMinutes) : request.Departure<=now) || request.Seats>vehicle.PassengerCapacity){TempData["Error"]="Request unavailable or your vehicle has insufficient seats.";return RedirectToAction(nameof(Index));}
            if(await OutstandingFare.Has(db,request.PassengerId)){TempData["Error"]="This passenger has an outstanding fare. The request cannot be accepted until payment is confirmed.";return RedirectToAction(nameof(Index));}
            // Use actual route estimates and a 15 minute pickup buffer; don't accept another overlapping commitment.
            var departure = request.IsImmediate ? now : request.Departure;
            var existing = await (from b in db.Bookings.AsNoTracking() join r in db.RideOffers on b.RideOfferId equals r.Id
                where r.Status=="Scheduled" && (r.DriverId==Uid || r.VehicleId==vehicleId || b.PassengerId==request.PassengerId)
                && (b.Status=="Confirmed" || b.Status=="Boarded" || b.Status=="Requested")
                select new {r.Departure,b.Status, Duration=db.PassengerRideRequests.Where(q=>q.BookingId==b.Id).Select(q=>q.EstimatedDurationSeconds).FirstOrDefault()}).ToListAsync();
            var unbooked=await db.RideOffers.AsNoTracking().Where(r=>r.Status=="Scheduled" && (r.DriverId==Uid || r.VehicleId==vehicleId) && !db.Bookings.Any(b=>b.RideOfferId==r.Id && b.Status!="Cancelled")).Select(r=>r.Departure).ToListAsync();
            if(unbooked.Any(d=>RideTiming.Overlaps(departure,request.EstimatedDurationSeconds,d,null)) || existing.Any(x=>(x.Status=="Boarded" && departure<=now.AddMinutes(RideTiming.BufferMinutes)) || RideTiming.Overlaps(departure,request.EstimatedDurationSeconds,x.Departure,x.Duration)))
            {TempData["Error"]="This ride overlaps an existing driver, vehicle or passenger booking (including pickup buffer).";return RedirectToAction(nameof(Index));}
            if(!await VehicleEligibility.Query(db,departure.Date).AnyAsync(v=>v.Id==vehicleId&&v.OwnerId==Uid&&v.PassengerCapacity>=request.Seats))
            {TempData["Error"]="Vehicle is inactive, unverified or its documents expire before departure.";return RedirectToAction(nameof(Index));}
            var ride=new RideOffer{DriverId=Uid,VehicleId=vehicleId,Origin=request.Origin,Destination=request.Destination,Departure=departure,SeatsOffered=request.Seats,EstimatedTripCost=request.TotalFare,Status="Scheduled"};
            db.RideOffers.Add(ride);await db.SaveChangesAsync();
            var booking=new Booking{RideOfferId=ride.Id,PassengerId=request.PassengerId,Seats=request.Seats,PickupPoint=request.Origin,Status="Confirmed",TotalFare=request.TotalFare};
            db.Bookings.Add(booking);await db.SaveChangesAsync();
            request.Departure=departure;request.Status="Accepted";request.AcceptedDriverId=Uid;request.BookingId=booking.Id;
            db.RideAlerts.Add(RideAlertDelivery.New(request.PassengerId, id, "Accepted", user.FullName, "Your driver accepted your ride request."));
            await db.SaveChangesAsync();
            var recipients = await db.RideAlerts.Where(a => a.RideRequestId == id && a.ReadUtc == null)
                .Select(a => a.RecipientId).Distinct().ToListAsync();
            await transaction.CommitAsync();
            await delivery.Changed(recipients);
            return Redirect($"/live-trip/{booking.Id}");
        }
        catch(DbUpdateException){TempData["Error"]="The request has already been accepted or could not be saved. Please refresh.";}
        catch(System.Data.Common.DbException){TempData["Error"]="Another operation may have changed this request. Please refresh.";}
        return RedirectToAction(nameof(Index));
    }
}
