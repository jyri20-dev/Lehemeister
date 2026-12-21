using System.Globalization;
using FinestSteelCalculator.Core.Services;

namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>Jüri 02.11 (nestingu töövoog): miks pooleli arvutus lõpetati – kasutaja Stopp/Esc või automaatne uus arvutus sisendi muudatuse
/// järel. Teenus annab mõlemal juhul <see cref="NestEndReason.UserStop"/> (sama peatamise märk); leht eristab need siin.</summary>
public enum NestRunCause
{
    /// <summary>Keegi ei peatanud (lõppes ise: valmis, ajalimiit, mootori viga).</summary>
    None,
    /// <summary>Kasutaja vajutas „Katkesta” / „Kasuta parimat” või Esc.</summary>
    UserStop,
    /// <summary>Sisend muutus arvutuse ajal: automaatne nesting peatas vana arvutuse ja alustab uuesti (mitte kasutaja Stopp).</summary>
    InputChanged,
}

/// <summary>Nestingu lehe klahv (Page_PreviewKeyDown).</summary>
public enum NestShortcut
{
    None,
    /// <summary>F5: arvuta uuesti (esimese nestingu režiim seadetest – vaikimisi kiire).</summary>
    Recalculate,
    /// <summary>Ctrl+F5 või Shift+F5: „Täpsem nesting”.</summary>
    Precise,
    /// <summary>Esc arvutuse ajal (mitte tekstiväljal ega avatud menüüs): peata.</summary>
    Stop,
}

/// <summary>Miks ekraanil olev nesting ei vasta praegusele sisendile (lõuendi märk „Nesting ei ole ajakohane – …”).</summary>
public enum NestStaleKind
{
    /// <summary>Andmed muutusid pärast viimast arvutust.</summary>
    Changed,
    /// <summary>Viimane arvutus ei andnud paigutust (ajalimiit, mootor).</summary>
    NoLayout,
    /// <summary>Viimane arvutus katkestati (Stopp/Esc).</summary>
    Stopped,
    /// <summary>Viimane arvutus ebaõnnestus (viga või puuduv sisend, vt olekurida).</summary>
    Error,
    /// <summary>Automaatne nesting on ajutiselt väljas (nt partiide loomine).</summary>
    AutoOff,
}

/// <summary>
/// Jüri 02.11 (nestingu töövoog, logi 02.11 read 655–813: kasutaja sai ebaõnnestunud arvutuse järel uuesti arvutada ainult kogust muutes ja
/// vajutas Stopp vaid selleks, et lehe mõõtu muuta). Nestingu lehe olekutekstid ja otsused puhaste funktsioonidena (ilma WPF-ita testitavad,
/// tests/Workspace): peatamise põhjus (kasutaja Stopp vs automaatne uus arvutus), peatamisnupu tekst, ootekaardi alapealkiri ja edenemisriba
/// osa ajaeelarvest, lõuendi märgi tekst ning kiirklahvid F5 / Ctrl+F5 / Shift+F5 / Esc.
/// </summary>
public static class NestRunStatus
{
    /// <summary>Kiire nestingu kõva lõpp sekundites (sama mis teenuse <c>QuickCapSeconds</c>) – ootekaardi edenemisriba eelarve.</summary>
    public const double QuickBudgetSeconds = 10;

    private static bool English(string? lang) => string.Equals(lang, "en", StringComparison.OrdinalIgnoreCase);

    /// <summary>Kes peatas: kasutaja Stopp on tähtsam kui samal ajal tulnud sisendi muudatus.</summary>
    public static NestRunCause CauseOf(bool stopPressed, bool inputChanged)
        => stopPressed ? NestRunCause.UserStop : inputChanged ? NestRunCause.InputChanged : NestRunCause.None;

    /// <summary>Kas arvutus lõppes ainult seetõttu, et sisend muutus ja automaatne nesting alustab uuesti: peatatud (või teenuse põhjus
    /// <see cref="NestEndReason.UserStop"/>) ja põhjus on <see cref="NestRunCause.InputChanged"/>. Mootori vead (mälupiir, väljumine) jäävad
    /// päris vigadeks ka siis, kui sisend vahepeal muutus.</summary>
    public static bool IsInputRestart(NestEndReason serviceReason, bool stopped, NestRunCause cause)
        => cause == NestRunCause.InputChanged
           && (serviceReason == NestEndReason.UserStop || stopped && serviceReason is NestEndReason.None or NestEndReason.TimeLimit);

    /// <summary>Põhjus logiridadele („End reason: …”, „No layout | reason=…”): automaatne uus arvutus on „InputChanged”, mitte „UserStop”.</summary>
    public static string ReasonLogText(NestEndReason reason, bool inputRestart)
        => inputRestart ? "InputChanged" : reason.ToString();

    /// <summary>Lisa logiridadele: „ (Stop pressed)” / „ (restart (input changed))” / tühi.</summary>
    public static string CauseLogNote(NestRunCause cause) => cause switch
    {
        NestRunCause.UserStop => " (Stop pressed)",
        NestRunCause.InputChanged => " (restart (input changed))",
        _ => string.Empty,
    };

