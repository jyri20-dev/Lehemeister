// Nestingu kvaliteet (planeerija tagasiside): dotnet run -c Release --project tests/Nesting.Quality
// Mõõtmine:                                   ... -- measure [nimefilter] [auto | sekundid]
// Automaatse aja kalibreerimine:              ... -- calibrate [sekundid] [nimefilter]
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Windows.Controls;
using System.Windows.Threading;
using FinestSteelCalculator.App.Wpf;
using FinestSteelCalculator.App.Wpf.Models;
using FinestSteelCalculator.App.Wpf.Views;
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Services;
using Nesting.Quality;

// Testarvuti kasutajaprofiili server.json ei tohi teste serverirežiimi lülitada: olematu tee = kohalik režiim.
Environment.SetEnvironmentVariable("CALCULAATOR_SERVER_JSON", System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"calculaator-test-{Guid.NewGuid():N}", "server.json"));
string exe = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../engines/packingsolver", PackingSolverNestingService.ExeName));
if (!File.Exists(exe)) throw new Exception("FAIL: solver missing at " + exe);
if (args.Length > 0 && args[0] == "measure") { await Measure.MainAsync(args, exe); return; }
if (args.Length > 0 && args[0] == "calibrate") { await Calibration.MainAsync(args, exe); return; }

Console.OutputEncoding = System.Text.Encoding.UTF8;
int passed = 0;
void Check(bool condition, string name) { if (!condition) throw new Exception("FAIL: " + name); Console.WriteLine("PASS: " + name); passed++; }
var service = new PackingSolverNestingService(exePath: exe);
var rows = new List<Row>();

// ── D: used length and remnant of a sheet ───────────────────────────────────────────────────────────
{
    PlacedPart At(Part p, double x, double y, double angle = 0) { var pp = new PlacedPart { Part = p, X = x, Y = y }; PartPlacement.Apply(pp, angle, false, false); return pp; }
    var panel = Scenarios.P520(1);
    var landscape = new NestSheet { Width = 3000, Height = 1500, PlacedParts = { At(panel, 10, 10, 90), At(panel, 535, 10, 90) } };
    var r = SheetRemnant.Of(landscape, 5);
    Check(r.AlongX && Math.Abs(r.UsedLength - 1060) < 1e-9 && Math.Abs(r.Width - 1940) < 1e-9 && r.Height == 1500
          && Math.Abs(r.UsedArea - 1060 * 1500) < 1e-6 && r.Text == "Jääk 1940×1500 mm",
        $"landscape sheet: two upright panels use 1060 mm (farthest edge 1055 + gap 5), remnant 1940×1500 ({r.Text})");
    var portrait = new NestSheet { Width = 1500, Height = 3000, PlacedParts = { At(panel, 10, 10) } };
    r = SheetRemnant.Of(portrait, 5);
    Check(!r.AlongX && Math.Abs(r.UsedLength - 535) < 1e-9 && r.Width == 1500 && Math.Abs(r.Height - 2465) < 1e-9,
        $"portrait sheet: the strip runs along Y ({r.Text})");
    Check(SheetRemnant.Of(new NestSheet { Width = 3000, Height = 1500 }, 5) is { UsedLength: 0, Width: 3000 }
          && SheetRemnant.Of(new NestSheet { Width = 1000, Height = 500, PlacedParts = { At(Scenarios.P520(1), 10, -30) } }, 5).Text == "Jääki pole",
        "empty sheet: whole sheet is left; full sheet: no remnant (used length capped at the sheet)");
    var sheets = new List<NestSheet> { landscape, new() { Width = 3000, Height = 1500, PlacedParts = { At(panel, 10, 10, 90) } } };
    Check(SheetRemnant.TailIndex(sheets, 5) == 1 && SheetRemnant.TailIndex(Array.Empty<NestSheet>(), 5) == -1, "the least used sheet is the one the remnant is cut from");
}

