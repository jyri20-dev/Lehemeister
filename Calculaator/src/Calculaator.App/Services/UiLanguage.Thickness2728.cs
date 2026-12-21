namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>
/// 2.7.28: paksuse valik (programm ei vali paksust ise) ingliskeelsed tõlked: vihje paksuse valikul.
/// UiLanguage leiab väljad English27* peegeldusega (UiLanguage.cs lõpp).
/// </summary>
public static partial class UiLanguage
{
    private static readonly Dictionary<string, string> English2728Thickness = new(StringComparer.Ordinal)
    {
        ["Vali paksus"] = "Select the thickness",
        ["Vali paksus millimeetrites."] = "Select the thickness in millimetres.",
    };
}
