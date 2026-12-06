using System.ComponentModel.DataAnnotations;

namespace UniHop.Models;

public sealed class RideAlert
{
    public long Id { get; set; }
    public int RecipientId { get; set; }
    public int RideRequestId { get; set; }
    [MaxLength(16)] public string Kind { get; set; } = "";
    [MaxLength(150)] public string SenderName { get; set; } = "";
    [MaxLength(260)] public string Detail { get; set; } = "";
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public DateTime? ReadUtc { get; set; }
}
