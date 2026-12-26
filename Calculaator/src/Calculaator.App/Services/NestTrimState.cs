using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>2.7.32 (kiri p 3.3): millise jäägi äralõike ja vahega arvestatakse antud nesti lehtede materjalikulu (hinda see ei muuda).
/// Kiri v2 (Jüri 08.11): ka jäägi miinimum laius (Seaded) – sellega arvutab Kalkulatsiooni Exceli leht „Nesting” praagi protsendi
/// (<see cref="NestMaterialUse.ScrapPct(NestSheet, NestTrimRule)"/>), sama mis Nestingu „Tulemus”. 2.7.37: sama reegel annab ka Monitori „Table p. 1” veeru B praagi (varem jäi veerg B täislehe kaaluks).</summary>
public static class NestTrimState
{
    /// <summary>Mitteaktiivse partii nest (sama loend selle <see cref="Models.ProductionBatch.LiveSheets"/>-is) → partii salvestatud valik
    /// (jäägi äralõige ja paigutuse vahe); muu (aktiivne partii, partiideta töö) → Nestingu lehe praegune valik. null = Nestingu leht puudub
    /// (testid) – siis on kulu kogu leht (<see cref="TrimMode.NoRemainder"/>).</summary>
    public static NestTrimRule? For(IReadOnlyList<NestSheet>? sheets)
    {
        if (sheets == null) return null;
        for (int i = 0; i < SharedState.Batches.Count; i++)
        {
            var batch = SharedState.Batches[i];
            if (i == SharedState.ActiveBatchIndex || batch.LiveSheets == null || !ReferenceEquals(batch.LiveSheets, sheets)) continue;
            var nesting = batch.Snapshot.Nesting;
            if (nesting == null) break;
            var mode = Enum.TryParse<TrimMode>(nesting.TrimMode, out var parsed) ? parsed : TrimMode.OneCommonCut;
            return new NestTrimRule(mode, nesting.LayoutRules?.Gap ?? nesting.Gap, MinRemnantMm());
        }
        return SharedState.CurrentNestTrim?.Invoke();
    }

    /// <summary>Kiri v2: jäägi miinimum laius seadetest (vaikimisi <see cref="SheetConsumption.DefaultMinRemnantMm"/>).</summary>
    public static double MinRemnantMm() => SharedState.Settings?.NestMinRemnantMm ?? SheetConsumption.DefaultMinRemnantMm;
}
