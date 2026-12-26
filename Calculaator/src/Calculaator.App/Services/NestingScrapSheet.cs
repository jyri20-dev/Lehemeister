using ClosedXML.Excel;
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>
/// Kalkulatsiooni Exceli leht „Nesting” (kiri v2, Jüri 08.11): iga paigutuse rida koos praagi protsendiga oma veerus „Praak % / Scrap %”
/// ja töö kokku „Praak kokku %”. Praak % = <see cref="SheetConsumption.ScrapPct"/> (sama mis Nestingu „Tulemus”): (kuluv materjal −
/// detailide netopind) / kuluv materjal × 100, kuluv materjal partii jäägi reegliga (jäägi äralõige, vahe, jäägi miinimum laius).
/// Monitori „Table p. 1” lehte see ei muuda – seal on täpselt 9 veergu; „Part group” veerus B oli kuni 2.7.36 täislehe kaal (otsus 08.11), alates 2.7.37 praak % nagu TruTopsil (Jüri 26.12, TruTopsi näidisfail).
/// WPF-ist sõltumatu (test: tests/Workspace).
/// </summary>
public static class NestingScrapSheet
{
    public const string SheetName = "Nesting";
    public const string ScrapHeader = "Praak % / Scrap %";
    public const string TotalLabel = "Praak kokku %";

    /// <summary>Reegel, kui Nestingu lehte pole (testid): kogu leht on kulu.</summary>
    public static readonly NestTrimRule WholeSheet = new(TrimMode.NoRemainder, 0);

    private static readonly XLColor NavyColor = XLColor.FromHtml("#1E3A5F");

    /// <summary>Veerud: Leht, Suurus mm, Kasutus %, Praak % / Scrap %, Kulu m², Kordusi, Detaile, Paigutatud detailid ja mitme partiiga
    /// töös Partii. Viimaste ridade järel „Praak kokku %” (Σ praak / Σ kulu, korduvad lehed kaasa, iga partii oma reegliga) ja valemi selgitus.
    /// Tagastab kogu töö praagi protsendi.</summary>
    public static double Write(IXLWorkbook wb, IReadOnlyList<(NestSheet Sheet, string? Batch, NestTrimRule Rule)> items)
    {
        var ws = wb.Worksheets.Add(SheetName);
        ws.ShowGridLines = false;
        bool batches = items.Any(x => x.Batch != null);
        var hdrs = new List<string> { "Leht", "Suurus mm", "Kasutus %", ScrapHeader, "Kulu m²", "Kordusi", "Detaile", "Paigutatud detailid" };
        if (batches) hdrs.Add("Partii");
        for (int c = 0; c < hdrs.Count; c++)
        {
            var cell = ws.Cell(1, c + 1);
            cell.Value = hdrs[c];
            cell.Style.Fill.BackgroundColor = NavyColor;
            cell.Style.Font.FontColor = XLColor.White;
            cell.Style.Font.Bold = true;
            cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        }

        double consumed = 0, scrap = 0;
        for (int i = 0; i < items.Count; i++)
        {
            var (s, batch, rule) = items[i];
            int row = i + 2, n = Math.Max(1, s.RepeatCount);
            var use = NestMaterialUse.Of(s, rule);
            consumed += use.ConsumedArea * n; scrap += use.ScrapArea * n;
            ws.Cell(row, 1).Value = s.SheetName;
            ws.Cell(row, 2).Value = $"{s.Width:0}×{s.Height:0}";
            ws.Cell(row, 3).Value = Math.Round(s.UtilPct, 1);
            ws.Cell(row, 4).Value = Math.Round(use.ScrapPct, 2);
            ws.Cell(row, 5).Value = Math.Round(use.ConsumedArea / 1e6, 3);
            ws.Cell(row, 6).Value = n;
            ws.Cell(row, 7).Value = s.PlacedParts.Count;
            ws.Cell(row, 8).Value = string.Join(", ", s.PlacedParts.Select(p => p.Part.Name).Distinct());
            if (batches) ws.Cell(row, 9).Value = batch ?? "";
        }

        double total = NestMaterialUse.ScrapPctOf(consumed, scrap);
        int tot = items.Count + 2;
        ws.Cell(tot, 1).Value = TotalLabel;
        ws.Cell(tot, 4).Value = Math.Round(total, 2);
        ws.Cell(tot, 5).Value = Math.Round(consumed / 1e6, 3);
        ws.Cell(tot, 1).Style.Font.Bold = ws.Cell(tot, 4).Style.Font.Bold = ws.Cell(tot, 5).Style.Font.Bold = true;
        var rules = items.Select(x => x.Rule).Distinct().ToList();
        string ruleText = rules.Count == 1
            ? $"jäägi äralõige: {SheetConsumption.Label(rules[0].Mode)}, jäägi miinimum laius {rules[0].MinRemnantMm:0} mm"
            : "jäägi äralõige ja miinimum laius iga partii oma";
        ws.Cell(tot + 1, 1).Value = $"Praak % = (kulu − detailide netopind) / kulu × 100; detailide augud on praak; {ruleText}. "
            + "Monitori lehe „Table p. 1” veerg B on sama praak %, üks arv masina ja materjali kohta (kuluga kaalutud).";
        ws.Cell(tot + 1, 1).Style.Font.FontColor = XLColor.FromHtml("#64748B");
        ws.Columns(1, hdrs.Count).AdjustToContents();
        ws.Column(1).Width = Math.Min(Math.Max(ws.Column(1).Width, 16), 40);
        return total;
    }
}
