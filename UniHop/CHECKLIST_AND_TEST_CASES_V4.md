# UniHop v4 — Registration Validation Test Cases

| Case | Test input | Expected result |
| --- | --- | --- |
| 1 | Passenger, valid details and valid JPEG/PNG/WebP student card | Account saved as Active, login allowed |
| 2 | Driver, valid details with photo | Account saved as Pending, login blocked until Admin approval |
| 3 | Admin > Driver Approvals > View ID card | Authorized Admin can view the image |
| 4 | Another logged-in student requests different user's StudentIdPicture endpoint | HTTP 403 Forbidden |
| 5 | Invalid phone (`1234`, letters) | Registration refused, clear phone validation message |
| 6 | Phone `012-3456789`, `+60123456789`, `011-12345678` | Accepted and stored normalized to 0 prefix |
| 7 | Student ID `25SMD04648`, `26SBD08033`, `2608033` | Accepted; uppercase normalized |
| 8 | Student ID `ABC`, duplicate of another registered student | Registration refused |
| 9 | Password `12345678`, `password1`, too-short password | Registration refused |
| 10 | Password `UniHop@123`, matching confirmation | Accepted |
| 11 | Password and confirm do not match | Registration refused |
| 12 | Missing image, `.pdf`, `.exe`, >5 MB, wrong image signature | Registration refused |
| 13 | Legacy account with no card, My Profile upload | Card record created and accessible only to owner or Admin |
| 14 | Existing SQLite `unihop.db` opened with v4 | StudentIdDocuments table created, existing bookings and users preserved |
| 15 | New Driver pending status | Not allowed to publish rides before Admin approves |

## Notes
- Student IDs are format-checked, not validated against the university's official register.
- Image bytes are checked against JPG/PNG/WebP magic signatures. For a real deployment, add content scanning, retention policy, encryption at rest, audit logs, and an official identity-verification workflow.
- Tests above are **manual verification steps**, not a claim that they were executed on Visual Studio here.
