using System.Globalization;
using System.Text.RegularExpressions;

namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>Texts of the STEP import. The Estonian templates are constants (placeholders {0}, {1} ...); the English translation of every
/// one is in <c>UiLanguage.Step2727.cs</c> (the same register as the other texts: <see cref="UiLanguage.Translate"/>), and Ui.Smoke
/// checks that none is missing. A text is formatted after it has been translated: <c>Fmt(StepTexts.StatusBent, language)</c>.</summary>
public static class StepTexts
{
    // ── Dialog „STEP-i detailid” ──
    public const string DialogTitle = "STEP-i detailid";
    public const string DialogIntro = "Vali detailid, mis lisatakse kalkulatsiooni. Lamedad lehtdetailid on vaikimisi valitud; painutatud ja mitte-lehtdetailid on ainult infoks, neid kalkulatsiooni ei lisata.";
    public const string DialogMarkingHint = "Märgistusjooni STEP-ist ei tule: STEP annab ainult detaili kontuurid ja augud, DXF-i märgistus- ja abijooned (lõikeaeg, torked) puuduvad. Märgistus lisa vajadusel käsitsi.";
    public const string ColName = "Nimi";
    public const string ColFile = "Fail";
    public const string ColQuantity = "Kogus";
    public const string ColThickness = "Paksus mm";
    public const string ColSize = "Mõõt mm";
    public const string ColHoles = "Augud";
    public const string ColCutLength = "Lõige m";
    public const string ColFlags = "Tunnused";
    public const string ColStatus = "Olek";
    public const string SelectFlat = "Vali kõik lamedad";
    public const string SelectNone = "Tühjenda valik";
    public const string AddToCalculation = "✓  Lisa kalkulatsiooni";
    public const string Cancel = "Katkesta";
    public const string MultiplierLabel = "Koostude arv (korrutab kogused):";
    public const string MergeCheck = "Liida ühesuguse kujuga detailid";
    public const string MergeHint = "Sama kuju ja paksusega detailid ühele reale (nimed jäävad vihjesse). Peegelpildis detaili (vasak / parem) ei liideta kunagi.";
    public const string DialogSummary = "{0} faili, {1} rida; valitud {2} rida, kokku {3} tk";
    public const string QuantityInvalid = "Detaili „{0}” kogus peab olema positiivne täisarv.";
    public const string QuantityInvalidTitle = "Vigane kogus";

    // ── Rea olek ──
    public const string StatusFlat = "Lame detail";
    public const string StatusFlatFlags = "Lame detail – kontrolli: {0}";
    public const string StatusSurface = "2D pind – paksust ei ole, vali paksus (kasutatakse valitud paksust)";
    public const string StatusBent = "Painutatud detail – vajab lahtikäänamist; impordi lahtilõigatud DXF";
    public const string StatusTube = "Toru / profiil – toetus tulemas";
    public const string StatusNotSheet = "Ei ole lehtdetail";
    public const string StatusNotSheetWhy = "Ei ole lehtdetail – {0}";
    public const string StatusSharpBend = "Terav painutus – impordi lahtilõigatud DXF";
    public const string StatusError = "Analüüs ebaõnnestus: {0}";
    public const string StatusFileNotFound = "Faili ei leitud";
    public const string StatusFileFailed = "STEP-faili ei saanud lugeda: {0}";
    public const string StatusFileUnreadable = "STEP-faili ei saanud lugeda: fail on vigane, katkenud või ei ole STEP-fail";
    public const string StatusFileTimedOut = "Analüüs ei lõppenud {0} sekundiga – fail jäeti vahele";
    public const string StatusFileCrashed = "Analüüsi töötaja kukkus sellel failil ({0}) – fail jäeti vahele";
    public const string StatusEmptyFile = "Failis ei leitud ühtegi detaili";
    public const string DetailBent = "{0} painet, sisemine raadius {1} mm, paksus {2} mm, plekipindala ≈ {3} mm² (maht / paksus)";
    public const string DetailNotSheet = "Mõõdud ≈ {0} mm";
    public const string DetailInstances = "{0} tk failis";
    public const string DetailSharpBend = "Püsiv paksus {0} mm ({1} % pinnast on paksuse kaugusel paarides), aga painderaadiust ei ole: terav painutus (volditud serv) või valtsprofiil. Lahtikäänamist ei tehta: impordi lahtilõigatud DXF.";

