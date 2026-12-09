using UniHop.Data;
using UniHop.Models;
namespace UniHop.Services;
public static class VehicleEligibility
{
    public static IQueryable<Vehicle> Query(UniHopDb db, DateTime date)
    {
        var day=date.Date;
        return db.Vehicles.Where(v=>!v.IsDisabled && v.InsuranceExpiry.Date>=day && v.RoadTaxExpiry.Date>=day &&
            db.Users.Any(u=>u.Id==v.OwnerId && u.Role=="Driver" && u.Status=="Active") &&
            db.DriverApplications.Any(a=>a.DriverId==v.OwnerId && a.LicenceExpiry.Date>=day &&
                (v.VerificationStatus=="Approved" || (v.VerificationStatus==null && a.VehicleId==v.Id))));
    }
}
