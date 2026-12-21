namespace FinestSteelCalculator.App.Wpf.Services;

public static partial class UiLanguage
{
    private static readonly Dictionary<string, string> English2730TimeAdjustments = new(StringComparer.Ordinal)
    {
        ["Lõikeaja lisandid materjali ja paksuse järgi"] = "Cutting time additions by material and thickness",
        ["Kehtib kõigile masinatele ja lõikeaja allikatele. Paksused tulevad materjalide tabelist."] =
            "Applies to all machines and cutting time sources. Thicknesses come from the materials table.",
        ["Ajalisand %"] = "Time addition %",
        ["Lisa min/detail"] = "Extra min/part",
        ["Paksus, mm"] = "Thickness, mm",
        ["Materjalirühm"] = "Material group",
        ["Must teras"] = "Mild steel",
        ["Roostevaba teras"] = "Stainless steel",
        ["Alumiinium"] = "Aluminium",
        ["Kõik materjalirühmad"] = "All material groups",
        ["Lõppaeg = baaslõikeaeg × (1 + ajalisand / 100) + kogus × lisa min/detail. Mõlemad 0 = lisaaega ei lisata."] =
            "Total time = base cutting time × (1 + addition / 100) + quantity × extra min/part. Both 0 = no additional time.",
        ["Ajalisand peab olema null või positiivne arv."] = "The time addition must be zero or a positive number.",
        ["Lisa esmalt materjal koos paksusega Materjalide lehel."] = "First add a material with its thickness on the Materials page."
    };
}
