// Jüri 02.11: „Esimene nesting peaks tulema juba 5–10 sekundiga … kui nesting tehtud, saaks parempoolsest menüüst valida „Täpsem nesting”.”
// Kiire nesting (NestRequest.Quick): nurgad 0°/180° (90°/270° ainult, kui detail nii ei mahu), jämedam kontuur mootorile, ühe tüübi paljud eksemplarid
// ühe lehe mustrina korratult, aja lõpus ridadesse; kõva lõpp umbes 10 s. „Täpsem nesting” = senine täis otsing. Võltslahendajaga (StubSolver.cs).
using System.Diagnostics;
using System.Globalization;
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Services;

static class QuickNest
{
    private static void Check(bool condition, string name) => SolverRobustness.Check(condition, name);

    private static Part Make(string id, int quantity, params List<Point2D>[] rings)
    {
        var all = rings.SelectMany(r => r).ToList();
        return new Part { Id = id, Name = id, Quantity = quantity, MaterialKey = "S355", ThicknessMm = 10, Outlines = rings.ToList(),
            WidthMm = all.Max(p => p.X) - all.Min(p => p.X), HeightMm = all.Max(p => p.Y) - all.Min(p => p.Y) };
    }

    private static List<Point2D> Box(double w, double h) => new() { new(0, 0), new(w, 0), new(w, h), new(0, h) };

    /// <summary>A value "key=value" from a log or capture line.</summary>
    private static string Grab(string line, string key)
        => line.Split(' ').FirstOrDefault(t => t.StartsWith(key + "=", StringComparison.Ordinal)) is { } t ? t[(key.Length + 1)..] : string.Empty;

