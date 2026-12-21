// 2.7.29 sõltumatu kontroll (kontroll/2729-twinline): vastasjuhtumid TwinLine'i detaili kaupa muudatusele. Eeldus: töö on vale.
// Kahe detaili vahe mõõdetakse SIIN omaenda ümberarvutusega (detaili kontuurid + X, Y, nurk, peegeldus → lehe kontuurid) ja omaenda
// lõik-lõigu kaugusega – mitte PartPlacement / NestGeometry / NestValidator abil – ning võrreldakse rangelt (1e-6) nõutud vahega.
// Ainult sünteetilised detailid. "--twinline-vastasjuhud" käivitab ainult selle osa; "--twinline-sweep [sekundit] [tööde arv]" on mõõtmine
// (kas TwinLine sees on kunagi halvem kui väljas).
using System.Globalization;
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Services;

static class TwinLineVastasjuhud
{
    private static int _passed, _failed;
    private static void Check(bool condition, string name)
    {
        if (condition) { _passed++; Console.WriteLine("PASS: " + name); }
        else { _failed++; Console.WriteLine("FAIL: " + name); }
    }

    public static async Task RunAsync(string psExe)
    {
        ShapeDetection();
        ShapeDetectionOnNoisyAndHugeInput();
        ShapeDetectionOfPerforatedPlate();
        ZeroGapEverywhere();
        IndependentTransformMatchesProduction();
        await IndependentMixedJob(psExe, step: 45, useHoles: true, mirror: true, scale: 1);
        await IndependentMixedJob(psExe, step: 90, useHoles: false, mirror: false, scale: 6);
        await IndependentMixedJob(psExe, step: 45, useHoles: false, mirror: true, scale: 5);
        await LoneTwinLinePartAndOffByUser(psExe);
        await StopKeepsEveryPart(psExe);
        await MixedJobKeepsReportingProgress(psExe);
        await TwinLineNeverNeedsMoreSheetsThanOff(psExe);
        await MixedThicknessGroups(psExe);
        Console.WriteLine($"TwinLine vastasjuhud: {_passed} checks passed, {_failed} failed.");
        if (_failed > 0) throw new Exception($"FAIL: {_failed} TwinLine vastasjuhud check(s) failed");
    }

    // ── Sünteetilised kujud ──────────────────────────────────────────────────────────────────────
    private static List<Point2D> Box(double x, double y, double w, double h) => TwinLineGeometry.Box(x, y, w, h);
    private static List<Point2D> Ellipse(double cx, double cy, double a, double b, int n = 90) => TwinLineGeometry.Ellipse(cx, cy, a, b, n);
    private static Part Make(string name, int qty, double thickness, params List<Point2D>[] rings) => TwinLineGeometry.Make(name, qty, thickness, rings);

    private static List<Point2D> Rotate(List<Point2D> ring, double deg, double cx = 0, double cy = 0)
    {
        double r = deg * Math.PI / 180, c = Math.Cos(r), s = Math.Sin(r);
        return ring.Select(p => new Point2D(cx + (p.X - cx) * c - (p.Y - cy) * s, cy + (p.X - cx) * s + (p.Y - cy) * c)).ToList();
    }

    private static List<Point2D> RoundedBox(double w, double h, double r, int seg = 8)
    {
        var ring = new List<Point2D>();
        void Arc(double cx, double cy, double from) { for (int i = 0; i <= seg; i++) { double t = (from + 90.0 * i / seg) * Math.PI / 180; ring.Add(new(cx + r * Math.Cos(t), cy + r * Math.Sin(t))); } }
        Arc(w - r, r, -90); Arc(w - r, h - r, 0); Arc(r, h - r, 90); Arc(r, r, 180);
        return ring;
    }

    private static List<Point2D> Jitter(List<Point2D> ring, double amplitude, int seed)
    {
        var rnd = new Random(seed);
        return ring.Select(p => new Point2D(p.X + (rnd.NextDouble() * 2 - 1) * amplitude, p.Y + (rnd.NextDouble() * 2 - 1) * amplitude)).ToList();
    }

    private static bool Rect(params List<Point2D>[] rings) => TwinLineRule.IsRectangular(rings.ToList());

    // 1) Ristküliku vaiketuvastus: pööratud, ümardatud nurgad, augud, peaaegu-ristkülik
    private static void ShapeDetection()
    {
        var box = Box(0, 0, 100, 50);
        Check(Rect(box) && Rect(box.AsEnumerable().Reverse().ToList()), "detection: a rectangle is a rectangle in both winding directions");
        Check(Rect(new List<Point2D> { new(50, 0), new(100, 0), new(100, 50), new(0, 50), new(0, 0) }), "detection: a ring that starts in the middle of an edge");
        Check(Rect(new List<Point2D>(box) { box[0] }), "detection: a ring that repeats its first point at the end (closed polyline)");
        foreach (double angle in new[] { 0.7, 15, 37.3, 45, 89.9, 133, 270.4 })
            Check(Rect(Rotate(box, angle, 20, 10)), $"detection: a rectangle turned by {angle}° is a rectangle (four right angles, any rotation)");
        Check(Rect(Box(0, 0, 0.8, 0.8)) && Rect(Box(0, 0, 11999, 3)), "detection: a tiny (0.8 mm) and a very long (12 m × 3 mm) rectangle");
        Check(Rect(Box(0, 0, 200, 100), Box(20, 20, 30, 30), Ellipse(150, 50, 25, 25)), "detection: a rectangle with a square and a round hole stays a rectangle");
        Check(Rect(Box(0, 0, 200, 100), Box(20, 20, 160, 60), Box(40, 35, 20, 20)), "detection: a frame with a separate island inside its hole (outer edge still one rectangle)");
        Check(!Rect(Box(0, 0, 200, 100), Box(250, 0, 40, 40)), "detection: a part that is two separate pieces is not a rectangle");
        Check(!Rect(RoundedBox(100, 50, 8)) && !Rect(RoundedBox(100, 50, 0.5, 3)), "detection: rounded corners (R8 and a tiny R0.5) are not a rectangle");
        Check(!Rect(new List<Point2D> { new(0.5, 0), new(100, 0), new(100, 50), new(0, 50), new(0, 0.5) }), "detection: a 0.5 mm chamfered corner is not a rectangle");
        Check(!Rect(new List<Point2D> { new(0, 0), new(100, 0), new(101, 50), new(0, 50) }), "detection: a trapezoid whose side leans 1 mm over 50 mm (1.1°) is not a rectangle");
        Check(Rect(new List<Point2D> { new(0, 0), new(100, 0), new(100.05, 50), new(0, 50) }), "detection: a side that leans 0.05 mm over 50 mm (0.06°) is still a rectangle (drawing noise)");
        Check(!Rect(new List<Point2D> { new(0, 0), new(100, 0), new(100, 50), new(60, 50), new(60, 30), new(40, 30), new(40, 50), new(0, 50) }), "detection: a rectangle with a notch is not a rectangle");
        Check(!Rect(new List<Point2D> { new(0, 0), new(100, 0), new(100, 50), new(50, 50.6), new(0, 50) }), "detection: a roof (one side bent 1.2°) is not a rectangle");
        Check(!Rect(new List<Point2D> { new(0, 0), new(100, 0), new(50, 70) }) && !Rect(Ellipse(0, 0, 30, 30)), "detection: a triangle and a disc are not rectangles");
        bool spurOk = true;
        try { Rect(new List<Point2D> { new(0, 0), new(100, 0), new(100, 50), new(100, 0), new(100, 50), new(0, 50) }); } catch (Exception) { spurOk = false; }
        Check(spurOk && !Rect(new List<Point2D> { new(0, 0), new(100, 0), new(100, 50), new(100, 0), new(100, 50), new(0, 50) }), "detection: a ring that doubles back on itself (a spur) does not crash and is not a rectangle");
        Check(Rect(new List<Point2D> { new(0, 0), new(50, 0), new(100, 0), new(100, 25), new(100, 50), new(50, 50), new(0, 50), new(0, 25) }), "detection: points on a straight edge are ignored");
    }

