using System.Globalization;
using System.IO;
using FinestSteelCalculator.Core.Common;
using FinestSteelCalculator.Infrastructure.Services;

namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>2.7.28 (rühm dwgtekst, Jüri 09.10 "las jääb inglise keelde"): the dynamic texts of the DWG cleaner - the result and the reasons of a row, the status line,
/// the scale decision, the view choice, the warnings of the analysis, the errors of the conversion - in the language of the interface. The same pattern as
/// <c>StepTexts</c>: the Estonian templates (placeholders {0}, {1} ...) are the constants below and the key of the English translation in
/// <c>UiLanguage.Dwg2727.cs</c> (<c>UiLanguage.Translate</c>, plugged in as <see cref="Translator"/>); a text is formatted after it has been translated: <c>Fmt(DwgTexts.X, language, args)</c>.
/// The Estonian text is byte for byte what it was before (Ui.Smoke compares it with a golden snapshot). Log lines ([Puhastaja]), the names of the output folder and
/// files stay Estonian. The texts freeze in the language of the moment of the analysis: a language change does not translate rows that are already computed.
/// Ui.Smoke checks that every constant has a translation with the same placeholders.</summary>
public static class DwgTexts
{
    // ── A: the row of the batch cleaner (BatchDrawingRow) ──
    public const string RowPending = "Ootel";
    public const string RowTickRejected = "{0}: joonisel on mitu sarnast vaadet. Vali vaade („Vali vaade…”), alles siis saab faili kinnitada.";
    public const string ScaleManualOpen = "Mõõtkava käsitsi: ×{0}. Vaade on valimata: vali vaade, siis arvutatakse mõõtkava valitud vaate mõõtudest uuesti.";
    public const string ScaleManual = "Mõõtkava käsitsi: ×{0} → päris {1} mm.";
    public const string ScaleCleared = "Mõõtkava ja tegelik laius on käsitsi tühjendatud: sisesta mõõtkava või tegelik laius.";
    public const string ManualThenAnalysis = "{0} Analüüs: {1}";
    public const string NumberInvalid = "Vigane {0} „{1}”. Näide: 12,5 või 12.5";
    public const string WhatRealWidth = "tegelik laius";
    public const string WhatScale = "mõõtkava";
    public const string ScaleWordsKnown = "mõõtkava ×{0}";
    public const string ScaleWordsUnknown = "mõõtkava teadmata";            // also in the register of the view picker
    public const string SizeChooseView = "vali vaade";
    public const string SizeDrawnUnknown = "? (joonistatud {0} × {1})";
    public const string ScaleCheck = "Kontrolli mõõtkava.";
    public const string EnterRealWidth = "Sisesta tegelik laius mm.";
    public const string ViewChoiceNeeded = "VAJAB VAATE VALIKUT.";
    public const string PartsAndContours = "{0} detaili · {1} valitud kontuuri.";
    public const string FrameRemoved = "Leheraam ja lisavaated eemaldatud.";
    public const string ViewLine = "Vaade {0} (kontuur #{1}{2}): joonistatud {3} × {4}, {5}, mõõte {6}, auke {7}.";
    public const string ViewSuggested = "soovitus";                            // also in the register of the view picker
    public const string ViewMissing = "Sellist vaadet ei ole.";
    public const string RowTickRejectedContours = "{0}: valitud kontuure ei saa detailideks teha ({1}) Ava fail üksikpuhastajas („Vaata / paranda valitut”) ja vali kontuurid.";
    public const string ContourChoiceNeeded = "VAJAB KONTUURIDE VALIKUT: {0} Ava fail üksikpuhastajas („Vaata / paranda valitut”) ja vali kontuurid.";
    public const string ContoursSelected = "Programmi valitud kontuure: {0}.";
    public const string ContoursTouch = "{0} kontuuripaari puudutavad üksteist punktis (nt ava puudutab välisjoont), kuid ei lõiku. Kontrolli eelvaates.";
    public const string ConfirmedInSingle = "Üksikpuhastajas kontrollitud: {0} detaili. Mõõtkava ja kontuurid kinnitatud.";

