// 2.7.29 TwinLine detaili kaupa: mõõtmine (mitte kontroll). "--twinline-measure [sekundit] [töö,töö]" nestib sünteetilised tööd (ristkülikud + kaarjad detailid)
// kuue viisiga ja trükib "MEASURE:" ridu: lehtede arv, kasutus, aeg ja väikseim vahe paaritüüpide kaupa (TwinLine-TwinLine, TwinLine-muu, muu-muu).
//   off      – TwinLine väljas, tavaline vahe kõigile paaridele
//   blocks   – TwinLine sees, plokid (variant 1x1 / 2x1 / 2x2 / 3x2)
//   allbeam  – ALGE PIIR: kõik detailid TwinLine (kiire vahe kõigil paaridel; kaarjate detailide jaoks sobimatu, aga ülempiir plokkidele)
// Ainult sünteetilised detailid. Käivita peidetud käivitajaga.
using System.Diagnostics;
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Services;

static class TwinLineMeasure
{
    private static Part Rect(string name, double w, double h, int qty, double thickness = 3) => TwinLineGeometry.Rect(name, w, h, qty, thickness);
    private static Part Make(string name, int qty, double thickness, params List<Point2D>[] rings) => TwinLineGeometry.Make(name, qty, thickness, rings);
    private static List<Point2D> Box(double x, double y, double w, double h) => TwinLineGeometry.Box(x, y, w, h);
    private static List<Point2D> Ellipse(double cx, double cy, double a, double b, int n = 90) => TwinLineGeometry.Ellipse(cx, cy, a, b, n);
    private static List<Point2D> Banana(double inner, double outer, double spanDeg, int n = 60) => TwinLineGeometry.Banana(inner, outer, spanDeg, n);
    private static double Closest(IEnumerable<NestSheet> sheets, double cap = 3) => TwinLineGeometry.Closest(sheets, cap);
    private static double ClosestWhere(IEnumerable<NestSheet> sheets, Func<PlacedPart, PlacedPart, bool> pair, double cap = 3) => TwinLineGeometry.ClosestWhere(sheets, pair, cap);
    private static bool BothTwin(PlacedPart a, PlacedPart b) => TwinLineGeometry.BothTwin(a, b);
    private static bool Mixed(PlacedPart a, PlacedPart b) => TwinLineGeometry.Mixed(a, b);
    private static bool NeitherTwin(PlacedPart a, PlacedPart b) => TwinLineGeometry.NeitherTwin(a, b);

    public static List<Part> Job(string name)
    {
        var lbracket = new List<Point2D> { new(0, 0), new(180, 0), new(180, 45), new(45, 45), new(45, 150), new(0, 150) };
        switch (name)
        {
            case "segatud": // ristkülikud + kaarjad (tüüpiline)
                return new()
                {
                    Rect("R200x100", 200, 100, 120), Rect("R140x140", 140, 140, 60), Rect("R480x220", 480, 220, 12),
                    Make("Plaat auguga", 40, 3, Box(0, 0, 210, 140), Box(30, 30, 40, 80), Box(140, 30, 40, 80)),
                    Make("Ketas", 80, 3, Ellipse(30, 30, 30, 30)), Make("L-nurk", 40, 3, lbracket), Make("Banaan", 20, 3, Banana(70, 95, 90)),
                };
            case "ristkülikud": // ainult neljakandilised (kõik TwinLine)
                return new() { Rect("R200x100", 200, 100, 120), Rect("R140x140", 140, 140, 60), Rect("R480x220", 480, 220, 12), Rect("R64", 64, 64, 300) };
            case "ristkülikuterohke": // palju ristkülikuid, vähe kaarjaid
                return new() { Rect("R100x60", 100, 60, 300), Rect("R250x90", 250, 90, 80), Make("Ketas", 20, 3, Ellipse(30, 30, 30, 30)), Make("L-nurk", 10, 3, lbracket) };
            case "kaarjarohke": // vähe ristkülikuid, palju kaarjaid
                return new()
                {
                    Rect("R200x100", 200, 100, 20), Rect("R140x140", 140, 140, 10),
                    Make("Ketas", 150, 3, Ellipse(30, 30, 30, 30)), Make("L-nurk", 80, 3, lbracket), Make("Banaan", 40, 3, Banana(70, 95, 90)),
                };
            case "segatud4": // sama mis segatud, 4× kogused (rohkem lehti: lehe kokkuhoid on näha)
                return new()
                {
                    Rect("R200x100", 200, 100, 480), Rect("R140x140", 140, 140, 240), Rect("R480x220", 480, 220, 48),
                    Make("Plaat auguga", 160, 3, Box(0, 0, 210, 140), Box(30, 30, 40, 80), Box(140, 30, 40, 80)),
                    Make("Ketas", 320, 3, Ellipse(30, 30, 30, 30)), Make("L-nurk", 160, 3, lbracket), Make("Banaan", 80, 3, Banana(70, 95, 90)),
                };
            case "ristkrohke4":
                return new() { Rect("R100x60", 100, 60, 1200), Rect("R250x90", 250, 90, 320), Make("Ketas", 80, 3, Ellipse(30, 30, 30, 30)), Make("L-nurk", 40, 3, lbracket) };
            case "ristk4": // ainult neljakandilised, mitu suurust
                return new() { Rect("R200x100", 200, 100, 480), Rect("R140x140", 140, 140, 240), Rect("R480x220", 480, 220, 48), Rect("R64", 64, 64, 1200), Rect("R333x77", 333, 77, 150) };
            case "väike": // väike töö, mõni ristkülik
                return new() { Rect("R200x100", 200, 100, 10), Rect("R140x140", 140, 140, 6), Make("Ketas", 12, 3, Ellipse(30, 30, 30, 30)), Make("L-nurk", 8, 3, lbracket) };
            default: throw new ArgumentException(name);
        }
    }

