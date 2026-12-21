using System.Collections.Concurrent;
using System.Globalization;
using System.Numerics;
using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.Core.Geometry;

/// <summary>Jüri 02.11: what symmetry a part's outline has (the rings the solver gets: holes kept for it included).</summary>
/// <param name="RotationOrder">k ≥ 1: turning the outline by 360°/k about its area centroid gives the same outline (1 = no rotational symmetry).
/// Tested for k = 2…<see cref="ShapeSymmetry.MaxOrder"/> (and their common multiple when that one matches too).</param>
/// <param name="Circular">Every k of 2…<see cref="ShapeSymmetry.MaxOrder"/> matches (a disc, a ring, a polygon close to a circle).</param>
/// <param name="Mirror">The outline mirrored the way <see cref="PartPlacement"/> mirrors (x → −x) is the same outline turned by
/// <see cref="MirrorTurnDegrees"/>: the mirrored part at angle a is the part at angle a + <see cref="MirrorTurnDegrees"/>.</param>
/// <param name="MirrorAxisDegrees">Direction of one mirror axis through the centroid (degrees, 0…180).</param>
/// <param name="ToleranceMm">Largest distance from any point of the turned (or mirrored) outline to the outline itself.</param>
public sealed record ShapeSymmetryInfo(int RotationOrder, bool Circular, bool Mirror, double MirrorAxisDegrees, double ToleranceMm)
{
    public static readonly ShapeSymmetryInfo None = new(1, false, false, 0, 0);

    public bool Any => RotationOrder > 1 || Mirror;

    /// <summary>φ with mirror(outline) = rotate(outline, φ): the reflection about the axis at α is rotate(2α + 180°) ∘ mirror(x → −x).</summary>
    public double MirrorTurnDegrees => AngleRange.Normalize(-2 * MirrorAxisDegrees - 180);

    /// <summary>"rot7 mirror", "rot2", "circle mirror", "none" (for the diagnostics log).</summary>
    public string Label
    {
        get
        {
            if (!Any) return "none";
            string rot = Circular ? "circle" : RotationOrder > 1 ? "rot" + RotationOrder.ToString(CultureInfo.InvariantCulture) : string.Empty;
            return Mirror ? (rot.Length > 0 ? rot + " mirror" : "mirror") : rot;
        }
    }
}

/// <summary>The angles (and the mirror flag) the solver needs after folding the ones that give the same shape.</summary>
/// <param name="Angles">One angle of every class of equivalent angles, ascending.</param>
/// <param name="Mirror">Mirror still needed (false when every mirrored orientation is the same shape as one of <paramref name="Angles"/>).</param>
/// <param name="Added">Angles in <paramref name="Angles"/> that were not in the input: allowed angles that stand for a mirrored orientation
/// (the mirror flag, which doubles every angle, was dropped for them).</param>
public sealed record SymmetryFold(IReadOnlyList<int> Angles, bool Mirror, int Added);

/// <summary>Jüri 02.11: symmetry of a part's solver outline and the folding of nesting orientations that give the same shape.
/// The solver prepares every pair of orientations of the group (no-fit polygons), so its time to the first layout grows with their
/// count; a rectangle at 0/90/180/270° is the same shape at 0 and 180°, a gear with 7 teeth the same every 51.43°, and a mirror-symmetric
/// part the same mirrored (only turned). Matching: every vertex and edge midpoint of the turned (mirrored) outline lies within
/// <see cref="ShapeSymmetryInfo.ToleranceMm"/> of the outline (and back), tested with a segment grid; a bounding-box test rejects most
/// turns at once. A part placed at the kept angle is the same real part as at the folded one, and the layout is read and checked with the
/// real outline at the angle the solver gives, so folding never needs a remapping and never makes a layout invalid (only a part that is
/// almost but not exactly symmetric could lose a little density, which the tight tolerance keeps negligible).</summary>
public sealed class ShapeSymmetry
{
    /// <summary>Largest rotational order tested.</summary>
    public const int MaxOrder = 36;

