using System.Globalization;
using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using UniHop.Data;
using UniHop.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;

namespace UniHop.Services;

public class ModuleService(UniHopDb db, IPasswordHasher<AppUser> hasher, GoogleRouteFareService fareService, DriverDocumentStore driverStore)
{
    private readonly CultureInfo culture=CultureInfo.InvariantCulture;
    public static readonly string[] Names = ["users","vehicles","rides","bookings","payments","reviews","rewards","lostfound"];
    public static string Title(string mod) => mod switch
    {
        "users" => "Student Management", "vehicles" => "Vehicle Management", "rides" => "Ride Offer Management",
        "bookings" => "Passenger Booking Management", "payments" => "Payment & Cost Sharing", "reviews" => "Rating, Review & Safety",
        "rewards" => "Rewards & Loyalty Management", "lostfound" => "Lost & Found Management", _ => "Module"
    };
    public static string Subtitle(string mod) => mod switch
    {
        "users" => "Manage registered campus users and their verification status.",
        "vehicles" => "Keep driver vehicles and document expiry dates up to date.",
        "rides" => "Publish and manage scheduled carpool journeys.",
        "bookings" => "Manage passenger booking records, booking status and trip details.",
        "payments" => "Track payment claims, driver verification and cost sharing.",
        "reviews" => "Feedback linked to completed campus rides.",
        "rewards" => "Reward catalogue, loyalty points and redemptions.",
        "lostfound" => "Report and manage lost or found items from campus trips.", _ => ""
    };
    // Menu visibility is not security. Keep the same role checks on every module route.
    public static bool CanSee(string mod, string role) => Names.Contains(mod) && role switch
    {
        "Admin" => true,
        "Driver" => mod is "vehicles" or "bookings" or "payments" or "reviews" or "lostfound",
        "Passenger" => mod is "bookings" or "payments" or "reviews" or "rewards" or "lostfound",
        _ => false
    };
    public static bool CanEdit(string mod, string role) => role == "Admin" || mod switch
    {
        "vehicles" or "rides" => role == "Driver",
        "bookings" => role == "Passenger",
        "reviews" => role is "Passenger" or "Driver",
        "lostfound" => role is "Passenger" or "Driver",
        _ => false
    };
    private static string Money(decimal d)=>"RM "+d.ToString("0.00",CultureInfo.InvariantCulture);
    private static string Date(DateTime d)=>d.ToString("dd MMM yyyy",CultureInfo.InvariantCulture);
    private static string DateTimeText(DateTime d)=>d.ToString("dd MMM yyyy · hh:mm tt",CultureInfo.InvariantCulture);
    private static RowVm R(int id, params object?[] cells)=>new(){Id=id,Cells=cells.Select(x=>x?.ToString()??"-").ToList()};

