using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.Core.Geometry;

/// <summary>
/// Kontuuri pikkus, ümbritsev kast ja nurkade arv tükeldatud polüjoonest (DXF/BOX import tükeldab kaared kõõluveaga
/// ≤ 0,02 mm, seega kaare tipud pööravad harva üle 20°). Nurk loetakse, kui suund muutub ≥ <see cref="CornerAngleDeg"/>
/// ja mõlemad naaberlõigud on pikemad, kui sellise pöördega tükeldatud kaare kõõl saab olla (2 × 0,04·cot(θ/4) mm):
/// nii ei loeta pisikeste kaarte tükeldustippe nurkadeks. Lühikesed lõigud (≤ <see cref="MergeTolMm"/>, nt suletud
/// pilude ühenduslõigud) liidetakse enne naabertipuga, et üks nurk ei laguneks kaheks.
/// </summary>
public static class ContourGeometry
{
    public const double CornerAngleDeg = 20.0;
    /// <summary>Lühemad lõigud liidetakse eelmise tipuga (DXF pilude sulgemine kuni 0,25 mm).</summary>
    public const double MergeTolMm = 0.26;
    private const double ChordToleranceMm = 0.02;

    public static ContourInfo Analyze(IReadOnlyList<Point2D> points, bool closed, bool isOuter)
    {
        var pts = Compact(points, closed);
        var info = new ContourInfo { IsOuter = isOuter, IsOpen = !closed };
        if (pts.Count == 0) return info;
        double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
        foreach (var p in points)
        {
            if (p.X < minX) minX = p.X; if (p.X > maxX) maxX = p.X;
            if (p.Y < minY) minY = p.Y; if (p.Y > maxY) maxY = p.Y;
        }
        info.BBoxWMm = maxX - minX;
        info.BBoxHMm = maxY - minY;
        info.LengthMm = Length(points, closed);
        info.CornerCount = CountCorners(pts, closed);
        if (closed) info.AreaMm2 = Area(points);
        return info;
    }

    /// <summary>Suletud polüjoone pindala mm² (shoelace, absoluutväärtus; korduv lõpp-punkt lubatud).</summary>
    public static double Area(IReadOnlyList<Point2D> ring)
    {
        if (ring.Count < 3) return 0;
        double sum = 0;
        for (int i = 0; i < ring.Count; i++)
        {
            var a = ring[i]; var b = ring[(i + 1) % ring.Count];
            sum += a.X * b.Y - b.X * a.Y;
        }
        return Math.Abs(sum) / 2;
    }

    /// <summary>Kontuurid Outlines-ist (suletud rõngad, esimene punkt võib korduda lõpus). Sügavus paaris/paaritu
    /// sisalduvuse järgi: rõngas, mida ümbritseb paaritu arv teisi, on auk.</summary>
    public static List<ContourInfo> FromOutlines(IReadOnlyList<List<Point2D>> outlines)
    {
        var rings = outlines.Where(o => o is { Count: >= 3 }).Select(o => Strip(o)).Where(r => r.Count >= 3).ToList();
        var boxes = rings.Select(Box).ToList();
        var result = new List<ContourInfo>(rings.Count);
        // Jüri 18.11 (P-RL-005: 21 513 ava): kandidaadid kastide ruudustikust (RingBoxIndex), mitte kõik n² paari.
        var index = rings.Count > 32 ? new RingBoxIndex(boxes) : null;
        for (int i = 0; i < rings.Count; i++)
        {
            int depth = 0;
            var probe = rings[i][0];
            foreach (int j in index?.Covering(probe.X, probe.Y) ?? Enumerable.Range(0, rings.Count).ToList())
            {
                if (i == j) continue;
                var b = boxes[j];
                if (probe.X < b.MinX || probe.X > b.MaxX || probe.Y < b.MinY || probe.Y > b.MaxY) continue;
                // Rõngas, mille kast ei mahu teise omasse, ei saa selle sees olla (välistab identsed/kattuvad rõngad).
                if (boxes[i].MinX < b.MinX - 1e-6 || boxes[i].MaxX > b.MaxX + 1e-6 || boxes[i].MinY < b.MinY - 1e-6 || boxes[i].MaxY > b.MaxY + 1e-6) continue;
                if (Inside(rings[j], probe)) depth++;
            }
            result.Add(Analyze(rings[i], true, depth % 2 == 0));
        }
        return result;
    }

