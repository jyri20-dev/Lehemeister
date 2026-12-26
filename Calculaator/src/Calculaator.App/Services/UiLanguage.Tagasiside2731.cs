namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>
/// Jüri 28.10 kasutusandmed ja ettepanekud: Seadete vahekaardi „Kasutusandmed” (UsageDataTab.xaml), Abi-menüü kirje ja seadete navigatsiooni
/// staatilised tekstid inglise keeles (English27* register, UiLanguage.cs lõpp). Aknad ja teated tulevad koodist (L / Tr).
/// <see cref="StaticLabelKey"/>: kas tekst on programmi staatiline silt (kasutusandmetes nupu nimeks ainult sellised).
/// </summary>
public static partial class UiLanguage
{
    private static readonly Dictionary<string, string> English2731Tagasiside = new(StringComparer.Ordinal)
    {
        ["Ettepanekud ja soovid…"] = "Suggestions and wishes…",
        ["Kasutusandmed"] = "Usage data",
        ["Kasutusandmed näitavad, milliseid lehti ja nuppe programmis kasutatakse, kui kaua toimingud kestavad ja millised vead tekivad. Andmed lähevad ainult ettevõtte enda serverisse (peaarvuti / NAS) ja neid näeb administraator brauserivaates. Nii saab programmi parandada seal, kus seda päriselt vaja on."] =
            "Usage data shows which pages and buttons of the program are used, how long operations take and which errors occur. The data goes only to the company's own server (main computer / NAS) and the administrator sees it in the browser view. This way the program can be improved where it is really needed.",
        ["Nõusolek"] = "Consent",
        ["Kogu kasutusandmeid ja saada serverisse"] = "Collect usage data and send it to the server",
        ["Valik kehtib ainult selles arvutis selle Windowsi kasutaja jaoks. Väljalülitamine kustutab ka saatmata andmed."] =
            "The choice applies only on this computer for this Windows user. Switching it off also deletes the unsent data.",
        ["Saada anonüümselt (ilma kasutajanimeta)"] = "Send anonymously (without the user name)",
        ["Server salvestab kasutajaks „anonüümne” ega salvesta selle arvuti tunnust."] = "The server stores the user as „anonymous” and does not store this computer's id.",
        ["Mida kogutakse"] = "What is collected",
        ["• avatud lehed ja nende aeg"] = "• opened pages and time spent on them",
        ["• vajutatud nupud ja menüüd"] = "• pressed buttons and menus",
        ["• toimingute kestus, nt nesting ja import"] = "• duration of operations, e.g. nesting and import",
        ["• vigade liik ja koht (ilma veateate ja failinimedeta)"] = "• error type and place (without the error message and file names)",
        ["• programmi versioon"] = "• the program version",
        ["Mida ei koguta"] = "What is not collected",
        ["• jooniseid"] = "• drawings",
        ["• failinimesid"] = "• file names",
        ["• kliente"] = "• customers",
        ["• hindu"] = "• prices",
        ["• sisestatud teksti"] = "• typed text",
        ["Saatmine"] = "Sending",
        ["Andmed saadetakse serverisse iga minuti järel ja programmi sulgemisel. Kui server pole kättesaadav, jäävad need selle arvuti faili (kuni 5000 sündmust) ja saadetakse hiljem."] =
            "The data is sent to the server every minute and when the program closes. When the server is not available, it stays in a file on this computer (up to 5000 events) and is sent later.",
        ["Saada kohe"] = "Send now",
        ["Saadab ootel kasutusandmed ja saatmata ettepanekud kohe serverisse."] = "Sends the waiting usage data and unsent suggestions to the server now.",
        ["Kustuta ootel andmed"] = "Delete waiting data",
        ["Kustutab selles arvutis ootel olevad (veel saatmata) kasutusandmed."] = "Deletes the usage data waiting on this computer (not sent yet).",
        ["Vaata ootel andmeid"] = "View waiting data",
        ["Näitab täpselt, mis serverisse saadetakse (JSON)."] = "Shows exactly what is sent to the server (JSON).",
        ["Kui soovid programmis muudatust või leidsid vea, kirjuta see ettepanekuna – kõik kasutajad näevad ettepanekuid ja saavad nende poolt hääletada (ka menüüst Abi)."] =
            "If you want a change in the program or found a bug, write it as a suggestion – all users see the suggestions and can vote for them (also from the Help menu).",
    };

    private static Dictionary<string, string>? _staticLabelKeys;

    /// <summary>
    /// Kasutusandmete nupu-/menüünimi sildist: tagastab eestikeelse võtme, kui <paramref name="text"/> on programmi staatiline tekst (tõlkesõnastiku
    /// võti või selle ingliskeelne vaste), muidu null. Ainult täpne vaste – eesliidete tõlkeid ei kasutata, sest nende lõpp on muutuv (andmed).
    /// </summary>
    internal static string? StaticLabelKey(string text)
    {
        if (string.IsNullOrEmpty(text)) return null;
        if (English.ContainsKey(text) || Extra2716.ContainsKey(text)) return text;
        _staticLabelKeys ??= English.Concat(Extra2716)
            .GroupBy(kv => kv.Value, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First().Key, StringComparer.Ordinal);
        return _staticLabelKeys.TryGetValue(text, out var key) ? key : null;
    }
}
