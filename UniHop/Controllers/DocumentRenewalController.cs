using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using UniHop.Data;
using UniHop.Models;
using UniHop.Services;
namespace UniHop.Controllers;
[Authorize(Roles="Driver,Admin")]
public sealed class DocumentRenewalController(UniHopDb db,DriverDocumentStore store,RideAlertDelivery delivery,ILogger<DocumentRenewalController> logger):Controller
{
    private int Uid=>int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier),out var id)?id:0;
    private bool IsAdmin=>User.IsInRole("Admin");
    [HttpGet]
    public async Task<IActionResult> Index()
    {
        if(IsAdmin)
        {
            ViewBag.Drivers=await db.Users.AsNoTracking().Where(u=>u.Role=="Driver").ToDictionaryAsync(u=>u.Id,u=>u.FullName);
            return View(await db.DriverApplications.AsNoTracking().Where(a=>a.RenewalKind!=null).OrderBy(a=>a.Id).ToListAsync());
        }
        var apps=await db.DriverApplications.AsNoTracking().Where(a=>a.DriverId==Uid).ToListAsync();
        ViewBag.Vehicle=apps.Count==0?null:await db.Vehicles.AsNoTracking().SingleOrDefaultAsync(v=>v.Id==apps[0].VehicleId&&v.OwnerId==Uid);
        return View(apps);
    }
    [HttpPost][Authorize(Roles="Driver")][ValidateAntiForgeryToken][RequestSizeLimit(6L*1024*1024)]
    public async Task<IActionResult> Submit(string kind,DateTime? expiry,IFormFile? document)
    {
        IActionResult Fail(string msg){TempData["Error"]=msg;return RedirectToAction(nameof(Index));}
        if(kind is not ("DrivingLicence" or "Insurance" or "RoadTax")||!expiry.HasValue||expiry.Value.Date<=FinancePeriod.Today)return Fail("Select a document and enter a future expiry date.");
        var file=await store.ValidateAsync(document,false);if(file.Error!=null||file.Bytes==null||file.Extension==null||file.Mime==null)return Fail(file.Error??"Invalid document.");
        string? key=null;
        try
        {
            await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
            var app=await db.DriverApplications.SingleOrDefaultAsync(a=>a.DriverId==Uid);
            if(app==null||app.RenewalKind!=null||!await db.Users.AnyAsync(u=>u.Id==Uid&&u.Role=="Driver"&&u.Status=="Active")||!await db.Vehicles.AnyAsync(v=>v.Id==app.VehicleId&&v.OwnerId==Uid))return Fail("Only an active driver with a registered application and no pending renewal can submit.");
            key=await store.SaveAsync(file.Bytes,file.Extension);db.AdminActivities.Add(new AdminActivity{ActorId=Uid,TargetId=Uid,Action=$"Vehicle #{app.VehicleId}: {DriverReview.Label(kind)} renewal submitted"});app.RenewalKind=kind;app.RenewalStorageKey=key;app.RenewalMime=file.Mime;app.RenewalExpiry=expiry.Value.Date;
            await db.SaveChangesAsync();await tx.CommitAsync();
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or DbUpdateException or InvalidOperationException)
        {logger.LogWarning(ex,"Document renewal submit failed");if(key!=null)Cleanup(key);return Fail("Renewal was not saved. Try again.");}
        TempData["Toast"]="Renewal submitted. The current approved expiry date remains unchanged until Admin review.";return RedirectToAction(nameof(Index));
    }
    [HttpGet][ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
    public async Task<IActionResult> Evidence(int id)
    {
        var app=await db.DriverApplications.AsNoTracking().SingleOrDefaultAsync(a=>a.Id==id);
        if(app==null||(!IsAdmin&&app.DriverId!=Uid)||app.RenewalStorageKey==null||app.RenewalMime==null||!store.TryGetFile(app.RenewalStorageKey,out var path))return NotFound();
        Response.Headers["X-Content-Type-Options"]="nosniff";Response.Headers["Cache-Control"]="private, no-store";Response.Headers["Content-Security-Policy"]="default-src 'none'; sandbox";
        return PhysicalFile(path,app.RenewalMime,app.RenewalMime=="application/pdf"?"renewal.pdf":null);
    }
    [HttpPost][Authorize(Roles="Admin")][ValidateAntiForgeryToken]
    public async Task<IActionResult> Decide(int id,string decision,string? version,string? reason)
    {
        IActionResult Fail(string msg){TempData["Error"]=msg;return RedirectToAction(nameof(Index));}
        if(decision is not ("approve" or "reject"))return BadRequest();
        reason=(reason??"").Trim();if(decision=="reject"&&(reason.Length<3||reason.Length>180))return Fail("Enter a reason (3–180 characters).");
        string? obsolete=null;int driverId;
        await using(var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable))
        {
            var app=await db.DriverApplications.SingleOrDefaultAsync(a=>a.Id==id);
            if(app==null||app.RenewalKind is not ("DrivingLicence" or "Insurance" or "RoadTax")||app.RenewalStorageKey==null||app.RenewalMime==null||app.RenewalStorageKey!=version)return Fail("Renewal is no longer pending or has changed.");
            driverId=app.DriverId;var kind=app.RenewalKind;
            if(decision=="approve")
            {
                var vehicle=await db.Vehicles.SingleOrDefaultAsync(v=>v.Id==app.VehicleId&&v.OwnerId==driverId);
                if(vehicle==null||!app.RenewalExpiry.HasValue||app.RenewalExpiry.Value.Date<=FinancePeriod.Today||!store.TryGetFile(app.RenewalStorageKey,out _))return Fail("Check the uploaded evidence and expiry date before approval.");
                var doc=await db.DriverDocuments.SingleOrDefaultAsync(d=>d.DriverId==driverId&&d.Kind==kind);
                if(doc==null){doc=new DriverDocument{DriverId=driverId,Kind=kind};db.DriverDocuments.Add(doc);}else obsolete=doc.StorageKey;
                doc.StorageKey=app.RenewalStorageKey;doc.ContentType=app.RenewalMime;doc.UploadedAt=DateTime.UtcNow;
                if(kind=="DrivingLicence")app.LicenceExpiry=app.RenewalExpiry.Value.Date;else if(kind=="Insurance")vehicle.InsuranceExpiry=app.RenewalExpiry.Value.Date;else vehicle.RoadTaxExpiry=app.RenewalExpiry.Value.Date;
                var review=DriverReview.Read(app);review[kind]=doc.StorageKey;app.ReviewJson=System.Text.Json.JsonSerializer.Serialize(review);
            }
            else obsolete=app.RenewalStorageKey;
            app.RenewalKind=null;app.RenewalStorageKey=null;app.RenewalMime=null;app.RenewalExpiry=null;
            db.AdminActivities.Add(new AdminActivity{ActorId=Uid,TargetId=driverId,Action=$"Vehicle #{app.VehicleId}: "+DriverReview.Label(kind)+" renewal "+(decision=="approve"?"approved":"rejected: "+reason)});
            db.RideAlerts.Add(RideAlertDelivery.New(driverId,0,"DocExpiry","UniHop",DriverReview.Label(kind)+(decision=="approve"?" renewal approved.":" renewal rejected: "+reason)));
            await db.SaveChangesAsync();await tx.CommitAsync();
        }
        if(obsolete!=null)Cleanup(obsolete);await delivery.Changed(new[]{driverId});
        TempData["Toast"]="Renewal decision recorded.";return RedirectToAction(nameof(Index));
    }
    private void Cleanup(string key){try{store.DeleteIfExists(key);}catch(IOException ex){logger.LogWarning(ex,"Old renewal upload cleanup failed");}catch(UnauthorizedAccessException ex){logger.LogWarning(ex,"Old renewal upload cleanup failed");}}
}
