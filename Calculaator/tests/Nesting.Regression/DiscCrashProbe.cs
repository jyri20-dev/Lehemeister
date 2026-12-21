// 2.7.29 kontroll: mõõtmine, mitte kontroll. "--disc-crash": kas lahendaja (packingsolver) kukub kokku (kood 0xC00000FD) mitme ühesuguse kettaga?
// Kontrolli käigus (mixed job) kukkus 24 ühesugust Ø50 ketast kokku ka TwinLine'ita ja ka main = 2.7.28 peal. Siin on maatriks: koopiate arv,
// tippude arv, lehe suurus, vahe, pöörlemise samm. Ainult sünteetilised detailid, tulemus on read "DISC ..." standardväljundis.
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Services;

static class DiscCrashProbe
{
    public static async Task RunAsync(string psExe)
    {
        var ps = new PackingSolverNestingService(exePath: psExe) { TimeLimitSeconds = _ => 6 };
        async Task<string> Run(string label, int copies, int vertices, double w, double h, double gap, int step, double diameter = 50, bool holes = false)
        {
            var part = TwinLineGeometry.Make("Disc", copies, 8, TwinLineGeometry.Ellipse(diameter / 2, diameter / 2, diameter / 2, diameter / 2, vertices));
            var o = await ps.NestAsync(new NestRequest(new[] { part }, new[] { (w, h, $"{w}x{h}") }, new NestRules(gap, 10, UseHoles: holes), step, 6, UseFullTime: true),
                null, CancellationToken.None, CancellationToken.None);
            string line = $"DISC {label}: copies {copies}, vertices {vertices}, sheet {w}x{h}, gap {gap}, step {step}, d {diameter}, holes {holes} → placed {o.Sheets.Sum(s => s.ProducedPartCount)}/{copies} end {o.EndReason} exit {o.SolverExitCode}";
            Console.WriteLine(line);
            return line;
        }
        if (Environment.GetEnvironmentVariable("DISC_PROBE_FIX") == "1")
        {
            // Would a tiny change get round the crash (hint for a retry in the service)? Crashing base: 24 copies, 90 vertices, 1000x600, gap 10, step 90, Ø50.
            await Run("base", 24, 90, 1000, 600, 10, 90);
            await Run("gap 10.01", 24, 90, 1000, 600, 10.01, 90);
            await Run("gap 9.99", 24, 90, 1000, 600, 9.99, 90);
            await Run("gap 10.5", 24, 90, 1000, 600, 10.5, 90);
            await Run("diameter 50.01", 24, 90, 1000, 600, 10, 90, 50.01);
            await Run("diameter 49.9", 24, 90, 1000, 600, 10, 90, 49.9);
            await Run("sheet 1001x600", 24, 90, 1001, 600, 10, 90);
            await Run("sheet 1000x601", 24, 90, 1000, 601, 10, 90);
            await Run("vertices 91", 24, 91, 1000, 600, 10, 90);
            await Run("vertices 89", 24, 89, 1000, 600, 10, 90);
            await Run("gap 10 margin ok, 2 copies of 12 types", 24, 90, 1000, 600, 10, 90);
            return;
        }
        foreach (int copies in new[] { 8, 16, 20, 22, 23, 24, 25, 30, 48, 100 }) await Run("copies", copies, 90, 1000, 600, 10, 90);
        foreach (int vertices in new[] { 12, 24, 36, 60, 90, 180, 360 }) await Run("vertices", 24, vertices, 1000, 600, 10, 90);
        await Run("sheet 3000x1500", 24, 90, 3000, 1500, 10, 90);
        await Run("gap 5", 24, 90, 1000, 600, 5, 90);
        await Run("gap 0.5", 24, 90, 1000, 600, 0.5, 90);
        await Run("step 45", 24, 90, 1000, 600, 10, 45);
        await Run("step 360 (no rotation)", 24, 90, 1000, 600, 10, 360);
        await Run("holes on", 24, 90, 1000, 600, 10, 90, holes: true);
        foreach (double d in new[] { 20.0, 30.0, 50.0, 60.0, 100.0, 200.0 }) await Run("diameter", 24, 90, 1000, 600, 10, 90, d);
    }
}
