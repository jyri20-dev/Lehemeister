using System.Globalization;
using System.IO;
using FinestSteelCalculator.Core.Services;

namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>
/// 2.7.17 integraator (I1, I2): nestingu jooksu logiplokk ja aus olekutekst. Puhtad funktsioonid (ilma aknata testitavad), mida
/// <c>NestPage.BtnBuildNest_Click</c> kasutab:
/// <list type="bullet">
/// <item>„RUN START #n …” rida (app.log, ENNE arvutust) ja teenuse diagnostika read „#n +12,3s …” (jooksu oma aeg);</item>
/// <item>tühja või poolikut tulemust selgitav tekst põhjuse järgi (ajalimiit / mälupiir / mootori väljumiskood / loetamatu tulemus /
///   kasutaja Stopp), eesti ja inglise keeles – „peatati” ainult siis, kui kasutaja vajutas Stopp;</item>
/// <item>ebaõnnestunud jooksu tõendikaust <c>Logs\nest_failed_&lt;aeg&gt;</c> ja vanade kaustade koristus (<c>perf_failed_runs_keep</c>).</item>
/// </list>
/// </summary>
public static class NestRunReport
{
    /// <summary>Tõendikausta nime algus logide kaustas.</summary>
    public const string FailedRunPrefix = "nest_failed_";

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private static bool English(string? lang) => string.Equals(lang, "en", StringComparison.OrdinalIgnoreCase);

    /// <summary>Põhjus, mille leht kasutajale ütleb: teenuse põhjus (<see cref="NestOutcome.EndReason"/>); kui teenus põhjust ei
    /// andnud (vana heuristika, kõik paigutatud), siis peatatud otsing on „Stopp” ainult siis, kui kasutaja vajutas Stopp, muidu
    /// ajalimiit.</summary>
    public static NestEndReason ReasonOf(NestEndReason serviceReason, bool stopped, bool stopPressed)
    {
        if (serviceReason != NestEndReason.None) return serviceReason;
        if (!stopped) return NestEndReason.None;
        return stopPressed ? NestEndReason.UserStop : NestEndReason.TimeLimit;
    }

    /// <summary>Kas üksikute detailide põhjus <see cref="NestSkipReason.EngineError"/> on juba jooksu põhjuses (mälupiir, mootori
    /// väljumine, loetamatu tulemus) – siis ei korrata seda paigutamata detailide loetelus.</summary>
    public static bool CoversEngineErrors(NestEndReason reason)
        => reason is NestEndReason.MemoryLimit or NestEndReason.EngineExit or NestEndReason.CertificateUnreadable;

    /// <summary>Väljumiskood otsitavalt ja kultuurist sõltumata: väikesed koodid nagu on („7”), krahhikoodid ka
    /// kuueteistkümnendsüsteemis („-1073741571 = 0xC00000FD”).</summary>
    public static string ExitCodeText(int code)
        => code is < 0 or > 255
            ? string.Create(Inv, $"{code} = 0x{unchecked((uint)code):X8}")
            : code.ToString(Inv);

