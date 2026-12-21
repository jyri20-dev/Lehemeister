namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>2.7.29 (Jüri 14.10): TwinLine detaili kaupa ja masina järgi – Masinad lehe märkeruut ja veerg, Nestingu lehe uued vihjed. Käitusajal valitavad tekstid (L(...) / E(...)) on koodis kahes keeles.</summary>
public static partial class UiLanguage
{
    private static readonly Dictionary<string, string> English2729TwinLine = new(StringComparer.Ordinal)
    {
        ["Masin tohib TwinLine'i (ühislõiget)"] = "Machine allows TwinLine (common cut)",
        ["machines.json „twinline”: Nestingu lehe TwinLine märkeruut on lubatud ainult sellise masinaga. Tarnitud: Laser 1 ja Star 12 sees, muud väljas."]
            = "machines.json \"twinline\": the TwinLine check box on the Nesting page is enabled only with such a machine. Shipped: Laser 1 and Star 12 on, the others off.",
        ["Tühi väli: automaatne vahe paksuse järgi. Käsitsi vähemalt paksuse väikseim vahe; 0 mm ei ole lubatud."]
            = "Blank: automatic spacing by thickness. A manual value must be at least the minimum by thickness; 0 mm is not allowed.",
        ["Sees: kahe TwinLine-detaili vahele jääb kiire laius (Seaded: TwinLine kiire laius, vaikimisi 0,125 mm), kõigile teistele paaridele tavaline detaili vahe. Detaili TwinLine seatakse Kalkulatsiooni tabeli veerus „TwinLine” (ristkülikud on vaikimisi sees).\nVäljas: kõigile paaridele tavaline detaili vahe.\nLubatud ainult masinal, mis tohib TwinLine'i (Laser 1, Star 12)."]
            = "On: the spacing between two TwinLine parts is the beam width (Settings: TwinLine beam width, 0.125 mm by default), every other pair keeps the ordinary part spacing. A part's TwinLine is set in the TwinLine column of the Calculation table (rectangles are on by default).\nOff: every pair keeps the ordinary part spacing.\nOnly with a machine that allows TwinLine (Laser 1, Star 12).",
        ["Tühi vahe: automaatne paksuse järgi. 0 mm ei ole lubatud."] = "Blank spacing: automatic by thickness. 0 mm is not allowed.",
    };
}