    // ── B: the window of the batch cleaner (status line, rows, errors) ──
    public const string UnexpectedError = "{0}: ootamatu viga – {1}. Üksikasjad on logis (Logid).";
    public const string ActionClean = "Puhasta kõik";                          // also a button
    public const string ActionAddCad = "Lisa CAD";
    public const string EditConfirmed = "Üksikpuhastajas kinnitatud mõõdu muutmiseks ava „Vaata / paranda valitut”.";
    public const string EditNeedsView = "{0}: vali enne vaade („Vali vaade…”): mõõtkava ja tegelik laius arvutatakse valitud vaate mõõtudest.";
    public const string PickFilter = "CAD-joonised|*.dwg;*.dxf|DWG-joonised|*.dwg|DXF-joonised|*.dxf";
    public const string FilesChosen = "Valitud {0} faili. Klõpsa „Puhasta kõik”.";
    public const string Ticked = "Märgitud {0}/{1} kasutatavat faili. Kontrolli eelvaateid ja mõõte; puuduva mõõdu või kontuuriga failid jäeti märkimata";
    public const string TickedViews = ", neist {0} vajab vaate valikut (joonisel on mitu sarnast vaadet: vali vaade loendis „Vajab vaate valikut”, valik kinnitab rea)";
    public const string TickedScaleFirst = ", neist {0} mõõtkava teadmata või vastuolus (sisesta mõõtkava või tegelik laius)";
    public const string TickedScaleNext = " ja {0} mõõtkava teadmata või vastuolus (sisesta mõõtkava või tegelik laius)";
    public const string TickedLookFirst = ", neist {0} kollast (nõrk mõõtkava tõend või mõõtkava ×1 ainult eeldatud): vaata rida ja märgi see ise";
    public const string TickedLookNext = " ja {0} kollast (nõrk mõõtkava tõend või mõõtkava ×1 ainult eeldatud): vaata rida ja märgi see ise";
    public const string TickedContoursFirst = ", neist {0} valitud kontuure ei saa detailideks teha (ava fail üksikpuhastajas ja vali kontuurid)";
    public const string TickedContoursNext = " ja {0} valitud kontuure ei saa detailideks teha (ava fail üksikpuhastajas ja vali kontuurid)";
    public const string TickedGuessFirst = ", neist {0} detaili valik on arvamus (paberiraami ei leitud või kõigi kontuuride valik ei sobinud kokku): vaata rida ja märgi see ise";
    public const string TickedGuessNext = " ja {0} detaili valik on arvamus (paberiraami ei leitud või kõigi kontuuride valik ei sobinud kokku): vaata rida ja märgi see ise";
    public const string Unticked = "Kõigi failide märgistus eemaldatud.";
    public const string RowWorking = "Töötlen…";
    public const string Cleaning = "Puhastan {0}/{1}: {2}";
    public const string RowTimeout = "3 minuti ajapiir ületatud. Ava üksikpuhastajas.";
    public const string RowTimeoutDetail = "Faili töötlus katkestati 3 minuti pärast. Suur või rikutud joonis; proovi üksikpuhastajas või salvesta CAD-programmist väiksem DXF.";
    public const string RowStopped = "Peatatud, ei analüüsitud.";
    public const string RowStoppedDetail = "Analüüs peatati enne selle faili tulemust. Käivita „Puhasta kõik” uuesti või ava fail üksikpuhastajas.";
    public const string RowFailed = "Vajab parandamist: {0}";
    public const string FileLabel = "Fail:";
    public const string DetailsInLog = "Üksikasjad on logis (Logid, app.log).";
    public const string Analysed = "Analüüsitud {0}/{1}. Kontrolli eelvaateid, mõõtkava ja suurusi (roheline = sobib, kollane = kontrolli, punane = sisesta); salvesta või lisa kontrollitud read.";
    public const string AnalysedPending = "{0} failil on mitu sarnast vaadet: need on eraldi loendis „Vajab vaate valikut”, vali seal vaade.";
    public const string Stopped = "Peatatud. Analüüsitud {0}/{1}; senised tulemused jäävad alles.";
    public const string OutOfMemory = "mälu sai otsa. Sulge teised programmid ja proovi uuesti või salvesta CAD-programmist väiksem DXF.";
    public const string SelectFile = "Vali tabelist fail.";
    public const string SelectFileWithViews = "Vali tabelist fail, mille joonisel on mitu sarnast vaadet.";
    public const string ViewChosen = "{0}: vaade {1}/{2} valitud, suurus {3} mm";
    public const string ViewChosenTicked = "; rida on märgitud kontrollituks.";
    public const string ViewChosenCheck = "; kontrolli veel rida (mõõtkava) ja märgi see ise.";
    public const string ViewFailed = "{0}: vaadet ei saanud valida ({1}). Rida jäi endiseks; proovi teist vaadet või ava fail üksikpuhastajas.";
    public const string FixTable = "Paranda tabelis vigane mõõt.";
    public const string TickOne = "Märgi vähemalt üks kontrollitud fail.";
    public const string ChooseViewFirst = "{0}: joonisel on mitu sarnast vaadet, vali vaade enne („Vali vaade…”).";
    public const string NoContourOrWidth = "{0}: puudub puhastatud kontuur või tegelik laius mm.";
    public const string SaveFolderTitle = "Vali puhastatud DXF-ide kaust";
    public const string Saved = "Salvestatud {0}/{1}: {2}. Aruanne samas kaustas. Kontrollimata failid jäeti vahele.";

