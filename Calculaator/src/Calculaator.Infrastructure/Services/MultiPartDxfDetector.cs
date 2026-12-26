using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.Infrastructure.Services;

/// <summary>
/// Tuvastab ühes DXF-failis mitu eraldi detaili kontuuride ruumilise
/// eraldatuse põhjal.
///
/// Algoritm:
///   1. Ehita iga suletud kontuuri ümber bounding-box (+ puhver).
///   2. Grupeeri kontuurid: kaks kontuuri kuuluvad samasse gruppi kui
///      nende bounding-box-id kattuvad (AABB intersect).
///   3. Tuvasta "väliskontuur" vs "aug" (auk on täielikult sisestusse
///      teise kontuuri sisse).
///   4. Iga grupp = üks Part.
///
/// Kasutamine:
///   var parts = MultiPartDxfDetector.Detect(singlePart);
///   // parts.Count == 1  →  üks detail (tavaline juhtum)
///   // parts.Count > 1   →  mitu detaili samas failis
/// </summary>
public static class MultiPartDxfDetector
{
    // Minimaalne kontuuri pindala (mm²), mida loetakse päris kontuuri
    private const double MinContourAreaMm2 = 1.0;
    // Puhver bbox-ide ühendamiseks (mm) — kaks kontuuri on samas detailis
    // kui nende bbox-id on alla selle vahemiku
    private const double GroupingGapMm = 2.0;

    /// <summary>
    /// Võtab sisse ühe Part-i (kogu DXF failist loetud) ja tagastab loendi
    /// Part-idest, üks iga tuvastatud detaili kohta.
    /// Kui tuvastus ei anna mõtet (1 detail / ebatäielikud kontuurid), 
    /// tagastatakse sisendPart muutmata.
    /// </summary>
    public static List<Part> Detect(Part source)
    {
        if (source.Outlines == null || source.Outlines.Count == 0)
            return new List<Part> { source };

        // Filtreeri liiga väikesed kontuurid
        var validOutlines = source.Outlines
            .Where(o => o != null && o.Count >= 3 && Math.Abs(SignedArea(o)) >= MinContourAreaMm2)
            .ToList();

        if (validOutlines.Count <= 1)
            return new List<Part> { source };

        // Arvuta iga kontuuri bbox
        var boxes = validOutlines
            .Select(o => ComputeBbox(o))
            .ToList();

        // Union-Find gruppimine
        var parent = Enumerable.Range(0, validOutlines.Count).ToArray();
        for (int i = 0; i < boxes.Count; i++)
        {
            for (int j = i + 1; j < boxes.Count; j++)
            {
                if (BboxNear(boxes[i], boxes[j], GroupingGapMm))
                    Union(parent, i, j);
            }
        }

        // Koonda grupid
        var groups = new Dictionary<int, List<int>>();
        for (int i = 0; i < validOutlines.Count; i++)
        {
            int root = Find(parent, i);
            if (!groups.ContainsKey(root)) groups[root] = new();
            groups[root].Add(i);
        }

        if (groups.Count == 1)
            return new List<Part> { source }; // üks detail — ei muuda midagi

        // Ehita iga grupi jaoks eraldi Part
        var result = new List<Part>();
        int partIndex = 0;
        foreach (var (_, indices) in groups)
        {
            var groupOutlines = indices.Select(i => validOutlines[i]).ToList();
            var outerOutlines = FindOuterContours(groupOutlines);
            var holeOutlines  = groupOutlines.Except(outerOutlines).ToList();

            // Bbox kogu grupist
            var allPts = groupOutlines.SelectMany(o => o).ToList();
            double minX = allPts.Min(p => p.X), maxX = allPts.Max(p => p.X);
            double minY = allPts.Min(p => p.Y), maxY = allPts.Max(p => p.Y);
            double w = maxX - minX, h = maxY - minY;

            // Lõikepikkus: välispiir JA avad (2.7.33: varem ainult välispiir, kuigi torked loeti avadega – aeg tuli liiga väike).
            double cutLength   = groupOutlines.Sum(o => Perimeter(o));
            double outerArea   = outerOutlines.Sum(o => Math.Abs(SignedArea(o)));
            double holesArea   = holeOutlines.Sum(o => Math.Abs(SignedArea(o)));
            double netArea     = Math.Max(0, outerArea - holesArea);
            int pierces = Math.Max(1, outerOutlines.Count) + holeOutlines.Count;

            var p = new Part
            {
                Id           = Guid.NewGuid().ToString("N")[..8],
                Name         = $"{source.Name}_osa{partIndex + 1}",   // 2.7.33: ka avadeta detailid saavad oma nime (Monitoris eristatavad)
                WidthMm      = Math.Round(w, 2),
                HeightMm     = Math.Round(h, 2),
                ThicknessMm  = source.ThicknessMm,
                Quantity     = source.Quantity,
                MaterialKey  = source.MaterialKey,
                PerimeterMm  = Math.Round(cutLength, 2),
                PierceCount  = pierces,
                FilePath     = source.FilePath,
                Outlines     = groupOutlines,
                Contours     = ContourGeometry.FromOutlines(groupOutlines),   // LTT klassid ja nurgad nagu ühe detailiga failil
                SourceType   = source.SourceType,
            };

            // SourceMeta: lisa info suletud/avatud kontuuride kohta
            p.SourceMeta["closed_contours"]  = outerOutlines.Count;
            p.SourceMeta["hole_contours"]     = holeOutlines.Count;
            p.SourceMeta["net_area_mm2"]      = Math.Round(netArea, 2);
            p.SourceMeta["multi_part_index"]  = partIndex;
            p.SourceMeta["multi_part_total"]  = groups.Count;

            result.Add(p);
            partIndex++;
        }

        Attach(source.OpenCutPaths, true);
        Attach(source.EngravingPaths, false);
        return result;

        void Attach(IEnumerable<PartPath> paths, bool cut)
        {
            foreach(var path in paths)
            {
                PartPathGeometry.Validate(path,cut);
                var owners=result.Where(p=>PartPathGeometry.IsInside(p,path)).ToList();
                if(owners.Count!=1)throw new ArgumentException("Raja detailiomanik on määramata või mitmetähenduslik. / The path has no unique part owner.");
                var owner=owners[0];
                if(cut)
                {
                    owner.OpenCutPaths.Add(path.Copy());
                    owner.PerimeterMm+=PartPathGeometry.Length(path);
                    owner.PierceCount++;
                    if(owner.Contours.Count==0)owner.Contours=ContourGeometry.FromOutlines(owner.Outlines);
                    owner.Contours.Add(ContourGeometry.Analyze(path.Points,false,false));
                }
                else owner.EngravingPaths.Add(path.Copy());
            }
        }
    }

