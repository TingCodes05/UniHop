using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using UniHop.Data;
using UniHop.Models;
using UniHop.Services;

namespace UniHop.Controllers;
[Authorize(Roles="Driver,Admin")]
[Route("vehicle-centre")]
[ResponseCache(NoStore=true, Location=ResponseCacheLocation.None)]
public sealed class VehicleCentreController(UniHopDb db, DriverDocumentStore store, RideAlertDelivery delivery, ILogger<VehicleCentreController> logger):Controller
{
    private int Uid=>int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier),out var id)?id:0;
    private bool Admin=>User.IsInRole("Admin");
    private IQueryable<Vehicle> Own()=>db.Vehicles.Where(v=>Admin||v.OwnerId==Uid);
    private static readonly string[] Kinds=["Photo","VOC","Insurance","RoadTax"];
    private static string Kind(int id,string kind)=>$"Vehicle{kind}_{id}";
    private IActionResult Fail(string msg,string path="/vehicle-centre"){TempData["Error"]=msg;return Redirect(path);}
    private async Task<bool> InUse(int id)=>await db.RideOffers.AnyAsync(r=>r.VehicleId==id&&r.Status=="Scheduled") || await db.Bookings.AnyAsync(b=>(b.Status=="Confirmed"||b.Status=="Boarded")&&db.RideOffers.Any(r=>r.Id==b.RideOfferId&&r.VehicleId==id));
    private async Task<VehicleCentreVm> Build(List<Vehicle> vehicles)
    {
        var owners=vehicles.Select(v=>v.OwnerId).Distinct().ToList();
        var apps=await db.DriverApplications.AsNoTracking().Where(a=>owners.Contains(a.DriverId)).ToListAsync();
        var users=await db.Users.AsNoTracking().Where(u=>owners.Contains(u.Id)).ToDictionaryAsync(u=>u.Id);
        var docs=await db.DriverDocuments.AsNoTracking().Where(d=>owners.Contains(d.DriverId)).ToListAsync();
        var eligible=(await VehicleEligibility.Query(db,FinancePeriod.Today).Where(v=>owners.Contains(v.OwnerId)).Select(v=>v.Id).ToListAsync()).ToHashSet();
        return new VehicleCentreVm{Rows=vehicles.Select(v=>{
            var a=apps.FirstOrDefault(x=>x.DriverId==v.OwnerId);var primary=a?.VehicleId==v.Id;
            var u=users.GetValueOrDefault(v.OwnerId);
            var names=Kinds.Where(k=>docs.Any(d=>d.DriverId==v.OwnerId&&(d.Kind==Kind(v.Id,k)||(primary&&d.Kind==Legacy(k)))&&store.TryGetFile(d.StorageKey,out _))).ToHashSet();
            return new VehicleCentreRow{Vehicle=v,Owner=u?.FullName??"Driver",Primary=primary,Default=u?.DefaultVehicleId==v.Id,Eligible=eligible.Contains(v.Id),LicenceExpiry=a?.LicenceExpiry,Status=v.VerificationStatus??(primary&&u?.Status=="Active"?"Approved":"Unverified"),Documents=names};
        }).ToList()};
    }
    private static string Legacy(string kind)=>kind switch{"Photo"=>"CarPhoto","VOC"=>"VehicleRegistrationCard",_=>kind};
    private async Task<DriverDocument?> FindDoc(Vehicle v,string kind)
    {
        var row=await db.DriverDocuments.AsNoTracking().FirstOrDefaultAsync(d=>d.DriverId==v.OwnerId&&d.Kind==Kind(v.Id,kind));
        if(row==null&&await db.DriverApplications.AnyAsync(a=>a.DriverId==v.OwnerId&&a.VehicleId==v.Id))
            row=await db.DriverDocuments.AsNoTracking().FirstOrDefaultAsync(d=>d.DriverId==v.OwnerId&&d.Kind==Legacy(kind));
        return row;
    }
    private IActionResult FileResult(string key,string mime,bool download=false)
    {
        if(!store.TryGetFile(key,out var path))return NotFound();
        Response.Headers["X-Content-Type-Options"]="nosniff";Response.Headers["Cache-Control"]="private, no-store";
        Response.Headers["Content-Security-Policy"]="default-src 'none'; sandbox";
        return PhysicalFile(path,mime,download||mime=="application/pdf"?"vehicle-document"+Path.GetExtension(path):null);
    }
    [HttpGet("")]
    public async Task<IActionResult> Index(string? q,string? filter)
    {
        var vm=await Build(await Own().AsNoTracking().OrderByDescending(v=>v.Id).ToListAsync());
        vm.Total=vm.Rows.Count;vm.Active=vm.Rows.Count(r=>r.Eligible);vm.Valid=vm.Rows.Sum(r=>new[]{r.Vehicle.InsuranceExpiry,r.Vehicle.RoadTaxExpiry}.Count(d=>d.Date>=FinancePeriod.Today));vm.Expiring=vm.Rows.Sum(r=>new[]{r.Vehicle.InsuranceExpiry,r.Vehicle.RoadTaxExpiry}.Count(d=>d.Date<=FinancePeriod.Today.AddDays(30)));vm.Pending=vm.Rows.Count(r=>r.Status=="Pending"||r.Vehicle.PendingRenewalKind!=null);
        vm.Search=(q??"").Trim();if(vm.Search.Length>100)vm.Search=vm.Search[..100];vm.Filter=filter is "Pending" or "Eligible" or "Attention" or "Inactive"?filter:"All";
        vm.Rows=vm.Rows.Where(r=>(vm.Search==""||$"{r.Owner} {r.Vehicle.PlateNumber} {r.Vehicle.Make} {r.Vehicle.Model}".Contains(vm.Search,StringComparison.OrdinalIgnoreCase))&&(vm.Filter switch{"Pending"=>r.Status=="Pending"||r.Vehicle.PendingRenewalKind!=null,"Eligible"=>r.Eligible,"Attention"=>!r.Eligible||r.Vehicle.InsuranceExpiry.Date<=FinancePeriod.Today.AddDays(30)||r.Vehicle.RoadTaxExpiry.Date<=FinancePeriod.Today.AddDays(30),"Inactive"=>r.Vehicle.IsDisabled,_=>true})).ToList();
        return View(vm);
    }
    [HttpGet("details/{id:int}")]
    public async Task<IActionResult> Details(int id)
    {
        var v=await Own().AsNoTracking().SingleOrDefaultAsync(x=>x.Id==id);if(v==null)return NotFound();
        var row=(await Build([v])).Rows[0];
        var evidence=new List<string>();foreach(var kind in Kinds){var d=await FindDoc(v,kind);if(d!=null)evidence.Add(d.StorageKey);}row.Version=string.Join("|",evidence);
        var prefix=$"Vehicle #{id}: ";row.History=await db.AdminActivities.AsNoTracking().Where(a=>a.TargetId==v.OwnerId&&a.Action.StartsWith(prefix)).OrderByDescending(a=>a.Id).Take(50).ToListAsync();
        return View(row);
    }
    [HttpGet("add")][Authorize(Roles="Driver")]
    public IActionResult Add()=>View("Edit",new VehicleEditVm());
    [HttpGet("edit/{id:int}")][Authorize(Roles="Driver")]
    public async Task<IActionResult> Edit(int id)
    {
        var v=await Own().AsNoTracking().SingleOrDefaultAsync(x=>x.Id==id);if(v==null)return NotFound();
        var row=(await Build([v])).Rows[0];return View(new VehicleEditVm{Id=v.Id,PlateNumber=v.PlateNumber,Make=v.Make,Model=v.Model,Colour=v.Colour,PassengerCapacity=v.PassengerCapacity,InsuranceExpiry=v.InsuranceExpiry,RoadTaxExpiry=v.RoadTaxExpiry,Primary=row.Primary,Resubmit=!row.Primary&&(row.Status is "Rejected" or "Unverified"),Status=row.Status});
    }
    [HttpPost("save")][Authorize(Roles="Driver")][ValidateAntiForgeryToken][RequestSizeLimit(23L*1024*1024)]
    public async Task<IActionResult> Save(VehicleEditVm form,IFormFile? photo,IFormFile? voc,IFormFile? insurance,IFormFile? roadTax)
    {
        var back=form.Id==0?"/vehicle-centre/add":$"/vehicle-centre/edit/{form.Id}";
        form.PlateNumber=(form.PlateNumber??"").Trim().ToUpperInvariant();form.Make=(form.Make??"").Trim();form.Model=(form.Model??"").Trim();form.Colour=(form.Colour??"").Trim();
        if(!System.Text.RegularExpressions.Regex.IsMatch(form.PlateNumber,@"^[A-Z0-9][A-Z0-9 -]{1,15}$")||form.Make.Length is <1 or >60||form.Model.Length is <1 or >70||form.Colour.Length>35||form.PassengerCapacity is <1 or >10)return Fail("Enter valid vehicle details and 1–7 passenger seats.",back);
        var newKeys=new List<string>();var oldKeys=new List<string>();
        try{
            await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
            var user=await db.Users.SingleOrDefaultAsync(u=>u.Id==Uid&&u.Role=="Driver"&&u.Status=="Active");
            var app=await db.DriverApplications.SingleOrDefaultAsync(a=>a.DriverId==Uid);
            if(user==null||app==null)return Fail("An approved driver account is required.",back);
            var v=form.Id==0?new Vehicle{OwnerId=Uid}:await db.Vehicles.SingleOrDefaultAsync(x=>x.Id==form.Id&&x.OwnerId==Uid);
            if(v==null)return NotFound();
            bool primary=form.Id!=0&&app.VehicleId==v.Id;
            bool submit=form.Id==0||(!primary&&(v.VerificationStatus==null||v.VerificationStatus=="Rejected"));
            if(form.Id!=0&&await InUse(v.Id))return Fail("Vehicle is assigned to an unfinished ride. Finish or cancel it first.",back);
            if(!submit&&photo==null)return Fail("Choose a vehicle photo to update.",back);
            if(!submit&&v.VerificationStatus=="Pending")return Fail("Wait for the current verification decision.",back);
            if(!submit&&(form.PlateNumber!=v.PlateNumber||form.Make!=v.Make||form.Model!=v.Model||form.Colour!=v.Colour||form.PassengerCapacity!=v.PassengerCapacity))return Fail("Approved vehicle identity and capacity are locked. Contact Admin for corrections.",back);
            if(await db.Vehicles.AnyAsync(x=>x.Id!=v.Id&&x.PlateNumber==form.PlateNumber))return Fail("Plate number already registered.",back);
            if(submit){
                if(form.Colour.Length==0||form.PassengerCapacity>7)return Fail("Enter colour and 1–7 passenger seats.",back);
                if(form.InsuranceExpiry.Date<=FinancePeriod.Today||form.RoadTaxExpiry.Date<=FinancePeriod.Today)return Fail("Both document expiry dates must be in the future.",back);
                v.PlateNumber=form.PlateNumber;v.Make=form.Make;v.Model=form.Model;v.Colour=form.Colour;v.PassengerCapacity=form.PassengerCapacity;v.InsuranceExpiry=form.InsuranceExpiry.Date;v.RoadTaxExpiry=form.RoadTaxExpiry.Date;v.VerificationStatus="Pending";v.VerificationReason=null;
                if(form.Id==0){db.Vehicles.Add(v);await db.SaveChangesAsync();}
            }
            var files=new[]{("Photo",photo),("VOC",voc),("Insurance",insurance),("RoadTax",roadTax)};
            foreach(var (kind,file) in files){
                if(!submit&&(kind!="Photo"||file==null))continue;
                var checkedFile=await store.ValidateAsync(file,kind=="Photo");if(checkedFile.Error!=null||checkedFile.Bytes==null||checkedFile.Extension==null||checkedFile.Mime==null){foreach(var k in newKeys)Cleanup(k);return Fail($"{kind}: {checkedFile.Error??"Invalid upload."}",back);}
                var key=await store.SaveAsync(checkedFile.Bytes,checkedFile.Extension);newKeys.Add(key);
                var doc=await db.DriverDocuments.SingleOrDefaultAsync(d=>d.DriverId==Uid&&d.Kind==Kind(v.Id,kind));
                if(doc==null){doc=new DriverDocument{DriverId=Uid,Kind=Kind(v.Id,kind)};db.DriverDocuments.Add(doc);}else oldKeys.Add(doc.StorageKey);
                doc.StorageKey=key;doc.ContentType=checkedFile.Mime;doc.UploadedAt=DateTime.UtcNow;
            }
            if(submit)db.AdminActivities.Add(new AdminActivity{ActorId=Uid,TargetId=Uid,Action=$"Vehicle #{v.Id}: verification submitted"});
            await db.SaveChangesAsync();await tx.CommitAsync();
            foreach(var key in oldKeys)Cleanup(key);TempData["Toast"]=submit?"Vehicle submitted for Admin verification.":"Vehicle photo updated.";
            return Redirect($"/vehicle-centre/details/{v.Id}");
        }catch(Exception ex)when(ex is IOException or UnauthorizedAccessException or DbUpdateException or System.Data.Common.DbException){foreach(var k in newKeys)Cleanup(k);logger.LogWarning(ex,"Vehicle save failed");return Fail("Vehicle was not saved. Please try again.",back);}
    }
    [HttpGet("document/{id:int}/{kind}")]
    public async Task<IActionResult> Document(int id,string kind)
    {
        if(!Kinds.Contains(kind))return NotFound();var v=await Own().AsNoTracking().SingleOrDefaultAsync(x=>x.Id==id);if(v==null)return NotFound();var doc=await FindDoc(v,kind);return doc==null?NotFound():FileResult(doc.StorageKey,doc.ContentType);
    }
    [HttpGet("trip-photo/{bookingId:int}")][AllowAnonymous]
    public async Task<IActionResult> TripPhoto(int bookingId)
    {
        // Override the class role restriction only to support authenticated assigned passengers.
        if(User.Identity?.IsAuthenticated!=true||!User.IsInRole("Passenger")||Uid<=0)return Forbid();
        var v=await (from b in db.Bookings.AsNoTracking() join r in db.RideOffers on b.RideOfferId equals r.Id join car in db.Vehicles on r.VehicleId equals car.Id where b.Id==bookingId&&b.PassengerId==Uid&&b.Status!="Cancelled" select car).SingleOrDefaultAsync();
        if(v==null)return NotFound();var doc=await FindDoc(v,"Photo");return doc==null||!doc.ContentType.StartsWith("image/")?NotFound():FileResult(doc.StorageKey,doc.ContentType);
    }
    [HttpPost("default/{id:int}")][Authorize(Roles="Driver")][ValidateAntiForgeryToken]
    public async Task<IActionResult> SetDefault(int id)
    {
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        if(!await VehicleEligibility.Query(db,FinancePeriod.Today).AnyAsync(v=>v.Id==id&&v.OwnerId==Uid))return Fail("Select an eligible vehicle.");
        await db.Users.Where(u=>u.Id==Uid).ExecuteUpdateAsync(s=>s.SetProperty(u=>u.DefaultVehicleId,(int?)id));await tx.CommitAsync();TempData["Toast"]="Default vehicle updated.";return Redirect("/vehicle-centre");
    }
    [HttpPost("status/{id:int}")][ValidateAntiForgeryToken]
    public async Task<IActionResult> Status(int id,bool disabled)
    {
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        var v=await Own().SingleOrDefaultAsync(x=>x.Id==id);if(v==null)return NotFound();
        if(!Admin&&v.IsDisabled&&!disabled&&await db.AdminActivities.AnyAsync(a=>a.TargetId==v.OwnerId&&a.Action==$"Vehicle #{id}: disabled by Admin")){
            var last=await db.AdminActivities.Where(a=>a.TargetId==v.OwnerId&&(a.Action==$"Vehicle #{id}: disabled by Admin"||a.Action==$"Vehicle #{id}: enabled by Admin")).OrderByDescending(a=>a.Id).FirstOrDefaultAsync();if(last?.Action.EndsWith("disabled by Admin")==true)return Fail("Admin must restore this vehicle.");}
        if(disabled&&await InUse(id))return Fail("Finish or cancel assigned rides before deactivating this vehicle.");
        if(!disabled){var today=FinancePeriod.Today;if(!await db.Users.AnyAsync(u=>u.Id==v.OwnerId&&u.Role=="Driver"&&u.Status=="Active")||v.InsuranceExpiry.Date<today||v.RoadTaxExpiry.Date<today||!await db.DriverApplications.AnyAsync(a=>a.DriverId==v.OwnerId&&a.LicenceExpiry.Date>=today&&(v.VerificationStatus=="Approved"||(v.VerificationStatus==null&&a.VehicleId==id))))return Fail("Verification and current documents are required before activation.");}
        v.IsDisabled=disabled;if(disabled){var u=await db.Users.FindAsync(v.OwnerId);if(u?.DefaultVehicleId==id)u.DefaultVehicleId=null;}
        db.AdminActivities.Add(new AdminActivity{ActorId=Uid,TargetId=v.OwnerId,Action=$"Vehicle #{id}: {(disabled?"disabled":"enabled")} by {(Admin?"Admin":"Driver")}"});await db.SaveChangesAsync();await tx.CommitAsync();TempData["Toast"]="Vehicle availability updated.";return Redirect("/vehicle-centre");
    }
    [HttpPost("verify/{id:int}")][Authorize(Roles="Admin")][ValidateAntiForgeryToken]
    public async Task<IActionResult> Verify(int id,string decision,string? reason,string? version,bool inspected=false)
    {
        if(decision is not ("approve" or "reject"))return BadRequest();if(decision=="approve"&&!inspected)return Fail("Confirm that you inspected the evidence first.");reason=(reason??"").Trim();if(decision=="reject"&&(reason.Length is <3 or >180))return Fail("Enter a rejection reason (3–180 characters).",$"/vehicle-centre/details/{id}");
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);var v=await db.Vehicles.SingleOrDefaultAsync(x=>x.Id==id&&x.VerificationStatus=="Pending");if(v==null)return Fail("Vehicle is no longer pending.");
        var docs=new List<DriverDocument>();foreach(var k in Kinds){var d=await FindDoc(v,k);if(d!=null)docs.Add(d);}
        if(version!=string.Join("|",docs.Select(d=>d.StorageKey)))return Fail("Evidence changed; reopen the verification page.");
        if(decision=="approve"&&(docs.Count!=4||docs.Any(d=>!store.TryGetFile(d.StorageKey,out _))||v.InsuranceExpiry.Date<=FinancePeriod.Today||v.RoadTaxExpiry.Date<=FinancePeriod.Today||!await db.DriverApplications.AnyAsync(a=>a.DriverId==v.OwnerId&&a.LicenceExpiry.Date>=FinancePeriod.Today)||!await db.Users.AnyAsync(u=>u.Id==v.OwnerId&&u.Role=="Driver"&&u.Status=="Active")))return Fail("Review all four documents, driver status and current expiry dates.");
        v.VerificationStatus=decision=="approve"?"Approved":"Rejected";v.VerificationReason=decision=="reject"?reason:null;await Record(v,$"verification {v.VerificationStatus.ToLowerInvariant()}"+(decision=="reject"?": "+reason:""));await tx.CommitAsync();await delivery.Changed(new[]{v.OwnerId});TempData["Toast"]="Verification decision saved.";return Redirect($"/vehicle-centre/details/{id}");
    }
    [HttpPost("renew/{id:int}")][Authorize(Roles="Driver")][ValidateAntiForgeryToken][RequestSizeLimit(6L*1024*1024)]
    public async Task<IActionResult> Renew(int id,string kind,DateTime expiry,IFormFile? document)
    {
        var back=$"/vehicle-centre/details/{id}";if(kind is not ("Insurance" or "RoadTax")||expiry.Date<=FinancePeriod.Today)return Fail("Select a document and future expiry date.",back);
        var file=await store.ValidateAsync(document,false);if(file.Error!=null||file.Bytes==null||file.Extension==null||file.Mime==null)return Fail(file.Error??"Invalid document.",back);string? key=null;
        try{await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);var v=await Own().SingleOrDefaultAsync(x=>x.Id==id&&x.VerificationStatus=="Approved"&&x.PendingRenewalKind==null);if(v==null||await db.DriverApplications.AnyAsync(a=>a.VehicleId==id))return Fail("Use Document Renewal for your registration vehicle; only one renewal per additional vehicle is allowed.",back);
        key=await store.SaveAsync(file.Bytes,file.Extension);v.PendingRenewalKind=kind;v.PendingRenewalExpiry=expiry.Date;v.PendingRenewalKey=key;v.PendingRenewalMime=file.Mime;db.AdminActivities.Add(new AdminActivity{ActorId=Uid,TargetId=Uid,Action=$"Vehicle #{id}: {kind} renewal submitted"});await db.SaveChangesAsync();await tx.CommitAsync();TempData["Toast"]="Renewal submitted; current approved dates remain unchanged.";return Redirect(back);}catch(Exception ex)when(ex is IOException or UnauthorizedAccessException or DbUpdateException or System.Data.Common.DbException){if(key!=null)Cleanup(key);logger.LogWarning(ex,"Renewal save failed");return Fail("Renewal not saved.",back);}
    }
    [HttpGet("renewal-evidence/{id:int}")]
    public async Task<IActionResult> RenewalEvidence(int id){var v=await Own().AsNoTracking().SingleOrDefaultAsync(x=>x.Id==id);return v?.PendingRenewalKey==null||v.PendingRenewalMime==null?NotFound():FileResult(v.PendingRenewalKey,v.PendingRenewalMime);}
    [HttpPost("renewal-decision/{id:int}")][Authorize(Roles="Admin")][ValidateAntiForgeryToken]
    public async Task<IActionResult> RenewalDecision(int id,string decision,string? reason,string? version,bool inspected=false)
    {
        var back=$"/vehicle-centre/details/{id}";if(decision is not ("approve" or "reject"))return BadRequest();if(decision=="approve"&&!inspected)return Fail("Confirm that you inspected the evidence first.");reason=(reason??"").Trim();if(decision=="reject"&&(reason.Length is <3 or >180))return Fail("Enter rejection reason (3–180 characters).",back);
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);var v=await db.Vehicles.SingleOrDefaultAsync(x=>x.Id==id);if(v==null||v.PendingRenewalKind is not ("Insurance" or "RoadTax")||v.PendingRenewalKey==null||v.PendingRenewalKey!=version)return Fail("Renewal changed or is no longer pending.",back);
        var kind=v.PendingRenewalKind;string? obsolete=v.PendingRenewalKey;
        if(decision=="approve"){
            if(v.PendingRenewalExpiry==null||v.PendingRenewalExpiry.Value.Date<=FinancePeriod.Today||v.PendingRenewalMime==null||!store.TryGetFile(v.PendingRenewalKey,out _))return Fail("Check evidence and expiry first.",back);
            var d=await db.DriverDocuments.SingleOrDefaultAsync(x=>x.DriverId==v.OwnerId&&x.Kind==Kind(id,kind));obsolete=d?.StorageKey;if(d==null){d=new DriverDocument{DriverId=v.OwnerId,Kind=Kind(id,kind)};db.DriverDocuments.Add(d);}d.StorageKey=v.PendingRenewalKey;d.ContentType=v.PendingRenewalMime;d.UploadedAt=DateTime.UtcNow;
            if(kind=="Insurance")v.InsuranceExpiry=v.PendingRenewalExpiry.Value.Date;else v.RoadTaxExpiry=v.PendingRenewalExpiry.Value.Date;
        }
        v.PendingRenewalKind=null;v.PendingRenewalExpiry=null;v.PendingRenewalKey=null;v.PendingRenewalMime=null;await Record(v,$"{kind} renewal {(decision=="approve"?"approved":"rejected: "+reason)}");await tx.CommitAsync();if(obsolete!=null)Cleanup(obsolete);await delivery.Changed(new[]{v.OwnerId});TempData["Toast"]="Renewal decision saved.";return Redirect(back);
    }
    private async Task Record(Vehicle v,string action){db.AdminActivities.Add(new AdminActivity{ActorId=Uid,TargetId=v.OwnerId,Action=$"Vehicle #{v.Id}: {action}"});db.RideAlerts.Add(RideAlertDelivery.New(v.OwnerId,0,"DocExpiry","UniHop",$"{v.PlateNumber}: {action}"));await db.SaveChangesAsync();}
    private void Cleanup(string key){try{store.DeleteIfExists(key);}catch(Exception ex)when(ex is IOException or UnauthorizedAccessException){logger.LogWarning(ex,"Vehicle upload cleanup failed");}}
}
