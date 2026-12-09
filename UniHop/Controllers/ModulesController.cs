using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using UniHop.Services;
using UniHop.Data;
using Microsoft.EntityFrameworkCore;

namespace UniHop.Controllers;
[Authorize]
[Route("m/{module}")]
public class ModulesController(ModuleService service, UniHopDb db, RideAlertDelivery delivery):Controller
{
    private int Uid=>int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier),out var n)?n:0;
    private string Role=>User.FindFirstValue(ClaimTypes.Role)??"Passenger";
    private IActionResult Denied()=>RedirectToAction("Denied","Home");
    [HttpGet("")]
    public IActionResult Index(string module, bool upcoming = false, bool legacy = false)
    {
        if(module.Equals("reviews",StringComparison.OrdinalIgnoreCase) && (!legacy || Role!="Driver"))return Redirect("/ride-ratings");
        // Older driver dashboards and bookmarks pointed at the management list.
        if (Role == "Driver" && string.Equals(module, "rides", StringComparison.OrdinalIgnoreCase))
            return RedirectToAction(nameof(Index), new { module = "bookings", upcoming = true });
        if (!ModuleService.CanSee(module, Role)) return Denied();
        return View("~/Views/Modules/Index.cshtml", service.List(module, Uid, Role, upcoming));
    }
    [HttpGet("export")]
    public IActionResult Export(string module, bool upcoming = false)
    {
        // Export the same role-scoped rows visible in the module list.
        // Reviews remain an administrator-only export to protect private feedback.
        if ((module.Equals("reviews", StringComparison.OrdinalIgnoreCase) && Role != "Admin")
            || !ModuleService.CanSee(module, Role))
        {
            return Denied();
        }

        var data = service.List(module, Uid, Role, upcoming);

        string Escape(string value)
        {
            var safe = value ?? "";
            // Avoid CSV formula injection when opened in spreadsheet applications.
            if (safe.Length > 0 && "=+-@\t\r".Contains(safe[0])) safe = "'" + safe;
            return "\"" + safe.Replace("\"", "\"\"") + "\"";
        }

        var csv = new StringBuilder();

        csv.AppendLine(string.Join(",", data.Headers.Select(Escape)));

        foreach (var row in data.Rows)
        {
            csv.AppendLine(string.Join(",", row.Cells.Select(Escape)));
        }

        return File(
            new UTF8Encoding(true).GetBytes(csv.ToString()),
            "text/csv",
            module + "-records.csv"
        );
    }
    [HttpGet("create")]
    public IActionResult Create(string module)
    {
        if(module.Equals("reviews",StringComparison.OrdinalIgnoreCase)&&Role=="Passenger")return Redirect("/ride-ratings");
        if(string.Equals(module,"users",StringComparison.OrdinalIgnoreCase))return Denied();
        if(!ModuleService.CanEdit(module,Role))return Denied();
        if((Role=="Admin" || Role=="Driver") && module=="rides")return Denied();
        // Passenger must select an actual eligible ride first, as in a ride-booking flow.
        int? selectedRideId=null;
        if(module=="bookings" && Role=="Passenger")
        {
            if(!int.TryParse(Request.Query["rideId"].ToString(),out var rideId) || !service.CanBookRide(rideId))
            {
                TempData["Error"]="Choose an available ride from Find a Ride before booking.";
                return Redirect("/Home/Explore");
            }
            selectedRideId=rideId;
        }
        var model=service.Form(module,null,Uid,Role,selectedRideId:selectedRideId);
        if(module=="payments" && int.TryParse(Request.Query["bookingId"].ToString(),out var bookingId))
        {
            if(!service.CanAccess("bookings",bookingId,Uid,Role))return Denied();
            var f=model.Fields.FirstOrDefault(x=>x.Name=="BookingId");
            if(f!=null)f.Value=bookingId.ToString();
        }
        return View("~/Views/Modules/Form.cshtml",model);
    }
    [HttpPost("create")][ValidateAntiForgeryToken]
    public async Task<IActionResult> CreatePost(string module)
    {
        if(module.Equals("reviews",StringComparison.OrdinalIgnoreCase)&&Role=="Passenger")return Redirect("/ride-ratings");
        if(string.Equals(module,"users",StringComparison.OrdinalIgnoreCase))return Denied();
        if(!ModuleService.CanEdit(module,Role))return Denied();
        if((Role=="Admin" || Role=="Driver") && module=="rides")return Denied();
        var saved=await service.Save(module,null,Request.Form,Uid,Role);
        if(saved.ok){TempData["Toast"]=saved.message;return Redirect("/m/"+module);}
        var model=service.Form(module,null,Uid,Role,
            selectedRideId:module=="bookings"&&int.TryParse(Request.Form["RideOfferId"].ToString(),out var failedRideId)?failedRideId:null);
        model.Error=saved.message;
        foreach(var field in model.Fields)if(Request.Form.ContainsKey(field.Name))field.Value=Request.Form[field.Name].ToString();
        return View("~/Views/Modules/Form.cshtml",model);
    }
    [HttpGet("edit/{id:int}")]
    public IActionResult Edit(string module,int id)
    {
        if(module.Equals("reviews",StringComparison.OrdinalIgnoreCase)&&Role=="Passenger")return Redirect("/ride-ratings");
        if(!service.CanAccess(module,id,Uid,Role,true))return Denied();
        return View("~/Views/Modules/Form.cshtml",service.Form(module,id,Uid,Role));
    }
    [HttpPost("edit/{id:int}")][ValidateAntiForgeryToken]
    public async Task<IActionResult> EditPost(string module,int id)
    {
        if(module.Equals("reviews",StringComparison.OrdinalIgnoreCase)&&Role=="Passenger")return Redirect("/ride-ratings");
        if(!service.CanAccess(module,id,Uid,Role,true))return Denied();
        var saved=await service.Save(module,id,Request.Form,Uid,Role);
        if(saved.ok){TempData["Toast"]=saved.message;return Redirect("/m/"+module);}
        var model=service.Form(module,id,Uid,Role);model.Error=saved.message;
        foreach(var field in model.Fields)if(Request.Form.ContainsKey(field.Name))field.Value=Request.Form[field.Name].ToString();
        return View("~/Views/Modules/Form.cshtml",model);
    }
    [HttpGet("view/{id:int}")]
    public IActionResult Details(string module,int id)
    {
        if(!service.CanAccess(module,id,Uid,Role))return Denied();
        return View("~/Views/Modules/Form.cshtml",service.Form(module,id,Uid,Role,true));
    }
    [HttpPost("paid/{id:int}")][ValidateAntiForgeryToken]
    public async Task<IActionResult> MarkPaid(string module,int id)
    {
        if(module!="payments")return NotFound();
        if(Role!="Admin")return Denied();
        var result=await service.MarkPaymentPaid(id,Uid,Role);
        if(result.ok)await SmartRideAlerts.Payment(db,delivery,id,User.Identity?.Name??"UniHop");
        TempData[result.ok?"Toast":"Error"]=result.message;
        return Redirect("/m/payments");
    }
    [HttpPost("accept/{id:int}")][ValidateAntiForgeryToken]
    public async Task<IActionResult> AcceptBooking(string module,int id)
        => await BookingTransition(module,id,"accept");
    [HttpPost("reject/{id:int}")][ValidateAntiForgeryToken]
    public async Task<IActionResult> RejectBooking(string module,int id)
        => await BookingTransition(module,id,"reject");
    [HttpPost("board/{id:int}")][ValidateAntiForgeryToken]
    public async Task<IActionResult> BoardBooking(string module,int id)
        => await BookingTransition(module,id,"board");
    private async Task<IActionResult> BookingTransition(string module,int id,string action)
    {
        if(module!="bookings")return NotFound();
        var result=await service.DriverBookingAction(id,Uid,Role,action);
        if(result.ok)await SmartRideAlerts.Booking(db,delivery,id,action=="board"?"Boarded":action=="accept"?"BookingAccepted":"BookingRejected",User.Identity?.Name??"Driver",result.message,"passenger");
        if (Role == "Driver" && (action == "accept" || action == "board"))
        {
            var expected = action == "accept" ? "Confirmed" : "Boarded";
            var onThisLeg = result.ok || await (from b in db.Bookings join r in db.RideOffers on b.RideOfferId equals r.Id
                                                 where b.Id == id && b.Status == expected && r.DriverId == Uid
                                                 select b.Id).AnyAsync();
            if (onThisLeg)
                return RedirectToAction(nameof(RideRequestsController.BookingNavigation), "RideRequests", new { bookingId = id, launch = true });
        }
        TempData[result.ok ? "Toast" : "Error"] = result.message;
        return Redirect("/m/bookings");
    }

    [HttpPost("dropoff/{id:int}")][ValidateAntiForgeryToken]
    public async Task<IActionResult> CompleteDropoff(string module,int id)
    {
        if(module!="bookings")return NotFound();
        var result=await service.DriverCompleteDropoff(id,Uid,Role);
        if(result.ok)await SmartRideAlerts.Booking(db,delivery,id,"TripCompleted",User.Identity?.Name??"Driver","The trip has been completed. View your trip summary.","both");
        TempData[result.ok?"Toast":"Error"]=result.message;
        return Redirect("/m/bookings");
    }

    [HttpPost("confirmtransfer/{id:int}")][ValidateAntiForgeryToken]
    public async Task<IActionResult> ConfirmTransfer(string module,int id)
    {
        if(module!="payments")return NotFound();
        var result=await service.DriverConfirmTransfer(id,Uid,Role);
        if(result.ok)await SmartRideAlerts.Payment(db,delivery,id,User.Identity?.Name??"UniHop");
        TempData[result.ok?"Toast":"Error"]=result.message;
        return Redirect("/m/payments");
    }

    [HttpPost("confirmcash/{id:int}")][ValidateAntiForgeryToken]
    public async Task<IActionResult> ConfirmCash(string module,int id)
    {
        if(module!="payments")return NotFound();
        var result=await service.DriverConfirmCash(id,Uid,Role);
        if(result.ok)await SmartRideAlerts.Payment(db,delivery,id,User.Identity?.Name??"UniHop");
        TempData[result.ok?"Toast":"Error"]=result.message;
        return Redirect("/m/payments");
    }
    [HttpPost("complete/{id:int}")][ValidateAntiForgeryToken]
    public async Task<IActionResult> Complete(string module,int id)
    {
        if(module!="rides")return NotFound();
        var boarded=await db.Bookings.AsNoTracking().Where(b=>b.RideOfferId==id && b.Status=="Boarded").Select(b=>b.Id).ToListAsync();
        var result=await service.CompleteRide(id,Uid,Role);
        if(result.ok)foreach(var booking in boarded)await SmartRideAlerts.Booking(db,delivery,booking,"TripCompleted",User.Identity?.Name??"UniHop","The trip has been completed. View your trip summary.","both");
        TempData[result.ok?"Toast":"Error"]=result.message;
        return Redirect("/m/rides");
    }
    [HttpGet("account-status/{id:int}/{operation}")]
    public async Task<IActionResult> ConfirmAccountStatus(string module,int id,string operation)
    {
        if(module!="users")return NotFound();
        if(Role!="Admin" || id==Uid)return Denied();
        if(operation is not ("block" or "unblock"))return NotFound();
        var account=await db.Users.AsNoTracking().FirstOrDefaultAsync(u=>u.Id==id);
        var expected=operation=="block"?"Active":"Suspended";
        if(account==null || account.Status!=expected)
        {
            TempData["Error"]="User not found or account status has changed. Refresh the list and try again.";
            return Redirect("/m/users");
        }
        ViewData["AccountOperation"]=operation;
        return View("~/Views/Modules/AccountStatus.cshtml",account);
    }

    [HttpPost("account-status/{id:int}/{operation}")][ValidateAntiForgeryToken]
    public async Task<IActionResult> ChangeAccountStatus(string module,int id,string operation)
    {
        if(module!="users")return NotFound();
        if(Role!="Admin" || id==Uid)return Denied();
        if(operation is not ("block" or "unblock"))return NotFound();
        var result=await service.SetUserBlocked(id,Uid,Role,operation=="block");
        TempData[result.ok?"Toast":"Error"]=result.message;
        return Redirect("/m/users");
    }

    [HttpGet("delete/{id:int}")]
    public IActionResult Delete(string module, int id)
    {
        if(module=="users")return RedirectToAction(nameof(ConfirmAccountStatus),new {module,id,operation="block"});
        if (module == "reviews" || (Role == "Admin" && module == "vehicles"))
            return Denied();

        if (!service.CanAccess(module, id, Uid, Role, true))
            return Denied();

        return View("~/Views/Modules/Delete.cshtml",
            service.Form(module, id, Uid, Role, true));
    }
    [HttpPost("delete/{id:int}")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeletePost(string module, int id)
    {
        if (module == "reviews" || (Role == "Admin" && module == "vehicles"))
            return Denied();

        if (!service.CanAccess(module, id, Uid, Role, true))
            return Denied();

        var result = await service.Delete(module, id, Uid, Role);

        TempData[result.ok ? "Toast" : "Error"] = result.message;

        return Redirect("/m/" + module);
    }
}
