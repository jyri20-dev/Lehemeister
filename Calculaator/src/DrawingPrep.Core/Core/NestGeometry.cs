using System.Runtime.CompilerServices;
using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.Core.Geometry;

/// <summary>Millimetre polygon geometry shared by the solver and manual editor.
/// Hole nesting uses the even/odd rule. Without it, nested rings are filled.
/// Curves must already be tessellated by the importer.</summary>
public static class NestGeometry
{
    public sealed record Shape(List<List<Point2D>> Rings, double Width, double Height);
    public const double Epsilon = 1e-7;

    public static Shape Build(Part part, double angle, bool trueShape = true,
        bool useHoles = false, bool mirrorX = false, bool mirrorY = false, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var rings = part.Outlines?.Where(r => r is { Count: >= 3 })
            .Select(r => r.ToList()).ToList() ?? new();
        if (rings.SelectMany(r => r).Any(p => !double.IsFinite(p.X) || !double.IsFinite(p.Y)))
            throw new ArgumentException($"Detaili {part.Name} kontuur sisaldab vigaseid koordinaate.");
        foreach (var ring in rings)
            if (ring.Count > 1 && DistanceSquared(ring[0], ring[^1]) < Epsilon * Epsilon)
                ring.RemoveAt(ring.Count - 1);
        if (rings.Any(r => r.Count < 3 || Math.Abs(Area(r)) < Epsilon))
            throw new ArgumentException($"Detaili {part.Name} kontuuril puudub pindala.");
        if (rings.Count == 0)
        {
            if (!double.IsFinite(part.WidthMm) || !double.IsFinite(part.HeightMm) || part.WidthMm <= 0 || part.HeightMm <= 0)
                throw new ArgumentException($"Detaili {part.Name} mõõdud peavad olema positiivsed.");
            rings.Add(Rectangle(part.WidthMm, part.HeightMm));
        }
        double minX = rings.SelectMany(r => r).Min(p => p.X), minY = rings.SelectMany(r => r).Min(p => p.Y);
        double w = rings.SelectMany(r => r).Max(p => p.X) - minX;
        double h = rings.SelectMany(r => r).Max(p => p.Y) - minY;
        rings = rings.Select(r => r.Select(p => new Point2D(p.X - minX, p.Y - minY)).ToList()).ToList();
        if (!trueShape) rings = new() { Rectangle(w, h) };
        else if (!useHoles)
        {
            // Keep every disjoint exterior, not only the largest polygon.
            var info = rings.Select(r => (Ring: r, Area: Math.Abs(Area(r)),
                MinX: r.Min(p => p.X), MinY: r.Min(p => p.Y), MaxX: r.Max(p => p.X), MaxY: r.Max(p => p.Y))).ToList();
            // Jüri 18.11 (P-RL-005: 21 531 kontuuri): ümbritsejad kastide ruudustikust, mitte kõik paarid (n² oli 24 s nurga kohta, kui välisserv on viimane).
            var index = info.Count > 32 ? new RingBoxIndex(info.Select(r => (r.MinX, r.MinY, r.MaxX, r.MaxY)).ToList()) : null;
            rings = info.Where(r =>
            {
                ct.ThrowIfCancellationRequested();
                var candidates = index?.Covering(r.Ring[0].X, r.Ring[0].Y).Select(i => info[i]) ?? info;
                return !candidates.Any(o => o.Area > r.Area && o.MinX <= r.MinX && o.MinY <= r.MinY
                    && o.MaxX >= r.MaxX && o.MaxY >= r.MaxY && Contains(o.Ring, r.Ring[0]));
            }).Select(r => r.Ring).ToList();
        }
        double rad = angle * Math.PI / 180, c = Math.Cos(rad), s = Math.Sin(rad);
        rings = rings.Select(r => r.Select(p =>
        {
            ct.ThrowIfCancellationRequested();
            double x = mirrorX ? w - p.X : p.X, y = mirrorY ? h - p.Y : p.Y;
            return new Point2D(x * c - y * s, x * s + y * c);
        }).ToList()).ToList();
        minX = rings.SelectMany(r => r).Min(p => p.X); minY = rings.SelectMany(r => r).Min(p => p.Y);
        w = rings.SelectMany(r => r).Max(p => p.X) - minX;
        h = rings.SelectMany(r => r).Max(p => p.Y) - minY;
        return new(rings.Select(r => r.Select(p => new Point2D(p.X - minX, p.Y - minY)).ToList()).ToList(), w, h);
    }

