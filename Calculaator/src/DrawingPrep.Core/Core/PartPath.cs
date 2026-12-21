namespace FinestSteelCalculator.Core.Models;

/// <summary>An owner-relative tool path. It never defines a part's material area or nesting footprint.</summary>
public sealed class PartPath
{
    public string Id { get; set; } = string.Empty;
    public List<string> SourceObjectIds { get; set; } = new();
    public List<Point2D> Points { get; set; } = new();
    public bool Closed { get; set; }

    public PartPath Copy(Func<Point2D, Point2D>? transform = null) => new()
    {
        Id = Id,
        SourceObjectIds = SourceObjectIds?.ToList() ?? new(),
        Points = Points.Select(p => transform?.Invoke(p) ?? new Point2D(p.X, p.Y)).ToList(),
        Closed = Closed
    };
}
