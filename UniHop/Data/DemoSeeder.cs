using UniHop.Models;
using Microsoft.AspNetCore.Identity;
namespace UniHop.Data;
public static class DemoSeeder
{
    public static void Seed(UniHopDb db, IPasswordHasher<AppUser> hasher)
    {
        if (db.Users.Any()) return;
        AppUser Add(string name, string email, string role, string code, int points=0)
        {
            var u=new AppUser { FullName=name, Email=email, Role=role, StudentId=role=="Admin"?"":"DEMO2026", Phone="012-3456789", Status="Active", ReferralCode=code, Points=points };
            u.PasswordHash=hasher.HashPassword(u,"UniHop@123");db.Users.Add(u);return u;
        }
        var admin=Add("UniHop Administrator","admin@unihop.test","Admin","ADMIN000");
        var driver=Add("Jonathan Lai","driver@unihop.test","Driver","UHDRIVER");
        var passenger=Add("Michelle Foo","student@unihop.test","Passenger","UHSTUDENT",480);
        var passenger2=Add("Aina Rahman","aina@unihop.test","Passenger","UHAINA",120);
        db.SaveChanges();
        var v=new Vehicle{OwnerId=driver.Id,PlateNumber="VDM 4821",Make="Perodua",Model="Myvi",Colour="Silver",PassengerCapacity=3,InsuranceExpiry=DateTime.Today.AddDays(21),RoadTaxExpiry=DateTime.Today.AddDays(52)};
        db.Vehicles.Add(v);db.SaveChanges();
        var future=new RideOffer{DriverId=driver.Id,VehicleId=v.Id,Origin="Main Campus",Destination="Central Station",Departure=DateTime.Now.AddDays(2).Date.AddHours(8),SeatsOffered=3,EstimatedTripCost=18m,Status="Scheduled",Notes="Pickup near main gate"};
        var completed=new RideOffer{DriverId=driver.Id,VehicleId=v.Id,Origin="Library",Destination="Hostel Block C",Departure=DateTime.Now.AddDays(-2).Date.AddHours(17),SeatsOffered=3,EstimatedTripCost=15m,Status="Completed"};
        db.RideOffers.AddRange(future,completed);db.SaveChanges();
        var b1=new Booking{RideOfferId=future.Id,PassengerId=passenger.Id,Seats=1,PickupPoint="Main Gate",TotalFare=6m,Status="Confirmed"};
        var b2=new Booking{RideOfferId=completed.Id,PassengerId=passenger.Id,Seats=1,PickupPoint="Library",TotalFare=5m,Status="Completed"};
        db.Bookings.AddRange(b1,b2);db.SaveChanges();
        db.Payments.AddRange(new PaymentRecord{BookingId=b1.Id,Amount=6m,Method="Cash",Status="Pending"},new PaymentRecord{BookingId=b2.Id,Amount=5m,Method="DuitNow (record only)",Reference="DEMO-1003",Status="Paid"});
        db.Rewards.AddRange(new Reward{Title="Campus Café Voucher",Description="Demo redemption voucher",PointsRequired=300,Quantity=10,ValidUntil=DateTime.Today.AddMonths(5)},new Reward{Title="Priority Pickup Badge",Description="Non-cash demo reward",PointsRequired=150,Quantity=20,ValidUntil=DateTime.Today.AddMonths(3)});
        db.Reviews.Add(new TripReview{BookingId=b2.Id,ReviewerId=passenger.Id,Rating=5,Comment="Punctual and comfortable ride."});
        db.LostFound.Add(new LostFoundReport{ReporterId=passenger2.Id,Type="Lost",ItemName="Black wireless earbuds",Category="Electronics",Description="Last seen after evening trip",Location="Library entrance",IncidentDate=DateTime.Today.AddDays(-1)});
        db.PointsLedger.Add(new PointsEntry{UserId=passenger.Id,Delta=480,Reason="Demo opening points"});
        db.SaveChanges();
    }
}
