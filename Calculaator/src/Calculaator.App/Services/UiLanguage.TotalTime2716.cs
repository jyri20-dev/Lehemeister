namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>
/// 2.7.16 (w2-total-ui) ingliskeelsed tõlked: töö koguaeg Kalkulatsiooni kaartidel ja hinnajaotuses, Nestingu statistikas,
/// PDF-is, Excelis ja pakkumiste ajaloos. UiLanguage leiab väljad English2716* ja Prefixes2716* peegeldusega (UiLanguage.cs lõpp).
/// Dünaamilised vihjed (JobTimeText) tehakse keele lipuga otse; siin on staatilised sildid, päised ja märked.
/// </summary>
public static partial class UiLanguage
{
    private static readonly Dictionary<string, string> English2716TotalTime = new(StringComparer.Ordinal)
    {
        // Kalkulatsiooni kaardid
        ["MASINA AEG"] = "MACHINE TIME", ["KOGUAEG"] = "TOTAL TIME",
        ["Klõps: lõppkontroll koguaja jaotusega."] = "Click: final check with the total time breakdown.",
        ["Impordi esmalt detailid."] = "Import parts first.",
        ["Vali masin: koguaeg arvutatakse valitud masina järgi."] = "Select a machine: the total time is computed for the selected machine.",
        // Hinnajaotus: AEG TÜKI KOHTA
        ["AEG TÜKI KOHTA"] = "TIME PER PIECE", ["Puhas lõikeaeg"] = "Net cutting time", ["Masina lisad/tk"] = "Machine extras/pc",
        ["Inimfaktor/tk"] = "Human factor/pc", ["Koguaeg/tk"] = "Total time/pc",
        ["Lehe tsükkel (paletivahetus, laadimine) + detailidevaheline aeg + seadistus / kogus, jagatud tüki kohta"] =
            "Sheet cycle (pallet change, loading) + time between parts + setup / quantity, per piece",
        ["Inimtegevused tüki kohta: lehe read jagatud lehel olevate tükkide, töö read kõigi tükkide vahel, detaili read detailile"] =
            "Human activities per piece: sheet lines shared by the pieces on the sheet, job lines by all pieces, part lines to the part",
        // Jüri valemi liikmed (spetsifikatsioon ptk 3) ja märked (JobTimeText)
        ["Masina lõikeaeg"] = "Machine cutting time", ["Lehe otsimine ja ettevalmistus"] = "Sheet search and preparation",
        ["Lehe peale panemine"] = "Sheet loading", ["Lehe mahavõtt"] = "Sheet unloading", ["Restvõre eemaldamine"] = "Skeleton removal",
        ["Laua ja lehe koristamine"] = "Table and sheet cleaning", ["Detailide käsitsemine (sh abivahend)"] = "Part handling (incl. lifting aid)",
        ["Masinaaeg"] = "Machine time", ["Koguaeg"] = "Total time", ["Läbilaskeaeg"] = "Throughput time", ["Inimminutid"] = "Person minutes",
        ["≈ hinnang, nestimata"] = "≈ estimate, not nested", ["hinnang, kinnitamata"] = "estimate, unconfirmed",
        ["inimfaktor laadimata (human_factor.json): 2.7.15 mudel, masina käsitsemisajad"] =
            "human factor not loaded (human_factor.json): 2.7.15 model, machine handling times",
        ["Puhas lõikeaeg (min)"] = "Net cutting time (min)",
        // Nestingu statistika
        ["Masinaaeg (lõikeaeg + lehe tsükkel + detailidevaheline + seadistus); vihjes read."] =
            "Machine time (cutting time + sheet cycle + time between parts + setup); the lines are in the hint.",
        ["Töö koguaeg = masinaaeg + inimfaktor (Jüri valem); vihjes jaotus ja läbilaskeaeg."] =
            "Total job time = machine time + human factor; the breakdown and throughput time are in the hint.",
        // PDF
        ["TEGEVUS"] = "ACTIVITY", ["ÜHIKUD"] = "UNITS", ["MIN"] = "MIN",
        ["Töö koguaeg (masinaaeg + inimfaktor)"] = "Total job time (machine time + human factor)",
        // Excel (kokkuvõte ja hinnajaotus)
        ["Masinaaeg kokku"] = "Machine time total", ["Inimfaktor kokku"] = "Human factor total", ["Koguaeg kokku"] = "Total time total",
        ["Inimfaktor min/tk"] = "Human factor min/pc", ["Koguaeg min/tk"] = "Total time min/pc",
        // Pakkumiste ajalugu
        ["Mudel"] = "Model", ["Lõikeaja mudel"] = "Cutting time model",
    };

    private static readonly (string Prefix, string Translation)[] Prefixes2716TotalTime =
    {
        ("Masina aeg: ", "Machine time: "),
        ("Koguaeg = masina aeg: ", "Total time = machine time: "),
        ("Inimfaktor (2.7.15, masina käsitsemisajad): ", "Human factor (2.7.15, machine handling times): "),
        ("Koguaeg: ", "Total time: "),
        ("Inimfaktor: ", "Human factor: "),
        ("Masinaaeg: ", "Machine time: "),
        ("Läbilaskeaeg: ", "Throughput time: "),
    };
}
