using System.Globalization;
using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.Core.Services;

/// <summary>
/// 2.7.31 (Jüri 26.10): partiid – üks töö (klient) võib koosneda mitmest partiist, igaühel oma masin (pink), materjal, mark ja paksus,
/// nt 10 faili 6 mm Star 12-l ja 20 faili 15 mm Gaasil. Kalkulatsiooni ja Nestingu leht näitavad korraga ühte (aktiivset) partiid;
/// Monitori Excel ja nestingu XML/XLSX koondavad kõik partiid ühte faili. Siin on WPF-ist sõltumatu osa: partii nimi ja ekspordi
/// eelkontroll (testid: tests/Batches).
/// </summary>
public static class ProductionBatches
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>Ühe partii lühike nimi nimekirja ja ekspordi hoiatuste jaoks, nt „Partii 2 · 15 mm S355 J2 · Gaas · 20 det.”.
    /// Paksus, mark ja masin jäetakse välja, kui need on valimata; detailide arv on alati.</summary>
    public static string Label(int number, double? thicknessMm, string? mark, string? machineName, int rowCount, bool english = false)
    {
        var parts = new List<string> { (english ? "Batch " : "Partii ") + number.ToString(Inv) };
        string material = string.Join(" ", new[]
        {
            thicknessMm is > 0 ? Thickness(thicknessMm.Value) + " mm" : english ? "thickness?" : "paksus?",
            (mark ?? string.Empty).Trim(),
        }.Where(s => s.Length > 0));
        parts.Add(material);
        if (!string.IsNullOrWhiteSpace(machineName)) parts.Add(machineName.Trim());
        parts.Add(english ? $"{rowCount} part{(rowCount == 1 ? "" : "s")}" : $"{rowCount} det.");
        return string.Join(" · ", parts);
    }

    /// <summary>Lühike nimi ilma detailide arvuta (failide ja hoiatuste ette), nt „Partii 2 · 15 mm S355 J2 · Gaas”.</summary>
    public static string ShortLabel(int number, double? thicknessMm, string? mark, string? machineName, bool english = false)
    {
        string full = Label(number, thicknessMm, mark, machineName, 0, english);
        int cut = full.LastIndexOf(" · ", StringComparison.Ordinal);
        return cut > 0 ? full[..cut] : full;
    }

    /// <summary>„6”, „1,5”, „0,75” – paksus nagu Kalkulatsiooni valikus (kuni 2 kohta, koma).</summary>
    public static string Thickness(double mm) => mm.ToString("0.##", Inv).Replace('.', ',');

    /// <summary>Ühe partii ekspordiks vajalik kokkuvõte (WPF-i read ja lehed on siia juba teisendatud). <paramref name="TwinLineLayout"/>:
    /// partii nesting on arvutatud TwinLine'iga (ühislõige).</summary>
    public sealed record ExportInput(string Label, MachineConfig? Machine, IReadOnlyList<Part> Parts, IReadOnlyList<NestSheet> Sheets,
        bool TwinLineLayout = false);

    /// <summary>Mitme partii koondekspordi eelkontroll. Tagastab vead, mis peatavad ekspordi (tühi = korras):
    /// <list type="bullet">
    /// <item>partiil on detaile, aga masin on valimata;</item>
    /// <item>mõnel detailil puudub paksus või materjal (materjal ei leidunud selle partii marki/paksuse järgi);</item>
    /// <item>hinnanguline PDF-i mõõdumudel (ei ole tootmisgeomeetria);</item>
    /// <item>nesti leht ei mahu selle partii masina lauale (<see cref="MachineSheetPolicy.Fits"/>);</item>
    /// <item>TwinLine'iga nestitud partii masin TwinLine'i ei luba (masin vahetati pärast nestimist);</item>
    /// <item><paramref name="requireNest"/>: Nestingu lehe eksport (XML/XLSX) vajab vähemalt ühte nestitud partiid.</item>
    /// </list>
    /// Tühi partii (detaile ja lehti pole) jäetakse vaikselt vahele. Nestimata partii Nestingu ekspordil ei ole viga, vaid
    /// <see cref="NotNested"/> annab nende nimed, et kutsuja küsiks kinnitust.</summary>
    public static List<string> ExportProblems(IReadOnlyList<ExportInput> batches, bool requireNest, bool english = false)
    {
        var problems = new List<string>();
        foreach (var b in batches)
        {
            if (b.Parts.Count == 0 && b.Sheets.Count == 0) continue;
            if (b.Machine == null)
                problems.Add(english ? $"{b.Label}: machine not selected" : $"{b.Label}: masin on valimata");

            var noThickness = b.Parts.Where(p => !(p.ThicknessMm > 0) || !double.IsFinite(p.ThicknessMm)).Select(Name).ToList();
            if (noThickness.Count > 0)
                problems.Add((english ? $"{b.Label}: thickness missing: " : $"{b.Label}: paksus puudub: ") + List(noThickness));

            var noMaterial = b.Parts.Where(p => p.ThicknessMm > 0 && string.IsNullOrWhiteSpace(p.MaterialKey)).Select(Name).ToList();
            if (noMaterial.Count > 0)
                problems.Add((english ? $"{b.Label}: material not found (check material, grade and thickness): "
                    : $"{b.Label}: materjal puudub (kontrolli materjali, marki ja paksust): ") + List(noMaterial));

            var estimate = b.Parts.Where(p => p.IsEstimateOnly).Select(Name).ToList();
            if (estimate.Count > 0)
                problems.Add((english ? $"{b.Label}: estimated PDF model is not production geometry: "
                    : $"{b.Label}: hinnanguline PDF-i mõõdumudel ei ole tootmisgeomeetria: ") + List(estimate));

            if (b.Machine != null)
            {
                var tooBig = b.Sheets.Where(s => !MachineSheetPolicy.Fits(b.Machine, s.Width, s.Height)).ToList();
                if (tooBig.Count > 0)
                {
                    var bed = MachineSheetPolicy.Bed(b.Machine);
                    problems.Add(english
                        ? $"{b.Label}: {tooBig.Count} sheet(s) exceed the work area of „{b.Machine.Name}” {bed.Width:0} × {bed.Height:0} mm"
                        : $"{b.Label}: {tooBig.Count} lehte ületab masina „{b.Machine.Name}” tööala {bed.Width:0} × {bed.Height:0} mm");
                }
                if (b.TwinLineLayout && !b.Machine.TwinLine && b.Sheets.Any(s => s.PlacedParts.Count > 0))
                    problems.Add(english
                        ? $"{b.Label}: the layout uses TwinLine, but „{b.Machine.Name}” does not allow TwinLine – nest this batch again"
                        : $"{b.Label}: paigutus on TwinLine'iga, aga masin „{b.Machine.Name}” TwinLine'i ei luba – nesti partii uuesti");
            }
        }
        if (requireNest && !batches.Any(b => b.Sheets.Count > 0))
            problems.Add(english ? "No batch has been nested yet." : "Ühtegi partiid pole veel nestitud.");
        return problems;
    }

    /// <summary>Partiid, millel on detaile, aga nestingut pole (Nestingu ekspordist jäävad need välja).</summary>
    public static List<string> NotNested(IReadOnlyList<ExportInput> batches)
        => batches.Where(b => b.Parts.Count > 0 && b.Sheets.Count == 0).Select(b => b.Label).ToList();

    private static string Name(Part p) => string.IsNullOrWhiteSpace(p.Name) ? "?" : p.Name.Trim();

    private static string List(IReadOnlyList<string> names)
    {
        var distinct = names.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return string.Join(", ", distinct.Take(8)) + (distinct.Count > 8 ? $" (+{distinct.Count - 8})" : "");
    }
}
