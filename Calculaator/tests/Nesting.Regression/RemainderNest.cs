// Kiri v2 (Jüri 08.11): „Kui on positsioon mille kogus on piisavalt suur et eelnevalt kasutab ära kogu lehe siis hiljem osalist kogust mis üle jääb ei pane
// teiste detailidega enam kokku järgmistel lehel … puudu olevad detailid paneb nesti lõpus iga eraldi lehele (6,7,8) ja jätab suured jäägid.”
// Sünteetiline töö nagu kirja paigutused: kolm lehe täitvat tüüpi (täislehed + ülejääk) ja kolm väikest tüüpi. Kiire nesting: ühe tüübi täislehed jäävad,
// kõigi tüüpide ülejäägid ja väikesed tüübid pakitakse koos; lõpus hõredad lehed kokku (ConsolidateAsync). Võltslahendajaga (StubSolver.cs, valik mix).
using System.Diagnostics;
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Services;

static class RemainderNest
{
    private static void Check(bool condition, string name) => SolverRobustness.Check(condition, name);

    private static Part Box(string id, double w, double h, int quantity) => new()
    {
        Id = id, Name = id, Quantity = quantity, MaterialKey = "S355", ThicknessMm = 10, WidthMm = w, HeightMm = h,
        Outlines = new() { new() { new(0, 0), new(w, 0), new(w, h), new(0, h) } }
    };

    private static int Physical(IEnumerable<NestSheet> sheets) => sheets.Sum(s => Math.Max(1, s.RepeatCount));

    private static string Layouts(IEnumerable<NestSheet> sheets) => string.Join(" + ", sheets.Select(s =>
        $"{string.Join("/", s.PlacedParts.GroupBy(p => p.Part.Id).Select(g => $"{g.Key}{g.Count()}"))}{(s.RepeatCount > 1 ? $"×{s.RepeatCount}" : "")}"));

