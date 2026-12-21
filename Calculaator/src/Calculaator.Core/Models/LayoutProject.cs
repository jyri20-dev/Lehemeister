namespace FinestSteelCalculator.Core.Models;

public class LayoutProject
{
    public long? ProjectId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Kind { get; set; } = "layout";
    public string PayloadJson { get; set; } = "{}";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