    /// <summary>Default match tolerance (mm). DXF arcs are cut into chords with 0.02 mm error, so a symmetric part drawn with arcs that are split
    /// differently still matches; a vertex moved by 0.1 mm does not.</summary>
    public const double DefaultToleranceMm = 0.05;

    /// <summary>Angles whose difference is less than this many degrees from a multiple of 360°/k count as equivalent (k = 1: only the same angle).
    /// Candidate angles are whole degrees (multiples of the rotation step) and the hull-edge alignments of <see cref="NestAngles"/> are snapped to
    /// them, so the 7 symmetric hull edges of a 7-tooth gear give angles 51 or 52° apart (51.43°) whose remainders differ by up to 0.86°: the same
    /// alignment below the step's resolution.</summary>
    public const double FoldAngleToleranceDegrees = 1.0;

    private const int CacheLimit = 1024;
    private static readonly ConcurrentDictionary<(ulong Hash, int Count, double Tol), ShapeSymmetry> Cache = new();

    private readonly double[] _sx, _sy;            // sample points (vertices + edge midpoints), centred on the area centroid, in a scrambled order
    private readonly double[] _ax, _ay, _bx, _by;  // segments, centred
    private readonly List<int>[] _cells;
    private readonly double _gx0, _gy0, _cell;
    private readonly int _nx, _ny;
    private readonly double _minX, _maxX, _minY, _maxY, _radius, _tol;
    private readonly Dictionary<long, bool> _turns = new();

    public ShapeSymmetryInfo Info { get; }

    /// <summary>Match tolerance for a part: <see cref="DefaultToleranceMm"/>, at most 0.2 % of the part's size (a 10 mm part: 0.02 mm).</summary>
    public static double ToleranceFor(IEnumerable<IReadOnlyList<Point2D>> rings)
    {
        double minX = double.MaxValue, maxX = double.MinValue, minY = double.MaxValue, maxY = double.MinValue;
        foreach (var r in rings)
            foreach (var p in r) { minX = Math.Min(minX, p.X); maxX = Math.Max(maxX, p.X); minY = Math.Min(minY, p.Y); maxY = Math.Max(maxY, p.Y); }
        double size = Math.Max(maxX - minX, maxY - minY);
        return size > 0 && double.IsFinite(size) ? Math.Min(DefaultToleranceMm, 0.002 * size) : DefaultToleranceMm;
    }

    /// <summary>The symmetry of the rings (outer rings and holes, even/odd), remembered by the rings' coordinates and the tolerance: parts are
    /// nested again and again, and every solver run of a group gets the same rings.</summary>
    public static ShapeSymmetry Of(IEnumerable<IReadOnlyList<Point2D>> rings, double? toleranceMm = null)
    {
        var list = rings.Where(r => r.Count >= 3).ToList();
        double tol = toleranceMm ?? ToleranceFor(list);
        ulong hash = 1469598103934665603UL;
        int count = 0;
        foreach (var r in list)
        {
            hash = (hash ^ (ulong)r.Count) * 1099511628211UL;
            foreach (var p in r)
            {
                hash = (hash ^ (ulong)BitConverter.DoubleToInt64Bits(p.X)) * 1099511628211UL;
                hash = (hash ^ (ulong)BitConverter.DoubleToInt64Bits(p.Y)) * 1099511628211UL;
                count++;
            }
        }
        var key = (hash, count, tol);
        if (Cache.TryGetValue(key, out var known)) return known;
        var made = new ShapeSymmetry(list, tol);
        if (Cache.Count >= CacheLimit) Cache.Clear();
        Cache[key] = made;
        return made;
    }

