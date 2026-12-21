using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.Infrastructure.Services;

/// <summary>
/// Toru kalkulatsioon ja unwrap.
///
/// Toetab:
///   - Ümmargune toru: unwrap laius = π × D_kesk (keskmise läbimõõduga)
///   - Kanttoru:       unwrap laius = 4 × (a + b - 2t) + nurga korrektsioon
///   - Cut list optimeerimine: greedy "first fit" piki toru pikkust
///
/// Unwrap matemaatika (silinder, developable surface):
///   Silindri pind lahtirullimisel tasapinnale:
///   X = R_kesk × θ    (θ: 0..2π)
///   Y = z (teljeline koordinaat)
///   → laius = π × D_kesk
/// </summary>
public static class TubeService
{
    // ─── Unwrap arvutus ──────────────────────────────────────────────────

    /// <summary>
    /// Arvutab toru lahtirullimise laiuse (mm).
    /// Ümmargune toru: keskmise raadius = (D_outer - t) / 2 + t/2 = D_outer/2 - t/2
    /// → Unwrap = π × (D_outer - t)
    /// </summary>
    public static double ComputeUnwrapWidth(TubeDefinition tube)
    {
        return tube.Profile switch
        {
            TubeProfile.Round =>
                Math.PI * (tube.OuterDiameterMm - tube.WallThicknessMm),

            TubeProfile.Square =>
                4.0 * (tube.WidthMm - tube.WallThicknessMm)
                + 4.0 * CornerAllowanceMm(tube.WallThicknessMm),

            TubeProfile.Rectangular =>
                2.0 * (tube.WidthMm  - tube.WallThicknessMm)
                + 2.0 * (tube.HeightMm - tube.WallThicknessMm)
                + 4.0 * CornerAllowanceMm(tube.WallThicknessMm),

            _ => Math.PI * (tube.OuterDiameterMm - tube.WallThicknessMm)
        };
    }

    /// <summary>
    /// Nurga kompensatsioon paindel: ligikaudne r_kesk × π/2
    /// kus r_kesk ≈ 1.5 × t (levinud praktika plaatmetalli paindes).
    /// </summary>
    private static double CornerAllowanceMm(double wallThickness)
        => 1.5 * wallThickness * (Math.PI / 2.0) - wallThickness;

    // ─── Cut list optimiseerimine ──────────────────────────────────────────

    /// <summary>
    /// Optimeerib lõikude paigutuse torupikkustel.
    /// Kasutab "First Fit Decreasing" heuristikat:
    ///   1. Sorteeri lõigud pikkuse järgi kahanevalt.
    ///   2. Pane iga lõik esimesse torru kus mahub (gap + otsakadu arvestus).
    ///   3. Kui ei mahu, ava uus toru.
    ///
    /// Tagastab: (torupikkuste arv, jääklõiku maht, kasutegur %)
    /// </summary>
    public static CutListResult OptimizeCutList(
        TubeDefinition tube,
        double gapMm = 2.0,
        double endCutMm = 5.0)
    {
        if (tube.Cuts.Count == 0)
            return new CutListResult { TubeCount = 0, UtilizationPct = 0 };

        // Laotle kõik lõigud (kordusega)
        var allCuts = tube.Cuts
            .SelectMany(c => Enumerable.Range(0, Math.Max(1, c.Quantity))
                .Select(_ => new { c.LengthMm, c.Name }))
            .OrderByDescending(c => c.LengthMm)
            .ToList();

        double usableLength = tube.LengthMm - 2 * endCutMm;
        var bars = new List<double>(); // iga toru järelejäänud ruum

        double totalCutLength = 0;

        foreach (var cut in allCuts)
        {
            double needed = cut.LengthMm + gapMm;
            totalCutLength += cut.LengthMm;

            // Leia esimene toru kus mahub
            int found = -1;
            for (int i = 0; i < bars.Count; i++)
            {
                if (bars[i] >= needed)
                {
                    found = i;
                    break;
                }
            }

            if (found >= 0)
                bars[found] -= needed;
            else
            {
                // Uus toru
                if (usableLength < needed)
                {
                    // Lõige ei mahu ÜHEGI toru pikkusesse — lisa eraldi
                    bars.Add(0);
                }
                else
                {
                    bars.Add(usableLength - needed);
                }
            }
        }

        double totalBarLength  = bars.Count * usableLength;
        double scrapMm         = bars.Sum();
        double utilPct         = totalBarLength > 0
            ? totalCutLength / totalBarLength * 100.0
            : 0;

        // Uuenda TubeDefinition
        tube.ScrapLengthMm  = Math.Round(scrapMm, 1);
        tube.UtilizationPct = Math.Round(utilPct, 1);

        return new CutListResult
        {
            TubeCount       = bars.Count,
            TotalLengthUsed = Math.Round(totalCutLength, 1),
            TotalScrapMm    = Math.Round(scrapMm, 1),
            UtilizationPct  = Math.Round(utilPct, 1),
            BarRemainders   = bars.Select(r => Math.Round(r, 1)).ToList(),
        };
    }

    // ─── Toru kaalu arvutus ──────────────────────────────────────────────

    /// <summary>Arvutab ühe torupikkuse massi (kg).</summary>
    public static double ComputeWeightKgPerMeter(TubeDefinition tube, double densityKgDm3 = 7.85)
    {
        double crossSection = tube.Profile switch
        {
            TubeProfile.Round =>
                Math.PI / 4.0 * (
                    Math.Pow(tube.OuterDiameterMm / 10.0, 2) -
                    Math.Pow((tube.OuterDiameterMm - 2 * tube.WallThicknessMm) / 10.0, 2)),
            TubeProfile.Square =>
                Math.Pow(tube.WidthMm / 10.0, 2) -
                Math.Pow((tube.WidthMm - 2 * tube.WallThicknessMm) / 10.0, 2),
            TubeProfile.Rectangular =>
                (tube.WidthMm / 10.0 * tube.HeightMm / 10.0) -
                ((tube.WidthMm - 2 * tube.WallThicknessMm) / 10.0 *
                 (tube.HeightMm - 2 * tube.WallThicknessMm) / 10.0),
            _ => 0
        };
        return crossSection * 100.0 * densityKgDm3 / 1000.0; // cm² × 100cm/m × kg/dm³
    }
}

// ─── CutListResult ─────────────────────────────────────────────────────────

public class CutListResult
{
    public int TubeCount        { get; set; }
    public double TotalLengthUsed { get; set; }
    public double TotalScrapMm  { get; set; }
    public double UtilizationPct{ get; set; }
    public List<double> BarRemainders { get; set; } = new();
}
