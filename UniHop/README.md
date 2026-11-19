# UniHop Campus Carpooling — AMCS2194 Mini Project

**A working ASP.NET Core web-project starter** for Team 6. Built to follow the existing UniHop Chapter 2 UI mockups and the structure of the earlier AMIT2014 Menu Ordering System (ASP.NET Core MVC, C#, relational database, CRUD, role navigation).

> **Scope:** functional academic MVP / development starter, **not** a production ride-hailing, banking, or emergency-response service. Screens and system behaviours still need to be checked against your team's final Chapter 2 ERD and tested locally before submission.

## Open in Visual Studio

1. Install **Visual Studio 2022 17.14+ / Visual Studio 2026** with **ASP.NET and web development** workload and the **.NET 10 SDK**. Visual Studio 2026 is recommended for .NET 10.
2. Extract the ZIP to a normal folder, e.g. `Documents/UniHop`.
3. Double-click **`UniHop.slnx`** (or open `UniHop/UniHop.csproj`).
4. Wait for **NuGet restore** (EF Core 10.0.15 packages). Internet access is required the first time unless packages are cached.
5. Select profile **UniHop** and press **F5**. The first launch creates the database and seeds demo users.
6. Open the local URL Visual Studio displays (default `https://localhost:7249`). If HTTPS asks for a development certificate, use `dotnet dev-certs https --trust`.

### If you already created an “ASP.NET Core Empty” project

This project **began from the same Web SDK / Program.cs Empty structure** and adds MVC. The simplest workflow is to open the ZIP as a new solution; alternatively copy `Controllers`, `Models`, `Services`, `Data`, `Views`, `wwwroot`, `appsettings.json`, and the provided `Program.cs` contents into your Empty project and add the two NuGet package references from `UniHop.csproj`. Don't paste into an unrelated project without updating namespace references.

## Demo accounts

| Role | Email | Password |
|---|---|---|
| Admin | `admin@unihop.test` | `UniHop@123` |
| Driver | `driver@unihop.test` | `UniHop@123` |
| Passenger | `student@unihop.test` | `UniHop@123` |
| Passenger 2 | `aina@unihop.test` | `UniHop@123` |

All data, email addresses and passwords are **fictional demo values**. Change passwords and remove these seeded accounts before any real deployment. DemoSeeder only adds users to an empty database.

## Database

Default: **SQLite** (`unihop.db`), automatically created via `Database.EnsureCreated()` on first launch. No SQL Server installation needed.

If your tutor requires **Microsoft SQL Server / SQL Server LocalDB** (like your MOS project): in `appsettings.json`, change `"DatabaseProvider": "Sqlite"` to `"DatabaseProvider": "SqlServer"`. A LocalDB connection string is supplied. Install SQL Server Express LocalDB first. Run with a fresh SQL Server database and keep the SQLite file as a backup. Database options are configured in `Program.cs`. **Do not switch an existing production database using EnsureCreated; use tested EF Core migrations.**

## Team 6 modules

| Team member | Module A | Module B | Unique feature |
|---|---|---|---|
| Angelica Lo Siew Ling | User Management | Vehicle Management | Vehicle Document Expiry Alerts |
| Chin Zhi Ting | Booking Management (Passenger) | Payment and Cost Sharing | Automatic Fare Calculation & Cost Sharing |
| Rihanna Mae Rajesh | Ride Offer Management (Driver) | Rating, Review and Safety | Emergency SOS & Trip Sharing (demo only) |
| Lo Pui Yi | User Rewards and Loyalty Management | Lost & Found Management | Referral Rewards |

Each main module has Create, Read, Update, Delete / Cancel or Audit-Preserving Deactivation actions subject to data dependencies. Some deletions are restricted when linked data exists; see `Services/ModuleService.cs`.

## Core pages

- `/Account/Login`, `/Account/Register`
- `/` — role-aware dashboard; `/Home/Explore` — available ride search
- `/m/users`, `/m/vehicles`, `/m/rides`, `/m/bookings`, `/m/payments`, `/m/reviews`, `/m/rewards`, `/m/lostfound`
- `/Features/ExpiryAlerts` — expiry date checks for vehicles (30-day alert)
- `/Features/FareCalculator` — fare = estimated ride cost ÷ seats offered; booking total = fare × reserved seats
- `/Features/Safety` — safety reports, **demo-only SOS** event and private read-only trip sharing summary
- `/Features/Referrals` — invitation code, pending referrals and one-time admin verification reward points

### Suggested live-demo flow

1. Log in as **Driver**. Review `My Vehicles`; edit the vehicle document expiry. Create a future Ride Offer (3 seats, RM 18.00 estimated trip cost => RM 6.00 per seat).
2. Log out; log in as **Passenger**. Use **Find a Ride**. Create a Booking for 1 or 2 seats; check the calculated total. Edit a seat reservation while still confirmed.
3. Create a **Payment** record for the booking, select Cash/Bank Transfer or recorded DuitNow; update the record to **Paid** (simulation only).
4. Log in as Driver and mark the ride Completed. This updates confirmed bookings to Completed and awards 30 points once per qualifying booking.
5. Log in as Passenger. Submit a **Review** for the completed booking. Open **Rewards**, **Lost & Found**, **Fare Calculator**, **Referrals**, and the **Safety** demo.
6. Log in as Admin. Create/manage Users, view all modules, approve Pending Referrals, and manage Rewards.

## Notes / known limitations

- This is a **project starter**; needs Visual Studio local run, validation and screenshot tests before it can be claimed as complete. The build could not be executed in the file-generation environment because the .NET SDK was not installed there.
- No live GPS, geocoding, genuine vehicle/insurance document upload verification, real card or DuitNow processing, SMS/SMTP alerts, or automatic emergency dispatch.
- SOS demonstration records an event **only in the database**. If there is an actual emergency, use local emergency services.
- Referral verification is an **administrator approval simulation**, not actual university identity verification.
- The default campus email registration accepts any valid email format to facilitate demonstration; restrict/verify your institution's domain if required.
- Seat-availability updates run using a simple application-level check. For production, add transactional concurrency control / unique constraints to prevent simultaneous overbooking.
- `EnsureCreated()` is for prototypes; EF migrations, audit logging, password reset flows and security hardening should be added for production.
- Existing sample data is fictional. No production deployment security audit has been performed.

## Developer structure

```
UniHop.slnx
UniHop/
  Program.cs
  UniHop.csproj
  Models/             # domain entities and view models
  Data/               # EF Core DbContext, demo seed
  Services/           # business functions + module CRUD
  Controllers/        # auth, home, module and unique feature routes
  Views/              # Razor views, shared nav layout
  wwwroot/css/        # responsive design system
  wwwroot/js/         # table search and mobile menu
  Properties/         # Visual Studio launch profile
```

**Important:** The project reflects the team allocation given, not a replacement for the teacher's approval. Your AMCS2194 specification requires complete input validation and integration for every assigned module. Compare this application with your team's final ERD, screenshots and approved feature descriptions.

## Registration role selection and approval queue (November 2026 update)

- `/Account/Register` offers **Passenger** (immediate active account) or **Driver** (pending until administrator approval).
- Server-side role validation forbids public Admin registration; selecting Driver cannot bypass Pending.
- `/Account/DriverApprovals` is accessible only to Admin. The approval forms use POST + anti-forgery tokens and verify that the selected account is a Pending Driver before changing status.
- Admin can review **all Passenger accounts**, and the existing `/m/users` still lists all users with their roles and statuses.
- Only Active users can sign in. Authentication cookies are revalidated against the database to revoke stale or suspended roles.
- No migration is required: the existing Role and Status string fields are reused. Do not delete the SQLite `unihop.db` file when applying this update.
- See the accompanying `DRIVER_REGISTRATION_UPDATE_中文说明.txt` for step-by-step testing.
