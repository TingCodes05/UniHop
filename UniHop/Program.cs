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
{
    var provider = builder.Configuration["DatabaseProvider"] ?? "Sqlite";
    if (provider.Equals("SqlServer", StringComparison.OrdinalIgnoreCase))
        options.UseSqlServer(builder.Configuration.GetConnectionString("SqlServer") ?? throw new InvalidOperationException("Missing SqlServer connection string."));
    else
    {
        var dbPath = Path.Combine(builder.Environment.ContentRootPath, "unihop_v2.db");
        options.UseSqlite($"Data Source={dbPath}");
    }
});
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
builder.Services.AddScoped<PasswordResetEmailService>();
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