    /// <summary>Detects the symmetry of the rings now (not remembered; see <see cref="Of"/>).</summary>
    public ShapeSymmetry(IReadOnlyList<IReadOnlyList<Point2D>> rings, double toleranceMm = DefaultToleranceMm)
    {
        _tol = Math.Max(1e-6, toleranceMm);
        var list = rings.Where(r => r.Count >= 3).ToList();
        var (cx, cy) = Centroid(list);
        var segA = new List<(double X, double Y)>();
        var segB = new List<(double X, double Y)>();
        var samples = new List<(double X, double Y)>();
        foreach (var r in list)
            for (int i = 0; i < r.Count; i++)
            {
                double x0 = r[i].X - cx, y0 = r[i].Y - cy, x1 = r[(i + 1) % r.Count].X - cx, y1 = r[(i + 1) % r.Count].Y - cy;
                segA.Add((x0, y0)); segB.Add((x1, y1));
                samples.Add((x0, y0)); samples.Add(((x0 + x1) / 2, (y0 + y1) / 2));
            }
        _ax = segA.Select(p => p.X).ToArray(); _ay = segA.Select(p => p.Y).ToArray();
        _bx = segB.Select(p => p.X).ToArray(); _by = segB.Select(p => p.Y).ToArray();
        // A scrambled order: a turn that does not match usually fails on one of the first points tested.
        int n = samples.Count, stride = n > 1 ? Stride(n) : 1;
        _sx = new double[n]; _sy = new double[n];
        for (int i = 0, j = 0; i < n; i++, j = (j + stride) % n) { _sx[i] = samples[j].X; _sy[i] = samples[j].Y; }
        if (n == 0) { _cells = Array.Empty<List<int>>(); Info = ShapeSymmetryInfo.None; return; }
        _minX = _sx.Min(); _maxX = _sx.Max(); _minY = _sy.Min(); _maxY = _sy.Max();
        _radius = Math.Sqrt(Enumerable.Range(0, n).Max(i => _sx[i] * _sx[i] + _sy[i] * _sy[i]));
        // Segment grid over the box (+ tol): a point is near the outline when a segment of its cell is within tol.
        double w = _maxX - _minX + 2 * _tol, h = _maxY - _minY + 2 * _tol;
        _cell = Math.Max(Math.Max(w, h) / 96, 4 * _tol);
        _gx0 = _minX - _tol; _gy0 = _minY - _tol;
        _nx = Math.Max(1, (int)Math.Ceiling(w / _cell)); _ny = Math.Max(1, (int)Math.Ceiling(h / _cell));
        _cells = new List<int>[_nx * _ny];
        for (int s = 0; s < _ax.Length; s++)
        {
            int i0 = CellX(Math.Min(_ax[s], _bx[s]) - _tol), i1 = CellX(Math.Max(_ax[s], _bx[s]) + _tol);
            int j0 = CellY(Math.Min(_ay[s], _by[s]) - _tol), j1 = CellY(Math.Max(_ay[s], _by[s]) + _tol);
            for (int i = i0; i <= i1; i++)
                for (int j = j0; j <= j1; j++)
                    (_cells[j * _nx + i] ??= new()).Add(s);
        }
        Info = Detect();
    }

    private static int Stride(int n)
    {
        int s = Math.Max(1, (int)(n * 0.6180339887));
        while (Gcd(s, n) != 1) s++;
        return s;
    }

    private static int Gcd(int a, int b) { while (b != 0) (a, b) = (b, a % b); return Math.Abs(a); }

    private int CellX(double x) => Math.Clamp((int)Math.Floor((x - _gx0) / _cell), 0, _nx - 1);
    private int CellY(double y) => Math.Clamp((int)Math.Floor((y - _gy0) / _cell), 0, _ny - 1);