    // ── C: the scale decision (DwgScaleDecision) ──
    public const string SheetNote = "Leht on ×{0} A3 (raam {1} × {2}): see on vihje, mõõtkava tuleb mõõtudest.";
    public const string NoEvidenceDims = "Joonisel on mõõte ({0}), kuid valitud kontuuriga seotud mõõtudest ei saa mõõtkava tuletada.";
    public const string NoEvidenceNone = "Joonisel pole valitud kontuuriga seotud mõõte, millest mõõtkava tuletada.";
    public const string MassThin = "Massikontroll: märge {0} kg annab ×1 korral {1} mm lehe – kontrolli mõõtkava.";
    public const string AssumedMessage = "MÕÕTKAVA ×1 EELDATUD (faili ühik mm). {0} Kontrolli suurust: {1} mm.";
    public const string UnknownMessage = "MÕÕTKAVA TEADMATA: {0} Joonistatud suurus {1} (ühik määramata). Sisesta mõõtkava × või tegelik laius mm.";
    public const string ConflictGroup = "×{0} ({1} mõõtu)";
    public const string ConflictWarning = "Valitud vaates annavad mõõdud erineva mõõtkava: {0}.";
    public const string ConflictMessage = "MÕÕTKAVA VASTUOLU: valitud vaates annavad mõõdud erineva mõõtkava ({0}). Võimalik, et valitud on mitu vaadet või mõõt on käsitsi muudetud. Sisesta mõõtkava × või tegelik laius mm.";
    public const string StrayDimension = "1 mõõt lahkub teistest (×{0}).";
    public const string StylesUnreadable = "DWG mõõdustiil ei olnud loetav; DIMLFAC-i ei kasutatud, mõõtkava tuleb mõõtude kuvatud tekstist.";
    public const string DimlfacMismatch = "Mõõdustiili DIMLFAC {0} ei ühti mõõtudest tuletatud ×{1}-ga.";
    public const string StyleOnly = "Mõõtude kuvatud teksti ei leitud; mõõtkava tuleb ainult mõõdustiili DIMLFAC-ist.";
    public const string MassAlternative = " (×1 korral {0} mm)";
    public const string MassCheck = "Massikontroll: märge {0} kg annab {1} mm lehe{2} – kontrolli mõõtkava ja valitud kontuuri.";
    public const string UnitAssumed = "Fail on ühikuta, kuid mõõdud on millimeetrites: ühik eeldatud mm.";
    public const string UnitNotMm = "Faili ühik ei ole millimeeter: sisesta tegelik laius mm.";
    public const string UnitReadAsMm = "Faili päis ei ütle mm: loetud millimeetritena.";
    public const string UnitInchHeaderMessage = "ÜHIK mm (faili päises on toll, vana vaikeseade). {0} Suurus {1} mm; kui joonis on päriselt tollides, vali ühik.";
    public const string BasisOverrides = "{0} käsitsi ülekirjutatud mõõtu";
    public const string BasisDimensions = "{0} mõõtu";
    public const string ReasonFewDimensions = "ainult {0} sobivat mõõtu.";
    public const string MessageOk = "Mõõtkava ×{0} ({1}) – kinnita. Joonistatud {2} → päris {3} mm.{4}";
    public const string MessageCheck = "Mõõtkava ×{0} – KONTROLLI: {1} Joonistatud {2} → päris {3} mm.{4}";

