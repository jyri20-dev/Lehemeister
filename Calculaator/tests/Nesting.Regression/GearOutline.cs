// Jüri 02.11: hammasratta-/lillekujuline detail 421,9 × 413,9 mm (18 kaart r = 52,74 ja pilu-ava: 2 joont + 2 kaart r = 49,48), 143 tk HARDOX450 8 mm,
// leht 6000×2500, vahe 10, servavaru 10, pööre 90°, avad sees, aeg automaatne: „Ajalimiit sai täis enne esimest paigutust”, kuigi 300 s eelarvest jäi
// 285 s kasutamata. Kuju arvud on Jüri teatest (joonist ennast repos pole): joonis kirjutatakse testis netDxf-iga ja loetakse nagu rakendus
// (DxfImportService). Kontrollitakse: (A) lihtsustatud kontuurid mootorile ja vahe/servavaru kompenseerimine, (C) automaatne aeg, (B) esimese paigutuse
// ootamine kogu töö eelarvest, (D) ridadesse varupaigutus. Lahendaja on võltslahendaja (StubSolver.cs), päris mootorit pole vaja.
using System.Diagnostics;
using System.Globalization;
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Services;

static class GearOutline
{
    private static void Check(bool condition, string name) => SolverRobustness.Check(condition, name);

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>Välimise kontuuri 18 kaart (keskpunkt, algus- ja lõppnurk kraadides), raadius <see cref="Lobe"/>.</summary>
    private static readonly (double X, double Y, double Start, double End)[] Lobes =
    {
        (84.070861, 300.096307, 73.851915, 209.005228), (-8.179359, 248.950171, -12.866274, 29.005228), (-8.183100, 248.933782, -54.719513, -12.848011),
        (52.740000, 162.826835, 125.280487, 260.433799), (35.210588, 58.813614, -3.295228, 80.433799), (140.516188, 52.750532, 176.704772, 244.298899),
        (140.538057, 52.740000, -115.727471, -48.133344), (210.935334, -25.810963, 48.137629, 131.866656), (281.326734, 52.745265, -131.862371, 3.290942),
        (386.632788, 58.800471, 99.561915, 183.290942), (369.111156, 162.815003, -80.438085, -12.843958), (369.116557, 162.838667, -12.870328, 54.723799),
        (430.033216, 248.950171, 150.994772, 234.723799), (337.782996, 300.096307, -29.005228, 106.148085), (308.446805, 401.414708, -157.580942, -73.851915),
        (210.939065, 361.186969, 22.419058, 90.013185), (210.914792, 361.186969, 89.986815, 157.580942), (113.407051, 401.414708, -106.148085, -22.419058),
    };

    private const double Lobe = 52.74, Slot = 49.48;

    /// <summary>The part as the app imports it: the drawing is written with netDxf and read with <see cref="DxfImportService"/>.</summary>
    public static Part Gear(string dir, int quantity)
    {
        var doc = new netDxf.DxfDocument();
        doc.DrawingVariables.InsUnits = netDxf.Units.DrawingUnits.Millimeters;
        foreach (var (x, y, start, end) in Lobes)
            doc.Entities.Add(new netDxf.Entities.Arc(new netDxf.Vector2(x, y), Lobe, start, end));
        doc.Entities.Add(new netDxf.Entities.Line(new netDxf.Vector2(186.446928, 241.931969), new netDxf.Vector2(237.446928, 241.931969)));
        doc.Entities.Add(new netDxf.Entities.Arc(new netDxf.Vector2(212.966928, 198.931969), Slot, -60.347040, 60.347040));
        doc.Entities.Add(new netDxf.Entities.Line(new netDxf.Vector2(237.446928, 155.931969), new netDxf.Vector2(186.446928, 155.931969)));
        doc.Entities.Add(new netDxf.Entities.Arc(new netDxf.Vector2(210.926928, 198.931969), Slot, 119.652960, 240.347040));
        string file = Path.Combine(dir, $"gear-{Guid.NewGuid():N}.dxf");
        doc.Save(file);
        var part = DxfImportService.Parse(file).Part;
        part.Name = "hammasratas"; part.Id = "gear"; part.Quantity = quantity; part.MaterialKey = "HARDOX450"; part.ThicknessMm = 8;
        return part;
    }

