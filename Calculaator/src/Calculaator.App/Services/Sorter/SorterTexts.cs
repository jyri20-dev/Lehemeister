using System.Globalization;
using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>Sorteerija S1 tekstid. Eestikeelsed mallid on konstandid ({0}, {1} …); ingliskeelsed tõlked on <c>UiLanguage.Sorter2730.cs</c>-s
/// (sama register mis teistel tekstidel). Core'i oma olekud ja hoiatused (Jüri korrastaja) jäävad eesti keelde – dokumenteeritud piirang.</summary>
public static class SorterTexts
{
    // ── Lapsprotsess ──
    public const string HostStartFailed = "Sorteerija protsess ei käivitunud: {0}";
    public const string HostMemory = "Sorteerija kasutas üle {0} MB mälu ja peatati. Joonis on liiga suur või vigane.";
    public const string HostTimeout = "Sorteerija ei lõpetanud {0} sekundiga ja peatati. Joonis on liiga suur või vigane.";
    public const string HostCrashed = "Sorteerija protsess lõppes ootamatult (kood 0x{0}).";

    // ── Dialoog „Joonise detailid” ──
    public const string DialogTitle = "Joonise detailid";
    public const string DialogIntro = "Joonisel leiti sildiga detailid. Iga märgitud detail lisatakse eraldi kalkulatsiooni reaks. Nimi kuni 12 märki; sama nimega detailid nummerdatakse POS1, POS2 … (muudetav).";
    public const string ColFile = "Fail";
    public const string ColName = "Nimi";
    public const string ColLabel = "Silt";
    public const string ColQuantity = "Kogus";
    public const string ColThickness = "Paksus mm";
    public const string ColMaterial = "Materjal";
    public const string ColSize = "Mõõt mm";
    public const string ColEntities = "Objekte";
    public const string ColStatus = "Olek";
    public const string ThicknessMissing = "valimata";
    public const string SelectReady = "Märgi kõik valmis";
    public const string SelectNone = "Eemalda valik";
    public const string WholeFile = "Impordi kogu fail ühe detailina";
    public const string AddToCalculation = "✓  Lisa kalkulatsiooni";
    public const string AddAndNest = "▶  Lisa ja ava Nesting";
    public const string Cancel = "Katkesta";
    public const string MultiplierLabel = "Komplektide arv (korrutab kogused):";
    public const string SummaryLine = "Leitud {0}, valmis {1}, vigased {2}, märgitud {3}.";
    public const string ThicknessSummary = "Paksused: {0}";
    public const string NoThicknessCount = "paksuseta {0}";
    public const string DwgSkipped = "DWG: {0}";
    public const string NameDuplicate = "sama nimi on teisel märgitud detailil";
    public const string FixNames = "Paranda märgitud detailide nimed (punased read).";
    public const string NothingSelected = "Märgi vähemalt üks detail.";
    public const string QuantityMissingTip = "Kogus puudub: sisesta kogus (täisarv vähemalt 1).";
    public const string QuantityMissingReason = "{0} märgitud detailil puudub kogus (punane lahter, nt „{1}”). Sisesta kogus – puuduvat kogust 1-ks ei loeta.";
    public const string ThicknessInvalidReason = "{0} märgitud detailil on paksus vigane (punane lahter, nt „{1}”). Sisesta positiivne arv või jäta lahter tühjaks (paksuseta).";

    // ── Nimereegel (Core'i FileNames.NameProblem põhjused, tõlgitakse SorterNaming.Localize kaudu) ──
    public const string NameMissing = "nimi puudub";
    public const string NameTooLong = "nimi on {0} märki, lubatud {1}";
    public const string NameReserved = "nimi on Windowsi reserveeritud failinimi";
    public const string NameEndsWithDot = "nimi lõpeb punkti või tühikuga";

    // ── S2: eelvaade ja kontuuri valik ──
    public const string SessionEnded = "Sorteerija eelvaate protsess on lõppenud. Sulge dialoog ja lisa joonis uuesti.";
    public const string PreviewLegend = "Kogu joonis hall, valitud detail oranž, punane punkt = silt. Ratas suumib, parem nupp nihutab.";
    public const string PreviewLoading = "Eelvaade laadib…";
    public const string PreviewFailed = "Eelvaadet ei saanud näidata: {0}";
    public const string PreviewNoContour = "Detailil pole veel kontuuri: vali see klõpsuga („Vali kontuur…”).";
    public const string PreviewChooseRow = "Vali tabelist rida, et näha detaili joonisel.";
    public const string ColContour = "Kontuur";
    public const string PickButton = "Vali kontuur…";
    public const string PickTitle = "Vali kontuur: {0}";
    public const string PickHint = "Klõpsa detaili kontuuri sisse. Sinine = kontuur, mis valitakse (koos aukudega). Esc katkestab. Ratas suumib, parem nupp nihutab, keskmise nupu topeltklõps näitab kogu joonist.";
    public const string PickNotSupported = "Selles joonises (positsioonitabel) ei saa kontuuri klõpsuga valida.";
    public const string PickWorking = "Valin…";
    public const string PickCancel = "Katkesta (Esc)";

    // ── Teated ──
    public const string MessageTitle = "Sorteerija";
    public const string ExportFailed = "Detaile ei saanud eraldada ({0}): {1}";
    public const string PartsFailed = "{0} detaili jäi lisamata:";

    // ── Import-veerg / SourceMeta märkused ──
    public const string NoteNoThickness = "Sildil paksus puudub: vali paksus.";

    public static string Language => SharedState.Settings?.Language ?? "et";

    public static string T(string template) => UiLanguage.Translate(template, Language);

    public static string Fmt(string template, params object?[] args)
        => string.Format(CultureInfo.InvariantCulture, T(template), args);
}
