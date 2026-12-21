using FinestSteelCalculator.Infrastructure.Services;

namespace FinestSteelCalculator.Infrastructure.Integrations;

/// <summary>
/// Monitori pakkumise read samast tööst, millest kirjutatakse Monitori xlsx ("Table p. 1", <see cref="MonitorSheetWriter"/>):
/// artikli kood = veerg A (<see cref="MonitorPartLine.MonitorName"/>: joonise failinimi koguse tähisega või detaili nimi; kui see on pikem kui
/// Monitori artiklikoodi piir <see cref="MonitorQuotePlanner.PartNumberMax"/>, siis rea nimi – piiri kontroll jääb planeerijasse), kirjeldus = veerg E (materjal, <see cref="MonitorSheetWriter.PartMaterialSpec"/>),
/// kogus = veerg G, tüki kaal = veerg F. Xlsx-is hinda ei ole (TruTops ei ekspordi hinda); API-le läheb kalkulatsiooni tüki hind
/// (lõikamine + lisatööd), puudumisel arvutab Monitor ise.
/// </summary>
public static class MonitorErpRowMapping
{
    /// <param name="unitPriceById">Detaili id → tüki hind (0 = puudub).</param>
    public static List<MonitorQuoteLine> FromJobs(IReadOnlyList<MonitorSheetJob> jobs, Func<string, double> unitPriceById)
    {
        ArgumentNullException.ThrowIfNull(jobs);
        ArgumentNullException.ThrowIfNull(unitPriceById);
        bool many = jobs.Count > 1;
        var lines = new List<MonitorQuoteLine>();
        foreach (var job in jobs)
            foreach (var part in job.Parts)
                lines.Add(MonitorQuotePlanner.Line(PartNumber(part), MonitorSheetWriter.PartMaterialSpec(job, part), part.Quantity, part.WeightKg,
                    unitPriceById(part.Id), many ? job.BatchLabel : ""));
        return lines;
    }

    /// <summary>Artikli kood: sama mis xlsx veerg A, kui see mahub Monitori koodi piiri (20 märki); muidu rea nimi nagu enne.</summary>
    public static string PartNumber(MonitorPartLine part)
    {
        ArgumentNullException.ThrowIfNull(part);
        string name = part.MonitorName.Trim();
        return name.Length <= MonitorQuotePlanner.PartNumberMax ? part.MonitorName : part.Name;
    }
}
