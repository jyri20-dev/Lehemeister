using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Core.Geometry;
using Shape = FinestSteelCalculator.Core.Geometry.NestGeometry.Shape;

namespace FinestSteelCalculator.Infrastructure.Services;

/// <summary>Deterministic multi-order contour nesting heuristic, not an exact NFP solver.
/// Uses shared polygon clearance checks; never silently deletes placements.
/// Sheet options retain caller priority. Materials/thicknesses never share a sheet.</summary>
public class NestingService : INestingService
{
    private sealed record Config(double Angle, Shape Shape);
    private sealed record Item(Part Part, List<Config> Configs);
    private sealed record Position(NestSheet Sheet, Config Config, double X, double Y, double Score);

    public Task<IReadOnlyList<NestSheet>> BuildNestAsync(IEnumerable<Part> parts, double sheetW, double sheetH,
        double gap, double margin, CancellationToken ct = default, int rotStep = 90,
        bool trueShape = true, bool useHoles = false)
        => BuildNestMultiAsync(parts, new[] { (sheetW, sheetH, $"{sheetW:0}×{sheetH:0} mm") },
            gap, margin, ct, rotStep, trueShape, useHoles);

    public Task<IReadOnlyList<NestSheet>> BuildNestMultiAsync(IEnumerable<Part> parts,
        IReadOnlyList<(double Width, double Height, string Name)> sheetOptions,
        double gap, double margin, CancellationToken ct = default, int rotStep = 90,
        bool trueShape = true, bool useHoles = false)
        => BuildNestMultiAsync(parts, sheetOptions, gap, margin, ct, CancellationToken.None, rotStep, trueShape, useHoles);

    /// <summary>As above, with a soft stop: when <paramref name="softStop"/> is signalled (a time budget ended) the parts
    /// placed by then are returned instead of nothing; the parts not reached are simply missing from the result.
    /// <paramref name="ct"/> still abandons the job.</summary>
    public Task<IReadOnlyList<NestSheet>> BuildNestMultiAsync(IEnumerable<Part> parts,
        IReadOnlyList<(double Width, double Height, string Name)> sheetOptions,
        double gap, double margin, CancellationToken ct, CancellationToken softStop, int rotStep = 90,
        bool trueShape = true, bool useHoles = false)
    {
        if (!double.IsFinite(gap) || gap < 0 || !double.IsFinite(margin) || margin < 0)
            throw new ArgumentException("Detailide vahe ja servavaru peavad olema mittenegatiivsed arvud.");
        if (rotStep < 1 || rotStep > 360) throw new ArgumentException("Pööramissamm peab olema 1–360°.");
        var opts = sheetOptions.ToArray();
        if (opts.Length == 0 || opts.Any(o => !double.IsFinite(o.Width) || !double.IsFinite(o.Height)
            || o.Width <= 2 * margin || o.Height <= 2 * margin))
            throw new ArgumentException("Lehe mõõdud peavad olema suuremad kahekordsest servavarust.");
        // Snapshot before leaving UI thread. A later row edit cannot mutate a running job.
        var snapshot = parts.Select(p => { var c = CloneSingle(p); c.Quantity = p.Quantity;
            c.Outlines = p.Outlines.Select(r => r.ToList()).ToList();
            c.SourceMeta = new(p.SourceMeta); c.Operations = p.Operations.ToList(); return c; }).ToList();
        if (snapshot.Any(p => p.Quantity < 0 || !double.IsFinite(p.ThicknessMm) || p.ThicknessMm <= 0))
            throw new ArgumentException("Kogus ei või olla negatiivne ja paksus peab olema positiivne.");
        return Task.Run<IReadOnlyList<NestSheet>>(() =>
        {
            ct.ThrowIfCancellationRequested();
            var result = new List<NestSheet>();
            foreach (var group in snapshot.Where(p => p.Quantity > 0)
                .GroupBy(p => (Material: p.MaterialKey.Trim().ToUpperInvariant(), Thickness: p.ThicknessMm)))
            {
                var items = new List<Item>();
                foreach (var p in group)
                {
                    var configs = new List<Config>();
                    var allowed = AngleRanges.ParseOrAll(p.AllowedAngles);
                    bool holes = PartPlacement.HolesOpen(p, useHoles);
                    for (int a = 0; a < 360; a += rotStep)
                    {
                        ct.ThrowIfCancellationRequested();
                        if (!AngleRanges.Contains(allowed, a)) continue;
                        var shape = NestGeometry.Build(p, a, trueShape, holes, ct: ct);
                        if (opts.Any(o => NestGeometry.Fits(shape, margin, margin, o.Width, o.Height, margin)))
                            configs.Add(new(a, shape));
                    }
                    for (int q = 0; q < p.Quantity; q++) { ct.ThrowIfCancellationRequested(); items.Add(new(CloneSingle(p), configs)); }
                }
                List<NestSheet>? best = null;
                // Independent orderings, run serially to avoid abandoned background workers.
                for (int order = 0; order < 5; order++)
                {
                    ct.ThrowIfCancellationRequested();
                    // After a soft stop the first ordering's (partial) layout is kept; further orderings are not started.
                    if (best != null && softStop.IsCancellationRequested) break;
                    var sorted = items.OrderByDescending(i => OrderKey(i.Part, order)).ThenBy(i => i.Part.Id).ToList();
                    var packed = Pack(sorted, opts, gap, margin, ct, softStop);
                    if (best == null || Better(packed, best)) best = packed;
                }
                foreach (var sheet in best ?? new())
                {
                    sheet.Index = result.Count;
                    sheet.SheetName = $"{group.Key.Material} {group.Key.Thickness:0.###} mm · {sheet.SheetName} #{sheet.Index + 1}";
                    foreach (var pp in sheet.PlacedParts) pp.SheetIndex = sheet.Index;
                    result.Add(sheet);
                }
            }
            ct.ThrowIfCancellationRequested();
            return result;
        }, ct);
    }

