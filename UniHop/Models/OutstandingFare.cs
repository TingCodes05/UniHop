using Microsoft.EntityFrameworkCore;
using UniHop.Data;
using UniHop.Models;

namespace UniHop.Services;

// Completed physical trips and settled fares are separate facts. Never clear debt by dismissing a notification.
public static class OutstandingFare
{
    public const string Message = "Payment required: settle your completed rides before booking another ride.";
    public static IQueryable<Booking> Query(UniHopDb db) => db.Bookings.AsNoTracking()
        .Where(b => b.Status == "Completed" && b.TotalFare != 0m &&
            !db.Payments.Any(p => p.BookingId == b.Id && p.Status == "Paid"));
    public static Task<bool> Has(UniHopDb db, int passengerId) => Query(db).AnyAsync(b => b.PassengerId == passengerId);
}