    // 1b) Müra, hiigelkoordinaadid, vigased andmed: ei tohi visata, ei tohi anda ristkülikut kus seda pole
    private static void ShapeDetectionOnNoisyAndHugeInput()
    {
        Check(Rect(Jitter(Box(0, 0, 100, 50), 0.001, 1)) && Rect(Jitter(Box(0, 0, 100, 50), 0.02, 2)), "noise: a rectangle drawn with 0.001 and 0.02 mm coordinate noise is still a rectangle");
        Check(Rect(Box(1_000_000, -1_000_000, 100, 50)) && Rect(Rotate(Box(1_000_000, 1_000_000, 100, 50), 33, 1_000_000, 1_000_000)), "huge coordinates (1e6 mm offset): a rectangle is still a rectangle");
        bool noThrow = true;
        try
        {
            TwinLineRule.IsRectangular(new List<List<Point2D>> { new() { new(double.NaN, 0), new(1, 0), new(1, 1), new(0, 1) } });
            TwinLineRule.IsRectangular(new List<List<Point2D>> { new() { new(0, 0), new(0, 0), new(0, 0), new(0, 0) } });
            TwinLineRule.IsRectangular(new List<List<Point2D>> { new() { new(0, 0), new(1, 0), new(2, 0) } });
            TwinLineRule.IsRectangular(new List<List<Point2D>> { new() { new(double.PositiveInfinity, 0), new(1, 0), new(1, 1), new(0, 1) } });
            TwinLineRule.IsRectangular(new List<List<Point2D>> { new(), new() { new(0, 0) } });
        }
        catch (Exception) { noThrow = false; }
        Check(noThrow, "damaged outlines (NaN, Infinity, all points equal, three collinear points, empty rings) never throw");
        Check(!Rect(new List<Point2D> { new(double.NaN, 0), new(1, 0), new(1, 1), new(0, 1) }) && !Rect(new List<Point2D> { new(0, 0), new(1, 0), new(2, 0) }), "damaged outlines are not rectangles");
        // Vahemälu: sama loend, muudetud sisu (rõngaste arv sama) – automaatne väärtus peab uuendatud kuju järgi uuenema, kui loend vahetatakse
        var part = Make("Vahemalu", 1, 3, Box(0, 0, 100, 50));
        Check(part.TwinLineAllowed, "cache: a rectangle is on");
        part.Outlines = new List<List<Point2D>> { RoundedBox(100, 50, 8) };
        Check(!part.TwinLineAllowed, "cache: a new outline list (rounded) changes the automatic value");
        part.TwinLineAllowed = true;
        part.Outlines = new List<List<Point2D>> { Ellipse(30, 30, 30, 30) };
        Check(!part.TwinLineAllowed && part.TwinLineSetting == true, "2.7.30: the user's choice (on) is kept but a disc outline is never a TwinLine part");
        part.Outlines = new List<List<Point2D>> { Box(0, 0, 80, 40) };
        Check(part.TwinLineAllowed, "2.7.30: back to a rectangle outline, the kept choice (on) applies again");
    }

    // 1c) Sõel: tuhandete aukudega ristkülik (perforeeritud plaat). Vaiketuvastus käib Kalkulatsiooni tabeli reale ilmumisel kasutajaliidese lõimes,
    // seega ei tohi see olla ruutsõltuv aukude arvust (varem: iga rõnga kohta kõigi teiste pindala ja sisalduvus uuesti).
    private static void ShapeDetectionOfPerforatedPlate()
    {
        foreach (var (columns, rows) in new[] { (40, 30), (80, 60) })
        {
            var rings = new List<List<Point2D>>();
            for (int i = 0; i < columns; i++)
                for (int j = 0; j < rows; j++)
                    rings.Add(Ellipse(10 + i * 10, 10 + j * 10, 2, 2, 16));
            rings.Add(Box(0, 0, columns * 10 + 10, rows * 10 + 10)); // the outer edge comes last, as a drawing may list it
            var watch = System.Diagnostics.Stopwatch.StartNew();
            bool rectangular = TwinLineRule.IsRectangular(rings);
            var first = watch.Elapsed;
            var part = new Part { Id = "sõel", Name = "Sõel", Quantity = 1, Outlines = rings, WidthMm = columns * 10 + 10, HeightMm = rows * 10 + 10 };
            watch.Restart();
            bool automatic = part.TwinLineAllowed; bool again = part.TwinLineAllowed;
            var cached = watch.Elapsed;
            Console.WriteLine($"MEASURE perforated plate with {columns * rows} holes: IsRectangular {first.TotalMilliseconds:0} ms, TwinLineAllowed (first + cached) {cached.TotalMilliseconds:0} ms");
            Check(rectangular && automatic && again, $"perforated plate with {columns * rows} holes is a rectangle");
            Check(first.TotalSeconds < 1.0, $"perforated plate with {columns * rows} holes: the shape rule takes {first.TotalMilliseconds:0} ms (< 1 s; it runs on the screen thread when the row appears)");
        }
    }

