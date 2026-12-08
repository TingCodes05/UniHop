using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace UniHop.Controllers;

[AllowAnonymous]
[ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
public sealed class SystemStatusController : Controller
{
    // No database queries here: this page also works when the database is unavailable.
    public IActionResult Index(int code=404)
    {
        code=code is >=400 and <=599 ? code : 500;
        Response.StatusCode=code;
        return View("Index",code);
    }
    public IActionResult Failure()
    {
        if(!Request.Headers.Accept.ToString().Contains("text/html",StringComparison.OrdinalIgnoreCase))
            return Problem(title:"Something went wrong. Please try again.",statusCode:500);
        return Index(500);
    }
}