    // ── Miks detail ei ole lehtdetail (töötaja lameduse kontrolli põhjus) ──
    public const string ReasonOutsideSlab = "{0} % mahust jääb väljapoole plaati (kõrgendik, äärerant või painutus)";
    public const string ReasonFoldedLip = "plaadi serv läheb plaadist üles (äärerant või terav painutus)";
    public const string ReasonRim = "plaadi serv läheb plaadist {0} mm üles (äärerant: madalam kui plaadi paksus {1} mm, ei ole painutus)";
    public const string ReasonBendZone = "plaadi kõrval on painutuse ala";
    public const string ReasonFill = "maht ei ühti plaadiga (täitumus {0} %)";
    public const string ReasonNarrowBar = "kitsas latt (laius alla 1,5 × paksus)";
    public const string ReasonBlock = "kompaktne keha, kolm mõõdet on sama suurusjärku";
    public const string ReasonThin = "õhuke keha, aga kahte paralleelset suurt pinda ei leitud";

    // ── Osalise sügavusega tunnused (lõigatud kontuuris ei ole; hinda ei lisata) ──
    public const string FlagCountersink = "süvistus";
    public const string FlagCounterbore = "astmeline ava (süvend)";
    public const string FlagPocket = "tasku (pime süvend)";
    public const string FlagEngraving = "graveering";
    public const string FlagBevel = "faas";
    public const string FlagConicalRecess = "koonusjas süvend";
    public const string FlagEdgeRound = "serva ümardus";
    public const string FlagStepNotch = "aste / sälk";
    public const string FlagThread = "keere või keeruline pind";
    public const string FlagBoss = "kõrgendik / nupp";
    public const string FlagLargeRecess = "suur süvend (astmeline pind)";
    public const string FlagOther = "muu osaline tunnus";

    // ── Hoiatused ja märkused rea tööriistavihjes (Import-veerg) ──
    public const string NoteSource = "STEP-fail {0}: {1} tk failis.";
    public const string NoteNoMarking = "Märgistusjooni STEP-ist ei tule – märgistus lisa vajadusel käsitsi. STEP-rea lõikeaeg ja torked on seetõttu sama detaili DXF-i omast väiksemad, kui DXF-is on märgistus- või abijooni.";
    public const string NoteFeatures = "Osalise sügavusega tunnused (läbi ei lõigata, hinda ei lisata): {0}. Lisa vajadusel lisatööna.";
    public const string NoteSurface = "STEP-is on ainult 2D pind: paksust ei ole. Kasutatakse kalkulatsiooni valitud paksust; kui paksus on valimata, vali see (rea paksus on siis 0 ja hinda ei arvutata). Kontrolli materjali ja paksust.";
    public const string NoteMirror = "Peegelpilt detailist „{0}” (vasak / parem): kuju hoitakse eraldi, kogust ei liideta.";
    public const string NoteMerged = "Liidetud sama kujuga detailid: {0}.";
    public const string NoteThick = "Paks plaat, t = {0} mm: kontrolli, et see lõigatakse plaadist, mitte ei saagita latist.";
    public const string NoteBarLike = "Latt-laadne ristlõige (laius / paksus = {0}): kontrolli, et see on plaatdetail.";
    public const string NoteOuterLoops = "{0} eraldi välispiiri: kas need on eraldi detailid?";
    public const string NoteLoopGap = "Kontuuris on pilu {0} mm.";
    public const string NoteManyPoints = "Kontuuris on {0} punkti, rohkem kui nesting lubab.";
    public const string NoteWorker = "STEP-analüüs: {0}";
    public const string NoteThinWeb = "Tasku põhja all on õhuke sein ({0} mm): see käsitletakse läbilõigatuna (auk profiilis), nagu laser seda lõikaks. Kontrolli, kas tasku peab jääma lõikamata.";
    public const string NoteSelectedThickness = "STEP-i paksus {0} mm erineb kalkulatsiooni valitud paksusest {1} mm: rea paksus on STEP-i oma ({0} mm), hind, kaal ja lõikeaeg arvutatakse valitud materjali {0} mm kirjega ning paksuse valik rida ei muuda.";
    public const string NoteNoThicknessEntry = "Valitud materjalil {0} mm kirjet ei ole: hinda, kaalu ega lõikeaega ei arvutata (teise paksuse kirjet asendajaks ei kasutata). Lisa materjalide tabelisse {0} mm kirje, vali teine materjal või muuda rea paksust.";