    // ── D: the view candidates and the selection (ViewCandidate, DrawingContourSelection) ──
    public const string SizeAssumed = "eeldatud {0} × {1}";
    public const string SentenceMeasured = "päris {0} mm, mõõtkava ×{1}";
    public const string SentenceAssumed = "eeldatud ×1: {0} × {1} mm (vaatel pole mõõte, ×1 tuleb faili ühikust)";
    public const string SelectionNoteDimensions = "Leheraam eemaldatud. Põhivaateks valiti joonise mõõtudega varustatud kontuuridest suurim (päris suuruse järgi); kirjanurk, külgvaated ja avade kandidaadid on eraldi. Kontrolli põhivaadet ja avade mõõte eelvaates.";
    public const string SelectionNoteArea = "Leheraam eemaldatud. Valitud põhivaate kontuur ja avade kandidaadid; külgvaated ning kirjanurk jäeti valimata. Kontrolli avade mõõte ja põhivaadet eelvaates.";
    public const string SelectionNoteOperator = "Leheraam eemaldatud. Põhivaate valis operaator (vaade {0}/{1}, kontuur #{2}); kirjanurk, külgvaated ja avade kandidaadid on eraldi. Kontrolli avade mõõte eelvaates.";
    public const string SelectionNoteNoFrameDimensions = "Paberiraami ei leitud ja kõigi kontuuride valik ei sobinud kokku (kontuurid lõikuvad või puudutavad). Põhivaateks valiti joonise mõõtudega varustatud kontuuridest suurim (päris suuruse järgi); ülejäänud kontuurid jäid valimata. See on arvamus: kontrolli valikut eelvaates või vali kontuurid üksikpuhastajas.";
    public const string SelectionNoteNoFrameArea = "Paberiraami ei leitud ja kõigi kontuuride valik ei sobinud kokku (kontuurid lõikuvad või puudutavad). Põhivaateks valiti suurim välimine kontuur koos avadega; ülejäänud kontuurid jäid valimata. See on arvamus: kontrolli valikut eelvaates või vali kontuurid üksikpuhastajas.";
    public const string SelectionNoteRelaxedFrame = "Leheraam eemaldatud: joonise välimine ristkülik, mis ei ole tavalise A-seeria raami mõõtudega (nt vasaku servaga raam). Põhivaateks valiti suurim kontuur (mõõtudega varustatud kontuuridest või pinna järgi); kirjanurk ja külgvaated jäid valimata. See on arvamus: kontrolli valikut eelvaates.";
    public const string SelectionNoteAllTouching = "Paberiraami ei leitud ja põhivaadet ei saanud valida; valitud on kõik kontuurid ning osa neist puudutab üksteist (nt leheraam ja selle märgid või lisavaated koos detailiga). See on arvamus: kontrolli valikut eelvaates või vali kontuurid üksikpuhastajas.";
    public const string PickedReal =" (päris {0} × {1} mm)";
    public const string MainViewWarning = "Joonisel on {0} sarnast vaadet (joonistatud suurus): {1}. Programm ei tea, milline neist on lõigatav detail: vali vaade ise (soovitus oli {2}, suurim päris suuruse järgi).";
    public const string ChoiceReal = "Vaade valitud: vaade {0}/{1} (kontuur #{2}), päris suurus {3} mm.";
    public const string ChoiceAssumed = "Vaade valitud: vaade {0}/{1} (kontuur #{2}), suurus {3} × {4} mm (mõõtkava ×1 on eeldatud: vaatel pole mõõte).";
    public const string ChoiceUnknown = "Vaade valitud: vaade {0}/{1} (kontuur #{2}), suurus {3}.";