    /// <summary>Olekurea tekst, kui nesting ei andnud ühtegi paigutust. <paramref name="serviceText"/> = teenuse eestikeelne lause
    /// (<see cref="NestOutcome.EndReasonText"/>; tühi vana heuristika korral), <paramref name="memoryAdvice"/> = mälupiiri selgitus
    /// (<c>PerformanceSettings.MemoryLimitAdvice</c>) – lisatakse ainult mälupiiri korral.</summary>
    /// <param name="noLayout">Jüri 02.11: jooksu aeg ja režiim ajalimiidi teksti jaoks (<see cref="TimeLimitNoLayoutText"/>); null = vana tekst.</param>
    public static string EmptyResultText(NestEndReason reason, string? serviceText, int? exitCode, string? errorTail, int sheetSizes,
        string? memoryAdvice, string? lang, NoLayoutContext? noLayout = null)
    {
        bool en = English(lang);
        string service = Sentence(serviceText);
        string advice = string.IsNullOrWhiteSpace(memoryAdvice) ? string.Empty : " " + memoryAdvice.Trim();
        switch (reason)
        {
            case NestEndReason.TimeLimit when noLayout != null:
                return TimeLimitNoLayoutText(noLayout, sheetSizes, lang);
            case NestEndReason.TimeLimit:
                return en
                    ? "The time limit ran out before the first layout – choose a longer time" + (sheetSizes > 1 ? " or fewer sheet sizes." : ".")
                    : "Ajalimiit sai täis enne esimest paigutust – vali pikem aeg" + (sheetSizes > 1 ? " või vähem lehesuurusi." : ".");
            case NestEndReason.UserStop:
                return en ? "Nesting was stopped (Stop) before the first layout." : "Arvutus peatati (Stopp) enne esimest paigutust.";
            case NestEndReason.MemoryLimit:
                // An exit code means that the engine ended by itself ("bad allocation": it ran out of memory), not that the app stopped
                // it at the limit; the raw engine text is in the log, not here.
                return (en
                    ? exitCode != null
                        ? "The nesting engine ran out of memory before a layout was ready."
                        : "The nesting engine was stopped by the memory limit before a layout was ready."
                    : service.Length > 0 ? service : "Nesting-mootor peatati mälupiirangu tõttu enne esimest paigutust.") + advice;
            case NestEndReason.EngineExit:
            {
                string code = exitCode is { } c ? ExitCodeText(c) : "?";
                string first = FirstLine(errorTail);
                if (en)
                    return (exitCode == 0
                            ? "The nesting engine finished without a layout (exit code 0)."
                            : $"The nesting engine ended with an error (exit code {code})" + (first.Length > 0 ? ": " + first : string.Empty) + ".")
                        + " Details are in the log (Logs).";
                return (service.Length > 0 ? service : $"Nesting-mootor lõpetas veaga (kood {code}).") + " Üksikasjad on logis (Logid).";
            }
            case NestEndReason.CertificateUnreadable:
                return en
                    ? "The nesting engine's result could not be read. Details are in the log (Logs)."
                    : (service.Length > 0 ? service : "Nesting-mootori tulemust ei saanud lugeda.") + " Üksikasjad on logis (Logid).";
            default:
                return en ? "Nesting gave no layout." : "Nesting ei andnud paigutust.";
        }
    }

    /// <summary>Jüri 02.11: tühja tulemuse kontekst – kui kaua mootor otsis, kas see oli kiire nesting ja kas aeg oli juba suurim võimalik
    /// (automaatne või 5 min), et tekst ei soovitaks „vali pikem aeg”, kui pikemat valida ei saa.</summary>
    public sealed record NoLayoutContext(double Seconds, bool Quick, bool TimeAtMax);

    /// <summary>Jüri 02.11: tegutsemist juhatav tekst, kui ajalimiit sai täis enne esimest paigutust: „Mootor ei leidnud paigutust ajaga X s.”
    /// ja mida teha – kiire nestingu järel „Täpsem nesting” (Ctrl+F5), valitud lühema aja järel pikem aeg, suurima aja järel ainult kontuuri
    /// kontroll (ja mitme lehesuuruse korral vähem lehesuurusi).</summary>
    public static string TimeLimitNoLayoutText(NoLayoutContext context, int sheetSizes, string? lang)
    {
        bool en = English(lang);
        string seconds = Math.Max(0, Math.Round(context.Seconds)).ToString("0", Inv);
        string lead = en ? $"The engine found no layout in {seconds} s." : $"Mootor ei leidnud paigutust ajaga {seconds} s.";
        string fewer = sheetSizes > 1 ? en ? ", fewer sheet sizes" : ", vähem lehesuurusi" : string.Empty;
        string action = context.Quick
            ? en ? $" Try “Precise nesting” (Ctrl+F5){fewer} or check the part outline." : $" Proovi „Täpsem nesting” (Ctrl+F5){fewer} või kontrolli detaili kontuuri."
            : !context.TimeAtMax
                ? en ? $" Choose a longer calculation time (Rules → Advanced){fewer} or check the part outline."
                     : $" Vali pikem arvutusaeg (Reeglid → Täpsem){fewer} või kontrolli detaili kontuuri."
                : en ? $" Check the part outline{(sheetSizes > 1 ? " or use fewer sheet sizes" : string.Empty)}."
                     : $" Kontrolli detaili kontuuri{(sheetSizes > 1 ? " või kasuta vähem lehesuurusi" : string.Empty)}.";
        return lead + action;
    }