// ── C: size-aware automatic time ────────────────────────────────────────────────────────────────────
{
    var one = new[] { (3000.0, 1500.0, "leht") };
    var rules = new NestRules(5, 10);
    // (Jüri 02.11: symmetry = false counts every orientation as before the symmetry folding – the calibration below was measured with all of them.)
    PackingSolverNestingService.GroupSize Size(int step, Part[] parts, bool symmetry = true) => PackingSolverNestingService.SizeOf(parts, one, rules, step, symmetry: symmetry);
    double Auto(int step, Part[] parts, bool symmetry = true) => PackingSolverNestingService.AutoTimeLimitSeconds(Size(step, parts, symmetry));
    double Old(params Part[] parts) => Math.Clamp(3 + parts.Sum(p => p.Quantity) * 0.05, 3, 60);
    var panels = new[] { Scenarios.P520(14), Scenarios.P640(9) };
    var flanges12 = Enumerable.Range(0, 12).Select(i => Shapes.Flange(120 + i * 10, 4)).ToArray();
    var flanges60 = Enumerable.Range(0, 60).Select(i => Shapes.Flange(80 + i * 2, 4)).ToArray();
    var rnd = new Random(7);
    var stars = Enumerable.Range(0, 30).Select(_ => Shapes.Star(rnd, 5)).ToArray();
    var mix = new[] { Shapes.Tri(300), Shapes.L(300), Shapes.Plate(150), Shapes.Disc(150) };
    var tiny = new[] { new Part { Name = "r", WidthMm = 100, HeightMm = 50, Quantity = 5 } };
    var jobs = new[] { panels, flanges12, flanges60, stars, mix, tiny };
    Check(jobs.All(j => Auto(1, j) >= Old(j) && Auto(1, j) <= 60), "automatic budget is never shorter than 3 s + 0.05 s/part and at most 60 s per group");
    var size = Size(1, flanges12, symmetry: false);
    Check(size is { Instances: 48, Types: 12, Vertices: 12 * 720, Orientations: 48, RepeatCandidates: 0 } && size.Sheets > 1,
        $"group size: 48 flanges, 12 types, {size.Vertices} vertices, {size.Orientations} orientations, {size.Sheets:0.0} sheets by box");
    var panelSize = Size(90, panels);
    Check(panelSize is { Orientations: 8, RepeatCandidates: 2 } && Math.Abs(panelSize.Sheets - (14 * 1400 * 520 + 9 * 1400 * 640) / (2980.0 * 1480)) < 1e-9,
        $"panels: 8 orientations, both widths can fill a sheet alone, {panelSize.Sheets:0.0} sheets by box");
    Check(Size(1, stars).Orientations > 300 && Auto(1, stars) == 60 && Old(stars) < 12,
        $"30 star-shaped types (first layout ≈20 s) get {Auto(1, stars):0} s (was {Old(stars):0.0} s, no layout at all)");
    Check(Auto(1, flanges60, false) >= 45 && Auto(1, flanges12, false) >= Old(flanges12) + 8,
        $"complex parts get more time: 60 flange types ×4 {Auto(1, flanges60, false):0.0} s (was {Old(flanges60):0.0} s), 12 types ×4 {Auto(1, flanges12, false):0.0} s (was {Old(flanges12):0.0} s)");
    // Jüri 02.11: a flange with 4 bolt holes looks the same at 0/90/180/270° (rot8 mirror): the solver gets 1 orientation of each, not 4, and the budget
    // follows (measured with the folding: 48 → 12 orientations, 16.3 → 12.7 s; 60 types 60 → 46 s).
    var folded = Size(1, flanges12);
    Check(folded.Orientations == 12 && Auto(1, flanges12) < Auto(1, flanges12, false) && Auto(1, flanges12) >= Old(flanges12) + 5 && Auto(1, flanges60) >= 45,
        $"symmetry folding: 12 flange types {size.Orientations} → {folded.Orientations} orientations, {Auto(1, flanges12, false):0.0} → {Auto(1, flanges12):0.0} s; 60 types {Auto(1, flanges60):0.0} s");
    Check(Auto(90, panels) >= Old(panels) + 8, $"few large panels get time for the repeated-sheet variant: {Auto(90, panels):0.0} s (was {Old(panels):0.0} s)");
    Check(Auto(90, tiny) <= 6, $"a trivial job keeps a short budget ({Auto(90, tiny):0.0} s)");
    var baseSize = new PackingSolverNestingService.GroupSize(100, 5, 500, 20, 3, 0);
    double t0 = PackingSolverNestingService.AutoTimeLimitSeconds(baseSize);
    Check(PackingSolverNestingService.AutoTimeLimitSeconds(baseSize with { Instances = 200 }) > t0
          && PackingSolverNestingService.AutoTimeLimitSeconds(baseSize with { Orientations = 60 }) > t0
          && PackingSolverNestingService.AutoTimeLimitSeconds(baseSize with { Vertices = 20000 }) > t0
          && PackingSolverNestingService.AutoTimeLimitSeconds(baseSize with { Sheets = 10 }) > t0
          && PackingSolverNestingService.AutoTimeLimitSeconds(baseSize with { RepeatCandidates = 2 }) > t0
          && PackingSolverNestingService.AutoTimeLimitSeconds(baseSize with { Instances = 100000, Orientations = 10000, Vertices = 1000000 }) == 60,
        "budget grows with copies, orientations, vertices, sheets to fill and repeated-sheet candidates, and stops at 60 s");
}