    public static async Task RunAsync(string self, string dir)
    {
        var sheet = new[] { (3000.0, 1500.0, "3000×1500 mm") };
        var rules = new NestRules(10, 10, true, true);
        // A, B, C fill whole sheets (2, 1 and 1 sheets) and leave 50, 12 and 9 copies; D, E, F are small quantities.
        var parts = new[] { Box("A", 180, 160, 290), Box("B", 300, 200, 75), Box("C", 250, 120, 130), Box("D", 400, 300, 6), Box("E", 150, 150, 20), Box("F", 500, 100, 10) };
        int copies = parts.Sum(p => p.Quantity);
        var big = new HashSet<string> { "A", "B", "C" };

        async Task<(NestOutcome Outcome, double Seconds, List<string> Diag)> Nest(string mode, bool quick, Action<PackingSolverNestingService>? setup = null, double budget = 300)
        {
            Environment.SetEnvironmentVariable(StubSolver.ModeVar, mode);
            var service = new PackingSolverNestingService(exePath: self);
            setup?.Invoke(service);
            var diag = new List<string>();
            var clock = Stopwatch.StartNew();
            var outcome = await service.NestAsync(new NestRequest(parts, sheet, rules, 90, budget)
                { Quick = quick, Diagnostics = l => { lock (diag) diag.Add(FormattableString.Invariant($"[{clock.Elapsed.TotalSeconds:0.00}] {l}")); } },
                null, CancellationToken.None, CancellationToken.None);
            return (outcome, clock.Elapsed.TotalSeconds, diag);
        }
        // A sheet that holds only the leftover of one sheet-filling type (fewer copies than that type's full sheet): the tester's layouts 6, 7 and 8.
        int RemainderSheets(IReadOnlyList<NestSheet> sheets)
        {
            var full = sheets.Where(s => s.RepeatCount >= 1 && s.PlacedParts.Select(p => p.Part.Id).Distinct().Count() == 1)
                .GroupBy(s => s.PlacedParts[0].Part.Id).ToDictionary(g => g.Key, g => g.Max(s => s.PlacedParts.Count));
            return sheets.Count(s => s.RepeatCount <= 1 && s.PlacedParts.Count > 0 && s.PlacedParts.Select(p => p.Part.Id).Distinct().Count() == 1
                && big.Contains(s.PlacedParts[0].Part.Id) && s.PlacedParts.Count < full[s.PlacedParts[0].Part.Id]);
        }
        // The whole one-type sheets of the sheet-filling types: "type per-sheet×sheets".
        string FullSheets(IReadOnlyList<NestSheet> sheets)
        {
            var single = sheets.Where(s => s.PlacedParts.Count > 0 && s.PlacedParts.Select(p => p.Part.Id).Distinct().Count() == 1 && big.Contains(s.PlacedParts[0].Part.Id)).ToList();
            return string.Join(", ", single.GroupBy(s => s.PlacedParts[0].Part.Id).OrderBy(g => g.Key).Select(g =>
            {
                int most = g.Max(s => s.PlacedParts.Count);
                return $"{g.Key} {most}×{g.Where(s => s.PlacedParts.Count == most).Sum(s => Math.Max(1, s.RepeatCount))}";
            }));
        }
        void Show(string label, NestOutcome o, double t, List<string> d)
        {
            Console.WriteLine(FormattableString.Invariant($"  {label}: {Physical(o.Sheets)} sheets, {o.Sheets.Sum(s => s.ProducedPartCount)}/{copies}, {t:0.0} s: {Layouts(o.Sheets)}"));
            foreach (var l in d.Where(l => l.Contains("quick:") || l.Contains("consolidate") || l.Contains("sparse sheets"))) Console.WriteLine("    " + l[..Math.Min(l.Length, 220)]);
        }

        // ── The tester's case: a solver that combines part types (mix=1). Before: every leftover on its own sheet of its pattern. ──
        // (Jüri 18.11: the search over all copies after the one-type sheets – QuickMixedRace – is off here: these checks are about the one-type route itself.)
        var (before, tb, db) = await Nest("quick:pack=1:mix=1", true, s => { s.QuickMixedRemainders = false; s.ConsolidateSparse = false; s.QuickMixedRace = false; });
        var (after, ta, da) = await Nest("quick:pack=1:mix=1", true, s => s.QuickMixedRace = false);
        Show("before (leftovers on their own pattern sheets)", before, tb, db);
        Show("after (leftovers nested together)", after, ta, da);
        Check(RemainderSheets(before.Sheets) == 3 && db.Any(l => l.Contains("copies left on one more sheet of the same pattern")),
            $"kiri v2, before: the leftovers of the three sheet-filling types each on its own sheet ({RemainderSheets(before.Sheets)} such sheets, {Physical(before.Sheets)} sheets)");
        Check(after.Sheets.Sum(s => s.ProducedPartCount) == copies && NestValidator.Validate(after.Sheets, rules).Count == 0 && RemainderSheets(after.Sheets) == 0
              && Physical(after.Sheets) < Physical(before.Sheets) && ta < 10.8 && da.Any(l => l.Contains("nested together with")),
            $"kiri v2, quick: the full one-type sheets stay, all leftovers nested together with the other parts: {Physical(before.Sheets)} -> {Physical(after.Sheets)} sheets, no leftover-only sheet, valid, {ta:0.0} s");
        Check(FullSheets(after.Sheets) == FullSheets(before.Sheets) && FullSheets(after.Sheets).Length > 0,
            $"…the whole one-type sheets are the same as before, floor(quantity / per sheet) of each type ({FullSheets(after.Sheets)})");

        // ── Jüri 18.11: quick nesting with several types – after the one-type sheets one search over all copies in the time left (QuickMixedRace);
        //    a strictly better complete layout replaces them, never a worse one, still within the quick cap. ──
        var (raced, tr, dr) = await Nest("quick:pack=1:mix=1", true);
        Show("quick, then a search over all copies", raced, tr, dr);
        Check(raced.Sheets.Sum(s => s.ProducedPartCount) == copies && NestValidator.Validate(raced.Sheets, rules).Count == 0 && Physical(raced.Sheets) <= Physical(after.Sheets)
              && tr < 10.8 && dr.Any(l => l.Contains("quick: search over all copies")),
            $"kiri v2 + 18.11, quick: the search over all copies after the one-type sheets is never worse ({Physical(after.Sheets)} -> {Physical(raced.Sheets)} sheets, valid, {tr:0.0} s)");

        // ── A solver that keeps one type per sheet in its normal runs and combines them only when it must use fewer sheets (mix=2): the consolidation merges
        //    the sparse sheets at the end of quick nesting. ──
        var (sparse, ts, ds) = await Nest("quick:pack=1:mix=2", true, s => s.ConsolidateSparse = false);
        var (merged, tm, dm) = await Nest("quick:pack=1:mix=2", true);
        Show("quick, no consolidation", sparse, ts, ds);
        Show("quick, consolidation", merged, tm, dm);
        Check(merged.Sheets.Sum(s => s.ProducedPartCount) == copies && NestValidator.Validate(merged.Sheets, rules).Count == 0 && Physical(merged.Sheets) < Physical(sparse.Sheets)
              && tm < 10.8 && dm.Any(l => l.Contains("consolidate:") && l.Contains("->")),
            $"kiri v2, quick: the sparsest sheets nested together on fewer sheets at the end: {Physical(sparse.Sheets)} -> {Physical(merged.Sheets)} sheets, valid, {tm:0.0} s (cap 10 s)");

        // ── Täpsem nesting: the same solver, consolidation from the group's budget. ──
        var (fullOff, tfo, dfo) = await Nest("quick:pack=1:mix=2", false, s => s.ConsolidateSparse = false, budget: 30);
        var (fullOn, tfn, dfn) = await Nest("quick:pack=1:mix=2", false, budget: 30);
        Show("Täpsem, no consolidation", fullOff, tfo, dfo);
        Show("Täpsem, consolidation", fullOn, tfn, dfn);
        Check(fullOn.Sheets.Sum(s => s.ProducedPartCount) == copies && NestValidator.Validate(fullOn.Sheets, rules).Count == 0 && Physical(fullOn.Sheets) <= Physical(fullOff.Sheets)
              && Physical(fullOn.Sheets) <= Physical(merged.Sheets) + 1,
            $"kiri v2, Täpsem: complete and valid, not more sheets than without the consolidation ({Physical(fullOff.Sheets)} -> {Physical(fullOn.Sheets)} sheets, {tfn:0.0} s)");

        // ── The window: a few nearly empty sheets are the smallest group that can save a sheet. ──
        NestSheet Sheet(string id, double w, double h, int n, int repeat = 1)
        {
            var s = new NestSheet { Width = 3000, Height = 1500, RepeatCount = repeat };
            for (int k = 0; k < n; k++) s.PlacedParts.Add(new PlacedPart { Part = Box(id, w, h, 1), X = 10 + k % 10 * (w + 10), Y = 10 + k / 10 * (h + 10), Width = w, Height = h });
            return s;
        }
        var items = new[] { "A", "B", "C" }.Select((id, i) => { var p = Box(id, 180, 160, 1); return new PackingSolverNestingService.ItemType(p, p.Outlines, new[] { 0 }, false); }).ToList();
        var layout = new List<NestSheet> { Sheet("A", 180, 160, 120, 2), Sheet("B", 180, 160, 60), Sheet("C", 180, 160, 30), Sheet("A", 180, 160, 2) };
        int window = PackingSolverNestingService.ConsolidationWindow(layout, items, sheet, rules);
        int none = PackingSolverNestingService.ConsolidationWindow(new List<NestSheet> { Sheet("A", 180, 160, 120, 3) }, items, sheet, rules);
        Check(window == 2 && none == 0 && PackingSolverNestingService.ConsolidationWindow(layout, items, new[] { sheet[0], sheet[0] }, rules) == 0,
            $"consolidation window: the two sparsest sheets (2 + 30 parts) fit one ({window}); full sheets give none ({none}); several sheet sizes none");
        Environment.SetEnvironmentVariable(StubSolver.ModeVar, null);
    }
}
