namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>
/// Ühised tööd ja pakkumised serveris: menüü ja Pakkumiste lehe staatilised tekstid inglise keeles (English27* register, UiLanguage.cs lõpp).
/// Aknad ja teated tulevad koodist (L / Tr).
/// </summary>
public static partial class UiLanguage
{
    private static readonly Dictionary<string, string> English2731SharedJobs = new(StringComparer.Ordinal)
    {
        ["Ühised tööd serveris…"] = "Shared jobs on the server…",
        ["Salvesta serverisse"] = "Save to server",
        ["Kõik kasutajad"] = "All users",
        ["Ainult minu"] = "Only mine",
        ["Selle arvuti andmebaas"] = "This computer's database",
        ["Autor"] = "Author",
        ["Pakkumine"] = "Quote",
        ["Salvestatud"] = "Saved",
        ["Kustuta"] = "Delete",
    };
}