// ── A, B, D: the planner's job (3000×1500, gap 5, margin 10, panels 1400×520 and 1400×640 with tabs/notches) ───────
// Before = fa18db3 with automatic time, measured once with these scenarios (README, "Nestingu kvaliteet", table "enne"):
// sheets and the least used sheet's used length.
var before = new Dictionary<string, (int Sheets, double LastUsed)>
{
    ["paneelid 14×520 + 9×640, 90°"] = (5, 2590), ["paneelid 14×520 + 9×640, 1°"] = (5, 2590), ["paneelid 7×520 + 5×640, 90°"] = (3, 1585),
    ["paneelid 23×520, 90°"] = (5, 1585), ["paneelid 23×520, 1°"] = (5, 1585), ["paneelid 12×520 + 12×500, 90°"] = (5, 2030),
    ["paneelid 14×520 + 9×640, ainult 0/180°"] = (6, 2820),
    ["segu 4×40, 1°, 3000×1500"] = (1, 3000), ["äärikud 12 tüüpi × 4, 1°"] = (2, 2131),
};
// Least possible used length of the last sheet (bounding boxes side by side, margin + widths + gaps + cut gap).
double Upright(params double[] widths) => 10 + widths.Sum() + 5 * (widths.Length - 1) + 5;
var minimal = new Dictionary<string, double>
{
    ["paneelid 14×520 + 9×640, 90°"] = Upright(520, 520, 520), ["paneelid 14×520 + 9×640, 1°"] = Upright(520, 520, 520),
    ["paneelid 7×520 + 5×640, 90°"] = Upright(520, 520), ["paneelid 23×520, 90°"] = Upright(520, 520, 520),
    ["paneelid 23×520, 1°"] = Upright(520, 520, 520), ["paneelid 12×520 + 12×500, 90°"] = Upright(500, 500, 500, 500) + 60,
    ["paneelid 14×520 + 9×640, ainult 0/180°"] = 10 + 1400 + 5 + 1400 + 5,
};
var results = new Dictionary<string, (NestOutcome Outcome, Row Row, List<NestProgress> Seen)>();
foreach (var sc in Scenarios.Planner.Concat(Scenarios.Mixed.Where(m => before.ContainsKey(m.Name))))
{
    var parts = sc.Parts();
    var seen = new List<NestProgress>();
    var sw = Stopwatch.StartNew();
    double first = -1;
    var outcome = await service.NestAsync(new NestRequest(parts, new[] { (sc.SheetW, sc.SheetH, "leht") }, sc.Rules, sc.Step),
        new SyncProgress<NestProgress>(p => { seen.Add(p); if (first < 0 && p.LayoutChanged && p.Sheets.Count > 0) first = sw.Elapsed.TotalSeconds; }),
        CancellationToken.None, CancellationToken.None);
    var row = Row.Of(sc.Name, "pärast", outcome.Sheets, parts.Sum(p => p.Quantity), sc.Gap, first, sw.Elapsed.TotalSeconds,
        NestValidator.Validate(outcome.Sheets, sc.Rules).Count == 0) with { Note = outcome.Stage };
    rows.Add(row);
    results[sc.Name] = (outcome, row, seen);
    var (sheetsBefore, usedBefore) = before[sc.Name];
    Check(row.Valid && row.Placed == row.Required && outcome.Removed.Count == 0 && outcome.Skipped.Count == 0,
        $"{sc.Name}: all {row.Required} parts placed and valid");
    Check(seen.Where(p => p.LayoutChanged).All(p => NestValidator.Validate(p.Sheets, sc.Rules).Count == 0) && first >= 0 && first < row.Total,
        $"{sc.Name}: every reported layout is valid, first after {first:0.0} s of {row.Total:0.0} s");
    Check(row.Sheets <= sheetsBefore, $"{sc.Name}: {row.Sheets} sheets (before {sheetsBefore})");
    // A homogeneous variant may leave up to the tie share (2 % of the sheet length) more on the last sheet.
    double tie = outcome.Stage.Contains("kordulehed") ? service.TailTieShare * sc.SheetW : 0;
    Check(row.LastUsed <= usedBefore + tie + 0.5 && (!minimal.TryGetValue(sc.Name, out var least) || row.LastUsed <= least + 0.5),
        $"{sc.Name}: last sheet uses {row.LastUsed:0} mm (before {usedBefore:0} mm" + (minimal.TryGetValue(sc.Name, out least) ? $", at most {least:0} mm)" : ")"));
    // The least used sheet is shown last, and the outcome reports every sheet's remnant.
    var remnants = outcome.Remnants;
    Check(remnants.Count == outcome.Sheets.Count && Math.Abs(remnants[^1].UsedLength - row.LastUsed) < 1e-6
          && outcome.Stage.Contains("jääk") && seen.Where(p => p.LayoutChanged && p.Sheets.Count > 0).SkipLast(1).All(p => p.Stage.Contains("jääk")),
        $"{sc.Name}: last sheet shown last, remnant reported ({remnants[^1].Text}; stage '{outcome.Stage}')");
    Console.WriteLine("  " + row.Markdown);
}
{
    var (panels, _, _) = results["paneelid 14×520 + 9×640, 90°"];
    var (grain, grainRow, _) = results["paneelid 14×520 + 9×640, ainult 0/180°"];
    // At 0/180° a sheet holds 4 panels (2 × 2); every sheet with 5 has upright ones.
    var five = panels.Sheets.Where(s => s.PlacedParts.Count == 5).ToList();
    Check(five.Sum(s => s.RepeatCount) >= 4 && five.All(s => s.PlacedParts.Count(pp => pp.AngleDegrees is 90 or 270) >= 3),
        $"upright rotation used where it lets 5 panels fit on a sheet ({five.Sum(s => s.RepeatCount)} sheets with 5; at 0/180° only 4 fit)");
    Check(grain.Sheets.SelectMany(s => s.PlacedParts).All(pp => pp.AngleDegrees is 0 or 180) && grainRow.Sheets > panels.Sheets.Sum(s => s.RepeatCount),
        $"with only 0/180° allowed no panel is upright and it takes {grainRow.Sheets} sheets instead of {panels.Sheets.Sum(s => s.RepeatCount)}");
    var (single, singleRow, _) = results["paneelid 23×520, 90°"];
    Check(single.Sheets.Any(s => s.RepeatCount >= 2 && s.PlacedParts.Count == 5) && singleRow.Sheets == 5 && singleRow.Layouts == 2,
        $"one part type: the full sheet is one repeated layout ({singleRow.Repeats}), no extra sheet");
    var (two, twoRow, _) = results["paneelid 12×520 + 12×500, 90°"];
    Check(twoRow.Sheets == 5 && two.Sheets.Count(s => s.RepeatCount >= 2) >= 2 && twoRow.Layouts <= 3 && two.Stage.Contains("kordulehed"),
        $"two part types: homogeneous repeated sheets when they cost no extra sheet ({twoRow.Repeats}, before 4 layouts)");
}

