using System.Net;
using System.Net.Mail;
using UniHop.Models;

namespace UniHop.Services;

public sealed record DriverEmailResult(bool Sent, string Message);

/// <summary>
/// SMTP is opt-in. Do not report delivery when settings are missing or transport fails.
/// Configure Smtp:* through .NET user-secrets or environment variables, never commit passwords.
/// </summary>
public sealed class DriverApprovalEmailService(IConfiguration config, ILogger<DriverApprovalEmailService> logger)
{
    private IConfigurationSection Settings => config.GetSection("Smtp");
    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(Settings["Host"]) &&
        !string.IsNullOrWhiteSpace(Settings["FromEmail"]);

    public async Task<DriverEmailResult> SendDecisionAsync(AppUser driver)
    {
        if (driver.Role != "Driver" || driver.Status is not ("Active" or "Rejected"))
            return new(false, "A driver decision is required before sending a notification.");
        if (!IsConfigured)
            return new(false, "SMTP is not configured. The driver may check Application Status online.");

        try
        {
            var host = Settings["Host"]!;
            var from = Settings["FromEmail"]!;
            if (!int.TryParse(Settings["Port"], out var port) || port is < 1 or > 65535)
                port = 587;
            var ssl = !bool.TryParse(Settings["EnableSsl"], out var configuredSsl) || configuredSsl;

            using var smtp = new SmtpClient(host, port)
            {
                EnableSsl = ssl,
                DeliveryMethod = SmtpDeliveryMethod.Network,
                Timeout = 15000
            };
            var username = Settings["Username"];
            var password = Settings["Password"];
            if (!string.IsNullOrWhiteSpace(username) && !string.IsNullOrWhiteSpace(password))
                smtp.Credentials = new NetworkCredential(username, password);

            var approved = driver.Status == "Active";
            using var mail = new MailMessage
            {
                From = new MailAddress(from, Settings["FromName"] ?? "UniHop Campus Carpooling"),
                Subject = approved ? "UniHop Driver Application Approved" : "UniHop Driver Application Update",
                IsBodyHtml = false,
                Body = approved
                    ? $"Dear {driver.FullName},\n\nYour UniHop Campus Carpooling driver application has been approved. You can now sign in and offer rides.\n\nOpen UniHop and sign in using your registered email.\n\nUniHop Team"
                    : $"Dear {driver.FullName},\n\nYour UniHop Campus Carpooling driver application was not approved at this time. Please contact the UniHop administrator if you need assistance.\n\nUniHop Team"
            };
            mail.To.Add(new MailAddress(driver.Email, driver.FullName));
            await smtp.SendMailAsync(mail);
            // This means SMTP accepted the message; it does not guarantee inbox delivery.
            return new(true, "The SMTP server accepted the notification email.");
        }
        catch (Exception ex) when (ex is SmtpException or FormatException or InvalidOperationException or ArgumentException)
        {
            logger.LogWarning(ex, "Driver approval email failed for user ID {UserId}", driver.Id);
            return new(false, "Email sending failed. Check SMTP settings and try Resend Email.");
        }
    }
}