    /// <summary>Area centroid with even/odd rings (a ring inside an odd number of others is a hole); the vertex mean when the area is nil.</summary>
    private static (double X, double Y) Centroid(List<IReadOnlyList<Point2D>> rings)
    {
        double sa = 0, sx = 0, sy = 0;
        foreach (var r in rings)
        {
            double a2 = 0, cx = 0, cy = 0;
            for (int i = 0; i < r.Count; i++)
            {
                var p = r[i]; var q = r[(i + 1) % r.Count];
                double c = p.X * q.Y - q.X * p.Y;
                a2 += c; cx += (p.X + q.X) * c; cy += (p.Y + q.Y) * c;
            }
            if (Math.Abs(a2) < 1e-12) continue;
            int depth = rings.Count(o => !ReferenceEquals(o, r) && NestGeometry.Contains(o, r[0]));
            double sign = (depth % 2 == 0 ? 1 : -1) * Math.Sign(a2);
            // Centroid of the ring = (cx, cy) / (3·a2); weight |area| with the even/odd sign.
            double area = Math.Abs(a2) / 2;
            sa += sign * area; sx += sign * area * cx / (3 * a2); sy += sign * area * cy / (3 * a2);
        }
        if (Math.Abs(sa) > 1e-9) return (sx / sa, sy / sa);
        var all = rings.SelectMany(r => r).ToList();
        return all.Count == 0 ? (0, 0) : (all.Average(p => p.X), all.Average(p => p.Y));
    }

    private bool Near(double x, double y)
    {
        if (x < _gx0 || y < _gy0) return false;
        int i = (int)Math.Floor((x - _gx0) / _cell), j = (int)Math.Floor((y - _gy0) / _cell);
        if (i >= _nx || j >= _ny) return false;
        var cell = _cells[j * _nx + i];
        if (cell == null) return false;
        double t2 = _tol * _tol;
        foreach (int s in cell)
        {
            double ax = _ax[s], ay = _ay[s], dx = _bx[s] - ax, dy = _by[s] - ay, len = dx * dx + dy * dy;
            double t = len <= 0 ? 0 : Math.Clamp(((x - ax) * dx + (y - ay) * dy) / len, 0, 1);
            double ex = ax + t * dx - x, ey = ay + t * dy - y;
            if (ex * ex + ey * ey <= t2) return true;
        }
        return false;
    }

    /// <summary>Every sample mapped by (x, y) → (a·x + b·y, c·x + d·y) lies within tol of the outline; the box test first.</summary>
    private bool Maps(double a, double b, double c, double d)
    {
        double minX = double.MaxValue, maxX = double.MinValue, minY = double.MaxValue, maxY = double.MinValue;
        for (int i = 0; i < _sx.Length; i++)
        {
            double x = a * _sx[i] + b * _sy[i], y = c * _sx[i] + d * _sy[i];
            if (x < minX) minX = x; if (x > maxX) maxX = x; if (y < minY) minY = y; if (y > maxY) maxY = y;
        }
        double slack = _tol + 1e-9;
        if (Math.Abs(minX - _minX) > slack || Math.Abs(maxX - _maxX) > slack || Math.Abs(minY - _minY) > slack || Math.Abs(maxY - _maxY) > slack)
            return false;
        for (int i = 0; i < _sx.Length; i++)
            if (!Near(a * _sx[i] + b * _sy[i], c * _sx[i] + d * _sy[i])) return false;
        return true;
    }

    /// <summary>The outline turned by <paramref name="degrees"/> about its centroid is the same outline (both ways within tol).</summary>
    public bool RotationMatches(double degrees)
    {
        double norm = AngleRange.Normalize(degrees);
        if (norm < 1e-9 || norm > 360 - 1e-9) return true;
        if (_sx.Length == 0) return false;
        long key = (long)Math.Round(norm * 1e6);
        lock (_turns)
            if (_turns.TryGetValue(key, out bool known)) return known;
        double r = norm * Math.PI / 180, c = Math.Cos(r), s = Math.Sin(r);
        // Forward: the turned samples lie on the outline; back: the outline's samples lie on the turned outline (= turned back onto it).
        bool match = Maps(c, -s, s, c) && Maps(c, s, -s, c);
        lock (_turns) _turns[key] = match;
        return match;
    }