    // 2) 0 mm ilma TwinLine'ita
    private static void ZeroGapEverywhere()
    {
        foreach (double t in new[] { 0.5, 1, 3, 5, 5.01, 8, 10, 12, 15, 20, 25, 40, 100 })
            if (PartSpacingPolicy.IsAllowed(0, t) || PartSpacingPolicy.IsAllowed(1e-9, t) || PartSpacingPolicy.IsAllowed(-0.0, t) || PartSpacingPolicy.IsAllowed(PartSpacingPolicy.MinimumMm(t) - 0.001, t))
                Check(false, $"0 mm / a gap below the minimum is allowed at {t} mm thickness");
        Check(true, "0 mm, 1e-9 mm, -0 and (minimum − 0.001) are refused at every thickness 0.5–100 mm");
        Check(PartSpacingPolicy.AutomaticMm(3) >= PartSpacingPolicy.MinimumMm(3) && PartSpacingPolicy.AutomaticMm(25) >= PartSpacingPolicy.MinimumMm(25)
              && new[] { 0.5, 3, 5, 8, 10, 15, 20, 25, 60 }.All(t => PartSpacingPolicy.AutomaticMm(t) >= PartSpacingPolicy.MinimumMm(t)), "the automatic (blank) spacing is never below the minimum, so blank can never mean 0");
        // SVGnest aken: üks vahe kõigile paaridele, võetakse Seadete „väikseim vahe” väärtusest, mis lubab ka 0 – põhi on paksuse väikseim vahe
        Check(PartSpacingPolicy.OrdinaryFloorMm(0, 3) == 5 && PartSpacingPolicy.OrdinaryFloorMm(0, 8) == 7.5 && PartSpacingPolicy.OrdinaryFloorMm(0, 25) == 15
              && PartSpacingPolicy.OrdinaryFloorMm(12, 3) == 12 && PartSpacingPolicy.OrdinaryFloorMm(double.NaN, 3) == 5 && PartSpacingPolicy.OrdinaryFloorMm(-4, 10) == 7.5 && PartSpacingPolicy.OrdinaryFloorMm(0, 0) == 5,
            "SVGnest spacing floor: a settings value of 0 (or damaged / negative) never gives 0 mm – the minimum by thickness applies, a larger setting stays");
        // Kahe detaili vahe 0 ilma TwinLine'ita: valideerija
        var part = Make("A", 2, 3, Box(0, 0, 40, 40));
        PlacedPart At(double x) { var pp = new PlacedPart { Part = part, X = x, Y = 10 }; PartPlacement.Apply(pp, 0, false, false); pp.X = x; pp.Y = 10; return pp; }
        var touching = new NestSheet { Width = 200, Height = 100, PlacedParts = { At(10), At(50) } };
        Check(NestValidator.Validate(new[] { touching }, new NestRules(5, 5)).Any(), "validator: two rectangles touching (0 mm) are refused without TwinLine");
        var touchingTwin = new NestSheet { Width = 200, Height = 100, PlacedParts = { At(10), At(50.125) } };
        Check(NestValidator.Validate(new[] { touching }, new NestRules(5, 5, TwinLine: true)).Any(), "validator: touching (0 mm) parts are refused even with TwinLine (the beam is 0.125, not 0)");
        Check(!NestValidator.Validate(new[] { touchingTwin }, new NestRules(5, 5, TwinLine: true)).Any(), "validator: two rectangles 0.125 mm apart are accepted with TwinLine");
        Check(NestValidator.Validate(new[] { touchingTwin }, new NestRules(5, 5, TwinLine: false)).Any(), "validator: …and refused when the switch is off (the machine does not allow TwinLine)");
    }

    // ── Sõltumatu ümberarvutus ja kaugus ─────────────────────────────────────────────────────────
    /// <summary>Part outline → sheet rings, own implementation: shift to the minimum, mirror about the box, turn counter-clockwise, shift to the minimum, add X/Y.</summary>
    private static List<List<Point2D>> Rings(PlacedPart pp)
    {
        var rings = pp.Part.Outlines.Where(r => r.Count >= 3).Select(r => r.ToList()).ToList();
        if (rings.Count == 0) rings.Add(new() { new(0, 0), new(pp.Part.WidthMm, 0), new(pp.Part.WidthMm, pp.Part.HeightMm), new(0, pp.Part.HeightMm) });
        double minX = rings.SelectMany(r => r).Min(p => p.X), minY = rings.SelectMany(r => r).Min(p => p.Y);
        double w = rings.SelectMany(r => r).Max(p => p.X) - minX, h = rings.SelectMany(r => r).Max(p => p.Y) - minY;
        double a = pp.AngleDegrees * Math.PI / 180, c = Math.Cos(a), s = Math.Sin(a);
        var turned = rings.Select(r => r.Select(p =>
        {
            double x = p.X - minX, y = p.Y - minY;
            if (pp.MirrorX) x = w - x;
            if (pp.MirrorY) y = h - y;
            return new Point2D(x * c - y * s, x * s + y * c);
        }).ToList()).ToList();
        double tx = turned.SelectMany(r => r).Min(p => p.X), ty = turned.SelectMany(r => r).Min(p => p.Y);
        return turned.Select(r => r.Select(p => new Point2D(p.X - tx + pp.X, p.Y - ty + pp.Y)).ToList()).ToList();
    }

    private static double PointSegment(Point2D p, Point2D a, Point2D b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y, l2 = dx * dx + dy * dy;
        double t = l2 == 0 ? 0 : Math.Max(0, Math.Min(1, ((p.X - a.X) * dx + (p.Y - a.Y) * dy) / l2));
        return Math.Sqrt(Math.Pow(a.X + t * dx - p.X, 2) + Math.Pow(a.Y + t * dy - p.Y, 2));
    }

    private static bool Cross(Point2D a, Point2D b, Point2D c, Point2D d)
    {
        double o1 = (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X), o2 = (b.X - a.X) * (d.Y - a.Y) - (b.Y - a.Y) * (d.X - a.X);
        double o3 = (d.X - c.X) * (a.Y - c.Y) - (d.Y - c.Y) * (a.X - c.X), o4 = (d.X - c.X) * (b.Y - c.Y) - (d.Y - c.Y) * (b.X - c.X);
        return o1 * o2 < 0 && o3 * o4 < 0;
    }