// ── 2.7.27: one sheet less through the save-sheet search (Jüri 07.10.2026, TB Works: 15 sheets where 14 exist) ──────────
// Synthetic job with round sizes (Scenarios.SaveSheet). Review 1: the first version of this check passed without the new code
// (the main search had found the fewer sheets itself under load). Now the main search ends soon after it stops improving
// (patience 2 s), with 20 sheets and a sparse last one, and the check is on the save-sheet search itself: it runs on that
// layout and gives one sheet less (on a faster PC the main search may already give 19: then the result must still be ≤ 19 and
// never more than the main search's). The same request without the save-sheet search (SaveSheetSearch = false: Jüri's sparse-sheet
// pass instead) must not need fewer sheets. The whole group stays within its automatic stretch (twice the automatic budget).
{
    var sc = Scenarios.SaveSheet;
    var sheetsOf = new[] { (sc.SheetW, sc.SheetH, "leht") };
    async Task<(NestOutcome Outcome, Row Row, List<string> Lines)> SaveSheetRun(bool saveSheetSearch)
    {
        var parts = sc.Parts();
        var sw = Stopwatch.StartNew();
        double first = -1;
        var lines = new List<string>();
        var svc = new PackingSolverNestingService(exePath: exe) { SaveSheetSearch = saveSheetSearch };
        var outcome = await svc.NestAsync(new NestRequest(parts, sheetsOf, sc.Rules, sc.Step, PatienceSeconds: 2) { Diagnostics = l => { lock (lines) lines.Add(l); } },
            new SyncProgress<NestProgress>(p => { if (first < 0 && p.LayoutChanged && p.Sheets.Count > 0) first = sw.Elapsed.TotalSeconds; }),
            CancellationToken.None, CancellationToken.None);
        var row = Row.Of(sc.Name, saveSheetSearch ? "pärast" : "pärast, lehe säästmise otsing väljas", outcome.Sheets, parts.Sum(p => p.Quantity), sc.Gap,
            first, sw.Elapsed.TotalSeconds, NestValidator.Validate(outcome.Sheets, sc.Rules).Count == 0) with { Note = outcome.Stage };
        rows.Add(row);
        Console.WriteLine("  " + row.Markdown);
        lock (lines) return (outcome, row, lines.ToList());
    }
    int SheetsIn(string? line, string pattern)
    {
        var m = line == null ? null : System.Text.RegularExpressions.Regex.Match(line, pattern);
        return m is { Success: true } ? int.Parse(m.Groups[1].Value) : -1;
    }
    double stretch = 2 * PackingSolverNestingService.AutoTimeLimitSeconds(PackingSolverNestingService.SizeOf(sc.Parts(), sheetsOf, sc.Rules, sc.Step));
    var (outcome, row, lines) = await SaveSheetRun(true);
    string? started = lines.FirstOrDefault(l => l.StartsWith("save sheet:", StringComparison.Ordinal) && l.Contains("last sheet sparse"));
    string? accepted = lines.FirstOrDefault(l => l.StartsWith("save sheet:", StringComparison.Ordinal) && l.EndsWith("sheets accepted", StringComparison.Ordinal));
    int mainSheets = SheetsIn(started, @"^save sheet: (\d+) sheets"), savedSheets = SheetsIn(accepted, @"-> (\d+) sheets accepted");
    Check(row.Valid && row.Placed == row.Required && outcome.Removed.Count == 0 && outcome.Skipped.Count == 0,
        $"{sc.Name}: all {row.Required} parts placed and valid");
    // 2.7.27 integrator: robust on a faster PC – the main search may reach 19 itself (then the save-sheet search has nothing to save or
    // does not start); what must hold is: the result is at most the fewest sheets known for this job (19), never more than the main search
    // gave, and an accepted save-sheet layout is fewer sheets than the main search's and is what the job returns. On a PC where the main
    // search stays at 20 (every run on 08.10.2026) this still needs the save-sheet search to save the sheet.
    const int fewestKnown = 19;
    Check(row.Sheets <= fewestKnown && (mainSheets < 0 || row.Sheets <= mainSheets) && (savedSheets < 0 || savedSheets < mainSheets && row.Sheets <= savedSheets),
        $"{sc.Name}: {row.Sheets} sheets ≤ {fewestKnown} and ≤ the main search's {(mainSheets > 0 ? mainSheets.ToString(System.Globalization.CultureInfo.InvariantCulture) : "result (no save-sheet search started)")} "
        + $"({accepted ?? lines.LastOrDefault(l => l.StartsWith("save sheet:", StringComparison.Ordinal)) ?? "no save-sheet search"})");
    Check(row.Total <= stretch + 5, $"{sc.Name}: done within the automatic stretch ({row.Total:0.0} s of {stretch:0.0} s)");
    var (_, withoutRow, withoutLines) = await SaveSheetRun(false);
    Check(withoutRow.Valid && withoutRow.Placed == withoutRow.Required && !withoutLines.Any(l => l.StartsWith("save sheet:", StringComparison.Ordinal))
          && withoutRow.Sheets >= row.Sheets,
        $"{sc.Name}: without the save-sheet search {withoutRow.Sheets} sheets, last sheet {withoutRow.LastUsed:0} mm, {withoutRow.Total:0.0} s "
        + $"(with it: {row.Sheets} sheets, last sheet {row.LastUsed:0} mm, {row.Total:0.0} s)");
}

