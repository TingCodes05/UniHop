namespace UniHop.Models;

/// <summary>
/// Password is used for the request only and never echoed back to the page.
/// This page is NOT an authenticated Driver session.
/// </summary>
public sealed class DriverApplicationStatusVm
{
    public string Email { get; set; } = "";
    public string Password { get; set; } = "";
    public string DriverName { get; set; } = "";
    public string? Status { get; set; }
    public string? RejectedKind { get; set; }
    public string? RejectionReason { get; set; }
    public int VerifiedCount { get; set; }
    public string? Error { get; set; }
}