    /// <summary>Closest distance between the boundaries (0 when they cross); the sine of the angle between the closest pair of edges (the most parallel of the equally close pairs) is returned in <paramref name="parallel"/> (0 = parallel edges, a shared cut is possible).</summary>
    private static double Boundary(List<List<Point2D>> ra, List<List<Point2D>> rb, double cap, out double parallel)
    {
        double least = cap; parallel = 1;
        foreach (var r1 in ra) foreach (var r2 in rb)
            for (int i = 0; i < r1.Count; i++)
            {
                var a = r1[i]; var b = r1[(i + 1) % r1.Count];
                for (int j = 0; j < r2.Count; j++)
                {
                    var c = r2[j]; var d = r2[(j + 1) % r2.Count];
                    double dist = Cross(a, b, c, d) ? 0 : Math.Min(Math.Min(PointSegment(a, c, d), PointSegment(b, c, d)), Math.Min(PointSegment(c, a, b), PointSegment(d, a, b)));
                    if (dist <= least + 1e-9)
                    {
                        double ux = b.X - a.X, uy = b.Y - a.Y, vx = d.X - c.X, vy = d.Y - c.Y;
                        double lu = Math.Sqrt(ux * ux + uy * uy), lv = Math.Sqrt(vx * vx + vy * vy);
                        double sine = lu < 1e-12 || lv < 1e-12 ? 1 : Math.Abs(ux * vy - uy * vx) / (lu * lv);
                        // ties (a corner touches the same distance as the edge beside it): the most parallel of the closest edge pairs counts
                        parallel = dist < least - 1e-9 ? sine : Math.Min(parallel, sine);
                        least = Math.Min(least, dist);
                    }
                }
            }
        return least;
    }

    /// <summary>True when the point lies in the solid material of the rings (even-odd rule: holes are empty).</summary>
    private static bool InSolid(List<List<Point2D>> rings, Point2D p)
    {
        bool inside = false;
        foreach (var ring in rings)
            for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
                if ((ring[i].Y > p.Y) != (ring[j].Y > p.Y) && p.X < (ring[j].X - ring[i].X) * (p.Y - ring[i].Y) / (ring[j].Y - ring[i].Y) + ring[i].X) inside = !inside;
        return inside;
    }

    private sealed record Measure(double TwinTwin, double TwinOther, double OtherOther, int Overlaps, int ThinCornerContacts, int ThinPairs);

    /// <summary>Every pair on every sheet. A part is a TwinLine part when its name starts with "TL-" (independent of the production rule).</summary>
    private static Measure MeasureAll(IEnumerable<NestSheet> sheets, double cap = 9)
    {
        double tt = cap, to = cap, oo = cap; int overlaps = 0, corner = 0, thin = 0;
        foreach (var sheet in sheets)
        {
            var rings = sheet.PlacedParts.Select(Rings).ToList();
            for (int i = 0; i < rings.Count; i++)
                for (int j = i + 1; j < rings.Count; j++)
                {
                    var a = sheet.PlacedParts[i]; var b = sheet.PlacedParts[j];
                    double d = Boundary(rings[i], rings[j], cap, out double sine);
                    if (d >= cap) continue;
                    bool ta = a.Part.Name.StartsWith("TL-"), tb = b.Part.Name.StartsWith("TL-");
                    if (ta && tb) { tt = Math.Min(tt, d); if (d < 1) { thin++; if (sine > 0.02) corner++; } }
                    else if (ta || tb) to = Math.Min(to, d);
                    else oo = Math.Min(oo, d);
                    // Kattuvus ilma kontuuride lõikumiseta: üks detail teise tahkes osas
                    if (rings[j].Any(r => InSolid(rings[i], r[0])) || rings[i].Any(r => InSolid(rings[j], r[0]))) overlaps++;
                }
        }
        return new Measure(tt, to, oo, overlaps, corner, thin);
    }

    // 3) Minu ümberarvutus = tootmise oma (ekspordid, joonistus ja valideerija kasutavad PartPlacement'i)
    private static void IndependentTransformMatchesProduction()
    {
        var parts = new[]
        {
            Make("L", 1, 3, new List<Point2D> { new(10, 5), new(70, 5), new(70, 20), new(25, 20), new(25, 55), new(10, 55) }),
            Make("Kaar", 1, 3, Rotate(Box(100, 200, 80, 30), 21, 100, 200), Ellipse(140, 215, 8, 5)),
        };
        int mismatches = 0; int cases = 0;
        foreach (var part in parts)
            foreach (double angle in new[] { 0, 45, 90, 135, 180, 225, 270, 315, 17.5 })
                foreach (var (mx, my) in new[] { (false, false), (true, false), (false, true), (true, true) })
                {
                    var pp = new PlacedPart { Part = part, X = 123.456, Y = 78.9 };
                    PartPlacement.Apply(pp, angle, mx, my);
                    pp.X = 123.456; pp.Y = 78.9;
                    var mine = Rings(pp); var theirs = PartPlacement.SheetRings(pp); cases++;
                    bool same = mine.Count == theirs.Count && mine.Zip(theirs, (m, t) => m.Count == t.Count && m.Zip(t, (p, q) => Math.Abs(p.X - q.X) < 1e-6 && Math.Abs(p.Y - q.Y) < 1e-6).All(x => x)).All(x => x);
                    if (!same) mismatches++;
                }
        Check(mismatches == 0, $"the independent part → sheet transform equals PartPlacement.SheetRings in all {cases} angle/mirror cases (so the exports show what the checks measured)");
    }

    // 4) Segatud töö päris lahendajaga, 45° / 90° sammuga, augud, peegeldus: iga paaritüüp mõõdetud sõltumatult
    private static Part[] MixedJob(int scale)
    {
        var lbracket = new List<Point2D> { new(0, 0), new(60, 0), new(60, 15), new(15, 15), new(15, 50), new(0, 50) };
        var trapezoid = new List<Point2D> { new(0, 0), new(100, 0), new(101, 50), new(0, 50) };
        // Kettad on eri raadiusega tüüpidena (kuni 8 koopiat tüübi kohta): 24 ühesugust Ø50 ketast (90 tippu) panevad lahendaja
        // kokku (pinuületäitumine, kood 0xC00000FD) ka TwinLine'ita – see ei ole selle kontrolli teema, seega ei kasutata seda.
        var parts = new List<Part>
        {
            Make("TL-Rect120x60", 14 * scale, 8, Box(0, 0, 120, 60)),
            Make("TL-Tilt100x40", 6 * scale, 8, Rotate(Box(500, 500, 100, 40), 20, 500, 500)),
            Make("TL-Frame150x100", 4 * scale, 8, Box(0, 0, 150, 100), Ellipse(75, 50, 30, 30)),
            Make("TL-RectHole", 4 * scale, 8, Box(0, 0, 110, 70), Box(30, 20, 20, 20)),
            Make("N-Trapezoid", 5 * scale, 8, trapezoid),
            Make("N-Rounded", 5 * scale, 8, RoundedBox(90, 60, 8)),
            Make("N-L", 6 * scale, 8, lbracket),
        };
        for (int i = 0; i < scale; i++)
        {
            parts.Add(Make($"N-Disc{i}", 8, 8, Ellipse(25 + 0.2 * i, 25 + 0.2 * i, 25 + 0.2 * i, 25 + 0.2 * i)));
            // 2.7.30 (Jüri 22.10): käsitsi sisse lülitatud ketas ei ole TwinLine'i detail (ainult kandilised)
            parts.Add(ForceTwin(Make($"N-DiscForced{i}", 4, 8, Ellipse(20 + 0.2 * i, 20 + 0.2 * i, 20 + 0.2 * i, 20 + 0.2 * i))));
        }
        return parts.ToArray();
    }

