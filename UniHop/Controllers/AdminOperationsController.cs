using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using UniHop.Data;
using UniHop.Models;
using UniHop.Services;
namespace UniHop.Controllers;

[Authorize(Roles="Admin")]
[ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
public sealed class AdminOperationsController(UniHopDb db, WalletWithdrawalService withdrawals):Controller
{
    public async Task<IActionResult> Index(string? period)
    {
        var today=FinancePeriod.Today; var threshold=today.AddDays(30);
        var key=period is "today" or "month" ? period : "week";
        var selected=FinancePeriod.Resolve(key,null,null);
        var dayStart=today.AddHours(-8); var dayEnd=dayStart.AddDays(1);
        var rangeStart=selected.Start.AddHours(-8); var rangeEnd=today.AddDays(1).AddHours(-8);
        var weekStart=today.AddDays(-6); var weekUtc=weekStart.AddHours(-8);
        var vehicles=await db.Vehicles.AsNoTracking().ToListAsync();
        var apps=await db.DriverApplications.AsNoTracking().ToListAsync();
        var report=await FinanceReports.Build(db,null,new FinancePeriod("all",new DateTime(2000,1,1),today),null);
        var periodPayments=report.Rows.Where(p=>p.RecordedAt>=rangeStart && p.RecordedAt<rangeEnd).ToList();
        var bookings=await db.Bookings.AsNoTracking().Where(b=>b.BookedAt>=(weekUtc<rangeStart?weekUtc:rangeStart)&&b.BookedAt<dayEnd).Select(b=>new{b.BookedAt,b.Status}).ToListAsync();
        var cohort=bookings.Where(b=>b.BookedAt>=rangeStart).ToList();
        var allStatuses=await db.Bookings.AsNoTracking().GroupBy(b=>b.Status).Select(g=>new{Status=g.Key,Count=g.Count()}).ToListAsync();
        int Count(string s)=>allStatuses.Where(x=>x.Status==s).Sum(x=>x.Count);
        var statuses=new List<PhaseSixCount>{new("Completed",Count("Completed"),"#a64b7b"),new("Confirmed",Count("Confirmed"),"#d99dc0"),new("Boarded",Count("Boarded"),"#ad83d0"),new("Cancelled",Count("Cancelled"),"#85858d")};
        foreach(var s in allStatuses.Where(x=>x.Status is not ("Completed" or "Confirmed" or "Boarded" or "Cancelled"))) statuses.Add(new(s.Status,s.Count,"#b99964"));
        var events=new List<PhaseSixEvent>();
        foreach(var a in await db.AdminActivities.AsNoTracking().OrderByDescending(a=>a.CreatedUtc).Take(8).ToListAsync()) events.Add(new("Admin activity",a.Action,a.CreatedUtc,"activity","/AdminOperations/Activity"));
        foreach(var a in await db.DriverApplications.AsNoTracking().OrderByDescending(a=>a.SubmittedAt).Take(8).ToListAsync()) events.Add(new("Driver application submitted",$"Driver #{a.DriverId}",a.SubmittedAt,"user-check","/Account/DriverApprovals"));
        foreach(var b in await db.Bookings.AsNoTracking().Where(b=>b.Status=="Completed"&&b.CompletedUtc!=null).OrderByDescending(b=>b.CompletedUtc).Take(8).ToListAsync()) events.Add(new("Ride completed",$"Booking #{b.Id}",b.CompletedUtc!.Value,"check","/m/bookings/view/"+b.Id));
        foreach(var p in report.Rows.Take(8)) events.Add(new("Paid trip record",$"Payment #{p.PaymentId} · {p.Method} · RM {p.Gross:N2}",p.RecordedAt,"payment","/m/payments/view/"+p.PaymentId));
        foreach(var u in await db.Users.AsNoTracking().OrderByDescending(u=>u.JoinedAt).Take(8).Select(u=>new{u.Id,u.Role,u.JoinedAt}).ToListAsync()) events.Add(new("New registration",$"{u.Role} · User #{u.Id}",u.JoinedAt,"users","/m/users/view/"+u.Id));
        if(db.Database.IsSqlite()||db.Database.IsSqlServer())
        {
            try
            {
                foreach(var w in withdrawals.GetRequests().OrderByDescending(w=>w.ProcessedAt??w.RequestedAt).Take(6))
                    events.Add(new("Withdrawal record",$"Withdrawal #{w.Id} · {w.DisplayStatus} · RM {w.Amount:N2}",w.ProcessedAt??w.RequestedAt,"wallet","/AdminWithdrawals"));
            }
            catch(System.Data.Common.DbException) { /* Wallet schema may not yet be initialized; other analytics remain available. */ }
        }
        var vm=new PhaseSixAdminVm{
            Period=key,PeriodLabel=$"{selected.Start:dd MMM} – {today:dd MMM yyyy} · Malaysia time",
            Totals=new(){new("Total users",(await db.Users.CountAsync()).ToString(),"users","Registered accounts"),new("Active drivers",(await db.Users.CountAsync(u=>u.Role=="Driver"&&u.Status=="Active")).ToString(),"car","Approved active accounts"),new("Completed bookings",Count("Completed").ToString(),"check","All completed bookings"),new("Recorded commission",$"RM {report.Commission:N2}","wallet","Recorded, not bank transfers")},
            Today=new(){new("New registrations",(await db.Users.CountAsync(u=>u.JoinedAt>=dayStart&&u.JoinedAt<dayEnd)).ToString(),"users",""),new("Ride requests",(await db.PassengerRideRequests.CountAsync(q=>q.CreatedAt>=dayStart&&q.CreatedAt<dayEnd)).ToString(),"car",""),new("Completed rides",(await db.Bookings.CountAsync(b=>b.Status=="Completed"&&b.CompletedUtc>=dayStart&&b.CompletedUtc<dayEnd)).ToString(),"check",""),new("Paid trip records",report.Rows.Count(p=>p.RecordedAt>=dayStart&&p.RecordedAt<dayEnd).ToString(),"payment","")},
            Analytics=new(){new("Bookings created",cohort.Count.ToString(),"calendar",""),new("Now completed",cohort.Count(b=>b.Status=="Completed").ToString(),"check",""),new("Recorded commission",$"RM {periodPayments.Sum(p=>p.Commission):N2}","wallet",""),new("New registrations",(await db.Users.CountAsync(u=>u.JoinedAt>=rangeStart&&u.JoinedAt<rangeEnd)).ToString(),"users","")},
            Tasks=new(){new("Driver applications",await db.Users.CountAsync(u=>u.Role=="Driver"&&u.Status=="Pending"),"user-check","/Account/DriverApprovals"),new("Expiring documents",vehicles.Count(v=>v.InsuranceExpiry.Date<=threshold||v.RoadTaxExpiry.Date<=threshold||apps.Any(a=>a.VehicleId==v.Id&&a.DriverId==v.OwnerId&&a.LicenceExpiry.Date<=threshold)),"file","/Features/ExpiryAlerts"),new("Open safety reports",await db.SafetyReports.CountAsync(r=>r.Status=="Open"),"shield","/Features/Safety"),new("Pending referrals",await db.Referrals.CountAsync(r=>r.Status=="Pending"),"gift","/Features/Referrals"),new("Registration document renewals",apps.Count(a=>a.RenewalKind!=null),"file","/DocumentRenewal"),new("Vehicle verification & renewals",vehicles.Count(v=>v.VerificationStatus=="Pending"||v.PendingRenewalKind!=null),"car","/vehicle-centre?filter=Pending")},
            Days=Enumerable.Range(0,7).Select(i=>new PhaseSixDay(weekStart.AddDays(i),bookings.Count(b=>FinancePeriod.Local(b.BookedAt).Date==weekStart.AddDays(i)&&b.Status=="Completed"),bookings.Count(b=>FinancePeriod.Local(b.BookedAt).Date==weekStart.AddDays(i)&&b.Status=="Cancelled"))).ToList(),
            PendingRequests=await db.PassengerRideRequests.CountAsync(q=>q.Status=="Open"),Statuses=statuses,Payments=new(){new("UniHop QR",periodPayments.Count(p=>p.Channel=="qr"),"#a64b7b"),new("Cash",periodPayments.Count(p=>p.Channel=="cash"),"#d99dc0"),new("Other",periodPayments.Count(p=>p.Channel=="other"),"#85858d")},
            Events=events.OrderByDescending(e=>e.At).Take(6).ToList(),BookingCount=cohort.Count,CompletedCount=cohort.Count(b=>b.Status=="Completed")
        };
        return View(vm);
    }
    [HttpGet]
    public async Task<IActionResult> Search(string? q)
    {
        q=(q??"").Trim(); if(q.Length<2||q.Length>100)return Json(Array.Empty<object>());
        var term=q.ToLowerInvariant(); var numeric=term.Contains('-')?term.Split('-').Last():term.TrimStart('#');
        int.TryParse(numeric,out var id);
        var results=new List<object>();
        foreach(var u in await db.Users.AsNoTracking().Where(u=>u.FullName.ToLower().Contains(term)||u.StudentId.ToLower().Contains(term)||(id>0&&u.Id==id)).OrderBy(u=>u.Id).Take(5).Select(u=>new{u.Id,u.FullName,u.Role}).ToListAsync())results.Add(new{title=u.FullName,detail=$"User #{u.Id} · {u.Role}",url="/m/users/view/"+u.Id});
        foreach(var v in await db.Vehicles.AsNoTracking().Where(v=>v.PlateNumber.ToLower().Contains(term)||v.Make.ToLower().Contains(term)||v.Model.ToLower().Contains(term)||(id>0&&v.Id==id)).OrderBy(v=>v.Id).Take(5).ToListAsync())results.Add(new{title=v.Make+" "+v.Model,detail=v.PlateNumber,url="/m/vehicles/view/"+v.Id});
        foreach(var b in await db.Bookings.AsNoTracking().Where(b=>id>0&&b.Id==id).Take(5).ToListAsync())results.Add(new{title=$"Booking #{b.Id}",detail=b.Status,url="/m/bookings/view/"+b.Id});
        foreach(var p in await db.Payments.AsNoTracking().Where(p=>id>0&&(p.Id==id||p.BookingId==id)).Take(5).ToListAsync())results.Add(new{title=$"Payment #{p.Id}",detail=p.Status+" · "+p.Method,url="/m/payments/view/"+p.Id});
        return Json(results);
    }
    public async Task<IActionResult> Activity()
    {
        ViewBag.Actors=await db.Users.AsNoTracking().Where(u=>u.Role=="Admin"||u.Role=="Driver").ToDictionaryAsync(u=>u.Id,u=>u.FullName);
        return View(await db.AdminActivities.AsNoTracking().OrderByDescending(a=>a.Id).Take(200).ToListAsync());
    }
}
