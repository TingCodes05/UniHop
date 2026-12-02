using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace UniHop.Controllers;

/// <summary>
/// Maps JavaScript API is a browser API; the key is intentionally returned to the
/// authenticated browser. Restrict it to approved HTTP referrers and to the
/// Maps JavaScript API in Google Cloud Console.
/// </summary>
[Authorize(Roles = "Passenger,Driver,Admin")]
public class CampusMapController(IConfiguration configuration) : Controller
{
    [HttpGet]
    public IActionResult Index() => View();

    [HttpGet]
    public IActionResult Config()
    {
        Response.Headers["Cache-Control"] = "no-store";
        return Json(new { apiKey = configuration["GoogleMaps:ApiKey"] ?? "" });
    }
}