    // ── E: the analysis (DrawingPreparationService) ──
    public const string DwgConverted = "DWG teisendati kohalikult DXF-iks. Kontrolli kontuure ja mõõtkava; originaali ei muudetud.";
    public const string BuiltInReaderPython = "Sisseehitatud DXF-lugeja: {0} Kasutati Pythoni impordimootorit; kontrolli kontuure eelvaates.";
    public const string BlockedPrefix = "DXF-i kontuure ei saa ohutult kasutada: {0}";
    public const string BlockedOpenHint = "{0} Suurenda „Otspunktide ühendus mm” või paigalda impordimootor (Python) ja proovi uuesti.";
    public const string NoClosedContours = "DXF-ist ei leitud suletud lõikekontuure. Kontrolli lõikekihte või vali puhastajas vajalik DXF-kiht käsitsi.";
    public const string CrossingWarning = "Lehe raami või kirjanurga kontuurid lõikuvad omavahel; puhastaja valib kontuurid ise ja kontrollib valitud kontuure eraldi. Kontrolli valikut eelvaates.";
    public const string OpenRemovedWarning = "Puhastaja eemaldas lahtised jooned ja säilitas tegelikud suletud kontuurid. Kontrolli, et puudu ei oleks detaili osa; üleliigsed vaated/raamid eemalda eelvaates.";
    public const string UnitsInches = "Faili päises on ühik toll ($INSUNITS = 1), vanade jooniste tavaline vaikeseade: kontuurid loeti millimeetritena (tollides oleks laius {0} mm).";
    public const string UnitsUnitlessNote = "Fail on ühikuta ($INSUNITS puudub): kontuurid loeti millimeetritena.";
    public const string UnitsUnitlessHead = "DXF on ühikuta ($INSUNITS puudub)";
    public const string UnitsOtherHead = "DXF-i ühik ei ole millimeeter ($INSUNITS = {0}, {1})";
    public const string UnitsTail = ": kontuurid loeti joonisühikutes. Sisesta valitud kontuuride tegelik laius mm.";
    public const string PreviewFailed = "DXF originaali pildieelvaadet ei saanud luua ({0}); kontuurid on allpool kontrollitavad.";
    public const string WorkerMissing = "ImportTools/worker.py puudub. Koosta programm uuesti.";
    public const string NoImportEngine = "Seda joonist ei saa sisseehitatud lugejaga analüüsida (PDF, pilt või käsitsi valitud kiht vajaks impordimootorit).";
    public const string EngineMissing = "Impordimootor puudub. Klõpsa joonise puhastajas „Paigalda impordimootor”. Vajalik on Python 3.11–3.13; pärast paigaldust proovi kohe uuesti.";
    public const string EngineNotStarted = "Impordimootor ei käivitunud.";
    public const string ImportFailed = "Import ebaõnnestus. Kontrolli Setup-Import.cmd paigaldust. {0}";
    public const string EngineEndedDefault = "Impordimootor lõpetas veaga.";
    public const string EngineDependencies = " Paigalda puuduvad sõltuvused puhastaja nupust „Paigalda impordimootor”.";
    public const string EngineEnded = "Impordimootor lõpetas veaga: {0}";
    public const string EmptyResponse = "Tühi impordivastus.";

    // ── F: the DWG conversion (DwgConversionService, DwgConversionChild) ──
    public const string DwgMissing = "DWG-faili ei leitud.";
    public const string DwgTooLarge = "DWG-fail on liiga suur ({0} MB, piir {1} MB). Salvesta CAD-programmist väiksem DXF.";
    public const string ConversionFailed = "DWG teisendamine ebaõnnestus: {0}. Vajadusel salvesta CAD-programmist DXF.";
    public const string ReasonNotDwg = "fail ei ole DWG-fail (päis puudub või on tundmatu)";
    public const string ReasonTruncated = "fail on kärbitud (lõpp puudub, nt katkenud kopeerimine)";
    public const string ReasonDamaged = "fail on vigane";
    public const string ReasonUnknown = "fail võib olla vigane või sisaldada toetamata CAD-objekte";
    public const string ReadMemory = "DWG lugemiseks ei jätkunud mälu. Sulge teised programmid ja proovi uuesti või salvesta CAD-programmist väiksem DXF.";
    public const string ReadErrors = "DWG-d ei saanud täielikult lugeda. Ekspordi CAD-programmist DXF: {0}";
    public const string StyleNotRead = "DWG mõõdustiili ei saanud lugeda. Kontuure saab puhastada, kuid tegelik mõõt tuleb käsitsi kontrollida. {0}";
    public const string NoGeometry = "DWG teisendus ei andnud geomeetriat (DWG versioon {0}: mudeliruumis {1} olemit, DXF-i jõudis {2}). Salvesta CAD-programmist DXF.";
    public const string ModelSpaceEmpty = "DWG mudeliruum on tühi (DWG versioon {0}). Joonis võib olla paberiruumis; salvesta CAD-programmist DXF mudeliruumi geomeetriaga.";
    public const string WrittenFewer = "DWG teisendus kirjutas {0} olemit {1}-st; kontrolli, et detaili osa ei puudu.";
    public const string WriteMemory = "DWG teisendamiseks ei jätkunud mälu. Sulge teised programmid ja proovi uuesti.";
    public const string WriteUnsupported = "DWG teisenduses on toetamata elemendid. Ekspordi CAD-programmist DXF: {0}";
    public const string NoDxfCreated = "DWG teisendus ei loonud DXF-i.";
    public const string WarningRepeated = "{0} (kokku {1} sellist teadet)";
    public const string ReadSkipped = "DWG lugemisel jäeti vahele {0} mitte-geomeetria kirjet (tabelikirje kordub või AutoCAD Mechanical osaloend): kontuure see ei puuduta.";
    public const string WriteSkippedEntities = "DWG teisendus jättis vahele {0} proxy- või tabeliolemit ({1}): need on kolmanda poole CAD-programmi pildid, mitte lõikejooned. Kontrolli, et detaili osa ei puuduks.";
    public const string WriteUnsupportedEntity = "DWG-s on olemitüüp, mida teisendus ei toeta ({0}): see võib olla 3D-keha või Region, mis ei ole lamedas lõikejoonises. Salvesta CAD-programmist DXF lamedaks tehtud joonisega.";
    public const string ChildMemory = "DWG lugemine peatati: faili töötlemine vajas üle {0} MB mälu ({1}). Fail on tõenäoliselt rikutud; salvesta CAD-programmist DXF.";
    public const string ChildCrashed = "DWG lugemine katkes ootamatult (kood 0x{0}); fail on tõenäoliselt rikutud. Salvesta CAD-programmist DXF.";

