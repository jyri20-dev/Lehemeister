using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;

/// <summary>
/// 2.7.16 laine 2 (w2-total-ui, lisamärkus 3): lehtede hinnangus (nesti pole) langeb tundmatu materjali tihedus 7,85 g/cm³ peale ka
/// siis, kui detaili kaal on teada (lehe kaal, mõõtudeta detaili pind kaalust). Varem juhtus see vaikselt; nüüd tuleb sama hoiatus
/// „Materjali tihedus teadmata (…)” nagu kaalu arvutusel. Ajad ei muutu (tihedus oli ka enne 7,85).
/// </summary>
internal static class DensityWarningTests
{
    public static void Run(Action<bool, string> check)
    {
        var disc = new MachineConfig { Id = "disc", Name = "Disc", SetupTimeMin = 0.3 };
        var cfg = HumanFactorConfig.Defaults();
        static bool DensityWarning(JobTimeBreakdown b, string key)
            => b.Warnings.Any(w => w.StartsWith("Materjali tihedus teadmata", StringComparison.Ordinal) && w.Contains(key) && w.Contains("7,85"));

        // Kaal teada (Kalkulatsiooni rida), tihedus 0: lehe kaal hinnangus 7,85 järgi → hoiatus.
        var known = new JobInput
        {
            Parts = { new JobPartInput { Id = "a", Name = "A", Quantity = 4, WidthMm = 400, HeightMm = 300, ThicknessMm = 5,
                WeightKgPerPiece = 4.2, MaterialKey = "tundmatu-kaaluga", DensityGCm3 = 0 } },
            EstimateSheetWidthMm = 3000, EstimateSheetHeightMm = 1500,
        };
        var withWeight = JobTime.Compute(known, disc, cfg);
        check(withWeight.SheetsEstimated && DensityWarning(withWeight, "tundmatu-kaaluga")
              && Math.Abs(withWeight.Sheets.Single().SheetKg - 3000 * 1500 * 5 * 7.85 / 1e6) < 1e-9,
            $"tihedus (lisamärkus 3): kaal teada, tihedus teadmata → lehe kaal 7,85 järgi ja hoiatus ({string.Join(" | ", withWeight.Warnings)})");

        // Mõõtudeta detail (nt Monitori rida): pind tuletatakse kaalust 7,85 järgi → hoiatus.
        var noDims = new JobInput
        {
            Parts = { new JobPartInput { Id = "m", Name = "M", Quantity = 10, ThicknessMm = 3, WeightKgPerPiece = 2.0, MaterialKey = "tundmatu-mõõtudeta" } },
            EstimateSheetWidthMm = 3000, EstimateSheetHeightMm = 1500,
        };
        var dimless = JobTime.Compute(noDims, disc, cfg);
        double areaFromWeight = 2.0 * 1e6 / (3 * 7.85);
        check(DensityWarning(dimless, "tundmatu-mõõtudeta")
              && Math.Abs(dimless.Estimates.Single().SheetsByArea - 10 * areaFromWeight / (3000 * 1500 * 0.67)) < 1e-9,
            "tihedus (lisamärkus 3): mõõtudeta detaili pind kaalust 7,85 järgi → hoiatus; N_pind sama mis enne");

        // Hoiatus ühe korra materjali kohta; teada tihedusega materjal hoiatust ei anna.
        var mixed = new JobInput
        {
            Parts =
            {
                new JobPartInput { Id = "x", Quantity = 2, WidthMm = 200, HeightMm = 200, ThicknessMm = 5, WeightKgPerPiece = 1.6, MaterialKey = "tundmatu-kaaluga" },
                new JobPartInput { Id = "y", Quantity = 2, WidthMm = 200, HeightMm = 100, ThicknessMm = 5, WeightKgPerPiece = 0.8, MaterialKey = "tundmatu-kaaluga" },
                new JobPartInput { Id = "s", Quantity = 3, WidthMm = 100, HeightMm = 100, ThicknessMm = 2, DensityGCm3 = 7.85, MaterialKey = "must_teras__2" },
            },
            EstimateSheetWidthMm = 3000, EstimateSheetHeightMm = 1500,
        };
        var mix = JobTime.Compute(mixed, disc, cfg);
        var densityWarnings = mix.Warnings.Where(w => w.StartsWith("Materjali tihedus teadmata", StringComparison.Ordinal)).ToList();
        check(densityWarnings.Count == 1 && densityWarnings[0].Contains("(tundmatu-kaaluga)") && !densityWarnings[0].Contains("must_teras"),
            $"tihedus (lisamärkus 3): üks hoiatus, materjal loetletud üks kord, teadaoleva tihedusega materjal puudub ({string.Join(" | ", densityWarnings)})");

        // Teada tihedus + teada kaal → hoiatust pole (varasem käitumine).
        var fine = JobTime.Compute(new JobInput
        {
            Parts = { new JobPartInput { Id = "f", Quantity = 3, WidthMm = 100, HeightMm = 100, ThicknessMm = 2, WeightKgPerPiece = 0.16, DensityGCm3 = 7.85, MaterialKey = "must_teras__2" } },
        }, disc, cfg);
        check(!fine.Warnings.Any(w => w.Contains("tihedus teadmata")), "tihedus (lisamärkus 3): teada tihedus ja kaal → hoiatust pole");
    }
}