// ── E: repeat one mixed layout exactly as often as both quantities allow ────────────────────────────
// A mixed two-part program can be cut five times without changing either ordered quantity or stock usage.
{
    var pair = new[]
    {
        new Part { Name = "A", WidthMm = 720, HeightMm = 1400, MaterialKey = "S355", ThicknessMm = 3, Quantity = 5 },
        new Part { Name = "B", WidthMm = 720, HeightMm = 1400, MaterialKey = "S355", ThicknessMm = 3, Quantity = 5 }
    };
    var rules = new NestRules(5, 10);
    var repeated = await service.NestAsync(new NestRequest(pair, new[] { (1500.0, 1500.0, "leht") }, rules, 90, 15),
        null, CancellationToken.None, CancellationToken.None);
    Check(repeated.Sheets.Count == 1 && repeated.Sheets[0].RepeatCount == 5
          && repeated.Sheets[0].PlacedParts.Count == 2 && repeated.Sheets.Sum(s => s.ProducedPartCount) == 10
          && pair.All(p => repeated.Sheets.Sum(s => s.PlacedParts.Count(pp => pp.Part.Id == p.Id) * s.RepeatCount) == p.Quantity)
          && NestValidator.Validate(repeated.Sheets, rules).Count == 0,
        "two different part types share one validated layout cut five times; each quantity stays exact");
}

// ── B: anytime, stop and cancel with the homogeneous variant ────────────────────────────────────────
{
    var sc = Scenarios.Planner.Single(s => s.Name == "paneelid 12×520 + 12×500, 90°");
    using var stopCts = new CancellationTokenSource();
    var sw = Stopwatch.StartNew();
    double first = -1, stopAt = -1;
    stopCts.Token.Register(() => stopAt = sw.Elapsed.TotalSeconds);
    var outcome = await service.NestAsync(new NestRequest(sc.Parts(), new[] { (3000.0, 1500.0, "leht") }, sc.Rules, 90, 60, UseFullTime: true),
        new SyncProgress<NestProgress>(p => { if (first < 0 && p.LayoutChanged) { first = sw.Elapsed.TotalSeconds; stopCts.CancelAfter(1500); } }),
        stopCts.Token, CancellationToken.None);
    double end = sw.Elapsed.TotalSeconds;
    Check(outcome.Stopped && end - stopAt < 3 && outcome.Sheets.Sum(s => s.ProducedPartCount) == 24 && NestValidator.Validate(outcome.Sheets, sc.Rules).Count == 0,
        $"stop 1.5 s after the first layout returns the best valid layout within 3 s ({end - stopAt:0.00} s)");
    using var cancelCts = new CancellationTokenSource(TimeSpan.FromSeconds(2.5));
    sw.Restart();
    try
    {
        await service.NestAsync(new NestRequest(sc.Parts(), new[] { (3000.0, 1500.0, "leht") }, sc.Rules, 90, 60, UseFullTime: true), null, CancellationToken.None, cancelCts.Token);
        Check(false, "cancel abandons the job");
    }
    catch (OperationCanceledException) { Check(sw.Elapsed.TotalSeconds < 6, $"cancel abandons the job at once ({sw.Elapsed.TotalSeconds:0.0} s)"); }
    sw.Restart();
    var timed = await service.NestAsync(new NestRequest(sc.Parts(), new[] { (3000.0, 1500.0, "leht") }, sc.Rules, 90, 6, UseFullTime: true), null, CancellationToken.None, CancellationToken.None);
    Check(sw.Elapsed.TotalSeconds < 6 + 3 && timed.Sheets.Sum(s => s.ProducedPartCount) == 24, $"a 6 s budget holds with the homogeneous variant ({sw.Elapsed.TotalSeconds:0.0} s)");
}

// ── B: the mixed search keeps the whole budget until it has a layout ────────────────────────────────
{
    // With repeated-sheet candidates the mixed search normally ends at MixedShare of the group's budget so the variant
    // gets the rest; that is only a soft limit. 1200 mixed parts (3 candidates) need ≈ 2–3 s for their first layout. The
    // share is cut to 2 % (0.5 s) so the case does not depend on machine speed: the first layout must still come.
    var parts = new[] { Shapes.Tri(300), Shapes.L(300), Shapes.Plate(300), Shapes.Disc(300) };
    var rules = new NestRules(5, 5);
    var shortShare = new PackingSolverNestingService(exePath: exe) { MixedShare = 0.02 };
    var sw = Stopwatch.StartNew();
    double first = -1;
    var outcome = await shortShare.NestAsync(new NestRequest(parts, new[] { (3000.0, 1500.0, "leht") }, rules, 1, 12, UseFullTime: true),
        new SyncProgress<NestProgress>(p => { if (first < 0 && p.LayoutChanged && p.Sheets.Count > 0) first = sw.Elapsed.TotalSeconds; }),
        CancellationToken.None, CancellationToken.None);
    double total = sw.Elapsed.TotalSeconds;
    Check(outcome.Sheets.Sum(s => s.ProducedPartCount) == 1200 && outcome.Skipped.Count == 0 && outcome.Removed.Count == 0
          && NestValidator.Validate(outcome.Sheets, rules).Count == 0 && total < 12 + 3,
        $"full time 12 s, mixed share 0.5 s: the first layout still comes ({first:0.0} s), all 1200 parts placed in {total:0.0} s ({outcome.Stage})");
}