    private static string Tail(NestOutcome outcome) => outcome.SolverErrorTail.Length == 0 ? "" : "stderr: " + outcome.SolverErrorTail.Replace('\r', ' ').Replace('\n', ' ');

    private static Part ForceTwin(Part p) { p.TwinLineSetting = true; return p; }

    private static async Task IndependentMixedJob(string psExe, int step, bool useHoles, bool mirror, int scale)
    {
        string label = $"mixed job x{scale}, step {step}°, holes {(useHoles ? "on" : "off")}, mirror {(mirror ? "on" : "off")}";
        var parts = MixedJob(scale);
        // Tootmise reegel annab sama liigituse, mille nimi lubab: TL-* sees, N-* väljas (tuvastus päris detailidel)
        Check(parts.All(p => p.TwinLineAllowed == p.Name.StartsWith("TL-")), $"{label}: the production rule classifies every part as its name says (rectangle, tilted rectangle, frame and rectangle with hole on; trapezoid, rounded, disc, L off; 2.7.30: the disc switched on by hand stays off)");
        var rules = new NestRules(10, 10, UseHoles: useHoles, AllowMirror: mirror, TwinLine: true);
        var ps = new PackingSolverNestingService(exePath: psExe) { TimeLimitSeconds = _ => 20 };
        double budget = scale >= 4 ? 20 : 10;
        var outcome = await ps.NestAsync(new NestRequest(parts, new[] { (1000.0, 600.0, "1000x600") }, rules, step, budget, UseFullTime: true), null, CancellationToken.None, CancellationToken.None);
        int total = parts.Sum(p => p.Quantity), placed = outcome.Sheets.Sum(s => s.ProducedPartCount);
        var m = MeasureAll(outcome.Sheets, 12);
        Console.WriteLine($"MEASURE {label}: sheets {outcome.Sheets.Sum(s => Math.Max(1, s.RepeatCount))}, placed {placed}/{total}, TL-TL {m.TwinTwin:0.######}, TL-other {m.TwinOther:0.####}, other-other {m.OtherOther:0.####}, overlaps {m.Overlaps}, thin TL pairs {m.ThinPairs} (corner contacts {m.ThinCornerContacts}), end {outcome.EndReason} \"{outcome.EndReasonText}\" exit {outcome.SolverExitCode} {Tail(outcome)}");
        Check(placed == total && outcome.Removed.Count == 0 && outcome.Skipped.Count == 0, $"{label}: every part placed, nothing removed or skipped ({placed}/{total})");
        var produced = outcome.Sheets.SelectMany(s => s.PlacedParts.Select(p => (p.Part.Name, Count: Math.Max(1, s.RepeatCount)))).GroupBy(x => x.Name).ToDictionary(g => g.Key, g => g.Sum(x => x.Count));
        Check(parts.All(p => produced.GetValueOrDefault(p.Name) == p.Quantity), $"{label}: the quantity of every part type is exactly as asked");
        Check(m.Overlaps == 0, $"{label}: no part lies inside the material of another part (independent containment test)");
        Check(m.TwinTwin >= 0.125 - 1e-6, $"{label}: two TwinLine parts are never closer than the beam ({m.TwinTwin:0.######} mm, independent segment-to-segment)");
        if (scale >= 4) Check(m.TwinTwin < 1 && outcome.Sheets.Sum(s => Math.Max(1, s.RepeatCount)) >= 3, $"{label}: TwinLine is really used – two TwinLine parts sit at the beam ({m.TwinTwin:0.######} mm) on a job of several sheets");
        Check(m.TwinOther >= 10 - 1e-6, $"{label}: a TwinLine part and another part are never closer than the ordinary 10 mm ({m.TwinOther:0.####} mm)");
        Check(m.OtherOther >= 10 - 1e-6, $"{label}: two ordinary parts are never closer than 10 mm ({m.OtherOther:0.####} mm)");
        Check(outcome.Sheets.SelectMany(s => s.PlacedParts).All(p => !p.Part.Id.StartsWith("tlb:")), $"{label}: the result holds real parts only");
        Check(NestValidator.Validate(outcome.Sheets, rules).Count == 0, $"{label}: the production validator agrees with the independent measurement");
        // Sama töö TwinLine väljas: kõik paarid ≥ 10
        var off = await ps.NestAsync(new NestRequest(MixedJob(scale), new[] { (1000.0, 600.0, "1000x600") }, rules with { TwinLine = false }, step, budget, UseFullTime: true), null, CancellationToken.None, CancellationToken.None);
        var mo = MeasureAll(off.Sheets, 12);
        Check(Math.Min(mo.TwinTwin, Math.Min(mo.TwinOther, mo.OtherOther)) >= 10 - 1e-6 && off.Sheets.Sum(s => s.ProducedPartCount) == total,
            $"{label}: the same job with TwinLine off: every pair at 10 mm or more ({Math.Min(mo.TwinTwin, Math.Min(mo.TwinOther, mo.OtherOther)):0.####} mm), all placed");
    }

