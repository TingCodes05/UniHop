using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Authentication;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;
using UniHop.Data;
using UniHop.Services;
using Microsoft.AspNetCore.Identity;
using UniHop.Models;
using UniHop.Hubs;

var builder = WebApplication.CreateBuilder(args);
// This standalone classroom copy must never run against the normal UniHop data.
if (!builder.Environment.IsDevelopment() || !string.Equals(builder.Configuration["UniHop:ClassroomDemo"], "true", StringComparison.OrdinalIgnoreCase))
    throw new InvalidOperationException("Use the UniHop Classroom Demo launch profile in this separate project.");
var demoRoot = builder.Environment.ContentRootPath;
foreach (var name in new[] { "unihop.db", "unihop_v2.db", "unihop.db-wal", "unihop_v2.db-wal" })
    if (File.Exists(Path.Combine(demoRoot, name)))
        throw new InvalidOperationException("A normal UniHop database was found. Extract the classroom demo into a new folder.");
var demoDb = Path.Combine(demoRoot, "unihop_classroom_demo.db");
var demoMarker = Path.Combine(demoRoot, ".unihop-classroom-demo");
if (!File.Exists(demoMarker))
{
    if (Directory.Exists(Path.Combine(demoRoot, "App_Data")) || File.Exists(demoDb))
        throw new InvalidOperationException("Use a clean classroom demo folder without existing App_Data or database files.");
    File.WriteAllText(demoMarker, "Isolated local classroom data only");
}
builder.Configuration["Smtp:Host"] = "";
builder.Configuration["Smtp:FromEmail"] = "";
builder.Services.AddDataProtection().SetApplicationName("UniHop.ClassroomDemo");
builder.Services.AddAntiforgery(o => o.Cookie.Name = "UniHop.ClassroomDemo.Antiforgery");
var uiCulture = System.Globalization.CultureInfo.GetCultureInfo("en-MY");
System.Globalization.CultureInfo.DefaultThreadCurrentCulture = uiCulture;
System.Globalization.CultureInfo.DefaultThreadCurrentUICulture = uiCulture;

builder.Services.AddSignalR();
builder.Services.AddSingleton<RideAlertDelivery>();
builder.Services.AddHostedService<ScheduledRideReminder>();
builder.Services.AddControllersWithViews(options =>
{
    options.Filters.Add<PointsExpiryFilter>();
});

builder.Services.AddDbContext<UniHopDb>(options =>
    options.UseSqlite(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = demoDb }.ToString()));
builder.Services.AddHttpClient<GoogleRouteFareService>();
builder.Services.AddScoped<ModuleService>();
builder.Services.AddSingleton<PrivatePaymentFiles>();
builder.Services.AddScoped<WalletWithdrawalService>();


builder.Services.AddScoped<PointsExpiryService>();
builder.Services.AddScoped<PointsExpiryFilter>();