// ── B: which layout wins, and when the homogeneous variant is not tried ─────────────────────────────
{
    var type = typeof(PackingSolverNestingService);
    var scoreType = type.GetNestedType("Score", BindingFlags.NonPublic)!;
    object Score(int layouts, double sheets, double tailMm) => Activator.CreateInstance(scoreType, 24, sheets * 3000 * 1500, tailMm * 1500, layouts)!;
    bool Better(object a, object b) => (bool)type.GetMethod("Better", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, new[] { a, b, 0.02 * 3000 * 1500 })!;
    bool MayWin(object mixed, double sheets, double tailMm, int layouts)
        => (bool)type.GetMethod("VariantMayWin", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, new[] { mixed, sheets * 3000 * 1500, tailMm * 1500, layouts, 0.02 * 3000 * 1500 })!;
    // Sheet 3000×1500: the tie on the last sheet is 60 mm.
    Check(!Better(Score(4, 5, 2030), Score(3, 5, 2070)) && Better(Score(3, 5, 2070), Score(4, 5, 2030)),
        "a last sheet up to 60 mm longer is accepted for fewer layouts (12×520 + 12×500: 3 programs instead of 4)");
    Check(Better(Score(3, 5, 2590), Score(3, 5, 2635)) && !Better(Score(3, 5, 2635), Score(3, 5, 2590)),
        "at as many layouts the shorter last sheet wins, also within the 60 mm tie (two sheet sizes: 2590 mm stays, not 2635 mm)");
    Check(!Better(Score(3, 5, 2590), Score(3, 5, 2590)) && Better(Score(3, 5, 1500), Score(2, 5, 1600)) && Better(Score(5, 4, 2990), Score(1, 5, 500)),
        "a complete tie is not better (the variant with repeated sheets then wins); beyond the tie the last sheet decides; fewer sheets first");
    var mixed = Score(4, 5, 2030);
    Check(MayWin(mixed, 4, 2800, 3), "variant tried when it may need fewer sheets, whatever its last-sheet bound");
    Check(MayWin(mixed, 5, 1500, 5), "variant tried at the same sheets when its last sheet may be more than 60 mm shorter, even with more layouts");
    Check(MayWin(mixed, 5, 2000, 3) && !MayWin(mixed, 5, 2000, 4),
        "within the tie the variant is tried only when it may need fewer layouts");
    Check(!MayWin(mixed, 5, 2200, 1) && !MayWin(mixed, 6, 500, 1), "variant not tried when its last sheet or its sheets must cost more");
}

// ── A: several sheet sizes: the last sheet is packed again on its own ────────────────────────────────
{
    var rules = new NestRules(5, 10);
    var parts = new[] { Scenarios.P520(7), Scenarios.P640(5) };
    var outcome = await service.NestAsync(new NestRequest(parts, new[] { (3000.0, 1500.0, "3000×1500"), (2500.0, 1250.0, "2500×1250") }, rules, 90),
        null, CancellationToken.None, CancellationToken.None);
    var tail = outcome.Remnants[^1];
    Check(outcome.Sheets.Sum(s => s.ProducedPartCount) == 12 && NestValidator.Validate(outcome.Sheets, rules).Count == 0 && outcome.Remnants.All(r => r.UsedArea >= tail.UsedArea),
        $"two sheet sizes: all placed and valid, the least used sheet is last ({tail.UsedLength:0} mm, {tail.Text})");

    // The packing step itself: a last sheet whose two upright panels stand 1590 mm apart is packed again to 1060 mm.
    var panel = Scenarios.P520(7);
    PlacedPart At(double x) { var pp = new PlacedPart { Part = panel, X = x, Y = 10 }; PartPlacement.Apply(pp, 90, false, false); return pp; }
    var full = new NestSheet { Width = 3000, Height = 1500, PlacedParts = { At(10), At(535), At(1060), At(1585), At(2110) } };
    var spread = new NestSheet { Width = 3000, Height = 1500, RepeatCount = 1, SheetName = "hõre", PlacedParts = { At(10), At(1600) } };
    var type = typeof(PackingSolverNestingService);
    var itemType = type.GetNestedType("ItemType", BindingFlags.NonPublic)!;
    var items = (System.Collections.IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(itemType))!;
    var rings = PartPlacement.Shape(panel, 0, false, false, rules.TrueShape, PartPlacement.HolesOpen(panel, rules.UseHoles)).Rings.Select(r => r.ToList()).ToList();
    items.Add(Activator.CreateInstance(itemType, panel, rings, (IReadOnlyList<int>)new[] { 0, 90, 180, 270 }, false));
    var input = new List<NestSheet> { full, spread };
    Check(NestValidator.Validate(input, rules).Count == 0 && Math.Abs(SheetRemnant.Of(spread, 5).UsedLength - 2125) < 1e-6, "hand-made layout: valid, last sheet uses 2125 mm");
    var twoSizes = new[] { (3000.0, 1500.0, "3000×1500"), (2500.0, 1250.0, "2500×1250") };
    // What the solver runs of one job share (diagnostics sink, memory limit).
    var context = Activator.CreateInstance(type.GetNestedType("RunContext", BindingFlags.NonPublic)!, new NestRequest(parts, twoSizes, rules, 90), service)!;
    var repack = (Task<List<NestSheet>?>)type.GetMethod("CompactTailAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(service,
        new object[] { input, items, twoSizes, rules, 20.0, context, CancellationToken.None, CancellationToken.None })!;
    var packed = await repack;
    double packedUsed = packed == null ? double.NaN : SheetRemnant.Of(packed[^1], 5).UsedLength;
    Check(packed is [var first, var last] && ReferenceEquals(first, full) && last.PlacedParts.Count == 2 && last.SheetName == "hõre"
          && packedUsed <= 1060 + 0.5 && NestValidator.Validate(packed, rules).Count == 0,
        $"the least used sheet is packed again on its own: 2125 → {packedUsed:0} mm (two upright panels need 1060 mm)");
}

