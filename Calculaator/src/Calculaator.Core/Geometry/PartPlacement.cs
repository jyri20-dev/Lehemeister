using System.Runtime.CompilerServices;
using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.Core.Geometry;

/// <summary>The one rigid transform from a part's local outline to sheet millimetres.
/// Local outline → shift to min (0,0) → optional mirror → rotate CCW by AngleDegrees → shift to min (0,0) → + (X, Y).
/// So <see cref="PlacedPart.X"/>/<see cref="PlacedPart.Y"/> is the lower-left corner of the placed footprint.
/// Solver, validator, canvas and exports must all use this class; it never scales or distorts geometry.</summary>
public static class PartPlacement
{
    private sealed class Cache
    {
        public object? Outlines;
        public readonly Dictionary<(double Angle, bool MirrorX, bool MirrorY, bool TrueShape, bool Holes), NestGeometry.Shape> Shapes = new();
    }
    // Keyed by the outline list, so clones of one part (placed instances share Outlines) share the cache.
    private static readonly ConditionalWeakTable<object, Cache> Shapes = new();

    /// <summary>Holes are only open for nesting when the job allows it and the part does not forbid it.</summary>
    public static bool HolesOpen(Part part, bool jobUsesHoles) => jobUsesHoles && part.AllowPartsInHoles;

    /// <summary>Transformed shape in local coordinates with its footprint starting at (0,0). Cached per part.</summary>
    public static NestGeometry.Shape Shape(Part part, double angle, bool mirrorX = false, bool mirrorY = false,
        bool trueShape = true, bool holes = true)
    {
        object owner = part.Outlines is { Count: > 0 } ? part.Outlines : part;
        var cache = Shapes.GetOrCreateValue(owner);
        lock (cache)
        {
            // Outline-less parts are rectangles from WidthMm/HeightMm; a size edit must invalidate them.
            object version = part.Outlines is { Count: > 0 } ? part.Outlines.Count : (part.WidthMm, part.HeightMm);
            if (!Equals(cache.Outlines, version)) { cache.Shapes.Clear(); cache.Outlines = version; }
            var key = (AngleRange.Normalize(angle), mirrorX, mirrorY, trueShape, holes);
            if (!cache.Shapes.TryGetValue(key, out var shape))
            {
                shape = NestGeometry.Build(part, key.Item1, trueShape, holes, mirrorX, mirrorY);
                cache.Shapes[key] = shape;
            }
            return shape;
        }
    }

    public static NestGeometry.Shape Shape(PlacedPart pp, bool trueShape = true, bool holes = true)
        => Shape(pp.Part, pp.AngleDegrees, pp.MirrorX, pp.MirrorY, trueShape, holes);

    public static (double Width, double Height) Footprint(Part part, double angle, bool mirrorX = false, bool mirrorY = false)
    {
        var s = Shape(part, angle, mirrorX, mirrorY);
        return (s.Width, s.Height);
    }

    /// <summary>All rings (outer contours and holes) in sheet millimetres, for drawing and export.</summary>
    public static List<List<Point2D>> SheetRings(PlacedPart pp, double? x = null, double? y = null)
    {
        var shape = Shape(pp, trueShape: true, holes: true);
        double dx = x ?? pp.X, dy = y ?? pp.Y;
        return shape.Rings.Select(r => r.Select(p => new Point2D(p.X + dx, p.Y + dy)).ToList()).ToList();
    }

    /// <summary>Transforms tool paths with the cut outline's origin and rigid transform. Paths never normalize themselves.</summary>
    public static List<PartPath> SheetPaths(PlacedPart pp, IReadOnlyList<PartPath> paths, double? x = null, double? y = null)
    {
        if (paths.Count == 0) return new();
        var outline = pp.Part.Outlines.Where(r => r.Count >= 3).SelectMany(r => r).ToList();
        if (outline.Count == 0)
            throw new ArgumentException("Tool paths require a confirmed cut outline.");
        double minX=outline.Min(p=>p.X),minY=outline.Min(p=>p.Y);
        double width=outline.Max(p=>p.X)-minX,height=outline.Max(p=>p.Y)-minY;
        double rad=pp.AngleDegrees*Math.PI/180,c=Math.Cos(rad),s=Math.Sin(rad);
        Point2D Rotate(Point2D point)
        {
            double px=point.X-minX,py=point.Y-minY;
            if(pp.MirrorX)px=width-px;
            if(pp.MirrorY)py=height-py;
            return new Point2D(px*c-py*s,px*s+py*c);
        }
        var rotated=outline.Select(Rotate).ToList();
        double rx=rotated.Min(p=>p.X),ry=rotated.Min(p=>p.Y),dx=x??pp.X,dy=y??pp.Y;
        return paths.Select(path=>
        {
            PartPathGeometry.Validate(path);
            return path.Copy(p=>{var q=Rotate(p);return new Point2D(q.X-rx+dx,q.Y-ry+dy);});
        }).ToList();
    }
    /// <summary>Sets angle/mirror and updates the stored footprint so Width/Height always match the geometry.</summary>
    public static void Apply(PlacedPart pp, double angle, bool mirrorX, bool mirrorY)
    {
        var (w, h) = Footprint(pp.Part, angle, mirrorX, mirrorY);
        pp.AngleDegrees = AngleRange.Normalize(angle);
        pp.MirrorX = mirrorX; pp.MirrorY = mirrorY;
        pp.Width = w; pp.Height = h;
        pp.Rotated = Math.Abs(pp.AngleDegrees) > 1e-9;
    }
}