    /// <summary>Peatatud või ajapiiriga otsingu tulemuse algus (järgneb „: N lehte, M/K detaili …”).</summary>
    public static string StoppedLead(NestEndReason reason, string? lang)
    {
        bool en = English(lang);
        return reason switch
        {
            NestEndReason.UserStop => en ? "Stopped – best verified result" : "Peatatud – näitan parimat kontrollitud varianti",
            NestEndReason.MemoryLimit => en ? "Memory limit reached – best verified result" : "Mälupiir – näitan parimat kontrollitud varianti",
            NestEndReason.EngineExit or NestEndReason.CertificateUnreadable =>
                en ? "The nesting engine failed – best verified result" : "Nesting-mootor lõpetas veaga – näitan parimat kontrollitud varianti",
            _ => en ? "Time limit reached – best verified result" : "Aeg täis – näitan parimat kontrollitud varianti",
        };
    }

    /// <summary>Lühike aus märge valmis olekureale, kui terviklik paigutus on ainult seetõttu olemas, et põhiotsing ebaõnnestus
    /// (<paramref name="rescuedFrom"/> = <see cref="NestOutcome.RescuedFrom"/>) ja teenus kasutas selle asemel varupaigutust (komplekti kordamine või üks detailitüüp lehel;
    /// Jüri 02.11: <see cref="NestEndReason.TimeLimit"/> – mootor ei andnud aja jooksul ühtki paigutust ja detailid on lihtsalt ridades):
    /// paigutus on kehtiv, kuid võib kasutada rohkem lehti kui täisotsing. Tühi, kui midagi ei päästetud.</summary>
    public static string RescueNote(NestEndReason rescuedFrom, string? lang)
    {
        bool en = English(lang);
        return rescuedFrom switch
        {
            NestEndReason.MemoryLimit => en
                ? "ran out of memory – a simpler fallback layout was used, the result may be worse"
                : "mälu sai otsa – kasutati lihtsamat varupaigutust, tulemus võib olla halvem",
            NestEndReason.EngineExit => en
                ? "the nesting engine failed – a simpler fallback layout was used, the result may be worse"
                : "nesting-mootor lõpetas veaga – kasutati lihtsamat varupaigutust, tulemus võib olla halvem",
            NestEndReason.CertificateUnreadable => en
                ? "the engine's result could not be read – a simpler fallback layout was used, the result may be worse"
                : "mootori tulemust ei saanud lugeda – kasutati lihtsamat varupaigutust, tulemus võib olla halvem",
            // Jüri 02.11: mootor ei andnud aja jooksul ühtki paigutust – detailid on lihtsalt ridades (ümbritsevad ristkülikud).
            NestEndReason.TimeLimit => en
                ? "the engine found no layout in time – the parts were laid out simply in rows, this may use more material"
                : "mootor ei leidnud aja jooksul paigutust – detailid on lihtsalt ridades, see võib kasutada rohkem materjali",
            _ => string.Empty,
        };
    }

    /// <summary>Sama märge „RUN END” reale ja nestingu logisse (inglise keeles, otsitav märksõna „rescued after &lt;põhjus&gt;”).</summary>
    public static string RescueLogText(NestEndReason rescuedFrom)
        => rescuedFrom switch
        {
            NestEndReason.None or NestEndReason.UserStop => string.Empty,
            NestEndReason.TimeLimit => "rescued after TimeLimit (no layout from the engine, bounding boxes in rows, result may use more material)",
            _ => $"rescued after {rescuedFrom} (one set repeated, result may be worse)",
        };

    /// <summary>Lisab olekureale märke: eraldajaks „ · ”, kui rida ei lõppe lauselõpumärgiga, muidu tühik (nt pärast „…, vt logi.”).</summary>
    public static string AppendNote(string text, string note)
    {
        if (string.IsNullOrWhiteSpace(note)) return text;
        string trimmed = text.TrimEnd();
        return trimmed.Length == 0 ? note.Trim() : trimmed + (trimmed[^1] is '.' or '!' or '?' ? " " : " · ") + note.Trim();
    }

    /// <summary>Lehe mõõt logiridadele: „3000×1500 mm” (laius × kõrgus, ühik, kultuurist sõltumatu) – ka lisalehel, mille nimi on
    /// vaid silt („Leht 4”).</summary>
    public static string SheetSizeText(double width, double height)
        => string.Create(Inv, $"{width:0.###}×{height:0.###} mm");

