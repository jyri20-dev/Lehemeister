using System.Globalization;

namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>Kiri p 1.1: ühe partii osa pakkumises. <see cref="Rows"/> kannavad juba partii välju (<see cref="QuoteRowRecord.Batch"/> jt);
/// <see cref="Time"/> = partii töö koguaeg (null = masin valimata või arvutatavaid ridu pole).</summary>
public sealed record QuoteBatchPart(int Number, string Label, string MachineId, string MaterialKey,
    IReadOnlyList<QuoteRowRecord> Rows, QuoteTimeBreakdown? Time, string CutTimeModel);

/// <summary>Pakkumise avamisel taastatav partii: read ja partii valikud (esimeselt realt).</summary>
public sealed record QuoteRowGroup(int Batch, string MachineId, string CutGas, string WorkPlanName, string MaterialKey, double? ThicknessMm,
    IReadOnlyList<QuoteRowRecord> Rows);

/// <summary>
/// Kiri p 1.1 (mitu materjali ühes pakkumises): mitme partiiga töö pakkumine sisaldab kõigi partiide ridu (igal real oma partii masin,
/// materjal ja paksus), summad on üle kõigi partiide. Masin ja materjal on esimese partii omad (kehtiv masina id, Pakkumiste loend neid
/// ei näita); märkustesse läheb partiide loend. Avamine taastab partiid <see cref="GroupForRestore"/> järgi. WPF-ist sõltumatu (testid: tests/Quote.History).
/// </summary>
public static class QuoteBatches
{
    /// <summary>Täidab pakkumise read, summad, masina, materjali, ajad ja märkused partiidest. Partii ilma ridadeta jäetakse välja.
    /// Ajad (masinaaeg, inimfaktor, koguaeg) on summa ainult siis, kui igal partiil on aeg olemas – osaline summa eksitaks.</summary>
    public static void Apply(QuoteRecord quote, IReadOnlyList<QuoteBatchPart> batches, bool showPrice = false)
    {
        var used = batches.Where(b => b.Rows.Count > 0).ToList();
        quote.Rows = used.SelectMany(b => b.Rows).ToList();
        quote.TotalEur = quote.Rows.Sum(r => r.TotalPrice);
        quote.TotalKg = quote.Rows.Sum(r => r.WeightKg * r.Quantity);
        quote.TotalMin = quote.Rows.Sum(r => r.CutTimeMin * r.Quantity);
        quote.MachineId = used.Select(b => b.MachineId).FirstOrDefault(id => !string.IsNullOrWhiteSpace(id)) ?? "";
        quote.MaterialKey = used.Select(b => b.MaterialKey).FirstOrDefault(k => !string.IsNullOrWhiteSpace(k)) ?? "";
        bool allTimes = used.Count > 0 && used.All(b => b.Time != null);
        var merged = allTimes ? MergeTime(used.Select(b => b.Time!).ToList()) : null;
        quote.MachineMin = merged?.MachineMin;
        quote.HumanMin = merged?.HumanMin;
        quote.JobMin = merged?.TotalMin;
        quote.TimeBreakdownJson = merged?.ToJson() ?? "";
        quote.CutTimeModel = string.Join("/", used.Select(b => b.CutTimeModel).Where(m => !string.IsNullOrWhiteSpace(m)).Distinct());
        quote.Notes = Describe(used, showPrice);
    }

    /// <summary>Märkuste tekst: „Partiid (2):” ja rida partii kohta (nimi, detailide arv, hind).</summary>
    public static string Describe(IReadOnlyList<QuoteBatchPart> batches, bool showPrice = false)
    {
        // Hind ainult siis, kui hinnad on sisse lülitatud (Jüri 27.10: Calculaatoris hindu ei arvutata).
        var lines = new List<string> { $"Partiid ({batches.Count}):" };
        foreach (var b in batches)
            lines.Add(showPrice ? $"{b.Label} · {b.Rows.Count} det. · {b.Rows.Sum(r => r.TotalPrice).ToString("0.00", CultureInfo.CurrentCulture)} €"
                                : $"{b.Label} · {b.Rows.Count} det.");
        return string.Join("\n", lines);
    }

    /// <summary>Partiide ajajaotuste summa: ajad ja lehed liidetakse, read sama võtme järgi (esimese ilmumise järjekorras).</summary>
    public static QuoteTimeBreakdown? MergeTime(IReadOnlyList<QuoteTimeBreakdown> list)
    {
        if (list.Count == 0) return null;
        if (list.Count == 1) return list[0];
        var modes = list.Select(t => t.Mode).Where(m => !string.IsNullOrEmpty(m)).Distinct().ToList();
        return new QuoteTimeBreakdown
        {
            Mode = string.Join("+", modes),
            Confirmed = list.All(t => t.Confirmed),
            SheetsCount = list.Sum(t => t.SheetsCount),
            SheetsEstimated = list.Any(t => t.SheetsEstimated),
            SheetFormat = string.Join(", ", list.Select(t => t.SheetFormat).Where(f => !string.IsNullOrWhiteSpace(f)).Distinct()),
            MachineMin = list.Sum(t => t.MachineMin),
            HumanMin = list.Sum(t => t.HumanMin),
            PersonMin = list.Sum(t => t.PersonMin),
            BlockingMin = list.Sum(t => t.BlockingMin),
            TotalMin = list.Sum(t => t.TotalMin),
            ThroughputMin = list.Sum(t => t.ThroughputMin),
            MachineLines = MergeLines(list.SelectMany(t => t.MachineLines)),
            HumanLines = MergeLines(list.SelectMany(t => t.HumanLines)),
        };
    }

    private static List<QuoteTimeLine> MergeLines(IEnumerable<QuoteTimeLine> lines)
        => lines.GroupBy(l => l.Key).Select(g => new QuoteTimeLine(g.Key, g.First().Label, g.Sum(l => l.Units), g.First().Unit,
                g.Sum(l => l.Minutes), string.Join("; ", g.Select(l => l.Note).Where(n => !string.IsNullOrWhiteSpace(n)).Distinct())))
            .ToList();

    /// <summary>Kas pakkumine on salvestatud mitme partiiga (vähemalt kaks erinevat partii numbrit).</summary>
    public static bool IsMultiBatch(IEnumerable<QuoteRowRecord> rows)
        => rows.Where(r => r.Batch > 0).Select(r => r.Batch).Distinct().Skip(1).Any();

    /// <summary>Read partiide kaupa (partii numbri järjekorras; partiita read viimases rühmas). Partii valikud tulevad rühma esimeselt realt,
    /// materjal partii materjalist või selle puudumisel rea materjalist.</summary>
    public static List<QuoteRowGroup> GroupForRestore(IEnumerable<QuoteRowRecord> rows)
        => rows.GroupBy(r => r.Batch).OrderBy(g => g.Key > 0 ? g.Key : int.MaxValue).Select(g =>
            {
                var first = g.First();
                string material = !string.IsNullOrWhiteSpace(first.BatchMaterialKey) ? first.BatchMaterialKey! : first.MaterialKey ?? "";
                return new QuoteRowGroup(g.Key, first.MachineId ?? "", first.CutGas ?? "", first.WorkPlanName ?? "", material,
                    first.BatchThicknessMm, g.ToList());
            }).ToList();
}
