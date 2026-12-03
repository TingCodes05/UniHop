using System.ComponentModel.DataAnnotations;
namespace UniHop.Models;
// Security-question recovery is for coursework demonstration. It is weaker than email/SMS verification.
public sealed class PasswordRecovery
{
    [Key] public int UserId { get; set; }
    [Required, StringLength(100)] public string Question { get; set; } = "";
    [Required] public string AnswerHash { get; set; } = "";
    public int FailedAttempts { get; set; }
    public DateTime? LockedUntilUtc { get; set; }
    [StringLength(64)] public string? ResetTokenHash { get; set; }
    public DateTime? ResetExpiresUtc { get; set; }
}