    /// <summary>Least distance between the boundaries of two rings (0 when an edge of one crosses an edge of the other).</summary>
    internal static double Distance(IReadOnlyList<Point2D> a, IReadOnlyList<Point2D> b)
    {
        if (a.Max(p => p.X) >= b.Min(p => p.X) && b.Max(p => p.X) >= a.Min(p => p.X) && a.Max(p => p.Y) >= b.Min(p => p.Y) && b.Max(p => p.Y) >= a.Min(p => p.Y))
            for (int i = 0; i < a.Count; i++)
                for (int j = 0; j < b.Count; j++)
                    if (Crosses(a[i], a[(i + 1) % a.Count], b[j], b[(j + 1) % b.Count])) return 0;
        double best = double.MaxValue;
        foreach (var (p, ring) in a.Select(p => (p, b)).Concat(b.Select(p => (p, a))))
            for (int i = 0; i < ring.Count; i++)
                best = Math.Min(best, Segment(p, ring[i], ring[(i + 1) % ring.Count]));
        return best;
    }

    private static bool Crosses(Point2D p1, Point2D p2, Point2D q1, Point2D q2)
    {
        static double Side(Point2D a, Point2D b, Point2D c) => (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
        double d1 = Side(p1, p2, q1), d2 = Side(p1, p2, q2), d3 = Side(q1, q2, p1), d4 = Side(q1, q2, p2);
        return (d1 > 0) != (d2 > 0) && (d3 > 0) != (d4 > 0) && d1 != 0 && d2 != 0 && d3 != 0 && d4 != 0;
    }

    private static double Segment(Point2D p, Point2D a, Point2D b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y, len = dx * dx + dy * dy;
        double t = len <= 0 ? 0 : Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / len, 0, 1);
        double x = a.X + t * dx - p.X, y = a.Y + t * dy - p.Y;
        return Math.Sqrt(x * x + y * y);
    }

    private static List<Point2D> Move(IReadOnlyList<Point2D> ring, double angle, double dx, double dy)
    {
        double c = Math.Cos(angle * Math.PI / 180), s = Math.Sin(angle * Math.PI / 180);
        return ring.Select(p => new Point2D(p.X * c - p.Y * s + dx, p.X * s + p.Y * c + dy)).ToList();
    }

