using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using UniHop.Services;

namespace UniHop.Controllers;

[Authorize(Roles="Passenger,Driver,Admin")]
[Route("FareQuote")]
public sealed class FareQuoteController(GoogleRouteFareService service) : Controller
{
    [HttpPost("")][ValidateAntiForgeryToken]
    public async Task<IActionResult> GetFare(string origin,string destination,int payers)
    {
        try{return Json(await service.Quote(origin,destination,payers));}
        catch(InvalidOperationException e){return BadRequest(new {error=e.Message});}
        catch(HttpRequestException){return StatusCode(502,new {error="Free route service is unavailable. Please try again."});}
    }
}
