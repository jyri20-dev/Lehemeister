// 2.7.28 TwinLine sõltumatu kontroll (kontroll/2728-twinline-b), 2.7.29-s TwinLine detaili kaupa: töö, kus KÕIK detailid on TwinLine (kiire kõigil paaridel).
// Kogu kahe detaili vahe mõõdetakse SIIN sõltumatult (lõik-lõigu kaugus tegelike nesti-kontuuride vahel), mitte NestGeometry.Conflicts'iga,
// ja kontrollitakse rangelt ≥ kiire laius (1e-6 täpsusega). Ainult sünteetilised detailid.
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Services;

static class TwinLineKontroll
{
    private static int _passed, _failed;
    private static void Check(bool condition, string name)
    {
        if (condition) { _passed++; Console.WriteLine("PASS: " + name); }
        else { _failed++; Console.WriteLine("FAIL: " + name); }
    }

    private static double Closest(IEnumerable<NestSheet> sheets, double cap = 3) => TwinLineGeometry.Closest(sheets, cap);
    private static List<Point2D> Box(double x, double y, double w, double h) => TwinLineGeometry.Box(x, y, w, h);
    private static List<Point2D> Ellipse(double cx, double cy, double a, double b, int n = 90) => TwinLineGeometry.Ellipse(cx, cy, a, b, n);
    private static List<Point2D> Banana(double inner, double outer, double spanDeg, int n = 60) => TwinLineGeometry.Banana(inner, outer, spanDeg, n);
    /// <summary>The user switched every part of these jobs on. From 2.7.30 only the rectangular ones are TwinLine parts (beam); arced/round parts keep the ordinary spacing.</summary>
    private static Part Make(string name, int qty, double thickness, params List<Point2D>[] rings) { var p = TwinLineGeometry.Make(name, qty, thickness, rings); p.TwinLineSetting = true; return p; }
    private static Part Rect(string name, double w, double h, int qty, double thickness = 3) => Make(name, qty, thickness, Box(0, 0, w, h));

    public static async Task RunAsync(string psExe)
    {
        ToleranceChecks();
        await CurvedAndRotated(psExe);
        await ExactFitAndRepeatedSheets(psExe);
        await DiscInHoleClearance(psExe);
        await BeamZero(psExe);
        await OffMatchesOrdinaryRuleOnSameLayouts(psExe);
        Console.WriteLine($"TwinLine kontroll: {_passed} checks passed, {_failed} failed.");
        if (_failed > 0) throw new Exception($"FAIL: {_failed} TwinLine kontroll check(s) failed");
    }

    private static Task<NestOutcome> Nest(PackingSolverNestingService ps, Part[] parts, (double, double, string)[] sheets, NestRules rules, int step = 90, double seconds = 8)
        => ps.NestAsync(new NestRequest(parts, sheets, rules, step, seconds, UseFullTime: true), null, CancellationToken.None, CancellationToken.None);

