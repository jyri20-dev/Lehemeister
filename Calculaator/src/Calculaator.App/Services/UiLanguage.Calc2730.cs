namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>2.7.30 (Jüri 21.–22.10): paksus jääb materjali vahetusel alles, kui see on uues valikus; PDF/DXF ekspordi paksusekontroll; TwinLine ainult kandilistel detailidel.</summary>
public static partial class UiLanguage
{
    private static readonly Dictionary<string, string> English2730Calc = new(StringComparer.Ordinal)
    {
        ["Vali uus paksus"] = "Select a new thickness",
        ["TwinLine ainult kandilistel detailidel: kaarjale või ümarale detailile ei saa TwinLine'i sisse lülitada"]
            = "TwinLine only for rectangular parts: it cannot be switched on for an arced or round part",
    };
}