    // 5) Üksik TwinLine-detail ja kasutaja välja lülitatud detailid
    private static async Task LoneTwinLinePartAndOffByUser(string psExe)
    {
        var ps = new PackingSolverNestingService(exePath: psExe) { TimeLimitSeconds = _ => 5 };
        Task<NestOutcome> Nest(Part[] parts, NestRules rules) => ps.NestAsync(new NestRequest(parts, new[] { (800.0, 500.0, "800x500") }, rules, 90, 6, UseFullTime: true), null, CancellationToken.None, CancellationToken.None);
        // Üks ainus ristkülik teiste hulgas: puudub TwinLine-paar, kõik vahed tavalised
        var lone = new[] { Make("TL-Lone", 1, 3, Box(0, 0, 150, 90)), Make("N-Disc", 30, 3, Ellipse(20, 20, 20, 20)), Make("N-L", 10, 3, new List<Point2D> { new(0, 0), new(60, 0), new(60, 15), new(15, 15), new(15, 50), new(0, 50) }) };
        var on = new NestRules(5, 10, TwinLine: true);
        var r = await Nest(lone, on);
        var m = MeasureAll(r.Sheets);
        Check(r.Sheets.Sum(s => s.ProducedPartCount) == 41 && Math.Min(m.TwinOther, m.OtherOther) >= 5 - 1e-6 && m.Overlaps == 0, $"a single TwinLine part among ordinary parts (no TwinLine pair exists): every pair ≥ 5 mm ({Math.Min(m.TwinOther, m.OtherOther):0.####})");
        // Kaks TwinLine-detaili ja palju muid: TwinLine-paar võib olla kiirega, muud 5
        var two = new[] { Make("TL-A", 2, 3, Box(0, 0, 150, 90)), Make("N-Disc", 30, 3, Ellipse(20, 20, 20, 20)) };
        r = await Nest(two, on); m = MeasureAll(r.Sheets);
        Check(r.Sheets.Sum(s => s.ProducedPartCount) == 32 && m.TwinTwin >= 0.125 - 1e-6 && Math.Min(m.TwinOther, m.OtherOther) >= 5 - 1e-6 && m.Overlaps == 0, $"two TwinLine parts among 30 ordinary: TL-TL {m.TwinTwin:0.####}, TL-other {m.TwinOther:0.####}, other-other {m.OtherOther:0.####}");
        // Kasutaja lülitas ristkülikud välja: vahe 5 kõigile (nime järgi liigitus TL- peab siis ka välja minema)
        var userOff = new[] { Make("N-RectA", 6, 3, Box(0, 0, 120, 70)), Make("N-RectB", 6, 3, Box(0, 0, 80, 80)) };
        foreach (var p in userOff) p.TwinLineSetting = false;
        r = await Nest(userOff, on); m = MeasureAll(r.Sheets);
        Check(r.Sheets.Sum(s => s.ProducedPartCount) == 12 && m.OtherOther >= 5 - 1e-6, $"rectangles the user switched off, TwinLine on: all pairs ≥ 5 mm ({m.OtherOther:0.####})");
        // Kaks sama paksusega TwinLine-ristkülikut, kuid kõrvuti masinas, kus lüliti on välja (NestRules.TwinLine=false): kiirega ei tohi minna
        var offSwitch = new[] { Make("N-Rect", 8, 3, Box(0, 0, 100, 60)) };
        r = await Nest(offSwitch, new NestRules(5, 10, TwinLine: false)); m = MeasureAll(r.Sheets);
        Check(r.Sheets.Sum(s => s.ProducedPartCount) == 8 && m.OtherOther >= 5 - 1e-6, $"rectangles (TwinLine capable) with the switch off: all pairs ≥ 5 mm ({m.OtherOther:0.####})");
    }

    // 5b) „Peata ja jäta parim” (Stop) segatöös, kui paigutus on juba olemas: jaotus tehakse kahes otsingus (TwinLine-detailid ja muud);
    // peatamine hiljem kui mõlema otsingu esimene paigutus ei tohi jätta ühtegi detaili paigutamata (2.7.28-s oli üks otsing).
    private static async Task StopKeepsEveryPart(string psExe)
    {
        var ps = new PackingSolverNestingService(exePath: psExe) { TimeLimitSeconds = _ => 40 };
        foreach (bool twin in new[] { false, true })
        {
            var parts = MixedJob(3);
            int total = parts.Sum(p => p.Quantity);
            using var stop = new CancellationTokenSource();
            stop.CancelAfter(TimeSpan.FromSeconds(12));
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var outcome = await ps.NestAsync(new NestRequest(parts, new[] { (1000.0, 600.0, "1000x600") }, new NestRules(10, 10, TwinLine: twin), 90, 40, UseFullTime: true), null, stop.Token, CancellationToken.None);
            int placed = outcome.Sheets.Sum(s => s.ProducedPartCount);
            var m = MeasureAll(outcome.Sheets, 12);
            Console.WriteLine($"MEASURE stop after 12 s, TwinLine {(twin ? "on" : "off")}: ended after {watch.Elapsed.TotalSeconds:0.0} s, placed {placed}/{total}, removed {outcome.Removed.Count}, skipped {outcome.Skipped.Sum(k => k.Quantity)}, stopped {outcome.Stopped}, end {outcome.EndReason} \"{outcome.EndReasonText}\" exit {outcome.SolverExitCode} {Tail(outcome)}");
            Check(placed == total && outcome.Removed.Count == 0 && outcome.Skipped.Count == 0 && Math.Min(m.TwinTwin, Math.Min(m.TwinOther, m.OtherOther)) >= (twin ? 0.125 : 10) - 1e-6,
                $"Stop after 12 s of a 168-part job, TwinLine {(twin ? "on" : "off")}: every part is in the layout ({placed}/{total}) and all pair distances hold");
        }
    }

    // 5c) Vahetulemused: nestingu leht näitab jooksvalt paranevat paigutust (anytime); segatöös TwinLine'iga ei tohi see kaduda.
    // Töö on nii suur, et otsing kasutab kogu aja (20 s).
    private static async Task MixedJobKeepsReportingProgress(string psExe)
    {
        var ps = new PackingSolverNestingService(exePath: psExe) { TimeLimitSeconds = _ => 20 };
        var seen = new Dictionary<bool, (int Reports, double FirstShown, double End)>();
        foreach (bool twin in new[] { false, true })
        {
            var parts = MixedJob(12);
            int total = parts.Sum(p => p.Quantity);
            var reports = new List<(double Seconds, int Placed, bool Valid)>();
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var rules = new NestRules(10, 10, TwinLine: twin);
            var progress = new SyncProgress<NestProgress>(p =>
            {
                bool valid = p.Sheets.All(s => s.PlacedParts.Count == 0) || NestValidator.Validate(p.Sheets, rules).Count == 0;
                lock (reports) reports.Add((watch.Elapsed.TotalSeconds, p.PlacedCount, valid));
            });
            var outcome = await ps.NestAsync(new NestRequest(parts, new[] { (1000.0, 600.0, "1000x600") }, rules, 90, 20, UseFullTime: true), progress, CancellationToken.None, CancellationToken.None);
            double end = watch.Elapsed.TotalSeconds;
            int shown; double first; bool allValid;
            lock (reports) { shown = reports.Count(r => r.Placed > 0); first = reports.Where(r => r.Placed > 0).Select(r => r.Seconds).DefaultIfEmpty(end).Min(); allValid = reports.All(r => r.Valid); }
            seen[twin] = (shown, first, end);
            Console.WriteLine($"MEASURE progress, {total} parts, TwinLine {(twin ? "on" : "off")}: {shown} reports with placed parts, the first at {first:0.0} s of {end:0.0} s, placed at the end {outcome.Sheets.Sum(s => s.ProducedPartCount)}/{total}, end {outcome.EndReason} \"{outcome.EndReasonText}\" exit {outcome.SolverExitCode} {Tail(outcome)}");
            // A search that reports only at its end has one report, at the end. Under load (other programs on the machine) the first improvement of the
            // unchanged TwinLine-off search can come late (12.6 s of 18.2 s was measured), so the limit is 90 % of the run, not 60 %.
            Check(shown >= 2 && first < end * 0.9, $"TwinLine {(twin ? "on" : "off")}: the page gets layouts to show while the search runs ({shown} reports, the first at {first:0.0} s of {end:0.0} s)");
            Check(allValid, $"TwinLine {(twin ? "on" : "off")}: every layout reported on the way is valid under the pair rule");
        }
    }

