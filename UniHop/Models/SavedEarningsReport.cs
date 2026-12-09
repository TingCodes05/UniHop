using System.ComponentModel.DataAnnotations;
namespace UniHop.Models;
public sealed class SavedEarningsReport
{
    public int Id { get; set; }
    public int DriverId { get; set; }
    [Required, StringLength(100)] public string Title { get; set; } = "";
    public DateTime Start { get; set; }
    public DateTime End { get; set; }
    [Required, StringLength(10)] public string Method { get; set; } = "all";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
public sealed class RideRequestActivity
{
    public int Id { get; set; }
    public int PassengerId { get; set; }
    public int RequestId { get; set; }
    [Required, StringLength(20)] public string Action { get; set; } = "";
    [Required, StringLength(350)] public string Detail { get; set; } = "";
    public DateTime At { get; set; } = DateTime.UtcNow;
}
