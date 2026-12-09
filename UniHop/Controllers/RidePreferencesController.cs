using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using UniHop.Data;
using UniHop.Models;
using UniHop.Services;
namespace UniHop.Controllers;
[Authorize(Roles="Driver,Passenger")]
[Route("ride-preferences")]
public sealed class RidePreferencesController(UniHopDb db):Controller
{
    private int Uid=>int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    public sealed record Place(string Id,string Name,string Address,string? Pin);
    private static List<Place> Parse(string? json)=>string.IsNullOrEmpty(json)?new():JsonSerializer.Deserialize<List<Place>>(json)??new();
    [Authorize(Roles="Passenger")][HttpGet("places")]
    public async Task<IActionResult> Places()=>View(Parse(await db.Users.Where(u=>u.Id==Uid).Select(u=>u.FavouritePlacesJson).SingleAsync()));
    [Authorize(Roles="Passenger")][HttpGet("booking-places")][ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
    public async Task<IActionResult> BookingPlaces()
    {
        var saved=Parse(await db.Users.Where(u=>u.Id==Uid).Select(u=>u.FavouritePlacesJson).SingleAsync());
        var rows=await db.PassengerRideRequests.AsNoTracking().Where(r=>r.PassengerId==Uid).OrderByDescending(r=>r.CreatedAt).Take(20)
            .Select(r=>new {r.Origin,r.OriginPin,r.Destination,r.DestinationPin}).ToListAsync();
        var recent=rows.SelectMany(r=>new[]{new {address=r.Origin,pin=r.OriginPin},new {address=r.Destination,pin=r.DestinationPin}})
            .Where(r=>!string.IsNullOrWhiteSpace(r.address)).DistinctBy(r=>r.address,StringComparer.OrdinalIgnoreCase).Take(12).ToList();
        return Json(new {saved,recent});
    }
    [Authorize(Roles="Passenger")][HttpPost("booking-places/save")][ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveBookingPlace(string name,string address,string? pin)
    {
        name=(name??"").Trim();address=(address??"").Trim();pin=string.IsNullOrWhiteSpace(pin)?null:pin.Trim();
        if(name.Length is <1 or >45 || address.Length is <3 or >110 || (pin!=null && MapPin.Parse(pin)==null))return BadRequest(new {error="Enter a valid name and address."});
        var previous=await db.Users.Where(u=>u.Id==Uid).Select(u=>u.FavouritePlacesJson).SingleAsync();var list=Parse(previous);
        if(list.Any(x=>string.Equals(x.Address,address,StringComparison.OrdinalIgnoreCase) && x.Pin==pin))return Json(new {message="This place is already saved."});
        if(list.Count>=20)return BadRequest(new {error="You can save up to 20 favourite places."});
        list.Add(new Place(Guid.NewGuid().ToString("N"),name,address,pin));var json=JsonSerializer.Serialize(list);
        if(await db.Users.Where(u=>u.Id==Uid && u.FavouritePlacesJson==previous).ExecuteUpdateAsync(s=>s.SetProperty(u=>u.FavouritePlacesJson,json))==0)
            return Conflict(new {error="Your saved places changed elsewhere. Please retry."});
        return Json(new {message="Favourite place saved."});
    }
    [Authorize(Roles="Passenger")][HttpPost("places/save")][ValidateAntiForgeryToken]
    public async Task<IActionResult> SavePlace(string? id,string name,string address,string? pin)
    {
        name=(name??"").Trim();address=(address??"").Trim();pin=string.IsNullOrWhiteSpace(pin)?null:pin.Trim();
        if(name.Length is <1 or >45 || address.Length is <3 or >110 || (pin!=null && MapPin.Parse(pin)==null)){TempData["Error"]="Enter a valid name and address (and valid coordinates if provided).";return RedirectToAction(nameof(Places));}
        var previous=await db.Users.Where(u=>u.Id==Uid).Select(u=>u.FavouritePlacesJson).SingleAsync();var list=Parse(previous);
        var index=list.FindIndex(x=>x.Id==id);
        if(!string.IsNullOrEmpty(id) && index<0)return NotFound();
        if(index<0 && list.Count>=20){TempData["Error"]="You can save up to 20 favourite places.";return RedirectToAction(nameof(Places));}
        var item=new Place(index>=0?list[index].Id:Guid.NewGuid().ToString("N"),name,address,pin);
        if(index>=0)list[index]=item;else list.Add(item);
        var json=JsonSerializer.Serialize(list);var count=await db.Users.Where(u=>u.Id==Uid && u.FavouritePlacesJson==previous).ExecuteUpdateAsync(s=>s.SetProperty(u=>u.FavouritePlacesJson,json));
        if(count==0)TempData["Error"]="Your saved places changed elsewhere. Please retry.";return RedirectToAction(nameof(Places));
    }
    [Authorize(Roles="Passenger")][HttpPost("places/delete")][ValidateAntiForgeryToken]
    public async Task<IActionResult> DeletePlace(string id)
    {
        var previous=await db.Users.Where(u=>u.Id==Uid).Select(u=>u.FavouritePlacesJson).SingleAsync();var list=Parse(previous);
        if(list.RemoveAll(x=>x.Id==id)==0)return NotFound();var json=JsonSerializer.Serialize(list);
        if(await db.Users.Where(u=>u.Id==Uid && u.FavouritePlacesJson==previous).ExecuteUpdateAsync(s=>s.SetProperty(u=>u.FavouritePlacesJson,json))==0)TempData["Error"]="Your saved places changed elsewhere. Please retry.";
        return RedirectToAction(nameof(Places));
    }
    private IQueryable<Vehicle> Eligible(){var today=RideTiming.Now.Date;return db.Vehicles.Where(v=>v.OwnerId==Uid && v.InsuranceExpiry.Date>=today && v.RoadTaxExpiry.Date>=today && db.DriverApplications.Any(a=>a.DriverId==Uid && a.VehicleId==v.Id && a.LicenceExpiry.Date>=today));}
    [Authorize(Roles="Driver")][HttpGet("vehicle")]
    public async Task<IActionResult> Vehicle(){ViewBag.Default=await db.Users.Where(u=>u.Id==Uid).Select(u=>u.DefaultVehicleId).SingleAsync();return View(await Eligible().ToListAsync());}
    [Authorize(Roles="Driver")][HttpPost("vehicle")][ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveVehicle(int? vehicleId){if(vehicleId.HasValue && !await Eligible().AnyAsync(v=>v.Id==vehicleId.Value))return BadRequest("Select your eligible vehicle.");await db.Users.Where(u=>u.Id==Uid).ExecuteUpdateAsync(s=>s.SetProperty(u=>u.DefaultVehicleId,vehicleId));TempData["Toast"]="Default vehicle updated.";return RedirectToAction(nameof(Vehicle));}
}
