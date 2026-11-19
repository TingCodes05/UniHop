# UniHop v5 - Driver Application Status & SMTP emails

## Visual Studio tests (must be executed on a .NET 10 workstation)

1. **Register Passenger:** valid data + photo -> Active account -> direct login; status checker must NOT accept passenger credentials.
2. **Register Driver:** valid data + photo -> Pending and redirected to status checker; no driver cookie.
3. **Status unauthenticated:** wrong password or email -> generic error and no status leak.
4. **Status Pending:** submit correct Driver credentials -> Pending Approval.
5. **Driver login before approval:** correct credentials -> status page; no Driver Dashboard access.
6. **Admin approve:** Admin Approvals -> Approve -> status saved to Active even if mail transport missing; next check shows Approved and login works.
7. **Admin reject:** new pending Driver -> Reject -> status Rejected and cannot log in.
8. **SMTP not configured:** Admin sees banner + “Email not sent”, no false delivery claims.
9. **SMTP configured:** approve new application -> SMTP accepts notification; verify recipient inbox or test mail capture server.
10. **SMTP temporary failure:** saved decision remains, Admin notified of send failure, then can Resend Email.
11. **Resend permissions:** only Admin can POST ResendDriverDecision; antiforgery token required; only Active/Rejected Driver allowed.
12. **Rate limiter:** repeated unauthorized POSTs to status check return HTTP 429 after limit.
13. **Other modules:** previous CRUD flows, Student ID documents and existing SQLite unihop.db remain functional.

No actual .NET SDK/compiler is available in this preparation environment. Build and run locally before submitting.