    public static bool Fits(Shape a, double x, double y, double width, double height, double margin)
        => double.IsFinite(x) && double.IsFinite(y) && x >= margin - Epsilon && y >= margin - Epsilon
        && x + a.Width <= width - margin + Epsilon && y + a.Height <= height - margin + Epsilon;

    /// <summary>True when the placed shapes overlap or come closer than <paramref name="gap"/>
    /// (edge crossing, edge distance, or one ring start inside the other's even/odd area).</summary>
    public static bool Conflicts(Shape a, double ax, double ay, Shape b, double bx, double by,
        double gap, CancellationToken ct = default)
    {
        // A microscopic clearance at zero gap avoids coincident/collinear ambiguity.
        double clearance = Math.Max(gap, 1e-6);
        if (ax + a.Width + clearance < bx || bx + b.Width + clearance < ax
            || ay + a.Height + clearance < by || by + b.Height + clearance < ay) return false;
        var fa = Flat.Of(a); var fb = Flat.Of(b);
        double limit = Math.Pow(Math.Max(0, clearance - Epsilon), 2);
        // Sheet coordinates are formed exactly as p + offset, so every test sees the same numbers as the plain
        // all-pairs loop. Ring and edge pairs whose boxes are more than the clearance apart cannot reach
        // the distance limit and are skipped; nothing is allocated.
        for (int ka = 0; ka < fa.X.Length; ka++)
        {
            double raMinX = fa.MinX[ka] + ax, raMaxX = fa.MaxX[ka] + ax, raMinY = fa.MinY[ka] + ay, raMaxY = fa.MaxY[ka] + ay;
            var xa = fa.X[ka]; var ya = fa.Y[ka]; int na = xa.Length;
            for (int kb = 0; kb < fb.X.Length; kb++)
            {
                double rbMinX = fb.MinX[kb] + bx, rbMaxX = fb.MaxX[kb] + bx, rbMinY = fb.MinY[kb] + by, rbMaxY = fb.MaxY[kb] + by;
                if (raMaxX + clearance < rbMinX || rbMaxX + clearance < raMinX
                    || raMaxY + clearance < rbMinY || rbMaxY + clearance < raMinY) continue;
                var xb = fb.X[kb]; var yb = fb.Y[kb]; int nb = xb.Length;
                for (int i = 0; i < na; i++)
                {
                    int i2 = i + 1 == na ? 0 : i + 1;
                    double a1x = xa[i] + ax, a1y = ya[i] + ay, a2x = xa[i2] + ax, a2y = ya[i2] + ay;
                    double loX = Math.Min(a1x, a2x) - clearance, hiX = Math.Max(a1x, a2x) + clearance;
                    double loY = Math.Min(a1y, a2y) - clearance, hiY = Math.Max(a1y, a2y) + clearance;
                    if (hiX < rbMinX || loX > rbMaxX || hiY < rbMinY || loY > rbMaxY) continue;
                    ct.ThrowIfCancellationRequested();
                    for (int j = 0; j < nb; j++)
                    {
                        int j2 = j + 1 == nb ? 0 : j + 1;
                        double b1x = xb[j] + bx, b2x = xb[j2] + bx;
                        if ((b1x < loX && b2x < loX) || (b1x > hiX && b2x > hiX)) continue;
                        double b1y = yb[j] + by, b2y = yb[j2] + by;
                        if ((b1y < loY && b2y < loY) || (b1y > hiY && b2y > hiY)) continue;
                        if (Intersects(a1x, a1y, a2x, a2y, b1x, b1y, b2x, b2y)) return true;
                        double d = Math.Min(Math.Min(PointSegmentSquared(a1x, a1y, b1x, b1y, b2x, b2y), PointSegmentSquared(a2x, a2y, b1x, b1y, b2x, b2y)),
                            Math.Min(PointSegmentSquared(b1x, b1y, a1x, a1y, a2x, a2y), PointSegmentSquared(b2x, b2y, a1x, a1y, a2x, a2y)));
                        if (d < limit) return true;
                    }
                }
            }
        }
        for (int ka = 0; ka < fa.X.Length; ka++)
            if (fa.X[ka].Length > 0 && Filled(fb, bx, by, fa.X[ka][0] + ax, fa.Y[ka][0] + ay)) return true;
        for (int kb = 0; kb < fb.X.Length; kb++)
            if (fb.X[kb].Length > 0 && Filled(fa, ax, ay, fb.X[kb][0] + bx, fb.Y[kb][0] + by)) return true;
        return false;
    }

