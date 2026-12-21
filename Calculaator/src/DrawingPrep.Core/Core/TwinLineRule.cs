using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.Core.Geometry;

/// <summary>2.7.29 (Jüri 14.10): which parts may use TwinLine (common cut). A part that the user has not set decides by its shape:
/// a rectangular part (outer edge = four straight edges at right angles; holes allowed) is on, any other part is off.
/// The user can change either (<see cref="Part.TwinLineSetting"/>). Pure geometry, no files, no WPF.</summary>
public static class TwinLineRule
{
    /// <summary>Largest angle (as the sine of the deviation) at which a corner still counts as straight / square: 0.3°.</summary>
    private const double AngleTolerance = 0.005;

    /// <summary>The automatic setting of a part: a rectangle is on. A part without outlines is the rectangle of its width × height.</summary>
    public static bool DefaultFor(Part part) => part.AutomaticTwinLine;

    /// <summary>True when the outer edge of the drawing is a rectangle (four straight edges at right angles, any rotation); holes inside
    /// are allowed. More than one outer ring (separate pieces), an outer edge with a curve, a chamfer, a notch or a fifth corner is not a rectangle.</summary>
    public static bool IsRectangular(IReadOnlyList<List<Point2D>>? outlines)
    {
        var rings = (outlines ?? Array.Empty<List<Point2D>>()).Where(r => r is { Count: >= 3 }).ToList();
        if (rings.Count == 0) return true; // outline-less parts are width × height rectangles
        var outer = OuterRings(rings);
        if (outer.Count != 1) return false;
        var corners = Corners(outer[0]);
        if (corners.Count != 4) return false;
        for (int i = 0; i < 4; i++)
        {
            var prev = corners[(i + 3) % 4]; var here = corners[i]; var next = corners[(i + 1) % 4];
            double ax = here.X - prev.X, ay = here.Y - prev.Y, bx = next.X - here.X, by = next.Y - here.Y;
            double la = Math.Sqrt(ax * ax + ay * ay), lb = Math.Sqrt(bx * bx + by * by);
            if (la < 1e-9 || lb < 1e-9) return false;
            if (Math.Abs(ax * bx + ay * by) / (la * lb) > AngleTolerance) return false;
        }
        return true;
    }

    /// <summary>The outer rings of a drawing: the rings no larger ring contains. Rings are taken largest first and a ring is only tested against the outer
    /// rings found so far (a hole or an island lies in an outer ring whenever it lies in any larger ring), with a box test before the point test – linear in
    /// the number of rings. The earlier test compared every ring with every other ring and recomputed their areas each time: a perforated plate with a few
    /// thousand holes took seconds on the screen thread when its row appeared in the calculation table.</summary>
    private static List<List<Point2D>> OuterRings(List<List<Point2D>> rings)
    {
        var ordered = rings.Select(r => (Ring: r, Area: Math.Abs(NestGeometry.Area(r)))).OrderByDescending(r => r.Area).ToList();
        var outer = new List<(List<Point2D> Ring, double Area, double MinX, double MaxX, double MinY, double MaxY)>();
        foreach (var (ring, area) in ordered)
        {
            var first = ring[0];
            bool inside = outer.Any(o => o.Area > area && first.X >= o.MinX && first.X <= o.MaxX && first.Y >= o.MinY && first.Y <= o.MaxY
                && NestGeometry.Contains(o.Ring, first));
            if (!inside) outer.Add((ring, area, ring.Min(p => p.X), ring.Max(p => p.X), ring.Min(p => p.Y), ring.Max(p => p.Y)));
        }
        return outer.Select(o => o.Ring).ToList();
    }

    private sealed class Entry { public int Count; public bool Value; }
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<object, Entry> Cache = new();

    /// <summary><see cref="IsRectangular"/> remembered per outline list (parts that share the list share the answer); a changed number of
    /// rings recomputes it. A null or empty list is a width × height rectangle.</summary>
    public static bool IsRectangularCached(List<List<Point2D>>? outlines)
    {
        if (outlines == null || outlines.Count == 0) return true;
        lock (Cache)
        {
            if (Cache.TryGetValue(outlines, out var entry) && entry.Count == outlines.Count) return entry.Value;
            bool value = IsRectangular(outlines);
            Cache.Remove(outlines);
            Cache.Add(outlines, new Entry { Count = outlines.Count, Value = value });
            return value;
        }
    }

    /// <summary>Area of the outer edge divided by the area of its box (1 = a rectangle). A part without outlines is 1.</summary>
    public static double FillRatio(IReadOnlyList<List<Point2D>>? outlines)
    {
        var rings = (outlines ?? Array.Empty<List<Point2D>>()).Where(r => r is { Count: >= 3 }).ToList();
        if (rings.Count == 0) return 1;
        var outer = OuterRings(rings);
        var all = outer.SelectMany(r => r).ToList();
        double box = (all.Max(p => p.X) - all.Min(p => p.X)) * (all.Max(p => p.Y) - all.Min(p => p.Y));
        return box <= 1e-9 ? 0 : Math.Min(1, outer.Sum(r => Math.Abs(NestGeometry.Area(r))) / box);
    }

    /// <summary>The ring without repeated points and without points that lie on a straight line between their neighbours.</summary>
    private static List<Point2D> Corners(List<Point2D> ring)
    {
        var points = new List<Point2D>(ring.Count);
        foreach (var p in ring)
            if (points.Count == 0 || Dist2(points[^1], p) > 1e-12) points.Add(p);
        while (points.Count > 1 && Dist2(points[0], points[^1]) <= 1e-12) points.RemoveAt(points.Count - 1);
        bool removed = true;
        while (removed && points.Count > 3)
        {
            removed = false;
            for (int i = 0; i < points.Count; i++)
            {
                var prev = points[(i + points.Count - 1) % points.Count]; var here = points[i]; var next = points[(i + 1) % points.Count];
                double ax = here.X - prev.X, ay = here.Y - prev.Y, bx = next.X - here.X, by = next.Y - here.Y;
                double la = Math.Sqrt(ax * ax + ay * ay), lb = Math.Sqrt(bx * bx + by * by);
                if (la < 1e-9 || lb < 1e-9 || (Math.Abs(ax * by - ay * bx) / (la * lb) <= AngleTolerance && ax * bx + ay * by > 0))
                {
                    points.RemoveAt(i);
                    removed = true;
                    break;
                }
            }
        }
        return points;
    }

    private static double Dist2(Point2D a, Point2D b) => (a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y);
}
