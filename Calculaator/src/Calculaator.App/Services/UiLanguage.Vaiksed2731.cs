namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>
/// 2.7.32 (kiri p 2.1.2.3): töö riba kompaktse ekspordinupu staatiline tekst inglise keeles.
/// UiLanguage leiab välja English27* peegeldusega (UiLanguage.cs lõpp).
/// </summary>
public static partial class UiLanguage
{
    private static readonly Dictionary<string, string> English2731Vaiksed = new(StringComparer.Ordinal)
    {
        ["Ekspordi ▾"] = "Export ▾",
    };
}