    /// <summary>Shape rings as flat coordinate arrays with a box per ring, built once per shape for <see cref="Conflicts"/>.
    /// Shapes are not modified after <see cref="Build"/>, so the cache never goes stale.</summary>
    private sealed class Flat
    {
        private static readonly ConditionalWeakTable<Shape, Flat> Cache = new();
        public readonly double[][] X, Y;
        public readonly double[] MinX, MinY, MaxX, MaxY;

        private Flat(Shape shape)
        {
            int n = shape.Rings.Count;
            X = new double[n][]; Y = new double[n][];
            MinX = new double[n]; MinY = new double[n]; MaxX = new double[n]; MaxY = new double[n];
            for (int k = 0; k < n; k++)
            {
                var ring = shape.Rings[k];
                var x = X[k] = new double[ring.Count]; var y = Y[k] = new double[ring.Count];
                double minX = double.PositiveInfinity, minY = double.PositiveInfinity, maxX = double.NegativeInfinity, maxY = double.NegativeInfinity;
                for (int i = 0; i < ring.Count; i++)
                {
                    x[i] = ring[i].X; y[i] = ring[i].Y;
                    minX = Math.Min(minX, x[i]); maxX = Math.Max(maxX, x[i]);
                    minY = Math.Min(minY, y[i]); maxY = Math.Max(maxY, y[i]);
                }
                MinX[k] = minX; MinY[k] = minY; MaxX[k] = maxX; MaxY[k] = maxY;
            }
        }

        public static Flat Of(Shape shape) => Cache.GetValue(shape, static s => new Flat(s));
    }

