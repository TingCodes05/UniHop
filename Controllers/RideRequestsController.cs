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
public sealed class RideRequestsController(UniHopDb db, GoogleRouteFareService fareService):Controller
{
    private int Uid => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id)?id:0;
    private string Role => User.FindFirstValue(ClaimTypes.Role)??"";
    private IActionResult Denied()=>RedirectToAction("Denied","Home");
    [HttpGet("")]
    public async Task<IActionResult> Index()
    {
        if(Role is not ("Passenger" or "Driver" or "Admin"))return Denied();
        var requests=db.PassengerRideRequests.AsNoTracking().AsQueryable();
        if(Role=="Passenger")requests=requests.Where(x=>x.PassengerId==Uid);
        else if(Role=="Driver")requests=requests.Where(x=>x.Status=="Open" || x.AcceptedDriverId==Uid);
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
        // Phone numbers are disclosed only to the driver who accepted that request.
        ViewBag.ContactPhones=Role=="Driver" ? await db.PassengerRideRequests.AsNoTracking()
            .Where(r=>r.AcceptedDriverId==Uid && r.Status=="Accepted")
            .Join(db.Users.AsNoTracking(), r=>r.PassengerId, u=>u.Id, (r,u)=>new {r.Id,u.Phone})
            .ToDictionaryAsync(x=>x.Id,x=>x.Phone) : new Dictionary<int,string>();
        return View(await requests.OrderByDescending(x=>x.CreatedAt).Take(200).ToListAsync());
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
        return RedirectToAction(nameof(BookingNavigation), new { bookingId = bookingId.Value });
    }

    [Authorize(Roles = "Driver,Passenger")]
    [HttpGet("navigation/booking/{bookingId:int}")]
    public async Task<IActionResult> BookingNavigation(int bookingId)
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
        if (trip == null) return NotFound();

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(HttpContext.RequestAborted);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        var points = await Task.WhenAll(
            fareService.NavigationPointAsync(trip.Pickup, timeout.Token),
            fareService.NavigationPointAsync(trip.Destination, timeout.Token));
        trip.PickupPoint = points[0];
        trip.DestinationPoint = points[1];
        return View("Navigate", trip);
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
        var parts = s.Split(',', StringSplitOptions.TrimEntries);
        if (parts.Length != 2 ||
            !double.TryParse(parts[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var lat) ||
            !double.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var lon)) return false;
        double x = (lon - 116.12928d) * 111320d * Math.Cos(6.02849d * Math.PI / 180d);
        double y = (lat - 6.02849d) * 111320d;
        return x*x + y*y <= 350d*350d;
    }
    [HttpPost("new")][ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(string origin,string destination,DateTime departure,int seats)
    {
        if(Role!="Passenger")return Denied();
        origin=(origin??"").Trim();destination=(destination??"").Trim();
        ViewBag.Origin = origin;
        ViewBag.Destination = destination;
        ViewBag.Departure = departure == default ? "" : departure.ToString("yyyy-MM-ddTHH:mm");
        ViewBag.Seats = seats;
        string? error = null;
        if (origin.Length is < 3 or > 110) error = "Please select a valid pickup location.";
        else if (destination.Length is < 3 or > 110) error = "Please select a valid destination.";
        else if (origin.Equals(destination, StringComparison.OrdinalIgnoreCase)) error = "Pickup and destination must be different locations.";
        else if (!IsCampus(origin) && !IsCampus(destination)) error = "Pickup or destination must be TAR UMT Sabah Branch.";
        else if (departure == default) error = "Please select a departure date and time.";
        else if (departure <= DateTime.Now) error = "Please select a future departure date and time.";
        else if (seats is < 1 or > 7) error = "Passenger seats must be between 1 and 7.";
        if (error != null) { ViewBag.Error=error; return View(); }
        try
        {
            var quote=await fareService.Quote(origin,destination,seats);
            db.PassengerRideRequests.Add(new PassengerRideRequest {PassengerId=Uid,Origin=origin,Destination=destination,Departure=departure,Seats=seats,TotalFare=quote.TotalFare,Status="Open"});
            await db.SaveChangesAsync();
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
        ViewBag.Origin = request.Origin;
        ViewBag.Destination = request.Destination;
        ViewBag.Departure = request.Departure.ToString("yyyy-MM-ddTHH:mm");
        ViewBag.Seats = request.Seats;
        return View("Create");
    }
    [HttpPost("edit/{id:int}")][ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, string origin, string destination, DateTime departure, int seats)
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
        string? error = null;
        if (origin.Length is < 3 or > 110) error = "Please select a valid pickup location.";
        else if (destination.Length is < 3 or > 110) error = "Please select a valid destination.";
        else if (origin.Equals(destination, StringComparison.OrdinalIgnoreCase)) error = "Pickup and destination must be different.";
        else if (!IsCampus(origin) && !IsCampus(destination)) error = "Pickup or destination must be TAR UMT Sabah Branch.";
        else if (departure <= DateTime.Now) error = "Please select a future departure time.";
        else if (seats is < 1 or > 7) error = "Passenger seats must be between 1 and 7.";
        if (error != null) { ViewBag.Error = error; return View("Create"); }
        try
        {
            var quote = await fareService.Quote(origin, destination, seats);
            // Recheck current state before committing to prevent overwriting an accepted request.
            await db.Entry(request).ReloadAsync();
            if (request.Status != "Open")
            {
                TempData["Error"] = "A driver has already accepted this request. Changes were not saved.";
                return RedirectToAction(nameof(Index));
            }
            request.Origin = origin; request.Destination = destination;
            request.Departure = departure; request.Seats = seats;
            request.TotalFare = quote.TotalFare;
            await db.SaveChangesAsync();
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
        request.Status="Cancelled";await db.SaveChangesAsync();return RedirectToAction(nameof(Index));
    }
    [HttpPost("accept/{id:int}")][ValidateAntiForgeryToken]
    public async Task<IActionResult> Accept(int id,int vehicleId)
    {
        if(Role!="Driver")return Denied();
        var user=await db.Users.AsNoTracking().FirstOrDefaultAsync(x=>x.Id==Uid && x.Status=="Active" && x.Role=="Driver");
        var vehicle=await db.Vehicles.AsNoTracking().FirstOrDefaultAsync(v=>v.Id==vehicleId && v.OwnerId==Uid && v.InsuranceExpiry.Date>=DateTime.Today && v.RoadTaxExpiry.Date>=DateTime.Today);
        if(user==null||vehicle==null){TempData["Error"]="An active driver with valid vehicle documents is required.";return RedirectToAction(nameof(Index));}
        if(!await db.DriverApplications.AnyAsync(a=>a.DriverId==Uid && a.VehicleId==vehicleId && a.LicenceExpiry.Date>=DateTime.Today)) {TempData["Error"]="Driver application approval is required.";return RedirectToAction(nameof(Index));}
        await using var transaction=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        try
        {
            var request=await db.PassengerRideRequests.FirstOrDefaultAsync(x=>x.Id==id && x.Status=="Open");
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
            await db.SaveChangesAsync();await transaction.CommitAsync();
            TempData["Toast"]="Ride accepted. Passenger booking is now Confirmed.";
        }
        catch(DbUpdateException){TempData["Error"]="The request has already been accepted or could not be saved. Please refresh.";}
        catch(Microsoft.Data.Sqlite.SqliteException){TempData["Error"]="Another driver may have accepted this request. Please refresh.";}
        return RedirectToAction(nameof(Index));
    }
}
