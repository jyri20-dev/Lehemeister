using System.Diagnostics;
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Services;

namespace Nesting.Quality;

/// <summary>dotnet run -c Release --project tests/Nesting.Quality -- measure [name filter] [auto | seconds] [allholes] [diag]
/// Prints one before/after table row per scenario for the current service (automatic time by default).
/// "allholes" sends every hole to the solver as before 2.7.17 (<see cref="PackingSolverNestingService.DropUselessHoles"/> off).</summary>
public static class Measure
{
    /// <summary>"diag" on the command line: print the service's diagnostics lines (solver runs) with the job's clock.</summary>
    public static bool Diagnostics { get; set; }

    public static async Task<Row> RunAsync(PackingSolverNestingService service, Scenario sc, string variant, double? seconds = null,
        List<NestProgress>? seen = null)
    {
        var parts = sc.Parts();
        var sheets = new[] { (sc.SheetW, sc.SheetH, "leht") };
        var request = seconds is { } s
            ? new NestRequest(parts, sheets, sc.Rules, sc.Step, s, UseFullTime: true)
            : new NestRequest(parts, sheets, sc.Rules, sc.Step);
        var sw = Stopwatch.StartNew();
        double first = -1;
        if (Diagnostics) request = request with { Diagnostics = line => Console.WriteLine($"    [{sw.Elapsed.TotalSeconds,6:0.00}] {line}") };
        var outcome = await service.NestAsync(request, new SyncProgress<NestProgress>(p =>
        {
            seen?.Add(p);
            if (first < 0 && p.LayoutChanged && p.Sheets.Count > 0) first = sw.Elapsed.TotalSeconds;
        }), CancellationToken.None, CancellationToken.None);
        double total = sw.Elapsed.TotalSeconds;
        bool valid = NestValidator.Validate(outcome.Sheets, sc.Rules).Count == 0;
        return Row.Of(sc.Name, variant, outcome.Sheets, parts.Sum(p => p.Quantity), sc.Gap, first, total, valid) with { Note = outcome.Stage };
    }

    public static async Task MainAsync(string[] args, string exe)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        string filter = args.Length > 1 ? args[1] : "";
        double? seconds = args.Length > 2 && args[2] != "auto" ? double.Parse(args[2], System.Globalization.CultureInfo.InvariantCulture) : null;
        bool allHoles = args.Contains("allholes");
        Diagnostics = args.Contains("diag");
        var service = new PackingSolverNestingService(exePath: exe) { DropUselessHoles = !allHoles };
        Console.WriteLine(Row.Header);
        foreach (var sc in Scenarios.Planner.Concat(Scenarios.Mixed).Append(Scenarios.SaveSheet).Concat(Scenarios.Speed).Where(s => s.Name.Contains(filter)))
        {
            var row = await RunAsync(service, sc, (seconds == null ? "pärast" : $"pärast, {seconds} s") + (allHoles ? ", kõik augud" : ""), seconds);
            Console.WriteLine(row.Markdown + (row.Valid ? "" : " KEHTETU"));
            Console.WriteLine("    " + row.Note);
            if (Scenarios.Speed.Contains(sc) && (!row.Valid || row.Placed != 50 || row.Total > 50))
                throw new Exception($"50-part speed target failed: {row.Placed}/50, {row.Total:0.0}s, valid={row.Valid}");
        }
    }
}

public sealed class SyncProgress<T>(Action<T> action) : IProgress<T> { public void Report(T value) => action(value); }