    public ModuleVm List(string mod, int uid, string role, bool upcoming = false)
    {
        var upcomingOnly = upcoming && mod == "bookings" && role == "Driver";
        var m=new ModuleVm{Slug=mod, UpcomingOnly=upcomingOnly,
             Title=upcomingOnly ? "My upcoming rides" : mod=="bookings" && role=="Passenger" ? "My Bookings" :
                   mod=="bookings" && role=="Driver" ? "Passenger Bookings" :
                   mod=="rides" && role=="Driver" ? "My Ride Offers" :
                   mod=="vehicles" && role=="Driver" ? "My Vehicles" :
                   mod=="reviews" && role=="Driver" ? "My Trip Reviews" :
                   mod=="payments" && role=="Passenger" ? "My Payment History" :
                   mod=="rewards" && role=="Passenger" ? "My Rewards & Redemptions" : Title(mod),
             Subtitle=upcomingOnly ? "Your upcoming pickups and trips already in progress, ordered by departure." : mod=="bookings" && role=="Passenger" ?
                 "See upcoming rides, review your driver and vehicle, and manage your reservations." :
                 mod=="bookings" && role=="Driver" ?
                 "See passengers booked on your own carpool rides." :
                 mod=="rides" && role=="Driver" ?
                 "Publish and manage the campus rides you offer." :
                 mod=="vehicles" && role=="Driver" ?
                 "Maintain your vehicles and document expiry dates." :
                 mod=="reviews" && role=="Driver" ?
                 "Reviews written by you or your passengers for rides you drove." :
                 mod=="reviews" && role=="Passenger" ?
                 "Reviews written by you or by drivers for your bookings." :
                 mod=="payments" && role=="Passenger" ?
                 "Check the amount, method and status of payment records linked to your bookings." :
                 mod=="rewards" && role=="Passenger" ?
                 "Browse available rewards, spend earned points and review your redemptions." : Subtitle(mod),
            // Passenger bookings must start by selecting a specific ride from Find a Ride.
            CanCreate = mod != "users" && CanEdit(mod, role)
                && (mod != "bookings" || role == "Admin")
                && (mod != "reviews" || (role is "Passenger" or "Driver")),

            CanManage = CanEdit(mod, role)
        };
        switch(mod)
        {
            case "users":
                m.Headers=["Name","Email","Role","Status","Points"];
                m.Rows=db.Users.OrderBy(x=>x.Id).ToList().Select(x=>{
                    var row=R(x.Id,x.FullName,x.Email,x.Role,x.Status,x.Points+" pts");
                    // Pending/rejected applications and inactive accounts have separate status workflows.
                    row.AllowDelete=x.Id!=uid && (x.Status is "Active" or "Suspended");
                    return row;
                }).ToList();break;
            case "vehicles":
                m.Headers=["Plate","Vehicle","Capacity","Insurance expiry","Road tax expiry","Availability","Verification"];
                m.Rows=db.Vehicles.Where(x=>role=="Admin" || x.OwnerId==uid).OrderByDescending(x=>x.Id).ToList().Select(x=>R(x.Id,x.PlateNumber,x.Make+" "+x.Model,x.PassengerCapacity+" seats",Date(x.InsuranceExpiry),Date(x.RoadTaxExpiry),x.IsDisabled?"Inactive":"Enabled",x.VerificationStatus??"Legacy — see vehicle centre")).ToList();break;
            case "rides":
                m.Headers=["Route","Departure","Seats left","Cost sharing","Status"];
                var used=db.Bookings.Where(x=>x.Status!="Cancelled").ToList().GroupBy(x=>x.RideOfferId).ToDictionary(x=>x.Key,x=>x.Sum(y=>y.Seats));
                m.Rows=db.RideOffers.Where(x=>role!="Driver" || x.DriverId==uid).OrderByDescending(x=>x.Departure).ToList().Select(x=>{
                    var row=R(x.Id,x.Origin+" → "+x.Destination,DateTimeText(x.Departure),
                        (x.SeatsOffered-used.GetValueOrDefault(x.Id))+" / "+x.SeatsOffered,Money(x.FarePerSeat)+" / seat",x.Status);
                    row.AllowEdit=role=="Admin" && x.Status=="Scheduled" && !db.PassengerRideRequests.Any(q=>q.BookingId.HasValue && db.Bookings.Any(b=>b.Id==q.BookingId && b.RideOfferId==x.Id));
                    row.CanComplete=row.AllowEdit;
                    row.AllowDelete=role=="Admin" && x.Status=="Scheduled" && !db.PassengerRideRequests.Any(q=>q.BookingId.HasValue && db.Bookings.Any(b=>b.Id==q.BookingId && b.RideOfferId==x.Id));
                    return row;
                }).ToList();break;
            case "bookings":
                m.Headers=["Booking","Ride route","Seats","Total fare","Status"];
                if (upcomingOnly) m.Headers.Insert(2, "Departure");
                var rides=db.RideOffers.AsNoTracking().Where(r => role != "Driver" || r.DriverId == uid).ToDictionary(x=>x.Id);
                var bq=db.Bookings.AsQueryable();
                if(role=="Passenger")bq=bq.Where(x=>x.PassengerId==uid);
                if(role=="Driver")bq=bq.Where(x=>db.RideOffers.Any(r=>r.Id==x.RideOfferId&&r.DriverId==uid));
                var chatRequests = db.PassengerRideRequests.AsNoTracking()
                    .Where(q => q.Status == "Accepted" && q.BookingId.HasValue &&
                        ((role == "Driver" && q.AcceptedDriverId == uid) || (role == "Passenger" && q.PassengerId == uid)))
                    .GroupBy(q => q.BookingId!.Value).Select(group => new { BookingId = group.Key, RequestId = group.Max(q => q.Id) })
                    .ToDictionary(q => q.BookingId, q => q.RequestId);
                var listedBookings = upcomingOnly ? db.UpcomingDriverBookings(uid, DateTime.Now) : bq.OrderByDescending(x => x.Id);
                m.Rows=listedBookings.ToList().Select(x=>{
                    var row=R(x.Id,"B-"+x.Id,(rides.TryGetValue(x.RideOfferId,out var ride)?(string.IsNullOrWhiteSpace(x.PickupPoint)?ride.Origin:x.PickupPoint)+" → "+ride.Destination:"Unknown ride"),x.Seats,Money(x.TotalFare),x.Status);
                    if (upcomingOnly) row.Cells.Insert(2, ride?.Departure.ToString("yyyy-MM-dd HH:mm", culture) ?? "—");
                    if (chatRequests.TryGetValue(x.Id, out var chatRequest)) row.RideRequestId = chatRequest;
                    row.AllowEdit=(role=="Admin"||x.PassengerId==uid)&&x.Status=="Requested"&&!db.Payments.Any(p=>p.BookingId==x.Id&&p.Status=="Paid");
                    // Passengers may cancel a confirmed booking, not delete their history.
                    row.AllowDelete=(role=="Admin" ? x.Status!="Completed" : x.PassengerId==uid && x.Status=="Requested")
                        && !db.Payments.Any(p=>p.BookingId==x.Id && p.Status=="Paid")
                        && (x.Status!="Cancelled" || (!db.PassengerRideRequests.Any(q=>q.BookingId==x.Id) && !db.Payments.Any(p=>p.BookingId==x.Id) && !db.Reviews.Any(p=>p.BookingId==x.Id) && !db.PointsLedger.Any(p=>p.BookingId==x.Id)));
                    // Payment records are created and managed by administrators, not passengers.
                    row.CanRecordPayment=db.Payments.Any(p=>p.BookingId==x.Id && p.Status!="Void");
                    return row;
                }).ToList();break;
            case "payments":
                m.Headers=["Payment","Booking","Amount","Method","Status"];
                var owns=db.Bookings.ToDictionary(x=>x.Id);
                m.Rows=db.Payments.OrderByDescending(x=>x.Id).ToList().Where(x=>
                    role=="Admin" || (owns.TryGetValue(x.BookingId,out var owned) &&
                    (owned.PassengerId==uid || (role=="Driver" && db.RideOffers.Any(r=>r.Id==owned.RideOfferId && r.DriverId==uid))))).Select(x=>{
                    var row=R(x.Id,"P-"+x.Id,"B-"+x.BookingId,Money(x.Amount),x.Method,x.Status);
                    row.AllowEdit=role=="Admin" && x.Status=="Pending" && x.Method!="UniHop QR" && string.IsNullOrWhiteSpace(x.Reference);
                    row.AllowDelete=role=="Admin" && x.Status=="Pending" && string.IsNullOrWhiteSpace(x.Reference) &&
                        !db.Payments.Any(p=>p.BookingId==x.BookingId && p.Status=="Paid") && !db.PointsLedger.Any(p=>p.BookingId==x.BookingId);
                    row.CanMarkPaid=role=="Admin" && x.Status=="Pending" && x.Method is not ("UniHop QR" or "Cash") &&
                        owns.TryGetValue(x.BookingId,out var booking) && (booking.Status is "Boarded" or "Completed") && x.Amount==booking.TotalFare;
                    return row;
                }).ToList();break;
            case "reviews":
                {
                    // Passenger is intentionally omitted from the displayed table.
                    m.Headers = ["Trip", "Driver", "Reviewer", "Rating", "Comment", "Date"];

                    var users = db.Users.AsNoTracking().ToDictionary(x => x.Id);
                    var bookings = db.Bookings.AsNoTracking().ToDictionary(x => x.Id);
                    var reviewRides = db.RideOffers.AsNoTracking().ToDictionary(x => x.Id);

                    // Apply the ownership rule on the SERVER before producing table rows.
                    // Each role sees both directions of feedback for its own bookings.
                    var reviewsQuery = db.Reviews.AsNoTracking().AsQueryable();
                    if (role == "Passenger")
                        reviewsQuery = reviewsQuery.Where(x => db.Bookings.Any(b =>
                            b.Id == x.BookingId && b.PassengerId == uid));
                    else if (role == "Driver")
                        reviewsQuery = reviewsQuery.Where(x => x.ReviewerId==uid && db.Bookings.Any(b =>
                            b.Id == x.BookingId && db.RideOffers.Any(r =>
                                r.Id == b.RideOfferId && r.DriverId == uid)));
                    else if (role != "Admin")
                        reviewsQuery = reviewsQuery.Where(x => false);

                    m.Rows = reviewsQuery.OrderByDescending(x => x.Id).ToList()
                        .Select(x =>
                        {
                            bookings.TryGetValue(x.BookingId, out var booking);
                            AppUser? driver = null;
                            if (booking != null && reviewRides.TryGetValue(booking.RideOfferId, out var ride))
                                users.TryGetValue(ride.DriverId, out driver);
                            users.TryGetValue(x.ReviewerId, out var reviewer);

                            var row = R(x.Id,
                                "B-" + x.BookingId,
                                driver?.FullName ?? "Unknown Driver",
                                reviewer?.FullName ?? "Unknown User",
                                new string('★', x.Rating),
                                x.Comment,
                                Date(x.CreatedAt));
                            row.AllowEdit = x.ReviewerId == uid && (role is "Passenger" or "Driver");
                            row.AllowDelete = role == "Admin";
                            return row;
                        }).ToList();
                    break;
                }
            case "rewards":
                m.Headers=["Reward","Points needed","Quantity","Valid until","Status"];
                var userPoints=db.Users.Find(uid)?.Points??0;
                if(role=="Passenger")
                {
                    m.AvailablePoints=userPoints;
                    var rewardNames=db.Rewards.AsNoTracking().ToDictionary(x=>x.Id,x=>x.Title);
                    m.RedemptionHistory=db.Redemptions.AsNoTracking().Where(x=>x.UserId==uid)
                        .OrderByDescending(x=>x.RedeemedAt).ThenByDescending(x=>x.Id).ToList()
                        .Select(x=>new RedemptionHistoryVm
                        {
                            RewardName=rewardNames.GetValueOrDefault(x.RewardId,"Reward #"+x.RewardId),
                            PointsSpent=x.PointsSpent,
                            RedeemedAt=x.RedeemedAt
                        }).ToList();
                }
                m.Rows=db.Rewards.Where(x=>role=="Admin" || x.Active)
                    .OrderBy(x=>x.PointsRequired).ToList().Select(x=>{
                    var row=R(x.Id,x.Title,x.PointsRequired+" pts",x.Quantity,Date(x.ValidUntil),x.Active?"Active":"Inactive");
                    row.CanRedeem=role=="Passenger"&&x.Active&&x.Quantity>0&&x.ValidUntil.Date>=DateTime.Today&&userPoints>=x.PointsRequired;
                    row.ActionHint=!x.Active?"Inactive":x.Quantity==0?"Out of stock":x.ValidUntil.Date<DateTime.Today?"Expired":userPoints<x.PointsRequired?"Need more points":"";
                    return row;
                }).ToList();break;
            case "lostfound":
                m.Headers=["Item","Type","Location","Incident date","Status"];
                m.Rows=db.LostFound.OrderByDescending(x=>x.Id).ToList().Select(x=>{var row=R(x.Id,x.ItemName,x.Type,x.Location,Date(x.IncidentDate),x.Status);row.AllowEdit=role=="Admin"||x.ReporterId==uid;return row;}).ToList();break;
        }
        return m;
    }
    private static FieldVm F(string name,string label,object? value=null,string type="text",bool req=true,string help="",List<SelectChoice>? options=null)
        =>new(){Name=name,Label=label,Value=value?.ToString()??"",Type=type,Required=req,Help=help,Options=options??[]};
    private static FieldVm Choose(string name,string label,object? value,params string[] options)
        =>F(name,label,value,"select",true,"",options.Select(x=>new SelectChoice(x,x)).ToList());
    private static FieldVm Options(string name,string label,object? value,List<SelectChoice> options)
        =>F(name,label,value,"select",true,"",options);
    private static string DateInput(DateTime d)=>d.ToString("yyyy-MM-dd");
    private static string DateTimeInput(DateTime d)=>d.ToString("yyyy-MM-ddTHH:mm");
    private List<SelectChoice> Drivers()=>db.Users.Where(x=>x.Role=="Driver"&&x.Status=="Active").ToList().Select(x=>new SelectChoice(x.Id.ToString(),x.FullName)).ToList();
    private List<SelectChoice> VehicleOptions(int uid,string role)=>db.Vehicles.Where(x=>role=="Admin"||x.OwnerId==uid).ToList().Select(x=>new SelectChoice(x.Id.ToString(),x.PlateNumber+" · "+x.Make+" "+x.Model)).ToList();
    // Only the ride selected on Find a Ride is displayed on the passenger booking form.
    private List<SelectChoice> RideOptionsForBooking(int? rideId)
        => rideId.HasValue ? db.RideOffers.Where(x=>x.Id==rideId.Value).ToList()
            .Select(x=>new SelectChoice(x.Id.ToString(),"R-"+x.Id+" · "+x.Origin+" → "+x.Destination+" · "+DateTimeText(x.Departure))).ToList() : [];

