using System.Windows.Controls;
using FinestSteelCalculator.App.Wpf;
using FinestSteelCalculator.App.Wpf.Views;
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;

/// <summary>
/// 2.7.17 (U5) osalise paigutuse / mootorivea olekutekst: põhjus üks kord koos arvu ja paari esimese nimega, mitte iga detaili kohta
/// (2.7.16: mälupuuduse katses 1175 nime ja 1175 korda sama põhjus ühel olekureal). Päris NestPage.BtnBuildNest_Click võltsmootoriga.
/// </summary>
sealed class NestStatusSmoke : ISmokeSection
{
    public string Title => "nesting status text for engine errors and partial layouts (2.7.17 U5)";

    sealed class FakeEngine(Func<NestRequest, NestOutcome> answer) : INestingService, IAnytimeNestingService
    {
        public Task<IReadOnlyList<NestSheet>> BuildNestAsync(IEnumerable<Part> parts, double sheetWidth, double sheetHeight, double gap, double margin,
            CancellationToken cancellationToken = default, int rotationStepDeg = 90, bool trueShape = true, bool useHoles = false)
            => Task.FromResult<IReadOnlyList<NestSheet>>(Array.Empty<NestSheet>());
        public Task<IReadOnlyList<NestSheet>> BuildNestMultiAsync(IEnumerable<Part> parts, IReadOnlyList<(double Width, double Height, string Name)> sheetOptions,
            double gap, double margin, CancellationToken cancellationToken = default, int rotationStepDeg = 90, bool trueShape = true, bool useHoles = false)
            => Task.FromResult<IReadOnlyList<NestSheet>>(Array.Empty<NestSheet>());
        public Task<NestOutcome> NestAsync(NestRequest request, IProgress<NestProgress>? progress, CancellationToken stop, CancellationToken cancel)
            => Task.FromResult(answer(request));
    }

