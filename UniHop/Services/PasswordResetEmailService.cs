using System.Net;
using System.Net.Mail;
using UniHop.Models;

namespace UniHop.Services;

public sealed class PasswordResetEmailService(IConfiguration config, ILogger<PasswordResetEmailService> logger)
{
    private IConfigurationSection Settings => config.GetSection("Smtp");
    public bool IsConfigured => !string.IsNullOrWhiteSpace(Settings["Host"]) &&
        !string.IsNullOrWhiteSpace(Settings["FromEmail"]) &&
        !string.IsNullOrWhiteSpace(Settings["Username"]) &&
        !string.IsNullOrWhiteSpace(Settings["Password"]) &&
        (!bool.TryParse(Settings["EnableSsl"], out var ssl) || ssl);

    public async Task<bool> SendAsync(AppUser user, string otp)
    {
        if (!IsConfigured) return false;
        try
        {
            var port = int.TryParse(Settings["Port"], out var configuredPort) && configuredPort is > 0 and <= 65535 ? configuredPort : 587;
            using var smtp = new SmtpClient(Settings["Host"]!, port)
            {
                EnableSsl = true,
                DeliveryMethod = SmtpDeliveryMethod.Network,
                Credentials = new NetworkCredential(Settings["Username"], Settings["Password"])
            };
            using var mail = new MailMessage
            {
                From = new MailAddress(Settings["FromEmail"]!, Settings["FromName"] ?? "UniHop Campus Carpooling"),
                Subject = "UniHop Password Reset Verification Code",
                IsBodyHtml = false,
                Body = $"Hello,\n\nYour UniHop password reset verification code is: {otp}\n\nThis code expires in 10 minutes. Do not share it with anyone. If you did not request a password reset, ignore this email.\n\nUniHop Team"
            };
            mail.To.Add(new MailAddress(user.Email));
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            await smtp.SendMailAsync(mail, timeout.Token);
            return true;
        }
        catch (Exception ex) when (ex is SmtpException or FormatException or InvalidOperationException or ArgumentException or OperationCanceledException)
        {
            // Do not include the OTP, message contents or SMTP credentials in logs.
            logger.LogWarning("Password reset SMTP delivery failed for user {UserId} ({ErrorType}).", user.Id, ex.GetType().Name);
            return false;
        }
    }
}