    // 0) Tolerants: TwinLine sees on lubatud ainult arvuline müra (0,001 mm), tavalise vahe 0,01 mm jääb nagu 2.7.27-s
    private static void ToleranceChecks()
    {
        var part = Rect("T", 20, 20, 2);
        NestSheet Pair(double secondX)
        {
            var a = new PlacedPart { Part = part, X = 10, Y = 10 }; PartPlacement.Apply(a, 0, false, false);
            var b = new PlacedPart { Part = part, X = secondX, Y = 10 }; PartPlacement.Apply(b, 0, false, false);
            return new NestSheet { Width = 400, Height = 100, PlacedParts = new() { a, b } };
        }
        var on = new NestRules(5, 5, TwinLine: true);
        var off5 = new NestRules(5, 5);
        Check(Math.Abs(on.PairToleranceMm(part, part) - 0.001) < 1e-12 && Math.Abs(off5.PairToleranceMm(part, part) - 0.01) < 1e-12,
            "PairToleranceMm: 0.001 mm between two TwinLine parts, the ordinary 0.01 mm with the switch off (unchanged)");
        Check(new NestRules(5, 5, ToleranceMm: 0.0005, TwinLine: true).PairToleranceMm(part, part) == 0.0005, "a smaller explicit tolerance is kept for TwinLine parts");
        Check(NestValidator.Validate(new[] { Pair(30.125) }, on).Count == 0 && NestValidator.Validate(new[] { Pair(30.1245) }, on).Count == 0
              && NestValidator.Validate(new[] { Pair(30.123) }, on).Any() && NestValidator.Validate(new[] { Pair(30.115) }, on).Any(),
            "TwinLine pair: 0.125 and 0.1245 mm are valid, 0.123 and 0.115 mm are under the beam (a beam is not shortened by 8 %)");
        Check(NestValidator.Validate(new[] { Pair(34.995) }, off5).Count == 0 && NestValidator.Validate(new[] { Pair(34.98) }, off5).Any(),
            "switch off, 5 mm: the 0.01 mm slack of the ordinary rule is unchanged (4.995 valid, 4.98 refused)");
        // Edge margin keeps its own 0.01 mm slack with TwinLine on
        var edge = new NestSheet { Width = 100, Height = 50, PlacedParts = new() { new PlacedPart { Part = part, X = 4.995, Y = 5, Width = 20, Height = 20 } } };
        Check(NestValidator.Validate(new[] { edge }, on).Count == 0, "TwinLine on: the edge margin keeps its 0.01 mm slack (4.995 mm from the edge is valid at a 5 mm margin)");
        // Manual editing uses the same arithmetic as the validator: PairTestGap
        var shape = on.ShapeOf(Pair(30).PlacedParts[0]);
        double manualGap = on.PairTestGap(part, part);
        Check(NestGeometry.Conflicts(shape, 10, 10, shape, 30.115, 10, manualGap) && !NestGeometry.Conflicts(shape, 10, 10, shape, 30.1245, 10, manualGap),
            "manual move check with TwinLine on: 0.115 mm is refused, 0.1245 mm accepted");
    }

    // 1) Kaarjad, pööratud (45°), augud: iga paar peab olema RANGELT ≥ 0,125 mm (mitte "0,115 tolerantsiga") ja lähedal 0,125-le (mitte 5 / 0,25)
    private static async Task CurvedAndRotated(string psExe)
    {
        var ps = new PackingSolverNestingService(exePath: psExe);
        var parts = new[]
        {
            Make("Ketas", 10, 3, Ellipse(30, 30, 30, 30)),
            Make("Ellips", 8, 3, Ellipse(60, 20, 60, 20)),
            Make("Rõngas", 4, 3, Ellipse(40, 40, 40, 40), Ellipse(40, 40, 18, 18)),
            Make("Banaan", 4, 3, Banana(70, 95, 90)),
            Make("Kolmnurk", 6, 3, new List<Point2D> { new(0, 0), new(90, 0), new(30, 70) }),
        };
        var rules = new NestRules(5, 5, true, true, TwinLine: true);
        var outcome = await Nest(ps, parts, new[] { (600.0, 380.0, "600x380") }, rules, step: 45);
        int total = parts.Sum(p => p.Quantity);
        int placed = outcome.Sheets.Sum(s => s.ProducedPartCount);
        double closest = Closest(outcome.Sheets);
        int rotated = outcome.Sheets.Sum(s => s.PlacedParts.Count(p => Math.Abs(p.AngleDegrees % 90) > 1e-6));
        Console.WriteLine($"MEASURE curved: placed {placed}/{total}, removed {outcome.Removed.Count}, sheets {outcome.Sheets.Sum(s => Math.Max(1, s.RepeatCount))}, closest edges {closest:0.######} mm, parts at non-right angles {rotated}");
        Check(placed == total && outcome.Removed.Count == 0, "curved / rotated parts with TwinLine on: all placed, nothing removed by the validator");
        Check(closest >= 0.125 - 1e-6, $"curved / rotated parts: the independently measured closest edges are {closest:0.######} mm – not below the beam 0.125 (strict, no validator tolerance)");
        // 2.7.30 (Jüri 22.10): TwinLine ainult kandilistel detailidel – ka käsitsi sisse lülitatud kaarjas/ümar detail hoiab tavalise vahe (mõõt kuni 3 mm).
        Check(closest >= 3 - 1e-6, $"curved / rotated parts switched on by hand are still not TwinLine parts (2.7.30): no pair within 3 mm (closest {closest:0.######} mm), not the beam");
        Check(rotated > 0, $"the layout really uses rotated placements ({rotated} parts at non-right angles) – the 45° path is covered");
    }

