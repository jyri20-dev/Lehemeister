using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.Core.Geometry;

/// <summary>2.7.32 (kiri p 3.3): nestingu jäägi arvestuse reegel – valitud jäägi äralõige ja detailide vahe, millega
/// <see cref="SheetConsumption.Of"/> lehe kulu arvutab. Kiri v2 (Jüri 08.11): <paramref name="MinRemnantMm"/> = jäägi miinimum laius
/// (Seaded → Nesting, vaikimisi <see cref="SheetConsumption.DefaultMinRemnantMm"/>); kitsam jääk on kulu (praak). 0 = iga jääk on kasutatav.</summary>
public readonly record struct NestTrimRule(TrimMode Mode, double GapMm, double MinRemnantMm = 0);

/// <summary>
/// 2.7.32 (kiri p 3.3): lehtede materjalikulu valitud jäägi äralõike järgi (statistika ja ekspordid, mitte hind). Lehe kulu =
/// <see cref="SheetConsumption.ConsumedArea"/> (detailid + nende vahel olev praak + kitsas jääk, hall ala); kasutatav jääk ei ole kulu;
/// <see cref="TrimMode.NoRemainder"/> = kogu leht. Kiri v2: praagi protsent = <see cref="SheetConsumption.ScrapPct"/> (üks definitsioon).
/// </summary>
public static class NestMaterialUse
{
    /// <summary>Ühe lehe kulu reegliga (ilma kordusteta).</summary>
    public static SheetConsumption Of(NestSheet sheet, NestTrimRule rule)
        => SheetConsumption.Of(sheet, rule.GapMm, rule.Mode, rule.MinRemnantMm);

    /// <summary>Ühe lehe kuluv pind mm² (ilma kordusteta).</summary>
    public static double ConsumedArea(NestSheet sheet, NestTrimRule rule) => Of(sheet, rule).ConsumedArea;

    /// <summary>Kõigi lehtede kuluv pind mm² (× <see cref="NestSheet.RepeatCount"/>); tühjad lehed ei kulu.</summary>
    public static double ConsumedArea(IEnumerable<NestSheet> sheets, NestTrimRule rule)
        => sheets.Where(s => s.PlacedParts.Count > 0).Sum(s => ConsumedArea(s, rule) * Math.Max(1, s.RepeatCount));

    /// <summary>Ühe lehe kuluva materjali kaal kg (kulu × paksus mm × tihedus g/cm³); <see cref="TrimMode.NoRemainder"/> = täislehe kaal.</summary>
    public static double ConsumedWeightKg(NestSheet sheet, NestTrimRule rule, double thicknessMm, double densityGCm3)
        => ConsumedArea(sheet, rule) / 1_000_000.0 * (thicknessMm / 1000.0) * (densityGCm3 * 1000.0);

    /// <summary>Kiri v2: ühe lehe praagi protsent (<see cref="SheetConsumption.ScrapPct"/>), 0…100.</summary>
    public static double ScrapPct(NestSheet sheet, NestTrimRule rule) => Of(sheet, rule).ScrapPct;

    /// <summary>Kiri v2: kõigi lehtede kokku praak ja kulu (korduv leht × <see cref="NestSheet.RepeatCount"/>, tühjad lehed ei kulu).
    /// Kogu töö praagi protsent = Σ praak / Σ kulu × 100 (pindalaga kaalutud, sama valem mis ühel lehel).</summary>
    public static (double ConsumedArea, double ScrapArea, double RemnantArea, double NarrowRemnantArea, double ScrapPct) Totals(IEnumerable<NestSheet> sheets, NestTrimRule rule)
    {
        double consumed = 0, scrap = 0, remnant = 0, narrow = 0;
        foreach (var s in sheets)
        {
            var c = Of(s, rule);
            int n = Math.Max(1, s.RepeatCount);
            consumed += c.ConsumedArea * n; scrap += c.ScrapArea * n; remnant += c.RemnantArea * n; narrow += c.NarrowRemnantArea * n;
        }
        return (consumed, scrap, remnant, narrow, ScrapPctOf(consumed, scrap));
    }

    /// <summary>Praagi protsent pindaladest: praak / kulu × 100, piiratud 0…100 (kulu 0 → 0).</summary>
    public static double ScrapPctOf(double consumedArea, double scrapArea)
        => consumedArea <= 0 ? 0 : Math.Clamp(scrapArea / consumedArea * 100.0, 0, 100);
}