    // ── Kalkulatsiooni leht ──
    public const string ImportTitle = "STEP import";
    public const string PickTitle = "Vali DWG, DXF, BOX või STEP detailifailid";
    public const string PickFilter = "Detailid (*.dwg;*.dxf;*.box;*.step;*.stp)|*.dwg;*.dxf;*.box;*.step;*.stp|DWG (*.dwg)|*.dwg|DXF (*.dxf)|*.dxf|BySoft BOX (*.box)|*.box|STEP (*.step;*.stp)|*.step;*.stp";
    public const string RuntimePythonMissing = "STEP-i import vajab impordimootorit (Python 3.11–3.13). Käivita programmi kaustas Setup-Import.cmd step ja proovi uuesti.";
    public const string RuntimeComponentMissing = "STEP-tugi ei ole paigaldatud. Käivita programmi kaustas Setup-Import.cmd step (laeb alla OpenCascade, umbes 45 MB) ja proovi uuesti.";
    public const string RuntimeFilesMissing = "STEP-töötaja failid (ImportTools\\step) puuduvad programmi kaustast. Paigalda programm uuesti.";
    public const string RuntimeFailed = "STEP-i analüüs ei õnnestunud: {0}";
    public const string RuntimeComponentBroken = "STEP-tugi (OpenCascade) on paigaldatud, kuid ei käivitu: {0}. Uuesti paigaldamine seda ei paranda; Setup-Import.cmd step kontroll (--check) näitab sama põhjust.";
    public const string RuntimePathTooLong = "Windows ei lae OpenCascade'i teeke, sest impordikeskkonna kausta tee on liiga pikk. Paigalda impordikeskkond lühema teega kausta (Setup-Import.cmd step vaikimisi kausta %LOCALAPPDATA%\\Calculaator\\import-runtime).";
    public const string ProgressHeader = "STEP-failide analüüs";
    public const string ProgressReading = "Analüüsin faili {0} / {1}: {2}";
    public const string ProgressCancelling = "Katkestan… (STEP-töötaja peatatakse)";
    public const string ImportCancelled = "STEP-i import katkestati.";
    // The title of the message box already says "STEP import" (ImportTitle): the text does not repeat it.
    public const string SummaryAdded = "Lisatud {0} rida; {1} detaili kogus liideti olemasoleva rea kogusele.";
    public const string SummarySkipped = "Vahele jäetud: {0} painutatud, {1} toru/profiil/muu, {2} faili ei õnnestunud lugeda.";
    public const string SummaryFailedFiles = "Ebaõnnestunud failid:";
    public const string SummaryPending = "Kontrolli kalkulatsiooni tabelis veergu „Import”: osalise sügavusega tunnused ja hoiatused on tööriistavihjes.";

    private static string Translate(string template, string? language) => UiLanguage.Translate(template, language);

    /// <summary>Translates the template into the language and fills the placeholders (culture-invariant numbers).</summary>
    public static string Fmt(string template, string? language, params object?[] args)
        => string.Format(CultureInfo.InvariantCulture, Translate(template, language), args);

    public static string Number(double value, int decimals = 2)
        => value.ToString("0." + new string('#', decimals), CultureInfo.InvariantCulture);

    public static string FlagName(string type, string? language) => Translate(type switch
    {
        "countersink" => FlagCountersink,
        "counterbore" => FlagCounterbore,
        "pocket" => FlagPocket,
        "engraving" => FlagEngraving,
        "bevel_chamfer" => FlagBevel,
        "conical_recess" => FlagConicalRecess,
        "edge_round_fillet" => FlagEdgeRound,
        "step_or_notch" => FlagStepNotch,
        "thread_or_complex_surface" => FlagThread,
        "raised_pad_or_boss" => FlagBoss,
        "large_recess" => FlagLargeRecess,
        _ => FlagOther,
    }, language);

    /// <summary>"süvistus ×2, faas" – the flags of a part with the number of features of each kind.</summary>
    public static string FlagsText(StepPart part, string? language)
    {
        var counts = part.Features.GroupBy(f => f.Type).OrderBy(g => g.Key, StringComparer.Ordinal).ToList();
        var names = counts.Count > 0
            ? counts.Select(g => FlagName(g.Key, language) + (g.Count() > 1 ? " ×" + g.Count().ToString(CultureInfo.InvariantCulture) : ""))
            : part.Flags.Select(f => FlagName(f, language));
        return string.Join(", ", names);
    }