    private static Part Copy(Part p, bool? twin)
    {
        var c = new Part { Id = p.Id, Name = p.Name, WidthMm = p.WidthMm, HeightMm = p.HeightMm, ThicknessMm = p.ThicknessMm, Quantity = p.Quantity,
            MaterialKey = p.MaterialKey, Outlines = p.Outlines.Select(r => r.ToList()).ToList(), TwinLineSetting = twin ?? p.TwinLineSetting };
        return c;
    }

    public static async Task RunAsync(string psExe, double seconds, string[]? jobs, string[]? modes)
    {
        jobs ??= new[] { "segatud", "ristkülikud", "ristkülikuterohke", "kaarjarohke", "väike" };
        modes ??= new[] { "off", "1x1", "2x1", "2x2", "3x2", "allbeam" };
        Console.WriteLine($"MEASURE setup: seconds={seconds}, sheet 3000x1500, margin 10, gap 5 (3 mm), beam 0.125");
        foreach (var jobName in jobs)
        {
            foreach (var mode in modes)
            {
                var baseParts = Job(jobName);
                bool all = mode == "allbeam";
                var parts = baseParts.Select(p => Copy(p, all ? true : null)).ToList();
                var rules = new NestRules(5, 10, TwinLine: mode != "off");
                PackingSolverNestingService.TwinLineBlocksEnabled = true;
                if (mode == "split") PackingSolverNestingService.TwinLineVariants = new[] { TwinLineBlockOptions.Split };
                else if (mode == "both") PackingSolverNestingService.TwinLineVariants = new[] { TwinLineBlockOptions.Split, TwinLineBlockOptions.Plain };
                else if (mode == "auto") PackingSolverNestingService.TwinLineVariants = new[] { TwinLineBlockOptions.Plain, TwinLineBlockOptions.Split, new TwinLineBlockOptions(2, 2, 90, 24) };
                else if (mode != "off" && mode != "allbeam")
                {
                    // "2x1" = at most half a sheet long; "2x2m8" = the same with at most 8 copies per block
                    var main = mode.Split('m');
                    var s = main[0].Split('x');
                    PackingSolverNestingService.TwinLineVariants = new[] { new TwinLineBlockOptions(int.Parse(s[0]), int.Parse(s[1]), 90, main.Length > 1 ? int.Parse(main[1]) : 0) };
                }
                var ps = new PackingSolverNestingService(exePath: psExe);
                var sw = Stopwatch.StartNew();
                var outcome = await ps.NestAsync(new NestRequest(parts, new[] { (3000.0, 1500.0, "3000x1500") }, rules, 90, seconds, UseFullTime: true),
                    null, CancellationToken.None, CancellationToken.None);
                sw.Stop();
                int physical = outcome.Sheets.Sum(s => Math.Max(1, s.RepeatCount));
                int placed = outcome.Sheets.Sum(s => s.ProducedPartCount);
                int total = parts.Sum(p => p.Quantity);
                double util = outcome.Sheets.Count == 0 ? 0 : outcome.Sheets.Sum(s => s.ProducedArea) / outcome.Sheets.Sum(s => s.Width * s.Height * Math.Max(1, s.RepeatCount)) * 100;
                var last = outcome.Sheets.Count == 0 ? null : outcome.Sheets.OrderBy(s => s.UtilPct).First();
                double tailLen = outcome.Sheets.Count == 0 ? 0 : outcome.Sheets.Min(s => SheetRemnant.Of(s, 5).UsedLength);
                double consumption = physical - 1 + tailLen / 3000.0; // sheets used, the last (least used) sheet counted by its length along the long side
                double tt = ClosestWhere(outcome.Sheets, BothTwin, 6), tx = ClosestWhere(outcome.Sheets, Mixed, 6), xx = ClosestWhere(outcome.Sheets, NeitherTwin, 6);
                var violations = NestValidator.Validate(outcome.Sheets, rules).Count;
                Console.WriteLine($"MEASURE: job={jobName,-18} mode={mode,-8} sheets {physical,3} (layouts {outcome.Sheets.Count,3}) parts {placed}/{total} removed {outcome.Removed.Count} violations {violations} "
                    + $"util {util,6:0.00} % tail {(last?.UtilPct ?? 0),5:0.0} % consumption {consumption,6:0.000} sheets time {sw.Elapsed.TotalSeconds,5:0.0}s min TT {tt:0.####} TX {tx:0.####} XX {xx:0.####}");
            }
        }
        PackingSolverNestingService.TwinLineVariants = new[] { new TwinLineBlockOptions(1, 1) };
    }
}