    public void Run(SmokeContext ctx)
    {
        var check = ctx.Check;
        var savedRows = SharedState.CalcRows.ToList();
        var savedSheets = SharedState.NestSheets;
        var savedOrigin = SharedState.NestOrigin;
        double? savedThickness = SharedState.SelectedThicknessMm;
        string savedPriority = SharedState.SheetPriorityMode;
        using var log = NestSmokeData.TemporaryLog();
        string nestLog = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"calculaator-smoke-nest-{Environment.ProcessId}-{Guid.NewGuid():N}.log");
        try
        {
            SharedState.SelectedThicknessMm = 10;
            const string engineError = "nesting-mootor lõpetas veaga (-1073741571)";

            // (a) the engine failed on the whole job: 1175 part types, nothing placed (the low-memory run of the investigation)
            string all = Build(ctx, nestLog, 1175, request => new NestOutcome(Array.Empty<NestSheet>(), Array.Empty<NestViolation>(), false, TimeSpan.FromSeconds(1), "Fake")
            { Rules = request.Rules, Skipped = request.Parts.Select(p => new NestSkippedPart(p, p.Quantity, NestSkipReason.EngineError, engineError)).ToList() });
            int reasons = Count(all, engineError), names = Count(all, "R-");
            check(all.StartsWith("Osaline paigutus: 0/11750 detaili", StringComparison.Ordinal) && reasons == 1 && names is >= 1 and <= 5 && all.Contains("1175") && all.Length < 400,
                $"engine error on 1175 part types: the reason once, the count and the first few names ({reasons} × reason, {names} names, {all.Length} characters): {Shorten(all)}");

            // (b) partial layout with two different reasons and a row that is simply missing copies
            string mixed = Build(ctx, nestLog, 12, request =>
            {
                var parts = request.Parts.ToList();
                var placed = NestSmokeData.Shelf(parts.Take(6));                                  // rows 0–5 fully placed
                var skipped = parts.Skip(6).Take(3).Select(p => new NestSkippedPart(p, p.Quantity, NestSkipReason.NotPlaced, "mootor ei leidnud kohta"))
                    .Concat(parts.Skip(9).Take(2).Select(p => new NestSkippedPart(p, p.Quantity, NestSkipReason.NoFit, "ei mahu ühelegi lehele"))).ToList();
                return new NestOutcome(placed, Array.Empty<NestViolation>(), false, TimeSpan.FromSeconds(1), "Fake") { Rules = request.Rules, Skipped = skipped };
            });
            check(mixed.StartsWith("Osaline paigutus: 60/120 detaili", StringComparison.Ordinal) && Count(mixed, "mootor ei leidnud kohta") == 1 && Count(mixed, "ei mahu ühelegi lehele") == 1
                  && mixed.Contains("R-0006") && mixed.Contains("R-0009") && mixed.Contains("R-0011"),
                $"partial layout: each reason once with its parts, a row without a reason is still named: {Shorten(mixed)}");

            // (c) a few parts: every name is listed, with its quantity, as before
            string few = Build(ctx, nestLog, 3, request => new NestOutcome(NestSmokeData.Shelf(request.Parts.Take(2)), Array.Empty<NestViolation>(), false, TimeSpan.FromSeconds(1), "Fake")
            { Rules = request.Rules, Skipped = request.Parts.Skip(2).Select(p => new NestSkippedPart(p, p.Quantity, NestSkipReason.NoFit, "ei mahu ühelegi lehele")).ToList() });
            check(few.StartsWith("Osaline paigutus: 20/30 detaili", StringComparison.Ordinal) && few.Contains("R-0002 ×10") && Count(few, "ei mahu ühelegi lehele") == 1,
                $"partial layout with one unplaced row: its name, quantity and reason: {Shorten(few)}");

            // (d) stopped / time limit with other reasons: the same short form
            string stopped = Build(ctx, nestLog, 400, request => new NestOutcome(Array.Empty<NestSheet>(), Array.Empty<NestViolation>(), true, TimeSpan.FromSeconds(1), "Fake")
            { Rules = request.Rules, Skipped = request.Parts.Select(p => new NestSkippedPart(p, p.Quantity, NestSkipReason.EngineError, engineError)).ToList() });
            check(Count(stopped, engineError) == 1 && Count(stopped, "R-") <= 5 && stopped.Length < 400,
                $"stopped run with an engine error on 400 part types: the reason once ({stopped.Length} characters): {Shorten(stopped)}");
        }
        finally
        {
            SharedState.CalcRows.Clear();
            foreach (var r in savedRows) SharedState.CalcRows.Add(r);
            SharedState.NestSheets = savedSheets;
            SharedState.NestOrigin = savedOrigin;
            SharedState.SelectedThicknessMm = savedThickness;
            SharedState.SheetPriorityMode = savedPriority;
            try { System.IO.File.Delete(nestLog); } catch (System.IO.IOException) { }
        }
    }

    static int Count(string text, string what)
    {
        int n = 0;
        for (int i = text.IndexOf(what, StringComparison.Ordinal); i >= 0; i = text.IndexOf(what, i + what.Length, StringComparison.Ordinal)) n++;
        return n;
    }
    static string Shorten(string text) => text.Length <= 300 ? text : text[..300] + $"… (+{text.Length - 300})";

    /// <summary>Runs the real BtnBuildNest_Click with a fake engine and returns the status line.</summary>
    static string Build(SmokeContext ctx, string nestLog, int rowCount, Func<NestRequest, NestOutcome> answer)
    {
        var rows = SharedState.CalcRows;
        NestSmokeData.FillRows(Enumerable.Range(0, rowCount).Select(i => NestSmokeData.Row($"R-{i:0000}", i % 40, 10)));
        var nest = new NestPage(new FakeEngine(answer));
        ctx.Exercise(nest);
        NestSmokeData.Set(nest, "_activeNestLogFile", nestLog);              // the page's nest log goes to a temporary file
        NestSmokeData.Invoke(nest, "BtnBuildNest_Click", null, null);
        NestSmokeData.PumpUntil(() => !(bool)NestSmokeData.Get(nest, "_isBusy")!, 120);
        NestSmokeData.PumpUntil(() => false, 0.1);
        string status = ((TextBlock)nest.FindName("TxtStatus")).Text;
        rows.Clear();
        return status;
    }
}
