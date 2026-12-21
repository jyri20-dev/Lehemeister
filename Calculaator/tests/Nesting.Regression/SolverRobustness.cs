// Lahendaja töökindlus (2.7.17, Jüri 01.10.2026: „hakkas tegema, aga ära ei teinud”). Ainult sünteetilised detailid.
// Testi exe on ise võltslahendaja (StubSolver.cs), nii et lahendaja käitumine on täpselt ette antud.
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Services;

static class SolverRobustness
{
    private static int _passed, _failed;

    internal static void Check(bool condition, string name)
    {
        if (condition) { _passed++; Console.WriteLine("PASS: " + name); }
        else { _failed++; Console.WriteLine("FAIL: " + name); }
    }

    private static List<Point2D> Box(double x, double y, double w, double h) => new() { new(x, y), new(x + w, y), new(x + w, y + h), new(x, y + h) };

    private static List<Point2D> Circle(double cx, double cy, double r, int n = 12) => Enumerable.Range(0, n)
        .Select(i => new Point2D(cx + r * Math.Cos(i * 2 * Math.PI / n), cy + r * Math.Sin(i * 2 * Math.PI / n))).ToList();

    private static Part Make(string name, int qty, params List<Point2D>[] rings)
    {
        var all = rings.SelectMany(r => r).ToList();
        return new Part { Name = name, Quantity = qty, MaterialKey = "S355", ThicknessMm = 10, Outlines = rings.ToList(),
            WidthMm = all.Max(p => p.X) - all.Min(p => p.X), HeightMm = all.Max(p => p.Y) - all.Min(p => p.Y) };
    }

    /// <summary>L-shaped parts of twelve sizes, five of each.</summary>
    private static List<Part> Brackets() => Enumerable.Range(0, 12).Select(i =>
    {
        double w = 300 + 40 * i, h = 200 + 25 * i, t = 80;
        return Make("L" + i, 5, new List<Point2D> { new(0, 0), new(w, 0), new(w, t), new(t, t), new(t, h), new(0, h) });
    }).ToList();

    /// <summary>600 × 400 plate with 200 round holes (r = 5 mm) and, optionally, one 300 × 200 window.</summary>
    private static Part Perforated(int qty, bool window)
    {
        var rings = new List<List<Point2D>> { Box(0, 0, 600, 400) };
        for (int row = 0; row < 10; row++)
            for (int col = 0; col < 20; col++)
            {
                double x = 15 + col * 30, y = 15 + row * 38;
                if (window && x > 140 && x < 460 && y > 90 && y < 310) continue; // room for the window
                rings.Add(Circle(x, y, 5));
            }
        if (window) rings.Add(Box(150, 100, 300, 200));
        return Make(window ? "aknaga plaat" : "auguplaat", qty, rings.ToArray());
    }

    private static readonly (double, double, string)[] TwoSizes = { (1500.0, 3000.0, "1500×3000 mm"), (2000.0, 6000.0, "2000×6000 mm") };

    private static void Stub(string mode, string? capture = null)
    {
        Environment.SetEnvironmentVariable(StubSolver.ModeVar, mode);
        Environment.SetEnvironmentVariable(StubSolver.CaptureVar, capture);
    }

    /// <summary>The stub's capture lines: one per solver run (<paramref name="marker"/> "objective="), or the lines it
    /// writes at its end ("priority=").</summary>
    private static List<string> Lines(string file, string marker = "objective=")
    {
        for (int attempt = 0; attempt < 40; attempt++)
        {
            try { return File.Exists(file) ? File.ReadAllLines(file).Where(l => l.Contains(marker)).ToList() : new(); }
            catch (IOException) { Thread.Sleep(25); }
        }
        return new();
    }

    private static int Field(string line, string key)
        => int.Parse(line.Split(' ').First(t => t.StartsWith(key + "=", StringComparison.Ordinal))[(key.Length + 1)..]);

    /// <summary>The extra command-line arguments of a captured solver run (after "-v 0").</summary>
    private static string ExtraArgs(string line) => line[(line.IndexOf("extra=[", StringComparison.Ordinal) + 7)..].TrimEnd(']');

    /// <summary>2.7.27: how the save-sheet search of one sheet size starts the solver (its one fine pass: not-anytime, sequential
    /// value correction only).</summary>
    private const string SaveSheetExtra = "--optimization-mode not-anytime --use-sequential-value-correction 1";

    /// <summary>Section names for <c>--robustness [section,...]</c>.</summary>
    public static readonly string[] Sections = { "speed", "late", "holes", "poll", "orphan", "reasons", "kill", "memory", "diagnostics", "legacy", "sizes", "save", "real", "internals", "gear", "quick", "symmetry", "remainder", "remnant-stock" };

