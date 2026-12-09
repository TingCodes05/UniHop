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
            var vehicles=await db.Vehicles.AsNoTracking().Where(v=>v.OwnerId==uid&&(v.VerificationStatus=="Approved"||(v.Id==app.VehicleId&&v.VerificationStatus==null))).ToListAsync();
            var due=new List<string>();
            void Add(string label,DateTime expiry)
            {
                int days=(expiry.Date-today).Days;
                if(days>30)return;
                string stage=days<0?"expired":days<=1?"within 1 day":days<=7?"within 7 days":days<=14?"within 14 days":"within 30 days";
                due.Add($"{label} {stage} (expiry {expiry:yyyy-MM-dd}). Open Vehicle Centre to update.");
            }
            Add("Driving licence",app.LicenceExpiry);
            foreach(var vehicle in vehicles){Add(vehicle.PlateNumber+": Insurance",vehicle.InsuranceExpiry);Add(vehicle.PlateNumber+": Road tax",vehicle.RoadTaxExpiry);}
            if(due.Count==0)return;
            await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
            var existing=await db.RideAlerts.AsNoTracking().Where(a=>a.RecipientId==uid&&a.Kind=="DocExpiry"&&due.Contains(a.Detail)).Select(a=>a.Detail).ToListAsync();
            foreach(var detail in due.Except(existing))db.RideAlerts.Add(RideAlertDelivery.New(uid,0,"DocExpiry","UniHop",detail));
            await db.SaveChangesAsync();await tx.CommitAsync();
        }
        catch {Checked.TryRemove(uid,out _);throw;}
    }
}