    public static async Task RunAsync(string self, string dir)
    {
        var sheet = new[] { (6000.0, 2500.0, "6000×2500 mm") };
        var rules = new NestRules(10, 10, true, true);
        string capture = Path.Combine(dir, "quick-capture.txt");

        async Task<(NestOutcome Outcome, double Seconds, List<string> Diag, List<string> Runs)> Nest(string mode, IReadOnlyList<Part> parts, bool quick,
            double budget = 300, double stopAfter = 0, (double, double, string)[]? sheets = null, Action<PackingSolverNestingService>? setup = null,
            NestRules? withRules = null)
        {
            Environment.SetEnvironmentVariable(StubSolver.ModeVar, mode);
            Environment.SetEnvironmentVariable(StubSolver.CaptureVar, capture);
            if (File.Exists(capture)) File.Delete(capture);
            var service = new PackingSolverNestingService(exePath: self);
            setup?.Invoke(service);
            var diag = new List<string>();
            var clock = Stopwatch.StartNew();
            using var stop = new CancellationTokenSource();
            if (stopAfter > 0) stop.CancelAfter(TimeSpan.FromSeconds(stopAfter));
            var outcome = await service.NestAsync(new NestRequest(parts, sheets ?? sheet, withRules ?? rules, 90, budget)
                { Quick = quick, Diagnostics = l => { lock (diag) diag.Add(FormattableString.Invariant($"[{clock.Elapsed.TotalSeconds:0.00}] {l}")); } },
                null, stop.Token, CancellationToken.None);
            double seconds = clock.Elapsed.TotalSeconds;
            var runs = File.Exists(capture) ? File.ReadAllLines(capture).Where(l => l.Contains("objective=")).ToList() : new();
            return (outcome, seconds, diag, runs);
        }

        // ── Angles: 0°/180° only; 90°/270° when the part fits only turned; never wider than allowed ──
        var all4 = new[] { 0, 90, 180, 270 };
        Check(PackingSolverNestingService.QuickAngles(all4, _ => true).SequenceEqual(new[] { 0, 180 })
              && PackingSolverNestingService.QuickAngles(all4, a => a % 180 != 0).SequenceEqual(new[] { 90, 270 })
              && PackingSolverNestingService.QuickAngles(new[] { 90, 270 }, _ => true).SequenceEqual(new[] { 90, 270 })
              && PackingSolverNestingService.QuickAngles(new[] { 0 }, _ => true).SequenceEqual(new[] { 0 })
              && PackingSolverNestingService.QuickAngles(new[] { 45, 135 }, _ => true).SequenceEqual(new[] { 45, 135 }),
            "quick angles: 0°/180°; 90°/270° only when 0°/180° do not fit or are not allowed; otherwise the allowed angles as they are (never wider)");

        // ── Tolerance ──
        var tuning = new PackingSolverNestingService(exePath: self);
        Check(tuning.QuickTolerance(10) == 0.5 && tuning.QuickTolerance(4) == 0.2 && tuning.QuickTolerance(1) == 0.1 && tuning.QuickTolerance(0.125) == 0,
            "quick outline tolerance: 5 % of the spacing, 0.1…0.5 mm, none below 1 mm");

        // ── Patterns without the solver ──
        var gear = GearOutline.Gear(dir, 143);
        var gearItem = new PackingSolverNestingService.ItemType(gear, PartPlacement.Shape(gear, 0, false, false, true, true).Rings.Select(r => r.ToList()).ToList(), new[] { 0, 180 }, false);
        var clockPattern = Stopwatch.StartNew();
        var gearSheet = PackingSolverNestingService.PatternSheet(gearItem, sheet[0], rules, 143, 0.5, CancellationToken.None, out string gearKind);
        double patternSeconds = clockPattern.Elapsed.TotalSeconds;
        Check(gearSheet != null && gearSheet.PlacedParts.Count >= 65 && NestValidator.Validate(new[] { gearSheet }, rules).Count == 0
              && gearSheet.PlacedParts.All(p => p.AngleDegrees is 0 or 180),
            $"gear pattern on 6000×2500: {gearSheet?.PlacedParts.Count} per sheet ({gearKind}), valid, 0°/180° only, {patternSeconds:0.00} s");
        // Jüri 03.11: TruTops (Free geometry, High, laying Y) 90 hammasratast lehel, Calculaator 86 (mootori knapsack; muster 84). Topeltvõre: 0°/180°
        // naabrite hambad mõlemas suunas vahedes – vähemalt 90, päris kontuuride vahe mõõdetud ≥ 10 mm, alla 1,5 s.
        Check(gearSheet != null && gearSheet.PlacedParts.Count >= 90 && gearKind.StartsWith("double lattice 0°/180°") && patternSeconds < 1.5,
            $"Jüri 03.11: gear pattern on 6000×2500 ≥ 90 per sheet like TruTops ({gearSheet?.PlacedParts.Count}, {gearKind}, {patternSeconds:0.00} s; before: 84, staggered rows)");
        double MinDistance(NestSheet s)
        {
            var outer = s.PlacedParts.Select(pp => PartPlacement.SheetRings(pp).OrderByDescending(r => Math.Abs(NestGeometry.Area(r))).First()).ToList();
            double least = double.MaxValue;
            for (int i = 0; i < outer.Count; i++)
                for (int j = 0; j < i; j++)
                {
                    var a = s.PlacedParts[i]; var b = s.PlacedParts[j];
                    if (a.X > b.X + b.Width + 20 || b.X > a.X + a.Width + 20 || a.Y > b.Y + b.Height + 20 || b.Y > a.Y + a.Height + 20) continue;
                    least = Math.Min(least, GearOutline.Distance(outer[i], outer[j]));
                }
            return least;
        }
        double gearGap = gearSheet == null ? 0 : MinDistance(gearSheet);
        double gearEdge = gearSheet == null ? 0 : gearSheet.PlacedParts.SelectMany(pp => PartPlacement.SheetRings(pp)).SelectMany(r => r)
            .Min(p => Math.Min(Math.Min(p.X, p.Y), Math.Min(6000 - p.X, 2500 - p.Y)));
        Check(gearSheet != null && gearGap >= 10 && gearEdge >= 10 && NestValidator.Validate(new[] { gearSheet }, rules).Count == 0,
            FormattableString.Invariant($"…valid with the real outlines: least distance between neighbours {gearGap:0.000} mm ≥ 10, to the sheet edge {gearEdge:0.000} mm ≥ 10"));
        // TruTopsi seaded: ladumise suund Y, kõik neli täisnurka lubatud (nagu rakendus kiirel nestingul mustrile annab).
        var trutops = rules with { LayingDirection = NestLayingDirection.Y };
        var gear4 = gearItem with { PatternAngles = new[] { 0, 90, 180, 270 } };
        NestLayingScope.Direction = NestLayingDirection.Y;
        var gearY = PackingSolverNestingService.PatternSheet(gear4, sheet[0], trutops, 150, 0.5, CancellationToken.None, out string gearYKind);
        var small15 = (3000.0, 1500.0, "3000×1500 mm");
        var gearSmall = PackingSolverNestingService.PatternSheet(gear4, small15, trutops, 150, 0.5, CancellationToken.None, out string gearSmallKind);
        NestLayingScope.Direction = NestLayingDirection.Auto;
        Check(gearY?.PlacedParts.Count >= 90 && gearSmall?.PlacedParts.Count >= 24 && NestValidator.Validate(new[] { gearY!, gearSmall! }, trutops).Count == 0
              && MinDistance(gearSmall!) >= 10,
            $"gear, laying Y, 0/90/180/270°: {gearY?.PlacedParts.Count} on 6000×2500 ({gearYKind}), {gearSmall?.PlacedParts.Count} on 3000×1500 ({gearSmallKind}), valid");
        // Muud kujud: topeltvõre ei tee ühtki mustrit halvemaks (valitakse kõige rohkem detaile andev kandidaat).
        var shapes = new[]
        {
            Make("ristkülik", 1000, Box(400, 300)),
            Make("L", 1000, new List<Point2D> { new(0, 0), new(500, 0), new(500, 100), new(100, 100), new(100, 400), new(0, 400) }),
            Make("ketas", 1000, Enumerable.Range(0, 72).Select(i => new Point2D(150 + 150 * Math.Cos(i * Math.PI / 36), 150 + 150 * Math.Sin(i * Math.PI / 36))).ToList()),
            Make("kolmnurk", 1000, new List<Point2D> { new(0, 0), new(400, 0), new(0, 300) }),
            Make("riba", 1000, Box(1500, 100)),
            Make("T", 1000, new List<Point2D> { new(0, 0), new(300, 0), new(300, 60), new(180, 60), new(180, 300), new(120, 300), new(120, 60), new(0, 60) }),
        };
        var compared = new List<string>();
        bool notWorse = true;
        foreach (var o in new[] { sheet[0], small15 })
            foreach (var shape in shapes)
            {
                var shapeItem = new PackingSolverNestingService.ItemType(shape, shape.Outlines, new[] { 0, 180 }, false) { PatternAngles = new[] { 0, 90, 180, 270 } };
                PackingSolverNestingService.DoubleLatticeEnabled = false;
                var before = PackingSolverNestingService.PatternSheet(shapeItem, o, rules, 100000, 0.5, CancellationToken.None, out _);
                PackingSolverNestingService.DoubleLatticeEnabled = true;
                var after = PackingSolverNestingService.PatternSheet(shapeItem, o, rules, 100000, 0.5, CancellationToken.None, out string afterKind);
                notWorse &= after != null && before != null && after.PlacedParts.Count >= before.PlacedParts.Count && NestValidator.Validate(new[] { after }, rules).Count == 0;
                compared.Add($"{shape.Id} {o.Item1:0}: {before?.PlacedParts.Count}→{after?.PlacedParts.Count}");
            }
        Check(notWorse, $"other shapes not worse with the double lattice, valid ({string.Join(", ", compared)})");
        var tri = Make("kolmnurk", 200, new List<Point2D> { new(0, 0), new(400, 0), new(0, 300) });
        var triItem = new PackingSolverNestingService.ItemType(tri, tri.Outlines, new[] { 0, 180 }, false);
        var triSheet = PackingSolverNestingService.PatternSheet(triItem, sheet[0], rules, 1000, 0.5, CancellationToken.None, out string triKind);
        int triGrid = (int)Math.Floor((5980 + 10) / 410.0) * (int)Math.Floor((2480 + 10) / 310.0);
        Check(triSheet != null && triKind.StartsWith("pairs") && triSheet.PlacedParts.Count >= (int)(1.6 * triGrid) && NestValidator.Validate(new[] { triSheet }, rules).Count == 0,
            $"triangles: 0°/180° pairs ({triSheet?.PlacedParts.Count} per sheet, {triKind}) instead of the box grid ({triGrid}), valid");

        // ── Quick: one type, many copies – the one-type route, within the cap even when the solver never answers ──
        var (q1, t1, d1, r1) = await Nest("silent", new[] { gear }, quick: true);
        Console.WriteLine("  quick gear ×143, solver silent – time split:");
        foreach (var l in d1.Where(l => l.Contains("quick:") || l.Contains(" end: ") || l.Contains("nest start") || l.Contains("row fallback"))) Console.WriteLine("    " + l[..Math.Min(l.Length, 230)]);
        Check(t1 < 10.8 && q1.Sheets.Sum(s => s.ProducedPartCount) == 143 && NestValidator.Validate(q1.Sheets, rules).Count == 0,
            $"quick, 143 gears, a solver that never answers: 143/143 within the cap ({t1:0.0} s, {q1.Sheets.Sum(s => Math.Max(1, s.RepeatCount))} sheets)");
        Check(d1.Any(l => l.Contains("quick: one-type sheets first")) && d1.Any(l => l.Contains("quick: pattern")) && d1.Any(l => l.Contains("mode=quick"))
              && q1.Sheets.Sum(s => Math.Max(1, s.RepeatCount)) <= 2,
            $"…by the one-type route: the pattern sheet (repeated when it can be) and the rest on one more pattern sheet – 2 sheets, the row grid needed 3 ({string.Join(", ", q1.Sheets.Select(s => $"{s.PlacedParts.Count}×{Math.Max(1, s.RepeatCount)}"))})");
        Check(r1.Count > 0 && r1.All(l => Grab(l, "rotations") == "2") && r1.Any(l => Grab(l, "spacing") == "11.04"),
            $"quick solver runs: 2 rotations (0°/180°) and outlines simplified by 0.5 mm, spacing 11.04 ({string.Join(" | ", r1.Select(l => $"{Grab(l, "objective")} rot={Grab(l, "rotations")} spacing={Grab(l, "spacing")} t={Grab(l, "t")}"))})");

        // A solver that answers at once: the same route, far quicker.
        var (q2, t2, d2, _) = await Nest("quick:pack=1", new[] { gear }, quick: true);
        Console.WriteLine("  quick gear ×143, solver answers at once – time split:");
        foreach (var l in d2.Where(l => l.Contains("quick:") || l.Contains(" end: "))) Console.WriteLine("    " + l[..Math.Min(l.Length, 230)]);
        Check(t2 < 6 && q2.Sheets.Sum(s => s.ProducedPartCount) == 143 && NestValidator.Validate(q2.Sheets, rules).Count == 0 && q2.RescuedFrom == NestEndReason.None,
            $"quick, 143 gears, a solver that answers: 143/143 in {t2:0.0} s ({q2.Sheets.Sum(s => Math.Max(1, s.RepeatCount))} sheets), no fallback needed");

        // Jüri 03.11: 150 hammasratast, ladumise suund Y (TruTops: 90 esimesel lehel, kulu 1,61 lehte = 2 lehte). Kiire: muster 90 + sama mustri 60.
        var gear150 = GearOutline.Gear(dir, 150);
        var (g1, tg1, dg1, _) = await Nest("silent", new[] { gear150 }, quick: true, withRules: trutops);
        var g1Most = g1.Sheets.Max(x => x.PlacedParts.Count);
        Check(g1.Sheets.Sum(x => x.ProducedPartCount) == 150 && g1.Sheets.Sum(x => Math.Max(1, x.RepeatCount)) == 2 && g1Most >= 90 && tg1 < 10.8
              && NestValidator.Validate(g1.Sheets, trutops).Count == 0 && dg1.Any(l => l.Contains("double lattice")),
            $"quick, 150 gears, laying Y, a silent solver: 2 sheets ({string.Join(" + ", g1.Sheets.Select(x => x.PlacedParts.Count))}), valid, {tg1:0.0} s");
        // Alguse nurk üleval paremal: mustri lehed nihutatakse tervikuna nurka (vahed ja servavaru samad), mitte detailhaaval.
        var topRight = rules with { StartCorner = NestStartCorner.TopRight };
        var (g4, tg4, dg4, _) = await Nest("silent", new[] { gear150 }, quick: true, withRules: topRight);
        var g4Part = g4.Sheets.OrderBy(x => x.PlacedParts.Count).First();
        Check(g4.Sheets.Sum(x => x.ProducedPartCount) == 150 && NestValidator.Validate(g4.Sheets, topRight).Count == 0 && g4.Sheets.All(x => x.StartCorner == NestStartCorner.TopRight)
              && g4Part.PlacedParts.Max(p => p.X + p.Width) > 6000 - 11 && g4Part.PlacedParts.Max(p => p.Y + p.Height) > 2500 - 11 && dg4.Any(l => l.Contains("pattern layouts moved as a block")),
            $"start corner top right: the pattern sheets moved to the corner as a block, valid ({string.Join(" + ", g4.Sheets.Select(x => x.PlacedParts.Count))}, {tg4:0.0} s)");
        // Täpsem nesting: mootori paigutus (pack=1: kastid kõrvuti, vähem lehel) ei asenda mustrit; ilma mustri algseisuta tuleks rohkem lehti.
        var (g2, tg2, dg2, _) = await Nest("quick:pack=1", new[] { gear150 }, quick: false, budget: 20, withRules: trutops);
        var (g3, _, _, _) = await Nest("quick:pack=1", new[] { gear150 }, quick: false, budget: 20, withRules: trutops, setup: x => x.PatternIncumbent = false);
        Check(g2.Sheets.Sum(x => x.ProducedPartCount) == 150 && g2.Sheets.Max(x => x.PlacedParts.Count) >= 90 && g2.Sheets.Sum(x => Math.Max(1, x.RepeatCount)) == 2
              && NestValidator.Validate(g2.Sheets, trutops).Count == 0 && dg2.Any(l => l.Contains("pattern first: 2 sheets")) && dg2.Any(l => l.Contains("pattern first: kept"))
              && g3.Sheets.Max(x => x.PlacedParts.Count) < 90,
            $"Täpsem nesting, 150 gears: the pattern stays when the solver's layout is not better ({string.Join(" + ", g2.Sheets.Select(x => $"{x.PlacedParts.Count}×{Math.Max(1, x.RepeatCount)}"))}, {tg2:0.0} s; "
            + $"the solver alone: {string.Join(" + ", g3.Sheets.Select(x => $"{x.PlacedParts.Count}×{Math.Max(1, x.RepeatCount)}"))})");

        // A part that only fits turned: 90°/270°.
        var tall = Make("püst", 6, Box(300, 3000));
        var (q3, _, _, r3) = await Nest("quick:pack=1", new[] { tall }, quick: true);
        Check(q3.Sheets.Sum(s => s.ProducedPartCount) == 6 && q3.Sheets.SelectMany(s => s.PlacedParts).All(p => p.AngleDegrees is 90 or 270)
              && r3.Count > 0 && r3.All(l => Grab(l, "rotations") is "1" or "2"),
            $"a part that fits only turned (300 × 3000 on 6000 × 2500): placed at 90°/270° ({string.Join(",", q3.Sheets.SelectMany(s => s.PlacedParts).Select(p => p.AngleDegrees).Distinct())}°)");

        // Mixed parts and a hanging solver: the row fallback at the cap.
        var mixed = new[] { Make("A", 30, Box(400, 300)), Make("B", 30, new List<Point2D> { new(0, 0), new(500, 0), new(500, 100), new(100, 100), new(100, 400), new(0, 400) }),
            Make("C", 30, new List<Point2D> { new(0, 0), new(350, 0), new(0, 250) }) };
        var (q4, t4, d4, _) = await Nest("hang:max=60", mixed, quick: true);
        Check(t4 < 10.8 && q4.Sheets.Sum(s => s.ProducedPartCount) == 90 && NestValidator.Validate(q4.Sheets, rules).Count == 0 && d4.Any(l => l.Contains("row fallback:"))
              && q4.RescuedFrom == NestEndReason.TimeLimit,
            $"quick, three types, a hanging solver: the row fallback before the cap ({t4:0.0} s, 90/90)");
        var (q5, t5, d5, _) = await Nest("hang:max=60", mixed, quick: true, stopAfter: 2);
        Check(t5 < 3.5 && q5.Sheets.Count == 0 && !d5.Any(l => l.Contains("row fallback:")), $"quick: Stop ends at once, no fallback ({t5:0.0} s)");

        // ── Täpsem nesting: the full rules (all four angles, the finer outline), not the quick route ──
        var (f1, tf, df, rf) = await Nest("quick:pack=1", new[] { gear }, quick: false, budget: 20);
        Check(rf.Count > 0 && Grab(rf[0], "rotations") == "4" && Grab(rf[0], "spacing") == "10.54" && df.Any(l => l.Contains("mode=full")) && !df.Any(l => l.Contains("quick:"))
              && f1.Sheets.Sum(s => s.ProducedPartCount) == 143,
            $"Täpsem nesting: 4 rotations, spacing 10.54 (tolerance 0.25), no quick route ({tf:0.0} s, {Grab(rf[0], "objective")})");
        // The page keeps the quick layout unless the precise one is at least as good (LayoutRebuild.CanReplace).
        var worse = PackingSolverNestingService.RowFallback(new[] { gearItem }, sheet, rules with { Gap = 200 }, CancellationToken.None);
        Check(worse.Count > q2.Sheets.Sum(s => Math.Max(1, s.RepeatCount)) && !LayoutRebuild.CanReplace(q2.Sheets, worse, rules)
              && LayoutRebuild.CanReplace(worse, q2.Sheets, rules) && LayoutRebuild.CanReplace(q2.Sheets, q2.Sheets, rules),
            $"a precise result with more sheets ({worse.Count}) does not replace the quick layout; an equal or better one does");
        // ── Review 02.11 ──
        // M1: a heavy outline (2400 vertices): Stop ends the pattern search at once, the deadline keeps quick within its cap.
        var heavy = Make("lill", 143, Enumerable.Range(0, 2400).Select(i =>
        {
            double t = i * 2 * Math.PI / 2400, r = 200 + 25 * Math.Cos(9 * t);
            return new Point2D(230 + r * Math.Cos(t), 230 + r * Math.Sin(t));
        }).ToList());
        var (h1, th1, dh1, _) = await Nest("silent", new[] { heavy }, quick: true, stopAfter: 0.6);
        Check(th1 < 1.8 && h1.Sheets.Count == 0, $"quick, 2400-vertex part: Stop during the pattern search returns at once ({th1:0.00} s)");
        var (h2, th2, dh2, _) = await Nest("silent", new[] { heavy }, quick: true);
        Check(th2 < 10.8 && h2.Sheets.Sum(x => x.ProducedPartCount) == 143 && NestValidator.Validate(h2.Sheets, rules).Count == 0,
            $"quick, 2400-vertex part, a silent solver: 143/143 within the cap ({th2:0.0} s; {dh2.FirstOrDefault(l => l.Contains("quick: pattern")) ?? "no pattern line"})");

        // M2: one-type route whose rest (another type) only gets into rows: the result says so and is not "stopped".
        var box5 = Make("karp", 5, Box(300, 200)); box5.MaterialKey = gear.MaterialKey; box5.ThicknessMm = gear.ThicknessMm;
        var withBoxes = new[] { gear, box5 };
        var (m2, _, dm2, _) = await Nest("silent", withBoxes, quick: true);
        Check(m2.Sheets.Sum(x => x.ProducedPartCount) == 148 && m2.RescuedFrom == NestEndReason.TimeLimit && !m2.Stopped && m2.EndReason == NestEndReason.None
              && dm2.Any(l => l.Contains("go into rows")),
            $"quick: rest placed in rows is marked as a fallback (RescuedFrom {m2.RescuedFrom}), the complete layout is not 'stopped' ({m2.Stopped}; {m2.Sheets.Sum(x => x.ProducedPartCount)}/148, {m2.EndReason} {m2.EndReasonText})");
        if (!dm2.Any(l => l.Contains("go into rows"))) foreach (var l in dm2) Console.WriteLine("    " + l[..Math.Min(l.Length, 220)]);

        // Mixed route, a partial solver result at the cap: completed with rows, marked.
        var (p1, tp1, _, _) = await Nest("quick:most=40:stay=30", mixed, quick: true);
        Check(tp1 < 10.8 && p1.Sheets.Sum(x => x.ProducedPartCount) == 90 && p1.RescuedFrom == NestEndReason.TimeLimit && NestValidator.Validate(p1.Sheets, rules).Count == 0,
            $"quick, mixed parts, the solver placed 40 of 90: the rest in rows, 90/90, marked as a fallback ({tp1:0.0} s)");

        // M3: an exact-fit strip (2980 × 400 on 3000 × 1500, margin 10): rows and patterns still place it; rectangles get no chord compensation.
        var small = new[] { (3000.0, 1500.0, "3000×1500 mm") };
        var strip = Make("riba", 6, Box(2980, 400));
        var stripItem = new PackingSolverNestingService.ItemType(strip, strip.Outlines, new[] { 0 }, false);
        var stripRows = PackingSolverNestingService.RowFallback(new[] { stripItem }, small, rules, CancellationToken.None);
        var stripPattern = PackingSolverNestingService.PatternSheet(stripItem, small[0], rules, 6, 0.5, CancellationToken.None, out _);
        Check(stripRows.Sum(x => x.ProducedPartCount) == 6 && stripPattern?.PlacedParts.Count == 3 && NestValidator.Validate(stripRows, rules).Count == 0,
            $"exact-fit strip 2980 × 400: rows place 6/6, the pattern 3 per sheet ({stripPattern?.PlacedParts.Count})");
        Check(PackingSolverNestingService.ArcChord(strip.Outlines, 10) == 0 && PackingSolverNestingService.ArcChord(gearItem.Rings, 10) == PackingSolverNestingService.ArcChordMm
              && PackingSolverNestingService.ArcChord(gearItem.Rings, 0.125) == 0,
            "chord compensation: none for rectangles, 0.02 mm for the gear's arcs, none at the TwinLine beam");

        // M4: Täpsem with automatic time – a first layout after the group's limit may still improve (the improved layout comes 1.5 s later).
        var (l1, tl1, dl1, _) = await Nest("quick:first=2.5:later=4:stay=30", new[] { gear }, quick: false, budget: 12,
            setup: s => s.TimeLimitSeconds = _ => 1);
        Check(l1.Sheets.Sum(x => Math.Max(1, x.RepeatCount)) <= 3 && dl1.Any(l => l.Contains("late first layout")) && tl1 < 12,
            $"a late first layout gets an improvement window: the better layout 1.5 s later is taken ({l1.Sheets.Sum(x => Math.Max(1, x.RepeatCount))} sheets, {tl1:0.0} s; {dl1.FirstOrDefault(l => l.Contains("late first layout"))})");
        Environment.SetEnvironmentVariable(StubSolver.CaptureVar, null);
    }
}