    // ── 2.7.31 (Jüri 21.10, vastused 15–18): the orange rows - the program went on, the operator checks the contours before confirming ──
    public const string WriteSkippedSolids = "DWG teisendus jättis välja {0} 3D- või Region-objekti ({1}). 2D-kontuurid võeti ülejäänud joonisest: kontrolli, et lõikekontuur on alles.";
    public const string NonPlanarSkipped = "{0} 3D-objekti (mitte XY-tasandis) jäeti välja; 2D-kontuurid võeti ülejäänud joonisest. Kontrolli kontuure.";
    public const string AttentionThreeD = "KONTROLLI: joonisel on 3D-objekte, need jäeti välja ({0}).";
    public const string AttentionNoFrame = "KONTROLLI: raami ega kirjanurka ei leitud – vaata kontuurid üle, et kirjanurk või muu lisa ei oleks detail.";
    public const string AttentionSkipped = "KONTROLLI: {0} proxy-objekti või tabelit jäeti vahele.";
    // ── 2.7.34 (Jüri 26.12): konstruktsiooniprogrammi eksport – detail võetakse joonise nimeliste plokkide järgi ──
    public const string BlocksUsed = "Detail võeti joonise nimelistest plokkidest (põhivaade, joonisel {0} vaadet): väliskontuur ja {1} ava. Mõõdud, märgised ja teised vaated jäid välja.";
    public const string BlocksInnerLines = "KONTROLLI: detaili sees olevad jooned ({0} tk: serv või paindejoon) jäid lõikekontuurist välja – vaata, kas detaili painutatakse.";
    public const string BlocksHiddenLines = "KONTROLLI: detailil on peitjooni ({0} tk: teise külje serv, faas või painutatud serv) – vaata, kas detaili painutatakse.";
    public const string BlocksSizeConfirmed = "Välismõõt {0} mm on joonise mõõtude seas olemas.";
    public const string BlocksSizeNotFound = "Välismõõtu {0} mm joonise mõõtude seast ei leitud: kontrolli suurust.";
    public const string AttentionUnit = "KONTROLLI ÜHIKUT: joonis on ühikuta ja mõõte pole; pakun mm. Kinnita või vali ühik.";
    public const string UnitProposedMessage = "ÜHIK PAKUTUD mm (fail on ühikuta). {0} Joonistatud suurus {1} sobib millimeetriteks; kinnita või vali ühik.";
    public const string UnitNotSelectable = "Faili {0} ühikut ei saa siin valida: ühik on teada või mõõtkava tuleb mõõtudest. Muuda mõõtkava või tegelikku laiust.";
    public const string TickedAttentionFirst = ", neist {0} on oranžid (3D-objektid, raamita joonis, vahele jäänud objektid või pakutud ühik): vaata kontuurid üle ja märgi rida ise";
    public const string TickedAttentionNext = " ja {0} on oranžid (3D-objektid, raamita joonis, vahele jäänud objektid või pakutud ühik): vaata kontuurid üle ja märgi rida ise";

