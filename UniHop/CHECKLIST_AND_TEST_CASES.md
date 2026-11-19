# UniHop — Coding & Testing checklist

This is a **suggested test plan**, not evidence that tests have passed. Take actual screenshots after running the system for Chapter 4.

| Module | Normal input test | Invalid / boundary case |
|---|---|---|
| User | Admin adds new passenger with unique valid email | Duplicate email / password <8 characters |
| Vehicle | Driver adds Perodua Myvi with 3 seats and valid dates | Duplicate plate / 0 passenger seats |
| Ride Offer | Driver publishes ride at a future time with existing vehicle | Past departure / offered seats exceed vehicle passenger capacity |
| Booking | Passenger reserves 1 seat on an available scheduled ride | Book 10 seats when only 2 remain |
| Payment | Passenger records a Pending Cash payment for a valid booking | Create second non-void payment for same booking |
| Review | Passenger reviews a completed ride with 5-star rating | Review incomplete trip or rating outside 1–5 |
| Rewards | Admin creates 300-point voucher | Points required 0 / quantity negative |
| Lost & Found | Student files Lost phone report with location | Empty item name or location |
| Expiry Alerts | Vehicle document expires within 30 days | Document expires beyond 30 days (should not be flagged) |
| Fare Calculator | RM18/3 = RM6 per seat; 2 seats => RM12 | Zero seats not permitted |
| Safety SOS | Logged-in passenger saves demo SOS event | Other user's booking ID blocked |
| Referral Rewards | Approved pending referral grants points once | Repeated approval gives no extra points |

Before submission, also document: 8 Modules CRUD coverage, screenshots of both success/error messages, navigation tests for Admin/Driver/Passenger, database tables and relationships, Three-Tier Architecture (Presentation / Business Logic / Data Access), realistic UML/DFD/ERD according to the team's Chapter 2, and an honest User Manual.