    public bool CanBookRide(int rideId)
    {
        var ride=db.RideOffers.FirstOrDefault(x=>x.Id==rideId);
        if(ride==null || ride.Status!="Scheduled" || ride.Departure<=DateTime.Now)return false;
        var driver=db.Users.FirstOrDefault(x=>x.Id==ride.DriverId);
        var vehicle=db.Vehicles.FirstOrDefault(x=>x.Id==ride.VehicleId);
        if(driver==null || driver.Role!="Driver" || driver.Status!="Active" ||
           vehicle==null || vehicle.OwnerId!=driver.Id ||
           vehicle.InsuranceExpiry.Date<DateTime.Today || vehicle.RoadTaxExpiry.Date<DateTime.Today)return false;
        var application=db.DriverApplications.FirstOrDefault(x=>x.DriverId==driver.Id);
        if(!VehicleEligibility.Query(db,ride.Departure.Date).Any(v=>v.Id==vehicle.Id))return false;
        int used=db.Bookings.Where(x=>x.RideOfferId==rideId && x.Status!="Cancelled").Sum(x=>(int?)x.Seats)??0;
        return used<ride.SeatsOffered;
    }

    private BookingRideVm? RideSummary(int rideId,int? bookingId=null)
    {
        var ride=db.RideOffers.Find(rideId);
        if(ride==null)return null;
        var driver=db.Users.Find(ride.DriverId);
        var vehicle=db.Vehicles.Find(ride.VehicleId);
        var application=db.DriverApplications.FirstOrDefault(x=>x.DriverId==ride.DriverId);
        int reserved=db.Bookings.Where(x=>x.RideOfferId==rideId && x.Status!="Cancelled" && (!bookingId.HasValue || x.Id!=bookingId.Value))
            .Sum(x=>(int?)x.Seats)??0;
        return new BookingRideVm
        {
            RideId=ride.Id,Origin=ride.Origin,Destination=ride.Destination,
            Departure=ride.Departure,FarePerSeat=ride.FarePerSeat,
            DriverName=driver?.FullName??"Campus driver",VehicleName=vehicle==null?"Not available":vehicle.Make+" "+vehicle.Model,
            PlateNumber=vehicle?.PlateNumber??"Not available",VehicleColour=vehicle?.Colour??"Not specified",
            SeatsAvailable=Math.Max(0,ride.SeatsOffered-reserved),
            HasApplication=application!=null,
            VerifiedByAdmin=application!=null && driver?.Role=="Driver" && driver.Status=="Active" &&
                vehicle!=null && VehicleEligibility.Query(db,ride.Departure.Date).Any(v=>v.Id==vehicle.Id),
            InsuranceValid=vehicle!=null && vehicle.InsuranceExpiry.Date>=DateTime.Today,
            RoadTaxValid=vehicle!=null && vehicle.RoadTaxExpiry.Date>=DateTime.Today,
            Status=bookingId.HasValue?db.Bookings.Find(bookingId.Value)?.Status??"Unknown":ride.Status
        };
    }
    private List<SelectChoice> BookingOptions(
    int uid,
    string role,
    bool completedOnly = false,
    bool paymentEligibleOnly = false
)
=> db.Bookings
    .Where(x =>
        (
            role == "Admin" ||
            x.PassengerId == uid ||
            (role == "Driver" &&
             db.RideOffers.Any(r =>
                 r.Id == x.RideOfferId &&
                 r.DriverId == uid))
        )
        && (!completedOnly || x.Status == "Completed")
        && (!paymentEligibleOnly ||
            (x.Status != "Cancelled" &&
             !db.Payments.Any(p =>
                 p.BookingId == x.Id &&
                 p.Status != "Void")))
    )
    .ToList()
    .Select(x => new SelectChoice(
        x.Id.ToString(),
        "B-" + x.Id + " · " + Money(x.TotalFare) + " · " + x.Status
    ))
    .ToList();
    public ModuleFormVm Form(string mod,int? id,int uid,string role,bool readOnly=false,int? selectedRideId=null)
    {
        var m=new ModuleFormVm{Slug=mod,Id=id,Title=(readOnly?"View ":id.HasValue?"Edit ":"Create ")+Title(mod),Readonly=readOnly};

        // Adjust titles after constructing the form model.
        if (mod == "vehicles" && !id.HasValue && !readOnly)
            m.Title = "Add New Vehicle";
        if (mod == "rides" && role == "Driver")
            m.Title = readOnly ? "View Rides" : id.HasValue ? "Edit Ride Offer" : "Create New Ride Offer";
        switch(mod)
        {
            case "users":
                var u=id.HasValue?db.Users.Find(id.Value):new AppUser();if(u==null)break;
                m.Fields=[F("FullName","Full name",u.FullName),F("Email","Email address",u.Email,"email"),F("StudentId","Student ID",u.StudentId,req:false),F("Phone","Phone",u.Phone,req:false),Choose("Role","Account role",u.Role,u.Role),Choose("Status","Status",u.Status,u.Status),F("Password","New password",null,"password",!id.HasValue,"Leave blank when editing to keep existing password."),F("EmergencyContactName","Emergency contact name",u.EmergencyContactName,req:false),F("EmergencyContactPhone","Emergency contact number",u.EmergencyContactPhone,req:false)];break;
            case "vehicles":
                var v=id.HasValue?db.Vehicles.Find(id.Value):new Vehicle();if(v==null)break;
                m.VehicleOwnerId = v.OwnerId;
                m.PrimaryApplicationVehicle=id.HasValue&&db.DriverApplications.Any(a=>a.VehicleId==v.Id&&a.DriverId==v.OwnerId);

                m.HasInsuranceProof = id.HasValue &&
                    db.DriverDocuments.Any(x =>
                        x.DriverId == v.OwnerId &&
                        (x.Kind == $"VehicleInsurance_{v.Id}" || (m.PrimaryApplicationVehicle&&x.Kind=="Insurance"))
                    );

                m.HasRoadTaxProof = id.HasValue &&
                    db.DriverDocuments.Any(x =>
                        x.DriverId == v.OwnerId &&
                        (x.Kind == $"VehicleRoadTax_{v.Id}" || (m.PrimaryApplicationVehicle&&x.Kind=="RoadTax"))
                    );
                m.Fields=[];
                if(role=="Admin")m.Fields.Add(Options("OwnerId","Driver",v.OwnerId>0?v.OwnerId.ToString():"",Drivers()));
                m.Fields.AddRange([F("PlateNumber","Registration plate",v.PlateNumber),F("Make","Make",v.Make),F("Model","Model",v.Model),F("Colour","Colour",v.Colour,req:false),F("PassengerCapacity","Passenger seats",v.PassengerCapacity,"number"),F("InsuranceExpiry","Insurance expiry",DateInput(v.InsuranceExpiry),"date"),F("RoadTaxExpiry","Road tax expiry",DateInput(v.RoadTaxExpiry),"date")]);break;
            case "rides":
                var ride=id.HasValue?db.RideOffers.Find(id.Value):new RideOffer();if(ride==null)break;
                m.Fields=[Options("VehicleId","Vehicle",ride.VehicleId>0?ride.VehicleId.ToString():"",VehicleOptions(uid,role)),F("Origin","Pickup / origin",ride.Origin),F("Destination","Destination",ride.Destination),F("Departure","Departure date and time",DateTimeInput(ride.Departure),"datetime-local"),F("SeatsOffered","Seats offered",ride.SeatsOffered,"number"),F("EstimatedTripCost","Automatic trip fare (RM 1.50/km)",id.HasValue?ride.EstimatedTripCost:0m,"number",false,"Automatically calculated from driving distance. Driver cannot set the fare. Split equally by offered seats."),Choose("Status","Ride status",ride.Status,"Scheduled","Completed","Cancelled"),F("Notes","Driver notes",ride.Notes,"textarea",false)];break;
            case "bookings":
                var booking=id.HasValue?db.Bookings.Find(id.Value):new Booking();if(booking==null)break;
                int rideChoice=id.HasValue?booking.RideOfferId:(selectedRideId??0);
                m.BookingRide=rideChoice>0?RideSummary(rideChoice,id):null;
                m.Title=readOnly?"Booking Details":id.HasValue?(role=="Admin"?"Edit Booking":"Change My Booking"):(role=="Admin"?"Create Booking":"Confirm Your Seat");
                var bookingRideChoices=role=="Admin" && !id.HasValue
                    ? db.RideOffers.Where(x=>x.Status=="Scheduled"&&x.Departure>DateTime.Now)
                        .OrderBy(x=>x.Departure).ToList().Where(x=>CanBookRide(x.Id))
                        .Select(x=>new SelectChoice(x.Id.ToString(),"R-"+x.Id+" · "+x.Origin+" → "+x.Destination+" · "+DateTimeText(x.Departure))).ToList()
                    : RideOptionsForBooking(rideChoice>0?rideChoice:null);
                m.Fields=[Options("RideOfferId","Selected ride",rideChoice>0?rideChoice.ToString():"",bookingRideChoices),
                    F("Seats","Number of seats",booking.Seats,"number"),
                    F("PickupPoint","Driver pickup location",rideChoice>0?db.RideOffers.Find(rideChoice)?.Origin??booking.PickupPoint:booking.PickupPoint,req:true,
                        help:"Fixed to the pickup location published by the driver.")];
                if(role=="Admin"&&!id.HasValue)
                {
                    var passengers=db.Users.Where(x=>x.Role=="Passenger"&&x.Status=="Active")
                        .OrderBy(x=>x.FullName).ToList()
                        .Select(x=>new SelectChoice(x.Id.ToString(),x.FullName+" ("+x.StudentId+")")).ToList();
                    m.Fields.Insert(0,Options("PassengerId","Student passenger","",passengers));
                }
                break;
            case "payments":
                var pay=id.HasValue?db.Payments.Find(id.Value):new PaymentRecord();if(pay==null)break;
                m.Fields=[Options("BookingId","Booking",pay.BookingId>0?pay.BookingId.ToString():"",BookingOptions(uid,role,paymentEligibleOnly:!id.HasValue)),(readOnly ? F("Method","Payment method",pay.Method) : Choose("Method","Payment method",pay.Method,"Cash","Bank Transfer","DuitNow (record only)")),F("Reference","Payment reference",pay.Reference, "text", false, "Recorded payment reference only. No real funds are collected.")];
                if(readOnly && id.HasValue)
                {
                    m.Fields.Insert(0,F("PaymentId","Payment ID","P-"+pay.Id,req:false));
                    m.Fields.Add(F("Amount","Amount (calculated from booking)",Money(pay.Amount),req:false));
                    m.Fields.Add(F("RecordedAt","Recorded at",DateTimeText(pay.RecordedAt),req:false));
                }
                if(id.HasValue)m.Fields.Add(!readOnly && (pay.Method is "Cash" or "UniHop QR")
                    ? Choose("Status","Record status",pay.Status,"Pending","Void")
                    : readOnly ? F("Status","Record status",pay.Status,req:false) : Choose("Status","Record status",pay.Status,"Pending","Void"));break;
            case "reviews":
                var rev=id.HasValue?db.Reviews.Find(id.Value):new TripReview();if(rev==null)break;
                m.Fields=[Options("BookingId","Completed trip",rev.BookingId>0?rev.BookingId.ToString():"",BookingOptions(uid,role,true)),Choose("Rating","Rating (stars)",rev.Rating.ToString(),"1","2","3","4","5"),F("Comment","Review comment",rev.Comment,"textarea",false)];break;
            case "rewards":
                var reward=id.HasValue?db.Rewards.Find(id.Value):new Reward();if(reward==null)break;
                m.Fields=[F("Title","Reward title",reward.Title),F("Description","Description",reward.Description,"textarea",false),F("PointsRequired","Points required",reward.PointsRequired,"number"),F("Quantity","Available quantity",reward.Quantity,"number"),F("ValidUntil","Valid until",DateInput(reward.ValidUntil),"date"),Choose("Active","Status",reward.Active?"Active":"Inactive","Active","Inactive")];break;
            case "lostfound":
                var lf=id.HasValue?db.LostFound.Find(id.Value):new LostFoundReport();if(lf==null)break;
                m.Fields=[Choose("Type","Report type",lf.Type,"Lost","Found"),F("ItemName","Item name",lf.ItemName),Choose("Category","Category",lf.Category,"Electronics","Clothing","Documents","Other"),F("Description","Description",lf.Description,"textarea",false),F("Location","Location last seen / found",lf.Location),F("IncidentDate","Incident date",DateInput(lf.IncidentDate),"date"),Choose("Status","Report status",lf.Status,"Open","Matched","Returned","Closed")];break;
        }
        return m;
    }
    public bool CanAccess(string mod,int id,int uid,string role,bool editing=false)
    {
        if(!CanSee(mod,role))return false;
        if(editing&&!CanEdit(mod,role))return false;
        if(role=="Admin")return true;
        return mod switch
        {
            "users" => false,
            "vehicles" => db.Vehicles.Any(x=>x.Id==id && x.OwnerId==uid),
            "rides" => db.RideOffers.Any(x=>x.Id==id && x.DriverId==uid),
            "bookings" => role=="Passenger" ? db.Bookings.Any(x=>x.Id==id && x.PassengerId==uid) : !editing && db.Bookings.Any(x=>x.Id==id&&db.RideOffers.Any(r=>r.Id==x.RideOfferId&&r.DriverId==uid)),
            "payments" => db.Payments.Any(x => x.Id == id && db.Bookings.Any(b =>
                b.Id == x.BookingId &&
                ((role == "Passenger" && b.PassengerId == uid) ||
                 (role == "Driver" && !editing && db.RideOffers.Any(r =>
                     r.Id == b.RideOfferId && r.DriverId == uid))))),
            "reviews" => db.Reviews.Any(x => x.Id == id && x.ReviewerId==uid &&
                (editing ? x.ReviewerId == uid :
                    db.Bookings.Any(b => b.Id == x.BookingId &&
                        ((role == "Passenger" && b.PassengerId == uid) ||
                         (role == "Driver" && db.RideOffers.Any(r =>
                             r.Id == b.RideOfferId && r.DriverId == uid)))))),
            "rewards" => !editing,
            "lostfound" => editing ? db.LostFound.Any(x=>x.Id==id&&x.ReporterId==uid) : true,
            _=>false
        };
    }
    private static string Get(IFormCollection f,string key)=>f.TryGetValue(key,out var v)?v.ToString().Trim():"";
    private static int Int(IFormCollection f,string key)=>int.TryParse(Get(f,key),out var i)?i:0;
    private static decimal Amount(IFormCollection f,string key)=>decimal.TryParse(Get(f,key),NumberStyles.Number,CultureInfo.InvariantCulture,out var d)?d:-1;
    private static DateTime When(IFormCollection f,string key)=>DateTime.TryParse(Get(f,key),CultureInfo.InvariantCulture,DateTimeStyles.None,out var t)?t:DateTime.MinValue;
    private static void Need(string x,string label){if(string.IsNullOrWhiteSpace(x))throw new InvalidOperationException(label+" is required.");}
    private static void Check(bool ok,string msg){if(!ok)throw new InvalidOperationException(msg);}

