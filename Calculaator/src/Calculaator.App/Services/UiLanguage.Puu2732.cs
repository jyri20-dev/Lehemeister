namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>
/// Jüri 08.11 (kiri v2): detailide nimekirja vaated (hübriid / nagu TruTops), partii päised ja seadete valik inglise keeles.
/// UiLanguage leiab välja English27* peegeldusega (UiLanguage.cs lõpp); partii päiste, menüüde ja olekurea tekstid tulevad koodist (Tr).
/// </summary>
public static partial class UiLanguage
{
    private static readonly Dictionary<string, string> English2732Puu = new(StringComparer.Ordinal)
    {
        ["Hübriid (vaikimisi)"] = "Hybrid (default)",
        ["Nagu TruTops"] = "Like TruTops",
        ["Peida / näita partii detailid"] = "Hide / show the batch parts",
        ["Pink (partii masin). Ctrl+Shift+klõps: vali kõik sama pingi ja sama materjaliga detailid. Parem klõps: Muuda pinki…"] =
            "Machine (the batch machine). Ctrl+Shift+click: select all parts with the same machine and the same material. Right-click: Change machine…",
        ["Materjal (partii paksus ja mark). Ctrl+Shift+klõps: vali kõik sama materjaliga detailid. Parem klõps: Muuda materjali…"] =
            "Material (the batch thickness and grade). Ctrl+Shift+click: select all parts with the same material. Right-click: Change material…",
    };
}