    // ── H: saving the cleaned DXF (PreparedDxfExportService) ──
    public const string ExportNoParts = "DXF-i jaoks pole ühtegi kinnitatud detaili.";
    public const string ExportEstimate = "Hinnangulist PDF-i mõõdumudelit ei tohi eksportida lõike-DXF-ina. Vaja on tegelikku laotusjoonist.";
    public const string ExportNoOutline = "Detailil {0} pole sobivat lõikekontuuri.";
    public const string ExportBadContour = "Detailil {0} on vigane kontuur.";
    public const string ExportReopen = "Salvestatud DXF-i ei saanud CAD-teegiga uuesti avada.";
    public const string ExportMissing = "Salvestatud DXF-ist puuduvad lõikekontuurid.";

    // ── I: the single-file cleaner (DrawingPreparationWindow) ──
    public const string SingleChooseInput = "Vali esmalt sisendfail.";
    public const string SingleThreshold = "Lävi peab olema 1–254.";
    public const string SingleEstimatePdfOnly = "Mõõdumudel on saadaval ainult tehnilise PDF-i jaoks.";
    public const string SingleDetecting = "Tuvastan geomeetriat…";
    public const string SingleCancelled = "Tuvastus peatatud või ületas 3 minuti ajapiiri.";
    public const string SingleOutOfMemory = "Mälu sai otsa. Sulge teised programmid ja proovi uuesti või salvesta CAD-programmist väiksem DXF.";
    public const string SingleNumberInvalid = "Vigane arv „{0}”. Näide: 12,5 või 12.5";
    public const string SingleIntegerInvalid = "Vigane täisarv „{0}”.";
    public const string InstallerMissing = "Paigaldusfail Setup-Import.cmd puudub programmi kaustast.";
    public const string InstallerRunning = "Paigaldan impordimootorit… See võib võtta mitu minutit.";
    public const string InstallerNotStarted = "Paigaldus ei käivitunud.";
    public const string InstallerDone = "Impordimootor on valmis. Vali joonis ja klõpsa „Puhasta / tuvasta kontuurid”.";
    public const string InstallerFailed = "Paigaldus ebaõnnestus: {0}";
    public const string InstallerStartFailed = "Paigalduse käivitamine ebaõnnestus: {0}";
    public const string LabelLayers = "DXF kihid";
    public const string LabelExcludedLayers = "Välja jäetud kihid";
    public const string LabelRemovedEntities = "Eemaldatud teksti-/mõõduelemendid";
    public const string LabelZeroSegments = "Eemaldatud null-/ülilühikesed lõigud";
    public const string LabelDuplicateSegments = "Eemaldatud topeltlõigud";
    public const string LabelOpenSegments = "Eemaldatud lahtised lõigud";
    public const string LabelAmbiguous = "Vahele jäetud hargnevad kontuurid";
    public const string LabelCandidates = "Leitud suletud kontuurid";
    public const string LabelPages = "Lehti failis";
    public const string ContourItem = "#{0} · pind {1}";
    public const string ContourTip = "Pindala on allika ühikutes enne mõõtkava kinnitamist.";
    public const string ScaleComputed = "Joonistatud {0} × {1} → päris {2} × {3} mm (mõõtkava ×{4}).";
    public const string ScaleComputedUnknown = "Joonistatud {0} × {1}: mõõtkava ja tegelik laius on määramata – sisesta.";
    public const string ScaleSuggestion = " Soovitus oli: {0}";
    public const string EstimateBanner = "HINNANG · MITTE LÕIKEJOONIS";
    public const string EstimateSize = "HINNANG AINULT KALKULATSIOONIKS: {0} × {1} mm. Ristkülik ei sisalda avasid, sälke ega tegelikku lõikejoont.";
    public const string SelectedSize = "Valitud {0} / {1} kontuuri. Valitud laius allikas: {2}";
    public const string SelectedReal = " → päris {0} mm";
    public const string SelectedTail = ". Roheline = kaasatakse; hall = eemaldatakse.";
    public const string SingleViewChoiceOpen = "Joonisel on mitu sarnast vaadet. Vali vasakult loendist lõigatav vaade enne.";
    public const string SingleConfirm = "Kinnita kontuurid ja mõõtkava.";
    public const string SinglePartialView = "Vaade võib olla katkestatud või osaline. Kontrolli originaali eelvaadet ja märgi „Olen kontrollinud, et joonise vaade on täielik”.";
    public const string SingleEstimateNoResize = "Hinnangulise mudeli mõõtu ei saa muuta. Kontrolli lähtedokumendi tiitelnurga mõõte.";
    public const string SingleEstimateExport = "Hinnanguline mõõdumudel on ainult kalkulatsiooniks. Küsi täielik DXF/laotusjoonis enne lõikefaili salvestamist.";
    public const string SingleSaveFilter = "Puhas DXF (mm)|*.dxf";
    public const string SingleOpenFilter = "Joonised ja pildid|*.dwg;*.dxf;*.pdf;*.svg;*.jpg;*.jpeg;*.png;*.bmp;*.tif;*.tiff;*.webp";
    public const string SingleOtherName = "Vali originaalist erinev failinimi.";
    public const string SingleSaved = "Salvestatud ja kontrollitud DXF: {0} ({1} detaili).";
    public const string SingleSaveFailed = "DXF-i salvestamine ebaõnnestus: {0}";
    public const string SingleConfirmContent = "Kontuurid ja tegelik mõõt on kontrollitud";
    public const string SingleConfirmEstimate = "Kinnitan: see on üksnes hinnanguline ristkülik, mitte lõikejoonis";

