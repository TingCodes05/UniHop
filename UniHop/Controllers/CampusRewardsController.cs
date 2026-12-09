using System.Data;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using UniHop.Data;
using UniHop.Models;
using UniHop.Services;

namespace UniHop.Controllers;
[Authorize(Roles="Passenger,Admin")]
[Route("campus-rewards")]
[ResponseCache(Location=ResponseCacheLocation.None,NoStore=true)]
public sealed class CampusRewardsController(UniHopDb db, PointsExpiryService expiry, IWebHostEnvironment env) : Controller
{
    private int Uid => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier),out var n)?n:0;
    private bool Admin => User.IsInRole("Admin");
    private DateTime Today => FinancePeriod.Today;
    private IActionResult Back(string message, bool ok=false,string tab="catalogue") {TempData[ok?"Toast":"Error"]=message;return RedirectToAction(nameof(Index),new{tab});}
    private IQueryable<Reward> Available() { var today=Today; return db.Rewards.Where(r=>r.Active&&r.Quantity>0&&r.ValidUntil>=today&&(r.OutletId==null||db.RewardOutlets.Any(o=>o.Id==r.OutletId&&o.Active))); }
    [HttpGet("")]
    public async Task<IActionResult> Index(string? tab,string? q,int outlet=0,bool redeemable=false,int page=1)
    {
        if(Uid<=0)return Forbid();
        var user=await db.Users.AsNoTracking().SingleOrDefaultAsync(u=>u.Id==Uid);if(user==null)return Forbid();
        tab=Admin?(tab is "outlets" or "redemptions" or "verify"?tab:"catalogue"):(tab is "history" or "redemptions" or "expiry"?tab:"catalogue");
        q=(q??"").Trim();if(q.Length>100)q=q[..100];
        var outlets=await db.RewardOutlets.AsNoTracking().OrderBy(o=>o.Name).ToListAsync();
        var all=await db.Rewards.AsNoTracking().ToListAsync();
        var names=all.ToDictionary(r=>r.Id,r=>r.Title);
        var available=all.Where(r=>r.Active&&r.Quantity>0&&r.ValidUntil.Date>=Today&&(r.OutletId==null||outlets.Any(o=>o.Id==r.OutletId&&o.Active))).ToList();
        var reds=await db.Redemptions.AsNoTracking().Where(r=>Admin||r.UserId==Uid).OrderByDescending(r=>r.RedeemedAt).ThenByDescending(r=>r.Id).ToListAsync();
        var ledger=Admin?new List<PointsEntry>():await db.PointsLedger.AsNoTracking().Where(x=>x.UserId==Uid).OrderByDescending(x=>x.RecordedAt).ThenByDescending(x=>x.Id).ToListAsync();
        var vm=new CampusRewardsVm{Balance=user.Points,Tab=tab,Query=q,Outlet=outlet,Redeemable=redeemable,Outlets=outlets.Where(o=>Admin||o.Active).ToList(),Names=names,RewardCount=available.Count,Stock=available.Sum(r=>r.Quantity),RedeemedCount=reds.Count,UsedCount=reds.Count(r=>r.UsedAt.HasValue),PointsSpent=reds.Sum(r=>r.PointsSpent),Next=available.Where(r=>r.PointsRequired>user.Points).OrderBy(r=>r.PointsRequired).FirstOrDefault()??available.OrderBy(r=>r.PointsRequired).FirstOrDefault(),Expiring=ledger.Where(l=>l.Delta>0&&l.RemainingPoints>0&&l.ExpiresAt>DateTime.UtcNow&&l.ExpiresAt<=DateTime.UtcNow.AddDays(30)).Sum(l=>l.RemainingPoints)};
        vm.Earned=ledger.Where(l=>l.Delta>0).Sum(l=>l.Delta);
        vm.ExpiredPoints=-ledger.Where(l=>l.Delta<0&&l.Reason.StartsWith("Expired points for entry #",StringComparison.Ordinal)).Sum(l=>l.Delta);
        if(Admin)vm.Popular=reds.GroupBy(r=>r.RewardId).Select(g=>new RewardPopularity(names.GetValueOrDefault(g.Key,"Reward #"+g.Key),g.Count(),g.Sum(r=>r.PointsSpent))).OrderByDescending(r=>r.Count).ThenBy(r=>r.Name).Take(5).ToList();
        if(Admin&&tab=="redemptions"){var ids=reds.Select(r=>r.UserId).Distinct().ToList();vm.Users=await db.Users.AsNoTracking().Where(u=>ids.Contains(u.Id)).ToDictionaryAsync(u=>u.Id,u=>u.FullName);}
        var matches=(Admin?all:all.Where(r=>r.Active&&(r.OutletId==null||outlets.Any(o=>o.Id==r.OutletId&&o.Active))).ToList()).Where(r=>(outlet==0||r.OutletId==outlet)&&(!redeemable||available.Any(a=>a.Id==r.Id)&&r.PointsRequired<=user.Points)&&(q==""||($"{r.Title} {r.Description} {outlets.FirstOrDefault(o=>o.Id==r.OutletId)?.Name}").Contains(q,StringComparison.OrdinalIgnoreCase))).OrderBy(r=>r.PointsRequired).ThenBy(r=>r.Id).ToList();
        var filteredReds=reds.Where(r=>q==""||($"{r.RewardTitle??names.GetValueOrDefault(r.RewardId)} {r.OutletName} {vm.Users.GetValueOrDefault(r.UserId)}").Contains(q,StringComparison.OrdinalIgnoreCase)).ToList();
        var points=ledger.Where(l=>tab!="expiry"||(l.Delta>0&&l.RemainingPoints>0&&l.ExpiresAt>DateTime.UtcNow)).ToList();
        if(tab=="expiry")points=points.OrderBy(l=>l.ExpiresAt).ToList();
        int size=tab=="catalogue"?9:12;int count=tab=="catalogue"?matches.Count:tab=="redemptions"?filteredReds.Count:points.Count;
        vm.Pages=Math.Max(1,(count+size-1)/size);vm.Page=Math.Clamp(page,1,vm.Pages);
        vm.Rewards=matches.Skip((vm.Page-1)*size).Take(size).ToList();vm.Redemptions=filteredReds.Skip((vm.Page-1)*size).Take(size).ToList();vm.Ledger=points.Skip((vm.Page-1)*size).Take(size).ToList();
        return View(vm);
    }
    [Authorize(Roles="Passenger")][HttpGet("confirm/{id:int}")]
    public async Task<IActionResult> Confirm(int id)
    {
        var user=await db.Users.AsNoTracking().SingleOrDefaultAsync(u=>u.Id==Uid);
        var r=await Available().AsNoTracking().SingleOrDefaultAsync(x=>x.Id==id);
        if(user==null||r==null||user.Points<r.PointsRequired)return Back("Reward not available or not enough points.");
        var outlet=await db.RewardOutlets.AsNoTracking().SingleOrDefaultAsync(o=>o.Id==r.OutletId);
        return View(new RewardConfirmVm(r,outlet?.Name??"UniHop",user.Points,Guid.NewGuid().ToString("D")));
    }
    [Authorize(Roles="Passenger")][HttpPost("redeem")][ValidateAntiForgeryToken]
    public async Task<IActionResult> Redeem(int rewardId,string requestKey,int quotedPoints)
    {
        if(!Guid.TryParseExact(requestKey,"D",out var key))return Back("Please open the reward confirmation again.");
        requestKey=key.ToString("D");
        try
        {
            db.ChangeTracker.Clear();
            await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            var prior=await db.Redemptions.AsNoTracking().SingleOrDefaultAsync(r=>r.RequestKey==requestKey);
            if(prior!=null)return prior.UserId==Uid&&prior.RewardId==rewardId?Back("This redemption is already recorded.",true,"redemptions"):BadRequest();
            await expiry.SyncUserAsync(Uid);
            var user=await db.Users.SingleOrDefaultAsync(u=>u.Id==Uid&&u.Role=="Passenger"&&u.Status=="Active");
            var reward=await Available().SingleOrDefaultAsync(r=>r.Id==rewardId);
            if(user==null||reward==null||reward.PointsRequired<=0||reward.PointsRequired!=quotedPoints||user.Points<reward.PointsRequired)return Back("Reward, price or points balance changed. Please review again.");
            var outlet=await db.RewardOutlets.AsNoTracking().SingleOrDefaultAsync(o=>o.Id==reward.OutletId);
            var code="UNI-"+Convert.ToHexString(RandomNumberGenerator.GetBytes(12));
            user.Points-=reward.PointsRequired;reward.Quantity--;
            db.Redemptions.Add(new RewardRedemption{UserId=Uid,RewardId=reward.Id,PointsSpent=reward.PointsRequired,RequestKey=requestKey,Code=code,RewardTitle=reward.Title,OutletName=outlet?.Name??"UniHop",VoucherValue=reward.VoucherValue,ValidUntil=reward.ValidUntil.Date});
            db.PointsLedger.Add(new PointsEntry{UserId=Uid,Delta=-reward.PointsRequired,Reason="Redeemed: "+reward.Title,RecordedAt=DateTime.UtcNow});
            await db.SaveChangesAsync();await expiry.SyncUserAsync(Uid);await tx.CommitAsync();
            return Back("Reward redeemed. Your voucher is available in My Redemptions.",true,"redemptions");
        }
        catch(Exception ex) when(ex is DbUpdateException or System.Data.Common.DbException){db.ChangeTracker.Clear();return Back("Redemption could not be completed. Check My Redemptions before trying again.",false,"redemptions");}
    }
    [Authorize(Roles="Admin")][HttpGet("reward/edit/{id:int?}")]
    public async Task<IActionResult> EditReward(int? id)
    {
        var r=id.HasValue?await db.Rewards.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==id):new Reward{ValidUntil=Today.AddMonths(6)};if(r==null)return NotFound();
        ViewBag.Outlets=await db.RewardOutlets.AsNoTracking().OrderBy(o=>o.Name).ToListAsync();return View(r);
    }
    [Authorize(Roles="Admin")][HttpPost("reward/save")][ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveReward(int id,string title,string? description,int? outletId,int? voucherValue,int pointsRequired,int quantity,int originalQuantity,DateTime validUntil,bool active,IFormFile? image)
    {
        title=(title??"").Trim();description=(description??"").Trim();
        if(!ModelState.IsValid||title.Length is <1 or >90||description.Length>300||pointsRequired is <1 or >100000||quantity is <0 or >10000||voucherValue is <1 or >1000||validUntil.Year is <2020 or >2100||(active&&validUntil.Date<Today))return Back("Check reward details, points, stock and expiry date.");
        try{
            db.ChangeTracker.Clear();await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            if(outletId.HasValue&&!await db.RewardOutlets.AnyAsync(o=>o.Id==outletId))return Back("Choose a valid outlet.");
            var r=id==0?new Reward():await db.Rewards.SingleOrDefaultAsync(x=>x.Id==id);if(r==null)return NotFound();
            if(id!=0&&r.Quantity!=originalQuantity)return Back("Stock changed since you opened this form. Reopen it before saving.");
            if(image!=null)r.ImageKey=await SaveImage(image);
            r.Title=title;r.Description=description;r.OutletId=outletId;r.VoucherValue=voucherValue;r.PointsRequired=pointsRequired;r.Quantity=quantity;r.ValidUntil=validUntil.Date;r.Active=active;
            if(id==0)db.Rewards.Add(r);await db.SaveChangesAsync();Log(r.Id,id==0?"Created reward":"Updated reward");await db.SaveChangesAsync();await tx.CommitAsync();return Back("Reward saved.",true);
        }catch(InvalidOperationException ex){return Back(ex.Message);}catch(Exception ex)when(ex is DbUpdateException or System.Data.Common.DbException or IOException){return Back("Could not save reward. Please try again.");}
    }
    [Authorize(Roles="Admin")][HttpPost("reward/toggle/{id:int}")][ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleReward(int id,bool active)
    {
        var r=await db.Rewards.FindAsync(id);if(r==null)return NotFound();if(active&&r.ValidUntil.Date<Today)return Back("Extend the expiry date before activating.");
        r.Active=active;Log(id,active?"Activated reward":"Deactivated reward");await db.SaveChangesAsync();return Back("Reward status updated.",true);
    }
    [Authorize(Roles="Admin")][HttpGet("outlet/edit/{id:int?}")]
    public async Task<IActionResult> EditOutlet(int? id)
    {var o=id.HasValue?await db.RewardOutlets.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==id):new RewardOutlet();return o==null?NotFound():View(o);}
    [Authorize(Roles="Admin")][HttpPost("outlet/save")][ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveOutlet(int id,string name,bool active,IFormFile? image)
    {
        name=(name??"").Trim();if(name.Length is <1 or >90)return Back("Enter a valid outlet name.",false,"outlets");
        try{db.ChangeTracker.Clear();await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            if(await db.RewardOutlets.AnyAsync(x=>x.Id!=id&&x.Name.ToLower()==name.ToLower()))return Back("Outlet name already exists.",false,"outlets");
            var o=id==0?new RewardOutlet():await db.RewardOutlets.SingleOrDefaultAsync(x=>x.Id==id);if(o==null)return NotFound();
            if(image!=null)o.ImageKey=await SaveImage(image);o.Name=name;o.Active=active;if(id==0)db.RewardOutlets.Add(o);await db.SaveChangesAsync();Log(o.Id,id==0?"Created reward outlet":"Updated reward outlet");await db.SaveChangesAsync();await tx.CommitAsync();return Back("Outlet saved.",true,"outlets");
        }catch(InvalidOperationException ex){return Back(ex.Message,false,"outlets");}catch(Exception ex)when(ex is DbUpdateException or System.Data.Common.DbException or IOException){return Back("Could not save outlet.",false,"outlets");}
    }
    // Verification is a deliberate two-step admin operation; codes are never put in URLs.
    [Authorize(Roles="Admin")][HttpPost("verify")][ValidateAntiForgeryToken]
    public async Task<IActionResult> Verify(string code)
    {
        code=(code??"").Trim().ToUpperInvariant();if(code.Length!=28||!code.StartsWith("UNI-"))return Back("Enter a valid voucher code.",false,"verify");
        var r=await db.Redemptions.AsNoTracking().SingleOrDefaultAsync(x=>x.Code==code);if(r==null)return Back("Voucher not found.",false,"verify");
        return View("Verify",r);
    }
    [Authorize(Roles="Admin")][HttpPost("use")][ValidateAntiForgeryToken]
    public async Task<IActionResult> Use(string code,bool verified)
    {
        code=(code??"").Trim().ToUpperInvariant();if(!verified||code.Length!=28||!code.StartsWith("UNI-"))return Back("Confirm verification and enter a valid code.",false,"verify");
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var today=Today;var now=DateTime.UtcNow;var uid=Uid;
        var changed=await db.Redemptions.Where(r=>r.Code==code&&r.UsedAt==null&&r.ValidUntil>=today).ExecuteUpdateAsync(s=>s.SetProperty(r=>r.UsedAt,(DateTime?)now).SetProperty(r=>r.UsedById,(int?)uid));
        if(changed!=1)return Back("Voucher is expired, already used or invalid.",false,"verify");
        var id=await db.Redemptions.Where(r=>r.Code==code).Select(r=>r.Id).SingleAsync();Log(id,"Redeemed voucher marked used");await db.SaveChangesAsync();await tx.CommitAsync();return Back("Voucher marked used. It cannot be used again.",true,"redemptions");
    }
    [HttpGet("export")]
    public async Task<IActionResult> Export(string? type)
    {
        static string Csv(string? s){s??="";if(s.Length>0&&"=+-@\t\r\n".Contains(s[0]))s="'"+s;return "\""+s.Replace("\"","\"\"")+"\"";}
        if(type=="catalogue")
        {
            IQueryable<Reward> catalogue=Admin?db.Rewards:Available();
            var outlets=await db.RewardOutlets.AsNoTracking().ToDictionaryAsync(o=>o.Id,o=>o.Name);
            var rewards=await catalogue.AsNoTracking().OrderBy(r=>r.Title).ToListAsync();
            var text=new StringBuilder("Reward ID,Reward,Outlet,Points required,Stock,Valid until,Active\r\n");
            foreach(var r in rewards)text.AppendLine(string.Join(",",r.Id,Csv(r.Title),Csv(r.OutletId.HasValue?outlets.GetValueOrDefault(r.OutletId.Value):"UniHop"),r.PointsRequired,r.Quantity,Csv(r.ValidUntil.ToString("yyyy-MM-dd")),r.Active));
            return File(new UTF8Encoding(true).GetBytes(text.ToString()),"text/csv","unihop-reward-catalogue.csv");
        }
        if(type=="history"&&!Admin)
        {
            var entries=await db.PointsLedger.AsNoTracking().Where(l=>l.UserId==Uid).OrderByDescending(l=>l.RecordedAt).ToListAsync();
            var text=new StringBuilder("Date (MYT),Reason,Points,Remaining batch points,Expires (MYT)\r\n");
            foreach(var l in entries)text.AppendLine(string.Join(",",Csv(FinancePeriod.Local(l.RecordedAt).ToString("yyyy-MM-dd HH:mm")),Csv(l.Reason),l.Delta,l.RemainingPoints,Csv(l.ExpiresAt.HasValue?FinancePeriod.Local(l.ExpiresAt.Value).ToString("yyyy-MM-dd HH:mm"):"")));
            return File(new UTF8Encoding(true).GetBytes(text.ToString()),"text/csv","unihop-points-history.csv");
        }
        var names=await db.Rewards.AsNoTracking().ToDictionaryAsync(r=>r.Id,r=>r.Title);
        var rows=await db.Redemptions.AsNoTracking().Where(r=>Admin||r.UserId==Uid).OrderByDescending(r=>r.RedeemedAt).ToListAsync();
        var sb=new StringBuilder("Redemption ID,Reward,Outlet,Points,Date (MYT),Status\r\n");
        foreach(var r in rows)sb.AppendLine(string.Join(",",r.Id,Csv(r.RewardTitle??names.GetValueOrDefault(r.RewardId)),Csv(r.OutletName),r.PointsSpent,Csv(FinancePeriod.Local(r.RedeemedAt).ToString("yyyy-MM-dd HH:mm")),Csv(CampusRewardsVm.Status(r))));
        return File(new UTF8Encoding(true).GetBytes(sb.ToString()),"text/csv","unihop-redemptions.csv");
    }
    private void Log(int id,string action)=>db.AdminActivities.Add(new AdminActivity{ActorId=Uid,TargetId=id,Action=action});
    private string ImageRoot=>Path.Combine(env.ContentRootPath,"App_Data","RewardImages");
    private async Task<string> SaveImage(IFormFile image)
    {
        if(image.Length<12||image.Length>5*1024*1024)throw new InvalidOperationException("Choose a JPG, PNG or WebP image up to 5 MB.");
        await using var input=image.OpenReadStream();var h=new byte[12];await input.ReadExactlyAsync(h);
        string? ext=h[0]==255&&h[1]==216&&h[2]==255?"jpg":h.AsSpan(0,8).SequenceEqual(new byte[]{137,80,78,71,13,10,26,10})?"png":Encoding.ASCII.GetString(h,0,4)=="RIFF"&&Encoding.ASCII.GetString(h,8,4)=="WEBP"?"webp":null;
        if(ext==null)throw new InvalidOperationException("Choose a valid JPG, PNG or WebP image.");
        var key=Guid.NewGuid().ToString("N")+"."+ext;Directory.CreateDirectory(ImageRoot);await using var output=System.IO.File.Create(Path.Combine(ImageRoot,key));await output.WriteAsync(h);await input.CopyToAsync(output);return key;
    }
    [HttpGet("image/{key}")]
    public async Task<IActionResult> Image(string key)
    {
        if(!System.Text.RegularExpressions.Regex.IsMatch(key??"",@"\A[0-9a-f]{32}\.(jpg|png|webp)\z"))return NotFound();
        if(!await db.Rewards.AnyAsync(r=>r.ImageKey==key&&(Admin||r.Active))&&!await db.RewardOutlets.AnyAsync(o=>o.ImageKey==key&&(Admin||o.Active)))return NotFound();
        var path=Path.Combine(ImageRoot,key);if(!System.IO.File.Exists(path))return NotFound();Response.Headers["X-Content-Type-Options"]="nosniff";
        return PhysicalFile(path,key.EndsWith(".jpg")?"image/jpeg":key.EndsWith(".png")?"image/png":"image/webp");
    }
}
