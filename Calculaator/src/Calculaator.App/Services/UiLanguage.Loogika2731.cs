namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>
/// 2.7.32 (kiri p 3): nupu „Nestingu loogika” ja selle hüpikakna staatilised tekstid inglise keeles. UiLanguage leiab välja English27*
/// peegeldusega (UiLanguage.cs lõpp); hüpikakna sisu tõlgitakse avamisel (NestPage.Loogika.cs), kokkuvõte tuleb koodist (L).
/// Juba olemasolevad võtmed (Automaatne, Paremale, Üles, pööramise ja äralõike valikud, Pööramine, Pikem külg piki lehte) on teistes failides.
/// </summary>
public static partial class UiLanguage
{
    private static readonly Dictionary<string, string> English2731Loogika = new(StringComparer.Ordinal)
    {
        ["Nestingu loogika"] = "Nesting logic",
        ["Ava nestingu loogika…"] = "Open nesting logic…",
        ["Detailide ladumise suund, pööramine ja jäägi äralõige piltidega. Samad valikud on vahekaardil „Reeglid”."] =
            "Part laying direction, rotation and remnant cut-off with pictures. The same options are on the Rules tab.",
        ["Ladumise suund, pööramine ja jäägi äralõige piltidega."] = "Laying direction, rotation and remnant cut-off with pictures.",
        ["Sulge"] = "Close",
        ["Valik muudab samu välju mis vahekaart „Reeglid”. Ladumise suuna või pööramise muutus arvutab nestingu uuesti."] =
            "A choice changes the same fields as the Rules tab. Changing the laying direction or rotation re-runs the nesting.",
        ["DETAILIDE LADUMISE SUUND · JÄÄK JÄÄB"] = "PART LAYING DIRECTION · REMNANT AT",
        ["Lehe kuju järgi: laial lehel nagu „Paremale”."] = "By sheet shape: on a wide sheet like “Right”.",
        ["Ladumine alt üles (Y), siis paremale – jääk on parempoolne riba."] =
            "Laid bottom to top (Y), then to the right – the remnant is the right-hand strip.",
        ["Ladumine vasakult paremale (X), siis üles – pikad detailid piki lehte, jääk on ülemine riba."] =
            "Laid left to right (X), then up – long parts lie along the sheet, the remnant is the top strip.",
        ["Pööramine"] = "Rotation",
        ["Detaili pikem külg lehe pika külje suunas."] = "The part's longer side along the sheet's long side.",
        ["Pöörab 90° sammuga."] = "Rotates in 90° steps.",
        ["Pöörab 45° sammuga."] = "Rotates in 45° steps.",
        ["Nagu joonisel või ümber pööratult."] = "As drawn or turned upside down.",
        ["Nagu joonisel, ei pöörata."] = "As drawn, no rotation.",
        ["Detaili oma pööramine (vahekaart „Detail”) jääb kehtima."] = "A part's own rotation (Part tab) still applies.",
        ["Jäägi äralõige (trimoff)"] = "Remnant cut-off (trim-off)",
        ["Üks lõige X või Y pidi – sinna, kus jääb suurem jääk."] = "One cut along X or Y – where the larger remnant is left.",
        ["Sirge lõige nii X kui Y pidi (kaugeima detailini)."] = "A straight cut along both X and Y (to the farthest part).",
        ["Detailide ümbris + vahe, iga rida eraldi – väikseim praak."] = "Part bounding box + spacing, row by row – the least scrap.",
        ["Jääki ei eraldata – kogu leht läheb kulusse."] = "No remnant is separated – the whole sheet is consumed.",
        ["Hall – kulu (praak arvestatakse kulu sisse)"] = "Grey – consumed (scrap counted in)",
        ["Katkendjoon – kasutatav jääk"] = "Dashed – reusable remnant",
    };
}
