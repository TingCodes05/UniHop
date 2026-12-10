using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using UniHop.Services;
using UniHop.Data;
using UniHop.Models;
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
    public async Task<IActionResult> Index(string module, bool upcoming = false, bool legacy = false, string? tab = null, string? q = null, string? method = null, int page = 1, string? type = null, string? sort = null, DateTime? from = null, DateTime? to = null)
    {
        if(module.Equals("rewards",StringComparison.OrdinalIgnoreCase)) return RedirectToAction("Index", "CampusRewards");
        if(module.Equals("reviews",StringComparison.OrdinalIgnoreCase) && (!legacy || Role!="Driver"))return Redirect("/ride-ratings");
        // Older driver dashboards and bookmarks pointed at the management list.
        if (Role == "Driver" && string.Equals(module, "rides", StringComparison.OrdinalIgnoreCase))
            return RedirectToAction(nameof(Index), new { module = "bookings", upcoming = true });
        if (!ModuleService.CanSee(module, Role)) return Denied();
        if (module=="vehicles") return Redirect("/vehicle-centre");
        if (Role == "Passenger" && module.Equals("bookings", StringComparison.OrdinalIgnoreCase))
        {
            if(Uid<=0)return Forbid();
            Response.Headers["Cache-Control"]="private, no-store";
            return View("~/Views/RideRequests/PassengerCentre.cshtml", await PassengerRideCentre.Load(db,Uid,true,tab,q,type,sort,from,to,page));
        }
        if (Role == "Passenger" && module.Equals("payments", StringComparison.OrdinalIgnoreCase))
            return RedirectToAction("Index", "PassengerPayments", new { q, method, status = tab, from, to, page });
        if (Role == "Driver" && module.Equals("payments", StringComparison.OrdinalIgnoreCase))
            return await DriverPayments(tab, q, method, page);
        return View("~/Views/Modules/Index.cshtml", service.List(module, Uid, Role, upcoming));
    }
    private async Task<IActionResult> DriverPayments(string? tab, string? q, string? method, int page)
    {
        if (Uid <= 0) return Forbid();
        Response.Headers["Cache-Control"] = "private, no-store";
        var uid = Uid;
        // Scope at the database before exposing passenger or financial information.
        var records = await (from p in db.Payments.AsNoTracking()
                             join b in db.Bookings.AsNoTracking() on p.BookingId equals b.Id
                             join r in db.RideOffers.AsNoTracking() on b.RideOfferId equals r.Id
                             join u in db.Users.AsNoTracking() on b.PassengerId equals u.Id
                             where r.DriverId == uid
                             select new DriverPaymentConfirmationRow
                             {
                                 Id = p.Id, BookingId = b.Id, PassengerId = u.Id, Passenger = u.FullName,
                                 Pickup = b.PickupPoint == "" ? r.Origin : b.PickupPoint, Destination = r.Destination,
                                 BookingStatus = b.Status, Fare = b.TotalFare, Amount = p.Amount,
                                 Method = p.Method, Status = p.Status, RecordedAt = p.RecordedAt, ConfirmedAt=p.ConfirmedAt, CorrectionNote=p.CorrectionNote,
                                 HasReference = p.Reference != null && p.Reference.Trim() != "",
                                 OtherPaid = db.Payments.Any(other => other.BookingId == b.Id && other.Id != p.Id && other.Status == "Paid")
                             }).ToListAsync();
        var pending = records.Where(x => x.Status == "Pending").ToList();
        var paid = records.Where(x => x.Status == "Paid").ToList();
        var history = records.Where(x => x.Status != "Pending").ToList();
        tab = tab == "history" ? "history" : "pending";
        method = method is "Cash" or "UniHop QR" or "Other" ? method : "All";
        q = (q ?? "").Trim();
        if (q.Length > 150) q = q[..150];
        var filtered = (tab == "history" ? history : pending)
            .Where(x => (method == "All" || (method == "Other" ? x.Method is not ("Cash" or "UniHop QR") : x.Method == method)) &&
                (q.Length == 0 || $"P-{x.Id} B-{x.BookingId} {x.Passenger} {x.Pickup} {x.Destination} {x.Method} {x.Status}".Contains(q, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(x => x.RecordedAt).ThenByDescending(x => x.Id).ToList();
        const int pageSize = 8;
        var pageCount = Math.Max(1, (int)Math.Ceiling(filtered.Count / (double)pageSize));
        page = Math.Clamp(page, 1, pageCount);
        return View("~/Views/Modules/DriverPayments.cshtml", new DriverPaymentConfirmationVm
        {
            Rows = filtered.Skip((page - 1) * pageSize).Take(pageSize).ToList(), Tab = tab, Search = q, Method = method,
            Page = page, PageCount = pageCount, MatchingCount = filtered.Count,
            PendingCount = pending.Count, ReadyCount = pending.Count(x => x.CanConfirm), HistoryCount = history.Count,
            PendingAmount = pending.Sum(x => x.Amount), PaidCash = paid.Where(x => x.Method == "Cash").Sum(x => x.Amount),
            PaidQrShare = paid.Where(x => x.Method == "UniHop QR").Sum(x => CommissionCalculator.DriverShare(x.Amount))
        });
    }
    [HttpGet("export")]
    public IActionResult Export(string module, bool upcoming = false)
    {
        if(module.Equals("rewards",StringComparison.OrdinalIgnoreCase)) return RedirectToAction("Export", "CampusRewards");
        if (Role == "Passenger" && module.Equals("payments", StringComparison.OrdinalIgnoreCase))
            return RedirectToAction("Export", "PassengerPayments");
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
    public async Task<IActionResult> Create(string module)
    {
        if(Role=="Passenger" && module=="bookings" && await OutstandingFare.Has(db,Uid))return Redirect("/outstanding-payments");
        if(module.Equals("rewards",StringComparison.OrdinalIgnoreCase)) return Role=="Admin"?Redirect("/campus-rewards/reward/edit"):Denied();
        if(module=="vehicles")return Role=="Driver"?Redirect("/vehicle-centre/add"):Denied();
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
        if(Role=="Passenger" && module=="bookings" && await OutstandingFare.Has(db,Uid))return Redirect("/outstanding-payments");
        if(module.Equals("rewards",StringComparison.OrdinalIgnoreCase)) return Denied();
        if(module=="vehicles")return Denied();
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
        if(module.Equals("rewards",StringComparison.OrdinalIgnoreCase)) return Role=="Admin"?Redirect($"/campus-rewards/reward/edit/{id}"):Denied();
        if(module=="vehicles")return Redirect($"/vehicle-centre/edit/{id}");
        if(module.Equals("reviews",StringComparison.OrdinalIgnoreCase)&&Role=="Passenger")return Redirect("/ride-ratings");
        if(!service.CanAccess(module,id,Uid,Role,true))return Denied();
        return View("~/Views/Modules/Form.cshtml",service.Form(module,id,Uid,Role));
    }
    [HttpPost("edit/{id:int}")][ValidateAntiForgeryToken]
    public async Task<IActionResult> EditPost(string module,int id)
    {
        if(module.Equals("rewards",StringComparison.OrdinalIgnoreCase)) return Denied();
        if(module=="vehicles")return Denied();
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
        if(module=="vehicles")return Redirect($"/vehicle-centre/details/{id}");
        if(Role=="Passenger" && module.Equals("payments",StringComparison.OrdinalIgnoreCase))
            return RedirectToAction("Details", "PassengerPayments", new { id });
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
        if(module.Equals("rewards",StringComparison.OrdinalIgnoreCase)) return Denied();
        if(module=="vehicles")return Redirect($"/vehicle-centre/details/{id}");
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
        if(module.Equals("rewards",StringComparison.OrdinalIgnoreCase)) return Denied();
        if(module=="vehicles")return Denied();
        if (module == "reviews" || (Role == "Admin" && module == "vehicles"))
            return Denied();

        if (!service.CanAccess(module, id, Uid, Role, true))
            return Denied();

        var result = await service.Delete(module, id, Uid, Role);

        TempData[result.ok ? "Toast" : "Error"] = result.message;

        return Redirect("/m/" + module);
    }
}