    private static double OrderKey(Part p, int order) => order switch
    {
        0 => p.WidthMm * p.HeightMm,
        1 => Math.Max(p.WidthMm, p.HeightMm),
        2 => p.PerimeterMm,
        3 => Math.Min(p.WidthMm, p.HeightMm),
        _ => Math.Max(p.WidthMm, p.HeightMm) / Math.Max(1e-6, Math.Min(p.WidthMm, p.HeightMm))
    };
    private static bool Better(List<NestSheet> a, List<NestSheet> b)
    {
        int ca = a.Sum(s => s.ProducedPartCount), cb = b.Sum(s => s.ProducedPartCount);
        if (ca != cb) return ca > cb;
        double aa = a.Sum(s => s.Width*s.Height), ab = b.Sum(s => s.Width*s.Height);
        return aa < ab - 1e-6 || (Math.Abs(aa-ab) < 1e-6 && a.Count < b.Count);
    }

    private static List<NestSheet> Pack(List<Item> items,
        (double Width, double Height, string Name)[] opts, double gap, double margin, CancellationToken ct, CancellationToken softStop)
    {
        var sheets = new List<NestSheet>();
        var geometry = new Dictionary<PlacedPart, Shape>();
        foreach (var item in items)
        {
            ct.ThrowIfCancellationRequested();
            if (softStop.IsCancellationRequested) break; // the parts placed so far are the result
            if (item.Configs.Count == 0) continue; // UI reports the outstanding quantity.
            Position? best = null;
            foreach (var sheet in sheets)
            {
                best = Find(sheet, item.Configs, geometry, gap, margin, ct);
                if (best != null) break; // Fill earlier sheets before opening new ones.
            }
            if (best == null)
            {
                foreach (var opt in opts)
                {
                    var sheet = new NestSheet { Width = opt.Width, Height = opt.Height,
                        Index = sheets.Count, SheetName = opt.Name, RepeatCount = 1 };
                    best = Find(sheet, item.Configs, geometry, gap, margin, ct);
                    if (best == null) continue;
                    sheets.Add(sheet); break;
                }
            }
            if (best == null) continue;
            var pp = new PlacedPart { Part = item.Part, X = best.X, Y = best.Y,
                Width = best.Config.Shape.Width, Height = best.Config.Shape.Height,
                AngleDegrees = best.Config.Angle, Rotated = best.Config.Angle != 0, SheetIndex = best.Sheet.Index };
            best.Sheet.PlacedParts.Add(pp); geometry.Add(pp, best.Config.Shape);
        }
        // Validate with the SAME geometry as placement; never remove correct concave nests.
        foreach (var sheet in sheets)
        for (int i = 0; i < sheet.PlacedParts.Count; i++)
        {
            var a = sheet.PlacedParts[i];
            if (!NestGeometry.Fits(geometry[a], a.X, a.Y, sheet.Width, sheet.Height, margin))
                throw new InvalidOperationException("Paigutus ületab lehe piiri.");
            for (int j = 0; j < i; j++)
            {
                var b = sheet.PlacedParts[j];
                if (NestGeometry.Conflicts(geometry[a], a.X, a.Y, geometry[b], b.X, b.Y, gap, ct))
                    throw new InvalidOperationException("Paigutuse lõppkontroll leidis kattumise.");
            }
        }
        return sheets;
    }
    private static Position? Find(NestSheet sheet, List<Config> configs, Dictionary<PlacedPart, Shape> geometry,
        double gap, double margin, CancellationToken ct)
    {
        Position? best = null;
        foreach (var cfg in configs)
        foreach (var (x,y) in Candidates(sheet, cfg.Shape, geometry, gap, margin).Distinct())
        {
            ct.ThrowIfCancellationRequested();
            if (!NestGeometry.Fits(cfg.Shape, x,y,sheet.Width,sheet.Height,margin)) continue;
            // Bottom-left score; no claim of globally optimal material usage.
            double score = (y + cfg.Shape.Height) * (sheet.Width + 1) + x + cfg.Shape.Width;
            if (best != null && score >= best.Score) continue;
            if (sheet.PlacedParts.Any(p => NestGeometry.Conflicts(cfg.Shape,x,y,geometry[p],p.X,p.Y,gap,ct))) continue;
            best = new(sheet,cfg,x,y,score);
        }
        return best;
    }
    private static IEnumerable<(double X,double Y)> Candidates(NestSheet sheet, Shape shape,
        Dictionary<PlacedPart,Shape> geometry, double gap, double margin)
    {
        double d = Math.Max(gap, 2e-6);
        yield return (margin,margin);
        yield return (sheet.Width-margin-shape.Width,margin);
        yield return (margin,sheet.Height-margin-shape.Height);
        var xs = new SortedSet<double> { margin }; var ys = new SortedSet<double> { margin };
        foreach (var p in sheet.PlacedParts)
        {
            xs.Add(p.X+p.Width+d); ys.Add(p.Y+p.Height+d);
            yield return (p.X+p.Width+d,p.Y);
            yield return (p.X,p.Y+p.Height+d);
            yield return (p.X-shape.Width-d,p.Y);
            yield return (p.X,p.Y-shape.Height-d);
            // Sample only candidate anchors; collisions always use all contour vertices.
            foreach (var a in Anchors(geometry[p]))
            foreach (var b in Anchors(shape))
            {
                double x = p.X+a.X-b.X, y = p.Y+a.Y-b.Y;
                yield return (x+d,y+d); yield return (x-d,y+d);
                yield return (x+d,y-d); yield return (x-d,y-d);
            }
        }
        foreach (var x in xs) foreach (var y in ys) yield return (x,y);
    }
    private static IEnumerable<Point2D> Anchors(Shape shape)
    {
        var points = shape.Rings.SelectMany(r => r).ToList();
        int step = Math.Max(1, (int)Math.Ceiling(points.Count / 32.0));
        for (int i = 0; i < points.Count; i += step) yield return points[i];
    }
    private static Part CloneSingle(Part p) => new()
    {
        Id=p.Id, Name=p.Name, WidthMm=p.WidthMm, HeightMm=p.HeightMm,
        ThicknessMm=p.ThicknessMm, Quantity=1, MaterialKey=p.MaterialKey,
        PerimeterMm=p.PerimeterMm, PierceCount=p.PierceCount, ColorIndex=p.ColorIndex,
        FilePath=p.FilePath, Outlines=p.Outlines, Contours=p.Contours, Operations=p.Operations,
        OpenCutPaths=PartPathGeometry.CopyAll(p.OpenCutPaths), EngravingPaths=PartPathGeometry.CopyAll(p.EngravingPaths),
        UnitPrice=p.UnitPrice, TotalPrice=p.TotalPrice, CutTimeMin=p.CutTimeMin,
        CutTimeStatus=p.CutTimeStatus, WeightKg=p.WeightKg, OperationsPrice=p.OperationsPrice,
        SourceType=p.SourceType, SourceMeta=p.SourceMeta,
        Mirrorable=p.Mirrorable, TwinLineSetting=p.TwinLineAllowed,
        MicrotabsEnabled=p.MicrotabsEnabled, MicrotabCount=p.MicrotabCount,
        MicrotabSpacingMm=p.MicrotabSpacingMm, IncludeInterior=p.IncludeInterior,
        AllowedAngles=p.AllowedAngles, AllowPartsInHoles=p.AllowPartsInHoles
    };

}