    // 2) Täpne mahtumine: 8 × 125 + 7 × 0,125 = 1000,875 mm. 1000,9 mm lehele mahub 8 reas, 1000,85 mm lehele 7. Korduvad identsed lehed.
    private static async Task ExactFitAndRepeatedSheets(string psExe)
    {
        var ps = new PackingSolverNestingService(exePath: psExe);
        var strip = Rect("Riba", 125, 100, 16); // 125 × 100: only one row fits a 100 mm high sheet at 0° (90° does not fit)
        var rules = new NestRules(5, 0, true, true, TwinLine: true); // the ordinary 5 mm is given and must be ignored
        var fits = await Nest(ps, new[] { strip }, new[] { (1000.9, 100.0, "1000.9") }, rules, seconds: 6);
        int fitSheets = fits.Sheets.Sum(s => Math.Max(1, s.RepeatCount));
        Check(fits.Removed.Count == 0 && fits.Sheets.Sum(s => s.ProducedPartCount) == 16 && fitSheets == 2 && fits.Sheets.All(s => s.PlacedParts.Count == 8),
            $"TwinLine on, sheet 1000.9 mm: 8 × 125 mm + 7 beams (1000.875) fit in a row → 16 parts on {fitSheets} sheets, 8 per sheet (not 7: the spacing is not 0.25 or 5)");
        Check(fits.Sheets.Any(s => s.RepeatCount >= 2) || fits.Sheets.Count == 2,
            $"the two identical sheets are a repeated layout or two layouts (layouts {fits.Sheets.Count}, repeat {string.Join("/", fits.Sheets.Select(s => s.RepeatCount))})");
        double closest = Closest(fits.Sheets);
        Check(closest >= 0.125 - 1e-6 && closest < 0.2, $"repeated / identical sheets: every pair ≥ 0.125 mm and the row is tight ({closest:0.######} mm)");

        var tooNarrow = await Nest(ps, new[] { strip }, new[] { (1000.85, 100.0, "1000.85") }, rules, seconds: 6);
        int narrowSheets = tooNarrow.Sheets.Sum(s => Math.Max(1, s.RepeatCount));
        Check(tooNarrow.Sheets.All(s => s.PlacedParts.Count <= 7) && narrowSheets >= 3 && tooNarrow.Sheets.Sum(s => s.ProducedPartCount) + tooNarrow.Removed.Count == 16,
            $"TwinLine on, sheet 1000.85 mm: 8 parts need 1000.875, so only 7 per sheet → {narrowSheets} sheets (the beam is real)");

        // Sama sheet TwinLine väljas, tavaline vahe 5: 7 reas (nagu 2.7.27)
        var ordinary = await Nest(ps, new[] { strip }, new[] { (1000.9, 100.0, "1000.9") }, new NestRules(5, 0), seconds: 6);
        Check(ordinary.Sheets.All(s => s.PlacedParts.Count <= 7) && ordinary.Sheets.Sum(s => Math.Max(1, s.RepeatCount)) >= 3,
            $"TwinLine off, 5 mm on the same 1000.9 mm sheet: 7 per row, {ordinary.Sheets.Sum(s => Math.Max(1, s.RepeatCount))} sheets – the ordinary rule is untouched");
    }

