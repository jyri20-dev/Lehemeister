namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>
/// Jüri 28.10: „Alguse nurk” – Reeglite valik ja „Nestingu loogika” kaart inglise keeles (UiLanguage leiab välja English27* peegeldusega).
/// Kaardi selgitus ja nupu kokkuvõte tulevad koodist (NestPage.Loogika.cs, L).
/// </summary>
public static partial class UiLanguage
{
    private static readonly Dictionary<string, string> English2731Nurk = new(StringComparer.Ordinal)
    {
        ["Alguse nurk"] = "Start corner",
        ["Alt vasak"] = "Bottom left",
        ["Üleval vasak"] = "Top left",
        ["Alt parem"] = "Bottom right",
        ["Üleval parem"] = "Top right",
        ["Alt vasak (vaikimisi)"] = "Bottom left (default)",
        ["Detailide ladumise suund · jääk jääb · alguse nurk"] = "Part laying direction · remnant at · start corner",
        ["Ladumine algab alt vasakult."] = "Laying starts from bottom left.",
        ["Ladumise suund, alguse nurk, pööramine ja jäägi äralõige piltidega."] =
            "Laying direction, start corner, rotation and remnant cut-off with pictures.",
        ["Lehe nurk, kust detailide ladumine algab (nagu lõuendil näha); jääk jääb vastasküljele.\nVaikimisi alt vasak – lehe nullpunkt.\n„Jääk jääb: Paremale” hoiab detailid vasakul ja „Üles” all – siis valib nurk ainult teise telje."] =
            "The sheet corner where part laying starts (as seen on the canvas); the remnant stays on the opposite side.\nDefault bottom left – the sheet origin.\n“Remnant at: Right” keeps the parts on the left and “Top” at the bottom – then the corner only picks the other axis.",
    };
}
