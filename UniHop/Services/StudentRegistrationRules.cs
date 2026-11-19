using System.Text.RegularExpressions;

namespace UniHop.Services;

/// <summary>UniHop's configurable demo format, not an official university ID verification service.</summary>
public static class StudentRegistrationRules
{
    // Based on sample IDs such as 25SMD04648 and 26SBD08033. Also accepts numeric 7-10 digit IDs.
    private static readonly Regex StudentIdPattern = new(@"^(?:[0-9]{2}[A-Z]{3}[0-9]{5}|[0-9]{7,10})$", RegexOptions.Compiled);
    private static readonly Regex PhonePattern = new(@"^01[0-9]{8,9}$", RegexOptions.Compiled);
    public static string NormalizeStudentId(string? value) => (value ?? "").Trim().ToUpperInvariant();
    public static bool IsValidStudentId(string value) => StudentIdPattern.IsMatch(value);
    public static string NormalizePhone(string? phone)
    {
        var s = (phone ?? "").Trim();
        s = Regex.Replace(s, @"[\s()\-]", "");
        if (s.StartsWith("+60")) s = "0" + s[3..];
        else if (s.StartsWith("60")) s = "0" + s[2..];
        return s;
    }
    public static bool IsValidPhone(string phone) => PhonePattern.IsMatch(phone);
    public static bool IsStrongPassword(string? password)
    {
        if (password is null || password.Length < 8 || password.Length > 64) return false;
        return password.Any(char.IsUpper) && password.Any(char.IsLower) &&
            password.Any(char.IsDigit) && password.Any(c => !char.IsLetterOrDigit(c) && !char.IsWhiteSpace(c));
    }
}