    // 5d) TwinLine sees ei tohi töö halvemaks teha kui väljas: väheste suurte muude detailide ja paljude väikeste ristkülikutega töös ei saa jaotus kasutada
    // ruumi, mille suured detailid lehtedele jätavad; tavavahe kõigile on seetõttu teine kandidaat (lahendaja jaotus + tavavahe, parem võidab)
    private static async Task TwinLineNeverNeedsMoreSheetsThanOff(string psExe)
    {
        var ps = new PackingSolverNestingService(exePath: psExe) { TimeLimitSeconds = _ => 20 };
        var lshape = new List<Point2D> { new(0, 0), new(400, 0), new(400, 80), new(80, 80), new(80, 280), new(0, 280) };
        var jobs = new (string Name, Func<Part[]> Make)[]
        {
            ("large L-shapes + 500 small rectangles", () => new[] { Make("N-L", 24, 3, lshape), Make("TL-Small50x30", 500, 3, Box(0, 0, 50, 30)) }),
            ("rounded frames + 120 rectangles", () => new[] { Make("N-Frame", 10, 3, RoundedBox(480, 280, 20), Box(40, 40, 400, 200)), Make("TL-Mid100x60", 120, 3, Box(0, 0, 100, 60)) }),
        };
        foreach (var (name, make) in jobs)
        {
            var sheets = new[] { (1000.0, 600.0, "1000x600") };
            var on = await ps.NestAsync(new NestRequest(make(), sheets, new NestRules(5, 10, TwinLine: true), 90, 20, UseFullTime: true), null, CancellationToken.None, CancellationToken.None);
            var off = await ps.NestAsync(new NestRequest(make(), sheets, new NestRules(5, 10), 90, 20, UseFullTime: true), null, CancellationToken.None, CancellationToken.None);
            int total = make().Sum(p => p.Quantity);
            int sheetsOn = on.Sheets.Sum(s => Math.Max(1, s.RepeatCount)), sheetsOff = off.Sheets.Sum(s => Math.Max(1, s.RepeatCount));
            var m = MeasureAll(on.Sheets, 12);
            Console.WriteLine($"MEASURE never worse, {name}: sheets with TwinLine {sheetsOn} without {sheetsOff}, TL-TL {m.TwinTwin:0.####} TL-other {m.TwinOther:0.####} other-other {m.OtherOther:0.####}");
            Check(on.Sheets.Sum(s => s.ProducedPartCount) == total && off.Sheets.Sum(s => s.ProducedPartCount) == total && sheetsOn <= sheetsOff && Math.Min(m.TwinOther, m.OtherOther) >= 5 - 1e-6 && m.TwinTwin >= 0.125 - 1e-6,
                $"{name}: TwinLine on needs no more sheets than off ({sheetsOn} ≤ {sheetsOff}), all parts placed, pair distances hold");
        }
    }

    // 6) Mitu paksust/materjali ühes töös: iga rühm eraldi, TwinLine-reegel mõlemas
    private static async Task MixedThicknessGroups(string psExe)
    {
        var ps = new PackingSolverNestingService(exePath: psExe) { TimeLimitSeconds = _ => 5 };
        var thin = Make("TL-Thin", 8, 3, Box(0, 0, 100, 60));
        var thick = Make("TL-Thick", 8, 12, Box(0, 0, 100, 60));
        var thickOther = Make("N-ThickDisc", 6, 12, Ellipse(25, 25, 25, 25));
        var r = await ps.NestAsync(new NestRequest(new[] { thin, thick, thickOther }, new[] { (800.0, 500.0, "800x500") }, new NestRules(5, 10, TwinLine: true), 90, 8, UseFullTime: true), null, CancellationToken.None, CancellationToken.None);
        var m = MeasureAll(r.Sheets, 12);
        bool separate = r.Sheets.All(s => s.PlacedParts.Select(p => p.Part.ThicknessMm).Distinct().Count() == 1);
        Check(r.Sheets.Sum(s => s.ProducedPartCount) == 22 && separate && m.TwinTwin >= 0.125 - 1e-6 && m.TwinOther >= 5 - 1e-6 && m.OtherOther >= 5 - 1e-6 && m.Overlaps == 0,
            $"two thicknesses in one job: 22 parts placed, thicknesses never share a sheet, TL-TL {m.TwinTwin:0.####}, TL-other {m.TwinOther:0.####}, other-other {m.OtherOther:0.####}");
    }

    // ── Mõõtmine: TwinLine'i ja muude detailide segatöö, kus muud detailid jätavad lehtedele ruumi ──────────
    // Jaotus (TwinLine-detailid oma lehtedele) ei saa kasutada ruumi, mida suured muud detailid lehtedel jätavad; tavavahega kõigi detailide ühine
    // pakkimine saab. Töö, kus TwinLine väljas annab vähem lehti kui sees, on loodud siin.
    public static async Task DesignedJobsAsync(string psExe, double seconds, bool both = false)
    {
        if (both) PackingSolverNestingService.TwinLineVariants = new[] { TwinLineBlockOptions.Split, TwinLineBlockOptions.Plain };
        var ps = new PackingSolverNestingService(exePath: psExe) { TimeLimitSeconds = _ => seconds };
        double Cost(IReadOnlyList<NestSheet> sheets, double gap)
        {
            if (sheets.Count == 0) return 0;
            int n = sheets.Sum(s => Math.Max(1, s.RepeatCount));
            var sheet = sheets[SheetRemnant.TailIndex(sheets, gap)];
            return n - 1 + SheetRemnant.Of(sheet, gap).UsedLength / Math.Max(sheet.Width, sheet.Height);
        }
        var jobs = new List<(string Name, Func<Part[]> Make)>
        {
            ("big discs + many small rectangles", () => new[] { Make("N-Disc280", 18, 3, Ellipse(140, 140, 140, 140)), Make("TL-Small60x40", 375, 3, Box(0, 0, 60, 40)) }),
            ("big L-shapes + many small rectangles", () => new[] { Make("N-L", 24, 3, new List<Point2D> { new(0, 0), new(400, 0), new(400, 80), new(80, 80), new(80, 280), new(0, 280) }), Make("TL-Small50x30", 500, 3, Box(0, 0, 50, 30)) }),
            ("frames (not TwinLine) + rectangles", () => new[] { Make("N-Frame", 10, 3, RoundedBox(480, 280, 20), Box(40, 40, 400, 200)), Make("TL-Mid100x60", 120, 3, Box(0, 0, 100, 60)) }),
        };
        foreach (var (name, make) in jobs)
        {
            var sheets = new[] { (1000.0, 600.0, "1000x600") };
            var on = await ps.NestAsync(new NestRequest(make(), sheets, new NestRules(5, 10, TwinLine: true), 90, seconds, UseFullTime: true), null, CancellationToken.None, CancellationToken.None);
            var off = await ps.NestAsync(new NestRequest(make(), sheets, new NestRules(5, 10), 90, seconds, UseFullTime: true), null, CancellationToken.None, CancellationToken.None);
            int total = make().Sum(p => p.Quantity);
            double cOn = Cost(on.Sheets, 5), cOff = Cost(off.Sheets, 5);
            var m = MeasureAll(on.Sheets, 12);
            Console.WriteLine($"DESIGNED {name}: parts {total}, sheets with TwinLine {cOn:0.###} ({on.Sheets.Sum(s => Math.Max(1, s.RepeatCount))} sheets, placed {on.Sheets.Sum(s => s.ProducedPartCount)}), without {cOff:0.###} ({off.Sheets.Sum(s => Math.Max(1, s.RepeatCount))} sheets, placed {off.Sheets.Sum(s => s.ProducedPartCount)}) → {(cOn <= cOff + 1e-9 ? "TwinLine not worse" : "TWINLINE WORSE")}; TL-TL {m.TwinTwin:0.####} TL-other {m.TwinOther:0.####} other-other {m.OtherOther:0.####}");
        }
    }

