using Microsoft.EntityFrameworkCore;
using UniHop.Data;
using System.Collections.Concurrent;
namespace UniHop.Services;
public static class SmartRideAlerts
{
    // Negative keys represent bookings, positive keys represent original ride requests.
    public static async Task Booking(UniHopDb db, RideAlertDelivery delivery, int bookingId, string kind, string sender, string detail, string recipient)
    {
        var trip=await (from b in db.Bookings.AsNoTracking() join r in db.RideOffers on b.RideOfferId equals r.Id where b.Id==bookingId select new {b.PassengerId,r.DriverId}).SingleOrDefaultAsync();
        if(trip==null)return;
        var ids=recipient=="both"?new[]{trip.PassengerId,trip.DriverId}:new[]{recipient=="driver"?trip.DriverId:trip.PassengerId};
        foreach(var id in ids.Distinct()) db.RideAlerts.Add(RideAlertDelivery.New(id,-bookingId,kind,sender,detail));
        await db.SaveChangesAsync(); await delivery.Changed(ids);
    }
    public static async Task Payment(UniHopDb db,RideAlertDelivery delivery,int paymentId,string sender)
    {
        var b=await db.Payments.AsNoTracking().Where(p=>p.Id==paymentId && p.Status=="Paid").Select(p=>(int?)p.BookingId).SingleOrDefaultAsync();
        if(b.HasValue)await Booking(db,delivery,b.Value,"PaymentPaid",sender,"Payment confirmed. Your payment record has been updated.","both");
    }
    private static readonly ConcurrentDictionary<int,DateTime> Presence=new();
    public static void Touch(int uid) { Presence[uid]=DateTime.UtcNow; }
    public static bool IsOnline(int uid) => Presence.TryGetValue(uid,out var stamp) && DateTime.UtcNow-stamp<TimeSpan.FromSeconds(70);
}
