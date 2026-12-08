using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using UniHop.Data;
using UniHop.Services;
using UniHop.Models;

namespace UniHop.Controllers;
[Authorize(Roles="Driver")]
[ResponseCache(NoStore=true, Location=ResponseCacheLocation.None)]
public sealed class DriverPayoutController(PrivatePaymentFiles files,UniHopDb db, WalletWithdrawalService withdrawals,RideAlertDelivery delivery):Controller
{
    private int Uid=>int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier),out var id)?id:0;
    [HttpGet] public async Task<IActionResult> Index(string? method)
    {
        var transactions = await withdrawals.PaidRowsAsync(Uid);
        ViewBag.AllWalletRows = transactions;
        ViewBag.QrRows = transactions.Where(p => p.Method == "UniHop QR").ToList();
        var channel = method is "cash" or "qr" or "directqr" or "other" ? method : "all";
        ViewBag.Channel = channel;
        ViewBag.WalletRows = transactions.Where(row => channel == "all" || row.Channel == channel).ToList();
        ViewBag.WalletTotal = transactions.Sum(row => row.DriverShare);
        ViewBag.ChannelTotals = transactions.GroupBy(row => row.Channel).ToDictionary(group => group.Key,
            group => new DriverWalletRow { Gross = group.Sum(row => row.Gross), Commission = group.Sum(row => row.Commission) });
        var canWithdraw = db.Database.IsSqlite() || db.Database.IsSqlServer();
        ViewBag.CanWithdraw = canWithdraw;
        var history = canWithdraw ? withdrawals.GetRequests(Uid) : new List<WalletWithdrawal>();
        var earnedCents = transactions.Where(p => p.Method == "UniHop QR").Sum(p => (long)decimal.Round(p.DriverShare * 100m, 0, MidpointRounding.AwayFromZero));
        var reservedCents = history.Where(x => x.Status is "Pending" or "Approved" or "Transferred").Sum(x => x.AmountCents);
        ViewBag.WithdrawalHistory = history;
        ViewBag.AvailableBalance = Math.Max(0m, (earnedCents - reservedCents) / 100m);
        ViewBag.PendingWithdrawal = history.Where(x => x.Status is "Pending" or "Approved").Sum(x => x.Amount);
        return View(files.GetDriver(Uid));
    }
    [HttpPost][ValidateAntiForgeryToken]
    public async Task<IActionResult> Save(string bankName,string accountName,string accountNumber,IFormFile? qrImage,string? otherBankName = null)
    {
        bankName=(bankName??"").Trim();accountName=(accountName??"").Trim();accountNumber=(accountNumber??"").Trim();
        var standardBanks = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Maybank", "CIMB Bank", "Public Bank", "RHB Bank", "Hong Leong Bank", "Bank Islam" };
        if (string.Equals(bankName, "Other Bank", StringComparison.OrdinalIgnoreCase))
        {
            bankName = (otherBankName ?? "").Trim();
            if (string.IsNullOrWhiteSpace(bankName))
            {
                TempData["Error"] = "Please enter your bank name.";
                return RedirectToAction(nameof(Index), new { tab = "withdrawals" });
            }
        }
        else if (!standardBanks.Contains(bankName))
        {
            TempData["Error"] = "Please select a bank from the list.";
            return RedirectToAction(nameof(Index), new { tab = "withdrawals" });
        }
        if(bankName.Length>80||accountName.Length>100||accountNumber.Length>40){TempData["Error"]="Account details exceed allowed length.";return RedirectToAction(nameof(Index), new { tab = "withdrawals" });}
        if(!string.IsNullOrWhiteSpace(accountNumber) && !System.Text.RegularExpressions.Regex.IsMatch(accountNumber,@"^[0-9\- ]{6,40}$"))
        {TempData["Error"]="Enter a valid bank account number.";return RedirectToAction(nameof(Index), new { tab = "withdrawals" });}
        var old=files.GetDriver(Uid);
        var info=new DriverPayoutInfo{BankName=bankName,AccountName=accountName,AccountNumber=accountNumber,QrFile=old.QrFile};
        try{if(qrImage!=null && qrImage.Length>0)await files.SaveDriverQrAsync(Uid,qrImage);}
        catch(InvalidOperationException ex){TempData["Error"]=ex.Message;return RedirectToAction(nameof(Index), new { tab = "withdrawals" });}
        files.SaveDriver(Uid,info);
        TempData["Toast"]="Bank payout details saved.";
        return RedirectToAction(nameof(Index), new { tab = "withdrawals" });
    }
    [HttpPost][ValidateAntiForgeryToken]
    public async Task<IActionResult> RequestWithdrawal(decimal amount, Guid requestToken)
    {
        if (!db.Database.IsSqlite() && !db.Database.IsSqlServer()) return BadRequest("Unsupported withdrawal database.");
        if (!ModelState.IsValid) { TempData["Error"] = "Enter a valid amount."; return RedirectToAction(nameof(Index), new { tab = "withdrawals" }); }
        var (ok, message) = await withdrawals.WithdrawDemoAsync(Uid, amount, files.GetDriver(Uid), requestToken);
        if(ok && !message.Contains("already recorded",StringComparison.OrdinalIgnoreCase)) {
            var earned = await withdrawals.EarnedCentsAsync(Uid);
            var reserved = withdrawals.GetRequests(Uid).Where(w=>w.Status is "Pending" or "Approved" or "Transferred").Sum(w=>w.AmountCents);
            var remaining = Math.Max(0m,(earned-reserved)/100m);
            db.RideAlerts.Add(RideAlertDelivery.New(Uid,0,"Withdrawal","UniHop",$"RM {amount:0.00} withdrawal approved internally. Remaining available balance: RM {remaining:0.00}. No bank transfer has occurred."));
            await db.SaveChangesAsync();await delivery.Changed(new[]{Uid});
        }
        TempData[ok ? "Toast" : "Error"] = message;
        return RedirectToAction(nameof(Index), new { tab = "withdrawals" });
    }
    [HttpPost][ValidateAntiForgeryToken]
    public async Task<IActionResult> CancelPendingWithdrawal(long id)
    {
        if (!db.Database.IsSqlite() && !db.Database.IsSqlServer()) return BadRequest("Unsupported withdrawal database.");
        var ok = ModelState.IsValid && await withdrawals.CancelPendingAsync(Uid, id);
        TempData[ok ? "Toast" : "Error"] = ok
            ? "Pending request cancelled. The amount is available in your wallet again."
            : "This request cannot be cancelled. Only your own pending requests can be cancelled.";
        return RedirectToAction(nameof(Index), new { tab = "withdrawals" });
    }
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveQr(IFormFile? qrImage)
    {
        if (qrImage == null || qrImage.Length == 0)
            TempData["Error"] = "Choose your reusable bank receiving QR image.";
        else
        {
            try
            {
                await files.SaveDriverQrAsync(Uid, qrImage);
                TempData["Toast"] = "Receiving QR saved for your bookings.";
            }
            catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; }
        }
        return RedirectToAction(nameof(Index), new { tab = "withdrawals" });
    }

    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [HttpGet] public IActionResult MyQr()
    {
        var blob=files.ReadImage(files.GetDriver(Uid).QrFile);return blob is null?NotFound():File(blob.Value.Item1,blob.Value.Item2);
    }
}