    /// <summary>Olekurida, kui pooleli arvutus peatati sisendi muudatuse pärast (Info, parem paan ei vaheta vahekaarti).</summary>
    public static string RestartStatusText(string? lang)
        => English(lang) ? "Changed – recalculating…" : "Muudatus – arvutan uuesti…";

    /// <summary>Peatamisnupp: enne esimest paigutust „Katkesta”, pärast seda „Kasuta parimat (87/143 tk)” (elav loendur).</summary>
    public static string StopButtonText(bool hasLayout, int placed, int required, string? lang)
    {
        bool en = English(lang);
        if (!hasLayout) return en ? "Cancel" : "Katkesta";
        string count = string.Create(CultureInfo.InvariantCulture, $"{Math.Max(0, placed)}/{Math.Max(0, required)}");
        return en ? $"Use best ({count} pcs)" : $"Kasuta parimat ({count} tk)";
    }

    /// <summary>Peatamisnupu vihje (kiirklahv Esc).</summary>
    public static string StopButtonToolTip(bool hasLayout, string? lang)
    {
        bool en = English(lang);
        return hasLayout
            ? en ? "Ends the calculation and keeps the best verified layout found so far (Esc)."
                 : "Lõpetab arvutuse ja jätab alles seni parima kontrollitud paigutuse (Esc)."
            : en ? "Cancels the calculation (Esc). The layout on screen stays as it is."
                 : "Katkestab arvutuse (Esc). Ekraanil olev paigutus jääb alles.";
    }

    /// <summary>Ootekaardi alapealkiri: teenuse tegelik etapp (<see cref="NestProgress.Stage"/>, nt „otsin esimest paigutust… 12 s”,
    /// „paranemist pole 5 s…”) suure algustähega; enne esimest teadet neutraalne tekst.</summary>
    public static string BusySubtitle(string? stage, string? lang)
    {
        string text = (stage ?? string.Empty).Trim();
        if (text.Length == 0) return English(lang) ? "Searching for a layout…" : "Otsin paigutust…";
        return char.ToUpper(text[0], CultureInfo.InvariantCulture) + text[1..];
    }

    /// <summary>Ajaeelarve sekundites, kui see on teada: kiire nesting <see cref="QuickBudgetSeconds"/>, kasutaja valitud „Arvutusaeg”;
    /// automaatse aja korral null (lõpp sõltub paranemisest – edenemisriba jääb määramata).</summary>
    public static double? BudgetSeconds(bool quick, bool useFullTime, double timeLimitSeconds)
        => quick ? QuickBudgetSeconds : useFullTime && timeLimitSeconds > 0 ? timeLimitSeconds : null;

    /// <summary>Edenemisriba osa 0…1 ajaeelarvest; null = määramata riba (eelarve teadmata või ületatud – teenus ootab veel esimest paigutust).</summary>
    public static double? ProgressFraction(TimeSpan elapsed, double? budgetSeconds)
    {
        if (budgetSeconds is not { } budget || budget <= 0 || elapsed.TotalSeconds > budget) return null;
        return Math.Clamp(elapsed.TotalSeconds / budget, 0, 1);
    }

    /// <summary>Lõuendi märgi tekst, kui nesting ei ole ajakohane (märgil on nupud „Arvuta uuesti” ja „Täpsem nesting”).</summary>
    public static string StaleBadgeText(NestStaleKind kind, string? lang)
    {
        bool en = English(lang);
        string reason = kind switch
        {
            NestStaleKind.NoLayout => en ? "the last calculation gave no layout" : "viimane arvutus ei andnud paigutust",
            NestStaleKind.Stopped => en ? "the calculation was cancelled" : "arvutus katkestati",
            NestStaleKind.Error => en ? "the calculation failed (see the status line)" : "arvutus ebaõnnestus (vaata olekurida)",
            NestStaleKind.AutoOff => en ? "automatic calculation is off" : "automaatne arvutus on väljas",
            _ => en ? "the data has changed" : "andmed muutusid",
        };
        return (en ? "Nesting is not up to date – " : "Nesting ei ole ajakohane – ") + reason + ".";
    }

    /// <summary>Kiirklahv: F5 = arvuta uuesti, Ctrl+F5 / Shift+F5 = „Täpsem nesting” (F5 püütakse alati kinni – muidu värskendaks Frame
    /// lehte), Esc = peata ainult arvutuse ajal ja mitte tekstiväljal ega avatud menüüs/rippmenüüs (seal jääb Esc-i tavaline töö).</summary>
    public static NestShortcut ShortcutFor(bool f5, bool escape, bool ctrl, bool shift, bool alt, bool busy, bool typingText, bool menuOpen)
    {
        if (alt) return NestShortcut.None;
        if (f5) return ctrl || shift ? NestShortcut.Precise : NestShortcut.Recalculate;
        if (escape && !ctrl && !shift && busy && !typingText && !menuOpen) return NestShortcut.Stop;
        return NestShortcut.None;
    }
}
