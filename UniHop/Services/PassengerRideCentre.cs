using Microsoft.EntityFrameworkCore;
using UniHop.Data;
using UniHop.Models;
namespace UniHop.Services;
public static class PassengerRideCentre
{
    // Display-only normalization of known legacy map labels, never a database update.
    public static string English(string value) => value.Replace("兵南邦", "Penampang").Replace("亞庇", "Kota Kinabalu").Replace("亚庇", "Kota Kinabalu").Replace("沙巴州", "Sabah").Replace("馬來西亞", "Malaysia").Replace("马来西亚", "Malaysia");
    public static async Task<PassengerRideCentreVm> Load(UniHopDb db, int uid, bool bookings, string? tab, string? q, string? type, string? sort, DateTime? from, DateTime? to, int page, int? requestId = null)
    {
        var requests = await db.PassengerRideRequests.AsNoTracking().Where(x=>x.PassengerId==uid).ToListAsync();
        var trips = await (from b in db.Bookings.AsNoTracking() join r in db.RideOffers.AsNoTracking() on b.RideOfferId equals r.Id
                           join d in db.Users.AsNoTracking() on r.DriverId equals d.Id into ds from d in ds.DefaultIfEmpty()
                           join v in db.Vehicles.AsNoTracking() on r.VehicleId equals v.Id into vs from v in vs.DefaultIfEmpty()
                           where b.PassengerId==uid select new PassengerRideCentreRow { Booking=b, Ride=r, Vehicle=v, DriverName=d==null?"Driver":d.FullName }).ToListAsync();
        var own = db.Bookings.AsNoTracking().Where(b=>b.PassengerId==uid);
        var payments = await db.Payments.AsNoTracking().Where(p=>p.Status!="Void" && own.Any(b=>b.Id==p.BookingId)).ToListAsync();
        var reviewed = (await db.Reviews.AsNoTracking().Where(r=>r.ReviewerId==uid && own.Any(b=>b.Id==r.BookingId)).Select(r=>r.BookingId).ToListAsync()).ToHashSet();
        var arrivals = (await db.RideAlerts.AsNoTracking().Where(a=>a.RecipientId==uid && a.Kind=="Arrived" && a.RideRequestId<0).Select(a=>-a.RideRequestId).ToListAsync()).ToHashSet();
        var driverIds = trips.Select(t=>t.Ride!.DriverId).Distinct().ToList();
        var ratings = await (from x in db.Reviews.AsNoTracking() join b in db.Bookings.AsNoTracking() on x.BookingId equals b.Id join r in db.RideOffers.AsNoTracking() on b.RideOfferId equals r.Id
            where driverIds.Contains(r.DriverId) && !x.IsHidden && x.ReviewerId==b.PassengerId && b.Status=="Completed" && db.Payments.Any(p=>p.BookingId==b.Id&&p.Status=="Paid")
            group x by r.DriverId into g select new {Id=g.Key, Count=g.Count(), Average=g.Average(x=>(double)x.Rating)}).ToDictionaryAsync(x=>x.Id);
        var byBooking = trips.ToDictionary(t=>t.Booking!.Id);
        var paymentByBooking = payments.GroupBy(p=>p.BookingId).ToDictionary(g=>g.Key,g=>g.OrderByDescending(p=>p.Status=="Paid").ThenByDescending(p=>p.Id).First());
        var requestByBooking = requests.Where(r=>r.BookingId.HasValue).GroupBy(r=>r.BookingId!.Value).ToDictionary(g=>g.Key,g=>g.OrderByDescending(r=>r.Id).First());
        foreach(var t in trips)
        {
            var id=t.Booking!.Id;
            t.Request=requestByBooking.GetValueOrDefault(id); t.Payment=paymentByBooking.GetValueOrDefault(id); t.Reviewed=reviewed.Contains(id); t.Arrived=arrivals.Contains(id);
            if(ratings.TryGetValue(t.Ride!.DriverId,out var rating)){t.Rating=rating.Average;t.RatingCount=rating.Count;}
            t.Status=PassengerRideCentreRow.ResolveStatus(t.Request?.Status,t.Booking.Status,t.Paid,t.Payment?.Status=="Pending",t.Arrived,false);
            if(t.Booking.Status=="Completed" && t.Payment?.Status is ("Rejected" or "Disputed"))t.Status="Payment Needs Attention";
        }
        var now=RideTiming.Now;
        var rows=bookings?trips:requests.Select(r=>{
            if(r.BookingId.HasValue && byBooking.TryGetValue(r.BookingId.Value,out var t))return t;
            var expired=r.Status=="Open" && (r.IsImmediate?r.Departure<now.AddMinutes(-RideTiming.ImmediateMinutes):r.Departure<=now);
            return new PassengerRideCentreRow{Request=r,Status=PassengerRideCentreRow.ResolveStatus(r.Status,null,false,false,false,expired)};
        }).Distinct().ToList();
        var counts=rows.GroupBy(r=>r.Category).ToDictionary(g=>g.Key,g=>g.Count()); counts["all"]=rows.Count;
        tab=tab is "pending" or "active" or "payment" or "completed" or "cancelled" or "expired" or "other"?tab:"all";
        type=type is "now" or "scheduled"?type:"all";sort=sort is "old" or "high" or "low"?sort:"new";
        q=(q??"").Trim();if(q.Length>150)q=q[..150];
        var filtered=rows.Where(r=>(tab=="all"||r.Category==tab)&&(type=="all"||r.RideType==type)
            &&(!from.HasValue||r.Departure.Date>=from.Value.Date)&&(!to.HasValue||r.Departure.Date<=to.Value.Date)
            &&(q.Length==0||English($"R-{r.Request?.Id} B-{r.Booking?.Id} {r.Origin} {r.Destination} {r.DriverName} {r.Vehicle?.PlateNumber} {r.Status}").Contains(q,StringComparison.OrdinalIgnoreCase)));
        filtered=sort switch {"old"=>filtered.OrderBy(r=>r.Created),"high"=>filtered.OrderByDescending(r=>r.Fare),"low"=>filtered.OrderBy(r=>r.Fare),_=>filtered.OrderByDescending(r=>requestId.HasValue&&r.Request?.Id==requestId).ThenByDescending(r=>r.Created)};
        var matching=filtered.ToList();const int size=8;var pages=Math.Max(1,(matching.Count+size-1)/size);page=Math.Clamp(page,1,pages);
        return new PassengerRideCentreVm{CompletedTrips=trips.Count(t=>t.Booking?.Status=="Completed"),CompletedDistanceMetres=trips.Where(t=>t.Booking?.Status=="Completed").Sum(t=>(long)(t.Request?.DistanceMetres??0)),Bookings=bookings,Rows=matching.Skip((page-1)*size).Take(size).ToList(),Counts=counts,Tab=tab,Search=q,Type=type,Sort=sort,From=from,To=to,Page=page,PageCount=pages,MatchingCount=matching.Count};
    }
}
