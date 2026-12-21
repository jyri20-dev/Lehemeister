namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>27.10 disain: nestingu parem paan – Reeglite põhiväljad ja „Täpsem”, kokkuvõtte rida, lehe kaardi menüü.</summary>
public static partial class UiLanguage
{
    private static readonly Dictionary<string, string> English2731Reeglid = new(StringComparer.Ordinal)
    {
        ["Detailide vahe"] = "Part spacing", ["Servavaru"] = "Edge margin", ["Pööramine"] = "Rotation",
        ["Jääk jääb"] = "Remnant at", ["Jäägi äralõige"] = "Remnant cut-off", ["TÄPSEM"] = "ADVANCED",
        ["Vaba 90°"] = "Free 90°", ["Vaba 45°"] = "Free 45°", ["0° ja 180°"] = "0° and 180°", ["Ainult 0°"] = "Only 0°",
        ["Käsitsi…"] = "Custom…", ["Paremale"] = "Right", ["Üles"] = "Top",
        ["Üks sirge lõige"] = "One straight cut", ["Kaks lõiget"] = "Two cuts", ["Astmeline"] = "Graded", ["Ei eraldata"] = "Not separated",
        ["Luba peegeldus"] = "Allow mirroring", ["Lehtede järjekord"] = "Sheet order", ["Arvutusaeg"] = "Calculation time",
        ["Täituvus"] = "Utilisation", ["Lehti"] = "Sheets", ["Koguaeg"] = "Total time", ["Hind kokku"] = "Total price",
        ["Tee leht detailide mõõtu"] = "Trim sheet to parts", ["Muuda lehe mõõtu…"] = "Change sheet size…",
        ["Vähendab lehe detailide ümber koos servavaruga. Paigutus ja detailide vahed säilivad."]
            = "Shrinks the sheet around the parts including the edge margin. Layout and part spacing are kept.",
        ["Kaalutud täituvus: detailide pind / lehtede pind (korduvad lehed kaasa)."]
            = "Weighted utilisation: part area / sheet area (repeated sheets included).",
        ["Füüsiliste lehtede koguarv, sealhulgas korduvad paigutused."] = "Total physical sheets, including repeated layouts.",
        ["Vaba serv lehe ääre ja detailide vahel millimeetrites."] = "Free edge between the sheet border and the parts, in millimetres.",
        ["Mis järjekorras nesting lehemõõte kasutab, kui neid on mitu."] = "The order in which nesting uses the sheet sizes when there are several.",
    };
}