    /// <summary>Worker warnings are English technical notes; the known ones become an Estonian (or English) note, others go through.</summary>
    public static string WorkerWarning(string warning, string? language)
    {
        var thick = Regex.Match(warning, @"^thick plate t=([0-9.]+) mm", RegexOptions.CultureInvariant);
        if (thick.Success) return Fmt(NoteThick, language, Number(double.Parse(thick.Groups[1].Value, CultureInfo.InvariantCulture), 1));
        var bar = Regex.Match(warning, @"^bar-like section: width/thickness = ([0-9.]+)", RegexOptions.CultureInvariant);
        if (bar.Success) return Fmt(NoteBarLike, language, bar.Groups[1].Value);
        var loops = Regex.Match(warning, @"^(\d+) separate outer loops", RegexOptions.CultureInvariant);
        if (loops.Success) return Fmt(NoteOuterLoops, language, loops.Groups[1].Value);
        var gap = Regex.Match(warning, @"^loop gap ([0-9.]+) mm", RegexOptions.CultureInvariant);
        if (gap.Success) return Fmt(NoteLoopGap, language, gap.Groups[1].Value);
        var points = Regex.Match(warning, @"^ring has (\d+) points", RegexOptions.CultureInvariant);
        if (points.Success) return Fmt(NoteManyPoints, language, points.Groups[1].Value);
        var web = Regex.Match(warning, @"^thin web ([0-9.]+) mm under a pocket", RegexOptions.CultureInvariant);
        if (web.Success) return Fmt(NoteThinWeb, language, web.Groups[1].Value);
        return Fmt(NoteWorker, language, warning);
    }

    /// <summary>One-line status of a part for the dialog.</summary>
    public static string Status(StepPart part, string? language)
    {
        switch (part.Class)
        {
            case StepPartClasses.Flat when part.IsSurfaceFace:
                return Fmt(StatusSurface, language);
            case StepPartClasses.Flat:
                return part.Flags.Count > 0 ? Fmt(StatusFlatFlags, language, FlagsText(part, language)) : Fmt(StatusFlat, language);
            case StepPartClasses.Bent:
                return Fmt(StatusBent, language);
            case StepPartClasses.NotSheet:
                if (IsTubeOrProfile(part)) return Fmt(StatusTube, language);
                if (IsSharpBend(part)) return Fmt(StatusSharpBend, language);
                return NotSheetReason(part, language) is { } why ? Fmt(StatusNotSheetWhy, language, why) : Fmt(StatusNotSheet, language);
            default:
                return Fmt(StatusError, language, part.Reason ?? "?");
        }
    }

    /// <summary>Longer description for the tooltip of a part that is not imported (bends, size).</summary>
    public static string Detail(StepPart part, string? language)
    {
        if (part.Class == StepPartClasses.Bent && part.BendCount is int bends)
        {
            double rIn = part.Bends is { Count: > 0 } list ? list.Min(b => b.RIn) : 0;
            return Fmt(DetailBent, language, bends, Number(rIn, 1), Number(part.ThicknessMm ?? 0, 2), Number(part.BlankAreaEstMm2 ?? 0, 0));
        }
        if (part.Class == StepPartClasses.NotSheet)
        {
            var lines = new List<string>();
            if (part.ExtentsMm is { Length: > 0 } ext) lines.Add(Fmt(DetailNotSheet, language, string.Join(" × ", ext.Select(v => Number(v ?? 0, 1)))));
            if (!IsTubeOrProfile(part))
            {
                if (IsSharpBend(part) && part.SheetThicknessMm is double t)
                    lines.Add(Fmt(DetailSharpBend, language, Number(t, 2), Number((part.PairedAreaFrac ?? 0) * 100, 0)));
                else if (NotSheetReason(part, language) is { } why) lines.Add(char.ToUpperInvariant(why[0]) + why[1..] + ".");
            }
            return string.Join("\n", lines);
        }
        return "";
    }

