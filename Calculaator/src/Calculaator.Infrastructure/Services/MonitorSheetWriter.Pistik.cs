using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Integrations;

namespace FinestSteelCalculator.Infrastructure.Services;

public static partial class MonitorSheetWriter
{
    /// <summary>
    /// 2.7.36 Pistik: samad tööd, millest kirjutatakse Monitori xlsx, Pistiku sisendiks (ilma Exceli vahefailita). Detailiread on
    /// samad mis lehel „Table p. 1” (marsruut <see cref="WorkPlans.Route"/>, tükiaeg ainult pingi operatsioonil 20). Lehe rea praak %
    /// arvutatakse paigutusest masina ja materjali kohta: 100 × (1 − Σ lehtedel olevate detailide netokaal / Σ lehtede materjalikulu).
    /// Materjalikulu on sama, mida näitab Nestingu leht: jäägireegliga (<see cref="MonitorSheetJob.Trim"/>, <see cref="NestMaterialUse"/>)
    /// ainult kuluv osa – lattu tagasi minev jääk ei ole selle töö kulu –, reeglita täisleht. Nii on detailide materjaliridade summa
    /// lehtede kulu. TruTops Calculate
    /// kirjutab samasse kohta oma praagi protsendi (endise pistiku „scrap_percentage”). Üle <see cref="HighScrapPercent"/> % praak tuleb
    /// märkusena aknasse. Lehtedeta töö (kalkulatsioon ilma paigutuseta): praak 0 % ja märkus. Alla 0,005 kg detail saab kaaluks
    /// 0,01 kg (nagu endises pistikus) ja märkuse.
    /// </summary>
    public const double HighScrapPercent = 60;

    public static PistikInput ToPistikInput(IReadOnlyList<MonitorSheetJob> jobs)
    {
        ArgumentNullException.ThrowIfNull(jobs);
        var input = new PistikInput();
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        // Lehed masina ja materjali kaupa üle kõigi tööde: (detailide kg, kulu kg, kordused).
        var sheetsByKey = new List<(string Wc, string Material, double PartsKg, double UsedKg, int Cycles)>();
        foreach (var job in jobs)
        {
            string label = string.IsNullOrWhiteSpace(job.BatchLabel) ? "" : job.BatchLabel.Trim() + ": ";
            var weights = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (var p in job.Parts) weights.TryAdd(p.Id, p.WeightKg);
            foreach (var g in Groups(job))
            {
                foreach (var sheet in g.Sheets)
                {
                    double usedKg = g.Material == null ? 0.0
                        : job.Trim is { } trim ? NestMaterialUse.ConsumedWeightKg(sheet, trim, g.ThicknessMm, g.Material.Density)
                        : SheetWeightKg(sheet, g.ThicknessMm, g.Material.Density);
                    double partsKg = sheet.PlacedParts.Sum(pp => weights.TryGetValue(pp.Part.Id, out double kg) && kg > 0 ? kg : pp.Part.WeightKg);
                    if (usedKg <= 0)
                        input.Notes.Add($"{label}lehe {sheet.Index + 1} materjalikulu ei saa arvutada (materjal „{g.MaterialSpec}” puudub tabelist või kulu on 0) – see leht praagi arvutusse ei lähe.");
                    sheetsByKey.Add((job.MachineCode, g.MaterialSpec, usedKg > 0 ? partsKg : 0, Math.Max(0, usedKg), Math.Max(1, sheet.RepeatCount)));
                }
                if (g.Sheets.Count == 0 && g.Parts.Count > 0)
                    input.Notes.Add($"{label}materjalil „{g.MaterialSpec}” paigutus puudub – praak 0 %, masina seadistusaeg ilma lehevahetusteta.");
                foreach (var part in g.Parts)
                {
                    int quantity = Math.Max(1, part.Quantity);
                    double netKg = Math.Round(part.WeightKg, 2, MidpointRounding.AwayFromZero);
                    if (netKg <= 0 && part.WeightKg > 0)
                    {
                        netKg = 0.01;
                        input.Notes.Add($"{label}detail „{part.MonitorName}” kaalub alla 0,005 kg – Monitori läheb 0,01 kg.");
                    }
                    foreach (var step in WorkPlans.Route(job.MachineCode, part.ExtraOperations))
                    {
                        bool machineStep = step.Number == 20;
                        input.Rows.Add(new PistikRow(part.MonitorName, step.Number, machineStep ? job.MachineCode : step.Code,
                            machineStep ? Math.Round(part.CutTimeMin, 2, MidpointRounding.AwayFromZero) : 0,
                            g.MaterialSpec, netKg, quantity));
                    }
                }
            }
        }
        // Üks praak % masina ja materjali kohta, kaalutud kuluga: 100 × (1 − Σ detailid kg / Σ kulu kg), kordused arvesse võetud. Sama arv
        // läheb selle rühma igale leherea kohale, nii et Pistiku valem (tsüklitega kaalutud keskmine) annab täpselt selle ja detailide
        // materjaliridade summa on lehtede kulu ka siis, kui lehed kuluvad eri palju (jäägireegliga viimane leht).
        foreach (var key in sheetsByKey.GroupBy(s => (s.Wc, s.Material)))
        {
            double used = key.Sum(s => s.UsedKg * s.Cycles), parts = key.Sum(s => s.PartsKg * s.Cycles);
            double scrap = used > 0 ? 100.0 * (1.0 - parts / used) : 0;
            if (scrap < 0)
            {
                input.Notes.Add($"{key.Key.Wc} / {key.Key.Material}: detailide kaal ({parts.ToString("0.##", inv)} kg) on suurem kui lehtede materjalikulu ({used.ToString("0.##", inv)} kg) – praak 0 %. Kontrolli detailide kaalu.");
                scrap = 0;
            }
            else if (scrap > HighScrapPercent)
                input.Notes.Add($"{key.Key.Wc} / {key.Key.Material}: praak on {scrap.ToString("0.#", inv)} % (detailid {parts.ToString("0.##", inv)} kg, kulu {used.ToString("0.##", inv)} kg) – nii palju läheb detailide materjaliridadele. Kui leht jääb pooleli, kontrolli jäägireeglit.");
            scrap = Math.Round(scrap, 2, MidpointRounding.AwayFromZero);
            foreach (var s in key) input.Groups.Add(new PistikGroup(s.Wc, s.Material, scrap, s.Cycles));
        }
        return input;
    }
}
