namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>
/// Jüri 10.11 (jäägiladu): Nestingu lehe jäägilao nuppude ja menüüde tekstid inglise keeles (XAML-i tekstid; koodis olevad tekstid ja aknad
/// tulevad L(et, en)-ist). UiLanguage leiab välja English27* peegeldusega (UiLanguage.cs lõpp).
/// </summary>
public static partial class UiLanguage
{
    private static readonly Dictionary<string, string> English27Jaagiladu = new(StringComparer.Ordinal)
    {
        ["+ Jääk laost…"] = "+ Remnant from stock…",
        ["Lisa jäägilaost sama materjali ja paksusega jääk. Igaüks on üks leht (kogus 1); nesting täidab jäägid enne täislehti."] =
            "Add a remnant of the same material and thickness from the remnant stock. Each one is one sheet (count 1); nesting fills the remnants before full sheets.",
        ["Salvesta jääk lattu…"] = "Save remnant to stock…",
        ["Salvesta jääk lattu"] = "Save remnant to stock",
        ["Salvestab lehe kasutatava jäägi (mõõt, materjal) jäägilattu, et seda hiljem nestingus kasutada."] =
            "Saves the sheet's reusable remnant (size, material) to the remnant stock for later nesting.",
        ["Märgi jäägid kasutatuks"] = "Mark remnants as used",
        ["Märgib selle paigutuse laojäägid laos kasutatuks (tavaliselt teeb seda Monitori eksport)."] =
            "Marks this layout's stock remnants as used in stock (the Monitor export usually does this).",
        ["Märgib selle paigutuse laojäägid laos kasutatuks (Monitori eksport küsib seda ka ise)."] =
            "Marks this layout's stock remnants as used in stock (the Monitor export also asks for it).",
        ["Jäägiladu"] = "Remnant stock",
        ["Jääk lattu"] = "Remnant to stock",
    };
}