    /// <param name="only">Sections to run (null: all).</param>
    public static async Task RunAsync(string realSolver, IReadOnlyCollection<string>? only = null)
    {
        string self = Environment.ProcessPath ?? throw new Exception("FAIL: test exe path unknown");
        string dir = Path.Combine(Path.GetTempPath(), "FinestSteelNestTest", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        bool Want(string section) => only == null || only.Contains(section, StringComparer.OrdinalIgnoreCase);
        try
        {
            if (Want("speed")) await SmallJobDeadline(self);
            if (Want("late")) await LateCertificate(self);
            if (Want("holes")) await UselessHoles(self, dir, realSolver);
            if (Want("poll")) await NoExceptionPerPoll(self);
            if (Want("orphan")) OrphanSolver(self, dir);
            if (Want("reasons")) await Reasons(self);
            if (Want("kill")) await KillWithoutProcessTree(self, dir);
            if (Want("memory")) await MemoryLimit(self);
            if (Want("diagnostics")) await Diagnostics(self, dir);
            if (Want("legacy")) await LegacyFallback();
            if (Want("sizes")) await SeveralSizes(self, dir);
            if (Want("save")) await SaveSheet(self, dir);
            if (Want("real")) await SeveralSizesRealSolver(realSolver);
            if (Want("internals")) SolverInternals.Run(dir);
            // Jüri 02.11: 143 hammasratast – lihtsustatud kontuurid mootorile, esimese paigutuse ootamine, ridadesse varupaigutus (GearOutline.cs).
            if (Want("gear")) await GearOutline.RunAsync(self, dir);
            // Jüri 02.11: kiire nesting ja „Täpsem nesting” (QuickNest.cs).
            if (Want("quick")) await QuickNest.RunAsync(self, dir);
            // Jüri 02.11: sümmeetrilised detailid – sama kuju andvad nurgad mootorile üks kord (Symmetry.cs).
            if (Want("symmetry")) await Symmetry.RunAsync(self, dir);
            // Kiri v2 (Jüri 08.11): lehe täitvate tüüpide ülejäägid koos teiste detailidega, hõredad lehed kokku (RemainderNest.cs).
            if (Want("remainder")) await RemainderNest.RunAsync(self, dir);
            // Jüri 10.11 (jäägiladu): laojääk üks kord (mootori ühe lehe knapsack), siis täislehed (RemnantStockNest.cs).
            if (Want("remnant-stock")) await RemnantStockNest.RunAsync(self, dir);
        }
        finally
        {
            Stub(null!);
            try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        Console.WriteLine($"Solver robustness: {_passed} checks passed, {_failed} failed.");
        if (_failed > 0) throw new Exception($"FAIL: {_failed} solver robustness check(s) failed");
    }

    // ── S2: a solver that answers only when its time limit ends and needs seconds to write the certificate ──────────
    private static async Task SmallJobDeadline(string self)
    {
        Stub("hang:max=60");
        var part = Make("deadline-50", 50, Box(0, 0, 100, 50));
        // (Jüri 02.11: without the row fallback – this check is about the deadline itself; GearOutline checks the fallback after it.)
        var service = new PackingSolverNestingService(exePath: self)
            { SmallJobSearchSeconds = 1.5, HomogeneousSheets = false, RowFallbackLayout = false };
        var clock = Stopwatch.StartNew();
        var result = await service.NestAsync(new NestRequest(new[] { part }, TwoSizes, new NestRules(5, 10), 90, 300),
            null, CancellationToken.None, CancellationToken.None);
        Check(clock.Elapsed.TotalSeconds < 4 && result.EndReason == NestEndReason.TimeLimit,
            $"50 copies: one shared deadline interrupts even a hanging solver without late-certificate grace ({clock.Elapsed.TotalSeconds:0.0}s)");
        Check(result.Skipped.Sum(p => p.Quantity) == 50,
            "deadline reports all unplaced copies instead of silently losing quantities");
        Stub("quick:stay=60");
        clock.Restart();
        result = await service.NestAsync(new NestRequest(new[] { part }, TwoSizes, new NestRules(5, 10), 90, 300),
            null, CancellationToken.None, CancellationToken.None);
        Check(clock.Elapsed.TotalSeconds < 4 && result.Sheets.Sum(s => s.ProducedPartCount) == 50
            && NestValidator.Validate(result.Sheets, new NestRules(5, 10)).Count == 0,
            "deadline preserves the best validated layout when a solver stays alive after writing it");
    }

    private static async Task LateCertificate(string self)
    {
        Stub("late:write=3");
        var service = new PackingSolverNestingService(exePath: self) { HomogeneousSheets = false };
        var parts = Brackets();
        var rules = new NestRules(10, 10, true, true);
        var sw = Stopwatch.StartNew();
        var outcome = await service.NestAsync(new NestRequest(parts, TwoSizes, rules, 90, 6, UseFullTime: true, PatienceSeconds: 0),
            null, CancellationToken.None, CancellationToken.None);
        int placed = outcome.Sheets.Sum(s => s.ProducedPartCount), required = parts.Sum(p => p.Quantity);
        Console.WriteLine($"  late certificate: placed {placed}/{required}, stopped={outcome.Stopped}, {sw.Elapsed.TotalSeconds:0.0} s, "
            + $"skipped {string.Join(", ", outcome.Skipped.GroupBy(s => s.Reason).Select(g => $"{g.Key}×{g.Sum(s => s.Quantity)}"))}");
        Check(placed == required && NestValidator.Validate(outcome.Sheets, rules).Count == 0,
            $"a layout written after the solver's time limit is not lost ({placed}/{required} parts)");
        Check(sw.Elapsed.TotalSeconds < 40, $"the wait for the late certificate is bounded ({sw.Elapsed.TotalSeconds:0.0} s)");
    }

    // ── S1: holes no part fits into are not sent to the solver; a hole a part fits into is ──────────────────────────
    private static async Task UselessHoles(string self, string dir, string realSolver)
    {
        var rules = new NestRules(10, 10, true, true);
        // Negative case: 200 holes of 78 mm², the smallest part has 2400 mm².
        string capture = Path.Combine(dir, "holes-negative.txt");
        Stub("quick", capture);
        var service = new PackingSolverNestingService(exePath: self) { HomogeneousSheets = false };
        var parts = new List<Part> { Perforated(2, window: false), Make("väike plaat", 20, Box(0, 0, 60, 40)) };
        var outcome = await service.NestAsync(new NestRequest(parts, TwoSizes, rules, 90, 20), null, CancellationToken.None, CancellationToken.None);
        var runs = Lines(capture);
        Console.WriteLine($"  useless holes: {runs.Count} solver runs, holes sent {string.Join("/", runs.Select(r => Field(r, "holes")))}, vertices {string.Join("/", runs.Select(r => Field(r, "vertices")))}");
        Check(runs.Count > 0 && runs.All(r => Field(r, "holes") == 0), "holes that no part fits into are not sent to the solver (200 holes of 78 mm², smallest part 2400 mm²)");
        Check(outcome.Sheets.Sum(s => s.ProducedPartCount) == 22 && NestValidator.Validate(outcome.Sheets, rules).Count == 0,
            "the layout of the perforated plates is complete and valid against the real outlines");

        // Positive case: the 300 × 200 window takes the 100 × 60 plates, the small holes around it do not.
        capture = Path.Combine(dir, "holes-positive.txt");
        Stub("quick", capture);
        parts = new List<Part> { Perforated(2, window: true), Make("väike plaat", 6, Box(0, 0, 100, 60)) };
        await service.NestAsync(new NestRequest(parts, TwoSizes, rules, 90, 20), null, CancellationToken.None, CancellationToken.None);
        runs = Lines(capture);
        Console.WriteLine($"  nestable hole: {runs.Count} solver runs, holes sent {string.Join("/", runs.Select(r => Field(r, "holes")))}");
        Check(runs.Count > 0 && Field(runs[0], "holes") == 1, "a hole a part fits into stays in the solver's instance, the useless ones around it do not");

        // The same two jobs with the real solver: valid layouts, and the part really goes into the window.
        Stub(null!);
        var real = new PackingSolverNestingService(exePath: realSolver);
        var sw = Stopwatch.StartNew();
        parts = new List<Part> { Perforated(2, window: false), Make("väike plaat", 20, Box(0, 0, 60, 40)) };
        outcome = await real.NestAsync(new NestRequest(parts, TwoSizes, rules, 90, 20), null, CancellationToken.None, CancellationToken.None);
        Check(outcome.Sheets.Sum(s => s.ProducedPartCount) == 22 && NestValidator.Validate(outcome.Sheets, rules).Count == 0,
            $"real solver: perforated plates and small plates all placed and valid ({sw.Elapsed.TotalSeconds:0.0} s)");
        // One window plate leaves a 20 mm strip of the sheet's usable area, so the four small plates only fit inside the window.
        var frame = Perforated(1, window: true);
        var inside = Make("väike plaat", 4, Box(0, 0, 100, 60));
        var tight = new[] { (640.0, 440.0, "640×440 mm") };
        outcome = await real.NestAsync(new NestRequest(new[] { frame, inside }, tight, new NestRules(5, 10, true, true), 90, 20),
            null, CancellationToken.None, CancellationToken.None);
        Check(outcome.Sheets.Count == 1 && outcome.Sheets[0].PlacedParts.Count == 5 && NestValidator.Validate(outcome.Sheets, outcome.Rules!).Count == 0,
            $"real solver: parts are still nested into a hole they fit into ({outcome.Sheets.Sum(s => s.ProducedPartCount)}/5 on {outcome.Sheets.Count} sheet)");
    }

    // ── S6: the "null" placeholder the solver writes before its first layout costs no exception per poll ───────────
    private static async Task NoExceptionPerPoll(string self)
    {
        Stub("late:write=0.5");
        int jsonExceptions = 0;
        EventHandler<System.Runtime.ExceptionServices.FirstChanceExceptionEventArgs> count = (_, e) =>
        {
            if (e.Exception is System.Text.Json.JsonException) Interlocked.Increment(ref jsonExceptions);
        };
        AppDomain.CurrentDomain.FirstChanceException += count;
        try
        {
            var service = new PackingSolverNestingService(exePath: self) { HomogeneousSheets = false, PollInterval = TimeSpan.FromMilliseconds(100) };
            await service.NestAsync(new NestRequest(Brackets(), TwoSizes, new NestRules(10, 10, true, true), 90, 4, UseFullTime: true, PatienceSeconds: 0),
                null, CancellationToken.None, CancellationToken.None);
        }
        finally { AppDomain.CurrentDomain.FirstChanceException -= count; }
        Check(jsonExceptions == 0, $"waiting for the first layout throws no exception per poll ({jsonExceptions} JsonException)");
    }

    // ── S4: an empty result names its reason ─────────────────────────────────────────────────────────────────────
    private static async Task Reasons(string self)
    {
        var rules = new NestRules(10, 10, true, true);
        NestRequest Request(double seconds) => new(Brackets(), TwoSizes, rules, 90, seconds, UseFullTime: true, PatienceSeconds: 0);
        // (Jüri 02.11: the reasons of an EMPTY result – without the row fallback, which would give a layout after a time limit; GearOutline checks it.)
        PackingSolverNestingService Service() => new(exePath: self) { HomogeneousSheets = false, RowFallbackLayout = false };
        string Skips(NestOutcome o) => string.Join(", ", o.Skipped.GroupBy(s => s.Reason).Select(g => $"{g.Key}×{g.Sum(s => s.Quantity)}"));

        // The solver uses its whole time and ends without a layout.
        Stub("silent");
        var outcome = await Service().NestAsync(Request(3), null, CancellationToken.None, CancellationToken.None);
        Check(outcome.EndReason == NestEndReason.TimeLimit && outcome.EndReasonText == "Ajalimiit sai täis enne esimest paigutust."
            && outcome.Sheets.Count == 0 && outcome.Stopped && outcome.Skipped.All(s => s.Reason == NestSkipReason.TimeBudget),
            $"no layout before the time limit: reason TimeLimit ({outcome.EndReason}: {outcome.EndReasonText}; {Skips(outcome)})");

        // One sheet size, automatic time: the solver may search up to twice the budget, but only to save a nearly empty
        // last sheet of a layout (plan S2). Without any layout the run ends at the budget (4 s), not at the stretch (8 s).
        // (Jüri 02.11: with the first-layout wait on the job budget switched off, as before – GearOutline checks the wait itself.)
        var oneSize = TwoSizes.Take(1).ToArray();
        PackingSolverNestingService Automatic(double seconds) => new(exePath: self)
            { HomogeneousSheets = false, TimeLimitSeconds = _ => seconds, FirstLayoutOnBudget = false, RowFallbackLayout = false };
        var lines = new List<string>();
        Stub("silent");
        var sw = Stopwatch.StartNew();
        outcome = await Automatic(4).NestAsync(new NestRequest(Brackets(), oneSize, rules, 90, 60, PatienceSeconds: 0) { Diagnostics = l => { lock (lines) lines.Add(l); } },
            null, CancellationToken.None, CancellationToken.None);
        double noLayout = sw.Elapsed.TotalSeconds;
        string input;
        lock (lines) input = lines.FirstOrDefault(l => l.StartsWith("solver run 1 input:", StringComparison.Ordinal)) ?? string.Empty;
        Console.WriteLine($"  one sheet size, automatic 4 s, no layout: {noLayout:0.0} s, {outcome.EndReason}; {input}");
        Check(outcome.EndReason == NestEndReason.TimeLimit && outcome.Sheets.Count == 0 && noLayout < 6.5
            && input.Contains("limit=8s") && input.Contains("no_layout_limit=4s"),
            $"one sheet size without a layout: the run ends at the automatic budget, the stretch waits for a layout ({noLayout:0.0} s, budget 4 s, stretch 8 s)");
        // With a layout whose nearly empty last sheet could be saved the stretch still applies (budget 2 s, stretch 4 s).
        Stub("quick:stay=30");
        sw.Restart();
        outcome = await Automatic(2).NestAsync(new NestRequest(Brackets(), oneSize, rules, 90, 60, PatienceSeconds: 0), null, CancellationToken.None, CancellationToken.None);
        double withLayout = sw.Elapsed.TotalSeconds;
        Check(outcome.Sheets.Sum(s => s.ProducedPartCount) == 60 && withLayout is > 3.3 and < 9,
            $"one sheet size with a layout: the search may go on to the stretch to save the last sheet ({withLayout:0.0} s, budget 2 s, stretch 4 s)");

        // The solver ignores its time limit: the wait after the deadline is capped, then the run ends with the same reason.
        Stub("hang:max=60");
        sw.Restart();
        var seen = new List<string>();
        outcome = await Service().NestAsync(Request(2) with { Diagnostics = l => { lock (seen) seen.Add($"[{sw.Elapsed.TotalSeconds:0.0}] {l}"); } },
            null, CancellationToken.None, CancellationToken.None);
        bool ended = outcome.EndReason == NestEndReason.TimeLimit && outcome.Sheets.Count == 0 && sw.Elapsed.TotalSeconds is > 10 and < 30;
        if (!ended) foreach (var l in seen) Console.WriteLine("    " + l);
        Check(ended, $"a solver that overruns its limit is ended after the capped wait ({sw.Elapsed.TotalSeconds:0.0} s, {outcome.EndReason})");

        // Stop before the first layout.
        Stub("late:write=1");
        using (var stop = new CancellationTokenSource(TimeSpan.FromSeconds(1)))
        {
            sw.Restart();
            outcome = await Service().NestAsync(Request(30), null, stop.Token, CancellationToken.None);
            Check(outcome.EndReason == NestEndReason.UserStop && outcome.EndReasonText == "Arvutus peatati enne esimest paigutust."
                && outcome.Sheets.Count == 0 && outcome.Stopped && sw.Elapsed.TotalSeconds < 5,
                $"Stop before the first layout: reason UserStop, not the time limit ({outcome.EndReason}, {sw.Elapsed.TotalSeconds:0.0} s)");
        }

        // Stop while the service waits, after the deadline, for the solver to finish writing: the wait ends at once.
        Stub("late:write=12");
        using (var stop = new CancellationTokenSource(TimeSpan.FromSeconds(4)))
        {
            sw.Restart();
            outcome = await Service().NestAsync(Request(2), null, stop.Token, CancellationToken.None);
            Check(outcome.EndReason == NestEndReason.UserStop && sw.Elapsed.TotalSeconds < 7,
                $"Stop ends the wait for a late certificate at once ({outcome.EndReason}, {sw.Elapsed.TotalSeconds:0.0} s)");
        }

        // The solver ends with an error code.
        Stub("exit:code=7:text=stub solver went boom");
        outcome = await Service().NestAsync(Request(5), null, CancellationToken.None, CancellationToken.None);
        Check(outcome.EndReason == NestEndReason.EngineExit && outcome.SolverExitCode == 7 && outcome.SolverErrorTail.Contains("boom")
            && outcome.EndReasonText.Contains("kood 7") && outcome.EndReasonText.Contains("boom")
            && outcome.Skipped.All(s => s.Reason == NestSkipReason.EngineError && s.Message.StartsWith("nesting-mootor lõpetas veaga (7)")),
            $"engine exit code and stderr are reported ({outcome.EndReason}, code {outcome.SolverExitCode}: {outcome.EndReasonText})");

        // A crash code (stack overflow, 0xC00000FD) reads the same in every culture: an ASCII minus and the hex form people
        // search for (the Estonian culture writes a negative number with U+2212).
        Stub("exit:code=-1073741571:text=stack overflow");
        var culture = CultureInfo.CurrentCulture;
        var threadDefault = CultureInfo.DefaultThreadCurrentCulture;
        var crashLines = new List<string>();
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.DefaultThreadCurrentCulture = CultureInfo.GetCultureInfo("et-EE");
            outcome = await Service().NestAsync(Request(5) with { Diagnostics = l => { lock (crashLines) crashLines.Add(l); } },
                null, CancellationToken.None, CancellationToken.None);
        }
        finally { CultureInfo.CurrentCulture = culture; CultureInfo.DefaultThreadCurrentCulture = threadDefault; }
        string skip = outcome.Skipped.FirstOrDefault()?.Message ?? string.Empty;
        Check(outcome.EndReason == NestEndReason.EngineExit && outcome.SolverExitCode == -1073741571
            && outcome.EndReasonText.Contains("kood -1073741571 = 0xC00000FD") && skip.Contains("-1073741571 = 0xC00000FD")
            && !outcome.EndReasonText.Contains('−') && !skip.Contains('−'),
            $"a crash exit code is written invariantly and in hex under et-EE ({outcome.EndReasonText} / {skip})");
        string crashEnd;
        lock (crashLines) crashEnd = crashLines.FirstOrDefault(l => l.StartsWith("solver run 1 end:", StringComparison.Ordinal)) ?? string.Empty;
        Check(crashEnd.Contains("ended=exited exit=-1073741571/0xC00000FD ") && !crashEnd.Contains("exit=killed"),
            $"the end line of a solver that really crashed keeps its exit code in hex ({crashEnd})");

        // The solver's own "bad allocation" (std::bad_alloc, exit code 1; the real solver prints "Error: bad allocation") is a memory
        // problem, not an unexplained engine error: the reason is MemoryLimit (so the page gives the memory advice and the service
        // tries one set), the engine's own text and exit code stay in the outcome and in the diagnostics.
        Stub("badalloc");
        var badLines = new List<string>();
        outcome = await Service().NestAsync(Request(5) with { Diagnostics = l => { lock (badLines) badLines.Add(l); } },
            null, CancellationToken.None, CancellationToken.None);
        string badEnd;
        lock (badLines) badEnd = badLines.FirstOrDefault(l => l.StartsWith("solver run 1 end:", StringComparison.Ordinal)) ?? string.Empty;
        Check(outcome.EndReason == NestEndReason.MemoryLimit && outcome.SolverExitCode == 1 && outcome.SolverErrorTail.Contains("bad allocation")
            && outcome.EndReasonText.Contains("mälu") && outcome.Sheets.Count == 0 && outcome.RescuedFrom == NestEndReason.None
            && outcome.Skipped.Sum(s => s.Quantity) == 60 && outcome.Skipped.All(s => s.Reason == NestSkipReason.EngineError && s.Message.Contains("mälu")),
            $"'bad allocation' (exit code 1) is a memory problem: reason MemoryLimit with the exit code and the engine's text kept ({outcome.EndReason}, code {outcome.SolverExitCode}: {outcome.EndReasonText})");
        Check(badEnd.Contains("exit=1 ") && badEnd.Contains("reason=MemoryLimit") && badEnd.Contains("stderr=\"Error: bad allocation\""),
            $"diagnostics keep the raw engine text of the memory problem ({badEnd})");
        Check(badLines.Any(l => l.StartsWith("solver run 2 start: kind=kit", StringComparison.Ordinal)),
            "after 'bad allocation' one set is tried as the way out, like after the memory limit");
        // Windows' own STATUS_NO_MEMORY (0xC0000017) is the same; any other exit code 1 stays an engine error.
        Stub("exit:code=-1073741801:text=engine without memory");
        outcome = await Service().NestAsync(Request(5), null, CancellationToken.None, CancellationToken.None);
        Check(outcome.EndReason == NestEndReason.MemoryLimit && outcome.SolverExitCode == -1073741801,
            $"exit code 0xC0000017 (no memory) is a memory problem too ({outcome.EndReason}, code {outcome.SolverExitCode})");
        Stub("exit:code=1:text=Error unknown option");
        outcome = await Service().NestAsync(Request(5), null, CancellationToken.None, CancellationToken.None);
        Check(outcome.EndReason == NestEndReason.EngineExit && outcome.SolverExitCode == 1,
            $"exit code 1 with another message stays an engine error ({outcome.EndReason}, code {outcome.SolverExitCode})");

        // The solver's result file is cut off.
        Stub("garbage");
        outcome = await Service().NestAsync(Request(5), null, CancellationToken.None, CancellationToken.None);
        Check(outcome.EndReason == NestEndReason.CertificateUnreadable && outcome.EndReasonText.Contains("tulemust ei saanud lugeda") && outcome.Sheets.Count == 0,
            $"an unreadable certificate is its own reason ({outcome.EndReason}: {outcome.EndReasonText})");

        // A complete result has no reason.
        Stub("quick");
        outcome = await Service().NestAsync(Request(5), null, CancellationToken.None, CancellationToken.None);
        Check(outcome.EndReason == NestEndReason.None && outcome.EndReasonText.Length == 0 && outcome.SolverExitCode == null
            && outcome.RescuedFrom == NestEndReason.None
            && outcome.Sheets.Sum(s => s.ProducedPartCount) == 60, $"a complete layout has no end reason and was not rescued ({outcome.EndReason}, {outcome.RescuedFrom})");
    }

    // ── S8: a solver still running at the end of its run is ended alone, without walking every process of the PC ───
    private static async Task KillWithoutProcessTree(string self, string dir)
    {
        // The solver keeps running after its layout; the run ends at its deadline and the service ends the process.
        string capture = Path.Combine(dir, "kill.txt");
        Stub("quick:stay=30", capture);
        int win32 = 0;
        EventHandler<System.Runtime.ExceptionServices.FirstChanceExceptionEventArgs> count = (_, e) =>
        {
            if (e.Exception is Win32Exception) Interlocked.Increment(ref win32);
        };
        var sw = Stopwatch.StartNew();
        AppDomain.CurrentDomain.FirstChanceException += count;
        NestOutcome outcome;
        var killLines = new List<string>();
        try
        {
            outcome = await new PackingSolverNestingService(exePath: self) { HomogeneousSheets = false }.NestAsync(
                new NestRequest(Brackets(), TwoSizes.Take(1).ToArray(), new NestRules(10, 10, true, true), 90, 3, UseFullTime: true, PatienceSeconds: 0)
                    { Diagnostics = l => { lock (killLines) killLines.Add(l); } },
                null, CancellationToken.None, CancellationToken.None);
        }
        finally { AppDomain.CurrentDomain.FirstChanceException -= count; }
        List<string> killEnds;
        lock (killLines) killEnds = killLines.Where(l => l.StartsWith("solver run ", StringComparison.Ordinal) && l.Contains(" end: ")).ToList();
        // A run the service ended itself has no exit code of its own: "exit=-1/0xFFFFFFFF" (what Kill leaves) made every normal run
        // look like a crash in app.log.
        Check(killEnds.Count > 0 && killEnds.All(l => l.Contains("ended=killed(") && l.Contains(" exit=killed ") && !l.Contains("0xFFFFFFFF") && !l.Contains("exit=-1")),
            $"a run the service ended itself says exit=killed, not a crash code ({killEnds.FirstOrDefault()})");
        var runs = Lines(capture);
        bool gone = runs.Count > 0;
        foreach (var run in runs)
        {
            try { using var p = Process.GetProcessById(Field(run, "pid")); gone &= p.WaitForExit(5000); }
            catch (ArgumentException) { } // ended and gone
        }
        Console.WriteLine($"  solver ended by the service: {runs.Count} run(s), {sw.Elapsed.TotalSeconds:0.0} s, {win32} first-chance Win32Exception(s)");
        Check(outcome.Sheets.Sum(s => s.ProducedPartCount) == 60 && gone && sw.Elapsed.TotalSeconds < 20,
            "a solver still running at the run's end is ended (no stub process left)");
        Check(win32 <= 5, $"ending the solver does not walk the PC's process tree ({win32} first-chance Win32Exception, the tree walk gives hundreds)");
    }

    // ── S5: the solver's memory is watched; above the limit the run ends with the reason ──────────────────────────
    private static async Task MemoryLimit(string self)
    {
        Stub("alloc:step=10:cap=600");
        var lines = new List<string>();
        var request = new NestRequest(Brackets(), TwoSizes, new NestRules(10, 10, true, true), 90, 30, UseFullTime: true, PatienceSeconds: 0)
        {
            SolverMemoryLimitMb = 250, Diagnostics = line => { lock (lines) lines.Add(line); }
        };
        var sw = Stopwatch.StartNew();
        var outcome = await new PackingSolverNestingService(exePath: self) { HomogeneousSheets = false, MemoryCheckInterval = TimeSpan.FromMilliseconds(50) }
            .NestAsync(request, null, CancellationToken.None, CancellationToken.None);
        string end = lines.LastOrDefault(l => l.Contains(" end: ") && l.StartsWith("solver run", StringComparison.Ordinal)) ?? string.Empty;
        Console.WriteLine($"  memory limit: {sw.Elapsed.TotalSeconds:0.0} s, {outcome.EndReason}: {outcome.EndReasonText}");
        Check(outcome.EndReason == NestEndReason.MemoryLimit && outcome.EndReasonText.Contains("mälupiirangu") && outcome.Sheets.Count == 0
            && sw.Elapsed.TotalSeconds < 15, $"a solver above its memory limit is ended with the reason MemoryLimit ({outcome.EndReason}, {sw.Elapsed.TotalSeconds:0.0} s)");
        Check(outcome.Skipped.Sum(s => s.Quantity) == 60 && outcome.Skipped.All(s => s.Reason == NestSkipReason.EngineError && s.Message.Contains("mälupiirangu")),
            "every part of the group names the memory limit");
        Check(lines.Any(l => l.Contains("memory_limit=250MB (requested)")) && end.Contains("ended=killed(memory)") && end.Contains("reason=MemoryLimit")
            && end.Contains(" exit=killed ") && !end.Contains("0xFFFFFFFF"),
            $"diagnostics name the limit and the memory end ({end})");
        int peak = end.Split(' ').Where(t => t.StartsWith("peak_memory=", StringComparison.Ordinal)).Select(t => int.Parse(t["peak_memory=".Length..^2])).FirstOrDefault();
        Check(peak is > 200 and < 450, $"the solver was ended close to the limit (peak {peak} MB, limit 250 MB)");
    }

    // ── S7: diagnostics lines, evidence of a failed run, leftover work folders ────────────────────────────────────
    private static async Task Diagnostics(string self, string dir)
    {
        var rules = new NestRules(10, 10, true, true);
        var lines = new List<string>();
        string failed = Path.Combine(dir, "failed"), workRoot = Path.Combine(dir, "work");
        // Leftover work folders: one from a run two days ago, one of today.
        string oldRun = Path.Combine(workRoot, "old"), newRun = Path.Combine(workRoot, "new");
        foreach (var d in new[] { oldRun, newRun }) { Directory.CreateDirectory(d); File.WriteAllText(Path.Combine(d, "input.json"), "{}"); }
        Directory.SetCreationTimeUtc(oldRun, DateTime.UtcNow.AddDays(-2));
        Directory.SetLastWriteTimeUtc(oldRun, DateTime.UtcNow.AddDays(-2));

        Stub("quick:stay=1.5");
        var service = new PackingSolverNestingService(exePath: self)
            { HomogeneousSheets = false, HeartbeatInterval = TimeSpan.FromMilliseconds(300), WorkRoot = workRoot };
        var parts = new List<Part> { Perforated(2, window: false), Make("väike plaat", 20, Box(0, 0, 60, 40)) };
        NestRequest Request() => new(parts, TwoSizes, rules, 90, 20) { Diagnostics = line => { lock (lines) lines.Add(line); }, FailedRunDir = failed };
        var outcome = await service.NestAsync(Request(), null, CancellationToken.None, CancellationToken.None);
        List<string> all;
        lock (lines) all = lines.ToList();
        string Line(string start) => all.FirstOrDefault(l => l.StartsWith(start, StringComparison.Ordinal)) ?? string.Empty;
        bool Has(string line, params string[] tokens) => line.Length > 0 && tokens.All(line.Contains);
        Check(Has(Line("nest start:"), "copies=22", "sheets=[1500x3000, 2000x6000]", "memory_limit=", "solver=") && all.All(l => !l.Contains('\n')),
            $"diagnostics: job start with sheets, solver path and memory limit, one line each ({Line("nest start:")})");
        Check(Has(Line("solver run 1 start:"), "pid=", "work=" + workRoot, "job=on", "cmd=", " -i ", " -c ", " -t "),
            $"diagnostics: solver command line, PID, work folder, job object ({Line("solver run 1 start:")})");
        Check(Has(Line("solver run 1 input:"), "types=2", "copies=22", "rings=2", "vertices=8", "holes_dropped=200", "vertices_dropped=2400", "input_bytes=", "solver_limit="),
            $"diagnostics: input size and the holes left out ({Line("solver run 1 input:")})");
        Check(Has(Line("solver run 1 heartbeat:"), "elapsed=", "alive=True", "memory=", "certificate=", "state="),
            $"diagnostics: heartbeat with solver memory and certificate state ({Line("solver run 1 heartbeat:")})");
        Check(Has(Line("solver run 1 end:"), "ended=exited", "exit=0", "first_layout=", "peak_memory=", "reason=None"),
            $"diagnostics: end with exit code and how the run ended ({Line("solver run 1 end:")})");
        Check(Has(all.LastOrDefault() ?? string.Empty, "nest end:", "placed=22/22", "reason=None"), $"diagnostics: job end ({all.LastOrDefault()})");
        Check(all.Count(l => l.StartsWith("leftover work folder:", StringComparison.Ordinal)) == 2 && Has(Line("leftover work folder: " + oldRun), "removed")
            && Has(Line("leftover work folder: " + newRun), "kept") && !Directory.Exists(oldRun) && Directory.Exists(newRun),
            "leftover work folders are reported; the one older than a day is removed, today's stays");
        Check(outcome.Sheets.Sum(s => s.ProducedPartCount) == 22 && !Directory.Exists(failed), "a successful job leaves no evidence folder");
        Check(Directory.GetDirectories(workRoot).Length == 1, "the work folders of finished runs are removed");

        // A failed run keeps its input and how it ended; leftovers are reported once per service.
        lock (lines) lines.Clear();
        Stub("exit:code=7:text=stub solver went boom");
        outcome = await service.NestAsync(Request(), null, CancellationToken.None, CancellationToken.None);
        lock (lines) all = lines.ToList();
        string run = Path.Combine(failed, Directory.Exists(failed) ? Path.GetFileName(Directory.GetDirectories(failed).FirstOrDefault() ?? "none") : "none");
        string runText = File.Exists(Path.Combine(run, "run.txt")) ? File.ReadAllText(Path.Combine(run, "run.txt")) : string.Empty;
        Check(File.Exists(Path.Combine(run, "input.json")) && new FileInfo(Path.Combine(run, "input.json")).Length > 100
            && runText.Contains("exit=7") && runText.Contains("boom") && runText.Contains("command line:"),
            $"a failed run leaves input.json and run.txt in FailedRunDir ({Path.GetFileName(run)})");
        Check(all.Any(l => l.Contains(" evidence: ")) && all.Any(l => l.Contains("exit=7") && l.Contains("stderr=\"stub solver went boom\""))
            && !all.Any(l => l.StartsWith("leftover", StringComparison.Ordinal)), "diagnostics: exit code, stderr and the evidence folder of the failed run");
        Check(Has(all.LastOrDefault() ?? string.Empty, "nest end:", "reason=EngineExit"), $"diagnostics: job end names the reason ({all.LastOrDefault()})");

        // A sink that throws does not disturb the job.
        Stub("quick");
        outcome = await service.NestAsync(Request() with { Diagnostics = _ => throw new InvalidOperationException("sink") }, null, CancellationToken.None, CancellationToken.None);
        Check(outcome.Sheets.Sum(s => s.ProducedPartCount) == 22, "a diagnostics sink that throws does not disturb the job");

        // Priority, processors and heartbeat interval asked for by the request (the performance settings).
        string capture = Path.Combine(dir, "limits.txt");
        Stub("quick:stay=1.2", capture);
        lock (lines) lines.Clear();
        outcome = await service.NestAsync(Request() with { SolverPriority = ProcessPriorityClass.BelowNormal, SolverAffinityMask = 0x3, HeartbeatSeconds = 0 },
            null, CancellationToken.None, CancellationToken.None);
        lock (lines) all = lines.ToList();
        var ends = Lines(capture, "priority=");
        Check(ends.Count >= 1 && ends.All(l => l.Contains("priority=BelowNormal") && l.Contains("affinity=3")),
            $"the solver runs with the priority and the processors the request asks for ({ends.FirstOrDefault()})");
        Check(Has(Line("solver run 1 start:"), "priority=BelowNormal", "affinity=0x3") && !all.Any(l => l.Contains(" heartbeat: ")),
            "diagnostics name the priority and affinity; heartbeat interval 0 turns the heartbeat off");
        Stub("quick:stay=1.2", capture);
        lock (lines) lines.Clear();
        await service.NestAsync(Request(), null, CancellationToken.None, CancellationToken.None);
        using (var app = Process.GetCurrentProcess())
            Check(Lines(capture, "priority=").Last().Contains($"priority={app.PriorityClass} affinity={StubSolver.Affinity(app)}"),
                "without them the solver keeps the app's priority and processors");

        // One rounding for the memory limit in every line (1279.6 MB is 1280 MB; the page's RUN START line rounds the same way).
        Stub("quick");
        lock (lines) lines.Clear();
        await service.NestAsync(Request() with { SolverMemoryLimitMb = 1279.6 }, null, CancellationToken.None, CancellationToken.None);
        lock (lines) all = lines.ToList();
        string LimitOf(string line) => line.Split(' ').FirstOrDefault(t => t.StartsWith("memory_limit=", StringComparison.Ordinal)) ?? "(none)";
        Check(Line("nest start:").Contains("memory_limit=1280MB (requested)") && Line("solver run 1 input:").Contains("memory_limit=1280MB "),
            $"the memory limit is rounded the same way in the job start and the run's input line ({LimitOf(Line("nest start:"))} / {LimitOf(Line("solver run 1 input:"))})");
    }

    // ── S9: without the solver executable the legacy heuristic says why its result is incomplete ──────────────────
    private static async Task LegacyFallback()
    {
        Stub(null!);
        var rules = new NestRules(10, 10, true, true);
        var parts = Enumerable.Range(0, 40).Select(i => Make("L" + i, 30, new List<Point2D> { new(0, 0), new(300 + 5 * i, 0), new(300 + 5 * i, 80),
            new(80, 80), new(80, 200 + 3 * i), new(0, 200 + 3 * i) })).ToList();
        var legacy = new PackingSolverNestingService(exePath: null);
        if (legacy.SolverAvailable) { Console.WriteLine("  (legacy fallback not tested: a solver executable is installed next to the tests)"); return; }
        var lines = new List<string>();
        var sw = Stopwatch.StartNew();
        var outcome = await legacy.NestAsync(new NestRequest(parts, TwoSizes, rules, 45, 2) { Diagnostics = line => { lock (lines) lines.Add(line); } },
            null, CancellationToken.None, CancellationToken.None);
        int placed = outcome.Sheets.Sum(s => s.ProducedPartCount);
        Console.WriteLine($"  legacy fallback: {placed}/1200 parts in {sw.Elapsed.TotalSeconds:0.0} s, {outcome.EndReason}: {outcome.EndReasonText}");
        Check(outcome.EngineName == "vana heuristika" && outcome.EndReason == NestEndReason.TimeLimit && outcome.EndReasonText.Contains("vana heuristika")
            && outcome.Stopped && sw.Elapsed.TotalSeconds < 10, $"legacy fallback out of time: reason TimeLimit ({outcome.EndReason})");
        Check(placed is > 0 and < 1200 && NestValidator.Validate(outcome.Sheets, rules).Count == 0
            && outcome.Skipped.Sum(s => s.Quantity) == 1200 - placed && outcome.Skipped.All(s => s.Reason == NestSkipReason.TimeBudget),
            $"legacy fallback keeps the parts placed within the budget ({placed}/1200), the rest is reported");
        Check(lines.Any(l => l.Contains("solver=missing")) && lines.Any(l => l.Contains("legacy heuristic")), "diagnostics say that the solver executable is missing");
    }

    // ── S3: several sheet sizes – algorithms, a set first, a set as the way out of the memory limit ───────────────
    private static async Task SeveralSizes(string self, string dir)
    {
        var rules = new NestRules(10, 10, true, true);
        const string treeAndKnapsack = "--use-tree-search 1 --use-sequential-single-knapsack 1 --use-dichotomic-search 0";
        const string knapsackOnly = "--use-tree-search 0 --use-sequential-single-knapsack 1 --use-dichotomic-search 0";
        List<Part> Sets() => Brackets().Select(p => { p.Quantity = 10; return p; }).ToList(); // 12 types × 10 = 10 sets
        string Extra(string line) => line[(line.IndexOf("extra=[", StringComparison.Ordinal) + 7)..].TrimEnd(']');
        List<string> Several(List<string> runs) => runs.Where(r => r.Contains("objective=variable-sized-bin-packing")).ToList();

        // The algorithms a several-size run is started with; one sheet size and the old behaviour get none.
        string capture = Path.Combine(dir, "sizes-default.txt");
        Stub("quick", capture);
        await new PackingSolverNestingService(exePath: self) { HomogeneousSheets = false }
            .NestAsync(new NestRequest(Brackets(), TwoSizes, rules, 90, 20), null, CancellationToken.None, CancellationToken.None);
        var runs = Several(Lines(capture));
        Check(runs.Count >= 1 && runs.All(r => Extra(r).StartsWith(treeAndKnapsack, StringComparison.Ordinal)),
            $"several sheet sizes: the solver runs tree search and sequential single knapsack side by side ({runs.Count} runs: {(runs.Count > 0 ? Extra(runs[0]) : "")})");
        // 2.7.27 (Jüri L9 "always the larger sheet first"): several sheet sizes reach the engine from the largest to the smallest
        // (the solver's tree search uses them in that order), unless the request keeps the user's chosen order.
        string Bins(string line) => line.Split(' ').FirstOrDefault(t => t.StartsWith("bins=", StringComparison.Ordinal))?[5..] ?? string.Empty;
        Check(runs.Count >= 1 && runs.All(r => Bins(r) == "2000x6000,1500x3000"),
            $"several sheet sizes go to the engine largest first by default (given 1500x3000, 2000x6000; engine {(runs.Count > 0 ? Bins(runs[0]) : "none")})");
        string keepCapture = Path.Combine(dir, "sizes-keep.txt");
        Stub("quick", keepCapture);
        await new PackingSolverNestingService(exePath: self) { HomogeneousSheets = false }
            .NestAsync(new NestRequest(Brackets(), TwoSizes, rules, 90, 20) { KeepSheetOrder = true }, null, CancellationToken.None, CancellationToken.None);
        var kept = Several(Lines(keepCapture));
        Check(kept.Count >= 1 && kept.All(r => Bins(r) == "1500x3000,2000x6000"),
            $"an order the user chose (KeepSheetOrder) reaches the engine as it is ({(kept.Count > 0 ? Bins(kept[0]) : "none")})");
        capture = Path.Combine(dir, "sizes-old.txt");
        Stub("quick", capture);
        await new PackingSolverNestingService(exePath: self) { HomogeneousSheets = false, SeveralSizes = PackingSolverNestingService.SeveralSizesSearch.SolverDefault }
            .NestAsync(new NestRequest(Brackets(), TwoSizes, rules, 90, 20), null, CancellationToken.None, CancellationToken.None);
        await new PackingSolverNestingService(exePath: self) { HomogeneousSheets = false }
            .NestAsync(new NestRequest(Brackets(), TwoSizes.Take(1).ToArray(), rules, 90, 20), null, CancellationToken.None, CancellationToken.None);
        runs = Lines(capture);
        // 2.7.27: the contract stays for the main search and every variant. The one explicit exception is the save-sheet search
        // of one sheet size (section "save"): it asks for the solver's not-anytime sequential value correction, because on Jüri's
        // TB Works job (07.10.2026, 15 sheets where 14 exist) that algorithm with fine shapes gave the fewer-sheet layout in every
        // measured run, while the anytime search with the solver's own choice reached it only after 78–115 s. It never runs with
        // several sheet sizes.
        var saveRuns = runs.Where(r => Extra(r).StartsWith(SaveSheetExtra, StringComparison.Ordinal)).ToList();
        var oneSizeRuns = runs.Where(r => !r.Contains("objective=variable-sized-bin-packing")).ToList();
        Check(runs.Count >= 2 && Several(runs).Count >= 1 && Several(runs).All(r => !r.Contains("--use-"))
            && oneSizeRuns.Count >= 1 && !oneSizeRuns[0].Contains("--use-") && oneSizeRuns.Except(saveRuns).All(r => !r.Contains("--use-"))
            && saveRuns.Count <= 1 && saveRuns.All(oneSizeRuns.Contains),
            $"the solver's own choice (SolverDefault) and one sheet size: no algorithm arguments, except the one save-sheet search of one sheet size ({saveRuns.Count} save-sheet run)");

        // A large job of sets: one set first, shown repeated; then all copies without the tree search, shown only if better.
        capture = Path.Combine(dir, "sizes-kit.txt");
        Stub("quick", capture);
        var lines = new List<string>();
        var shown = new List<NestProgress>();
        var kitFirst = new PackingSolverNestingService(exePath: self) { HomogeneousSheets = false, KitFirstCopies = 100 };
        var outcome = await kitFirst.NestAsync(new NestRequest(Sets(), TwoSizes, rules, 90, 20) { Diagnostics = l => { lock (lines) lines.Add(l); } },
            new SyncProgress<NestProgress>(p => { if (p.LayoutChanged && p.Sheets.Count > 0) shown.Add(p); }), CancellationToken.None, CancellationToken.None);
        runs = Several(Lines(capture));
        Check(runs.Count == 2 && Field(runs[0], "copies") == 12 && Extra(runs[0]).StartsWith(treeAndKnapsack, StringComparison.Ordinal)
            && Field(runs[1], "copies") == 120 && Extra(runs[1]).StartsWith(knapsackOnly, StringComparison.Ordinal),
            $"sets from {kitFirst.KitFirstCopies} copies on: one set is nested first, then all copies without the tree search ({string.Join(" / ", runs.Select(r => Field(r, "copies")))} copies)");
        Check(shown.Count >= 1 && shown[0].PlacedCount == 120 && shown[0].Sheets.All(s => s.RepeatCount == 10) && lines.Any(l => l.StartsWith("set first:", StringComparison.Ordinal)),
            $"the first layout shown is the set repeated ten times ({(shown.Count > 0 ? shown[0].Sheets.Count : 0)} layouts × 10)");
        Check(outcome.Sheets.Sum(s => s.ProducedPartCount) == 120 && outcome.EndReason == NestEndReason.None && NestValidator.Validate(outcome.Sheets, rules).Count == 0
            && outcome.Sheets.All(s => s.RepeatCount == 10) && outcome.RescuedFrom == NestEndReason.None,
            "the set's layout stays when the search over all copies is not better (nothing failed, so nothing was rescued)");

        // All copies are searched only when at least twice the set's time is left.
        capture = Path.Combine(dir, "sizes-kit-short.txt");
        Stub("quick:stay=2", capture);
        lock (lines) lines.Clear();
        outcome = await kitFirst.NestAsync(new NestRequest(Sets(), TwoSizes, rules, 90, 5, UseFullTime: true, PatienceSeconds: 0) { Diagnostics = l => { lock (lines) lines.Add(l); } },
            null, CancellationToken.None, CancellationToken.None);
        runs = Several(Lines(capture));
        Check(runs.Count == 1 && Field(runs[0], "copies") == 12 && outcome.Sheets.Sum(s => s.ProducedPartCount) == 120
            && lines.Any(l => l.StartsWith("search over all copies skipped", StringComparison.Ordinal)),
            "the search over all copies is skipped when less than twice the set's time is left");

        // The set gets no layout by its deadline (the solver overruns): the search over all copies is not started with no
        // time left – it could not give a layout and would only wait for the solver again (33.9 s instead of 18 s).
        capture = Path.Combine(dir, "sizes-kit-hang.txt");
        Stub("hang:max=60", capture);
        lock (lines) lines.Clear();
        var sw = Stopwatch.StartNew();
        outcome = await kitFirst.NestAsync(new NestRequest(Sets(), TwoSizes, rules, 90, 3, UseFullTime: true, PatienceSeconds: 0) { Diagnostics = l => { lock (lines) lines.Add(l); } },
            null, CancellationToken.None, CancellationToken.None);
        double hung = sw.Elapsed.TotalSeconds;
        runs = Several(Lines(capture));
        Console.WriteLine($"  set without a layout by the deadline: {runs.Count} solver run(s), {hung:0.0} s, {outcome.EndReason}");
        Check(runs.Count == 1 && Field(runs[0], "copies") == 12 && hung < 26 && outcome.EndReason == NestEndReason.TimeLimit
            && outcome.EndReasonText == "Ajalimiit sai täis enne esimest paigutust." && outcome.Sheets.Count == 0 && outcome.Stopped
            && outcome.Skipped.Sum(s => s.Quantity) == 120 && outcome.Skipped.All(s => s.Reason == NestSkipReason.TimeBudget),
            $"a set without a layout by the deadline: no search over all copies without time left ({runs.Count} runs, {hung:0.0} s, {outcome.EndReason})");

        // The search over all copies runs into the memory limit: one set is tried as the way out.
        capture = Path.Combine(dir, "sizes-rescue.txt");
        Stub("big:copies=100:step=10:cap=600", capture);
        lock (lines) lines.Clear();
        var guarded = new PackingSolverNestingService(exePath: self) { HomogeneousSheets = false, MemoryCheckInterval = TimeSpan.FromMilliseconds(50) };
        outcome = await guarded.NestAsync(new NestRequest(Sets(), TwoSizes, rules, 90, 30, UseFullTime: true, PatienceSeconds: 0)
            { SolverMemoryLimitMb = 250, Diagnostics = l => { lock (lines) lines.Add(l); } }, null, CancellationToken.None, CancellationToken.None);
        runs = Several(Lines(capture));
        Check(runs.Count == 2 && Field(runs[0], "copies") == 120 && Field(runs[1], "copies") == 12
            && lines.Any(l => l.Contains("solver run 1 end:") && l.Contains("killed(memory)")),
            "memory limit in the search over all copies: one set is nested instead");
        Check(outcome.Sheets.Sum(s => s.ProducedPartCount) == 120 && outcome.EndReason == NestEndReason.None && outcome.Skipped.Count == 0
            && NestValidator.Validate(outcome.Sheets, rules).Count == 0, $"the set's repeated layout is the result, complete and valid ({outcome.EndReason})");
        // The outcome says that the complete layout is the way out of the memory limit (the page tells the user: the result may be
        // worse than a full search); without the memory problem there is nothing to say.
        Check(outcome.RescuedFrom == NestEndReason.MemoryLimit && lines.Any(l => l.StartsWith("rescued:", StringComparison.Ordinal) && l.Contains("MemoryLimit")),
            $"the complete layout after a memory limit is marked as rescued from MemoryLimit, with a diagnostics line ({outcome.RescuedFrom})");

        // The same when the set was nested first (a large job): the search over all copies runs into the memory limit and the set's
        // layout stays – also a layout that may be worse than the full search.
        capture = Path.Combine(dir, "sizes-rescue-first.txt");
        Stub("big:copies=100:step=10:cap=600", capture);
        lock (lines) lines.Clear();
        var guardedFirst = new PackingSolverNestingService(exePath: self) { HomogeneousSheets = false, KitFirstCopies = 100, MemoryCheckInterval = TimeSpan.FromMilliseconds(50) };
        outcome = await guardedFirst.NestAsync(new NestRequest(Sets(), TwoSizes, rules, 90, 30, UseFullTime: true, PatienceSeconds: 0)
            { SolverMemoryLimitMb = 250, Diagnostics = l => { lock (lines) lines.Add(l); } }, null, CancellationToken.None, CancellationToken.None);
        Check(outcome.Sheets.Sum(s => s.ProducedPartCount) == 120 && outcome.EndReason == NestEndReason.None && outcome.RescuedFrom == NestEndReason.MemoryLimit
            && lines.Any(l => l.StartsWith("solver run 2 end:", StringComparison.Ordinal) && l.Contains("killed(memory)")),
            $"memory limit in the search after the set: the set's layout stays and is marked as rescued ({outcome.RescuedFrom})");
    }

    // ── 2.7.27: the save-sheet search of one sheet size (Jüri 07.10.2026: TB Works 15 sheets where 14 exist) ─────────────
    // The stub places every copy alone on its own sheet: 60 nearly empty sheets whose parts' own area fits far fewer, so the
    // search is always worth trying. Automatic budget 20 s, stretch 40 s.
    private static async Task SaveSheet(string self, string dir)
    {
        var rules = new NestRules(10, 10, true, true);
        var oneSize = TwoSizes.Take(1).ToArray();
        PackingSolverNestingService Automatic() => new(exePath: self) { HomogeneousSheets = false, TimeLimitSeconds = _ => 20 };
        string EndOf(List<string> lines, string kind) => lines.LastOrDefault(l => l.StartsWith("solver run ", StringComparison.Ordinal)
            && l.Contains(" end: kind=" + kind + " ", StringComparison.Ordinal)) ?? string.Empty;
        double Seconds(string line, string key)
        {
            string? token = line.Split(' ').FirstOrDefault(t => t.StartsWith(key + "=", StringComparison.Ordinal));
            return token != null && double.TryParse(token[(key.Length + 1)..].TrimEnd('s'), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : double.NaN;
        }
        async Task<(NestOutcome Outcome, List<string> Lines, List<NestProgress> Seen, double Seconds)> Run(string mode, string capture)
        {
            Stub(mode, capture);
            var lines = new List<string>();
            var seen = new List<NestProgress>();
            var sw = Stopwatch.StartNew();
            var outcome = await Automatic().NestAsync(new NestRequest(Brackets(), oneSize, rules, 90, 60) { Diagnostics = l => { lock (lines) lines.Add(l); } },
                new SyncProgress<NestProgress>(p => { lock (seen) seen.Add(p); }), CancellationToken.None, CancellationToken.None);
            double seconds = sw.Elapsed.TotalSeconds;
            lock (lines) lock (seen) return (outcome, lines.ToList(), seen.ToList(), seconds);
        }

        // One run after the main search, with the solver's not-anytime sequential value correction; the rest of the runs keep the
        // contract (no algorithm arguments). Status-only reports during it still say how long nothing has improved.
        string capture = Path.Combine(dir, "save-quick.txt");
        var (outcome, lines, seen, total) = await Run("quick", capture);
        var runs = Lines(capture);
        var save = runs.Where(r => ExtraArgs(r).StartsWith(SaveSheetExtra, StringComparison.Ordinal)).ToList();
        Check(save.Count == 1 && runs.IndexOf(save[0]) > 0 && runs.Except(save).All(r => !r.Contains("--use-")),
            $"one sheet size: one save-sheet run after the main search with the not-anytime sequential value correction, no algorithm arguments elsewhere ({runs.Count} runs: {(save.Count > 0 ? ExtraArgs(save[0]) : "none")})");
        Check(lines.Any(l => l.StartsWith("save sheet: 60 sheets", StringComparison.Ordinal) && l.Contains("budget"))
            && EndOf(lines, "save-sheet").Length > 0 && lines.Any(l => l.StartsWith("save sheet: no better layout", StringComparison.Ordinal)),
            $"diagnostics: the save-sheet search, its run and its answer ({lines.FirstOrDefault(l => l.StartsWith("save sheet:", StringComparison.Ordinal))})");
        var idle = seen.Where(p => !p.LayoutChanged).ToList();
        Check(idle.Count > 0 && idle.All(p => p.Stage.Contains("paranemist pole")) && idle.Any(p => p.Stage.Contains("otsin ühe lehe võrra väiksemat paigutust")),
            $"status-only reports during the save-sheet search say how long nothing improved ({idle.Count}: '{idle.LastOrDefault()?.Stage}')");
        Check(outcome.Sheets.Sum(s => s.ProducedPartCount) == 60 && outcome.EndReason == NestEndReason.None && NestValidator.Validate(outcome.Sheets, rules).Count == 0,
            "a save-sheet run that is not better leaves the main layout");

        // A fruitless run without any layout ends at its cap, far before the end of the stretch (40 s).
        capture = Path.Combine(dir, "save-silent.txt");
        (outcome, lines, seen, total) = await Run("quick:svc=silent", capture);
        string end = EndOf(lines, "save-sheet");
        string start = lines.FirstOrDefault(l => l.StartsWith("solver run ", StringComparison.Ordinal) && l.Contains(" start: kind=save-sheet ", StringComparison.Ordinal)) ?? string.Empty;
        string input = start.Length == 0 ? string.Empty
            : lines.FirstOrDefault(l => l.StartsWith($"solver run {start.Split(' ')[2]} input:", StringComparison.Ordinal)) ?? string.Empty;
        double cap = Seconds(input, "no_layout_limit"), used = Seconds(end, "elapsed");
        Console.WriteLine($"  save-sheet run without a layout: no-layout limit {cap:0.0} s, ended after {used:0.0} s, job {total:0.0} s");
        Check(end.Contains("first_layout=none") && cap <= 20.5 && used <= cap + 3 && total < 30
            && outcome.Sheets.Sum(s => s.ProducedPartCount) == 60 && outcome.EndReason == NestEndReason.None,
            $"a save-sheet run without a layout is capped and not waited for (no-layout limit {cap:0.0} s of the 38 s left, ended after {used:0.0} s, job {total:0.0} s of the 40 s stretch)");
        // Review 1: while that run has no layout the status still comes about once a second and its seconds count (2.7.27 first
        // version: one report at the start, "paranemist pole 0 s" for the whole run).
        var waiting = seen.Where(p => !p.LayoutChanged && p.Stage.Contains("otsin ühe lehe võrra väiksemat paigutust")).Select(p => IdleSeconds(p.Stage)).ToList();
        Check(waiting.Count >= used / 2 && waiting.Count > 0 && waiting.Max() >= used - 3 && waiting.Zip(waiting.Skip(1)).All(p => p.Second >= p.First),
            $"status-only reports during a save-sheet run without a layout come about once a second and count the seconds ({waiting.Count} in {used:0.0} s: {string.Join(" ", waiting)})");

        // A fruitless run that has a layout at once (no fewer sheets) and then nothing better gives up after a short idle window,
        // but (review 1) not before 10 s into the run: a solver whose layout with a sheet less comes seconds after its first ones
        // must get that far.
        capture = Path.Combine(dir, "save-idle.txt");
        (outcome, lines, _, total) = await Run("quick:svc=quick:svcstay=60", capture);
        end = EndOf(lines, "save-sheet");
        used = Seconds(end, "elapsed");
        Console.WriteLine($"  save-sheet run with a layout and nothing better: ended after {used:0.0} s, job {total:0.0} s");
        Check(end.Contains("ended=killed(done)") && used >= 9.9 && used < 13 && total < 25 && outcome.Sheets.Sum(s => s.ProducedPartCount) == 60,
            $"a save-sheet run whose layout saves no sheet and does not improve gives up soon after 10 s ({used:0.0} s, job {total:0.0} s)");
        capture = Path.Combine(dir, "save-later.txt");
        (outcome, lines, _, total) = await Run("quick:svc=quick:svclater=6:svcstay=60", capture);
        end = EndOf(lines, "save-sheet");
        used = Seconds(end, "elapsed");
        Console.WriteLine($"  save-sheet run whose layout with fewer sheets comes 6 s after its first one: ended after {used:0.0} s, job {total:0.0} s");
        Check(outcome.Sheets.Sum(s => Math.Max(1, s.RepeatCount)) == 12 && lines.Any(l => l.StartsWith("save sheet: 60 -> 12 sheets accepted", StringComparison.Ordinal))
              && used < 11 && NestValidator.Validate(outcome.Sheets, rules).Count == 0,
            $"a layout with fewer sheets 6 s after the save-sheet run's first one (about 5.6 s without improvement) is still taken (run {used:0.0} s, job {total:0.0} s)");

        // A run that saves sheets replaces the main layout and is shown.
        capture = Path.Combine(dir, "save-better.txt");
        (outcome, lines, seen, total) = await Run("quick:svc=quick:svcpack=1", capture);
        int sheets = outcome.Sheets.Sum(s => Math.Max(1, s.RepeatCount));
        Check(sheets == 12 && outcome.Sheets.Sum(s => s.ProducedPartCount) == 60 && NestValidator.Validate(outcome.Sheets, rules).Count == 0
            && lines.Any(l => l.StartsWith("save sheet: 60 -> 12 sheets accepted", StringComparison.Ordinal))
            && seen.Where(p => p.LayoutChanged).Select(p => p.Sheets.Sum(s => Math.Max(1, s.RepeatCount))).LastOrDefault() == 12,
            $"a save-sheet run with fewer sheets replaces the main layout and is shown ({sheets} sheets)");
        // Review 1: after a saved sheet the sparse-sheet pass may only shorten the last sheet (compact runs), never save again
        // (the repeated-set variant may still run before it).
        var afterSave = Kinds(lines).SkipWhile(k => k != "save-sheet").Skip(1).ToList();
        Check(afterSave.Where(k => k.StartsWith("sparse-", StringComparison.Ordinal)).All(k => k == "sparse-compact"),
            $"after a saved sheet only compact runs of the sparse-sheet pass follow ({(afterSave.Count == 0 ? "none" : string.Join(",", afterSave))})");

        // ── Review 1 (finding 1): Jüri's sparse-sheet pass after the save-sheet search ──
        // Twelve strips, each alone on a 3000 × 1500 sheet (the stub). Strips 1600 mm long: the least used sheet takes 1620 mm (54 %),
        // so the save-sheet search does not run, and in automatic mode the pass only shortens the last sheet – its compact runs on
        // groups smaller than the layout (5 and 8 of 12 sheets), at most 10 s – also after the main search's automatic early end
        // (patience 2 s; the first 2.7.27 skipped the pass there and lost 2.7.26's shorter last sheet on TB Works × 8/9/10).
        // Strips 1000 mm long: the least used sheet takes 1020 mm (34 %), the save-sheet search runs and finds nothing better; after
        // an early end the pass is skipped (Nesting.Responsiveness L×400). With an explicit time the pass is the whole one.
        var landscape = new[] { (3000.0, 1500.0, "3000×1500 mm") };
        List<string> Kinds(List<string> lines) => lines.Where(l => l.StartsWith("solver run ", StringComparison.Ordinal) && l.Contains(" start: kind=", StringComparison.Ordinal))
            .Select(l => l[(l.IndexOf(" start: kind=", StringComparison.Ordinal) + 13)..].Split(' ')[0]).ToList();
        async Task<(NestOutcome Outcome, List<string> Lines, List<NestProgress> Seen, double Seconds)> Strips(string mode, double length, bool fullTime = false)
        {
            Stub(mode);
            var lines = new List<string>();
            var seen = new List<NestProgress>();
            var sw = Stopwatch.StartNew();
            var service = new PackingSolverNestingService(exePath: self) { HomogeneousSheets = false, TimeLimitSeconds = _ => 40 };
            var request = new NestRequest(new[] { Make("riba", 12, Box(0, 0, length, 100)) }, landscape, rules, 90, fullTime ? 20 : 120, fullTime, PatienceSeconds: 2)
                { Diagnostics = l => { lock (lines) lines.Add(l); } };
            var result = await service.NestAsync(request, new SyncProgress<NestProgress>(p => { lock (seen) seen.Add(p); }), CancellationToken.None, CancellationToken.None);
            double seconds = sw.Elapsed.TotalSeconds;
            lock (lines) lock (seen) return (result, lines.ToList(), seen.ToList(), seconds);
        }
        bool Complete(NestOutcome o) => o.Sheets.Sum(s => s.ProducedPartCount) == 12 && o.Skipped.Count == 0 && NestValidator.Validate(o.Sheets, rules).Count == 0;

        var (stripOutcome, stripLines, stripSeen, stripTotal) = await Strips("quick:stay=60", 1600);
        var kinds = Kinds(stripLines);
        Console.WriteLine($"  sparse pass after an early end, least used sheet 54 %: runs {string.Join(",", kinds)}, job {stripTotal:0.0} s");
        Check(Complete(stripOutcome) && stripSeen.Any(p => p.Stage.Contains("lõpetan")) && !stripLines.Any(l => l.StartsWith("save sheet:", StringComparison.Ordinal))
              && kinds.SequenceEqual(new[] { "mixed", "sparse-compact", "sparse-compact" }) && stripTotal < 20,
            $"after an automatic early end with a least used sheet that is not sparse the sparse-sheet pass still shortens the last sheet: only compact runs on 5 and 8 of 12 sheets, capped ({string.Join(",", kinds)}; {stripTotal:0.0} s of the 40 s budget)");
        var shortening = stripSeen.Where(p => !p.LayoutChanged && p.Stage.Contains("lühendan viimast lehte")).ToList();
        Check(shortening.Count >= 5 && shortening.All(p => p.Stage.Contains("paranemist pole")),
            $"status-only reports during that pass say how long nothing improved and what is done ({shortening.Count}: '{shortening.LastOrDefault()?.Stage}')");

        (stripOutcome, stripLines, _, stripTotal) = await Strips("quick", 1600);
        kinds = Kinds(stripLines);
        Check(Complete(stripOutcome) && kinds.SequenceEqual(new[] { "mixed", "sparse-compact", "sparse-compact" }),
            $"automatic time, least used sheet not sparse, main search ended by itself: the same compact runs only ({string.Join(",", kinds)})");

        (stripOutcome, stripLines, _, stripTotal) = await Strips("quick:stay=60:svc=quick:svcstay=60", 1000);
        kinds = Kinds(stripLines);
        Console.WriteLine($"  sparse pass after an early end and a fruitless save-sheet search: runs {string.Join(",", kinds)}, job {stripTotal:0.0} s");
        Check(Complete(stripOutcome) && kinds.SequenceEqual(new[] { "mixed", "save-sheet" }) && stripLines.Any(l => l.StartsWith("sparse sheets: skipped", StringComparison.Ordinal))
              && stripTotal < 15,
            $"after an automatic early end and a save-sheet search that found nothing better the sparse-sheet pass is skipped ({string.Join(",", kinds)}; {stripTotal:0.0} s)");

        (stripOutcome, stripLines, _, _) = await Strips("quick", 1600, fullTime: true);
        kinds = Kinds(stripLines);
        Check(Complete(stripOutcome) && kinds.Contains("sparse-save-sheet") && kinds.Contains("sparse-compact"),
            $"explicit time: the whole sparse-sheet pass, its sheet-saving attempts too ({string.Join(",", kinds.Distinct())})");
    }

    /// <summary>N of a status text "… paranemist pole N s …" (-1 when it has none).</summary>
    private static int IdleSeconds(string stage)
    {
        var m = System.Text.RegularExpressions.Regex.Match(stage, @"paranemist pole (\d+) s");
        return m.Success ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : -1;
    }

    /// <summary>Synthetic sheet-metal plates: 60 % small, 30 % medium, 10 % long panels that only fit a 4 m or 6 m sheet; corner
    /// notches and a few small round holes. Many parts per sheet: the kind of job for which the solver's own choice with
    /// several sheet sizes (dichotomic search) gives no layout before its time limit ends.</summary>
    private static List<Part> Plates(int types, int quantity, int seed)
    {
        var rnd = new Random(seed);
        var parts = new List<Part>();
        for (int i = 0; i < types; i++)
        {
            double roll = rnd.NextDouble();
            double w = roll < 0.6 ? 60 + rnd.NextDouble() * 340 : roll < 0.9 ? 300 + rnd.NextDouble() * 1100 : 1500 + rnd.NextDouble() * 3700;
            double h = roll < 0.6 ? 40 + rnd.NextDouble() * 260 : roll < 0.9 ? 120 + rnd.NextDouble() * 600 : 150 + rnd.NextDouble() * 750;
            double n = Math.Min(w, h) * (0.05 + rnd.NextDouble() * 0.12);
            var rings = new List<List<Point2D>> { new() { new(n, 0), new(w, 0), new(w, h - n), new(w - n, h - n), new(w - n, h), new(0, h), new(0, n), new(n, n) } };
            int holes = rnd.Next(0, 5);
            for (int k = 0; k < holes; k++)
                rings.Add(Circle(2 * n + 8 + (w - 4 * n - 16) * (k + 0.5) / holes, h / 2, 3 + rnd.NextDouble() * Math.Min(6, h / 12), 24));
            parts.Add(Make($"plaat {i + 1}", quantity, rings.ToArray()));
        }
        return parts;
    }

    // ── S3 with the real solver: a first layout soon, every part placed, also for a job of sets ───────────────────
    private static async Task SeveralSizesRealSolver(string realSolver)
    {
        Stub(null!);
        var rules = new NestRules(10, 10, true, true);
        var four = new[] { (1500.0, 3000.0, "1500×3000 mm"), (2000.0, 6000.0, "2000×6000 mm"), (1500.0, 6000.0, "1500×6000 mm"), (1500.0, 4000.0, "1500×4000 mm") };
        var parts = Plates(60, 10, 20261001);
        int required = parts.Sum(p => p.Quantity);
        async Task<(NestOutcome Outcome, double First, double Total)> Run(PackingSolverNestingService service, NestRequest request)
        {
            var sw = Stopwatch.StartNew();
            double first = -1;
            var outcome = await service.NestAsync(request, new SyncProgress<NestProgress>(p =>
            {
                if (first < 0 && p.LayoutChanged && p.PlacedCount == required) first = sw.Elapsed.TotalSeconds;
            }), CancellationToken.None, CancellationToken.None);
            return (outcome, first, sw.Elapsed.TotalSeconds);
        }

        // Automatic time, as the page asks for it. (The memory limit keeps the test harmless on a busy PC.)
        int peak = 0;
        void Diagnostics(string line)
        {
            foreach (var token in line.Split(' '))
                if (token.StartsWith("peak_memory=", StringComparison.Ordinal) && int.TryParse(token["peak_memory=".Length..^2], out int mb))
                    lock (rules) peak = Math.Max(peak, mb);
        }
        var (auto, firstAuto, totalAuto) = await Run(new PackingSolverNestingService(exePath: realSolver),
            new NestRequest(parts, four, rules, 45) { SolverMemoryLimitMb = 1000, Diagnostics = Diagnostics });
        int placed = auto.Sheets.Sum(s => s.ProducedPartCount);
        Console.WriteLine($"  60 plate types × 10 on four sheet sizes, automatic time: {placed}/{required} parts, {auto.Sheets.Sum(s => Math.Max(1, s.RepeatCount))} sheets, "
            + $"first complete layout {firstAuto:0.0} s, done {totalAuto:0.0} s, solver memory {peak} MB, {auto.EndReason}");
        Check(placed == required && auto.Skipped.Count == 0 && NestValidator.Validate(auto.Sheets, rules).Count == 0,
            $"several sheet sizes, automatic time: all {required} parts placed and valid ({placed}/{required}, {auto.EndReason} {auto.EndReasonText})");
        Check(firstAuto is >= 0 and <= 30, $"several sheet sizes: the first complete layout is shown within 30 s ({firstAuto:0.0} s)");
        Check(totalAuto <= 60 + 20, $"the job ends within its automatic budget ({totalAuto:0.0} s)");

        // The same job as sets: one set first.
        var (sets, firstSets, totalSets) = await Run(new PackingSolverNestingService(exePath: realSolver) { KitFirstCopies = 300 },
            new NestRequest(parts, four, rules, 45, 30, UseFullTime: true) { SolverMemoryLimitMb = 1000 });
        placed = sets.Sheets.Sum(s => s.ProducedPartCount);
        Console.WriteLine($"  the same as sets (one set first): {placed}/{required} parts, {sets.Sheets.Sum(s => Math.Max(1, s.RepeatCount))} sheets, {sets.Sheets.Count} layouts, "
            + $"first complete layout {firstSets:0.0} s, done {totalSets:0.0} s");
        Check(placed == required && NestValidator.Validate(sets.Sheets, rules).Count == 0 && firstSets is >= 0 and <= 15,
            $"one set first: all parts placed and valid, first complete layout within 15 s ({firstSets:0.0} s)");
    }

    // ── S5: the solver is in a job object, so it dies with the app ────────────────────────────────────────────────
    private static void OrphanSolver(string self, string dir)
    {
        string capture = Path.Combine(dir, "orphan.txt");
        var start = new ProcessStartInfo(self) { UseShellExecute = false, CreateNoWindow = true };
        start.ArgumentList.Add(NestHost.Switch);
        start.ArgumentList.Add(capture);
        int solverPid = 0;
        using (var host = Process.Start(start)!)
        {
            try
            {
                var sw = Stopwatch.StartNew();
                while (solverPid == 0 && sw.Elapsed.TotalSeconds < 20 && !host.HasExited)
                {
                    Thread.Sleep(100);
                    var lines = Lines(capture);
                    if (lines.Count > 0) solverPid = Field(lines[0], "pid");
                }
            }
            finally { try { host.Kill(entireProcessTree: false); } catch (InvalidOperationException) { } }
            host.WaitForExit(5000);
        }
        bool gone = false;
        if (solverPid != 0)
        {
            var sw = Stopwatch.StartNew();
            while (!gone && sw.Elapsed.TotalSeconds < 5)
            {
                try { using var p = Process.GetProcessById(solverPid); gone = p.HasExited; }
                catch (ArgumentException) { gone = true; }
                if (!gone) Thread.Sleep(100);
            }
            if (!gone)
                try { using var p = Process.GetProcessById(solverPid); p.Kill(); } catch (ArgumentException) { } catch (InvalidOperationException) { }
        }
        Check(solverPid != 0 && gone, $"the solver process ends when the app process is killed (solver pid {solverPid})");
    }
}

/// <summary>The test exe as a stand-in for the app: runs one nest job with the hanging stub solver until it is killed.</summary>
static class NestHost
{
    public const string Switch = "--nest-host";

    public static async Task<int> RunAsync(string[] args)
    {
        Environment.SetEnvironmentVariable(StubSolver.ModeVar, "hang:max=30");
        Environment.SetEnvironmentVariable(StubSolver.CaptureVar, args[1]);
        // This process is killed in the middle of the run, so its work folder stays behind: it goes into the test's own
        // folder (removed with it), not into %TEMP%\FinestSteelNest, where the app would report it as a crashed run.
        var service = new PackingSolverNestingService(exePath: Environment.ProcessPath)
            { WorkRoot = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(args[1]))!, "host-work") };
        var part = new Part { Name = "plaat", WidthMm = 200, HeightMm = 100, Quantity = 4, MaterialKey = "S355", ThicknessMm = 10 };
        await service.NestAsync(new NestRequest(new[] { part }, new[] { (1500.0, 3000.0, "1500×3000 mm"), (2000.0, 6000.0, "2000×6000 mm") },
            new NestRules(10, 10), 90, 60, UseFullTime: true), null, CancellationToken.None, CancellationToken.None);
        return 0;
    }
}
