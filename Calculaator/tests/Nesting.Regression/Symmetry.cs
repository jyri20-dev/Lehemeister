// Jüri 02.11: sümmeetrilised detailid – nurgad, mis annavad sama kuju, jäetakse mootorile üks kord (ShapeSymmetry, PackingSolverNestingService.WithSymmetry).
// Mootor arvutab iga orientatsioonipaari jaoks NFP, nii et esimese paigutuse aeg kasvab orientatsioonide arvuga: hammasratas (7 hammast + peegeltelg) pöördesammuga
// 1° andis 20 nurka × peegeldus = 40 orientatsiooni, neist erinevaid kujusid on 4; ristkülik 0/90/180/270 → 0/90. Võltslahendajaga (StubSolver.cs).
using System.Globalization;
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Services;

static class Symmetry
{
    private static void Check(bool condition, string name) => SolverRobustness.Check(condition, name);

    private static List<Point2D> Poly(params (double X, double Y)[] p) => p.Select(q => new Point2D(q.X, q.Y)).ToList();

    private static List<Point2D> Circle(double r, int n, double cx = 0, double cy = 0, bool clockwise = false)
        => Enumerable.Range(0, n).Select(i => (clockwise ? -1 : 1) * i * 2 * Math.PI / n).Select(t => new Point2D(cx + r * Math.Cos(t), cy + r * Math.Sin(t))).ToList();

    private static List<Point2D> Turn(List<Point2D> ring, double degrees)
    {
        double c = Math.Cos(degrees * Math.PI / 180), s = Math.Sin(degrees * Math.PI / 180);
        return ring.Select(p => new Point2D(p.X * c - p.Y * s, p.X * s + p.Y * c)).ToList();
    }

    private static string Text(IEnumerable<int> angles) => string.Join(",", angles);

    private static ShapeSymmetryInfo Info(params List<Point2D>[] rings) => new ShapeSymmetry(rings, ShapeSymmetry.ToleranceFor(rings)).Info;

    /// <summary>A value "key=value" from a log or capture line.</summary>
    private static string Grab(string line, string key)
        => line.Split(' ').FirstOrDefault(t => t.StartsWith(key + "=", StringComparison.Ordinal)) is { } t ? t[(key.Length + 1)..] : string.Empty;