    /// <summary>The reason a part is no plate, from what the worker's flat test rejected on (<see cref="StepPart.FlatReject"/>, English technical text):
    /// "10 % of the volume lies outside the plate", an edge strip standing up from the plate, a bend zone, a volume that does not fit, a narrow bar;
    /// without a usable entry the kind of body (block, thin body). Null when nothing useful can be said.</summary>
    public static string? NotSheetReason(StepPart part, string? language)
    {
        var entries = (part.FlatReject ?? "").Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        double outside = double.MaxValue;                                    // of several candidate plates the one closest to being a plate
        foreach (string entry in entries)
        {
            var m = Regex.Match(entry, @"^volume outside slab ([0-9.]+)", RegexOptions.CultureInvariant);
            if (m.Success && double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double f)) outside = Math.Min(outside, f);
        }
        if (outside < double.MaxValue) return Fmt(ReasonOutsideSlab, language, Number(outside * 100, outside < 0.095 ? 1 : 0));
        if (entries.Any(e => e.StartsWith("wall continues from the plate", StringComparison.Ordinal)))
            return part.ProtrusionMm is double lip && part.SheetThicknessMm is double sheet && lip > 0 && lip + SharpBendToleranceMm < sheet
                ? Fmt(ReasonRim, language, Number(lip, 1), Number(sheet, 1)) : Fmt(ReasonFoldedLip, language);
        if (entries.Any(e => e.StartsWith("bend zone next to the plate", StringComparison.Ordinal))) return Fmt(ReasonBendZone, language);
        foreach (string entry in entries)
        {
            var m = Regex.Match(entry, @"^volume/profile fill ([0-9.]+)", RegexOptions.CultureInvariant);
            if (m.Success && double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double f))
                return Fmt(ReasonFill, language, Number(f * 100, 0));
        }
        if (part.Subtype == "compact_solid") return Fmt(ReasonBlock, language);              // a block is "narrow" for its thickness too: say what it is
        if (entries.Any(e => e.StartsWith("narrow bar", StringComparison.Ordinal))) return Fmt(ReasonNarrowBar, language);
        return part.Subtype == "thin_but_not_sheet" ? Fmt(ReasonThin, language) : null;
    }

    /// <summary>Tolerance of the rim / flange comparison (mm).</summary>
    public const double SharpBendToleranceMm = 0.05;

    /// <summary>True when the status may say "sharp bend": the worker found a constant thickness without a bend radius AND the evidence is a flange - the part
    /// that stands out of the nearest plate is at least as tall as the sheet is thick. A lower edge strip on a plate (a 10 mm plate with a 2 mm rim) is a
    /// rim, not a fold: the status then gives the reason the flat test rejected on. A worker that sends no height (older data) keeps the flag as it is.</summary>
    public static bool IsSharpBend(StepPart part)
        => part.SharpBendCandidate
           && !(part.ProtrusionMm is double lip && part.SheetThicknessMm is double sheet && lip + SharpBendToleranceMm < sheet);

    /// <summary>Tubes, closed sections and long profiles / bars: the future tube support (not sheet metal).</summary>
    public static bool IsTubeOrProfile(StepPart part)
        => part.Class == StepPartClasses.NotSheet && (part.Subtype ?? "").StartsWith("tube", StringComparison.Ordinal)
           || part.Class == StepPartClasses.NotSheet && (part.Subtype ?? "").StartsWith("elongated", StringComparison.Ordinal);

    /// <summary>Status text of a file the worker could not analyse.</summary>
    public static string FileStatus(StepFileOutcome outcome, string? language) => outcome.Status switch
    {
        StepFileStatus.NotFound => Fmt(StatusFileNotFound, language),
        StepFileStatus.Failed when (outcome.Detail ?? "").Contains("not a readable STEP file", StringComparison.Ordinal) => Fmt(StatusFileUnreadable, language),
        StepFileStatus.Failed => Fmt(StatusFileFailed, language, outcome.Detail ?? "?"),
        StepFileStatus.TimedOut => Fmt(StatusFileTimedOut, language, outcome.Detail ?? "?"),
        StepFileStatus.Crashed => Fmt(StatusFileCrashed, language, outcome.Detail ?? "?"),
        _ => "",
    };

    /// <summary>The message for a STEP component that is installed but does not start: the worker's own reason instead of the install hint, and for a
    /// path that is too long (Windows error 206, "The filename or extension is too long") what to do about it.</summary>
    public static string ComponentBroken(string reason, string? language)
    {
        string text = Fmt(RuntimeComponentBroken, language, reason.Trim().TrimEnd('.'));
        bool tooLong = reason.Contains("too long", StringComparison.OrdinalIgnoreCase) || reason.Contains("WinError 206", StringComparison.Ordinal);
        return tooLong ? text + " " + Fmt(RuntimePathTooLong, language) : text;
    }

    public static string RuntimeProblem(StepRuntimeState state, string? language) => state switch
    {
        StepRuntimeState.PythonMissing => Fmt(RuntimePythonMissing, language),
        StepRuntimeState.ComponentMissing => Fmt(RuntimeComponentMissing, language),
        StepRuntimeState.WorkerFilesMissing => Fmt(RuntimeFilesMissing, language),
        _ => "",
    };
}
