using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using UniHop.Data;
using UniHop.Models;
namespace UniHop.Services;
public static class DocumentExpiryReminder
{
    private static readonly ConcurrentDictionary<int,DateTime> Checked=new();
    public static async Task Check(UniHopDb db,int uid)
    {
        var today=FinancePeriod.Today;
        if(Checked.TryGetValue(uid,out var last)&&last==today)return;
        if(!Checked.TryAdd(uid,today)&&!Checked.TryUpdate(uid,today,last))return;
        try
        {
            var app=await db.DriverApplications.AsNoTracking().SingleOrDefaultAsync(a=>a.DriverId==uid);
            if(app==null)return;
            var vehicle=await db.Vehicles.AsNoTracking().SingleOrDefaultAsync(v=>v.Id==app.VehicleId&&v.OwnerId==uid);
            if(vehicle==null)return;
            var due=new List<string>();
            foreach(var item in new[]{("Driving licence",app.LicenceExpiry),("Insurance",vehicle.InsuranceExpiry),("Road tax",vehicle.RoadTaxExpiry)})
            {
                int days=(item.Item2.Date-today).Days;
                if(days>30)continue;
                string stage=days<0?"expired":days<=1?"within 1 day":days<=7?"within 7 days":"within 30 days";
                due.Add($"{vehicle.PlateNumber}: {item.Item1} {stage} (expiry {item.Item2:yyyy-MM-dd}). Open Document Renewal to update.");
            }
            if(due.Count==0)return;
            await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
            var existing=await db.RideAlerts.AsNoTracking().Where(a=>a.RecipientId==uid&&a.Kind=="DocExpiry"&&due.Contains(a.Detail)).Select(a=>a.Detail).ToListAsync();
            foreach(var detail in due.Except(existing))db.RideAlerts.Add(RideAlertDelivery.New(uid,0,"DocExpiry","UniHop",detail));
            await db.SaveChangesAsync();await tx.CommitAsync();
        }
        catch {Checked.TryRemove(uid,out _);throw;}
    }
}
