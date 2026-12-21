namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>
/// 27.10 disain: üherealise päise ja töö riba (partiid, klient, eksport) staatilised tekstid inglise keeles.
/// UiLanguage leiab väljad English27* peegeldusega (UiLanguage.cs lõpp); partii vahekaartide ja menüü tekstid tulevad koodist (Tr).
/// </summary>
public static partial class UiLanguage
{
    private static readonly Dictionary<string, string> English2731JobBar = new(StringComparer.Ordinal)
    {
        ["Uus partii samasse töösse (teine paksus, materjal või masin). Praegune partii jääb alles."] =
            "New batch in the same job (another thickness, material or machine). The current batch is kept.",
        ["Vaheta heleda ja tumeda vaate vahel"] = "Switch between the light and dark view",
        ["Klient…"] = "Customer…",
        ["Vali ekspordi formaat. Monitori failid (XLSX, Excel) vajavad klienti."] =
            "Choose the export format. The Monitor files (XLSX, Excel) need a customer.",
        ["Tööülevaade"] = "Overview",
        ["Töö ülevaade ja kiirlingid"] = "Work overview and quick links",
        ["Täpsem"] = "Advanced",
        ["Impordi"] = "Import",
        ["Kalkulatsiooni tabel (kõik veerud, hinnajaotus)"] = "Calculation table (all columns, price breakdown)",
        ["Joonise puhastaja (vana)"] = "Drawing cleaner (old)",
        ["DXF korrastaja asukoht…"] = "DXF sorter location…",
        ["Calculaator: detailid, nesting ja hind ühes vaates"] = "Calculator: parts, nesting and price in one view",
        ["Ava DXF korrastaja (CAD töölaud): DXF-detailid, STEP, jooniste puhastaja, kontuurid. Salvestatud kausta saad lohistada Calculaatori lohistusalale."] =
            "Open the DXF sorter (CAD workbench): DXF parts, STEP, drawing cleaner, contours. Drag the saved folder onto the Calculator drop area.",
    };
}
