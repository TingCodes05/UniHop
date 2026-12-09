using Microsoft.EntityFrameworkCore;
using UniHop.Data;
namespace UniHop.Services;
public static class PassengerBookingConflict
{
    public static async Task<bool> Exists(UniHopDb db,int uid,DateTime start,int? seconds,int? excludeId=null) => (await Find(db,uid,start,seconds,excludeId))!=null;
    public static async Task<string?> Find(UniHopDb db,int uid,DateTime start,int? seconds,int? excludeId=null)
    {
        var now=RideTiming.Now;var cutoff=now.AddMinutes(-RideTiming.ImmediateMinutes);
        var open=await db.PassengerRideRequests.AsNoTracking().Where(q=>q.PassengerId==uid && q.Id!=excludeId && q.Status=="Open" && (q.IsImmediate?q.Departure>=cutoff:q.Departure>now)).Select(q=>new {q.Id,q.Departure,q.EstimatedDurationSeconds,q.IsImmediate}).ToListAsync();
        var conflict=open.FirstOrDefault(q=>RideTiming.Overlaps(start,seconds,q.IsImmediate?now:q.Departure,q.EstimatedDurationSeconds));if(conflict!=null)return $"R-{conflict.Id}";
        var booked=await (from b in db.Bookings.AsNoTracking() join r in db.RideOffers.AsNoTracking() on b.RideOfferId equals r.Id
            where b.PassengerId==uid && (b.Status=="Requested"||b.Status=="Confirmed"||b.Status=="Boarded")
            select new {b.Id,b.Status,r.Departure,Duration=db.PassengerRideRequests.Where(q=>q.BookingId==b.Id).Select(q=>q.EstimatedDurationSeconds).FirstOrDefault()}).ToListAsync();
        var match=booked.FirstOrDefault(b=>(b.Status=="Boarded" && start<=now.AddMinutes(RideTiming.BufferMinutes))||RideTiming.Overlaps(start,seconds,b.Departure,b.Duration));return match==null?null:$"B-{match.Id}";
    }
}
