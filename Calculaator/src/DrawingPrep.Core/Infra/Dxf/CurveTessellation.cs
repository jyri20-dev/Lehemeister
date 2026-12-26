using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.Infrastructure.Services;

/// <summary>Chord-error tessellation for DXF curves. Every polygon vertex lies on the curve and no
/// chord deviates more than <see cref="ChordToleranceMm"/> from it, up to the vertex cap.</summary>
internal static class CurveTessellation
{
    /// <summary>Largest allowed distance between a curve and its chord (mm).</summary>
    public const double ChordToleranceMm = 0.02;
    /// <summary>Vertex cap: at most 1024 segments per arc, circle or ellipse (plus up to four quadrant points).
    /// A full circle keeps the 0.02 mm bound up to R ≈ 4 250 mm; above that the chord error grows linearly
    /// (about 0.047 mm at R = 10 m). Partial arcs of huge radius stay within the bound because the cap counts
    /// segments, not angle. Splines stop at 16 384 points, and a file at 1 000 000 vertices (DxfGeometryCollector).</summary>
    public const int MaxSegmentsPerCurve = 1024;
    /// <summary>Tiny circles still get an octagon at least.</summary>
    public const int MinSegmentsPerTurn = 8;

    /// <summary>Segments for a circular sweep of the given radius so that the chord error stays within tol.</summary>
    public static int Segments(double radius, double sweepRad, double tol)
    {
        sweepRad = Math.Abs(sweepRad);
        if (!(radius > 0) || !(sweepRad > 0) || !double.IsFinite(radius) || !double.IsFinite(sweepRad)) return 1;
        // Sagitta r(1 - cos(step/2)) = tol, written with asin so it stays exact for very large radii.
        double step = tol >= 2 * radius ? Math.PI : 4 * Math.Asin(Math.Sqrt(tol / (2 * radius)));
        step = Math.Min(step, 2 * Math.PI / MinSegmentsPerTurn);
        return (int)Math.Clamp(Math.Ceiling(sweepRad / step - 1e-9), 1, MaxSegmentsPerCurve);
    }

    /// <summary>Circular arc points from startRad over sweepRad (signed, CCW positive), both ends included.
    /// Quadrant points inside the sweep are added as vertices, so the extents of an unrotated arc are exact.</summary>
    public static List<(double X, double Y)> Arc(double cx, double cy, double r, double startRad, double sweepRad, double tol)
    {
        int n = Segments(r, sweepRad, tol);
        var angles = new List<double>(n + 5);
        for (int i = 0; i <= n; i++) angles.Add(startRad + sweepRad * i / n);
        double lo = Math.Min(startRad, startRad + sweepRad), hi = Math.Max(startRad, startRad + sweepRad);
        double minGap = Math.Abs(sweepRad) / n * 1e-3;
        for (double q = Math.Ceiling(lo / (Math.PI / 2)) * (Math.PI / 2); q < hi; q += Math.PI / 2)
            if (angles.All(a => Math.Abs(a - q) > minGap)) angles.Add(q);
        if (angles.Count > n + 1) angles.Sort(sweepRad >= 0 ? Comparer<double>.Default : Comparer<double>.Create((a, b) => b.CompareTo(a)));
        return angles.Select(t => (cx + r * Math.Cos(t), cy + r * Math.Sin(t))).ToList();
    }

    /// <summary>Points strictly between a and b for a polyline bulge segment (bulge = tan(sweep / 4)).
    /// Positive bulge turns counter-clockwise. Returns an empty list for a straight segment.</summary>
    public static List<(double X, double Y)> BulgeInterior((double X, double Y) a, (double X, double Y) b, double bulge, double tol)
    {
        double chord = Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));
        if (Math.Abs(bulge) < 1e-10 || chord < 1e-12 || !double.IsFinite(bulge)) return new List<(double, double)>();
        double sweep = 4 * Math.Atan(bulge);
        double radius = chord * (1 + bulge * bulge) / (4 * Math.Abs(bulge));
        double k = (1 - bulge * bulge) / (4 * bulge);
        double cx = (a.X + b.X) / 2 - (b.Y - a.Y) * k, cy = (a.Y + b.Y) / 2 + (b.X - a.X) * k;
        double start = Math.Atan2(a.Y - cy, a.X - cx);
        var arc = Arc(cx, cy, radius, start, sweep, tol);
        // The ends are the polyline vertices themselves.
        return arc.GetRange(1, arc.Count - 2);
    }

    /// <summary>Elliptical arc in its own frame (semi-axes a ≥ b along x/y) by parameter, ends included.
    /// The chord error of a parameter step is largest at the major axis ends, where it equals a circle of radius a.</summary>
    public static List<(double X, double Y)> Ellipse(double a, double b, double t0, double sweep, double tol)
    {
        int n = Segments(Math.Max(a, b), sweep, tol);
        var pts = new List<(double, double)>(n + 1);
        for (int i = 0; i <= n; i++)
        {
            double t = t0 + sweep * i / n;
            pts.Add((a * Math.Cos(t), b * Math.Sin(t)));
        }
        return pts;
    }
}

/// <summary>2D affine map x' = A x + B y + Tx, y' = C x + D y + Ty (block and unit transforms).</summary>
internal readonly record struct Affine2(double A, double B, double C, double D, double Tx, double Ty)
{
    public static Affine2 Scale(double s) => new(s, 0, 0, s, 0, 0);

    public (double X, double Y) Apply(double x, double y) => (A * x + B * y + Tx, C * x + D * y + Ty);

    /// <summary>This map applied after <paramref name="inner"/>.</summary>
    public Affine2 After(Affine2 inner) => new(
        A * inner.A + B * inner.C, A * inner.B + B * inner.D,
        C * inner.A + D * inner.C, C * inner.B + D * inner.D,
        A * inner.Tx + B * inner.Ty + Tx, C * inner.Tx + D * inner.Ty + Ty);

    /// <summary>Largest singular value: how much a local length can grow.</summary>
    public double MaxStretch
    {
        get
        {
            double s = A * A + B * B + C * C + D * D, det = A * D - B * C;
            return Math.Sqrt(Math.Max(0, (s + Math.Sqrt(Math.Max(0, s * s - 4 * det * det))) / 2));
        }
    }
}

/// <summary>One imported entity as a polyline in millimetres (world XY). Closed paths do not repeat the first point.</summary>
internal sealed class DxfPath
{
    public List<Point2D> Points { get; } = new();
    public bool Closed { get; set; }
    public string Layer { get; set; } = "0";
    public string Kind { get; set; } = "";
    /// <summary>2.7.33: the entity is drawn with a dashed, hidden or centre linetype (bend line, hidden edge), see <see cref="DxfLinetypePolicy"/>.</summary>
    public bool Dashed { get; set; }
    public IReadOnlyList<string> SourceObjectIds { get; set; } = Array.Empty<string>();
}
