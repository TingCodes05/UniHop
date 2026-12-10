using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using UniHop.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Mvc;
using UniHop.Data;
using UniHop.Models;

namespace UniHop.Controllers;
public class AccountController(UniHopDb db, IPasswordHasher<AppUser> hasher, StudentIdImageStore imageStore, DriverDocumentStore driverStore, DriverApprovalEmailService approvalEmail, IPasswordHasher<PasswordRecovery> recoveryHasher, ILogger<AccountController> logger, IWebHostEnvironment environment):Controller
{
    [HttpGet] [AllowAnonymous] public IActionResult Login(string? returnUrl=null)
    {
        ViewBag.ReturnUrl=returnUrl;return View();
    }
    [HttpPost] [AllowAnonymous] [ValidateAntiForgeryToken]
    public async Task<IActionResult> Login(string email,string password,string? returnUrl=null)
    {
        email=(email??"").Trim().ToLowerInvariant();
        password=password??"";
        var user=db.Users.FirstOrDefault(x=>x.Email==email);
        // Verify credentials before disclosing an application's approval status.
        if(user==null||hasher.VerifyHashedPassword(user,user.PasswordHash,password)==PasswordVerificationResult.Failed)
        {
            ViewBag.Error="Invalid email address or password.";return View();
        }
        if(user.Role=="Driver" && user.Status is ("Pending" or "Rejected"))
        {
            return View(nameof(DriverApplicationStatus), StatusModel(user));
        }
        if(user.Status!="Active")
        {
            ViewBag.Error=user.Status switch
            {
                "Pending" when user.Role=="Driver" => "Your driver application is pending administrator approval. Please sign in after it is approved.",
                "Rejected" when user.Role=="Driver" => "Your driver application was not approved. Please contact the administrator.",
                "Suspended" => "This account has been suspended. Please contact the administrator.",
                _ => "Your account is not active. Please contact the administrator."
            };
            return View();
        }
        var claims=new[]{new Claim(ClaimTypes.NameIdentifier,user.Id.ToString()),new Claim(ClaimTypes.Name,user.FullName),new Claim(ClaimTypes.Email,user.Email),new Claim(ClaimTypes.Role,user.Role)};
        await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme,new ClaimsPrincipal(new ClaimsIdentity(claims,CookieAuthenticationDefaults.AuthenticationScheme)));
        // Always open the authenticated dashboard after successful sign-in.
        // A stale ReturnUrl such as /Home/Denied must never redirect the user
        // back into the access-denied page after correct credentials.
        return Redirect("/Home/Index");
    }
    [HttpGet] [AllowAnonymous] public IActionResult Register()=>View();
    [HttpPost] [AllowAnonymous] [ValidateAntiForgeryToken]
    [RequestSizeLimit(45L * 1024 * 1024)]
    public async Task<IActionResult> Register(string fullName,string email,string password,string confirmPassword,
        string role,string? studentId,string? phone,string? referralCode,IFormFile? studentIdPicture,
        string? vehicleMake,string? vehicleModel,string? plateNumber,string? vehicleColour,int passengerCapacity,
        DateTime? insuranceExpiry,DateTime? roadTaxExpiry,string? licenceNumber,DateTime? licenceExpiry,
        IFormFile? vehiclePhoto,IFormFile? drivingLicencePhoto,IFormFile? insuranceDocument,IFormFile? roadTaxDocument,IFormFile? profilePicture,IFormFile? vehicleRegistrationCard,IFormFile? offerLetter)
    {
        email=(email??"").Trim().ToLowerInvariant();fullName=(fullName??"").Trim();
        role=(role??"").Trim();password=password??"";confirmPassword=confirmPassword??"";
        studentId=StudentRegistrationRules.NormalizeStudentId(studentId);phone=StudentRegistrationRules.NormalizePhone(phone);referralCode=(referralCode??"").Trim();
        vehicleMake=(vehicleMake??"").Trim(); vehicleModel=(vehicleModel??"").Trim();
        plateNumber=System.Text.RegularExpressions.Regex.Replace((plateNumber??"").Trim().ToUpperInvariant(),@"\s+"," ");
        vehicleColour=(vehicleColour??"").Trim(); licenceNumber=(licenceNumber??"").Trim().ToUpperInvariant();
        // Preserve non-sensitive user input when validation fails. Never repopulate passwords.
        void RememberInput(string error)
        {
            ViewBag.Error=error;ViewBag.FullName=fullName;ViewBag.Email=email;
            ViewBag.StudentId=studentId;ViewBag.Phone=phone;ViewBag.ReferralCode=referralCode;
            ViewBag.SelectedRole=role;
            ViewBag.VehicleMake=vehicleMake;ViewBag.VehicleModel=vehicleModel;
            ViewBag.PlateNumber=plateNumber;ViewBag.VehicleColour=vehicleColour;
            ViewBag.PassengerCapacity=passengerCapacity>0?passengerCapacity:3;
            ViewBag.InsuranceExpiry=insuranceExpiry?.ToString("yyyy-MM-dd");
            ViewBag.RoadTaxExpiry=roadTaxExpiry?.ToString("yyyy-MM-dd");
            ViewBag.LicenceNumber=licenceNumber;ViewBag.LicenceExpiry=licenceExpiry?.ToString("yyyy-MM-dd");
        }
        if(role is not ("Passenger" or "Driver"))
        {
            RememberInput("Please select Passenger or Driver.");return View();
        }
        if(fullName.Length<2 || fullName.Length>100 || email.Length>140 ||
            !new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(email))
        {
            RememberInput("Please enter a valid name (2–100 characters) and email address.");return View();
        }
        if(!StudentRegistrationRules.IsValidStudentId(studentId))
        {
            RememberInput("Invalid student ID. Example: 25SMD04648 (2 digits + 3 letters + 5 digits), or a 7–10 digit student number.");return View();
        }
        if(!StudentRegistrationRules.IsValidPhone(phone))
        {
            RememberInput("Enter a valid Malaysian mobile number, for example 012-3456789 or +60123456789.");return View();
        }
        if(!StudentRegistrationRules.IsStrongPassword(password))
        {
            RememberInput("Use 8–64 characters with uppercase, lowercase, a number and a symbol.");return View();
        }
        if(password!=confirmPassword)
        {
            RememberInput("Password and confirm password do not match.");return View();
        }
        if(await db.Users.AnyAsync(x=>x.Email==email))
        {
            RememberInput("Email address is already registered.");return View();
        }
        // Existing demo users may use placeholder IDs; enforce uniqueness for newly created accounts.
        if(await db.Users.AnyAsync(x=>x.StudentId==studentId))
        {
            RememberInput("Student ID is already linked to another account.");return View();
        }
        var offers=new OfferLetterStore(environment);
        var offer=await offers.ValidateAsync(offerLetter);
        if(offer.Error!=null || offer.Bytes==null || offer.Ext==null || offer.Mime==null)
        {RememberInput(offer.Error??"Upload the student offer letter.");return View();}
        var idImage=await imageStore.ValidateAsync(studentIdPicture);
        if(idImage.Error!=null || idImage.Data==null || idImage.Extension==null || idImage.ContentType==null)
        {
            RememberInput(idImage.Error??"Please upload a valid student ID picture.");return View();
        }
        // Only Driver applicants must supply and validate the vehicle and licence application.
        var driverFiles=new List<(string Kind,byte[] Bytes,string Ext,string Mime)>();
        // The existing private document table references AppUser, so it can store
        // the same ProfilePicture kind for either account role without a schema change.
        var portrait=await driverStore.ValidateAsync(profilePicture,true);
        if(portrait.Error!=null || portrait.Bytes==null || portrait.Extension==null || portrait.Mime==null)
        {
            RememberInput("Profile picture: upload a valid JPG, PNG or WebP image, maximum 5 MB.");return View();
        }
        driverFiles.Add(("ProfilePicture",portrait.Bytes,portrait.Extension,portrait.Mime));
        if(role=="Driver")
        {
            bool plateOk=System.Text.RegularExpressions.Regex.IsMatch(plateNumber,@"^(?=.{3,16}$)(?=.*[A-Z])(?=.*[0-9])[A-Z0-9 ]+$");
            bool licenceOk=System.Text.RegularExpressions.Regex.IsMatch(licenceNumber,@"^[A-Z0-9\-]{5,35}$");
            if(vehicleMake.Length is <2 or >60 || vehicleModel.Length is <1 or >70 ||
                vehicleColour.Length is <2 or >35 || !plateOk || passengerCapacity is <1 or >7 || !licenceOk ||
                !insuranceExpiry.HasValue || insuranceExpiry.Value.Date<=DateTime.Today ||
                !roadTaxExpiry.HasValue || roadTaxExpiry.Value.Date<=DateTime.Today ||
                !licenceExpiry.HasValue || licenceExpiry.Value.Date<=DateTime.Today)
            {
                RememberInput("Driver: enter valid make/model, plate number, colour, 1–7 passenger seats, licence number, and future licence/insurance/road-tax expiry dates.");
                return View();
            }
            if(await db.Vehicles.AnyAsync(v=>v.PlateNumber==plateNumber))
            {
                RememberInput("This vehicle registration plate is already registered.");return View();
            }
            foreach(var item in new (string Kind,IFormFile? Upload,bool PhotoOnly)[] {
                ("CarPhoto",vehiclePhoto,true),
                ("DrivingLicence",drivingLicencePhoto,false),
                ("Insurance",insuranceDocument,false),
                ("RoadTax",roadTaxDocument,false),
                ("VehicleRegistrationCard",vehicleRegistrationCard,false)})
            {
                var result=await driverStore.ValidateAsync(item.Upload,item.PhotoOnly);
                if(result.Error!=null || result.Bytes==null || result.Extension==null || result.Mime==null)
                {
                    RememberInput((item.Kind=="VehicleRegistrationCard" ? "Vehicle Registration Card (VOC)" : item.Kind)+": "+(result.Error??"Document upload is required."));return View();
                }
                driverFiles.Add((item.Kind,result.Bytes,result.Extension,result.Mime));
            }
        }
        AppUser? referrer=null;
        if(referralCode.Length>0)
        {
            referrer=db.Users.FirstOrDefault(x=>x.ReferralCode==referralCode.ToUpperInvariant());
            if(referrer==null){RememberInput("Referral code was not found.");return View();}
        }
        var user=new AppUser
        {
            FullName=fullName,Email=email,Role=role,
            Status=role=="Driver" ? "Pending" : "Active",
            StudentId=studentId,Phone=phone,
            ReferralCode="UH"+Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()
        };
        user.PasswordHash=hasher.HashPassword(user,password);
        string savedKey=""; string offerKey="";
        var savedDriverKeys=new List<string>();
        try
        {
            // Keep all uploaded evidence private; database work is all-or-nothing.
            savedKey=await imageStore.SaveAsync(idImage.Data,idImage.Extension);
            offerKey=await offers.SaveAsync(offer.Bytes,offer.Ext);
            var savedDocs=new List<(string Kind,string Key,string Mime)>();
            foreach(var item in driverFiles)
            {
                var key=await driverStore.SaveAsync(item.Bytes,item.Ext);
                savedDriverKeys.Add(key);
                savedDocs.Add((item.Kind,key,item.Mime));
            }
            await using var transaction=await db.Database.BeginTransactionAsync();
            db.Users.Add(user);
            await db.SaveChangesAsync();

            db.OfferLetterDocuments.Add(new OfferLetterDocument{UserId=user.Id,StorageKey=offerKey,ContentType=offer.Mime});
            db.StudentIdDocuments.Add(new StudentIdDocument
            {
                UserId=user.Id,StorageKey=savedKey,ContentType=idImage.ContentType
            });
            if(role=="Driver")
            {
                var vehicle=new Vehicle {
                    OwnerId=user.Id,Make=vehicleMake,Model=vehicleModel,PlateNumber=plateNumber,
                    Colour=vehicleColour,PassengerCapacity=passengerCapacity,
                    InsuranceExpiry=insuranceExpiry!.Value,RoadTaxExpiry=roadTaxExpiry!.Value
                };
                db.Vehicles.Add(vehicle);
                await db.SaveChangesAsync();
                db.DriverApplications.Add(new DriverApplication {
                    DriverId=user.Id,VehicleId=vehicle.Id,LicenceNumber=licenceNumber,
                    LicenceExpiry=licenceExpiry!.Value
                });
            }
            foreach(var item in savedDocs)
                db.DriverDocuments.Add(new DriverDocument {
                    DriverId=user.Id,Kind=item.Kind,StorageKey=item.Key,ContentType=item.Mime
                });
            if(referrer!=null && referrer.Id!=user.Id)
                db.Referrals.Add(new Referral{ReferrerId=referrer.Id,NewUserId=user.Id,Status="Pending",RewardPoints=50});
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        catch (Exception ex) when (ex is IOException or DbUpdateException or InvalidOperationException or UnauthorizedAccessException)
        {
            if(savedKey.Length>0) imageStore.DeleteIfExists(savedKey);
            if(offerKey.Length>0) offers.Delete(offerKey);
            foreach(var key in savedDriverKeys) driverStore.DeleteIfExists(key);
            RememberInput("Registration could not be completed. Check for a duplicate plate or try again.");
            return View();
        }
        TempData["Toast"]=role=="Driver"
            ? "Driver application received with vehicle details and profile picture and verification documents. Admin must verify your details before approval."
            : "Passenger account created. Your profile picture has been saved; you may sign in now.";
        if(role=="Driver")
        {
            TempData["DriverStatusEmail"]=email;
            return RedirectToAction(nameof(DriverApplicationStatus));
        }
        return RedirectToAction(nameof(Login));
    }

    // A pending or rejected Driver does not get an authenticated application session.
    // Instead the driver verifies the registration credentials to view only the status.
    [AllowAnonymous][HttpGet]
    [ResponseCache(NoStore=true, Location=ResponseCacheLocation.None)]
    public IActionResult DriverApplicationStatus()
    {
        return View(new DriverApplicationStatusVm
        {
            Email=TempData.Peek("DriverStatusEmail") as string ?? ""
        });
    }

    [AllowAnonymous][HttpPost][ValidateAntiForgeryToken][EnableRateLimiting("driver-status")]
    [ResponseCache(NoStore=true, Location=ResponseCacheLocation.None)]
    public IActionResult DriverApplicationStatus(DriverApplicationStatusVm model)
    {
        model.Email=(model.Email??"").Trim().ToLowerInvariant();
        var password=model.Password??"";
        model.Password="";
        var driver=db.Users.AsNoTracking().FirstOrDefault(x=>x.Email==model.Email);
        if(driver is null || driver.Role!="Driver" ||
            hasher.VerifyHashedPassword(driver,driver.PasswordHash,password)==PasswordVerificationResult.Failed)
        {
            model.Error="Invalid driver email address or password.";
            return View(model);
        }
        return View(StatusModel(driver));
    }

    private DriverApplicationStatusVm StatusModel(AppUser driver)
    {
        var app=db.DriverApplications.AsNoTracking().SingleOrDefault(a=>a.DriverId==driver.Id);
        var files=ReviewFiles(driver.Id);var review=DriverReview.Read(app);
        return new(){Email=driver.Email,DriverName=driver.FullName,Status=driver.Status,RejectedKind=app?.RejectedKind,RejectionReason=app?.RejectionReason,VerifiedCount=DriverReview.Required.Count(k=>DriverReview.Verified(files,review,k))};
    }
    [AllowAnonymous][HttpPost][ValidateAntiForgeryToken][EnableRateLimiting("driver-status")]
    [RequestSizeLimit(6L*1024*1024)]
    [ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
    public async Task<IActionResult> ResubmitDriverDocument(string email,string password,IFormFile? document,DateTime? expiry)
    {
        email=(email??"").Trim().ToLowerInvariant();
        var driver=await db.Users.SingleOrDefaultAsync(u=>u.Email==email&&u.Role=="Driver");
        if(driver==null||hasher.VerifyHashedPassword(driver,driver.PasswordHash,password??"")==PasswordVerificationResult.Failed)
            return View(nameof(DriverApplicationStatus),new DriverApplicationStatusVm{Email=email,Error="Invalid driver credentials."});
        var app=await db.DriverApplications.SingleOrDefaultAsync(a=>a.DriverId==driver.Id);
        var kind=app?.RejectedKind;
        IActionResult Fail(string message){var vm=StatusModel(driver);vm.Error=message;return View(nameof(DriverApplicationStatus),vm);}
        if(driver.Status!="Rejected"||app==null||!DriverReview.Required.Contains(kind??""))return Fail("No document is awaiting replacement.");
        if(kind is "DrivingLicence" or "Insurance" or "RoadTax")
            if(!expiry.HasValue||expiry.Value.Date<=DateTime.Today)return Fail("Enter a current future expiry date.");
        string? newKey=null,oldKey=null;var offers=new OfferLetterStore(environment);
        try
        {
            await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
            // Recheck persisted state after starting the transaction.
            await db.Entry(driver).ReloadAsync();await db.Entry(app).ReloadAsync();
            if(driver.Status!="Rejected"||app.RejectedKind!=kind)return Fail("Application changed. Check your latest status.");
            if(kind=="StudentId")
            {
                var file=await imageStore.ValidateAsync(document);if(file.Error!=null||file.Data==null||file.Extension==null||file.ContentType==null)return Fail(file.Error??"Invalid student ID image.");
                newKey=await imageStore.SaveAsync(file.Data,file.Extension);
                var row=await db.StudentIdDocuments.SingleOrDefaultAsync(x=>x.UserId==driver.Id);
                if(row==null){row=new StudentIdDocument{UserId=driver.Id};db.StudentIdDocuments.Add(row);}else oldKey=row.StorageKey;
                row.StorageKey=newKey;row.ContentType=file.ContentType;row.UploadedAt=DateTime.UtcNow;
            }
            else if(kind=="OfferLetter")
            {
                var file=await offers.ValidateAsync(document);if(file.Error!=null||file.Bytes==null||file.Ext==null||file.Mime==null)return Fail(file.Error??"Invalid offer letter.");
                newKey=await offers.SaveAsync(file.Bytes,file.Ext);
                var row=await db.OfferLetterDocuments.SingleOrDefaultAsync(x=>x.UserId==driver.Id);
                if(row==null){row=new OfferLetterDocument{UserId=driver.Id};db.OfferLetterDocuments.Add(row);}else oldKey=row.StorageKey;
                row.StorageKey=newKey;row.ContentType=file.Mime;row.UploadedAt=DateTime.UtcNow;
            }
            else
            {
                var file=await driverStore.ValidateAsync(document,kind is "ProfilePicture" or "CarPhoto");if(file.Error!=null||file.Bytes==null||file.Extension==null||file.Mime==null)return Fail(file.Error??"Invalid document.");
                newKey=await driverStore.SaveAsync(file.Bytes,file.Extension);
                var row=await db.DriverDocuments.SingleOrDefaultAsync(x=>x.DriverId==driver.Id&&x.Kind==kind);
                if(row==null){row=new DriverDocument{DriverId=driver.Id,Kind=kind!};db.DriverDocuments.Add(row);}else oldKey=row.StorageKey;
                row.StorageKey=newKey;row.ContentType=file.Mime;row.UploadedAt=DateTime.UtcNow;
                if(kind=="DrivingLicence")app.LicenceExpiry=expiry!.Value.Date;
                if(kind is "Insurance" or "RoadTax")
                {var vehicle=await db.Vehicles.SingleAsync(v=>v.Id==app.VehicleId&&v.OwnerId==driver.Id);if(kind=="Insurance")vehicle.InsuranceExpiry=expiry!.Value.Date;else vehicle.RoadTaxExpiry=expiry!.Value.Date;}
            }
            var review=DriverReview.Read(app);review.Remove(kind!);app.ReviewJson=System.Text.Json.JsonSerializer.Serialize(review);
            app.RejectedKind=null;app.RejectionReason=null;driver.Status="Pending";
            await db.SaveChangesAsync();await tx.CommitAsync();
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or DbUpdateException or InvalidOperationException)
        {logger.LogWarning(ex,"Driver document replacement failed");if(newKey!=null)try{DeleteKey(newKey);}catch(IOException){}catch(UnauthorizedAccessException){}db.ChangeTracker.Clear();return View(nameof(DriverApplicationStatus),new DriverApplicationStatusVm{Email=email,Error="Replacement was not saved. Check application status and try again."});}
        if(oldKey!=null)try{DeleteKey(oldKey);}catch(IOException){}catch(UnauthorizedAccessException){}
        TempData["Toast"]="Replacement submitted. Your application is awaiting review again.";
        return View(nameof(DriverApplicationStatus),StatusModel(driver));
        void DeleteKey(string key){if(kind=="StudentId")imageStore.DeleteIfExists(key);else if(kind=="OfferLetter")offers.Delete(key);else driverStore.DeleteIfExists(key);}
    }
    [Authorize][HttpGet][ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
    public IActionResult OfferLetter(int userId)
    {
        if(!User.IsInRole("Admin")&&AdminId!=userId)return Forbid();
        var doc=db.OfferLetterDocuments.AsNoTracking().SingleOrDefault(x=>x.UserId==userId);
        if(doc==null||!new OfferLetterStore(environment).TryGetFile(doc.StorageKey,out var path))return NotFound();
        Response.Headers["X-Content-Type-Options"]="nosniff";Response.Headers["Cache-Control"]="private, no-store";
        Response.Headers["Content-Security-Policy"]="default-src 'none'; sandbox";
        return PhysicalFile(path,doc.ContentType,doc.ContentType=="application/pdf"?"offer-letter.pdf":null);
    }
    // Only administrators may review pending driver registrations.
    [Authorize(Roles="Admin")][HttpGet]
    public IActionResult DriverApprovals()
    {
        ViewBag.EmailNotificationsConfigured=approvalEmail.IsConfigured;
        var model=new DriverApprovalVm
        {
            StudentIdDocumentUserIds=db.StudentIdDocuments.Select(x=>x.UserId).ToHashSet(),
            CompletedDriverApplicationIds=db.DriverApplications.Select(x=>x.DriverId).ToHashSet(),
            PendingDrivers=db.Users.Where(u=>u.Role=="Driver"&&u.Status=="Pending").OrderBy(u=>u.JoinedAt).ToList(),
            ApprovedDrivers=db.Users.Where(u=>u.Role=="Driver"&&u.Status=="Active").OrderByDescending(u=>u.JoinedAt).ToList(),
            RejectedDrivers=db.Users.Where(u=>u.Role=="Driver"&&u.Status=="Rejected").OrderByDescending(u=>u.JoinedAt).ToList(),
            Passengers=db.Users.Where(u=>u.Role=="Passenger").OrderByDescending(u=>u.JoinedAt).ToList()
        };
        return View(model);
    }

    private int AdminId => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier),out var id)?id:0;
    private Dictionary<string,string> ReviewFiles(int id)=>DriverReview.Files(db,id,driverStore,imageStore,new OfferLetterStore(environment));
    private void Audit(int id,string action)=>db.AdminActivities.Add(new AdminActivity{ActorId=AdminId,TargetId=id,Action=action});
    [Authorize(Roles="Admin")][HttpPost][ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveDriverReview(int userId,string[] verified,string decision,string? rejectedKind,string? reason,string? reviewVersion)
    {
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        var driver=await db.Users.FindAsync(userId);
        var app=await db.DriverApplications.SingleOrDefaultAsync(a=>a.DriverId==userId);
        if(driver?.Role!="Driver"||app==null||!(driver.Status=="Pending"||(driver.Status=="Rejected"&&string.IsNullOrEmpty(app.RejectedKind))))return BadRequest("Only pending or legacy rejected applications can be reviewed.");
        var files=ReviewFiles(userId);
        // A stale page must not approve newly replaced files.
        var version=ReviewVersion(files);
        if(reviewVersion!=version){TempData["Error"]="Documents changed. Review the current files again.";return RedirectToAction(nameof(DriverApplicationDetails),new{userId});}
        var selected=(verified??Array.Empty<string>()).Where(k=>files.ContainsKey(k)&&DriverReview.Required.Contains(k)).Distinct().ToDictionary(k=>k,k=>files[k]);
        if(decision=="approve")
        {
            var vehicle=await db.Vehicles.SingleOrDefaultAsync(v=>v.Id==app.VehicleId&&v.OwnerId==userId);
            if(!DriverReview.Required.All(k=>selected.ContainsKey(k))||vehicle==null||vehicle.InsuranceExpiry.Date<=DateTime.Today||vehicle.RoadTaxExpiry.Date<=DateTime.Today||app.LicenceExpiry.Date<=DateTime.Today)
            {TempData["Error"]="Verify every required file and ensure all expiry dates are current.";return RedirectToAction(nameof(DriverApplicationDetails),new{userId});}
            driver.Status="Active";app.RejectedKind=null;app.RejectionReason=null;Audit(userId,"Driver application approved");
        }
        else if(decision=="reject")
        {
            reason=(reason??"").Trim();
            if(!DriverReview.Required.Contains(rejectedKind??"")||reason.Length<3||reason.Length>500)
            {TempData["Error"]="Choose the document to replace and enter a reason (3–500 characters).";return RedirectToAction(nameof(DriverApplicationDetails),new{userId});}
            selected.Remove(rejectedKind!);app.RejectedKind=rejectedKind;app.RejectionReason=reason;driver.Status="Rejected";Audit(userId,"Driver application returned for correction");
        }
        else if(decision=="save")Audit(userId,"Driver document checklist saved");
        else return BadRequest();
        app.ReviewJson=System.Text.Json.JsonSerializer.Serialize(selected);
        await db.SaveChangesAsync();await tx.CommitAsync();
        TempData["Toast"]=decision=="save"?"Document checklist saved.":"Application decision saved.";
        if(decision!="save") {var delivery=await approvalEmail.SendDecisionAsync(driver);if(!delivery.Sent)TempData["Error"]="Email not sent: "+delivery.Message;}
        return RedirectToAction(nameof(DriverApplicationDetails),new{userId});
    }
    private static string ReviewVersion(Dictionary<string,string> files) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("|",files.OrderBy(x=>x.Key).Select(x=>x.Key+":"+x.Value)))));
    // Older direct approval URLs must not bypass individual document review.
    [Authorize(Roles="Admin")][HttpPost][ValidateAntiForgeryToken]
    public IActionResult ApproveDriver(int userId)=>RedirectToAction(nameof(DriverApplicationDetails),new{userId});
    [Authorize(Roles="Admin")][HttpPost][ValidateAntiForgeryToken]
    public IActionResult RejectDriver(int userId)=>RedirectToAction(nameof(DriverApplicationDetails),new{userId});

    [Authorize(Roles="Admin")][HttpPost][ValidateAntiForgeryToken]
    public async Task<IActionResult> ResendDriverDecision(int userId)
    {
        var driver=await db.Users.AsNoTracking().FirstOrDefaultAsync(x=>x.Id==userId && x.Role=="Driver");
        if(driver is null || driver.Status is not ("Active" or "Rejected"))
            TempData["Error"]="Only approved or rejected driver decisions can be emailed.";
        else
        {
            var delivery=await approvalEmail.SendDecisionAsync(driver);
            if(delivery.Sent) TempData["Toast"]="Decision notification accepted by SMTP server for "+driver.FullName+".";
            else TempData["Error"]="Email not sent: "+delivery.Message;
        }
        return RedirectToAction(nameof(DriverApprovals));
    }

    [Authorize(Roles="Admin")][HttpGet]
    public IActionResult DriverApplicationDetails(int userId)
    {
        var driver=db.Users.AsNoTracking().FirstOrDefault(u=>u.Id==userId && u.Role=="Driver");
        if(driver==null) return NotFound();
        var application=db.DriverApplications.AsNoTracking().FirstOrDefault(a=>a.DriverId==userId);
        var vehicle=application==null?null:db.Vehicles.AsNoTracking().FirstOrDefault(v=>v.Id==application.VehicleId && v.OwnerId==userId);
        ViewBag.Driver=driver;
        ViewBag.Vehicle=vehicle;
        ViewBag.Documents=db.DriverDocuments.AsNoTracking().Where(x=>x.DriverId==userId).Select(x=>x.Kind).ToHashSet();
        ViewBag.HasStudentId=db.StudentIdDocuments.Any(x=>x.UserId==userId);
        var reviewFiles=ReviewFiles(userId);ViewBag.ReviewFiles=reviewFiles;
        ViewBag.ReviewVersion=ReviewVersion(reviewFiles);
        return View(application);
    }

    // File access is role-authorized, never via static /wwwroot links.
    [Authorize][HttpGet]
    [ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
    public IActionResult DriverDocument(int userId,string kind)
    {
        if(!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier),out var viewerId)) return Challenge();
        if(!User.IsInRole("Admin") && (viewerId!=userId || !User.IsInRole("Driver"))) return Forbid();
        if(string.IsNullOrWhiteSpace(kind))return NotFound();
        bool isExistingDriverDocument =
            kind is "CarPhoto" or "DrivingLicence" or "Insurance" or "RoadTax" or "VehicleRegistrationCard" or "ProfilePicture";

        bool isVehicleInsurance =
            kind.StartsWith("VehicleInsurance_", StringComparison.Ordinal);

        bool isVehicleRoadTax =
            kind.StartsWith("VehicleRoadTax_", StringComparison.Ordinal);

        if (!isExistingDriverDocument &&
            !isVehicleInsurance &&
            !isVehicleRoadTax)
        {
            return NotFound();
        }

        if (isVehicleInsurance || isVehicleRoadTax)
        {
            string vehicleIdText = kind[(kind.LastIndexOf('_') + 1)..];

            if (!int.TryParse(vehicleIdText, out int vehicleId))
                return NotFound();

            bool vehicleBelongsToDriver = db.Vehicles.Any(v =>
                v.Id == vehicleId &&
                v.OwnerId == userId
            );

            if (!vehicleBelongsToDriver)
                return NotFound();
        }
        var doc=db.DriverDocuments.AsNoTracking().FirstOrDefault(x=>x.DriverId==userId && x.Kind==kind);
        if(doc==null || !driverStore.TryGetFile(doc.StorageKey,out string filePath)) return NotFound();
        Response.Headers["X-Content-Type-Options"]="nosniff";
        Response.Headers["Cache-Control"]="private, no-store, max-age=0";
        Response.Headers["Content-Security-Policy"]="default-src 'none'; sandbox";
        // Force PDFs to download; images may be safely previewed via their verified MIME.
        if(doc.ContentType=="application/pdf") return PhysicalFile(filePath,doc.ContentType,kind+".pdf");
        return PhysicalFile(filePath,doc.ContentType);
    }

    // Student ID documents can be viewed ONLY by the owner or an administrator.
    [Authorize] [HttpGet]
    [ResponseCache(NoStore=true, Location=ResponseCacheLocation.None)]
    public IActionResult StudentIdPicture(int userId)
    {
        if(!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier),out var viewerId)) return Challenge();
        if(!User.IsInRole("Admin") && viewerId!=userId) return Forbid();
        var document=db.StudentIdDocuments.AsNoTracking().FirstOrDefault(x=>x.UserId==userId);
        if(document==null || !imageStore.TryGetFile(document.StorageKey,out var filePath)) return NotFound();
        Response.Headers["X-Content-Type-Options"]="nosniff";
        Response.Headers["Cache-Control"]="private, no-store, max-age=0";
        return PhysicalFile(filePath,document.ContentType);
    }

    [Authorize] [HttpGet]
    public IActionResult Profile()
    {
        if(!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier),out var id))return RedirectToAction(nameof(Login));
        var user=db.Users.Find(id);
        ViewBag.HasStudentIdPicture=db.StudentIdDocuments.Any(x=>x.UserId==id);
        return user==null?RedirectToAction(nameof(Login)):View(user);
    }
    [Authorize] [HttpPost] [ValidateAntiForgeryToken]
    public async Task<IActionResult> Profile(string fullName,string? phone,string? studentId,
        string? emergencyContactName,string? emergencyContactPhone,string? newPassword,string? confirmPassword,IFormFile? studentIdPicture)
    {
        if(!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier),out var id))return RedirectToAction(nameof(Login));
        var user=db.Users.Find(id);
        if(user==null)return RedirectToAction(nameof(Login));
        fullName=(fullName??"").Trim();phone=StudentRegistrationRules.NormalizePhone(phone);studentId=StudentRegistrationRules.NormalizeStudentId(studentId);
        emergencyContactName=(emergencyContactName??"").Trim();
        emergencyContactPhone=(emergencyContactPhone??"").Trim();
        ViewBag.HasStudentIdPicture=db.StudentIdDocuments.Any(x=>x.UserId==id);
        if(fullName.Length<2 || fullName.Length>100 || emergencyContactName.Length>100 || emergencyContactPhone.Length>30 ||
            !StudentRegistrationRules.IsValidPhone(phone) ||
            (studentId!=user.StudentId && !StudentRegistrationRules.IsValidStudentId(studentId)))
        {
            ViewBag.Error="Please check your name, Malaysian phone number and student ID format.";return View(user);
        }
        if(studentId!=user.StudentId && db.Users.Any(x=>x.Id!=id && x.StudentId==studentId))
        {
            ViewBag.Error="This student ID is already registered.";return View(user);
        }
        if(!string.IsNullOrEmpty(newPassword))
        {
            if(!StudentRegistrationRules.IsStrongPassword(newPassword)||newPassword!=confirmPassword)
            {
                ViewBag.Error="New passwords must match and use 8–64 characters including uppercase, lowercase, a number and a symbol.";return View(user);
            }
            user.PasswordHash=hasher.HashPassword(user,newPassword);
        }
        // Optional update: existing students can add or replace their card image in My Profile.
        string? newKey=null;
        string? oldKey=null;
        string? newMime=null;
        if(studentIdPicture is not null && studentIdPicture.Length>0)
        {
            var updatedImage=await imageStore.ValidateAsync(studentIdPicture);
            if(updatedImage.Error!=null || updatedImage.Data==null || updatedImage.Extension==null || updatedImage.ContentType==null)
            {
                ViewBag.Error=updatedImage.Error??"Invalid student ID image.";return View(user);
            }
            newKey=await imageStore.SaveAsync(updatedImage.Data,updatedImage.Extension);
            newMime=updatedImage.ContentType;
        }
        try
        {
            var existingDoc=db.StudentIdDocuments.FirstOrDefault(x=>x.UserId==id);
            if(newKey!=null)
            {
                if(existingDoc==null)
                    db.StudentIdDocuments.Add(new StudentIdDocument{UserId=id,StorageKey=newKey,ContentType=newMime!,UploadedAt=DateTime.UtcNow});
                else
                {
                    oldKey=existingDoc.StorageKey;
                    existingDoc.StorageKey=newKey;existingDoc.ContentType=newMime!;existingDoc.UploadedAt=DateTime.UtcNow;
                }
            }
            if (studentId != user.StudentId || !string.IsNullOrEmpty(newPassword))
            {
                var recovery = await db.PasswordRecoveries.FindAsync(user.Id);
                if (recovery != null) { recovery.ResetTokenHash = null; recovery.ResetExpiresUtc = null; }
            }
            user.FullName=fullName;user.Phone=phone;user.StudentId=studentId;
            user.EmergencyContactName=emergencyContactName;user.EmergencyContactPhone=emergencyContactPhone;
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            if(newKey!=null) imageStore.DeleteIfExists(newKey);
            ViewBag.Error="Unable to save changes. Please try again.";return View(user);
        }
        if(oldKey!=null) imageStore.DeleteIfExists(oldKey);
        var claims=new[]{new Claim(ClaimTypes.NameIdentifier,user.Id.ToString()),new Claim(ClaimTypes.Name,user.FullName),
            new Claim(ClaimTypes.Email,user.Email),new Claim(ClaimTypes.Role,user.Role)};
        await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme,
            new ClaimsPrincipal(new ClaimsIdentity(claims,CookieAuthenticationDefaults.AuthenticationScheme)));
        TempData["Toast"]="Profile saved successfully.";
        return RedirectToAction(nameof(Profile));
    }
    [Authorize(Roles="Driver,Passenger")] [HttpPost] [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveProfilePicture(IFormFile? profilePicture)
    {
        int id=int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var image=await driverStore.ValidateAsync(profilePicture,true);
        if(image.Error!=null || image.Bytes==null || image.Extension==null || image.Mime==null)
        {TempData["Error"]="Profile picture: choose a valid JPG, PNG or WebP image, maximum 5 MB.";return RedirectToAction(nameof(Profile));}
        string? key=null; string? oldKey=null;
        try {
            key=await driverStore.SaveAsync(image.Bytes,image.Extension);
            var doc=await db.DriverDocuments.SingleOrDefaultAsync(d=>d.DriverId==id && d.Kind=="ProfilePicture");
            if(doc==null)db.DriverDocuments.Add(new DriverDocument{DriverId=id,Kind="ProfilePicture",StorageKey=key,ContentType=image.Mime});
            else {oldKey=doc.StorageKey;doc.StorageKey=key;doc.ContentType=image.Mime;doc.UploadedAt=DateTime.UtcNow;}
            await db.SaveChangesAsync();
        } catch(Exception ex) when(ex is IOException or DbUpdateException or UnauthorizedAccessException) {
            if(key!=null)driverStore.DeleteIfExists(key);TempData["Error"]="Could not save profile picture.";return RedirectToAction(nameof(Profile));
        }
        if(oldKey!=null)
        {
            try { driverStore.DeleteIfExists(oldKey); }
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException) { logger.LogWarning(ex,"Could not remove previous profile picture."); }
        }
        TempData["Toast"]="Profile picture updated.";return RedirectToAction(nameof(Profile));
    }
    [Authorize] [HttpPost] [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteProfile()
    {
        if(!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier),out var id))
            return RedirectToAction(nameof(Login));
        var user=await db.Users.FindAsync(id);
        if(user==null)
        {
            await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return RedirectToAction(nameof(Login));
        }
        if(user.Role=="Admin")
        {
            TempData["Error"]="Administrator accounts cannot delete themselves. Ask another administrator to manage this account.";
            return RedirectToAction(nameof(Profile));
        }

        bool hasActivity=await db.RideOffers.AnyAsync(x=>x.DriverId==id) ||
            await db.Bookings.AnyAsync(x=>x.PassengerId==id) ||
            await db.Reviews.AnyAsync(x=>x.ReviewerId==id) ||
            await db.LostFound.AnyAsync(x=>x.ReporterId==id) ||
            await db.SafetyReports.AnyAsync(x=>x.ReporterId==id) ||
            await db.SosRecords.AnyAsync(x=>x.ReporterId==id) ||
            await db.Redemptions.AnyAsync(x=>x.UserId==id) ||
            await db.Referrals.AnyAsync(x=>x.ReferrerId==id || x.NewUserId==id) ||
            await db.PointsLedger.AnyAsync(x=>x.UserId==id);

        if(hasActivity)
        {
            user.Status="Suspended";
            try
            {
                await db.SaveChangesAsync();
            }
            catch(DbUpdateException)
            {
                TempData["Error"]="Unable to deactivate your account. Please try again.";
                return RedirectToAction(nameof(Profile));
            }
            await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            TempData["Toast"]="Your account has been deactivated and signed out. Existing trip and account records were retained.";
            return RedirectToAction(nameof(Login));
        }

        var offerDocuments=await db.OfferLetterDocuments.Where(x=>x.UserId==id).ToListAsync();
        var studentDocuments=await db.StudentIdDocuments.Where(x=>x.UserId==id).ToListAsync();
        var driverDocuments=await db.DriverDocuments.Where(x=>x.DriverId==id).ToListAsync();
        var driverApplications=await db.DriverApplications.Where(x=>x.DriverId==id).ToListAsync();
        var vehicles=await db.Vehicles.Where(x=>x.OwnerId==id).ToListAsync();
        try
        {
            await using var transaction=await db.Database.BeginTransactionAsync();
            db.OfferLetterDocuments.RemoveRange(offerDocuments);
            db.StudentIdDocuments.RemoveRange(studentDocuments);
            db.DriverDocuments.RemoveRange(driverDocuments);
            db.DriverApplications.RemoveRange(driverApplications);
            db.Vehicles.RemoveRange(vehicles);
            var recovery = await db.PasswordRecoveries.FindAsync(id);
            if (recovery != null) db.PasswordRecoveries.Remove(recovery);
            db.Users.Remove(user);
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        catch(DbUpdateException)
        {
            TempData["Error"]="Unable to delete your account because related records still need to be retained. Please contact an administrator.";
            return RedirectToAction(nameof(Profile));
        }

        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        bool uploadCleanupFailed=false;
        foreach(var document in studentDocuments)
        {
            try { imageStore.DeleteIfExists(document.StorageKey); }
            catch(IOException ex) { logger.LogError(ex,"Could not remove student ID upload {StorageKey} after account deletion",document.StorageKey); uploadCleanupFailed=true; }
            catch(UnauthorizedAccessException ex) { logger.LogError(ex,"Could not remove student ID upload {StorageKey} after account deletion",document.StorageKey); uploadCleanupFailed=true; }
        }
        foreach(var document in driverDocuments)
        {
            try { driverStore.DeleteIfExists(document.StorageKey); }
            catch(IOException ex) { logger.LogError(ex,"Could not remove driver upload {StorageKey} after account deletion",document.StorageKey); uploadCleanupFailed=true; }
            catch(UnauthorizedAccessException ex) { logger.LogError(ex,"Could not remove driver upload {StorageKey} after account deletion",document.StorageKey); uploadCleanupFailed=true; }
        }
        foreach(var app in driverApplications.Where(a=>a.RenewalStorageKey!=null))
        {try{driverStore.DeleteIfExists(app.RenewalStorageKey!);}catch(IOException){uploadCleanupFailed=true;}catch(UnauthorizedAccessException){uploadCleanupFailed=true;}}
        foreach(var document in offerDocuments)
        {
            try { new OfferLetterStore(environment).Delete(document.StorageKey); }
            catch(IOException) { uploadCleanupFailed=true; }
            catch(UnauthorizedAccessException) { uploadCleanupFailed=true; }
        }
        if(uploadCleanupFailed)
            TempData["Error"]="Your account was deleted, but one or more private uploads could not be removed. Please contact an administrator.";
        else
            TempData["Toast"]="Your profile and account were permanently deleted.";
        return RedirectToAction(nameof(Login));
    }

    private static readonly string[] SecurityQuestions =
    {
        "What was the name of your first school?",
        "What is the name of a childhood friend?",
        "What is the name of the street where you grew up?",
        "What was the name of your first pet?"
    };
    private static bool IsValidSecurityQuestion(string? q) => q != null && SecurityQuestions.Contains(q);
    private static string NormalizeAnswer(string answer) => answer.Trim().ToUpperInvariant();
    private static string TokenHash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("UniHop.Recovery.v2:" + token)));
    private static string NewToken() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32));

    [Authorize(Roles="Driver,Passenger")] [HttpPost] [ValidateAntiForgeryToken]
    [EnableRateLimiting("password-recovery")]
    public async Task<IActionResult> SetSecurityQuestion(string? question, string? answer, string? currentPassword)
    {
        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out int userId))
            return RedirectToAction(nameof(Login));
        var user = await db.Users.FindAsync(userId);
        if (user == null || user.Status != "Active") return RedirectToAction(nameof(Login));
        if (!IsValidSecurityQuestion(question) || string.IsNullOrWhiteSpace(answer) || answer.Trim().Length is < 6 or > 100 ||
            hasher.VerifyHashedPassword(user, user.PasswordHash, currentPassword ?? "") == PasswordVerificationResult.Failed)
        {
            TempData["RecoveryError"] = "Check the question, answer (6–100 characters), and your current password.";
            return RedirectToAction(nameof(Profile));
        }
        var recovery = await db.PasswordRecoveries.FindAsync(userId);
        if (recovery == null)
        {
            recovery = new PasswordRecovery { UserId = userId };
            db.PasswordRecoveries.Add(recovery);
        }
        recovery.Question = question!;
        recovery.AnswerHash = recoveryHasher.HashPassword(recovery, NormalizeAnswer(answer!));
        recovery.FailedAttempts = 0;
        recovery.LockedUntilUtc = null;
        recovery.ResetTokenHash = null;
        recovery.ResetExpiresUtc = null;
        await db.SaveChangesAsync();
        TempData["RecoverySuccess"] = "Your security question has been saved.";
        return RedirectToAction(nameof(Profile));
    }

    // Never authorize password recovery with a public Student ID alone.
    private async Task<AppUser?> FindRecoveryAccount(string? studentId)
    {
        var id = StudentRegistrationRules.NormalizeStudentId(studentId);
        if (!StudentRegistrationRules.IsValidStudentId(id)) return null;
        var matches = await db.Users.AsNoTracking()
            .Where(u => u.StudentId == id).Take(2).ToListAsync();
        if (matches.Count != 1) return null;
        var user = matches[0];
        return user.Status == "Active" && (user.Role is "Driver" or "Passenger") ? user : null;
    }

    // ID-only reset is available only in the isolated localhost classroom copy.
    // A normal UniHop database or a remote request never qualifies.
    private bool IsLocalDemoRequest()
    {
        var ip = HttpContext.Connection.RemoteIpAddress;
        var host = Request.Host.Host;
        return environment.IsDevelopment() && ip != null && System.Net.IPAddress.IsLoopback(ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip)
            && (host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || host == "127.0.0.1" || host == "::1" || host == "[::1]")
            && string.Equals(HttpContext.RequestServices.GetRequiredService<IConfiguration>()["UniHop:ClassroomDemo"], "true", StringComparison.OrdinalIgnoreCase)
            && db.Database.IsSqlite()
            && string.Equals(Path.GetFullPath(db.Database.GetDbConnection().DataSource),
                Path.Combine(environment.ContentRootPath, "unihop_classroom_demo.db"), StringComparison.OrdinalIgnoreCase);
    }

    private bool IsLocalDemoAccount(AppUser user) => IsLocalDemoRequest()
        && (user.Role is "Driver" or "Passenger") && user.Status == "Active";

    private static string DemoTokenHash(string token) => Convert.ToHexString(
        SHA256.HashData(Encoding.UTF8.GetBytes("UniHop.Recovery.local-demo.v1:" + token)));

    private static bool HasSecurityQuestion(PasswordRecovery? recovery) =>
        recovery != null && IsValidSecurityQuestion(recovery.Question) &&
        !string.IsNullOrWhiteSpace(recovery.AnswerHash) && recovery.AnswerHash != "DEV_ONLY";

    private void RecoveryHeaders()
    {
        Response.Headers["Cache-Control"] = "no-store";
        Response.Headers["Referrer-Policy"] = "no-referrer";
        Response.Headers["X-Robots-Tag"] = "noindex, nofollow";
    }

    [AllowAnonymous] [HttpGet]
    public IActionResult ForgotPassword()
    {
        RecoveryHeaders();
        ViewBag.LocalDemo = IsLocalDemoRequest();
        return View();
    }

    [AllowAnonymous] [HttpPost] [ValidateAntiForgeryToken] [EnableRateLimiting("password-recovery")]
    public async Task<IActionResult> ForgotPassword(string? studentId, string? recoveryCode)
    {
        RecoveryHeaders();
        var id = StudentRegistrationRules.NormalizeStudentId(studentId);
        ViewBag.StudentId = id;
        ViewBag.LocalDemo = IsLocalDemoRequest();
        if (!string.IsNullOrWhiteSpace(recoveryCode))
        {
            var code = recoveryCode.Trim().ToUpperInvariant();
            if (!await IsValidResetToken(id, code))
            {
                ViewBag.Error = "The recovery code is invalid or expired. Check it or contact the administrator.";
                return View();
            }
            ViewBag.Token = code;
            return View("ResetPassword");
        }
        var user = await FindRecoveryAccount(id);
        if (user != null && IsLocalDemoAccount(user))
        {
            await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
            user = await FindRecoveryAccount(id);
            if (user == null || !IsLocalDemoAccount(user)) return RedirectToAction(nameof(ForgotPassword));
            var demoRecovery = await db.PasswordRecoveries.FindAsync(user.Id);
            if (demoRecovery == null)
            {
                demoRecovery = new PasswordRecovery { UserId = user.Id, Question = "Local classroom demonstration", AnswerHash = "DEV_ONLY" };
                db.PasswordRecoveries.Add(demoRecovery);
            }
            var demoToken = NewToken();
            demoRecovery.ResetTokenHash = DemoTokenHash(demoToken);
            demoRecovery.ResetExpiresUtc = DateTime.UtcNow.AddMinutes(10);
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
            ViewBag.Token = demoToken;
            return View("ResetPassword");
        }
        if (IsLocalDemoRequest())
        {
            ViewBag.Error = "Student ID was not found or is not eligible for password reset.";
            return View();
        }
        var recovery = user == null ? null : await db.PasswordRecoveries.AsNoTracking().SingleOrDefaultAsync(r => r.UserId == user.Id);
        if (!HasSecurityQuestion(recovery))
        {
            ViewBag.Error = "Self-service recovery is unavailable. If this is your account, contact the administrator for a recovery code.";
            return View();
        }
        if (recovery!.LockedUntilUtc > DateTime.UtcNow)
        {
            ViewBag.Error = "Too many attempts. Try again later or contact the administrator.";
            return View();
        }
        ViewBag.Question = recovery.Question;
        return View("VerifySecurityQuestion");
    }

    [AllowAnonymous] [HttpGet]
    public IActionResult VerifySecurityQuestion(string? studentId) => RedirectToAction(nameof(ForgotPassword));

    [AllowAnonymous] [HttpPost] [ValidateAntiForgeryToken] [EnableRateLimiting("password-recovery")]
    public async Task<IActionResult> VerifySecurityQuestion(string? studentId, string? answer)
    {
        RecoveryHeaders();
        var id = StudentRegistrationRules.NormalizeStudentId(studentId);
        ViewBag.StudentId = id;
        // Serialise recovery changes and re-check the account on every attempt.
        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        var user = await FindRecoveryAccount(id);
        var recovery = user == null ? null : await db.PasswordRecoveries.FindAsync(user.Id);
        if (!HasSecurityQuestion(recovery))
        {
            TempData["RecoveryError"] = "Self-service recovery is unavailable. Contact the administrator for a recovery code.";
            return RedirectToAction(nameof(ForgotPassword));
        }
        ViewBag.Question = recovery!.Question;
        var now = DateTime.UtcNow;
        if (recovery.LockedUntilUtc > now)
        {
            ViewBag.Error = "Too many attempts. Try again after 15 minutes or contact the administrator.";
            return View();
        }
        if (recovery.LockedUntilUtc.HasValue)
        {
            recovery.LockedUntilUtc = null;
            recovery.FailedAttempts = 0;
        }
        var valid = false;
        if (!string.IsNullOrWhiteSpace(answer) && answer.Trim().Length <= 100)
        {
            try
            {
                valid = recoveryHasher.VerifyHashedPassword(recovery, recovery.AnswerHash, NormalizeAnswer(answer))
                    != PasswordVerificationResult.Failed;
            }
            catch (FormatException) { valid = false; }
        }
        if (!valid)
        {
            recovery.FailedAttempts++;
            if (recovery.FailedAttempts >= 5) recovery.LockedUntilUtc = now.AddMinutes(15);
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
            ViewBag.Error = recovery.LockedUntilUtc > now
                ? "Too many attempts. Try again after 15 minutes or contact the administrator."
                : "Incorrect security answer. Please try again.";
            return View();
        }
        recovery.FailedAttempts = 0;
        recovery.LockedUntilUtc = null;
        var token = NewToken();
        recovery.ResetTokenHash = TokenHash(token);
        recovery.ResetExpiresUtc = now.AddMinutes(10);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        ViewBag.Token = token;
        return View("ResetPassword");
    }

    [Authorize(Roles="Admin")] [HttpGet]
    public IActionResult IssueRecoveryCode()
    {
        RecoveryHeaders();
        return View();
    }

    [Authorize(Roles="Admin")] [HttpPost] [ValidateAntiForgeryToken] [EnableRateLimiting("password-recovery")]
    public async Task<IActionResult> IssueRecoveryCode(string? studentId, string? currentPassword, bool identityVerified)
    {
        RecoveryHeaders();
        var id = StudentRegistrationRules.NormalizeStudentId(studentId);
        ViewBag.StudentId = id;
        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var adminId)) return Forbid();
        var admin = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == adminId && u.Role == "Admin" && u.Status == "Active");
        if (admin == null || !identityVerified || hasher.VerifyHashedPassword(admin, admin.PasswordHash, currentPassword ?? "") == PasswordVerificationResult.Failed)
        {
            ViewBag.Error = "Verify the student's identity and enter your current administrator password.";
            return View();
        }
        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        var user = await FindRecoveryAccount(id);
        if (user == null)
        {
            ViewBag.Error = "No unique active student account was found. Check Student Management.";
            return View();
        }
        var recovery = await db.PasswordRecoveries.FindAsync(user.Id);
        if (recovery == null)
        {
            recovery = new PasswordRecovery { UserId = user.Id, Question = "Administrator recovery", AnswerHash = "ADMIN_CODE_ONLY" };
            db.PasswordRecoveries.Add(recovery);
        }
        // Keep existing security question settings. Issuing a code replaces older codes.
        var code = NewToken();
        recovery.ResetTokenHash = TokenHash(code);
        recovery.ResetExpiresUtc = DateTime.UtcNow.AddMinutes(10);
        recovery.FailedAttempts = 0;
        recovery.LockedUntilUtc = null;
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        logger.LogInformation("Admin {AdminId} issued a password recovery code for user {UserId}", adminId, user.Id);
        ViewBag.RecoveryCode = code;
        return View();
    }

    // Old demo link is no longer generated. A valid new code can still be submitted.
    [AllowAnonymous] [HttpGet]
    public IActionResult ResetPasswordReady(string? studentId, string? token) => RedirectToAction(nameof(ForgotPassword));

    [AllowAnonymous] [HttpGet]
    public IActionResult ResetPassword(string? studentId, string? token) => RedirectToAction(nameof(ForgotPassword));

    private async Task<string?> ValidResetTokenHash(string? studentId, string? token)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length != 64) return null;
        var user = await FindRecoveryAccount(studentId);
        var recovery = user == null ? null : await db.PasswordRecoveries.AsNoTracking().SingleOrDefaultAsync(r => r.UserId == user.Id);
        if (user == null || recovery?.ResetTokenHash == null || !recovery.ResetExpiresUtc.HasValue || recovery.ResetExpiresUtc.Value <= DateTime.UtcNow) return null;
        var stored = Encoding.ASCII.GetBytes(recovery.ResetTokenHash);
        var normal = TokenHash(token);
        if (CryptographicOperations.FixedTimeEquals(stored, Encoding.ASCII.GetBytes(normal))) return normal;
        if (IsLocalDemoAccount(user))
        {
            var demo = DemoTokenHash(token);
            if (CryptographicOperations.FixedTimeEquals(stored, Encoding.ASCII.GetBytes(demo))) return demo;
        }
        return null;
    }

    private async Task<bool> IsValidResetToken(string? studentId, string? token)
        => await ValidResetTokenHash(studentId, token) != null;

    [AllowAnonymous] [HttpPost] [ValidateAntiForgeryToken] [EnableRateLimiting("password-recovery")]
    public async Task<IActionResult> ResetPassword(string? studentId, string? token, string? newPassword, string? confirmPassword)
    {
        RecoveryHeaders();
        ViewBag.StudentId = StudentRegistrationRules.NormalizeStudentId(studentId);
        ViewBag.LocalDemo = IsLocalDemoRequest();
        ViewBag.Token = token;
        if (!await IsValidResetToken(studentId, token))
        {
            TempData["RecoveryError"] = "The recovery code is invalid or expired. Start again.";
            return RedirectToAction(nameof(ForgotPassword));
        }
        if (!StudentRegistrationRules.IsStrongPassword(newPassword ?? "") || newPassword != confirmPassword)
        {
            ViewBag.Error = "Use matching passwords with 8–64 characters, uppercase, lowercase, a number and a symbol.";
            return View();
        }
        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        var user = await FindRecoveryAccount(studentId);
        if (user == null) return RedirectToAction(nameof(ForgotPassword));
        var tokenHash = await ValidResetTokenHash(studentId, token);
        if (tokenHash == null) return RedirectToAction(nameof(ForgotPassword));
        var now = DateTime.UtcNow;
        // Consume the token atomically. Only the first valid submission may reset the password.
        var consumed = await db.PasswordRecoveries.Where(r => r.UserId == user.Id && r.ResetTokenHash == tokenHash && r.ResetExpiresUtc > now)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(r => r.ResetTokenHash, (string?)null)
                .SetProperty(r => r.ResetExpiresUtc, (DateTime?)null)
                .SetProperty(r => r.FailedAttempts, 0)
                .SetProperty(r => r.LockedUntilUtc, (DateTime?)null));
        if (consumed != 1)
        {
            TempData["RecoveryError"] = "The recovery code is invalid or expired. Start again.";
            return RedirectToAction(nameof(ForgotPassword));
        }
        var passwordHash = hasher.HashPassword(user, newPassword!);
        var updated = await db.Users.Where(u => u.Id == user.Id && u.Status == "Active" && u.StudentId == user.StudentId && u.Role == user.Role)
            .ExecuteUpdateAsync(setters => setters.SetProperty(u => u.PasswordHash, passwordHash));
        if (updated != 1) return RedirectToAction(nameof(ForgotPassword));
        await transaction.CommitAsync();
        logger.LogInformation("Password recovery completed for user {UserId}", user.Id);
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        TempData["Toast"] = "Password reset successfully. Sign in with your new password.";
        return RedirectToAction(nameof(Login));
    }

    [Authorize] [HttpPost] [ValidateAntiForgeryToken] public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);return RedirectToAction("Landing", "Home");
    }
}
