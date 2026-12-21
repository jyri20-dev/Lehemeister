namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>
/// Kiri v2 (Jüri 08.11): impordi, „Uus projekt” küsimuse ja koguste tabeli tekstid inglise keeles (XAML-i tekstid; koodis ehitatud
/// aknad kasutavad DialogKit.L-i). UiLanguage leiab välja English27* peegeldusega (UiLanguage.cs lõpp).
/// </summary>
public static partial class UiLanguage
{
    private static readonly Dictionary<string, string> English27KiriV2Import = new(StringComparer.Ordinal)
    {
        ["Kogused tabelist (kogu töö)…"] = "Quantities from a table (whole job)…",
        ["Kogused tabelist…"] = "Quantities from a table…",
    };
}
