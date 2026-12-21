using System.Text.RegularExpressions;

namespace FinestSteelCalculator.Infrastructure.Feedback;

/// <summary>
/// Kasutusandmete privaatsusreeglid (puhtad funktsioonid, testitavad ilma WPF-ita – tests/Shared.Projects):
/// <list type="bullet">
/// <item>nupu/menüü nimi = x:Name; kui seda pole, siis ainult staatiline silt, mis on tõlkesõnastikus (kasutaja sisestatud või
/// andmetest tulev tekst – klient, detail, failinimi – sõnastikus ei ole); tekstiväli ei anna kunagi nime;</item>
/// <item>viga = erindi tüüp + programmi antud koht (nt „nesting”); erindi teadet ei saadeta (<see cref="ErrorParts"/>);</item>
/// <item>ajamõõdu detail (programmi enda tekst, nt „done, 12 tk”) puhastatakse igaks juhuks: teed, failinimed, jutumärkides tekst, e-post ja aadressid.</item>
/// </list>
/// </summary>
public static class UsagePrivacy
{
    public const int NameMax = 120, PageMax = 60, DetailMax = 200, ErrorDetailMax = 120;

    private static readonly Regex Identifier = new(@"^[A-Za-z_][A-Za-z0-9_]{0,119}$", RegexOptions.CultureInvariant);

