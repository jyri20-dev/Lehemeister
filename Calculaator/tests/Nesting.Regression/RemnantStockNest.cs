// Jüri 10.11 (jäägiladu): laojääk Lehe formaatides – mootor täidab ühe jäägilehe (NestRequest.SingleSheet = knapsack, üks leht), ülejäänud detailid
// lähevad täislehtedele (RemnantFirstNesting). Võltslahendajaga (StubSolver.cs): kontrollitakse mootori käike (eesmärk, lehed) ja tulemust.
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Services;

static class RemnantStockNest
{
    private static void Check(bool condition, string name) => SolverRobustness.Check(condition, name);

    private static Part Box(string id, double w, double h, int quantity) => new()
    {
        Id = id, Name = id, Quantity = quantity, MaterialKey = "S355", ThicknessMm = 5, WidthMm = w, HeightMm = h,
        Outlines = new() { new() { new(0, 0), new(w, 0), new(w, h), new(0, h) } }
    };

    public static async Task RunAsync(string self, string dir)
    {
        var rules = new NestRules(10, 10, true, false);
        var parts = new List<Part> { Box("A", 300, 200, 12), Box("B", 400, 250, 5) };
        int copies = parts.Sum(p => p.Quantity);
        var full = new[] { (3000.0, 1500.0, "3000×1500 mm") };
        var remnant = new StockRemnantSheet("11111111-2222-3333-4444-555555555555", "J-0012", 1000, 800, "S355", 5);
        string capture = Path.Combine(dir, "remnant-capture.txt");
        Environment.SetEnvironmentVariable(StubSolver.ModeVar, "quick:pack=1:mix=1");
        Environment.SetEnvironmentVariable(StubSolver.CaptureVar, capture);
        try
        {
            var service = new PackingSolverNestingService(exePath: self);
            var diag = new List<string>();
            var request = new NestRequest(parts, full, rules, 90, 30) { Diagnostics = l => { lock (diag) diag.Add(l); } };

            // Mootori ühe lehe käik: üks leht jäägi mõõdus, kordus 1, ülejäänu paigutamata (ei ole „vahele jäetud”).
            var single = await service.NestAsync(request with { Sheets = new[] { (remnant.Width, remnant.Height, remnant.Label) }, SingleSheet = true, TimeLimitSeconds = 5 },
                null, CancellationToken.None, CancellationToken.None);
            var lines = File.Exists(capture) ? File.ReadAllLines(capture).Where(l => l.Contains("objective")).ToList() : new();
            Check(single.Sheets.Count == 1 && single.Sheets[0].RepeatCount == 1 && single.Sheets[0].Width == 1000 && single.Sheets[0].PlacedParts.Count is > 0 and < 17
                  && NestValidator.Validate(single.Sheets, rules).Count == 0 && single.Skipped.Count == 0,
                $"jäägiladu: SingleSheet – üks jäägileht 1000 × 800 ({single.Sheets.Sum(s => s.PlacedParts.Count)} detaili), kordus 1, kehtiv, ülejäänu pole „vahele jäetud”");
            Check(lines.Count >= 1 && lines.All(l => l.Contains("knapsack") && l.Contains("bins=1000x800")) && diag.Any(l => l.Contains("single sheet 1000x800")),
                $"jäägiladu: mootor sai knapsacki ühe jäägilehega ({string.Join(" | ", lines.Select(l => l.Length > 120 ? l[..120] : l))})");

            // Jäägid enne täislehti: jäägi käik (knapsack), siis täislehed (bin packing) ülejäänud detailidega.
            File.Delete(capture);
            var outcome = await RemnantFirstNesting.NestAsync(service, request, new[] { remnant }, null, CancellationToken.None, CancellationToken.None);
            var runs = File.ReadAllLines(capture).Where(l => l.Contains("objective")).ToList();
            Check(outcome.Sheets.Count > 1 && outcome.Sheets[0].IsStockRemnant && outcome.Sheets[0].SheetName == "Jääk J-0012" && outcome.Sheets.Count(s => s.IsStockRemnant) == 1
                  && outcome.Sheets.Skip(1).All(s => s.Width == 3000) && outcome.Sheets.Sum(s => s.ProducedPartCount) == copies && outcome.Skipped.Count == 0
                  && NestValidator.Validate(outcome.Sheets, rules).Count == 0,
                $"jäägiladu: jääk J-0012 esimesena ({outcome.Sheets[0].PlacedParts.Count} detaili), ülejäänud {copies - outcome.Sheets[0].PlacedParts.Count} täislehtedel, kõik {copies} paigutatud, kehtiv");
            Check(runs.Count >= 2 && runs[0].Contains("knapsack") && runs[0].Contains("bins=1000x800") && runs.Skip(1).All(l => l.Contains("bins=3000x1500") && !l.Contains("1000x800")),
                "jäägiladu: esimene mootori käik on jäägi knapsack, järgmised ainult täislehtedega");
        }
        finally
        {
            Environment.SetEnvironmentVariable(StubSolver.ModeVar, null);
            Environment.SetEnvironmentVariable(StubSolver.CaptureVar, null);
        }
    }
}
