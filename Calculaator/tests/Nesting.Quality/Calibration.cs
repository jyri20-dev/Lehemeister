using System.Diagnostics;
using System.Globalization;
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Services;

namespace Nesting.Quality;

/// <summary>Automatic time calibration: dotnet run -c Release --project tests/Nesting.Quality -- calibrate [seconds] [filter]
/// Runs each job with the whole budget (no patience) and prints when the first checked layout came, when the final sheet
/// count was reached and when the layout last improved, next to the job's size features and the automatic budget.</summary>
public static class Calibration
{
    static List<Point2D> Ring(params double[] xy) => Enumerable.Range(0, xy.Length / 2).Select(i => new Point2D(xy[2 * i], xy[2 * i + 1])).ToList();

    static Part Gear(string name, double r, int teeth, int qty)
    {
        var o = new List<Point2D>();
        double depth = Math.Max(4, r * 0.05);
        for (int t = 0; t < teeth; t++)
            foreach (var (f, rr) in new[] { (0.0, r - depth), (0.25, r), (0.5, r), (0.75, r - depth) })
            { double a = (t + f) * 2 * Math.PI / teeth; o.Add(new(r + rr * Math.Cos(a), r + rr * Math.Sin(a))); }
        return new Part { Name = name, WidthMm = 2 * r, HeightMm = 2 * r, Quantity = qty, MaterialKey = "S355", ThicknessMm = 3,
            Outlines = new() { o, Shapes.Circle(r, r, r * 0.3) } };
    }

    /// <summary>Long strip with many notches on both long edges (a comb): many vertices, large part.</summary>
    static Part Comb(string name, double length, double width, int notches, int qty)
    {
        var ring = new List<Point2D> { new(0, 0) };
        double step = length / (notches + 1);
        for (int k = 1; k <= notches; k++) ring.AddRange(Ring(k * step - 10, 0, k * step - 10, 20, k * step + 10, 20, k * step + 10, 0));
        ring.Add(new(length, 0)); ring.Add(new(length, width));
        for (int k = notches; k >= 1; k--) ring.AddRange(Ring(k * step + 10, width, k * step + 10, width - 20, k * step - 10, width - 20, k * step - 10, width));
        ring.Add(new(0, width));
        return new Part { Name = name, WidthMm = length, HeightMm = width, Quantity = qty, MaterialKey = "S355", ThicknessMm = 3, Outlines = new() { ring } };
    }

    public static IEnumerable<Scenario> Jobs()
    {
        foreach (var s in Scenarios.Planner.Take(1).Concat(Scenarios.Planner.Skip(5).Take(1))) yield return s;
        yield return new("ristkülik 100×50 ×5", () => new[] { new Part { Name = "r", WidthMm = 100, HeightMm = 50, Quantity = 5, MaterialKey = "S355", ThicknessMm = 3 } }, 3000, 1500, 5, 5, 90);
        yield return new("paneelid 40×520 + 30×640, 1°", () => new[] { Scenarios.P520(40), Scenarios.P640(30) }, 3000, 1500, 5, 10, 1);
        yield return new("kammid 1400×300 40 sälku ×24", () => new[] { Comb("kamm", 1400, 300, 40, 24) }, 3000, 1500, 5, 10, 1);
        yield return new("kammid 3 tüüpi ×10, 90°", () => new[] { Comb("k1", 2800, 200, 30, 10), Comb("k2", 1400, 250, 20, 10), Comb("k3", 900, 180, 15, 10) }, 3000, 1500, 5, 10, 90);
        yield return new("hammasrattad R600 ×6", () => new[] { Gear("g600", 600, 110, 6) }, 3000, 1500, 5, 10, 1);
        yield return new("hammasrattad 5 tüüpi ×6", () => Enumerable.Range(0, 5).Select(i => Gear($"g{i}", 150 + 60 * i, 60 + 10 * i, 6)).ToArray(), 3000, 1500, 5, 5, 1);
        foreach (var s in Scenarios.Mixed) yield return s;
        yield return new("äärikud 60 tüüpi × 4, 1°", () => Enumerable.Range(0, 60).Select(i => Shapes.Flange(80 + i * 2, 4)).ToArray(), 3000, 1500, 5, 5, 1);
        yield return new("L ×400, 90°", () => new[] { Shapes.L(400) }, 3000, 1500, 5, 5, 90);
        yield return new("segu 4×300, 1°, 3000×1500", () => new[] { Shapes.Tri(300), Shapes.L(300), Shapes.Plate(150), Shapes.Disc(150) }, 3000, 1500, 5, 5, 1);
    }

    public static async Task MainAsync(string[] args, string exe)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        double budget = args.Length > 1 ? double.Parse(args[1], CultureInfo.InvariantCulture) : 60;
        string filter = args.Length > 2 ? args[2] : "";
        var service = new PackingSolverNestingService(exePath: exe) { HomogeneousSheets = false };
        Console.WriteLine("| Töö | n | tüüpe | tippe | orientatsioone | lehti (kastid) | kordusleht | auto s | esimene s | lõplik lehtede arv s | viimane paranemine s | lehti | viimane leht mm |");
        foreach (var sc in Jobs().Where(s => s.Name.Contains(filter)))
        {
            var parts = sc.Parts();
            var opts = new[] { (sc.SheetW, sc.SheetH, "leht") };
            var size = PackingSolverNestingService.SizeOf(parts, opts, sc.Rules, sc.Step);
            var timeline = new List<(double T, int Placed, int Sheets, double Tail)>();
            var sw = Stopwatch.StartNew();
            var outcome = await service.NestAsync(new NestRequest(parts, opts, sc.Rules, sc.Step, budget, UseFullTime: true),
                new SyncProgress<NestProgress>(p =>
                {
                    if (!p.LayoutChanged || p.Sheets.Count == 0) return;
                    timeline.Add((sw.Elapsed.TotalSeconds, p.PlacedCount, p.Sheets.Sum(s => Math.Max(1, s.RepeatCount)),
                        p.Sheets.Min(s => SheetRemnant.Of(s, sc.Gap).UsedLength)));
                }), CancellationToken.None, CancellationToken.None);
            var final = timeline.LastOrDefault();
            double sheetsAt = timeline.FirstOrDefault(t => t.Sheets == final.Sheets && t.Placed == final.Placed).T;
            Console.WriteLine($"| {sc.Name} | {size.Instances} | {size.Types} | {size.Vertices} | {size.Orientations} | {size.Sheets:0.0} | {size.RepeatCandidates} | "
                + $"{PackingSolverNestingService.AutoTimeLimitSeconds(size):0.0} | {timeline.FirstOrDefault().T:0.0} | {sheetsAt:0.0} | {final.T:0.0} | "
                + $"{final.Sheets} | {final.Tail:0} |  ({sw.Elapsed.TotalSeconds:0.0} s: {string.Join(" ", timeline.Select(t => $"{t.T:0.0}:{t.Sheets}/{t.Tail:0}"))})");
        }
    }
}