    // Järjekord on oluline: kõigepealt tervikteed (ketas, UNC, URL), siis jutumärkides tekst, siis üksikud failinimed.
    private static readonly Regex Url = new(@"\b[a-z][a-z0-9+.\-]*://\S+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex DrivePath = new(@"\b[A-Za-z]:[\\/][^\r\n""'<>|*?]*", RegexOptions.CultureInvariant);
    // Tee võib sisaldada tühikuid („\\nas\Klient OÜ\x.dxf”): tee eemaldatakse kuni rea lõpu või jutumärgini (ka teate saba – ohutum).
    private static readonly Regex UncPath = new(@"\\\\[^\r\n""'<>|*?]*", RegexOptions.CultureInvariant);
    private static readonly Regex UnixPath = new(@"(?<![\w.])/(?:[^\s/""'<>|]+/)+[^\r\n""'<>|*?]*", RegexOptions.CultureInvariant);
    private static readonly Regex SlashToken = new(@"\S*[\\/]\S*", RegexOptions.CultureInvariant);
    private static readonly Regex Quoted = new(@"[""'„“”‘’«»][^""'„“”‘’«»\r\n]{1,200}[""'„“”‘’«»]", RegexOptions.CultureInvariant);
    private static readonly Regex Email = new(@"\b[\w.+\-]+@[\w\-]+(?:\.[\w\-]+)+\b", RegexOptions.CultureInvariant);
    private static readonly Regex FileName = new(@"[^\s\\/:""'<>|*?]+\.(?:dxf|dwg|step|stp|igs|iges|pdf|xlsx|xlsm|xls|csv|json|xml|box|lst|rpt|par|txt|sqlite|db|fsc|fscp|fscj|zip|svg|png|jpg|jpeg|nc|mpf|lsp|log)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Whitespace = new(@"\s+", RegexOptions.CultureInvariant);

    /// <summary>Tekst kärbituna (tühikud ääres eemaldatud); null jääb nulliks.</summary>
    public static string? Clip(string? text, int max)
    {
        if (text == null) return null;
        text = text.Trim();
        return text.Length > max ? text[..max] : text;
    }

    /// <summary>Teate tekst ilma teede, failinimede, jutumärkides teksti, e-posti ja aadressideta; ühel real, kuni <paramref name="max"/> märki.</summary>
    public static string StripDetail(string? message, int max = ErrorDetailMax)
    {
        if (string.IsNullOrWhiteSpace(message)) return "";
        string text = message;
        text = Url.Replace(text, "<aadress>");
        text = UncPath.Replace(text, "<tee>");
        text = DrivePath.Replace(text, "<tee>");
        text = UnixPath.Replace(text, "<tee>");
        text = Email.Replace(text, "<e-post>");
        text = Quoted.Replace(text, "\"…\"");
        text = FileName.Replace(text, "<fail>");
        text = SlashToken.Replace(text, "<tee>");   // allesjäänud teeosad („kaust\fail”, „a/b”)
        text = Whitespace.Replace(text, " ").Trim();
        return text.Length > max ? text[..max] : text;
    }

    private static readonly Regex Context = new(@"^[a-z][a-z0-9_]{0,29}$", RegexOptions.CultureInvariant);

    /// <summary>
    /// Vea sündmuse nimi (erindi tüüp, ilma nimeruumita) ja detail = programmi antud koht (nt „nesting”, „dispatcher”, „import”).
    /// Erindi teadet EI saadeta: ka meie enda erindite teated sisaldavad sageli faili-, kliendi- või detailinimesid (DXF-i viga, serveri vastus,
    /// SQL-i tekst), mida ükski muster usaldusväärselt ei puhasta. Vigane koht (mitte väiketähtedega lühike võti) jäetakse tühjaks.
    /// </summary>
    public static (string Name, string Detail) ErrorParts(Exception exception, string? context)
    {
        var inner = exception is AggregateException { InnerExceptions.Count: 1 } aggregate ? aggregate.InnerExceptions[0] : exception;
        string where = context != null && Context.IsMatch(context) ? context : "";
        return (Clip(inner.GetType().Name, NameMax) ?? "Exception", where);
    }

    /// <summary>
    /// Nupu või menüü nimi kasutusandmetes; null = sündmust ei salvestata.
    /// </summary>
    /// <param name="elementName">x:Name (kehtiv identifikaator) – eelistatud.</param>
    /// <param name="label">Nupu sisu / menüü päis, kui see on tekst.</param>
    /// <param name="isTextInput">Tekstiväli, parooliväli või muudetav valik: nime ei anta kunagi (sisu on kasutaja tekst).</param>
    /// <param name="staticLabelKey">Tõlkesõnastiku kontroll: tagastab sildi eestikeelse võtme, kui silt on programmi staatiline tekst
    /// (eesti või inglise kujul), muidu null. Puudumisel siltidest nime ei tehta.</param>
    public static string? ControlName(string? elementName, string? label, bool isTextInput, Func<string, string?>? staticLabelKey)
    {
        if (isTextInput) return null;
        if (!string.IsNullOrEmpty(elementName) && Identifier.IsMatch(elementName)) return elementName;
        if (staticLabelKey == null || string.IsNullOrWhiteSpace(label)) return null;
        string text = label.Trim();
        if (text.Length > NameMax) return null;
        string? key = staticLabelKey(text);
        if (key == null && text.Contains('_')) key = staticLabelKey(text.Replace("_", ""));   // menüü kiirklahvi märk („_Abi”)
        if (string.IsNullOrWhiteSpace(key) || LooksSensitive(key)) return null;
        return Clip(key.Replace("_", ""), NameMax);
    }

    /// <summary>Toimingu tulemuse liik logirea algusest („done – 3 sheets …” → „done”, „error – Type: teade” → „error”): ainult tekst enne
    /// esimest „ –”, „:”, „;” või „,”, kuni 30 märki. Ülejäänu (teated, nimed) kasutusandmetesse ei lähe.</summary>
    public static string OutcomeKind(string? runEnd)
    {
        if (string.IsNullOrWhiteSpace(runEnd)) return "";
        string text = runEnd;
        foreach (var separator in new[] { " –", " -", ":", ";", ",", "(" })
        {
            int index = text.IndexOf(separator, StringComparison.Ordinal);
            if (index >= 0) text = text[..index];
        }
        text = text.Trim();
        return text.Length > 30 ? text[..30] : text;
    }

    /// <summary>Tekst näeb välja nagu tee, failinimi või e-post (lisakaitse ka sõnastikust leitud sildile).</summary>
    public static bool LooksSensitive(string text)
        => text.Contains('\\') || text.Contains('@') || FileName.IsMatch(text) || DrivePath.IsMatch(text) || UnixPath.IsMatch(text);
}
