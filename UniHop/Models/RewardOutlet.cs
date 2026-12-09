using System.ComponentModel.DataAnnotations;
namespace UniHop.Models;
public sealed class RewardOutlet
{
    public int Id { get; set; }
    [Required, StringLength(90)] public string Name { get; set; } = "";
    public bool Active { get; set; } = true;
    [StringLength(40)] public string? ImageKey { get; set; }
}