    private async Task SaveVehicleProofAsync(
        int driverId,
        int vehicleId,
        string documentType,
        IFormFile? file,
        bool required)
    {
        string kind = $"Vehicle{documentType}_{vehicleId}";

        var existing = db.DriverDocuments.FirstOrDefault(x =>
            x.DriverId == driverId &&
            x.Kind == kind
        );

        if (file == null || file.Length == 0)
        {
            Check(
                !required || existing != null,
                documentType + " proof image is required."
            );

            return;
        }

        var result = await driverStore.ValidateAsync(
            file,
            imageOnly: true
        );

        Check(
            result.Error == null &&
            result.Bytes != null &&
            result.Extension != null &&
            result.Mime != null,
            result.Error ?? "Invalid document image."
        );

        string key = await driverStore.SaveAsync(
            result.Bytes!,
            result.Extension!
        );

        if (existing == null)
        {
            db.DriverDocuments.Add(new DriverDocument
            {
                DriverId = driverId,
                Kind = kind,
                StorageKey = key,
                ContentType = result.Mime!
            });
        }
        else
        {
            existing.StorageKey = key;
            existing.ContentType = result.Mime!;
            existing.UploadedAt = DateTime.UtcNow;
        }
    }
    private static string NormalEmail(string email)=>email.ToLowerInvariant();