// ── E: manual edits after a nest use the rules the nest was built with ──────────────────────────────
Exception? failure = null;
var sta = new Thread(() => { try { ManualEdits(); } catch (Exception ex) { failure = ex; } });
sta.SetApartmentState(ApartmentState.STA);
sta.Start();
sta.Join();
if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();

Console.WriteLine();
Console.WriteLine(Row.Header);
Console.WriteLine("|---|---|---|---|---|---|---|---|---|");
foreach (var row in rows) Console.WriteLine(row.Markdown);
Console.WriteLine($"Nesting quality: {passed} checks passed.");

void ManualEdits()
{
    SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
    var app = new App();
    app.InitializeComponent();
    // 2.7.17: WPF kutsub OnStartup-i ja avab StartupUri peaakna kohe, kui dispetšerit esimest korda pumbatakse – seni ilmus komplekti
    // ajaks päris peaaken kasutaja ekraanile. Seda akent komplekt ei vaja (sama võte mis Ui.Smoke-is).
    app.Startup += (_, _) => typeof(System.Windows.Application).GetField("_startupUri", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(app, null);
    // Nestingu leht kirjutab app.log-i jooksu ploki ja ebaõnnestunud jooksu tõendid logide kausta: ajutine kaust, mitte kasutaja oma.
    string logDir = Path.Combine(Path.GetTempPath(), $"calculaator-quality-log-{Environment.ProcessId}-{Guid.NewGuid():N}");
    AppLogger.SetLogDirectory(logDir);
    T Field<T>(object target, string name) where T : class
        => (target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(target) as T)!;
    void SetField(object target, string name, object? value) => target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(target, value);
    object? Call(object target, string method, params object?[] args)
        => target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(target, args);
    void PumpUntil(Func<bool> done, double seconds)
    {
        var sw = Stopwatch.StartNew();
        while (!done() && sw.Elapsed.TotalSeconds < seconds)
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);
            Thread.Sleep(20);
        }
    }

    SharedState.Settings.TrueShapeNesting = true;
    SharedState.Settings.UseHoleNesting = false;
    SharedState.CalcRows.Clear();
    var panel = Scenarios.P520(3);
    SharedState.CalcRows.Add(new CalcRowItem { Name = panel.Name, Quantity = 3, Thickness = 3, MaterialKey = "S355", Outlines = panel.Outlines });
    // 25.09: nesting itself needs only a known thickness (row thickness or the Calculation selection); the machine,
    // material group and grade are export requirements (TryEnsureExportReady) and are kept selected for the export steps
    SharedState.Machines = new List<MachineConfig> { new MachineConfig { Id = "quality", Name = "Quality" } };
    SharedState.SelectedMachineId = "quality";
    SharedState.SelectedMaterialGroup = "S355";
    SharedState.SelectedMaterialMark = "S355J2";
    SharedState.SelectedThicknessMm = 3;
    var page = new NestPage(new PackingSolverNestingService(exePath: exe));
    SetField(page, "_activeNestLogFile", Path.Combine(Path.GetTempPath(), $"nesting_quality_{Guid.NewGuid():N}.log"));
    var gapBox = (TextBox)page.FindName("TxtGap");
    var anglesBox = (TextBox)page.FindName("TxtAllowedAngles");
    var mirror = (CheckBox)page.FindName("ChkAllowMirror");
    var status = (TextBlock)page.FindName("TxtStatus");
    ((TextBox)page.FindName("TxtSheetW")).Text = "3000";
    ((TextBox)page.FindName("TxtSheetH")).Text = "1500";
    ((TextBox)page.FindName("TxtMargin")).Text = "10";
    gapBox.Text = "5";
    anglesBox.Text = "";
    mirror.IsChecked = false;
    bool Busy() => (bool)page.GetType().GetField("_isBusy", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;
    IReadOnlyList<NestSheet> Sheets() => Field<IReadOnlyList<NestSheet>>(page, "_sheets");
    NestRules? LayoutRules() => page.GetType().GetField("_layoutRules", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page) as NestRules;
    void Build()
    {
        // The machine list can be replaced by a pending async config load (MainWindow.LoadSharedConfigAsync from an
        // earlier section) while the dispatcher is pumped; the selected machine is restored for the export checks below.
        if (!SharedState.Machines.Any(m => m.Id == "quality"))
            SharedState.Machines = SharedState.Machines.Append(new MachineConfig { Id = "quality", Name = "Quality" }).ToList();
        SharedState.SelectedMachineId = "quality";
        SharedState.SelectedMaterialGroup = "S355";
        SharedState.SelectedMaterialMark = "S355J2";
        SharedState.SelectedThicknessMm = 3;
        Call(page, "BtnBuildNest_Click", null, null);
        PumpUntil(() => !Busy(), 120);
        PumpUntil(() => false, 0.3);
    }

    Build();
    var sheets = Sheets();
    Check(sheets.Count == 1 && sheets[0].PlacedParts.Count == 3 && LayoutRules() is { Gap: 5, Margin: 10 },
        $"page nest: 3 panels on one sheet, layout rules gap 5 / margin 10 stored ({status.Text})");
    Check(status.Text.Contains("jääk") && status.Text.Contains("kasutatud"), $"status line names the remnant: {status.Text}");
    var cards = ((ListBox)page.FindName("SheetsList")).ItemsSource!.Cast<object>().ToList();
    string cardText = (string)cards[0].GetType().GetProperty("RemnantText")!.GetValue(cards[0])!;
    // Kiri v2: kaardil „Jääk X m²” (praak % on kaardi suures reas, täituvust ega „ilma jäägita” enam pole).
    Check(cardText.StartsWith("Jääk") && !cardText.Contains("ilma jäägita"), $"sheet list shows the remnant: {cardText}");

    // Fields changed after the nest: gap 200, angles 0 only, mirror allowed. The layout's own rules still apply.
    gapBox.Text = "200";
    anglesBox.Text = "0";
    mirror.IsChecked = true;
    var right = sheets[0].PlacedParts.MaxBy(p => p.X)!;
    SetField(page, "_selected", right);
    double x0 = right.X;
    Call(page, "MoveSelectedBy", 1.0, 0.0);
    Check(Math.Abs(right.X - (x0 + 1)) < 1e-9, "moving a part away from its neighbour is checked with the nest's 5 mm gap, not the typed 200 mm");
    Call(page, "MoveSelectedBy", -100.0, 0.0);
    Check(Math.Abs(right.X - (x0 + 1)) < 1e-9, "moving onto the neighbour is refused");
    Call(page, "MoveSelectedBy", 100.0, 0.0);
    Check(Math.Abs(right.X - (x0 + 101)) < 1e-9 && NestValidator.Validate(sheets, LayoutRules()!).Count == 0, "moved 100 mm into the free end of the sheet, still valid");
    bool mirrored = (bool)Call(page, "ApplyManualTransform", right, right.AngleDegrees, true, "Peegeldamine")!;
    Check(!mirrored && !right.MirrorX && status.Text.Contains("Peegeldamine pole"), "mirror stays forbidden although the field now allows it");
    double angle0 = right.AngleDegrees;
    bool rotated = (bool)Call(page, "ApplyManualTransform", right, angle0 + 180, false, "Pööramine")!;
    Check(rotated && Math.Abs(AngleRange.Normalize(right.AngleDegrees - angle0 - 180)) < 1e-9,
        "a 180° turn allowed by the nest is accepted although the field now says 0° only");
    int before = sheets[0].PlacedParts.Count;
    Call(page, "DuplicatePart", right);
    var added = sheets[0].PlacedParts.Count > before ? sheets[0].PlacedParts[^1] : null;
    // Right next to the original at the nest's 5 mm gap; the typed 200 mm would put it 195 mm further.
    Check(added != null && Math.Abs(added.X - (right.X + right.Width + 5)) < 1e-6 && Math.Abs(added.Y - right.Y) < 1e-6
          && NestValidator.Validate(sheets, LayoutRules()!).Count == 0,
        $"duplicate is placed 5 mm from the original (nest's gap, not the typed 200 mm) and the sheet stays valid (X {added?.X:0.#}, original ends at {right.X + right.Width:0.#})");

    // A saved project keeps the layout's rules; Tühjenda drops them and the fields apply again.
    var state = page.ExportProjectNestingState();
    Check(state.LayoutRules is { Gap: 5, Margin: 10, AllowMirror: false, AllowedAngles: "" } && state.Gap == 200,
        "project file stores the layout's rules next to the page fields");
    var loaded = new NestPage(new PackingSolverNestingService(exePath: exe));
    loaded.ImportProjectNestingState(state);
    Check(loaded.GetType().GetField("_layoutRules", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(loaded) is NestRules { Gap: 5, Margin: 10 },
        "loading the project restores the layout's rules");
    Call(page, "BtnClear_Click", null, null);
    Check(LayoutRules() == null, "Tühjenda forgets the layout's rules");

    // The next Arvuta reads the fields again.
    gapBox.Text = "7";
    anglesBox.Text = "";
    mirror.IsChecked = false;
    Build();
    Check(LayoutRules() is { Gap: 7 } && Sheets().Sum(s => s.ProducedPartCount) == 3, $"the next nest uses the new field values (gap 7) and stores them (status: {status.Text}; rules gap {LayoutRules()?.Gap}; sheets {Sheets().Count}; produced {Sheets().Sum(s => s.ProducedPartCount)})");
    SharedState.CalcRows.Clear();
    // 2.7.17: lehe jooksu plokk on app.log-is (RUN START enne arvutust, RUN END lõpus).
    string appLog = File.Exists(AppLogger.LogFilePath) ? File.ReadAllText(AppLogger.LogFilePath) : string.Empty;
    Check(appLog.Contains("RUN START #") && appLog.Contains("RUN END #") && appLog.IndexOf("RUN START #", StringComparison.Ordinal) < appLog.IndexOf("RUN END #", StringComparison.Ordinal),
        "page nests write a run block to app.log (RUN START before the run, RUN END after it)");
    AppLogger.SetLogDirectory(null);
    try { Directory.Delete(logDir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    // Testihosti lõpetamise võidujooks (2.7.17 perf, ptk 9): STA-lõim lõppes ilma dispetšerit sulgemata ja hiline aknateade viis
    // FailFast-ini (0x80131623) pärast viimast kontrolli. Dispetšer suletakse enne lõime lõppu.
    Dispatcher.CurrentDispatcher.InvokeShutdown();
}