    // ─────────────────────────────────────────────────────────────────────────

    /// <summary>The language of the interface ("et" / "en") at the moment of the call: <see cref="LanguageProvider"/> of the host, "et" without one. 2.7.30 (E4): the library has no settings;
    /// Calculaator plugs in its application settings (<c>SharedState.Settings.Language</c>), the cleaner needs none.</summary>
    public static string Language
    {
        get
        {
            try { return LanguageProvider?.Invoke() ?? "et"; }
            catch (Exception) { return "et"; }
        }
    }

    /// <summary>Gives the language of the interface; null = Estonian.</summary>
    public static Func<string?>? LanguageProvider { get; set; }

    /// <summary>Translates an Estonian template into the language (the Estonian template is the key of the translation); null = the template stays as it is, in every language.
    /// Calculaator plugs in <c>UiLanguage.Translate</c> and its English table (<c>UiLanguage.Dwg2727.cs</c>).</summary>
    public static Func<string, string?, string>? Translator { get; set; }

    /// <summary>The template in the language (the Estonian template is the key of the English translation).</summary>
    public static string T(string template, string? language)
    {
        var translator = Translator;
        if (translator == null) return template;
        try { return translator(template, language); }
        catch (Exception) { return template; }
    }

    /// <summary>Translates the template into the language and fills the placeholders (culture-invariant numbers, as the Estonian texts always were).</summary>
    public static string Fmt(string template, string? language, params object?[] args)
        => string.Format(CultureInfo.InvariantCulture, T(template, language), args);

    /// <summary>A number the way the Estonian texts wrote it: <c>0.###</c> in the invariant culture.</summary>
    public static string Number(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>The request file of the Python import engine (<c>ImportTools\worker.py</c>): in English it carries <c>"language": "en"</c>, which makes the warnings and the errors
    /// of the worker English; the Estonian request (and every other language) stays exactly what it was - the worker is Estonian without the key.</summary>
    public static Dictionary<string, object> WorkerRequest(Dictionary<string, object> request, string? language)
        => language == "en" ? new Dictionary<string, object>(request) { ["language"] = "en" } : request;

    /// <summary><see cref="InvalidDataException"/> with the text in the language.</summary>
    public static InvalidDataException Invalid(string template, string? language, params object?[] args) => new(Fmt(template, language, args));

    /// <summary>The message of an exception in the language: the English twin of an exception of Core / Infrastructure (<see cref="BilingualText"/>),
    /// the English text of a locked drawing file, otherwise the message the exception carries (a .NET message is English, a message made by this program is
    /// already in the language it was made in).</summary>
    public static string ExceptionText(Exception ex, string? language)
        => language == "en" && ex is DrawingFileLockedException ? DrawingFileLockedException.MessageEn : BilingualText.Of(ex, language);
}