    /// <summary>„RUN START” rea sisu: mida nestiti ja millise piiridega (app.log-i rida kirjutatakse enne arvutust).</summary>
    public static string RunStartDetails(int partTypes, int copies, IEnumerable<string> sheetNames, double gap, double margin, int rotationStepDeg,
        bool holes, bool useFullTime, double timeLimitSeconds, string engine, string limitsLine, int heartbeatSeconds, string? failedRunDir, string? mode = null)
        => string.Create(Inv,
            $"Start: parts={partTypes} copies={copies} sheets=[{string.Join(", ", sheetNames)}] gap={gap:0.###} margin={margin:0.##} rotate={rotationStepDeg} ")
           // Jüri 02.11: mode=quick (kiire nesting, ~10 s) või mode=full (täis otsing, ka „Täpsem nesting”).
           + string.Create(Inv, $"holes={holes} {(mode == null ? string.Empty : $"mode={mode} ")}time={(useFullTime ? $"{timeLimitSeconds:0} s" : "auto")} engine={engine} | {limitsLine} | ")
           + string.Create(Inv, $"heartbeat={(heartbeatSeconds > 0 ? $"{heartbeatSeconds} s" : "off")} failed_run_dir={(failedRunDir == null ? "off" : Path.GetFileName(failedRunDir))}");

    /// <summary>Üks teenuse diagnostika rida jooksu plokis: jooksu number ja aeg jooksu algusest, nt „#3 +12.4s solver run 1 heartbeat …”.</summary>
    public static string DiagnosticsLine(int run, TimeSpan sinceStart, string line)
        => string.Create(Inv, $"#{run} +{sinceStart.TotalSeconds:0.0}s ") + OneLine(line, 4000);

    /// <summary>Ebaõnnestunud jooksu tõendikaust <c>&lt;logid&gt;\nest_failed_yyyyMMdd_HHmmss</c> (sama sekundi teine jooks saab
    /// lõppu „_2”); null, kui kaustu ei hoita (<paramref name="keep"/> 0). Kausta loob teenus ainult siis, kui jooks ebaõnnestub.</summary>
    public static string? FailedRunDirFor(string logDirectory, int keep, DateTime now)
    {
        if (keep <= 0 || string.IsNullOrWhiteSpace(logDirectory)) return null;
        string name = FailedRunPrefix + now.ToString("yyyyMMdd_HHmmss", Inv);
        string path = Path.Combine(logDirectory, name);
        for (int i = 2; i < 100 && Directory.Exists(path); i++)
            path = Path.Combine(logDirectory, string.Create(Inv, $"{name}_{i}"));
        return path;
    }

    /// <summary>Jätab logide kausta alles <paramref name="keep"/> uusimat tõendikausta (nime järgi – nimes on aeg) ja kustutab
    /// ülejäänud. <paramref name="keep"/> 0 (või vähem) tähendab „uusi ei salvestata” (<see cref="FailedRunDirFor"/>), mitte „kustuta
    /// kõik”: siis ei kustutata midagi – varasemate ebaõnnestumiste tõendid jäävad. Tagastab kustutatud kaustade nimed; ei viska kunagi.</summary>
    public static IReadOnlyList<string> PruneFailedRuns(string logDirectory, int keep)
    {
        var removed = new List<string>();
        if (keep <= 0) return removed;
        try
        {
            if (string.IsNullOrWhiteSpace(logDirectory) || !Directory.Exists(logDirectory)) return removed;
            var folders = Directory.GetDirectories(logDirectory, FailedRunPrefix + "*")
                .OrderByDescending(Path.GetFileName, StringComparer.Ordinal).ToList();
            foreach (string folder in folders.Skip(keep))
            {
                try
                {
                    Directory.Delete(folder, recursive: true);
                    removed.Add(Path.GetFileName(folder));
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return removed;
    }

    /// <summary>Lause lõpus on punkt (teenuse tekst lõpeb stderr-i reaga ilma punktita); tühi jääb tühjaks.</summary>
    private static string Sentence(string? text)
    {
        string t = (text ?? string.Empty).Trim();
        return t.Length == 0 || t[^1] is '.' or '!' or '?' or '…' ? t : t + ".";
    }

    /// <summary>Teksti esimene mittetühi rida, kuni 240 märki.</summary>
    public static string FirstLine(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        string first = text.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? string.Empty;
        return first.Length <= 240 ? first : first[..240] + "…";
    }

    /// <summary>Üherealine tekst (reavahetused tühikuteks), kuni <paramref name="max"/> märki.</summary>
    public static string OneLine(string? text, int max)
    {
        string flat = (text ?? string.Empty).Replace('\r', ' ').Replace('\n', ' ').Trim();
        return flat.Length <= max ? flat : flat[..max] + "…";
    }
}