    // 3) Ketas ruudukujulises augus: radiaalne vahe 0,15 korras, 0,10 liiga väike (TwinLine sees, detail augus lubatud).
    //    (Suur ümar detail ümmarguses augus jääb lahendajal 2.7.27-s ka väljas olekus ilma augu kasutuseta – see on vana käitumine, mitte TwinLine.)
    private static async Task DiscInHoleClearance(string psExe)
    {
        var ps = new PackingSolverNestingService(exePath: psExe);
        var rules = new NestRules(5, 0, true, true, TwinLine: true);
        var frame = Make("Raam", 1, 3, Box(0, 0, 60, 60), Box(10, 10, 40, 40));
        var fitDisc = Make("Ketas", 1, 3, Ellipse(19.85, 19.85, 19.85, 19.85, 180)); // d 39.7 in a 40 mm hole: 0.15 mm each side
        var fit = await Nest(ps, new[] { frame, fitDisc }, new[] { (60.0, 60.0, "raam") }, rules, step: 90, seconds: 6);
        // 2.7.30 (Jüri 22.10): ümar detail ei ole kunagi TwinLine'i detail – raami ja ketta vahel on tavaline vahe, 0,15 mm pilusse ketas ei lähe.
        Check(fit.Sheets.Sum(s => Math.Max(1, s.RepeatCount)) >= 2 || fit.Removed.Count > 0,
            "2.7.30: a round part switched on by hand is not TwinLine – d 39.7 does not go into the 40 mm square hole (ordinary spacing)");
        double c = Closest(fit.Sheets);
        Check(c >= 3 - 1e-6, $"disc and frame: no pair within 3 mm (closest {c:0.######} mm) – the ordinary spacing, not the beam");
        var bigDisc = Make("Ketas", 1, 3, Ellipse(19.95, 19.95, 19.95, 19.95, 180)); // d 39.9: 0.05 mm each side < 0.125
        var tight = await Nest(ps, new[] { frame, bigDisc }, new[] { (60.0, 60.0, "raam") }, rules, step: 90, seconds: 6);
        Check(tight.Sheets.Sum(s => Math.Max(1, s.RepeatCount)) >= 2 || tight.Removed.Count > 0,
            "TwinLine on: a round part d 39.9 does not go into the 40 mm hole (0.05 mm each side < 0.125)");
        Check(tight.Sheets.Count == 0 || Closest(tight.Sheets) >= 0.125 - 1e-6, "…and whatever was placed keeps the beam");
    }

    // 4) Kiire seade 0: TwinLine sees, vahe 0 – ei tohi jätta tühja/vale tulemust vaikides
    private static async Task BeamZero(string psExe)
    {
        var ps = new PackingSolverNestingService(exePath: psExe);
        var rules = new NestRules(5, 0, true, true, TwinLine: true, TwinLineBeamMm: 0);
        var rect = Rect("A", 100, 50, 2);
        var o = await Nest(ps, new[] { rect }, new[] { (400.0, 100.0, "400x100") }, rules, seconds: 4);
        int placed = o.Sheets.Sum(s => s.ProducedPartCount);
        Console.WriteLine($"MEASURE beam 0: beam {rules.BeamMm}, placed {placed}/2, removed {o.Removed.Count}, closest {Closest(o.Sheets):0.######} mm");
        Check(o.Rules != null && o.Rules.BeamMm == 0 && placed + o.Removed.Count == 2, "beam setting 0 with TwinLine on: the spacing is 0 (not 5, not 0.125) and both parts are accounted for");
        Check(o.Sheets.Count > 0 && placed >= 1, "beam setting 0 with TwinLine on: at least one part is placed (the job does not come back empty)");
    }

    // 5) TwinLine väljas: sama paigutus, mis 2.7.27 reegliga – vahe tuleb täpselt tavalisest reeglist (5 / 7,5 / 10), kiirt ei lisata
    private static async Task OffMatchesOrdinaryRuleOnSameLayouts(string psExe)
    {
        var ps = new PackingSolverNestingService(exePath: psExe);
        foreach (double gap in new[] { 5.0, 7.5, 10.0 })
        {
            var parts = new[] { Make("Ketas", 6, 3, Ellipse(30, 30, 30, 30)), Make("Kolmnurk", 4, 3, new List<Point2D> { new(0, 0), new(90, 0), new(30, 70) }), Rect("Plaat", 80, 40, 6) };
            var rules = new NestRules(gap, 5);
            var o = await Nest(ps, parts, new[] { (500.0, 300.0, "500x300") }, rules, step: 90, seconds: 6);
            double c = Closest(o.Sheets, 20);
            Check(rules.EffectiveGap == gap && o.Removed.Count == 0 && c >= gap - 1e-6 && c < gap + 3,
                $"TwinLine off, ordinary {gap} mm: nothing removed, closest {c:0.######} mm ≥ {gap} (no beam added, no 0.25)");
        }
    }
}
