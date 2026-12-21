// 2.7.29: independent geometry for the TwinLine tests: the distance between two placed parts' edges is measured segment to segment on the real
// sheet rings, not with NestGeometry.Conflicts / NestValidator, and compared strictly (1e-6). Synthetic parts only.
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;

static class TwinLineGeometry
{
    private static double PointSegment(Point2D p, Point2D a, Point2D b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y, len2 = dx * dx + dy * dy;
        double t = len2 == 0 ? 0 : Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / len2, 0, 1);
        double ex = a.X + t * dx - p.X, ey = a.Y + t * dy - p.Y;
        return Math.Sqrt(ex * ex + ey * ey);
    }

    private static double Orient(Point2D a, Point2D b, Point2D c) => (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);

    private static double SegmentSegment(Point2D a, Point2D b, Point2D c, Point2D d)
    {
        double o1 = Orient(a, b, c), o2 = Orient(a, b, d), o3 = Orient(c, d, a), o4 = Orient(c, d, b);
        if (o1 * o2 < 0 && o3 * o4 < 0) return 0; // the edges cross
        return Math.Min(Math.Min(PointSegment(a, c, d), PointSegment(b, c, d)), Math.Min(PointSegment(c, a, b), PointSegment(d, a, b)));
    }

    /// <summary>Closest distance between the boundaries of two placed parts (all rings, sheet millimetres). Capped.</summary>
    public static double Boundary(PlacedPart p, PlacedPart q, double cap)
    {
        if (p.X > q.X + q.Width + cap || q.X > p.X + p.Width + cap || p.Y > q.Y + q.Height + cap || q.Y > p.Y + p.Height + cap) return cap;
        var ra = PartPlacement.SheetRings(p); var rb = PartPlacement.SheetRings(q);
        double least = cap;
        foreach (var r1 in ra)
            foreach (var r2 in rb)
                for (int i = 0; i < r1.Count; i++)
                {
                    var a = r1[i]; var b = r1[(i + 1) % r1.Count];
                    for (int j = 0; j < r2.Count; j++)
                        least = Math.Min(least, SegmentSegment(a, b, r2[j], r2[(j + 1) % r2.Count]));
                }
        return least;
    }

    /// <summary>The closest pair on any sheet and its distance (cap when no pair is nearer).</summary>
    public static double Closest(IEnumerable<NestSheet> sheets, double cap = 3) => ClosestWhere(sheets, (_, _) => true, cap);

    /// <summary>The closest distance among the pairs the predicate accepts (e.g. two TwinLine parts, a TwinLine part and another one).</summary>
    public static double ClosestWhere(IEnumerable<NestSheet> sheets, Func<PlacedPart, PlacedPart, bool> pair, double cap = 3)
    {
        double least = cap;
        foreach (var sheet in sheets)
            for (int i = 0; i < sheet.PlacedParts.Count; i++)
                for (int j = i + 1; j < sheet.PlacedParts.Count; j++)
                {
                    var a = sheet.PlacedParts[i]; var b = sheet.PlacedParts[j];
                    if (pair(a, b)) least = Math.Min(least, Boundary(a, b, cap));
                }
        return least;
    }

    public static bool BothTwin(PlacedPart a, PlacedPart b) => a.Part.TwinLineAllowed && b.Part.TwinLineAllowed;
    public static bool Mixed(PlacedPart a, PlacedPart b) => a.Part.TwinLineAllowed != b.Part.TwinLineAllowed;
    public static bool NeitherTwin(PlacedPart a, PlacedPart b) => !a.Part.TwinLineAllowed && !b.Part.TwinLineAllowed;

    public static List<Point2D> Box(double x, double y, double w, double h) => new() { new(x, y), new(x + w, y), new(x + w, y + h), new(x, y + h) };

    public static List<Point2D> Ellipse(double cx, double cy, double a, double b, int n = 90)
        => Enumerable.Range(0, n).Select(i => new Point2D(cx + a * Math.Cos(2 * Math.PI * i / n), cy + b * Math.Sin(2 * Math.PI * i / n))).ToList();

    /// <summary>A sector of an annulus (a banana): both arcs tessellated, concave.</summary>
    public static List<Point2D> Banana(double inner, double outer, double spanDeg, int n = 60)
    {
        var ring = new List<Point2D>();
        for (int i = 0; i <= n; i++) { double t = spanDeg * Math.PI / 180 * i / n; ring.Add(new(outer * Math.Cos(t), outer * Math.Sin(t))); }
        for (int i = n; i >= 0; i--) { double t = spanDeg * Math.PI / 180 * i / n; ring.Add(new(inner * Math.Cos(t), inner * Math.Sin(t))); }
        return ring;
    }

    public static Part Make(string name, int qty, double thickness, params List<Point2D>[] rings)
    {
        var all = rings.SelectMany(r => r).ToList();
        return new Part { Id = name, Name = name, Quantity = qty, MaterialKey = "S355", ThicknessMm = thickness, Outlines = rings.ToList(),
            WidthMm = all.Max(p => p.X) - all.Min(p => p.X), HeightMm = all.Max(p => p.Y) - all.Min(p => p.Y) };
    }

    public static Part Rect(string name, double w, double h, int qty, double thickness = 3) => Make(name, qty, thickness, Box(0, 0, w, h));
}
