using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;

/// <summary>NestGeometry.Conflicts as it was before the pruned, allocation-free version (commit 2bcc55d),
/// kept verbatim as the oracle for the differential test: every ring pair and edge pair is checked.</summary>
static class ReferenceGeometry
{
    const double Epsilon = NestGeometry.Epsilon;

    public static bool Conflicts(NestGeometry.Shape a, double ax, double ay, NestGeometry.Shape b, double bx, double by,
        double gap, CancellationToken ct = default)
    {
        // A microscopic clearance at zero gap avoids coincident/collinear ambiguity.
        double clearance = Math.Max(gap, 1e-6);
        if (ax + a.Width + clearance < bx || bx + b.Width + clearance < ax
            || ay + a.Height + clearance < by || by + b.Height + clearance < ay) return false;
        var ar = Translate(a.Rings, ax, ay); var br = Translate(b.Rings, bx, by);
        foreach (var ra in ar)
        foreach (var rb in br)
        for (int i = 0; i < ra.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            for (int j = 0; j < rb.Count; j++)
            {
                var a1 = ra[i]; var a2 = ra[(i + 1) % ra.Count];
                var b1 = rb[j]; var b2 = rb[(j + 1) % rb.Count];
                if (Intersects(a1, a2, b1, b2)) return true;
                double d = Math.Min(Math.Min(PointSegmentSquared(a1, b1, b2), PointSegmentSquared(a2, b1, b2)),
                    Math.Min(PointSegmentSquared(b1, a1, a2), PointSegmentSquared(b2, a1, a2)));
                if (d < Math.Pow(Math.Max(0, clearance - Epsilon), 2)) return true;
            }
        }
        return ar.Any(r => Filled(br, r[0])) || br.Any(r => Filled(ar, r[0]));
    }
    private static List<List<Point2D>> Translate(List<List<Point2D>> rings, double x, double y)
        => rings.Select(r => r.Select(p => new Point2D(p.X + x, p.Y + y)).ToList()).ToList();
    private static bool Filled(List<List<Point2D>> rings, Point2D p) => rings.Count(r => Contains(r, p)) % 2 == 1;
    public static bool Contains(IReadOnlyList<Point2D> r, Point2D p)
    {
        bool inside = false;
        for (int i = 0, j = r.Count - 1; i < r.Count; j = i++)
            if ((r[i].Y > p.Y) != (r[j].Y > p.Y)
                && p.X < (r[j].X-r[i].X)*(p.Y-r[i].Y)/(r[j].Y-r[i].Y)+r[i].X) inside = !inside;
        return inside;
    }
    private static double DistanceSquared(Point2D a, Point2D b) => (a.X-b.X)*(a.X-b.X)+(a.Y-b.Y)*(a.Y-b.Y);
    private static double PointSegmentSquared(Point2D p, Point2D a, Point2D b)
    {
        double len = DistanceSquared(a,b);
        if (len < Epsilon * Epsilon) return DistanceSquared(p,a);
        double t = Math.Clamp(((p.X-a.X)*(b.X-a.X)+(p.Y-a.Y)*(b.Y-a.Y))/len, 0, 1);
        return DistanceSquared(p, new(a.X+t*(b.X-a.X), a.Y+t*(b.Y-a.Y)));
    }
    private static double Cross(Point2D a, Point2D b, Point2D p) => (b.X-a.X)*(p.Y-a.Y)-(b.Y-a.Y)*(p.X-a.X);
    private static bool Intersects(Point2D a, Point2D b, Point2D c, Point2D d)
    {
        double x = Cross(a,b,c), y = Cross(a,b,d), z = Cross(c,d,a), t = Cross(c,d,b);
        if (((x > 0 && y < 0) || (x < 0 && y > 0)) && ((z > 0 && t < 0) || (z < 0 && t > 0))) return true;
        return PointSegmentSquared(a,c,d) < Epsilon*Epsilon || PointSegmentSquared(b,c,d) < Epsilon*Epsilon
            || PointSegmentSquared(c,a,b) < Epsilon*Epsilon || PointSegmentSquared(d,a,b) < Epsilon*Epsilon;
    }
}