    /// <summary>Kontuurideta rea hinnang: ristkülik W×H nelja nurgaga + (läbistused − 1) auku, mille pikkus on
    /// ülejäänud perimeeter võrdselt jagatuna (suurus = ekvivalentne läbimõõt L/π).</summary>
    public static List<ContourInfo> Estimate(double widthMm, double heightMm, double perimeterMm, int pierceCount)
    {
        double w = Math.Max(widthMm, 1), h = Math.Max(heightMm, 1);
        var list = new List<ContourInfo>
        {
            new() { LengthMm = 2 * (w + h), BBoxWMm = w, BBoxHMm = h, IsOuter = true, CornerCount = 4, AreaMm2 = w * h }
        };
        int holes = Math.Max(0, pierceCount - 1);
        double rest = perimeterMm - 2 * (w + h);
        if (holes > 0 && rest > 0)
        {
            double each = rest / holes;
            double d = each / Math.PI;
            for (int i = 0; i < holes; i++)
                list.Add(new ContourInfo { LengthMm = each, BBoxWMm = d, BBoxHMm = d, IsOuter = false, AreaMm2 = Math.PI * d * d / 4 });
        }
        else if (rest > 0)
            list[0].LengthMm += rest; // perimeeter on kastist pikem, auke pole: kogu pikkus välispiirile
        return list;
    }

    public static double Length(IReadOnlyList<Point2D> pts, bool closed)
    {
        double len = 0;
        for (int i = 1; i < pts.Count; i++) len += Dist(pts[i - 1], pts[i]);
        if (closed && pts.Count > 2) len += Dist(pts[^1], pts[0]);
        return len;
    }

    /// <summary>Nurkade arv: suunamuutus ≥ CornerAngleDeg ja naaberlõigud pikemad kui tükeldatud kaare kõõl sama pöördega;
    /// lühikesed lõigud (≤ MergeTolMm) liidetakse enne.</summary>
    public static int CountCorners(IReadOnlyList<Point2D> points, bool closed)
    {
        var pts = Compact(points, closed);
        int n = pts.Count;
        if (n < 3) return 0;
        int corners = 0;
        int first = closed ? 0 : 1, last = closed ? n - 1 : n - 2;
        for (int i = first; i <= last; i++)
        {
            var a = pts[(i - 1 + n) % n]; var b = pts[i]; var c = pts[(i + 1) % n];
            double ux = b.X - a.X, uy = b.Y - a.Y, vx = c.X - b.X, vy = c.Y - b.Y;
            double lu = Math.Sqrt(ux * ux + uy * uy), lv = Math.Sqrt(vx * vx + vy * vy);
            if (lu < 1e-9 || lv < 1e-9) continue;
            double cos = Math.Clamp((ux * vx + uy * vy) / (lu * lv), -1, 1);
            double deg = Math.Acos(cos) * 180 / Math.PI;
            if (deg < CornerAngleDeg) continue;
            // Kõõluveaga 0,02 mm tükeldatud kaare kõõl pöördel θ on kuni 2·0,02·cot(θ/4); päris nurga lõigud on pikemad.
            double quarter = deg / 4 * Math.PI / 180;
            double maxChord = 2 * ChordToleranceMm / Math.Tan(quarter);
            if (Math.Min(lu, lv) < 2 * maxChord) continue;
            corners++;
        }
        return corners;
    }

    /// <summary>Eemaldab korduva lõpp-punkti ja liidab lühikesed lõigud (≤ MergeTolMm) eelmise tipuga.</summary>
    private static List<Point2D> Compact(IReadOnlyList<Point2D> points, bool closed)
    {
        var src = closed ? Strip(points) : points.ToList();
        var pts = new List<Point2D>(src.Count);
        foreach (var p in src)
        {
            if (pts.Count > 0 && Dist(pts[^1], p) <= MergeTolMm) continue;
            pts.Add(p);
        }
        if (closed && pts.Count > 1 && Dist(pts[^1], pts[0]) <= MergeTolMm) pts.RemoveAt(pts.Count - 1);
        return pts;
    }

    private static List<Point2D> Strip(IReadOnlyList<Point2D> ring)
    {
        var r = ring.ToList();
        while (r.Count > 1 && Dist(r[0], r[^1]) < 1e-9) r.RemoveAt(r.Count - 1);
        return r;
    }

    private static (double MinX, double MinY, double MaxX, double MaxY) Box(List<Point2D> pts)
        => (pts.Min(p => p.X), pts.Min(p => p.Y), pts.Max(p => p.X), pts.Max(p => p.Y));

    private static bool Inside(List<Point2D> ring, Point2D p)
    {
        bool inside = false;
        for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
        {
            var a = ring[i]; var b = ring[j];
            if ((a.Y > p.Y) != (b.Y > p.Y) && p.X < (b.X - a.X) * (p.Y - a.Y) / (b.Y - a.Y) + a.X)
                inside = !inside;
        }
        return inside;
    }

    private static double Dist(Point2D a, Point2D b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }
}
