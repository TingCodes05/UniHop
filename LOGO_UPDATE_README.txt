UniHop Campus Carpooling — Logo and Login Page Update (17 November 2026)

Updated in this version:
1. Login: removed the AMCS2194 / TEAM 6 / ACADEMIC DEMONSTRATION footer.
2. Login: removed the visible Demo Accounts panel and changed the email placeholder.
3. Added the user-provided UniHop logo to the top of Login and Register.
4. Added the same logo to the top of the authenticated navigation sidebar.
5. Removed the STUDENT PROJECT / DEMO banner from the signed-in topbar, and removed Academic demo text from the signed-in footer.
6. No changes to credentials, authentication, database schema, controllers or business logic. Previously seeded test accounts remain usable but are no longer displayed on the login page.

How to update:
- Close Visual Studio and stop the running application.
- Unzip this download to a NEW folder, open UniHop.slnx, then Build > Rebuild Solution and run.
- If you've entered data in an existing project, BACK UP its database before switching folders.
- Instead of replacing everything, you can copy the changed files into your existing project:
  UniHop/Views/Account/Login.cshtml
  UniHop/Views/Account/Register.cshtml
  UniHop/Views/Shared/_Layout.cshtml
  UniHop/wwwroot/css/site.css
  UniHop/wwwroot/images/unihop-logo.jpg
- To see the latest CSS/branding, hard refresh with Ctrl+F5 in the browser.

This package has been checked for source-file consistency, but cannot be compiled in this environment because .NET SDK is not installed.
