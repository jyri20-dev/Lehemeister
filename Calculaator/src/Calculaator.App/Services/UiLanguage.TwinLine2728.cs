namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>2.7.28 (Jüri 13.10): TwinLine (ühislõige) – Nestingu lehe lüliti ja Seadete välja „TwinLine kiire laius” tekstid. Kinnitus-, vihje- ja PDF-tekstid valitakse käitusajal keele järgi (L(...) / E(...)), neid siin ei tõlgita.</summary>
public static partial class UiLanguage
{
    private static readonly Dictionary<string, string> English2728TwinLine = new(StringComparer.Ordinal)
    {
        ["TwinLine kiire laius (mm)"] = "TwinLine beam width (mm)",
        ["twinline_beam_mm: kui Nestingu lehel on TwinLine (ühislõige) sisse lülitatud, on kahe detaili vahele jääv vahe selle laiune (kiire laius, vaikimisi 0,125 mm); tavaline detaili vahe reegel siis ei kehti. Detaili enda mõõt, pind, hind ja lõikepikkus ei muutu. Vahemik 0–2 mm. Lüliti väljas ei mõjuta midagi."]
            = "twinline_beam_mm: when TwinLine (common cut) is switched on in Nesting, the spacing between two parts is this wide (the beam width, 0.125 mm by default) and the ordinary part spacing rule does not apply. The part's own size, area, price and cut length do not change. Range 0–2 mm. With the switch off it has no effect.",
        ["TwinLine (ühislõige)"] = "TwinLine (common cut)",
        ["Sees: kahe detaili vahele jääb kiire laius (Seaded: TwinLine kiire laius, vaikimisi 0,125 mm); detailide vahe väli on lukus.\nVäljas: kehtib tavaline detaili vahe reegel."]
            = "On: the spacing between two parts is the beam width (Settings: TwinLine beam width, 0.125 mm by default); the part spacing field is locked.\nOff: the ordinary part spacing rule applies.",
    };
}