    /// <summary>The outline mirrored about the line through the centroid at <paramref name="axisDegrees"/> is the same outline. A reflection is its own
    /// inverse, so one direction of the test is enough.</summary>
    public bool AxisMatches(double axisDegrees)
    {
        if (_sx.Length == 0) return false;
        double r = 2 * axisDegrees * Math.PI / 180, c = Math.Cos(r), s = Math.Sin(r);
        return Maps(c, s, s, -c);
    }

    private ShapeSymmetryInfo Detect()
    {
        var orders = Enumerable.Range(2, MaxOrder - 1).Where(k => RotationMatches(360.0 / k)).ToList();
        int order = orders.Count == 0 ? 1 : orders.Max();
        bool circular = orders.Count == MaxOrder - 1;
        if (!circular && orders.Count > 1)
        {
            // k1 and k2 both symmetries: so is 360°/lcm (a regular 90-gon matches 30 and 18 → 90).
            long lcm = orders.Aggregate(1L, (l, k) => l / Gcd((int)Math.Min(l, int.MaxValue), k) * k);
            if (lcm > order && lcm <= 720 && RotationMatches(360.0 / lcm)) order = (int)lcm;
        }
        foreach (double axis in AxisCandidates(order, circular))
            if (AxisMatches(axis))
                return new(order, circular, true, AngleRange.Normalize(axis) % 180, _tol);
        return new(order, circular, false, 0, _tol);
    }

    /// <summary>Mirror axis candidates from the outline's angular moments c_m = ∮ z̄^m ds (about the centroid): for an outline symmetric about the
    /// axis at α, arg c_m = −m·α (mod π), so α = (−arg c_m + jπ)/m. Moments of m = k, 2k, 3k (k = rotational order; 1…4 without one) are used,
    /// folded modulo the axis period 180°/k; then the axis through the farthest point, 0° and 90° as a fallback (e.g. for a circle).</summary>
    private IEnumerable<double> AxisCandidates(int order, bool circular)
    {
        var result = new List<double>();
        double period = 180.0 / Math.Max(1, order);
        void Add(double axis)
        {
            double a = ((axis % period) + period) % period;
            if (!result.Any(x => Math.Min(Math.Abs(x - a), period - Math.Abs(x - a)) < 1e-6)) result.Add(a);
        }
        var ms = order > 1 ? new[] { order, 2 * order, 3 * order } : new[] { 1, 2, 3, 4 };
        if (!circular)
            foreach (int m in ms)
            {
                var (cm, c0) = Moment(m);
                if (c0 <= 0 || cm.Magnitude < 1e-9 * c0) continue;
                double arg = cm.Phase;
                for (int j = 0; j < m; j++) Add((-arg + j * Math.PI) / m * 180 / Math.PI);
            }
        int far = Enumerable.Range(0, _sx.Length).OrderByDescending(i => _sx[i] * _sx[i] + _sy[i] * _sy[i]).First();
        Add(Math.Atan2(_sy[far], _sx[far]) * 180 / Math.PI);
        Add(0);
        Add(90);
        return result;
    }

    private static readonly double[] GaussX = { -0.8611363115940526, -0.3399810435848563, 0.3399810435848563, 0.8611363115940526 };
    private static readonly double[] GaussW = { 0.3478548451374538, 0.6521451548625461, 0.6521451548625461, 0.3478548451374538 };