    public async Task<(bool ok,string message)> Save(string mod,int? id,IFormCollection f,int uid,string role)
    {
        try
        {
            Check(CanEdit(mod,role),"You do not have permission to edit this module.");
            Check(id.HasValue || !string.Equals(mod,"users",StringComparison.OrdinalIgnoreCase),"New users must register through the registration page.");
            if(id.HasValue)Check(CanAccess(mod,id.Value,uid,role,true),"You cannot edit this record.");
            await using var bookingTx = mod=="bookings" ? await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable) : null;
            switch(mod)
            {
                case "users":
                {
                    var u=db.Users.Find(id!.Value);Check(u!=null,"User not found.");
                    var name=Get(f,"FullName");var email=NormalEmail(Get(f,"Email"));Need(name,"Full name");Need(email,"Email");
                    Check(new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(email),"Enter a valid email address.");
                    Check(!db.Users.Any(x=>x.Email==email&&x.Id!=u!.Id),"Email already exists.");
                    var r=Get(f,"Role");Check(new[]{"Passenger","Driver","Admin"}.Contains(r),"Select a valid role.");
                    Check(r==u!.Role && Get(f,"Status")==u.Status,"Use Driver Approvals or Block / Unblock to change account status. Account roles cannot be changed here.");
                    db.AdminActivities.Add(new AdminActivity{ActorId=uid,TargetId=u.Id,Action="User profile edited"});
                    u.FullName=name;u.Email=email;u.Phone=Get(f,"Phone");u.StudentId=Get(f,"StudentId");u.Role=r;
                    u.Status=Get(f,"Status");Check(new[]{"Active","Pending","Rejected","Suspended"}.Contains(u.Status),"Select a valid account status.");
                    if(id==uid)Check(u.Role=="Admin" && u.Status=="Active","You cannot demote or suspend your own admin account.");
                    u.EmergencyContactName=Get(f,"EmergencyContactName");u.EmergencyContactPhone=Get(f,"EmergencyContactPhone");
                    var pw=Get(f,"Password");
                    if(pw!=""){Check(pw.Length>=8,"Password must contain at least 8 characters.");u.PasswordHash=hasher.HashPassword(u,pw);}
                    break;
                }
                case "vehicles":
                {
                    var v=id.HasValue?db.Vehicles.Find(id.Value):new Vehicle();Check(v!=null,"Vehicle not found.");
                    int owner=role=="Admin"?Int(f,"OwnerId"):uid;
                    if(id.HasValue&&role=="Admin"&&!f.ContainsKey("OwnerId"))owner=v!.OwnerId;
                    Check(db.Users.Any(x=>x.Id==owner&&x.Role=="Driver"),"Select an existing driver.");
                    bool verifiedVehicle=id.HasValue&&db.DriverApplications.Any(a=>a.VehicleId==id.Value);
                    if(verifiedVehicle)Check(owner==v!.OwnerId&&Get(f,"PlateNumber").ToUpperInvariant()==v.PlateNumber&&When(f,"InsuranceExpiry").Date==v.InsuranceExpiry.Date&&When(f,"RoadTaxExpiry").Date==v.RoadTaxExpiry.Date,"Verified vehicle owner, plate and expiry dates cannot be changed here. Use Document Renewal.");
                    v!.OwnerId=owner;v.PlateNumber=Get(f,"PlateNumber").ToUpperInvariant();v.Make=Get(f,"Make");v.Model=Get(f,"Model");v.Colour=Get(f,"Colour");
                    Need(v.PlateNumber,"Registration plate");Need(v.Make,"Make");Need(v.Model,"Model");
                    Check(!db.Vehicles.Any(x=>x.PlateNumber==v.PlateNumber&&x.Id!=v.Id),"Plate number already registered.");
                    v.PassengerCapacity=Int(f,"PassengerCapacity");Check(v.PassengerCapacity is >=1 and <=10,"Passenger capacity must be 1–10.");
                    v.InsuranceExpiry = When(f, "InsuranceExpiry");
                    v.RoadTaxExpiry = When(f, "RoadTaxExpiry");

                    Check(
                        v.InsuranceExpiry > DateTime.MinValue &&
                        v.RoadTaxExpiry > DateTime.MinValue,
                        "Enter both document expiry dates."
                    );

                    var insuranceFile = f.Files.GetFile("InsuranceProof");
                    var roadTaxFile = f.Files.GetFile("RoadTaxProof");

                    bool isNewVehicle = !id.HasValue;

                    // Use a transaction so a failed upload does not leave
                    // a partially created vehicle record.
                    await using var transaction =
                        await db.Database.BeginTransactionAsync();

                    if (isNewVehicle)
                    {
                        db.Vehicles.Add(v);

                        // Save first to obtain the vehicle ID.
                        await db.SaveChangesAsync();
                    }

                    // Primary application documents are replaced only through reviewed renewal.
                    if(!verifiedVehicle)
                    {
                    await SaveVehicleProofAsync(
                        owner,
                        v.Id,
                        "Insurance",
                        insuranceFile,
                        isNewVehicle
                    );

                    // Save road tax proof.
                    await SaveVehicleProofAsync(
                        owner,
                        v.Id,
                        "RoadTax",
                        roadTaxFile,
                        isNewVehicle
                    );

                    }
                    if(role=="Admin")db.AdminActivities.Add(new AdminActivity{ActorId=uid,TargetId=owner,Action="Vehicle details edited"});
                    await db.SaveChangesAsync();

                    await transaction.CommitAsync();

                    break;
                }
                case "rides":
                {
                    Check(role=="Admin" && id.HasValue, "Ride records are created only when a driver accepts a passenger request. Drivers cannot edit passenger ride details.");
                    var r=id.HasValue?db.RideOffers.Find(id.Value):new RideOffer();Check(r!=null,"Ride not found.");
                    if(id.HasValue)Check(!db.PassengerRideRequests.Any(q=>q.BookingId.HasValue && db.Bookings.Any(b=>b.Id==q.BookingId && b.RideOfferId==id.Value)),"Passenger-request rides are locked after acceptance.");
                    var originalCost=r!.EstimatedTripCost;
                    var originalSeats=r.SeatsOffered;
                    var originalStatus=r.Status;
                    var originalVehicleId=r.VehicleId;
                    int vehicleId=Int(f,"VehicleId");var vehicle=db.Vehicles.Find(vehicleId);Check(vehicle!=null,"Choose a valid vehicle.");
                    if(role!="Admin")Check(vehicle!.OwnerId==uid,"Only your vehicle may be used.");
                    Check(VehicleEligibility.Query(db,RideTiming.Now.Date).Any(v=>v.Id==vehicleId),"Vehicle must be active, verified and have valid documents.");
                    r!.VehicleId=vehicleId;r.DriverId=vehicle!.OwnerId;r.Origin=Get(f,"Origin");r.Destination=Get(f,"Destination");
                    Need(r.Origin,"Origin");Need(r.Destination,"Destination");Check(!r.Origin.Equals(r.Destination,StringComparison.OrdinalIgnoreCase),"Origin and destination must be different.");
                    r.Departure=When(f,"Departure");Check(r.Departure!=DateTime.MinValue,"Enter a valid departure date.");
                    r.SeatsOffered=Int(f,"SeatsOffered");Check(r.SeatsOffered>0&&r.SeatsOffered<=vehicle.PassengerCapacity,"Seat capacity exceeds the selected vehicle's passenger seats.");
                    // Server-controlled fare: never accept submitted/manual EstimatedTripCost.
                    // Preserve locked price when bookings already exist, so historic receipts do not change.
                    bool hasBookings=id.HasValue && db.Bookings.Any(x=>x.RideOfferId==r.Id && x.Status!="Cancelled");
                    if(!hasBookings)
                    {
                        Check(fareService.IsConfigured,
                            "Automatic route fare service is unavailable; drivers cannot enter prices manually.");
                        var fareQuote=await fareService.Quote(r.Origin,r.Destination,r.SeatsOffered);
                        r.EstimatedTripCost=fareQuote.TotalFare;
                    }
                    else
                    {
                        r.EstimatedTripCost=originalCost;
                    }
                    Check(r.EstimatedTripCost>0&&r.EstimatedTripCost<=10000,"Estimated trip cost must be greater than RM0 and at most RM10,000.");
                    r.Status=Get(f,"Status");Check(new[]{"Scheduled","Cancelled"}.Contains(r.Status),"Complete a ride using the Complete Trip action after boarding and payment verification.");r.Notes=Get(f,"Notes");
                    if(!id.HasValue){Check(r.Departure>DateTime.Now,"New rides must depart in the future.");Check(r.Status=="Scheduled","New rides must start as Scheduled.");db.RideOffers.Add(r);}
                    else
                    {
                        int reserved=db.Bookings.Where(x=>x.RideOfferId==r.Id&&x.Status!="Cancelled").Sum(x=>(int?)x.Seats)??0;
                        Check(r.SeatsOffered>=reserved,"Cannot reduce seats below existing reservations.");
                        if(reserved>0)Check(r.SeatsOffered==originalSeats && r.EstimatedTripCost==originalCost && r.VehicleId==originalVehicleId,
                            "Changing the vehicle, cost or seat capacity is not allowed after bookings exist.");
                        Check(originalStatus=="Scheduled", "Completed or cancelled rides cannot be reopened or edited.");
                        if(r.Status=="Completed")
                        {
                            var bookings=db.Bookings.Where(x=>x.RideOfferId==r.Id&&x.Status=="Confirmed").ToList();
                            foreach(var b in bookings)
                            {
                                b.Status="Completed";
                                // Points are awarded only after payment is confirmed; not here.
                            }
                        }
                        if(r.Status=="Cancelled")
                        {
                            foreach(var b in db.Bookings.Where(x=>x.RideOfferId==r.Id&&x.Status=="Confirmed"))b.Status="Cancelled";
                        }
                    }
                    break;
                }
                case "bookings":
                {
                    var b=id.HasValue?db.Bookings.Find(id.Value):new Booking();Check(b!=null,"Booking not found.");
                    Check(role is "Passenger" or "Admin","Only a passenger or administrator may record bookings.");
                    if(id.HasValue){Check(b!.Status=="Requested","Only pending requests can be edited.");Check(!await OutstandingFare.Has(db,b.PassengerId),OutstandingFare.Message); }
                    int rideId=Int(f,"RideOfferId");if(id.HasValue&&rideId==0)rideId=b!.RideOfferId;
                    var ride=db.RideOffers.Find(rideId);Check(ride!=null,"Select an available ride.");
                    Check(ride!.Status=="Scheduled"&&ride.Departure>DateTime.Now,"Ride is no longer open for booking.");
                    // Server-side eligibility check, not only a hidden-button restriction.
                    var driver=db.Users.Find(ride.DriverId);
                    var vehicle=db.Vehicles.Find(ride.VehicleId);
                    Check(driver!=null && driver.Role=="Driver" && driver.Status=="Active", "This driver is not currently available for booking.");
                    Check(vehicle!=null && vehicle.OwnerId==ride.DriverId &&
                        vehicle.InsuranceExpiry.Date>=DateTime.Today && vehicle.RoadTaxExpiry.Date>=DateTime.Today,
                        "This vehicle has missing or expired road tax / insurance records.");
                    var driverApplication=db.DriverApplications.FirstOrDefault(x=>x.DriverId==ride.DriverId);
                    Check(VehicleEligibility.Query(db,ride.Departure.Date).Any(v=>v.Id==ride.VehicleId),
                        "Driver document verification is not currently valid.");
                    Check(!id.HasValue||rideId==b!.RideOfferId,"Change of ride is not allowed. Cancel and book another ride.");
                    int count=Int(f,"Seats");Check(count>=1&&count<=ride.SeatsOffered,"Enter a valid seat count.");
                    int already=db.Bookings.Where(x=>x.RideOfferId==rideId&&x.Status!="Cancelled"&&x.Id!=b!.Id).Sum(x=>(int?)x.Seats)??0;
                    Check(count+already<=ride.SeatsOffered,"Not enough seats remain on this ride.");
                    if(!id.HasValue)
                    {
                        var passengerId=role=="Admin"?Int(f,"PassengerId"):uid;
                        Check(!await OutstandingFare.Has(db,passengerId),OutstandingFare.Message);
                        Check(db.Users.Any(x=>x.Id==passengerId&&x.Role=="Passenger"&&x.Status=="Active"),
                            "Choose an active student passenger account.");
                        // Avoid duplicate active bookings for the same passenger and ride.
                        // The server must enforce this even when a booking is posted directly.
                        Check(!db.Bookings.Any(x=>x.PassengerId==passengerId && x.RideOfferId==rideId && x.Status!="Cancelled"),
                            "You already have an active booking for this ride. Open My Bookings to manage it.");
                        b!.PassengerId=passengerId;
                        b.Status="Requested";
                        db.Bookings.Add(b);
                    }
                    b!.RideOfferId=rideId;b.Seats=count;b.PickupPoint=ride.Origin;
                    Need(b.PickupPoint,"Driver pickup location");
                    b.TotalFare=ride.FarePerSeat*count;
                    if(id.HasValue)
                    {
                        Check(!db.Payments.Any(x=>x.BookingId==b.Id&&x.Status!="Void"),"Bookings with an active payment cannot be modified. Review the payment first.");
                    }
                    break;
                }
                case "payments":
                {
                    var p=id.HasValue?db.Payments.Find(id.Value):new PaymentRecord();Check(p!=null,"Payment record not found.");
                    Check(!id.HasValue || p!.Status!="Paid","Paid payment records are kept for audit and cannot be edited.");
                    if(id.HasValue)Check(p!.Status=="Pending" && p.Method!="UniHop QR" && string.IsNullOrWhiteSpace(p.Reference),"Platform QR receipts must be confirmed by the assigned driver; other pending records can be edited.");
                    int bookingId=Int(f,"BookingId");if(id.HasValue&&bookingId==0)bookingId=p!.BookingId;
                    if(id.HasValue)Check(bookingId==p!.BookingId,"Existing payments cannot be moved to another booking.");
                    var b=db.Bookings.Find(bookingId);Check(b!=null,"Booking not found.");
                    Check(role=="Admin"||b!.PassengerId==uid,"You cannot record payment for another passenger.");
                    Check(b!.Status!="Cancelled","Cannot create payment for cancelled booking.");
                    Check(!db.Payments.Any(x=>x.BookingId==bookingId&&x.Id!=p!.Id&&x.Status!="Void"),"This booking already has a payment record.");
                    var method=Get(f,"Method");Check(new[]{"Cash","Bank Transfer","DuitNow (record only)"}.Contains(method),"Select a supported demo payment method.");
                    if(id.HasValue)Check(p!.Method!="Cash" || method=="Cash","A submitted cash payment cannot be converted to another method.");
                    p!.BookingId=bookingId;p.Amount=b.TotalFare;p.Method=method;p.Reference=Get(f,"Reference");
                    if(!id.HasValue)db.Payments.Add(p);
                    if(id.HasValue){var s=Get(f,"Status");Check(new[]{"Pending","Paid","Void"}.Contains(s),"Invalid payment status.");
                        Check(s!="Paid","Use the dedicated payment confirmation action to record payment and award points.");p.Status=s;}
                    break;
                }
                case "reviews":
                    {
                        Check(role == "Driver",
                            "Passengers must use the ride rating page.");

                        var review = id.HasValue
                            ? db.Reviews.Find(id.Value)
                            : new TripReview();

                        Check(review != null, "Review not found.");

                        int bookingId = Int(f, "BookingId");

                        if (id.HasValue)
                        {
                            Check(review!.ReviewerId == uid,
                                "You can only update your own review.");

                            Check(bookingId == 0 || bookingId == review.BookingId,
                                "You cannot change the trip linked to your review.");

                            bookingId = review.BookingId;
                        }

                        var booking = db.Bookings.Find(bookingId);

                        Check(booking != null && booking.Status == "Completed",
                            "Only a completed ride may be reviewed.");
                        Check(db.Payments.Any(p=>p.BookingId==bookingId&&p.Status=="Paid"), "Payment must be confirmed before reviewing a ride.");

                        bool isPassenger = booking!.PassengerId == uid;

                        bool isDriver = db.RideOffers.Any(r =>
                            r.Id == booking.RideOfferId &&
                            r.DriverId == uid);

                        Check(
                            (role == "Passenger" && isPassenger) ||
                            (role == "Driver" && isDriver),
                            "You must be involved in this trip to submit a review."
                        );

                        Check(!db.Reviews.Any(x =>
                            x.BookingId == bookingId &&
                            x.ReviewerId == uid &&
                            x.Id != review!.Id),
                            "You have already submitted a review for this trip.");

                        int stars = Int(f, "Rating");

                        Check(stars >= 1 && stars <= 5,
                            "Rating must be between 1 and 5 stars.");

                        review!.BookingId = bookingId;
                        review.ReviewerId = uid;
                        review.Rating = stars;
                        review.Comment = Get(f, "Comment");

                        Check(review.Comment.Length <= 500,
                            "Review comment is too long.");

                        if (!id.HasValue)
                        {
                            db.Reviews.Add(review);
                        }

                        break;
                    }
                case "rewards":
                {
                    var reward=id.HasValue?db.Rewards.Find(id.Value):new Reward();Check(reward!=null,"Reward not found.");
                    reward!.Title=Get(f,"Title");Need(reward.Title,"Reward title");reward.Description=Get(f,"Description");
                    reward.PointsRequired=Int(f,"PointsRequired");Check(reward.PointsRequired>0,"Points must be positive.");
                    reward.Quantity=Int(f,"Quantity");Check(reward.Quantity>=0,"Quantity cannot be negative.");
                    reward.ValidUntil=When(f,"ValidUntil");Check(reward.ValidUntil!=DateTime.MinValue,"Select valid expiry date.");
                    reward.Active=Get(f,"Active")=="Active";
                    if(!id.HasValue)db.Rewards.Add(reward);break;
                }
                case "lostfound":
                {
                    var x=id.HasValue?db.LostFound.Find(id.Value):new LostFoundReport();Check(x!=null,"Lost & found report not found.");
                    x!.Type=Get(f,"Type");Check(new[]{"Lost","Found"}.Contains(x.Type),"Select Lost or Found.");
                    x.ItemName=Get(f,"ItemName");Need(x.ItemName,"Item name");x.Category=Get(f,"Category");
                    Check(new[]{"Electronics","Clothing","Documents","Other"}.Contains(x.Category),"Invalid category.");
                    x.Description=Get(f,"Description");x.Location=Get(f,"Location");Need(x.Location,"Location");
                    x.IncidentDate=When(f,"IncidentDate");Check(x.IncidentDate!=DateTime.MinValue,"Enter valid incident date.");
                    x.Status=Get(f,"Status");Check(new[]{"Open","Matched","Returned","Closed"}.Contains(x.Status),"Invalid status.");
                    if(!id.HasValue){x.ReporterId=uid;db.LostFound.Add(x);}break;
                }
                default:throw new InvalidOperationException("Unknown module.");
            }
            // Shared server-side annotation validation for all CRUD modules.
            foreach(var entry in db.ChangeTracker.Entries().Where(e=>e.State is EntityState.Added or EntityState.Modified))
                Validator.ValidateObject(entry.Entity,new ValidationContext(entry.Entity),validateAllProperties:true);
            await db.SaveChangesAsync();
            if(bookingTx!=null)await bookingTx.CommitAsync();
            return (true,id.HasValue?"Record updated successfully.":"New record created successfully.");
        }
        catch(Exception e) when(e is InvalidOperationException or HttpRequestException or ValidationException or DbUpdateException or System.Data.Common.DbException)
        {return(false,e is DbUpdateException or System.Data.Common.DbException?"Database operation prevented this action. Refresh and check linked records before trying again.":e is HttpRequestException?"Google Routes could not be reached. Check the network and API access.":e.Message);}
    }
    // A local manual status update only; no real payment gateway is used.
    // Fare-based points: RM1 of confirmed paid ride fare = 1 point, fractions rounded down.
    private async Task AwardFarePointsIfEligible(Booking? booking)
    {
        if(booking==null || booking.Status!="Completed")return;
        if(!await db.Payments.AnyAsync(p=>p.BookingId==booking.Id && p.Status=="Paid"))return;
        if(await db.PointsLedger.AnyAsync(x=>x.BookingId==booking.Id&&x.Reason=="Completed trip"))return;
        int points=(int)decimal.Floor(booking.TotalFare);
        if(points<=0)return;
        var user=await db.Users.FindAsync(booking.PassengerId);if(user==null)return;
        user.Points+=points;
        db.PointsLedger.Add(new PointsEntry{UserId=user.Id,BookingId=booking.Id,Delta=points,RemainingPoints=points,Reason="Completed trip",RecordedAt=DateTime.UtcNow,ExpiresAt=DateTime.UtcNow.AddMonths(12)});
    }

    public async Task<(bool ok,string message)> MarkPaymentPaid(int paymentId,int uid,string role)
    {
        if(role!="Admin")return(false,"Only administrators can confirm payments.");
        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        if(db.Database.IsSqlServer())
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT Id FROM Payments WITH (UPDLOCK) WHERE Id = {paymentId}");
        var payment=await db.Payments.FindAsync(paymentId);
        if(payment==null || payment.Status!="Pending")return(false,"Only pending payments can be marked paid.");
        if(!CanAccess("payments",paymentId,uid,role,true))return(false,"Not permitted to manage this payment.");
        var booking=await db.Bookings.FindAsync(payment.BookingId);
        if(booking==null||booking.Status is not ("Boarded" or "Completed"))return(false,"Payment can only be confirmed after boarding.");
        if(payment.Amount<=0 || payment.Amount!=booking.TotalFare)return(false,"Payment amount does not match the booking fare.");
        if(payment.Method is "UniHop QR" or "Cash")
            return(false,"The assigned driver must confirm this payment.");
        if(await db.Payments.AnyAsync(p=>p.BookingId==booking.Id && p.Id!=payment.Id && p.Status=="Paid"))
            return(false,"A paid record already exists for this booking.");
        payment.Status="Paid";
        payment.ConfirmedAt=DateTime.UtcNow;
        await db.SaveChangesAsync();
        await AwardFarePointsIfEligible(booking);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return(true,"Payment manually marked as paid. No funds have been transferred by UniHop.");
    }

    // Cash is physically received by the driver. Platform QR is a driver-confirmed
    // receipt for the internal demo ledger, not a bank-verified settlement.
    public Task<(bool ok,string message)> DriverConfirmCash(int paymentId,int uid,string role)
        => ConfirmDriverPayment(paymentId,uid,role,true);

    public Task<(bool ok,string message)> DriverConfirmTransfer(int paymentId,int uid,string role)
        => ConfirmDriverPayment(paymentId,uid,role,false);

    private async Task<(bool ok,string message)> ConfirmDriverPayment(int paymentId,int uid,string role,bool cash)
    {
        if(role!="Driver")return(false,"Only the assigned driver can confirm this payment.");
        await using var transaction=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        if(db.Database.IsSqlServer())
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT Id FROM Payments WITH (UPDLOCK) WHERE Id = {paymentId}");
        var payment=await db.Payments.FindAsync(paymentId);
        if(payment==null || payment.Status!="Pending")return(false,"Only pending payments can be confirmed.");
        if(cash ? payment.Method!="Cash" : payment.Method is not ("Bank Transfer" or "DuitNow QR" or "UniHop QR"))
            return(false,"This payment method cannot be confirmed using this action.");
        var booking=await db.Bookings.FindAsync(payment.BookingId);
        if(booking==null || booking.Status is not ("Boarded" or "Completed"))return(false,"The passenger must have boarded first.");
        var ride=await db.RideOffers.FindAsync(booking.RideOfferId);
        if(ride?.DriverId!=uid)return(false,"This booking does not belong to you.");
        if(payment.Amount<=0 || payment.Amount!=booking.TotalFare)return(false,"Payment amount does not match the booking fare.");
        if(!cash && string.IsNullOrWhiteSpace(payment.Reference))return(false,"A payment receipt is required.");
        if(await db.Payments.AnyAsync(p=>p.BookingId==booking.Id && p.Id!=payment.Id && p.Status=="Paid"))
            return(false,"A paid record already exists for this booking.");
        payment.Status="Paid";
        payment.ConfirmedAt=DateTime.UtcNow;
        await db.SaveChangesAsync();
        await AwardFarePointsIfEligible(booking);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        if(payment.Method=="UniHop QR")
        {
            // WalletWithdrawalService derives the wallet balance and bank-payment ledger
            // from paid platform QR records. No second credit row is necessary.
            return(true,$"QR payment confirmed. Commission {Money(CommissionCalculator.Commission(payment.Amount))}; driver wallet credited {Money(CommissionCalculator.DriverShare(payment.Amount))} in the internal ledger.");
        }
        return(true,cash?"Cash received and recorded by the driver.":"Transfer confirmed by the assigned driver. No bank transfer was initiated.");
    }

    // Driver-only booking lifecycle.  Requested -> Confirmed -> Boarded -> Completed.
    public async Task<(bool ok,string message)> DriverBookingAction(int bookingId,int uid,string role,string action)
    {
        if(role!="Driver")return(false,"Only the assigned driver can update passenger booking status.");
        var b=await db.Bookings.FindAsync(bookingId);
        if(b==null)return(false,"Booking not found.");
        var r=await db.RideOffers.FindAsync(b.RideOfferId);
        if(r==null||r.DriverId!=uid)return(false,"This booking does not belong to your ride.");
        if(r.Status!="Scheduled")return(false,"This ride is no longer scheduled.");
        if(action=="accept")
        {
            if(b.Status!="Requested")return(false,"Only requested bookings may be accepted.");
            b.Status="Confirmed";
        }
        else if(action=="reject")
        {
            if(b.Status!="Requested")return(false,"Only requested bookings may be rejected.");
            b.Status="Cancelled";
        }
        else if(action=="board")
        {
            if(b.Status!="Confirmed")return(false,"Accept the booking before marking boarding.");
            b.Status="Boarded";
            b.BoardedUtc ??= DateTime.UtcNow;
        }
        else return(false,"Invalid booking action.");
        var expected=action=="board"?"Confirmed":"Requested";
        var target=b.Status;var boarded=b.BoardedUtc;
        db.Entry(b).State=EntityState.Detached;
        var outstanding=OutstandingFare.Query(db);
        var changed=await db.Bookings.Where(x=>x.Id==bookingId && x.Status==expected && (action!="accept" || !outstanding.Any(o=>o.PassengerId==x.PassengerId)) && db.RideOffers.Any(r=>r.Id==x.RideOfferId && r.Status=="Scheduled" && r.DriverId==uid)).ExecuteUpdateAsync(u=>u.SetProperty(x=>x.Status,target).SetProperty(x=>x.BoardedUtc,boarded));
        if(changed!=1)return(false,action=="accept" && await OutstandingFare.Has(db,b.PassengerId)?OutstandingFare.Message:"The booking changed. Refresh before continuing.");
        return(true, action=="accept" ? "Booking accepted. The passenger can see Confirmed in My Bookings." :
                    action=="board" ? "Passenger marked as boarded. Payment can now be arranged." :
                    "Booking request declined. Seats released.");
    }

    // The driver records actual drop-off; payment settlement is tracked separately.
    // A completed trip is NOT evidence that any payment was received.
    public async Task<(bool ok,string message)> DriverCompleteDropoff(int bookingId,int uid,string role)
    {
        if(role!="Driver")return(false,"Only the assigned driver can confirm drop-off.");
        var booking=await db.Bookings.FindAsync(bookingId);
        if(booking==null || booking.Status!="Boarded")return(false,"Only boarded passengers can be marked dropped off.");
        var ride=await db.RideOffers.FindAsync(booking.RideOfferId);
        if(ride==null || ride.DriverId!=uid || ride.Status!="Scheduled")return(false,"Ride not found or not assigned to you.");
        booking.Status="Completed";
        booking.CompletedUtc ??= DateTime.UtcNow;
        await AwardFarePointsIfEligible(booking);
        // Do not issue paid-trip loyalty points until payment is separately confirmed.
        // Do not modify existing payment records or create a new payment.
        var remaining=await db.Bookings.AnyAsync(x=>x.RideOfferId==ride.Id && x.Id!=bookingId &&
            (x.Status=="Requested" || x.Status=="Confirmed" || x.Status=="Boarded"));
        if(!remaining) ride.Status="Completed";
        await db.SaveChangesAsync();
        return(true,"Drop-off confirmed. Trip is Completed; any unpaid fare remains outstanding.");
    }

    public async Task<(bool ok,string message)> CompleteRide(int rideId,int uid,string role)
    {
        if(role!="Driver" && role!="Admin")return(false,"You do not have permission to complete rides.");
        var ride=await db.RideOffers.FindAsync(rideId);
        if(ride==null || (role=="Driver"&&ride.DriverId!=uid))return(false,"Ride not found or not yours.");
        if(ride.Status!="Scheduled")return(false,"Only scheduled rides can be completed.");
        var linked=await db.Bookings.Where(x=>x.RideOfferId==rideId && x.Status!="Cancelled").ToListAsync();
        if(linked.Any(b=>b.Status is "Requested" or "Confirmed"))
            return(false,"Resolve all requests and confirm passenger boarding before completing the trip.");
        if(linked.Count==0 || linked.All(b=>b.Status!="Boarded"))
            return(false,"Mark at least one passenger as boarded before completing the trip.");
        foreach(var booking in linked.Where(b=>b.Status=="Boarded"))
        {
            if(!await db.Payments.AnyAsync(p=>p.BookingId==booking.Id && p.Status=="Paid"))
                return(false,$"Booking B-{booking.Id} has no verified payment record. Do not complete the ride yet.");
        }
        ride.Status="Completed";
        foreach(var booking in linked.Where(x=>x.Status=="Boarded"))
        {
            booking.Status="Completed";
        booking.CompletedUtc ??= DateTime.UtcNow;
            await AwardFarePointsIfEligible(booking);
        }
        await db.SaveChangesAsync();
        return(true,"Ride completed after boarding and recorded payment verification.");
    }

    // Explicit transitions: a repeated or stale request must never reverse an account action.
    public async Task<(bool ok,string message)> SetUserBlocked(int id,int uid,string role,bool block)
    {
        if(role!="Admin")return(false,"Only administrators can change account suspension status.");
        if(id==uid)return(false,"You cannot block or unblock your own admin account.");
        var expected=block?"Active":"Suspended";
        var next=block?"Suspended":"Active";
        try
        {
            await using var tx=await db.Database.BeginTransactionAsync();
            var changed=await db.Users.Where(u=>u.Id==id && u.Status==expected)
                .ExecuteUpdateAsync(setters=>setters.SetProperty(u=>u.Status,next));
            if(changed==0)return(false,"User not found or account status has changed. Refresh the list and try again.");
            db.AdminActivities.Add(new AdminActivity{ActorId=uid,TargetId=id,Action=block?"User account suspended":"User account restored"});
            await db.SaveChangesAsync();await tx.CommitAsync();
            return(true,block?"User blocked successfully. Account records are retained.":"User unblocked successfully. The account is active again.");
        }
        catch(DbUpdateException)
        {return(false,"Unable to update the account status. Please try again.");}
    }

    public async Task<(bool ok,string message)> Delete(string mod,int id,int uid,string role)
    {
        try
        {
            Check(CanEdit(mod,role)&&CanAccess(mod,id,uid,role,true),"You cannot delete this record.");
            switch(mod)
            {
                case "users":
                    // Preserve compatibility with the old delete URL, but never delete user data.
                    return await SetUserBlocked(id,uid,role,true);
                case "vehicles":
                    var v=db.Vehicles.Find(id);Check(v!=null,"Vehicle not found.");Check(!db.RideOffers.Any(x=>x.VehicleId==id),"Vehicle is linked to rides. Remove those rides first.");db.Vehicles.Remove(v!);break;
                case "rides":
                    var r=db.RideOffers.Find(id);Check(r!=null,"Ride not found.");
                    Check(r!.Status=="Scheduled","Only scheduled rides can be cancelled or deleted.");
                    if(db.Bookings.Any(x=>x.RideOfferId==id))
                    {
                        r!.Status="Cancelled";
                        foreach(var linkedBooking in db.Bookings.Where(x=>x.RideOfferId==id&&x.Status=="Confirmed"))linkedBooking.Status="Cancelled";
                    }
                    else db.RideOffers.Remove(r!);break;
                case "bookings":
                    var b=db.Bookings.Find(id);Check(b!=null,"Booking not found.");
                    if(role=="Passenger")Check(b!.Status=="Requested","Only requests not yet accepted can be cancelled here.");
                    else Check(b!.Status is "Requested" or "Confirmed" or "Cancelled","This booking cannot be cancelled/deleted.");
                    if(b.Status is "Requested" or "Confirmed")
                    {
                        Check(!db.Payments.Any(p=>p.BookingId==id&&p.Status!="Void"),
                            "This booking has an active payment record. Review the payment separately; cancellation does not refund funds.");
                        b.Status="Cancelled";
                        foreach(var payment in db.Payments.Where(p=>p.BookingId==id&&p.Status=="Pending"))payment.Status="Void";
                    }
                    else
                    {
                        Check(!db.PassengerRideRequests.Any(x=>x.BookingId==id)&&!db.Payments.Any(x=>x.BookingId==id)&&!db.Reviews.Any(x=>x.BookingId==id)&&!db.PointsLedger.Any(x=>x.BookingId==id),"Linked records exist; cancellation is retained for audit.");
                        db.Bookings.Remove(b);
                    }break;
                case "payments":
                {
                    // Recheck under the same serializable transaction/row lock used by payment confirmation.
                    await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
                    if(db.Database.IsSqlServer()) await db.Database.ExecuteSqlInterpolatedAsync($"SELECT Id FROM Payments WITH (UPDLOCK) WHERE Id = {id}");
                    var payment=await db.Payments.SingleOrDefaultAsync(p=>p.Id==id);
                    Check(payment!=null,"Payment not found.");
                    Check(payment!.Status=="Pending" && string.IsNullOrWhiteSpace(payment.Reference),"Only pending records without payment evidence can be deleted.");
                    Check(!await db.Payments.AnyAsync(p=>p.BookingId==payment.BookingId && p.Status=="Paid"),"Paid records must remain in the audit trail.");
                    Check(!await db.PointsLedger.AnyAsync(p=>p.BookingId==payment.BookingId),"Linked points records prevent deletion.");
                    db.Payments.Remove(payment);
                    await db.SaveChangesAsync(); await tx.CommitAsync();
                    return(true,"Pending payment deleted. The booking remains available for payment.");
                }
                case "reviews":
                    {
                        Check(role == "Admin",
                            "Only administrators can delete rating records.");

                        var rv = db.Reviews.Find(id);

                        Check(rv != null, "Review not found.");

                        db.Reviews.Remove(rv!);

                        break;
                    }
                case "rewards":
                    var reward=db.Rewards.Find(id);Check(reward!=null,"Reward not found.");
                    if(db.Redemptions.Any(x=>x.RewardId==id))reward!.Active=false;else db.Rewards.Remove(reward!);break;
                case "lostfound":
                    var lf=db.LostFound.Find(id);Check(lf!=null,"Report not found.");db.LostFound.Remove(lf!);break;
                default:throw new InvalidOperationException("Unknown module.");
            }
            await db.SaveChangesAsync();return(true,"Delete / cancellation action completed.");
        }
        catch(Exception e) when(e is InvalidOperationException or HttpRequestException or ValidationException or DbUpdateException)
        {return(false,e is DbUpdateException?"Linked records prevent deletion.":e.Message);}
    }
}
