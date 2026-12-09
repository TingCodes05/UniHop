using System.Collections.Concurrent;
using System.Data;
using Microsoft.EntityFrameworkCore;
using UniHop.Data;
using UniHop.Models;
namespace UniHop.Services;
public static class RewardExpiryReminder
{
    private static readonly ConcurrentDictionary<int,DateTime> Checked=new();
    public static async Task Check(UniHopDb db,int uid)
    {
        var today=FinancePeriod.Today;
        if(Checked.TryGetValue(uid,out var last)&&last==today)return;
        if(!Checked.TryAdd(uid,today)&&!Checked.TryUpdate(uid,today,last))return;
        try
        {
            await new PointsExpiryService(db).SyncUserAsync(uid);
            var now=DateTime.UtcNow;var limit=now.AddDays(30);
            var expiries=await db.PointsLedger.AsNoTracking().Where(l=>l.UserId==uid&&l.Delta>0&&l.RemainingPoints>0&&l.ExpiresAt>now&&l.ExpiresAt<=limit).Select(l=>l.ExpiresAt).ToListAsync();
            var due=expiries.Where(e=>e.HasValue).Select(e=>FinancePeriod.Local(e!.Value).Date).Distinct().Select(d=>{var days=(d-today).Days;var stage=days<=1?1:days<=7?7:days<=14?14:30;return $"Reward points expire within {stage} day(s) on {d:dd MMM yyyy}. Open My Rewards.";}).ToList();
            if(due.Count==0)return;
            await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            var existing=await db.RideAlerts.AsNoTracking().Where(a=>a.RecipientId==uid&&a.Kind=="PointsExpiry"&&due.Contains(a.Detail)).Select(a=>a.Detail).ToListAsync();
            foreach(var detail in due.Except(existing))db.RideAlerts.Add(RideAlertDelivery.New(uid,0,"PointsExpiry","UniHop",detail));
            await db.SaveChangesAsync();await tx.CommitAsync();
        }
        catch{Checked.TryRemove(uid,out _);throw;}
    }
}
