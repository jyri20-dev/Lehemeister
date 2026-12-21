using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.Core.Geometry;

/// <summary>Candidate rotations for nesting. Coarse steps (at most 8 angles) are tried exhaustively.
/// Fine steps (e.g. 1°) use "smart" angles: 0/90/180/270 plus the angles that align the longest
/// convex-hull edges with the sheet axes, snapped to the step grid. Every angle is a multiple of the step.</summary>
public static class NestAngles
{
    public const int ExhaustiveLimit = 8;

    /// <summary>Candidates restricted to allowed ranges (e.g. grain direction 0±25°). Adds the range end points
    /// snapped inwards to the step grid, so every range contributes at least one angle.</summary>
    public static IReadOnlyList<int> Candidates(IEnumerable<IReadOnlyList<Point2D>> rings, int step,
        IReadOnlyList<AngleRange>? ranges, int maxHullAlignments = 4, double minEdgeShare = 0.08)
    {
        var full = Candidates(rings, step, maxHullAlignments, minEdgeShare);
        if (ranges == null || AngleRanges.IsAll(ranges)) return full;
        var result = new SortedSet<int>(full.Where(a => AngleRanges.Contains(ranges, a)));
        foreach (var r in ranges)
        {
            int lo = (int)Math.Ceiling(r.Start / step - 1e-9) * step, hi = (int)Math.Floor(r.End / step + 1e-9) * step;
            if (lo <= hi) { result.Add(Norm(lo)); result.Add(Norm(hi)); }
            else result.Add(Norm((int)Math.Round((r.Start + r.End) / 2))); // Range narrower than the step: its centre.
        }
        return result.ToList();
    }

    private static int Norm(int a) => ((a % 360) + 360) % 360;

    public static IReadOnlyList<int> Candidates(IEnumerable<IReadOnlyList<Point2D>> rings, int step,
        int maxHullAlignments = 4, double minEdgeShare = 0.08)
    {
        if (step < 1 || step > 360) throw new ArgumentOutOfRangeException(nameof(step));
        if (360 / step <= ExhaustiveLimit)
            return Enumerable.Range(0, (359 / step) + 1).Select(i => i * step).ToList();

        var result = new SortedSet<int>();
        foreach (var a in new[] { 0, 90, 180, 270 }) result.Add(Snap(a, step));

        var hull = ConvexHull(rings.SelectMany(r => r).ToList());
        if (hull.Count >= 3)
        {
            var edges = new List<(double Length, double Angle)>();
            for (int i = 0; i < hull.Count; i++)
            {
                var a = hull[i]; var b = hull[(i + 1) % hull.Count];
                double dx = b.X - a.X, dy = b.Y - a.Y, len = Math.Sqrt(dx * dx + dy * dy);
                if (len > 0) edges.Add((len, Math.Atan2(dy, dx) * 180 / Math.PI));
            }
            double perimeter = edges.Sum(e => e.Length);
            var alignments = new List<int>();
            foreach (var e in edges.OrderByDescending(e => e.Length))
            {
                if (alignments.Count >= maxHullAlignments || e.Length < perimeter * minEdgeShare) break;
                // Rotating by -edgeAngle puts the edge on the X axis; modulo 90 covers both axes.
                int theta = Snap(Mod(-e.Angle, 90), step) % 90;
                if (alignments.Any(t => Math.Abs(t - theta) < step || Math.Abs(t - theta) > 90 - step)) continue;
                alignments.Add(theta);
            }
            foreach (var theta in alignments)
                for (int k = 0; k < 4; k++) result.Add(Snap(theta + 90 * k, step));
        }
        return result.ToList();
    }

    private static int Snap(double angle, int step)
    {
        int snapped = (int)Math.Round(Mod(angle, 360) / step) * step;
        return snapped >= 360 ? 0 : snapped;
    }

    private static double Mod(double a, double m) => ((a % m) + m) % m;

    /// <summary>Andrew monotone chain; counter-clockwise, without collinear points.</summary>
    public static List<Point2D> ConvexHull(List<Point2D> points)
    {
        var pts = points.Distinct().OrderBy(p => p.X).ThenBy(p => p.Y).ToList();
        if (pts.Count < 3) return pts;
        var hull = new List<Point2D>(pts.Count * 2);
        static double Cross(Point2D o, Point2D a, Point2D b) => (a.X - o.X) * (b.Y - o.Y) - (a.Y - o.Y) * (b.X - o.X);
        foreach (var p in pts)
        {
            while (hull.Count >= 2 && Cross(hull[^2], hull[^1], p) <= 0) hull.RemoveAt(hull.Count - 1);
            hull.Add(p);
        }
        int lower = hull.Count + 1;
        for (int i = pts.Count - 2; i >= 0; i--)
        {
            var p = pts[i];
            while (hull.Count >= lower && Cross(hull[^2], hull[^1], p) <= 0) hull.RemoveAt(hull.Count - 1);
            hull.Add(p);
        }
        hull.RemoveAt(hull.Count - 1);
        return hull;
    }
}