builder.Services.AddScoped<StudentIdImageStore>();
builder.Services.AddScoped<OfferLetterStore>();
builder.Services.AddScoped<LostFoundImageStore>();
builder.Services.AddScoped<LostFoundService>();
builder.Services.AddScoped<DriverDocumentStore>();
builder.Services.AddScoped<DriverApprovalEmailService>();
builder.Services.AddRateLimiter(options =>
{
    options.AddPolicy("password-recovery", context => RateLimitPartition.GetFixedWindowLimiter(
        partitionKey: context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        factory: _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 8, Window = TimeSpan.FromMinutes(10), QueueLimit = 0, AutoReplenishment = true
        }));
    options.AddPolicy("driver-status", context => RateLimitPartition.GetFixedWindowLimiter(
        partitionKey: context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        factory: _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 12,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
            AutoReplenishment = true
        }));
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
});
builder.Services.AddScoped<IPasswordHasher<AppUser>, PasswordHasher<AppUser>>();
builder.Services.AddScoped<IPasswordHasher<PasswordRecovery>, PasswordHasher<PasswordRecovery>>();
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.Cookie.Name = "UniHop.ClassroomDemo.Auth";
        options.LoginPath = "/Account/Login";
        options.AccessDeniedPath = "/Home/Denied";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.ExpireTimeSpan = TimeSpan.FromHours(8);
        options.SlidingExpiration = true;
        options.Events.OnValidatePrincipal = async context =>
        {
            if (context.HttpContext.Request.Path.StartsWithSegments("/SystemStatus")) return;
            var idString=context.Principal?.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
            var signedInRole=context.Principal?.FindFirst(System.Security.Claims.ClaimTypes.Role)?.Value;
            if(!int.TryParse(idString,out var id))
            {
                context.RejectPrincipal();
                await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                return;
            }
            var db=context.HttpContext.RequestServices.GetRequiredService<UniHopDb>();
            var account=await db.Users.AsNoTracking().FirstOrDefaultAsync(x=>x.Id==id);
            if(account==null||account.Status!="Active"||account.Role!=signedInRole)
            {
                context.RejectPrincipal();
                await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            }
        };
    });
builder.Services.AddAuthorization();

var app = builder.Build();
app.Use(async (context, next) =>
{
    var ip = context.Connection.RemoteIpAddress;
    var host = context.Request.Host.Host;
    if (ip == null || !System.Net.IPAddress.IsLoopback(ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip) ||
        !(host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || host == "127.0.0.1" || host == "::1" || host == "[::1]"))
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return;
    }
    await next(context);
});
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<UniHopDb>();
    db.Database.Migrate();
    PointsExpirySchemaUpgrade.Apply(db);
    StudentIdSchemaUpgrade.Apply(db);
    PasswordRecoverySchemaUpgrade.Apply(db);
    DriverVerificationSchemaUpgrade.Apply(db);
    LostFoundSchemaUpgrade.Apply(db);
    LostFoundRecoverySchemaUpgrade.Apply(db);
    TeacherRequirementsSchemaUpgrade.Apply(db);
    RideAlertSchema.Apply(db);
    // Deactivate accounts only after five full years without recorded activity.
    var inactivityCutoff=DateTime.UtcNow.AddYears(-5);
    foreach(var account in db.Users.Where(u=>u.Status=="Active" && (u.LastActivityAt??u.JoinedAt)<inactivityCutoff).ToList())account.Status="Deactivated";
    db.SaveChanges();
    DemoSeeder.Seed(db, scope.ServiceProvider.GetRequiredService<IPasswordHasher<AppUser>>());
}
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/SystemStatus/Failure");
    app.UseHsts();
}
app.UseHttpsRedirection();
app.UseStaticFiles();
app.UseWhen(ctx => HttpMethods.IsGet(ctx.Request.Method) &&
    ctx.Request.Headers.Accept.ToString().Contains("text/html", StringComparison.OrdinalIgnoreCase) &&
    !ctx.Request.Path.StartsWithSegments("/SystemStatus"), branch =>
    branch.UseStatusCodePagesWithReExecute("/SystemStatus/Index", "?code={0}"));
app.UseRequestLocalization(new Microsoft.AspNetCore.Builder.RequestLocalizationOptions
{
    DefaultRequestCulture = new Microsoft.AspNetCore.Localization.RequestCulture(uiCulture),
    SupportedCultures = new[] { uiCulture }, SupportedUICultures = new[] { uiCulture },
    RequestCultureProviders = new List<Microsoft.AspNetCore.Localization.IRequestCultureProvider>()
});
app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
// Only the root URL should use the public Landing action.
// All ordinary /Controller URLs must resolve to Index by default.
app.MapHub<RideVoiceHub>("/hubs/ride-voice");
app.MapControllerRoute(name: "landing-root", pattern: "", defaults: new { controller = "Home", action = "Landing" });
app.MapControllerRoute(name: "default", pattern: "{controller=Home}/{action=Index}/{id?}");
app.Run();