    /// <summary>Which part types make the solver crash (exit 0xC00000FD) in the mixed job: each type alone and every type left out, TwinLine off.</summary>
    public static async Task BisectAsync(string psExe, int scale)
    {
        var ps = new PackingSolverNestingService(exePath: psExe) { TimeLimitSeconds = _ => 8 };
        async Task<string> Run(Part[] parts)
        {
            var o = await ps.NestAsync(new NestRequest(parts, new[] { (1000.0, 600.0, "1000x600") }, new NestRules(10, 10), 90, 8, UseFullTime: true), null, CancellationToken.None, CancellationToken.None);
            return $"placed {o.Sheets.Sum(s => s.ProducedPartCount)}/{parts.Sum(p => p.Quantity)} end {o.EndReason} exit {o.SolverExitCode}";
        }
        var all = MixedJob(scale);
        Console.WriteLine($"BISECT all: {await Run(all)}");
        foreach (var part in all) Console.WriteLine($"BISECT only {part.Name}: {await Run(new[] { MixedJob(scale).First(p => p.Name == part.Name) })}");
        foreach (var part in all) Console.WriteLine($"BISECT without {part.Name}: {await Run(MixedJob(scale).Where(p => p.Name != part.Name).ToArray())}");
    }

    // ── Mõõtmine: kas TwinLine sees on kunagi halvem kui väljas ──────────────────────────────────
    /// <summary>Random mixed jobs with TwinLine on and off (same parts, same time): sheets used, the last sheet counted by its length (smaller is better).</summary>
    public static async Task SweepAsync(string psExe, double seconds, int jobs, bool both = false)
    {
        if (both) PackingSolverNestingService.TwinLineVariants = new[] { TwinLineBlockOptions.Split, TwinLineBlockOptions.Plain };
        var ps = new PackingSolverNestingService(exePath: psExe) { TimeLimitSeconds = _ => seconds };
        var lbracket = new List<Point2D> { new(0, 0), new(60, 0), new(60, 15), new(15, 15), new(15, 50), new(0, 50) };
        int worse = 0;
        double sumOn = 0, sumOff = 0;
        for (int seed = 1; seed <= jobs; seed++)
        {
            var rnd = new Random(seed);
            Part[] Job()
            {
                var local = new Random(seed);
                var list = new List<Part>();
                int rects = local.Next(1, 4), others = local.Next(1, 3);
                for (int i = 0; i < rects; i++) list.Add(Make("TL-R" + i, local.Next(2, 40), 3, Box(0, 0, local.Next(40, 220), local.Next(30, 140))));
                for (int i = 0; i < others; i++) list.Add(local.Next(2) == 0 ? Make("N-D" + i, local.Next(2, 30), 3, Ellipse(25, 25, 25, 25)) : Make("N-L" + i, local.Next(2, 30), 3, lbracket));
                return list.ToArray();
            }
            double Cost(IReadOnlyList<NestSheet> sheets, double gap)
            {
                int n = sheets.Sum(s => Math.Max(1, s.RepeatCount));
                if (sheets.Count == 0) return 0;
                int tail = SheetRemnant.TailIndex(sheets, gap);
                var sheet = sheets[tail];
                double length = Math.Max(sheet.Width, sheet.Height);
                return n - 1 + SheetRemnant.Of(sheet, gap).UsedLength / length;
            }
            var sheetsList = new[] { (1000.0, 600.0, "1000x600") };
            var onRules = new NestRules(5, 10, TwinLine: true);
            var on = await ps.NestAsync(new NestRequest(Job(), sheetsList, onRules, 90, seconds, UseFullTime: true), null, CancellationToken.None, CancellationToken.None);
            var off = await ps.NestAsync(new NestRequest(Job(), sheetsList, new NestRules(5, 10), 90, seconds, UseFullTime: true), null, CancellationToken.None, CancellationToken.None);
            int total = Job().Sum(p => p.Quantity);
            double cOn = Cost(on.Sheets, 5), cOff = Cost(off.Sheets, 5);
            var m = MeasureAll(on.Sheets, 12);
            bool ok = on.Sheets.Sum(s => s.ProducedPartCount) == total && m.TwinTwin >= 0.125 - 1e-6 && Math.Min(m.TwinOther, m.OtherOther) >= 5 - 1e-6 && m.Overlaps == 0;
            if (cOn > cOff + 1e-9) worse++;
            sumOn += cOn; sumOff += cOff;
            Console.WriteLine($"SWEEP seed {seed}: parts {total}, sheets on {cOn:0.###} off {cOff:0.###} ({(cOn <= cOff + 1e-9 ? "ok" : "WORSE")}), valid {(ok ? "yes" : "NO")} TL-TL {m.TwinTwin:0.####} TL-other {m.TwinOther:0.####} other-other {m.OtherOther:0.####}");
            Check(ok, $"sweep seed {seed}: every part placed, all pair distances hold");
        }
        Console.WriteLine($"SWEEP summary: jobs {jobs}, TwinLine worse than off in {worse}, total cost on {sumOn:0.###} off {sumOff:0.###}");
        Console.WriteLine($"TwinLine sweep: {_passed} checks passed, {_failed} failed.");
        if (_failed > 0) throw new Exception($"FAIL: {_failed} sweep check(s) failed");
    }
}