    public static async Task RunAsync(string self, string dir)
    {
        // ── Detection ──
        var gear = GearOutline.Gear(dir, 20);
        var outer = gear.Outlines.OrderByDescending(r => Math.Abs(NestGeometry.Area(r))).First();
        var slot = gear.Outlines.First(r => !ReferenceEquals(r, outer));
        var gearInfo = Info(outer);
        Check(gearInfo.RotationOrder == 7 && gearInfo.Mirror && !gearInfo.Circular && gearInfo.Label == "rot7 mirror",
            $"gear outline without the slot (as the solver gets it, no gear fits the slot): {gearInfo.Label}, axis {gearInfo.MirrorAxisDegrees:0.###}°, tolerance {gearInfo.ToleranceMm} mm");
        // The slot lies 1.02 mm off the gear's mirror axis through the centroid: with the slot kept the part is neither turned nor mirrored the same.
        var slotted = Info(outer, slot);
        Check(!slotted.Any, $"gear with its slot kept for the solver: {slotted.Label} (the slot breaks the 7-fold turn and lies off the mirror axis)");
        var moved = outer.ToList();
        int vi = moved.Count / 3;
        var (prev, v, next) = (moved[vi - 1], moved[vi], moved[vi + 1]);
        double tx = next.X - prev.X, ty = next.Y - prev.Y, len = Math.Sqrt(tx * tx + ty * ty);
        moved[vi] = new Point2D(v.X + 0.5 * ty / len, v.Y - 0.5 * tx / len); // 0.5 mm across the outline
        Check(!Info(moved).Any, $"gear with one outline vertex moved 0.5 mm: {Info(moved).Label}");

        var rect = Poly((0, 0), (400, 0), (400, 300), (0, 300));
        var square = Poly((0, 0), (300, 0), (300, 300), (0, 300));
        var skew = Poly((0, 0), (400, 0), (400, 300), (0.5, 300));
        var lUneven = Poly((0, 0), (40, 0), (40, 10), (10, 10), (10, 30), (0, 30));
        var lEven = Poly((0, 0), (30, 0), (30, 10), (10, 10), (10, 30), (0, 30));
        var disc = Circle(25, 90);
        var bigDisc = Circle(300, 90);
        var flange = new List<List<Point2D>> { Circle(100, 72) };
        for (int h = 0; h < 6; h++) flange.Add(Circle(8, 24, 70 * Math.Cos(h * Math.PI / 3), 70 * Math.Sin(h * Math.PI / 3), clockwise: true));
        var oddFlange = flange.Take(6).ToList(); // one bolt hole missing: only the mirror axis through the gap stays
        Check(Info(rect) is { RotationOrder: 2, Mirror: true } && Info(square) is { RotationOrder: 4, Mirror: true },
            $"rectangle {Info(rect).Label}, square {Info(square).Label}");
        Check(Info(disc).Circular && Info(disc).Mirror && Info(bigDisc) is { RotationOrder: 90, Circular: false, Mirror: true },
            $"disc of 90 vertices r 25: {Info(disc).Label}; r 300: {Info(bigDisc).Label} (2° off by half a vertex step is 0.18 mm there)");
        Check(Info(flange.ToArray()) is { RotationOrder: 6, Mirror: true } && Info(oddFlange.ToArray()) is { RotationOrder: 1, Mirror: true },
            $"flange with 6 bolt holes {Info(flange.ToArray()).Label}; with 5 of them {Info(oddFlange.ToArray()).Label} (holes count)");
        Check(!Info(lUneven).Any && Info(lEven) is { RotationOrder: 1, Mirror: true }, $"L bracket 40 × 30: {Info(lUneven).Label}; equal legs: {Info(lEven).Label} (diagonal axis)");
        Check(!Info(skew).Any, $"rectangle with one vertex moved 0.5 mm: {Info(skew).Label}");
        var tilted = Turn(Poly((0, 0), (100, 0), (50, 30)), 17.1887);
        var tiltedInfo = Info(tilted);
        Check(tiltedInfo is { RotationOrder: 1, Mirror: true } && Math.Abs(tiltedInfo.MirrorTurnDegrees - 325.6226) < 0.01,
            $"isosceles triangle turned 17.19°: {tiltedInfo.Label}, mirrored = turned by {tiltedInfo.MirrorTurnDegrees:0.###}°");
        // The mirror turn really is the mirror image: the part mirrored the way PartPlacement does at 0° = the part at φ.
        var tri = TwinLineGeometry.Make("tri", 1, 3, tilted);
        var mirrored = PartPlacement.Shape(tri, 0, true, false).Rings[0];
        var turned = PartPlacement.Shape(tri, tiltedInfo.MirrorTurnDegrees).Rings[0];
        Check(mirrored.All(p => turned.Any(q => Math.Abs(p.X - q.X) < 1e-6 && Math.Abs(p.Y - q.Y) < 1e-6)),
            "the mirrored part (PartPlacement, x → −x) is the part turned by the detected mirror turn");
        var again = ShapeSymmetry.Of(new[] { outer });
        Check(ReferenceEquals(again, ShapeSymmetry.Of(new[] { outer.ToList() })) && again.Info.RotationOrder == 7,
            "detection remembered by the outline's coordinates (a copy of the rings finds it)");

        // ── Folding ──
        var gearSym = ShapeSymmetry.Of(new[] { outer });
        var gearAngles = NestAngles.Candidates(new[] { outer }, 1);
        var gearFold = gearSym.Fold(gearAngles, true, 1, _ => true);
        Check(gearAngles.Count == 20 && gearFold.Angles.Count == 4 && !gearFold.Mirror && gearFold.Added == 0 && gearFold.Angles.All(gearAngles.Contains),
            $"gear at a 1° step: {gearAngles.Count} angles × mirror = 40 orientations → {Text(gearFold.Angles)} without mirror");
        Check(gearAngles.All(a => gearFold.Angles.Any(k => gearSym.Equivalent(k, a))) && gearAngles.All(a => gearFold.Angles.Any(k => gearSym.Equivalent(k, a + gearSym.Info.MirrorTurnDegrees))),
            "every dropped angle and every mirrored orientation is the same shape as a kept angle");
        var rectSym = new ShapeSymmetry(new[] { rect });
        var rectFold = rectSym.Fold(new[] { 0, 90, 180, 270 }, true);
        Check(rectFold.Angles.SequenceEqual(new[] { 0, 90 }) && !rectFold.Mirror, $"rectangle 0/90/180/270 with mirror (8) → {Text(rectFold.Angles)} without mirror");
        Check(new ShapeSymmetry(new[] { square }).Fold(new[] { 0, 90, 180, 270 }, false).Angles.SequenceEqual(new[] { 0 })
              && new ShapeSymmetry(new[] { disc }).Fold(new[] { 0, 90, 180, 270 }, true).Angles.SequenceEqual(new[] { 0 }),
            "square and disc: 0/90/180/270 → 0");
        // User restrictions: only ever reduced, the kept angles are allowed ones.
        Check(rectSym.Fold(new[] { 90, 270 }, false).Angles.SequenceEqual(new[] { 90 }) && rectSym.Fold(new[] { 180 }, false).Angles.SequenceEqual(new[] { 180 })
              && gearSym.Fold(new[] { 180 }, false).Angles.SequenceEqual(new[] { 180 }),
            "allowed 90/270 → 90 (not 0); a lone allowed 180° stays 180°");
        var grain = AngleRanges.ParseOrAll("0±25; 180±25");
        var grainAngles = NestAngles.Candidates(new[] { rect }, 1, grain);
        var grainFold = rectSym.Fold(grainAngles, false);
        Check(grainFold.Angles.Count < grainAngles.Count && grainFold.Angles.All(grainAngles.Contains) && grainFold.Angles.All(a => AngleRanges.Contains(grain, a)),
            $"grain direction 0±25°/180±25°: {Text(grainAngles)} → {Text(grainFold.Angles)}, all allowed");
        var skewFold = new ShapeSymmetry(new[] { skew }).Fold(new[] { 0, 90, 180, 270 }, true);
        Check(skewFold.Angles.Count == 4 && skewFold.Mirror, "an almost symmetric part (one vertex 0.5 mm off): nothing folded");
        var lFold = new ShapeSymmetry(new[] { lEven }).Fold(new[] { 0, 90, 180, 270 }, true);
        Check(lFold.Angles.SequenceEqual(new[] { 0, 90, 180, 270 }) && !lFold.Mirror, "L with equal legs: mirrored = turned 90°, so the mirror flag goes (8 → 4)");
        // A mirrored orientation that is no kept angle: the mirror flag stays, unless the allowed angle that stands for it may be added (and that is fewer).
        var tiltedSym = new ShapeSymmetry(new[] { tilted });
        var keepMirror = tiltedSym.Fold(new[] { 0, 34 }, true);
        var swapped = tiltedSym.Fold(new[] { 0, 34 }, true, 1, _ => true);
        var refused = tiltedSym.Fold(new[] { 0, 34 }, true, 1, b => b != 326);
        Check(keepMirror.Mirror && keepMirror.Angles.SequenceEqual(new[] { 0, 34 }) && !swapped.Mirror && swapped.Angles.SequenceEqual(new[] { 0, 34, 326 }) && swapped.Added == 1
              && refused.Mirror && refused.Angles.SequenceEqual(new[] { 0, 34 }),
            $"tilted triangle 0/34° with mirror (4): mirrored 34° = 0°, mirrored 0° = 325.6° → {Text(swapped.Angles)} without mirror (3) when 326° is allowed, else unchanged");
        var tiltedAll = NestAngles.Candidates(new[] { tilted }, 1);
        var tiltedFold = tiltedSym.Fold(tiltedAll, true, 1, _ => true);
        Check(ShapeSymmetry.Orientations(tiltedFold.Angles.Count, tiltedFold.Mirror) <= 2 * tiltedAll.Count,
            $"never more orientations than before ({2 * tiltedAll.Count} → {ShapeSymmetry.Orientations(tiltedFold.Angles.Count, tiltedFold.Mirror)})");

        // ── The solver's input ──
        var sheet = new[] { (6000.0, 2500.0, "6000×2500 mm") };
        var rules = new NestRules(10, 10, true, true, AllowMirror: true);
        var size = PackingSolverNestingService.SizeOf(new[] { gear }, sheet, rules, 1);
        var sizeOld = PackingSolverNestingService.SizeOf(new[] { gear }, sheet, rules, 1, symmetry: false);
        Check(size.Orientations == 4 && sizeOld.Orientations == 40 && PackingSolverNestingService.AutoTimeLimitSeconds(size) < PackingSolverNestingService.AutoTimeLimitSeconds(sizeOld),
            $"automatic budget counts the folded orientations: gear {sizeOld.Orientations} → {size.Orientations} ({PackingSolverNestingService.AutoTimeLimitSeconds(sizeOld):0.0} → {PackingSolverNestingService.AutoTimeLimitSeconds(size):0.0} s)");
        var box = TwinLineGeometry.Rect("box", 400, 300, 10, 10);
        var items = PackingSolverNestingService.WithSymmetry(PackingSolverNestingService.WithoutUselessHoles(new[]
        {
            new PackingSolverNestingService.ItemType(gear, gear.Outlines.Select(r => r.ToList()).ToList(), gearAngles, true),
            new PackingSolverNestingService.ItemType(box, box.Outlines.Select(r => r.ToList()).ToList(), new[] { 0, 90, 180, 270 }, true),
        }), sheet, rules, 1);
        string note = PackingSolverNestingService.OrientationNote(items, items);
        Check(items[0].Angles.Count == 4 && !items[0].Mirror && items[1].Angles.SequenceEqual(new[] { 0, 90 }) && !items[1].Mirror
              && items[0].PatternAngles!.SequenceEqual(gearAngles) && note == "orientations=48→6 symmetric: rot2 mirror, rot7 mirror ",
            $"solver items: gear and box (40 + 8 orientations) → 4 + 2; the pattern keeps its angles ('{note}')");

        string capture = Path.Combine(dir, "symmetry-capture.txt");
        async Task<(NestOutcome Outcome, List<string> Diag, List<string> Runs)> Nest(Part p, bool symmetry)
        {
            Environment.SetEnvironmentVariable(StubSolver.ModeVar, "quick:pack=1");
            Environment.SetEnvironmentVariable(StubSolver.CaptureVar, capture);
            if (File.Exists(capture)) File.Delete(capture);
            var service = new PackingSolverNestingService(exePath: self) { TimeLimitSeconds = _ => 1, HomogeneousSheets = false, SaveSheetSearch = false, SymmetryReduction = symmetry };
            var diag = new List<string>();
            var outcome = await service.NestAsync(new NestRequest(new[] { p }, sheet, rules, 1, 20) { Diagnostics = l => { lock (diag) diag.Add(l); } },
                null, CancellationToken.None, CancellationToken.None);
            var runs = File.Exists(capture) ? File.ReadAllLines(capture).Where(l => l.Contains("objective=")).ToList() : new();
            return (outcome, diag, runs);
        }
        var (o1, d1, r1) = await Nest(gear, true);
        var input1 = d1.FirstOrDefault(l => l.Contains("solver run 1 input")) ?? string.Empty;
        var kept = gearFold.Angles.Select(a => (double)a).ToList();
        Check(input1.Contains("orientations=40→4 symmetric: rot7 mirror ") && r1.Count > 0 && r1.All(l => Grab(l, "rotations") == "4"),
            $"stub solver run, 20 gears at a 1° step with mirror allowed: the solver gets 4 orientations, not 40 ({Grab(input1, "orientations")}; rotations={(r1.Count > 0 ? Grab(r1[0], "rotations") : "?")})");
        var placed = o1.Sheets.SelectMany(s => s.PlacedParts).ToList();
        Check(placed.Count == 20 && NestValidator.Validate(o1.Sheets, rules).Count == 0 && placed.All(pp => !pp.MirrorX && !pp.MirrorY && kept.Contains(pp.AngleDegrees)),
            $"…the layout is read with the real outline at the solver's angle: 20/20 placed, valid, angles {string.Join(",", placed.Select(pp => pp.AngleDegrees.ToString(CultureInfo.InvariantCulture)).Distinct())}");
        var (o2, d2, r2) = await Nest(gear, false);
        var input2 = d2.FirstOrDefault(l => l.Contains("solver run 1 input")) ?? string.Empty;
        Check(input2.Contains("orientations=40 ") && !input2.Contains("symmetric:") && r2.Count > 0 && Grab(r2[0], "rotations") == "40" && o2.Sheets.Sum(s => s.ProducedPartCount) == 20,
            $"SymmetryReduction off: the solver gets all 40 orientations as before ({Grab(input2, "orientations")})");
        Environment.SetEnvironmentVariable(StubSolver.CaptureVar, null);
    }
}