    public static double NetArea(Part part)
    {
        var rings = Build(part, 0, true, true).Rings;
        return Math.Max(0, rings.Sum(r => Math.Abs(Area(r)) *
            (rings.Count(o => !ReferenceEquals(o, r) && Math.Abs(Area(o)) > Math.Abs(Area(r)) && Contains(o, r[0])) % 2 == 0 ? 1 : -1)));
    }
    public static double Area(IReadOnlyList<Point2D> r)
    {
        double sum = 0;
        for (int i = 0; i < r.Count; i++) { var a = r[i]; var b = r[(i + 1) % r.Count]; sum += a.X * b.Y - b.X * a.Y; }
        return sum / 2;
    }
    private static List<Point2D> Rectangle(double w, double h) => new() { new(0,0), new(w,0), new(w,h), new(0,h) };
    /// <summary>Even/odd: the point lies inside an odd number of the shape's rings (shape placed at dx, dy).
    /// A ring whose box does not contain the point cannot contain it.</summary>
    private static bool Filled(Flat s, double dx, double dy, double px, double py)
    {
        int count = 0;
        for (int k = 0; k < s.X.Length; k++)
        {
            if (px < s.MinX[k] + dx || px > s.MaxX[k] + dx || py < s.MinY[k] + dy || py > s.MaxY[k] + dy) continue;
            var x = s.X[k]; var y = s.Y[k];
            bool inside = false;
            for (int i = 0, j = x.Length - 1; i < x.Length; j = i++)
            {
                double xi = x[i] + dx, yi = y[i] + dy, xj = x[j] + dx, yj = y[j] + dy;
                if ((yi > py) != (yj > py) && px < (xj-xi)*(py-yi)/(yj-yi)+xi) inside = !inside;
            }
            if (inside) count++;
        }
        return count % 2 == 1;
    }
    public static bool Contains(IReadOnlyList<Point2D> r, Point2D p)
    {
        bool inside = false;
        for (int i = 0, j = r.Count - 1; i < r.Count; j = i++)
            if ((r[i].Y > p.Y) != (r[j].Y > p.Y)
                && p.X < (r[j].X-r[i].X)*(p.Y-r[i].Y)/(r[j].Y-r[i].Y)+r[i].X) inside = !inside;
        return inside;
    }
    /// <summary>A point where two non-adjacent edges of the ring cross, each reaching more than <paramref name="tolerance"/>
    /// past the other, or null. Touching and collinear overlaps are not crossings. Edges are swept by X.</summary>
    public static Point2D? SelfCrossing(IReadOnlyList<Point2D> ring, double tolerance = 1e-6)
    {
        int n = ring.Count;
        var length = Enumerable.Range(0, n).Select(i => Math.Sqrt(DistanceSquared(ring[i], ring[(i + 1) % n]))).ToArray();
        var order = Enumerable.Range(0, n).OrderBy(i => Math.Min(ring[i].X, ring[(i + 1) % n].X)).ToArray();
        for (int oi = 0; oi < n; oi++)
        {
            int i = order[oi];
            if (length[i] < Epsilon) continue;
            Point2D a = ring[i], b = ring[(i + 1) % n];
            double maxX = Math.Max(a.X, b.X), tolA = tolerance * length[i];
            for (int oj = oi + 1; oj < n && Math.Min(ring[order[oj]].X, ring[(order[oj] + 1) % n].X) <= maxX; oj++)
            {
                int j = order[oj];
                if (length[j] < Epsilon || j == (i + 1) % n || i == (j + 1) % n) continue; // Neighbours share a vertex.
                Point2D c = ring[j], d = ring[(j + 1) % n];
                double sc = Cross(a.X, a.Y, b.X, b.Y, c.X, c.Y), sd = Cross(a.X, a.Y, b.X, b.Y, d.X, d.Y);
                if (!(Math.Min(sc, sd) < -tolA && Math.Max(sc, sd) > tolA)) continue;
                double sa = Cross(c.X, c.Y, d.X, d.Y, a.X, a.Y), sb = Cross(c.X, c.Y, d.X, d.Y, b.X, b.Y), tolC = tolerance * length[j];
                if (!(Math.Min(sa, sb) < -tolC && Math.Max(sa, sb) > tolC)) continue;
                double t = sc / (sc - sd);
                return new Point2D(c.X + t * (d.X - c.X), c.Y + t * (d.Y - c.Y));
            }
        }
        return null;
    }
    private static double DistanceSquared(Point2D a, Point2D b) => (a.X-b.X)*(a.X-b.X)+(a.Y-b.Y)*(a.Y-b.Y);
    private static double DistanceSquared(double ax, double ay, double bx, double by) => (ax-bx)*(ax-bx)+(ay-by)*(ay-by);
    private static double PointSegmentSquared(double px, double py, double ax, double ay, double bx, double by)
    {
        double len = DistanceSquared(ax,ay,bx,by);
        if (len < Epsilon * Epsilon) return DistanceSquared(px,py,ax,ay);
        double t = Math.Clamp(((px-ax)*(bx-ax)+(py-ay)*(by-ay))/len, 0, 1);
        return DistanceSquared(px, py, ax+t*(bx-ax), ay+t*(by-ay));
    }
    private static double Cross(double ax, double ay, double bx, double by, double px, double py) => (bx-ax)*(py-ay)-(by-ay)*(px-ax);
    private static bool Intersects(double ax, double ay, double bx, double by, double cx, double cy, double dx, double dy)
    {
        double x = Cross(ax,ay,bx,by,cx,cy), y = Cross(ax,ay,bx,by,dx,dy), z = Cross(cx,cy,dx,dy,ax,ay), t = Cross(cx,cy,dx,dy,bx,by);
        if (((x > 0 && y < 0) || (x < 0 && y > 0)) && ((z > 0 && t < 0) || (z < 0 && t > 0))) return true;
        return PointSegmentSquared(ax,ay,cx,cy,dx,dy) < Epsilon*Epsilon || PointSegmentSquared(bx,by,cx,cy,dx,dy) < Epsilon*Epsilon
            || PointSegmentSquared(cx,cy,ax,ay,bx,by) < Epsilon*Epsilon || PointSegmentSquared(dx,dy,ax,ay,bx,by) < Epsilon*Epsilon;
    }
}