    /// <summary>∮ z̄^m ds over all rings (coordinates scaled by the largest radius), and the length ∮ ds.</summary>
    private (Complex Cm, double C0) Moment(int m)
    {
        double scale = _radius > 0 ? 1 / _radius : 1, piece = 1.0 / 64;
        Complex sum = Complex.Zero;
        double length = 0;
        for (int s = 0; s < _ax.Length; s++)
        {
            double ax = _ax[s] * scale, ay = _ay[s] * scale, dx = (_bx[s] - _ax[s]) * scale, dy = (_by[s] - _ay[s]) * scale;
            double len = Math.Sqrt(dx * dx + dy * dy);
            if (len <= 0) continue;
            int parts = Math.Max(1, (int)Math.Ceiling(len / piece));
            for (int p = 0; p < parts; p++)
                for (int g = 0; g < GaussX.Length; g++)
                {
                    double t = (p + (GaussX[g] + 1) / 2) / parts;
                    var z = new Complex(ax + t * dx, -(ay + t * dy)); // z̄
                    sum += Complex.Pow(z, m) * (GaussW[g] / 2 * len / parts);
                }
            length += len;
        }
        return (sum, length);
    }

    /// <summary>The outline at angle <paramref name="b"/> is the outline at angle <paramref name="a"/>: the difference is less than
    /// <see cref="FoldAngleToleranceDegrees"/> from a multiple of 360°/k, or (k ≥ 2) the outline turned by it matches (a circle, an order above
    /// <see cref="MaxOrder"/>).</summary>
    public bool Equivalent(double a, double b)
    {
        double d = AngleRange.Normalize(b - a);
        if (Math.Min(d, 360 - d) < 1e-9) return true;
        double period = 360.0 / Math.Max(1, Info.RotationOrder), r = d % period;
        if (Math.Min(r, period - r) < FoldAngleToleranceDegrees - 1e-9) return true;
        return Info.RotationOrder > 1 && RotationMatches(d);
    }

    /// <summary>The angles (allowed ones, e.g. the fitting candidates of <see cref="NestAngles"/>) with one angle kept of every class of equivalent
    /// ones (<see cref="Equivalent"/>; the one closest to 0° first), and the mirror flag dropped when every mirrored orientation is the same shape as a
    /// kept angle (mirrored part at a = part at a + φ). When some mirrored orientation is not, <paramref name="mayAdd"/> may supply the allowed angle
    /// (a multiple of <paramref name="step"/> within the fold tolerance of a + φ) instead, when that gives fewer orientations than the
    /// mirror flag, which doubles every angle (so the result never has more orientations than the input); without it (or when an angle is not allowed) the mirror flag stays. Only reduces what the input allows.</summary>
    public SymmetryFold Fold(IReadOnlyList<int> angles, bool mirror, int step = 1, Func<int, bool>? mayAdd = null)
    {
        if (angles.Count == 0 || !Info.Any) return new(angles, mirror, 0);
        var kept = new List<int>();
        foreach (int a in angles.Distinct().OrderBy(a => Math.Min(AngleRange.Normalize(a), 360 - AngleRange.Normalize(a))).ThenBy(a => AngleRange.Normalize(a)))
            if (!kept.Any(k => Equivalent(k, a))) kept.Add(a);
        int added = 0;
        if (mirror && Info.Mirror)
        {
            double phi = Info.MirrorTurnDegrees;
            var extra = new List<int>();
            bool all = true;
            foreach (int a in kept)
            {
                double image = a + phi;
                if (kept.Concat(extra).Any(k => Equivalent(k, image))) continue;
                int st = Math.Clamp(step, 1, 360);
                int b = ((int)Math.Round(AngleRange.Normalize(image) / st) * st) % 360;
                if (mayAdd != null && Equivalent(b, image) && mayAdd(b)) { extra.Add(b); continue; }
                all = false;
                break;
            }
            // (Angles instead of the mirror flag only when that is fewer orientations: the same count stays as it was.)
            if (all && kept.Count + extra.Count < 2 * kept.Count)
            {
                kept.AddRange(extra);
                added = extra.Count;
                mirror = false;
            }
        }
        kept.Sort((x, y) => AngleRange.Normalize(x).CompareTo(AngleRange.Normalize(y)));
        return new(kept, mirror, added);
    }

    /// <summary>Orientations the solver prepares for a part: angles × (2 with mirror).</summary>
    public static int Orientations(int angles, bool mirror) => angles * (mirror ? 2 : 1);
}