    public static async Task RunAsync(string self, string dir)
    {
        var part = Gear(dir, 143);
        var outer = part.Outlines.OrderByDescending(r => Math.Abs(NestGeometry.Area(r))).First();
        var hole = part.Outlines.First(r => !ReferenceEquals(r, outer));
        Check(part.Outlines.Count == 2 && Math.Abs(part.WidthMm - 421.9) < 0.2 && Math.Abs(part.HeightMm - 413.9) < 0.2 && outer.Count > 400,
            $"gear imported like the app does: {part.WidthMm:0.0} × {part.HeightMm:0.0} mm, outline {outer.Count} vertices, slot {hole.Count}");

        // ── A: tolerance by spacing ──
        Check(PackingSolverNestingService.SolverOutlineTolerance(10) == 0.25 && PackingSolverNestingService.SolverOutlineTolerance(4) == 0.1
              && PackingSolverNestingService.SolverOutlineTolerance(2) == 0.1 && PackingSolverNestingService.SolverOutlineTolerance(100) == 0.25
              && PackingSolverNestingService.SolverOutlineTolerance(0.125) == 0 && PackingSolverNestingService.SolverOutlineTolerance(0.99) == 0,
            "simplification tolerance: 2.5 % of the spacing within 0.1…0.25 mm, none below 1 mm (TwinLine beam 0.125 mm stays exact)");

        // ── A: the simplified outline of the real part ──
        foreach (double tol in new[] { 0.1, 0.25 })
        {
            var simple = SolverOutline.SimplifyRings(part.Outlines, tol, out bool changed);
            var so = simple[part.Outlines.IndexOf(outer)];
            var sh = simple[part.Outlines.IndexOf(hole)];
            double devOuter = SolverOutline.Deviation(outer, so), devHole = SolverOutline.Deviation(hole, sh);
            var vertices = new HashSet<Point2D>(part.Outlines.SelectMany(r => r));
            Check(changed && so.Count < (tol >= 0.25 ? 0.35 : 0.55) * outer.Count && sh.Count < hole.Count,
                $"tol {tol}: outline {outer.Count} → {so.Count} vertices, slot {hole.Count} → {sh.Count}");
            Check(devOuter <= tol + 1e-9 && devHole <= tol + 1e-9,
                $"tol {tol}: every real vertex within tol of the simplified ring (outline {devOuter:0.000} mm, slot {devHole:0.000} mm)");
            Check(simple.SelectMany(r => r).All(vertices.Contains) && simple.Select((r, i) => Math.Sign(NestGeometry.Area(r)) == Math.Sign(NestGeometry.Area(part.Outlines[i]))).All(x => x),
                $"tol {tol}: the simplified rings are the part's own vertices, same frame and orientation");
            Check(!SolverOutline.Crossing(simple) && NestGeometry.SelfCrossing(so) == null
                  && Math.Abs(NestGeometry.Area(so) - NestGeometry.Area(outer)) < 0.01 * Math.Abs(NestGeometry.Area(outer)),
                $"tol {tol}: no self-intersection, no ring touches another, area within 1 % ({Math.Abs(NestGeometry.Area(so)):0} / {Math.Abs(NestGeometry.Area(outer)):0} mm²)");
        }

        // ── A: spacing compensation – simplified copies gap + 2·tol apart keep the real copies ≥ gap apart ──
        {
            const double gap = 10, tol = 0.25, target = gap + 2 * tol;
            var so = SolverOutline.SimplifyRings(part.Outlines, tol, out _)[part.Outlines.IndexOf(outer)];
            double worst = double.MaxValue;
            int cases = 0;
            // Pushed together from far away along a direction until the simplified outlines are exactly at the solver's spacing, B turned or not
            // (the lobes of a turned copy reach into the valleys of the other).
            foreach (double turn in new[] { 0.0, 10, 20, 45, 90 })
                foreach (double heading in new[] { 0.0, 30, 45, 90, 135 })
                {
                    double ux = Math.Cos(heading * Math.PI / 180), uy = Math.Sin(heading * Math.PI / 180);
                    double hi = 1000, lo = hi;
                    while (lo > 0 && Distance(so, Move(so, turn, lo * ux, lo * uy)) >= target) { hi = lo; lo -= 4; }
                    if (lo <= 0) continue;
                    for (int k = 0; k < 40; k++)
                    {
                        double mid = (lo + hi) / 2;
                        if (Distance(so, Move(so, turn, mid * ux, mid * uy)) >= target) hi = mid; else lo = mid;
                    }
                    double real = Distance(outer, Move(outer, turn, hi * ux, hi * uy));
                    worst = Math.Min(worst, real);
                    cases++;
                }
            // Random placements whose simplified outlines keep the solver's spacing.
            var rnd = new Random(2);
            for (int k = 0; k < 300; k++)
            {
                double turn = rnd.Next(0, 360), dx = rnd.NextDouble() * 900 - 450, dy = rnd.NextDouble() * 900 - 450;
                var b = Move(so, turn, dx, dy);
                if (Distance(so, b) < target || NestGeometry.Contains(so, b[0]) || NestGeometry.Contains(b, so[0])) continue;
                worst = Math.Min(worst, Distance(outer, Move(outer, turn, dx, dy)));
                cases++;
            }
            Check(cases >= 25 && worst >= gap - 1e-6,
                $"two copies at the solver's spacing {target} mm (simplified): the real outlines keep ≥ {gap} mm ({cases} placements, least {worst:0.000} mm)");
            // The sheet edge: simplified outline margin + tol from the edge → real outline ≥ margin.
            double realMin = outer.Min(p => p.X), simpleMin = so.Min(p => p.X), realMax = outer.Max(p => p.Y), simpleMax = so.Max(p => p.Y);
            Check(simpleMin - realMin <= tol + 1e-9 && realMax - simpleMax <= tol + 1e-9,
                $"sheet edge: the real outline reaches at most tol beyond the simplified one ({simpleMin - realMin:0.000} / {realMax - simpleMax:0.000} mm), so margin + tol keeps the margin");
        }

        // ── A: what the solver gets ──
        var sheet = new[] { (6000.0, 2500.0, "6000×2500 mm") };
        var rules = new NestRules(10, 10, true, true);
        var item = new PackingSolverNestingService.ItemType(part, PartPlacement.Shape(part, 0, false, false, true, true).Rings.Select(r => r.ToList()).ToList(), new[] { 0, 90, 180, 270 }, false);
        var (solver, solverTol) = PackingSolverNestingService.SolverOutlines(new() { item }, sheet, rules);
        int before = item.Rings.Sum(r => r.Count), after = solver[0].Rings.Sum(r => r.Count);
        Check(solverTol == 0.25 && after < 0.35 * before && ReferenceEquals(solver[0].Part, part) && solver[0].BoundRings.Sum(r => r.Count) == before,
            $"solver input: tolerance {solverTol} mm, {before} → {after} vertices; the area bounds keep the real outline");
        var (beam, beamTol) = PackingSolverNestingService.SolverOutlines(new() { item }, sheet, rules with { Gap = 0.125 });
        Check(beamTol == 0 && ReferenceEquals(beam[0], item), "spacing 0.125 mm (TwinLine beam): the solver gets the real outline");
        var box = new Part { Id = "box", Name = "box", Quantity = 143, MaterialKey = "HARDOX450", ThicknessMm = 8, WidthMm = 400, HeightMm = 300,
            Outlines = new() { new() { new(0, 0), new(400, 0), new(400, 300), new(0, 300) } } };
        var boxItem = new PackingSolverNestingService.ItemType(box, box.Outlines, new[] { 0, 90 }, false);
        Check(PackingSolverNestingService.SolverOutlines(new() { boxItem }, sheet, rules).Tolerance == 0,
            "rectangles only: nothing to simplify, the solver keeps the exact spacing");
        var tight = new Part { Id = "tight", Name = "tight", Quantity = 2, MaterialKey = "HARDOX450", ThicknessMm = 8, WidthMm = 5980, HeightMm = 300,
            Outlines = new() { new() { new(0, 0), new(5980, 0), new(5980, 300), new(0, 300) } } };
        Check(PackingSolverNestingService.SolverOutlines(new() { item, new(tight, tight.Outlines, new[] { 0 }, false) }, sheet, rules).Tolerance == 0,
            "a part that fits the sheet only exactly within the margin: no simplification (margin + tol would lose it)");

        // ── C: automatic budget ──
        var size = PackingSolverNestingService.SizeOf(new[] { part }, sheet, rules, 90);
        double auto = PackingSolverNestingService.AutoTimeLimitSeconds(size), old = PackingSolverNestingService.AutoTimeLimitSeconds(size with { PlacedVertices = 0 });
        // (Review 02.11: the estimate counts the outline exactly as the solver gets it – the slot no gear fits into left out, then simplified.)
        var simpleAll = PackingSolverNestingService.SolverOutlines(PackingSolverNestingService.WithoutUselessHoles(new[] { item }), sheet, rules).Items[0].Rings.Sum(r => r.Count);
        var unsimplified = PackingSolverNestingService.SizeOf(new[] { part }, sheet, rules, 90, simplify: false);
        Check(size.PlacedVertices == 143L * simpleAll && unsimplified.PlacedVertices > 3 * size.PlacedVertices && auto > old + 3 && auto <= 60 && Math.Abs(old - 14.54) < 0.05,
            $"automatic budget of 143 gears: {auto:0.0} s (was {old:0.0} s; placed vertex load {size.PlacedVertices} = 143 × {simpleAll}, unsimplified {unsimplified.PlacedVertices})");

        // ── B: how long a group without a layout may wait ──
        Check(Math.Abs(PackingSolverNestingService.FirstLayoutWaitSeconds(300, 0.2, 0) - 298.3) < 1e-9
              && Math.Abs(PackingSolverNestingService.FirstLayoutWaitSeconds(300, 10, 50) - 238.5) < 1e-9
              && Math.Abs(PackingSolverNestingService.FirstLayoutWaitSeconds(48, 0, 0) - 46.5) < 1e-9
              && PackingSolverNestingService.FirstLayoutWaitSeconds(48, 47.9, 0) == 0,
            "first-layout wait: the job budget less the later groups' automatic budgets and 1.5 s, never negative");

        // ── D: rows of bounding boxes ──
        foreach (var (w, h) in new[] { (6000.0, 2500.0), (3000.0, 1500.0) })
        {
            var opts = new[] { (w, h, $"{w}×{h}") };
            var rows = PackingSolverNestingService.RowFallback(new[] { item }, opts, rules, CancellationToken.None);
            var violations = NestValidator.Validate(rows, rules);
            Check(rows.Sum(s => s.ProducedPartCount) == 143 && violations.Count == 0,
                $"row fallback {w}×{h}: 143/143 gears on {rows.Count} sheets, validator: {violations.Count} violations");
        }
        {
            var mixed = new[] { item with { Part = WithQuantity(part, 20) }, boxItem with { Part = WithQuantity(box, 30) } };
            var two = new[] { (6000.0, 2500.0, "6000×2500"), (3000.0, 1500.0, "3000×1500") };
            var rows = PackingSolverNestingService.RowFallback(mixed, two, rules, CancellationToken.None);
            Check(rows.Sum(s => s.ProducedPartCount) == 50 && NestValidator.Validate(rows, rules).Count == 0,
                $"row fallback, two part types and two sheet sizes: 50/50 parts on {rows.Count} sheets, valid");
        }

        // ── B + D with the stub solver ──
        var gears60 = Gear(dir, 60);
        string capture = Path.Combine(dir, "gear-capture.txt");
        async Task<(NestOutcome Outcome, double Seconds, List<string> Diag, List<string> Status)> Nest(string mode, Part p, double budget,
            Action<PackingSolverNestingService>? setup = null, double stopAfter = 0, bool fullTime = false)
        {
            Environment.SetEnvironmentVariable(StubSolver.ModeVar, mode);
            Environment.SetEnvironmentVariable(StubSolver.CaptureVar, capture);
            if (File.Exists(capture)) File.Delete(capture);
            var service = new PackingSolverNestingService(exePath: self) { TimeLimitSeconds = _ => 1, HomogeneousSheets = false, SaveSheetSearch = false };
            setup?.Invoke(service);
            var diag = new List<string>();
            var status = new List<string>();
            using var stop = new CancellationTokenSource();
            if (stopAfter > 0) stop.CancelAfter(TimeSpan.FromSeconds(stopAfter));
            var clock = Stopwatch.StartNew();
            var outcome = await service.NestAsync(new NestRequest(new[] { p }, sheet, rules, 90, budget, fullTime) { Diagnostics = l => { lock (diag) diag.Add(l); } },
                new SyncProgress(r => { lock (status) status.Add(r.Stage); }), stop.Token, CancellationToken.None);
            return (outcome, clock.Elapsed.TotalSeconds, diag, status);
        }

        // A solver that never answers (it ends at its own time limit): the group waits on the job budget, then the row fallback.
        var (o1, t1, d1, s1) = await Nest("silent", gears60, 6);
        var input = d1.FirstOrDefault(l => l.Contains("solver run 1 input")) ?? string.Empty;
        var runs = File.Exists(capture) ? File.ReadAllLines(capture).Where(l => l.Contains("objective=")).ToList() : new();
        Check(input.Contains("first_layout_wait=4.") && d1.Any(l => l.Contains("waiting for the first layout")) && t1 > 2.4 && t1 < 6.5,
            $"no layout by the automatic 1 s: the run waits for its first layout on the 6 s budget ({t1:0.0} s; {Grab(input, "first_layout_wait")})");
        Check(runs.Count >= 1 && double.Parse(Grab(runs[0], "t"), Inv) > 2,
            $"the solver's own time limit grows with the wait (-t {(runs.Count > 0 ? Grab(runs[0], "t") : "?")} s: the wait less the certificate reserve; the automatic budget is 1 s)");
        Check(s1.Any(s => s.Contains("otsin esimest paigutust")), $"the page is told the run is waiting ({s1.LastOrDefault(s => s.Contains("otsin")) ?? "no status"})");
        Check(runs.Count >= 1 && Grab(runs[0], "spacing") == "10.54" && Grab(runs[0], "margin") == "10.27" && input.Contains("simplified_tol=0.25"),
            $"the solver gets spacing 10.54 and margin 10.27 for outlines simplified by 0.25 mm (+ the 0.02 mm arc chord error) ({(runs.Count > 0 ? Grab(runs[0], "vertices") : "?")} vertices; {Grab(input, "vertices")})");
        Check(o1.Sheets.Sum(s => s.ProducedPartCount) == 60 && NestValidator.Validate(o1.Sheets, rules).Count == 0 && o1.RescuedFrom == NestEndReason.TimeLimit
              && o1.EndReason == NestEndReason.None && d1.Any(l => l.StartsWith("row fallback:")),
            $"no layout at all: the row fallback places 60/60 gears on {o1.Sheets.Count} sheets, valid, marked as rescued after the time limit");

        var (o2, t2, _, _) = await Nest("silent", gears60, 6, s => s.RowFallbackLayout = false);
        Check(o2.Sheets.Count == 0 && o2.EndReason == NestEndReason.TimeLimit && t2 > 2.4,
            $"without the row fallback the old result: no layout, time limit ({t2:0.0} s)");

        // A first layout after the automatic budget: taken, and the run ends at once (no extra time to improve it).
        var (o3, t3, d3, _) = await Nest("quick:first=2.5:pack=1:stay=30", gears60, 10);
        var end3 = d3.FirstOrDefault(l => l.Contains("solver run 1 end")) ?? string.Empty;
        Check(o3.Sheets.Sum(s => s.ProducedPartCount) == 60 && o3.RescuedFrom == NestEndReason.None && !d3.Any(l => l.StartsWith("row fallback:"))
              && NestValidator.Validate(o3.Sheets, rules).Count == 0,
            $"a first layout after 2.5 s (automatic budget 1 s) is the result: {o3.Sheets.Count} sheets, 60/60 parts, valid");
        Check(t3 < 5 && end3.Contains("first_layout=2."), $"…and the run ends right after it, not at the 10 s budget ({t3:0.0} s; {Grab(end3, "first_layout")})");

        // Stop while waiting: at once, no fallback.
        var (o4, t4, d4, _) = await Nest("silent", gears60, 10, stopAfter: 2.0);
        Check(t4 < 3.5 && o4.Sheets.Count == 0 && o4.EndReason == NestEndReason.UserStop && !d4.Any(l => l.StartsWith("row fallback:")),
            $"Stop while waiting for the first layout ends at once, without the row fallback ({t4:0.0} s, {o4.EndReason})");

        // Explicit time: the group's share only, no wait on the budget; the fallback still gives a layout.
        var (o5, t5, d5, _) = await Nest("silent", gears60, 3, fullTime: true);
        Check(!d5.Any(l => l.Contains("first_layout_wait=")) && o5.Sheets.Sum(s => s.ProducedPartCount) == 60 && t5 < 4.5,
            $"explicit time: no wait beyond its share, the row fallback after it ({t5:0.0} s)");

        // A small job (≤ 50 copies, deadline SmallJobSearchSeconds): the wait stops before the deadline and the fallback still runs.
        var (o6, t6, d6, _) = await Nest("silent", Gear(dir, 20), 300, s => s.SmallJobSearchSeconds = 5);
        Check(t6 < 5 && o6.Sheets.Sum(s => s.ProducedPartCount) == 20 && o6.RescuedFrom == NestEndReason.TimeLimit && d6.Any(l => l.Contains("first_layout_wait=")),
            $"small job: waits up to its deadline less 1.5 s, then the row fallback: 20/20 ({t6:0.0} s)");
        // The hanging solver of the small-job deadline check (SolverRobustness "speed") with the fallback on.
        var boxes = new Part { Id = "b50", Name = "deadline-50", Quantity = 50, MaterialKey = "S355", ThicknessMm = 10, WidthMm = 100, HeightMm = 50,
            Outlines = new() { new() { new(0, 0), new(100, 0), new(100, 50), new(0, 50) } } };
        var (o7, t7, _, _) = await Nest("hang:max=60", boxes, 300, s => s.SmallJobSearchSeconds = 1.5);
        Check(t7 < 4 && o7.Sheets.Sum(s => s.ProducedPartCount) == 50 && NestValidator.Validate(o7.Sheets, new NestRules(10, 10)).Count == 0,
            $"a hanging solver at the small job's deadline: the row fallback places 50/50 ({t7:0.0} s)");
        Environment.SetEnvironmentVariable(StubSolver.CaptureVar, null);
    }

    private static Part WithQuantity(Part p, int quantity)
    {
        var c = new Part { Id = p.Id, Name = p.Name, WidthMm = p.WidthMm, HeightMm = p.HeightMm, ThicknessMm = p.ThicknessMm, MaterialKey = p.MaterialKey,
            Outlines = p.Outlines, Quantity = quantity };
        return c;
    }

    /// <summary>The value of "key=value" in a log or capture line.</summary>
    private static string Grab(string line, string key)
    {
        var token = line.Split(' ').FirstOrDefault(t => t.StartsWith(key + "=", StringComparison.Ordinal));
        return token == null ? string.Empty : token[(key.Length + 1)..];
    }

    /// <summary>Reports on the calling thread (Progress&lt;T&gt; would post them later).</summary>
    private sealed class SyncProgress(Action<NestProgress> report) : IProgress<NestProgress>
    {
        public void Report(NestProgress value) => report(value);
    }
}