    // ─── Geomeetria abifunktsioonid ──────────────────────────────────────

    private static (double MinX, double MinY, double MaxX, double MaxY) ComputeBbox(
        List<Point2D> outline)
    {
        double minX = double.MaxValue, minY = double.MaxValue;
        double maxX = double.MinValue, maxY = double.MinValue;
        foreach (var p in outline)
        {
            if (p.X < minX) minX = p.X;
            if (p.X > maxX) maxX = p.X;
            if (p.Y < minY) minY = p.Y;
            if (p.Y > maxY) maxY = p.Y;
        }
        return (minX, minY, maxX, maxY);
    }

    private static bool BboxNear(
        (double MinX, double MinY, double MaxX, double MaxY) a,
        (double MinX, double MinY, double MaxX, double MaxY) b,
        double gap)
    {
        // Kas bbox-id kattuvad või on lähemad kui gap mm
        return !(a.MaxX + gap < b.MinX || b.MaxX + gap < a.MinX ||
                 a.MaxY + gap < b.MinY || b.MaxY + gap < a.MinY);
    }

    /// <summary>Shoelace formula — positiivne = CCW, negatiivne = CW</summary>
    public static double SignedArea(List<Point2D> pts)
    {
        double sum = 0;
        int n = pts.Count;
        for (int i = 0; i < n; i++)
        {
            var a = pts[i];
            var b = pts[(i + 1) % n];
            sum += (a.X * b.Y) - (b.X * a.Y);
        }
        return sum / 2.0;
    }

    private static double Perimeter(List<Point2D> pts)
    {
        double len = 0;
        for (int i = 0; i < pts.Count; i++)
        {
            var a = pts[i];
            var b = pts[(i + 1) % pts.Count];
            len += Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));
        }
        return len;
    }

    /// <summary>
    /// Tuvastab väliskontuurid: kontuur, mida ei ole täielikult sisestusse teise kontuuri sisse.
    /// Lihtsustus: kasutab kontuuri keskmise punkti "inside test" teiste kontuuride vastu.
    /// </summary>
    private static List<List<Point2D>> FindOuterContours(List<List<Point2D>> outlines)
    {
        var outer = new List<List<Point2D>>();
        foreach (var c in outlines)
        {
            var center = new Point2D(
                c.Average(p => p.X),
                c.Average(p => p.Y));
            bool isInside = false;
            foreach (var other in outlines)
            {
                if (other == c) continue;
                if (PointInPolygon(center, other))
                {
                    isInside = true;
                    break;
                }
            }
            if (!isInside) outer.Add(c);
        }
        return outer.Count > 0 ? outer : outlines; // fallback: kõik on väliskontuurid
    }

    /// <summary>Ray casting test — punkt polügooni sees?</summary>
    private static bool PointInPolygon(Point2D pt, List<Point2D> poly)
    {
        int n = poly.Count;
        bool inside = false;
        for (int i = 0, j = n - 1; i < n; j = i++)
        {
            var pi = poly[i];
            var pj = poly[j];
            if ((pi.Y > pt.Y) != (pj.Y > pt.Y) &&
                pt.X < (pj.X - pi.X) * (pt.Y - pi.Y) / (pj.Y - pi.Y) + pi.X)
                inside = !inside;
        }
        return inside;
    }

    // ─── Union-Find ───────────────────────────────────────────────────────

    private static int Find(int[] parent, int i)
    {
        if (parent[i] != i) parent[i] = Find(parent, parent[i]);
        return parent[i];
    }

    private static void Union(int[] parent, int i, int j)
    {
        parent[Find(parent, i)] = Find(parent, j);
    }
}
