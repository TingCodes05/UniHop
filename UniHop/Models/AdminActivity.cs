namespace UniHop.Models;
public sealed class AdminActivity
{
    public int Id { get; set; }
    public int ActorId { get; set; }
    public int TargetId { get; set; }
    public string Action { get; set; } = "";
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
}
