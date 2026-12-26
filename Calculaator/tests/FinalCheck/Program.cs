using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using L = FinestSteelCalculator.Core.Models.FinalCheckLevel;
using T = FinestSteelCalculator.Core.Models.FinalCheckTrigger;

// Lõppkontroll (2.7.16, otsus D7, spetsifikatsiooni ptk 5): reeglid REQ ja H1–H24 (iga reegli positiivne juhtum – üks väli
// muudetud → just see kood ja tase – ning negatiivne juhtum piiril), päästikust sõltuv tase (H2, H7, sh ExportExcel),
// H16 viga vs hoiatus suurima lehe järgi, järjestus, teated kahes keeles, sõrmejälg (stabiilne, muutub iga välja muutusel,
// ei sõltu ridade järjekorrast, keelest, kliendist ega kultuurist), vaigistuse võti, avamise poliitika (režiimid, vaigistus,
// väljundpäästikud, Manual), CanConfirm/Confirm, FinalCheckHooks ja DTO leping. Ainult Core, ilma failide ja WPF-ita.
// dotnet run -c Release --project tests\FinalCheck

Console.OutputEncoding = Encoding.UTF8;
CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("et-EE"); // komakohaga keel: sõrmejälg ja võti peavad olema invariantsed
int passed = 0;
void Check(bool condition, string name) { if (!condition) throw new Exception("FAIL: " + name); Console.WriteLine("PASS: " + name); passed++; }

var seen = new List<FinalCheckIssue>(); // kõik testides tekkinud leiud → teadete kontroll lõpus
IReadOnlyList<FinalCheckIssue> Eval(FinalCheckInput input) { var issues = FinalCheck.Evaluate(input); seen.AddRange(issues); return issues; }
string Codes(IReadOnlyList<FinalCheckIssue> issues) => issues.Count == 0 ? "–" : string.Join(", ", issues.Select(i => $"{i.Code}:{i.Level}"));
var allTriggers = Enum.GetValues<T>();
var outputTriggers = new[] { T.ExportXlsx, T.ExportExcel, T.ExportPdf, T.ExportDxf, T.ExportXml, T.QuoteSave };
var now = new DateTime(2026, 9, 29, 12, 0, 0, DateTimeKind.Local);

// Baassisend „korras töö”: disc, must teras S355J2+N 5 mm, LTT esimene, 3 rida LTT ajaga, nest 2 lehte – kõik reeglid vaiki.
FinalCheckRow Row(string id, string name) => new()
{
    RowId = id, Name = name, Quantity = 4, ThicknessMm = 5, MaterialKey = "must_teras__5__s355",
    WidthMm = 400, HeightMm = 200, WeightKgPerPiece = 3.1, CutTimeMin = 1.0, LegacyCutTimeMin = 1.1,
    SourceKind = "ltt", PartClassId = "P1",
};
FinalCheckInput Base(T trigger = T.Calculate) => new()
{
    Trigger = trigger, Language = "et", ClientName = "Klient OÜ",
    MachineId = "disc", MachineCode = "DISCL1", MachineVendor = "TRUMPF",
    MachineBedWidthMm = 3000, MachineBedHeightMm = 1500, MaxSheetWidthMm = 3000, MaxSheetHeightMm = 1500,
    SourceOrder = new[] { "ltt", "calibration", "rules" }, CutTimeSourceMode = "auto", CutTimeProfile = "2.7.16",
    SelectedMaterialKey = "must_teras__5__s355", SelectedMaterialName = "5,0 S355J2+N", SelectedMaterialFamily = "must_teras",
    SelectedMaterialFound = true, SelectedThicknessMm = 5, SelectedMaterialThicknessMm = 5,
    SelectedGas = "", UsedGasesText = "O2",
    Rows = new List<FinalCheckRow> { Row("r1", "Kronstein A"), Row("r2", "Plaat B"), Row("r3", "Ribi C") },
    Nest = new FinalCheckNest { PhysicalSheets = 2, Partial = false, MachineId = "disc", ThicknessMm = 5 },
    HumanFactor = new FinalCheckHumanFactor(),
    LttTimeCorrectionPct = 100, ActivityFactorScalesTime = false,
    ShowLegacyTime = true, LegacyDiffInfoPct = 30,
    MachineTimeFieldsHash = "M1", HumanFactorFileHash = "HF1",
};
List<FinalCheckRow> Rows(FinalCheckInput input) => (List<FinalCheckRow>)input.Rows;
FinalCheckInput With(Action<FinalCheckInput> change, T trigger = T.Calculate) { var input = Base(trigger); change(input); return input; }

// Üks väli muudetud → just see kood ja tase (tagastab leiu edasisteks kontrollideks).
FinalCheckIssue Only(string name, string code, L level, Action<FinalCheckInput> change, T trigger = T.Calculate)
{
    var issues = Eval(With(change, trigger));
    Check(issues.Count == 1 && issues[0].Code == code && issues[0].Level == level, $"{name} → {code} {level} (saadi {Codes(issues)})");
    return issues[0];
}
// Piiril või välja lülitatud → ükski reegel ei käivitu.
void None(string name, Action<FinalCheckInput> change, T trigger = T.Calculate)
{
    var issues = Eval(With(change, trigger));
    Check(issues.Count == 0, $"{name} → ei käivitu (saadi {Codes(issues)})");
}

// ── 1. Baassisend ─────────────────────────────────────────────────────────
Check(Eval(Base()).Count == 0, "baassisend „korras töö”: Evaluate tühi");
Check(allTriggers.All(t => Eval(Base(t)).Count == 0), "baassisend on tühi kõigil 10 päästikul");
Check(Codes(Eval(new FinalCheckInput())) == "REQ:Error", "vaikimisi sisend (midagi valimata): ainult REQ viga");
Check(Eval(new FinalCheckInput { Rows = null!, SourceOrder = null!, Require = null!, HumanFactor = null!, MachineId = "disc", SelectedMaterialKey = "x", SelectedMaterialFound = true, SelectedThicknessMm = 2 }).Count == 0,
    "null-kogumid (Rows, SourceOrder, Require, HumanFactor) ei viska; Require null = material + thickness + machine");
bool threw = false;
try { FinalCheck.Evaluate(null!); } catch (ArgumentNullException) { threw = true; }
Check(threw, "Evaluate(null) → ArgumentNullException");

// ── 2. REQ: materjal ja paksus (viga kõigil päästikutel) ──────────────────
Only("REQ: materjal valimata", "REQ", L.Error, i => i.SelectedMaterialKey = "");
var reqNotFound = Only("REQ: materjalikirjet ei leitud", "REQ", L.Error, i => i.SelectedMaterialFound = false);
Check(reqNotFound.Message.Contains("must_teras__5__s355") && reqNotFound.MessageEn.Contains("not found"), "REQ: leidmata kirje teade nimetab võtme");
Only("REQ: paksus valimata (null)", "REQ", L.Error, i => i.SelectedThicknessMm = null);
Only("REQ: paksus 0", "REQ", L.Error, i => i.SelectedThicknessMm = 0);
Only("REQ: paksus negatiivne", "REQ", L.Error, i => i.SelectedThicknessMm = -2);
Only("REQ: paksus NaN", "REQ", L.Error, i => i.SelectedThicknessMm = double.NaN);
Check(allTriggers.All(t => Codes(Eval(With(i => i.SelectedMaterialKey = "", t))) == "REQ:Error")
      && allTriggers.All(t => Codes(Eval(With(i => i.SelectedThicknessMm = null, t))) == "REQ:Error"),
    "REQ on viga kõigil päästikutel (materjal ja paksus)");
var reqBoth = Eval(With(i => { i.SelectedMaterialKey = ""; i.SelectedThicknessMm = null; }));
Check(reqBoth.Count == 1 && reqBoth[0].Message.Contains("materjal") && reqBoth[0].Message.Contains("paksus")
      && reqBoth[0].MessageEn.Contains("material") && reqBoth[0].MessageEn.Contains("thickness") && reqBoth[0].RowIds.Count == 0,
    "REQ: materjal ja paksus puuduvad → üks kirje, teade nimetab mõlemad");
// Materjal ja paksus on alati kohustuslikud (D7 „vähemalt materjal ja paksus”, ptk 4.2 „kahte esimest eemaldada ei saa”):
// käsitsi muudetud human_factor.json require ei lülita neid välja.
Only("REQ: require ilma materjalita, materjal valimata → ikkagi viga", "REQ", L.Error, i => { i.Require = new[] { "thickness" }; i.SelectedMaterialKey = ""; });
Only("REQ: require tühi, paksus valimata → ikkagi viga", "REQ", L.Error, i => { i.Require = Array.Empty<string>(); i.SelectedThicknessMm = null; });
var reqOnlyMachine = Only("REQ: require [machine], materjal valimata ja masin tühi", "REQ", L.Error,
    i => { i.Require = new[] { "machine" }; i.SelectedMaterialKey = ""; i.MachineId = ""; });
Check(reqOnlyMachine.Message.Contains("materjal") && reqOnlyMachine.Message.Contains("masin"), "REQ: require [machine] → materjal (alati) ja masin (valik) samas kirjes");
None("REQ: require tühi, materjal ja paksus valitud", i => i.Require = Array.Empty<string>());
None("REQ: require tõstutundetu ja tühikutega, kõik valitud", i => i.Require = new[] { " MATERIAL ", "Thickness" });
Only("REQ: valikuline „machine”, masin valimata", "REQ", L.Error, i => { i.Require = new[] { "material", "thickness", "machine" }; i.MachineId = ""; });
Only("REQ: masin on alati kohustuslik", "REQ", L.Error, i => i.MachineId = "");
Only("REQ: valikuline „gas”, gaas automaatne", "REQ", L.Error, i => i.Require = new[] { "material", "thickness", "gas" });
var reqQty = Only("REQ: valikuline „quantity”, kogus 0", "REQ", L.Error, i => { i.Require = new[] { "material", "thickness", "quantity" }; Rows(i)[1].Quantity = 0; });
Check(reqQty.RowIds.SequenceEqual(new[] { "r2" }) && reqQty.Message.Contains("Plaat B"), "REQ quantity: RowIds = kogusega 0 rida, teade nimetab rea");

// 2.7.28: programm ei vali paksust ise, seega rida võib olla paksuseta (0): see on REQ viga RowIds-iga, ka siis kui paksus on valitud.
var reqRowT = Only("REQ: paksus valitud, aga rida 2 on paksuseta (0)", "REQ", L.Error, i => Rows(i)[1].ThicknessMm = 0);
Check(reqRowT.RowIds.SequenceEqual(new[] { "r2" }) && reqRowT.Message.Contains("paksus") && reqRowT.Message.Contains("Plaat B") && reqRowT.MessageEn.Contains("thickness") && reqRowT.MessageEn.Contains("Plaat B"),
    "REQ paksus: RowIds = paksuseta rida, teade nimetab paksuse ja rea (eesti ja inglise)");
var reqRowsT = Only("REQ: kaks rida paksuseta (0 ja negatiivne)", "REQ", L.Error, i => { Rows(i)[0].ThicknessMm = 0; Rows(i)[2].ThicknessMm = -1; });
Check(reqRowsT.RowIds.SequenceEqual(new[] { "r1", "r3" }) && reqRowsT.Message.Contains("2 rida"), "REQ paksus: mitu paksuseta rida, RowIds r1 ja r3");
Only("REQ: rea paksus NaN", "REQ", L.Error, i => Rows(i)[0].ThicknessMm = double.NaN);
var reqSelAndRow = Only("REQ: paksus valimata JA rida paksuseta, üks kirje", "REQ", L.Error, i => { i.SelectedThicknessMm = null; Rows(i)[0].ThicknessMm = 0; });
Check(reqSelAndRow.RowIds.SequenceEqual(new[] { "r1" }) && reqSelAndRow.Message.Contains("paksus"), "REQ paksus: valik puudub ja rida paksuseta → üks kirje, RowIds = rida");
Check(allTriggers.All(t => Codes(Eval(With(i => Rows(i)[1].ThicknessMm = 0, t))) == "REQ:Error"), "REQ paksuseta rida on viga kõigil päästikutel (SkipFinalCheckPrompt-i ei vaadata, Core ei tunne seda seadet)");
Only("REQ: require ilma paksuseta, paksuseta rida → ikkagi viga", "REQ", L.Error, i => { i.Require = new[] { "material" }; Rows(i)[1].ThicknessMm = 0; });
// Paksuseta rida ei anna lisaks H1 ega H4 hoiatust (üks viga on selgem kui kolm).
var rowNoT = Only("REQ: paksuseta rida detaili enda paksusega 5 – H1 ja H4 vaikivad", "REQ", L.Error, i => { Rows(i)[1].ThicknessMm = 0; Rows(i)[1].SourceThicknessMm = 5; });
Check(rowNoT.RowIds.SequenceEqual(new[] { "r2" }), "REQ paksus: H1 ja H4 ei dubleeri paksuseta rida");
// H4 DXF-il: detaili enda paksust ei ole (varem tuli vale 3), seega ei hoiata; failinime paksus erineb → hoiatab.
None("H4: DXF-rida ilma detaili enda paksuseta (SourceThicknessMm puudub) ei hoiata", i => { Rows(i)[1].SourceThicknessMm = null; Rows(i)[1].ThicknessMm = 5; });
Only("H4: failinimest saadud paksus 8 vs rida 5 hoiatab", "H4", L.Warning, i => Rows(i)[1].SourceThicknessMm = 8);

// ── 3. H1: rea paksus ≠ valitud (0,001 mm) ────────────────────────────────
None("H1: rida 5,0 vs valitud 5,0005", i => i.SelectedThicknessMm = 5.0005);
None("H1: piir 0,001 mm (rida 5,001)", i => Rows(i)[0].ThicknessMm = 5.001);
var h1 = Only("H1: rida 5,1 vs valitud 5", "H1", L.Warning, i => Rows(i)[1].ThicknessMm = 5.1);
Check(h1.RowIds.SequenceEqual(new[] { "r2" }) && h1.Message.Contains("5,1 mm") && h1.MessageEn.Contains("5.1 mm") && h1.Message.Contains("1 rida – Plaat B"),
    "H1: RowIds = r2, teade: eesti koma (5,1 mm), inglise punkt (5.1 mm), „1 rida – Plaat B”");

// ── 4. H2: materjalikirje paksus ≠ valitud (viga Monitori/pakkumise väljundis) ──
foreach (var (t, level) in new[] { (T.Calculate, L.Warning), (T.SendToNesting, L.Warning), (T.BuildNest, L.Warning), (T.ExportXlsx, L.Error),
             (T.ExportExcel, L.Error), (T.ExportXml, L.Error), (T.QuoteSave, L.Error), (T.ExportPdf, L.Warning), (T.ExportDxf, L.Warning), (T.Manual, L.Warning) })
    Only($"H2 päästikul {t}", "H2", level, i => i.SelectedMaterialThicknessMm = 4, t);
None("H2: kirje paksus 5,0005 (tolerants)", i => i.SelectedMaterialThicknessMm = 5.0005);
None("H2: kirje paksus teadmata (null)", i => i.SelectedMaterialThicknessMm = null);

// ── 5. H3: BOX-materjali vaste puudub ─────────────────────────────────────
var h3 = Only("H3: BOX-materjal puudub", "H3", L.Error, i => Rows(i)[2].BoxMaterialMissing = true);
Check(h3.RowIds.SequenceEqual(new[] { "r3" }), "H3: RowIds = r3");

// ── 6. H4: detaili enda paksus ≠ rea paksus (0,05 mm) ─────────────────────
Only("H4: detail 5,06 vs rida 5", "H4", L.Warning, i => Rows(i)[0].SourceThicknessMm = 5.06);
Only("H4: detail 4 vs rida 5", "H4", L.Warning, i => Rows(i)[0].SourceThicknessMm = 4);
None("H4: piir 5,05", i => Rows(i)[0].SourceThicknessMm = 5.05);
None("H4: piir 4,95", i => Rows(i)[0].SourceThicknessMm = 4.95);
None("H4: 0 = teadmata", i => Rows(i)[0].SourceThicknessMm = 0);

// ── 7. H5: LTT rida/torge puudub, ainult kui "ltt" on järjekorras esimene ──
Only("H5: LTT esimene, LTT rida puudub", "H5", L.Warning, i => Rows(i)[0].LttRowMissing = true);
Only("H5: LTT esimene, torkeaeg puudub", "H5", L.Warning, i => Rows(i)[0].PierceMissing = true);
Check(Codes(Eval(With(i => Rows(i)[0].SourceKind = "nearest_layer"))) == "H5:Warning, H22:Warning", "H5: LTT esimene + lähim kiht → H5 ja H22");
Check(Codes(Eval(With(i => Rows(i)[0].SourceKind = "rules"))) == "H5:Warning, H21:Warning", "H5: LTT esimene + reeglid → H5 ja H21");
Check(Codes(Eval(With(i => { i.SourceOrder = new[] { "LTT", "rules" }; Rows(i)[0].PierceMissing = true; }))) == "H5:Warning", "H5: järjekorra esimene „LTT” tõstutundetu");
None("H5: järjekord calibration,bysoft_par,rules + LTT rida ja torge puuduvad", i => { i.SourceOrder = new[] { "calibration", "bysoft_par", "rules" }; Rows(i)[0].LttRowMissing = true; Rows(i)[0].PierceMissing = true; });
None("H5: järjekord tühi + LTT rida puudub", i => { i.SourceOrder = Array.Empty<string>(); Rows(i)[0].LttRowMissing = true; });
Only("H5 ei, H21 jah: järjekord [calibration, bysoft_par, rules] ja SourceKind rules", "H21", L.Warning,
    i => { i.SourceOrder = new[] { "calibration", "bysoft_par", "rules" }; Rows(i)[0].SourceKind = "rules"; });

// ── 8. H6: DXF ühik kinnitamata (viga) / tollid (hoiatus) ─────────────────
Only("H6: ühik kinnitamata", "H6", L.Error, i => Rows(i)[0].DxfUnitsUnconfirmed = true);
Only("H6: tollid", "H6", L.Warning, i => Rows(i)[0].DxfInches = true);
Only("H6: tollid ja kinnitamata samal real → ainult viga", "H6", L.Error, i => { Rows(i)[0].DxfInches = true; Rows(i)[0].DxfUnitsUnconfirmed = true; });
var h6Both = Eval(With(i => { Rows(i)[0].DxfUnitsUnconfirmed = true; Rows(i)[1].DxfInches = true; }));
Check(Codes(h6Both) == "H6:Error, H6:Warning" && h6Both[0].RowIds.SequenceEqual(new[] { "r1" }) && h6Both[1].RowIds.SequenceEqual(new[] { "r2" }),
    "H6: eri ridadel → üks vea- ja üks hoiatuskirje (viga ees)");

// ── 9. H7: hinnanguline PDF-mudel (viga XLSX, Kalkulatsiooni Excel, XML) ──
foreach (var (t, level) in new[] { (T.Calculate, L.Warning), (T.SendToNesting, L.Warning), (T.BuildNest, L.Warning), (T.ExportXlsx, L.Error),
             (T.ExportExcel, L.Error), (T.ExportXml, L.Error), (T.QuoteSave, L.Warning), (T.ExportPdf, L.Warning), (T.ExportDxf, L.Warning), (T.Manual, L.Warning) })
    Only($"H7 päästikul {t}", "H7", level, i => Rows(i)[0].EstimateOnly = true, t);

// ── 10. H8, H9, H10 ───────────────────────────────────────────────────────
Only("H8: LTT kontuurideta hinnang", "H8", L.Info, i => Rows(i)[0].LttEstimatedContours = true);
Only("H9: blokeeriv impordiviga", "H9", L.Error, i => Rows(i)[1].ImportBlocked = true);
Only("H10: osaline nest", "H10", L.Warning, i => i.Nest!.Partial = true);
None("H10/H11: nestimata (Nest null)", i => i.Nest = null);

// ── 11. H11: nest teise masina või paksusega ──────────────────────────────
Only("H11: nest laser1, valitud disc", "H11", L.Warning, i => i.Nest!.MachineId = "laser1");
var h11 = Only("H11: nest 6 mm, valitud 5 mm", "H11", L.Warning, i => i.Nest!.ThicknessMm = 6);
Check(h11.Message.Contains("6 mm") && h11.Message.Contains("5 mm"), "H11: teade nimetab nesti ja valitud paksuse");
None("H11: nesti masin „DISC” (tõstutundetu)", i => i.Nest!.MachineId = "DISC");
None("H11: nesti paksus 5,0005 (tolerants)", i => i.Nest!.ThicknessMm = 5.0005);
None("H11: nesti masin ja paksus teadmata", i => { i.Nest!.MachineId = ""; i.Nest.ThicknessMm = null; });

// ── 12. H12, H13, H14, H15 ────────────────────────────────────────────────
var h12 = Only("H12: LTT korrektsioon 90 %", "H12", L.Info, i => i.LttTimeCorrectionPct = 90);
Check(h12.Message.Contains("90 %"), "H12: teade nimetab 90 %");
Only("H12: aktiivsusfaktor skaleerib aega", "H12", L.Info, i => i.ActivityFactorScalesTime = true);
None("H12: korrektsioon 100,0000001 % (tolerants)", i => i.LttTimeCorrectionPct = 100.0000001);
// Sama tingimus mis MachineConfig.LttTimeCorrectionFactor (≤ 0 → 1,0) ja PricingService.TimeCorrectionWarning (0 < aktiivsus < 100).
None("H12: korrektsioon 0 % = korrektsioonita (LttTimeCorrectionFactor 1,0)", i => i.LttTimeCorrectionPct = 0);
None("H12: korrektsioon negatiivne = korrektsioonita", i => i.LttTimeCorrectionPct = -5);
None("H12: korrektsioon NaN = korrektsioonita", i => i.LttTimeCorrectionPct = double.NaN);
None("H12: lüliti sees, masina aktiivsus 100 % → ei skaleeri", i => { i.ActivityFactorScalesTime = true; i.MachineActivityFactorPct = 100; });
None("H12: lüliti sees, masina aktiivsus 0 % → ei skaleeri", i => { i.ActivityFactorScalesTime = true; i.MachineActivityFactorPct = 0; });
None("H12: lüliti väljas, masina aktiivsus 50 %", i => i.MachineActivityFactorPct = 50);
var h12act = Only("H12: lüliti sees, masina aktiivsus 50 %", "H12", L.Info, i => { i.ActivityFactorScalesTime = true; i.MachineActivityFactorPct = 50; });
Check(h12act.Message.Contains("aktiivsusfaktor 50 %") && h12act.MessageEn.Contains("activity factor 50 %"), "H12: teade nimetab masina aktiivsuse 50 %");
Only("H12: lüliti sees, aktiivsus teadmata (null) → lüliti on efektiivne väärtus", "H12", L.Info, i => { i.ActivityFactorScalesTime = true; i.MachineActivityFactorPct = null; });
Only("H13: inimfaktor kinnitamata", "H13", L.Info, i => i.HumanFactor.Unconfirmed = true);
Only("H13: masin legacy-režiimis", "H13", L.Info, i => i.HumanFactor.LegacyMachine = true);
var h14 = Only("H14: käsitsi gaas ei sobi", "H14", L.Warning, i => { i.SelectedGas = "N2"; Rows(i)[0].GasMismatch = true; });
Check(h14.Message.Contains("N2") && h14.Message.Contains("O2"), "H14: teade nimetab valitud (N2) ja kasutatud (O2) gaasi");
Only("H15: materjali hind puudub", "H15", L.Warning, i => Rows(i)[2].PriceMissing = true);
var h25 = Only("H25: vasel terase tihedus", "H25", L.Warning, i => Rows(i)[1].DensityDoubt = (7.85, 8.93));
Check(h25.Message.Contains("tabelis 7,85, peaks olema 8,93 g/cm³") && h25.MessageEn.Contains("table 7.85, should be 8.93 g/cm³"), "H25: teates on tabeli ja õige tihedus");

// ── 13. H16: laud ja suurim teadaolev leht ────────────────────────────────
void Size(FinalCheckInput i, int row, double w, double h) { Rows(i)[row].WidthMm = w; Rows(i)[row].HeightMm = h; }
var h16e = Only("H16: laud 3000×1500, suurim leht teadmata, detail 3100×100", "H16", L.Error, i => { i.MaxSheetWidthMm = 0; i.MaxSheetHeightMm = 0; Size(i, 0, 3100, 100); });
Check(h16e.Message.Contains("3000×1500 mm") && h16e.Message.Contains("3100×100 mm") && h16e.RowIds.SequenceEqual(new[] { "r1" }), "H16 viga: teade nimetab laua ja detaili mõõdud");
None("H16: 1400×2900 mahub pööratult lauale 3000×1500", i => { i.MaxSheetWidthMm = 0; i.MaxSheetHeightMm = 0; Size(i, 0, 1400, 2900); });
None("H16: detail täpselt 3000×1500", i => Size(i, 0, 3000, 1500));
var h16w = Only("H16: laud 3000×1500, suurim leht 6000×2000, detail 4000×500 → hoiatus (mitte viga)", "H16", L.Warning,
    i => { i.MaxSheetWidthMm = 6000; i.MaxSheetHeightMm = 2000; Size(i, 0, 4000, 500); });
Check(h16w.Message.Contains("6000×2000 mm") && h16w.Message.Contains("kontrolli valitud lehemõõtu ja masina tööala"),
    "H16 hoiatus: teade näitab kontrollitud lehte ning palub kontrollida lehemõõtu ja tööala");
Only("H16: laud 3000×1500, suurim leht 6000×2000, detail 6100×500 → viga", "H16", L.Error, i => { i.MaxSheetWidthMm = 6000; i.MaxSheetHeightMm = 2000; Size(i, 0, 6100, 500); });
Only("H16: laud 3000×1500, suurim leht 6000×2000, detail 1900×5000 mahub pööratult lehele → hoiatus", "H16", L.Warning, i => { i.MaxSheetWidthMm = 6000; i.MaxSheetHeightMm = 2000; Size(i, 0, 1900, 5000); });
Only("H16: laud teadmata, suurim leht 6000×2000, detail 6100×500 → viga", "H16", L.Error, i => { i.MachineBedWidthMm = 0; i.MachineBedHeightMm = 0; i.MaxSheetWidthMm = 6000; i.MaxSheetHeightMm = 2000; Size(i, 0, 6100, 500); });
Only("H16: detail mahub lauale, aga mitte väiksemale suurimale lehele 2500×1250 → hoiatus", "H16", L.Warning, i => { i.MaxSheetWidthMm = 2500; i.MaxSheetHeightMm = 1250; Size(i, 0, 2800, 100); });
Only("H16: JobTime DoesNotFitSheet (k_i = 0) → hoiatus", "H16", L.Warning, i => Rows(i)[0].DoesNotFitSheet = true);
None("H16: laud ja leht teadmata → mõõte ei hinnata", i => { i.MachineBedWidthMm = 0; i.MachineBedHeightMm = 0; i.MaxSheetWidthMm = 0; i.MaxSheetHeightMm = 0; Size(i, 0, 9000, 9000); });
None("H16: detaili mõõdud teadmata (0)", i => Size(i, 0, 0, 0));
var h16Both = Eval(With(i => { i.MaxSheetWidthMm = 6000; i.MaxSheetHeightMm = 2000; Size(i, 0, 6100, 500); Size(i, 2, 4000, 500); }));
Check(Codes(h16Both) == "H16:Error, H16:Warning" && h16Both[0].RowIds.SequenceEqual(new[] { "r1" }) && h16Both[1].RowIds.SequenceEqual(new[] { "r3" }),
    "H16: viga ja hoiatus eri ridadel → kaks kirjet (viga ees)");

// ── 14. H17: rasked detailid ──────────────────────────────────────────────
var h17 = Only("H17: 4 detaili klassis ≥ P3, +12,5 min", "H17", L.Info,
    i => { i.HumanFactor.HeavyPartsCount = 4; i.HumanFactor.HeavyExtraMin = 12.5; Rows(i)[2].PartClassId = "P4"; Rows(i)[1].PartClassId = "P2"; });
Check(h17.Message.Contains("4 detaili vajab 2 inimest või tõstukit") && h17.Message.Contains("+12,5 min") && h17.MessageEn.Contains("+12.5 min")
      && h17.RowIds.SequenceEqual(new[] { "r3" }), "H17: „N detaili vajab 2 inimest või tõstukit, +X min”, RowIds = P4 rida (P2 mitte)");
var h17p2 = Only("H17: heavy_part_warn_class P2", "H17", L.Info,
    i => { i.HeavyPartWarnClass = "P2"; i.HumanFactor.HeavyPartsCount = 1; Rows(i)[1].PartClassId = "P2"; });
Check(h17p2.RowIds.SequenceEqual(new[] { "r2" }) && h17p2.Message.StartsWith("1 detail vajab"), "H17: klassipiir P2 ja ainsus „1 detail vajab”");
None("H17: HeavyPartsCount 0 (ka P4 real)", i => Rows(i)[2].PartClassId = "P4");

// ── 15. H18, H19 ──────────────────────────────────────────────────────────
var h18 = Only("H18: LTT kontrollimata", "H18", L.Warning, i => Rows(i)[0].LttUnverified = true);
Check(h18.Message.Contains("LTT kontrollimata"), "H18: teade sisaldab „LTT kontrollimata”");
var h19 = Only("H19: madala täpsusega kiht", "H19", L.Info, i => { Rows(i)[0].LowAccuracy = true; Rows(i)[0].LowAccuracyText = "MdAPE 31 %"; });
Check(h19.Message.Contains("MdAPE 31 %") && h19.MessageEn.Contains("MdAPE 31 %"), "H19: teade sisaldab LowAccuracyText-i");
None("H19: tekst ilma liputa", i => Rows(i)[0].LowAccuracyText = "MdAPE 31 %");

// ── 16. H20: allika materjal ≠ valitud (mark ega perekond) ────────────────
var h20 = Only("H20: allikas „AISI 304”, valitud S355J2+N (must teras)", "H20", L.Warning, i => Rows(i)[0].SourceMaterialText = "AISI 304");
Check(h20.Message.Contains("AISI 304") && h20.Message.Contains("S355J2+N"), "H20: teade nimetab allika ja valitud margi (tuletatud nimest „5,0 S355J2+N”)");
None("H20: allikas „s355 j2+n” (tõstutundetu, tühikud)", i => Rows(i)[0].SourceMaterialText = "s355 j2+n");
None("H20: allikas „BOX: S355J2+N 5mm”", i => Rows(i)[0].SourceMaterialText = "BOX: S355J2+N 5mm");
None("H20: allikas „S355” (margi põhitähis terve sõnana)", i => Rows(i)[0].SourceMaterialText = "S355");
Only("H20: allikas „S355 kliendi” (lisasõna, mida margis pole – voor 2)", "H20", L.Warning, i => Rows(i)[0].SourceMaterialText = "S355 kliendi");
Only("H20: allikas „S35” ≠ S355 (margi alamsõne ei sobi)", "H20", L.Warning, i => Rows(i)[0].SourceMaterialText = "S35");
Only("H20: allikas „355” ≠ S355 (ilma tähiseta number)", "H20", L.Warning, i => Rows(i)[0].SourceMaterialText = "355");
Only("H20: allikas „S3550” ≠ S355 (pikem tähis)", "H20", L.Warning, i => Rows(i)[0].SourceMaterialText = "S3550");
// Roostevaba EN1.4301 2B (materials.json mark): osaline number sobib ainult tervena.
void Ss(FinalCheckInput i) { i.SelectedMaterialKey = "roostevaba__5__en14301_2b"; i.SelectedMaterialName = "5,0 EN1.4301 2B"; i.SelectedMaterialFamily = "roostevaba"; }
Only("H20: allikas „430” (AISI 430, teine teras) vs EN1.4301 2B", "H20", L.Warning, i => { Ss(i); Rows(i)[0].SourceMaterialText = "430"; });
Only("H20: allikas „301” vs EN1.4301 2B", "H20", L.Warning, i => { Ss(i); Rows(i)[0].SourceMaterialText = "301"; });
Only("H20: allikas „4301” vs EN1.4301 2B (numbri osa)", "H20", L.Warning, i => { Ss(i); Rows(i)[0].SourceMaterialText = "4301"; });
Only("H20: allikas „AISI 304” vs EN1.4301 2B (aliaseid ei tunta)", "H20", L.Warning, i => { Ss(i); Rows(i)[0].SourceMaterialText = "AISI 304"; });
None("H20: allikas „1.4301” vs EN1.4301 2B (EN-tähiseta number)", i => { Ss(i); Rows(i)[0].SourceMaterialText = "1.4301"; });
None("H20: allikas „EN 1.4301” vs EN1.4301 2B", i => { Ss(i); Rows(i)[0].SourceMaterialText = "EN 1.4301"; });
Only("H20: allikas „1,4301 4N” vs EN1.4301 2B (teine pind = teine mark – voor 2)", "H20", L.Warning, i => { Ss(i); Rows(i)[0].SourceMaterialText = "1,4301 4N"; });
None("H20: allikas „1.4301 2B” vs EN1.4301 2B (EN-ita kogu mark)", i => { Ss(i); Rows(i)[0].SourceMaterialText = "1.4301 2B"; });
None("H20: allikas „BOX 1.4301 2B kilega” vs EN1.4301 2B (EN-ita mark tervete sõnadena)", i => { Ss(i); Rows(i)[0].SourceMaterialText = "BOX 1.4301 2B kilega"; });
None("H20: allikas „EN1.4301 2B” vs mark „EN1.4301 2B Kilega” (margi algusosa)",
    i => { Ss(i); i.SelectedMaterialMark = "EN1.4301 2B Kilega"; Rows(i)[0].SourceMaterialText = "EN1.4301 2B"; });
None("H20: allikas „Roostevaba” (perekond)", i => { Ss(i); Rows(i)[0].SourceMaterialText = "Roostevaba"; });
Only("H20: allikas „Messing” vs mark „Messing CW508L” (ainult tähtedega algus ei ole võti – voor 2)", "H20", L.Warning,
    i => { i.SelectedMaterialMark = "Messing CW508L"; i.SelectedMaterialFamily = "eri"; Rows(i)[0].SourceMaterialText = "Messing"; });
None("H20: allikas „messing cw508l” vs mark „Messing CW508L”",
    i => { i.SelectedMaterialMark = "Messing CW508L"; i.SelectedMaterialFamily = "eri"; Rows(i)[0].SourceMaterialText = "messing cw508l"; });
None("H20: allikas „CW508L” vs mark „CW508L (messing)” (algusosa tähe ja numbriga)",
    i => { i.SelectedMaterialMark = "CW508L (messing)"; i.SelectedMaterialFamily = "eri"; Rows(i)[0].SourceMaterialText = "CW508L"; });
Only("H20: allikas „S355 eritellimus” vs perekond „eri” (perekond ainult terve sõnana – voor 2)", "H20", L.Warning,
    i => { i.SelectedMaterialMark = "Messing CW508L"; i.SelectedMaterialFamily = "eri"; Rows(i)[0].SourceMaterialText = "S355 eritellimus"; });
None("H20: allikas „ERI” vs perekond „eri” (terve sõna)",
    i => { i.SelectedMaterialMark = "Messing CW508L"; i.SelectedMaterialFamily = "eri"; Rows(i)[0].SourceMaterialText = "ERI"; });
// Voor 2: sama eesliitega naabermargid (materials.json-is eraldi margid) annavad hoiatuse.
foreach (var src in new[] { "S355MC", "S355N", "S355 MC", "S355J2H", "S355 J2+AR" })
    Only($"H20: allikas „{src}” vs S355J2+N (naabermark)", "H20", L.Warning, i => Rows(i)[0].SourceMaterialText = src);
None("H20: allikas „S355J2” vs S355J2+N (margi algusosa kuni +-ni)", i => Rows(i)[0].SourceMaterialText = "S355J2");
None("H20: allikas „S355 J2” vs S355J2+N", i => Rows(i)[0].SourceMaterialText = "S355 J2");
None("H20: allikas „S355J2+N+Z” vs S355J2+N (kogu mark tervete sõnadena)", i => Rows(i)[0].SourceMaterialText = "S355J2+N+Z");
void Mark(FinalCheckInput i, string mark, string family, string source) { i.SelectedMaterialMark = mark; i.SelectedMaterialFamily = family; Rows(i)[0].SourceMaterialText = source; }
foreach (var (mark, family, src) in new[]
{
    ("S235JR", "must_teras", "S235J2"), ("S235 JR", "must_teras", "S235 J2+N"), ("S420 MC", "must_teras", "S420 ML"),
    ("S460 M", "must_teras", "S460 ML"), ("S460 M", "must_teras", "S460MC"), ("S355", "must_teras", "S355MC"), ("S355MC", "must_teras", "S355J2"),
    ("Domex 500MC", "must_teras", "Domex 355MC"), ("Domex 500MC", "must_teras", "DOMEX 700"), ("Domex 500MC", "must_teras", "Domex"),
    ("DOMEX355 MCD", "must_teras", "DOMEX355 MC"), ("Strenx 700", "must_teras", "Strenx 900"), ("CORTEN B", "must_teras", "Corten A"),
    ("CORTEN B", "must_teras", "Corten"), ("SSAB Laser 355MC Plus", "must_teras", "SSAB Domex 700"),
    ("SSAB Laser 355MC Plus", "must_teras", "LASER 355ML"), ("kliendi Ramax", "roostevaba", "kliendi S355"),
    ("kliendi Ramax", "roostevaba", "kliendi"), ("HARDOX HiAce", "must_teras", "Hardox 400"), ("DX51D+Z275", "must_teras", "DX51D+Z275MAC"),
})
    Only($"H20: allikas „{src}” vs mark „{mark}” (naabermark / bränd)", "H20", L.Warning, i => Mark(i, mark, family, src));
foreach (var (mark, family, src) in new[]
{
    ("Domex 500MC", "must_teras", "Domex 500MC"), ("Domex 500MC", "must_teras", "DOMEX500 MC"), ("Domex 500MC", "must_teras", "Domex 500"),
    ("S460 M", "must_teras", "S460M"), ("S420 MC", "must_teras", "S420"), ("S355", "must_teras", "S355"), ("S355MC", "must_teras", "S355 MC"),
    ("Strenx 700", "must_teras", "STRENX700"), ("CORTEN B", "must_teras", "Corten B"), ("DX51D+Z275", "must_teras", "DX51D"),
    ("S355 J2+N / 5600x2500 formaat", "must_teras", "S355J2+N"), ("Vedruteras EN1.4310", "eri", "1.4310"),
})
    None($"H20: allikas „{src}” vs mark „{mark}”", i => Mark(i, mark, family, src));
Only("H20: allikas „Mess” vs mark „Messing CW508L”", "H20", L.Warning,
    i => { i.SelectedMaterialMark = "Messing CW508L"; i.SelectedMaterialFamily = "eri"; Rows(i)[0].SourceMaterialText = "Mess"; });
None("H20: allikas „AW5754” vs mark „(9,5) AW5754 rihvel”",
    i => { i.SelectedMaterialMark = "(9,5) AW5754 rihvel"; i.SelectedMaterialFamily = "alumiinium"; Rows(i)[0].SourceMaterialText = "AW5754"; });
Only("H20: allikas „AW5” vs mark „AW5754 H111”", "H20", L.Warning,
    i => { i.SelectedMaterialMark = "AW5754 H111"; i.SelectedMaterialFamily = "alumiinium"; Rows(i)[0].SourceMaterialText = "AW5"; });
None("H20: allikas „Must teras” (perekond)", i => Rows(i)[0].SourceMaterialText = "Must teras");
None("H20: allikas tühi", i => Rows(i)[0].SourceMaterialText = "  ");
Only("H20: SelectedMaterialMark S235JR, allikas S355", "H20", L.Warning, i => { i.SelectedMaterialMark = "S235JR"; Rows(i)[0].SourceMaterialText = "S355"; });
Only("H20: rida ütleb MaterialMatchesSelected = false", "H20", L.Warning, i => Rows(i)[1].MaterialMatchesSelected = false);
None("H20: valitud mark ja perekond teadmata → ei võrrelda (REQ katab)", i => { i.SelectedMaterialName = ""; i.SelectedMaterialFamily = ""; Rows(i)[0].SourceMaterialText = "AISI 304"; });
// Laine 2 (lisamärkus p 5): kokku kirjutatud koodi võti on terve kood sõna lõpuni, ka siis, kui see pole margi esimene sõna
// („Messing CW508L” → CW508L, mitte CW508; „HC420LA kliendi mat” → HC420LA, mitte HC420; „Messing CuZn39Sn” → CUZN39SN).
foreach (var (mark, family, src) in new[]
{
    ("Messing CW508L", "eri", "CW508L"), ("Messing CW508L", "eri", "cw508l"), ("HC420LA kliendi mat", "must_teras", "HC420LA"),
    ("Messing CuZn39Sn", "eri", "CuZn39Sn"), ("Messing CuZn39Sn", "eri", "CUZN39SN"), ("CuZn39Sn", "eri", "CuZn39Sn"),
    ("SSAB Laser 355MC Plus", "must_teras", "Laser 355MC"), ("MESSING CW612N", "eri", "CW612N"),
})
    None($"H20 (terve kood): allikas „{src}” vs mark „{mark}”", i => Mark(i, mark, family, src));
foreach (var (mark, family, src) in new[]
{
    ("Messing CW508L", "eri", "CW508"), ("HC420LA kliendi mat", "must_teras", "HC420"), ("Messing CuZn39Sn", "eri", "CuZn39"),
    ("CuZn39Sn", "eri", "CUZN39"), ("S355MC", "must_teras", "S355"), ("MESSING CW612N", "eri", "CW612"),
    ("HC420LA kliendi mat", "must_teras", "HC420LAD"), ("Messing CW508L", "eri", "CW508LA"),
})
    Only($"H20 (terve kood): allikas „{src}” vs mark „{mark}” (koodi osa ei sobi)", "H20", L.Warning, i => Mark(i, mark, family, src));
// Põhitähis jääb: täpsustus tähe ja numbriga („S355J2+N” → S355) ning tühikuga bränd + number („Domex 500MC” → DOMEX500).
None("H20 (terve kood): allikas „S355” vs mark „S355J2+N” (täpsustus J2 – põhitähis jääb)", i => Mark(i, "S355J2+N", "must_teras", "S355"));
None("H20 (terve kood): allikas „Domex 500” vs mark „Domex 500MC” (tühikuga bränd + number – põhitähis jääb)", i => Mark(i, "Domex 500MC", "must_teras", "Domex 500"));
None("H20 (terve kood): allikas „EN 1.4301” vs mark „EN1.4301 2B” (EN-number jääb)", i => Mark(i, "EN1.4301 2B", "roostevaba", "EN 1.4301"));

// ── 17. H21, H22 ──────────────────────────────────────────────────────────
Only("H21: reeglid, järjekord ilma LTT-ta", "H21", L.Warning, i => { i.SourceOrder = new[] { "calibration", "rules" }; Rows(i)[0].SourceKind = "RULES"; });
None("H21: SourceKind calibration / bysoft_par", i => { i.SourceOrder = new[] { "calibration", "bysoft_par", "rules" }; Rows(i)[0].SourceKind = "calibration"; Rows(i)[1].SourceKind = "bysoft_par"; });
Only("H22: ekstrapoleeritud (LTT esimene – H5 ei käivitu)", "H22", L.Warning, i => Rows(i)[0].Extrapolated = true);
Only("H22: lähim kiht, järjekord ilma LTT-ta", "H22", L.Warning, i => { i.SourceOrder = new[] { "calibration", "rules" }; Rows(i)[0].SourceKind = "nearest_layer"; });

// ── 18. H23: lehtede hinnang ──────────────────────────────────────────────
var h23 = Only("H23: lehtede arv hinnanguline", "H23", L.Info, i => { i.HumanFactor.SheetsEstimated = true; i.HumanFactor.DefaultSheetText = "3000x1500"; });
Check(h23.Message.Contains("lehtede arv hinnanguline, leht 3000x1500", StringComparison.OrdinalIgnoreCase),"H23: „lehtede arv hinnanguline, leht <DefaultSheetText>”");
var h23b = Only("H23: vaikeleht suurem kui masina laud", "H23", L.Info, i => { i.HumanFactor.DefaultSheetExceedsBed = true; i.HumanFactor.DefaultSheetText = "6000x2000"; });
Check(h23b.Message.Contains("suurem kui masina laud 3000×1500 mm"), "H23: vaikeleht > laud teade nimetab laua");
None("H23: vaikelehe tekst ilma lippudeta", i => i.HumanFactor.DefaultSheetText = "3000x1500");

// ── 19. H24: 2.7.15 aja erinevus ──────────────────────────────────────────
var h24 = Only("H24: 1,00 vs 0,70 (43 %)", "H24", L.Info, i => Rows(i)[0].LegacyCutTimeMin = 0.70);
Check(h24.Message.Contains("0,70 → 1,00 min") && h24.Message.Contains("+43 %") && h24.MessageEn.Contains("0.70 → 1.00 min"), "H24: teade „0,70 → 1,00 min, +43 %”");
None("H24: 1,00 vs 0,80 (25 %)", i => Rows(i)[0].LegacyCutTimeMin = 0.80);
None("H24: 1,00 vs 1,30 (−23 %)", i => Rows(i)[0].LegacyCutTimeMin = 1.30);
Only("H24: 1,00 vs 1,50 (−33 %)", "H24", L.Info, i => Rows(i)[0].LegacyCutTimeMin = 1.50);
None("H24: ShowLegacyTime väljas", i => { i.ShowLegacyTime = false; Rows(i)[0].LegacyCutTimeMin = 0.70; });
None("H24: 2.7.15 aeg arvutamata (null)", i => Rows(i)[0].LegacyCutTimeMin = null);
Only("H24: lävi 20 %, 1,00 vs 0,80", "H24", L.Info, i => { i.LegacyDiffInfoPct = 20; Rows(i)[0].LegacyCutTimeMin = 0.80; });

// ── 19b. Lipureeglite negatiivsed juhtumid ────────────────────────────────
// Iga lipureegli kood puudub, kui KÕIK teised lipud on sees (reeglid ei mõjuta üksteist), kõigil päästikutel.
var flagRules = new (string Code, Action<FinalCheckInput> Set)[]
{
    ("H3", i => Rows(i)[0].BoxMaterialMissing = true),
    ("H6", i => { Rows(i)[0].DxfUnitsUnconfirmed = true; Rows(i)[1].DxfInches = true; }),
    ("H7", i => Rows(i)[0].EstimateOnly = true),
    ("H8", i => Rows(i)[0].LttEstimatedContours = true),
    ("H9", i => Rows(i)[0].ImportBlocked = true),
    ("H13", i => { i.HumanFactor.Unconfirmed = true; i.HumanFactor.LegacyMachine = true; }),
    ("H14", i => { i.SelectedGas = "N2"; Rows(i)[0].GasMismatch = true; }),
    ("H15", i => Rows(i)[0].PriceMissing = true),
    ("H18", i => Rows(i)[0].LttUnverified = true),
};
foreach (var (code, _) in flagRules)
{
    var others = flagRules.Where(f => f.Code != code).ToList();
    bool absent = allTriggers.All(t => !Eval(With(i => { foreach (var f in others) f.Set(i); }, t)).Any(x => x.Code == code));
    bool present = allTriggers.All(t => Eval(With(i => { foreach (var f in flagRules) f.Set(i); }, t)).Any(x => x.Code == code));
    Check(absent && present, $"{code}: teised {others.Count} lipureeglit sees, {code} lipp väljas → {code} puudub; kõik sees → {code} olemas (kõik päästikud)");
}
None("H3: BOX-rea võti „BOX:…”, aga vaste leitud (BoxMaterialMissing = false)", i => Rows(i)[0].MaterialKey = "BOX:S355J2+N");
None("H14: käsitsi gaas N2 ilma GasMismatch-ita", i => i.SelectedGas = "N2");
None("H18: tekst „LTT kontrollimata” ilma LttUnverified-ita", i => Rows(i)[0].LowAccuracyText = "LTT kontrollimata");
None("H13: vaikelehe tekst ja rasked detailid 0 (inimfaktori lipud väljas)", i => { i.HumanFactor.DefaultSheetText = "3000x1500"; i.HumanFactor.HeavyExtraMin = 5; });

// ── 20. Teate kuju: ridade arv ja kuni 3 nime ─────────────────────────────
var many = Eval(With(i => { Rows(i).Add(Row("r4", "Nurk D")); Rows(i).Add(Row("r5", "Liist E")); foreach (var r in Rows(i)) r.ThicknessMm = 6; }));
Check(many.Count == 1 && many[0].RowIds.Count == 5
      && many[0].Message.Contains("5 rida – Kronstein A (6 mm), Plaat B (6 mm), Ribi C (6 mm) ja veel 2") && !many[0].Message.Contains("Nurk D")
      && many[0].MessageEn.Contains("5 rows – ") && many[0].MessageEn.Contains("and 2 more"),
    "üks kirje reegli kohta: 5 rida → RowIds 5, teade „5 rida – 3 nime ja veel 2”");
var noName = Eval(With(i => { Rows(i)[0].Name = ""; Rows(i)[0].PriceMissing = true; }));
Check(noName.Count == 1 && noName[0].Message.Contains("1 rida – r1"), "nimeta rida: teates kasutatakse RowId-d");
Check(h1.TextFor("en") == h1.MessageEn && h1.TextFor("en-GB") == h1.MessageEn && h1.TextFor("et") == h1.Message && h1.TextFor(null) == h1.Message,
    "FinalCheckIssue.TextFor: en → MessageEn, muidu Message");

// ── 21. Kõik reeglid korraga: järjestus Error → Warning → Info, taseme sees koodi järgi ──
var ks = Base(T.ExportXlsx);
ks.SelectedMaterialFound = false;                                               // REQ
Rows(ks)[0].ThicknessMm = 6;                                                    // H1
ks.SelectedMaterialThicknessMm = 4;                                             // H2 (viga XLSX-il)
Rows(ks)[1].BoxMaterialMissing = true;                                          // H3
Rows(ks)[1].SourceThicknessMm = 3;                                              // H4
Rows(ks)[1].LttRowMissing = true;                                               // H5
Rows(ks)[0].DxfUnitsUnconfirmed = true; Rows(ks)[2].DxfInches = true;           // H6 viga + hoiatus
Rows(ks)[2].EstimateOnly = true;                                                // H7 (viga XLSX-il)
Rows(ks)[2].LttEstimatedContours = true;                                        // H8
Rows(ks)[0].ImportBlocked = true;                                               // H9
ks.Nest!.Partial = true; ks.Nest.MachineId = "laser1";                          // H10, H11
ks.LttTimeCorrectionPct = 90;                                                   // H12
ks.HumanFactor.Unconfirmed = true;                                              // H13
Rows(ks)[1].GasMismatch = true;                                                 // H14
Rows(ks)[2].PriceMissing = true;                                                // H15
Rows(ks)[2].WidthMm = 3100;                                                     // H16 viga
ks.HumanFactor.HeavyPartsCount = 2; ks.HumanFactor.HeavyExtraMin = 3;           // H17
Rows(ks)[0].LttUnverified = true;                                               // H18
Rows(ks)[0].LowAccuracy = true; Rows(ks)[0].LowAccuracyText = "MdAPE 31 %";     // H19
Rows(ks)[1].SourceMaterialText = "AISI 304";                                    // H20
Rows(ks)[2].SourceKind = "rules";                                               // H21 (+ H5)
Rows(ks)[1].Extrapolated = true;                                                // H22
ks.HumanFactor.SheetsEstimated = true; ks.HumanFactor.DefaultSheetText = "3000x1500"; // H23
Rows(ks)[0].LegacyCutTimeMin = 0.5;                                             // H24
var ksIssues = Eval(ks);
var allCodes = new[] { "REQ" }.Concat(Enumerable.Range(1, 24).Select(n => "H" + n)).ToList();
Check(allCodes.All(c => ksIssues.Any(i => i.Code == c)) && ksIssues.All(i => allCodes.Contains(i.Code)), "kõik reeglid korraga: REQ ja H1–H24 kõik olemas, muid koode pole");
Check(Codes(ksIssues) == "REQ:Error, H2:Error, H3:Error, H6:Error, H7:Error, H9:Error, H16:Error, "
                        + "H1:Warning, H4:Warning, H5:Warning, H6:Warning, H10:Warning, H11:Warning, H14:Warning, H15:Warning, H18:Warning, H20:Warning, H21:Warning, H22:Warning, "
                        + "H8:Info, H12:Info, H13:Info, H17:Info, H19:Info, H23:Info, H24:Info",
    "järjestus Error → Warning → Info, taseme sees REQ, H1 … H24 (numbri järgi, mitte teksti): " + Codes(ksIssues));
Check(Eval(ks).Select(i => i.Code + i.Level + i.Message).SequenceEqual(ksIssues.Select(i => i.Code + i.Level + i.Message)), "Evaluate on deterministlik (sama sisend → sama nimekiri)");
var h5ks = ksIssues.Single(i => i.Code == "H5");
Check(h5ks.RowIds.SequenceEqual(new[] { "r2", "r3" }) && h5ks.Message.Contains("LTT rida puudub") && h5ks.Message.Contains("reeglid"), "H5: RowIds r2, r3 ja põhjused teates");
Check(FinalCheck.CodeRank("REQ") == 0 && FinalCheck.CodeRank("H2") == 2 && FinalCheck.CodeRank("H10") == 10 && FinalCheck.CodeRank("X") == 1000
      && FinalCheck.ClassRank("P3") == 3 && FinalCheck.ClassRank("p4") == 4 && FinalCheck.ClassRank("") == null && FinalCheck.ClassRank("Q") == null,
    "CodeRank (REQ < H2 < H10) ja ClassRank (P3 → 3, tundmatu → null)");

// ── 22. Sõrmejälg ─────────────────────────────────────────────────────────
string fp0 = FinalCheck.Fingerprint(Base());
Check(fp0 == FinalCheck.Fingerprint(Base()), "sõrmejälg: sama sisend kaks korda → sama");
Check(Regex.IsMatch(fp0, "^[0-9A-F]{16}$"), "sõrmejälg: 16 heksamärki suurtähtedega: " + fp0);
var reversed = Base(); Rows(reversed).Reverse();
Check(FinalCheck.Fingerprint(reversed) == fp0, "sõrmejälg: ridade järjekorra muutus → sama");
Check(FinalCheck.Fingerprint(With(i => { i.Language = "en"; i.ClientName = "Other Ltd"; })) == fp0, "sõrmejälg: Language ja ClientName ei mõjuta");
Check(FinalCheck.Fingerprint(With(i => i.Language = "en")) == fp0 && FinalCheck.Fingerprint(With(i => i.ClientName = "")) == fp0, "sõrmejälg: Language eraldi ja ClientName eraldi → sama");
Check(allTriggers.All(t => FinalCheck.Fingerprint(Base(t)) == fp0), "sõrmejälg: päästik ei mõjuta (Arvuta ja eksport annavad sama)");
Check(FinalCheck.Fingerprint(With(i => { Rows(i)[0].Name = "Muu"; Rows(i)[0].LttRowMissing = true; Rows(i)[0].WidthMm = 999; i.MachineCode = "X"; i.HumanFactor.Unconfirmed = true; i.Nest!.Partial = true; })) == fp0,
    "sõrmejälg: nimi, lipud, mõõdud, Monitori kood, inimfaktori lipud, osaline nest ei lähe sisse");
Check(FinalCheck.Fingerprint(With(i => i.SelectedThicknessMm = 5.0004)) == fp0 && FinalCheck.Fingerprint(With(i => Rows(i)[0].CutTimeMin = 1.00004)) == fp0,
    "sõrmejälg: paksus 0.### ja lõikeaeg 0.#### ümardusega (5,0004 = 5; 1,00004 = 1)");
string fpInvariant;
var savedCulture = CultureInfo.CurrentCulture;
try
{
    CultureInfo.CurrentCulture = CultureInfo.InvariantCulture; fpInvariant = FinalCheck.Fingerprint(With(i => i.SelectedThicknessMm = 2.5));
    CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE"); string fpDe = FinalCheck.Fingerprint(With(i => i.SelectedThicknessMm = 2.5));
    CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("et-EE"); string fpEt = FinalCheck.Fingerprint(With(i => i.SelectedThicknessMm = 2.5));
    Check(fpInvariant == fpDe && fpDe == fpEt, "sõrmejälg: kultuurist sõltumatu (invariant = de-DE = et-EE, paksus 2,5)");
}
finally { CultureInfo.CurrentCulture = savedCulture; }
var fpChanges = new (string Name, Action<FinalCheckInput> Change)[]
{
    ("MachineId", i => i.MachineId = "laser1"),
    ("SelectedGas", i => i.SelectedGas = "N2"),
    ("SelectedMaterialKey", i => i.SelectedMaterialKey = "roostevaba__5__aisi304"),
    ("SelectedThicknessMm 5 → 6", i => i.SelectedThicknessMm = 6),
    ("SelectedThicknessMm 5 → 5,001", i => i.SelectedThicknessMm = 5.001),
    ("SelectedThicknessMm → null", i => i.SelectedThicknessMm = null),
    ("CutTimeSourceMode", i => i.CutTimeSourceMode = "calibration"),
    ("SourceOrder", i => i.SourceOrder = new[] { "calibration", "bysoft_par", "rules" }),
    ("SourceOrder järjekord", i => i.SourceOrder = new[] { "calibration", "ltt", "rules" }),
    ("CutTimeProfile", i => i.CutTimeProfile = "2.7.15"),
    ("MachineTimeFieldsHash", i => i.MachineTimeFieldsHash = "M2"),
    ("HumanFactorFileHash", i => i.HumanFactorFileHash = "HF2"),
    ("Nest.PhysicalSheets 2 → 3", i => i.Nest!.PhysicalSheets = 3),
    ("Nest → null (-1)", i => i.Nest = null),
    ("rea ThicknessMm", i => Rows(i)[0].ThicknessMm = 6),
    ("rea Quantity", i => Rows(i)[1].Quantity = 5),
    ("rea MaterialKey", i => Rows(i)[2].MaterialKey = "must_teras__6__s355"),
    ("rea CutTimeMin 1 → 1,0001", i => Rows(i)[0].CutTimeMin = 1.0001),
    ("rea RowId", i => Rows(i)[0].RowId = "r9"),
    ("rida lisatud", i => Rows(i).Add(Row("r4", "Nurk D"))),
    ("rida eemaldatud", i => Rows(i).RemoveAt(2)),
    ("kaks rida vahetavad paksuse", i => { Rows(i)[0].ThicknessMm = 6; Rows(i)[1].ThicknessMm = 4; }),
};
var fps = new List<string> { fp0 };
foreach (var (name, change) in fpChanges)
{
    string fp = FinalCheck.Fingerprint(With(change));
    Check(fp != fp0, $"sõrmejälg muutub: {name}");
    fps.Add(fp);
}
Check(fps.Distinct().Count() == fps.Count, $"sõrmejälg: kõik {fpChanges.Length} muudatust annavad eri sõrmejäljed");
// Varjestamata annaksid mõlemad rea teksti "x|5|4|m|5|4|k|1".
Check(FinalCheck.Fingerprint(With(i => { Rows(i)[0].RowId = "x|5|4|m"; Rows(i)[0].MaterialKey = "k"; }))
      != FinalCheck.Fingerprint(With(i => { Rows(i)[0].RowId = "x"; Rows(i)[0].MaterialKey = "m|5|4|k"; })),
    "sõrmejälg: eraldaja „|” väljas on varjestatud (ei tekita kokkulangevust)");
Check(FinalCheck.SuppressKey(Base()) == "disc|must_teras__5__s355|5", "SuppressKey: masin|materjal|paksus");
Check(FinalCheck.SuppressKey(With(i => i.SelectedThicknessMm = 2.5)) == "disc|must_teras__5__s355|2.5" && FinalCheck.SuppressKey(With(i => i.SelectedThicknessMm = null)) == "disc|must_teras__5__s355|",
    "SuppressKey: invariantne paksus (2.5, et-EE kultuuris), valimata → tühi");
Check(FinalCheck.SuppressKey(With(i => { Rows(i)[0].Quantity = 99; i.SelectedGas = "N2"; })) == FinalCheck.SuppressKey(Base()), "SuppressKey: kogus ja gaas ei mõjuta");

// ── 23. Poliitika: OnChange, Confirm ──────────────────────────────────────
var baseIssues = Eval(Base());
Check(FinalCheckPolicy.ShouldOpen(FinalCheckMode.OnChange, Base(), baseIssues, null), "OnChange: esmakordselt (olekut pole) → avaneb");
var st = FinalCheckPolicy.Confirm(Base(), baseIssues, false, now);
Check(st.Fingerprint == fp0 && st.ConfirmedAt == now && st.SuppressKey == "disc|must_teras__5__s355|5" && st.NestSheetsAtConfirm == 2
      && !st.SuppressUntilChange && st.AcknowledgedWarnings.Count == 0, "Confirm: sõrmejälg, aeg, võti, nesti lehed 2, vaigistus väljas, hoiatusi pole");
Check(!FinalCheckPolicy.ShouldOpen(FinalCheckMode.OnChange, Base(), baseIssues, st), "OnChange: pärast Confirm-i sama sisend → ei avane");
FinalCheckInput Thick6(T trigger = T.Calculate) => With(i => { i.SelectedThicknessMm = 6; i.SelectedMaterialThicknessMm = 6; i.Nest!.ThicknessMm = 6; foreach (var r in Rows(i)) r.ThicknessMm = 6; }, trigger);
Check(Eval(Thick6()).Count == 0 && FinalCheckPolicy.ShouldOpen(FinalCheckMode.OnChange, Thick6(), Eval(Thick6()), st), "OnChange: paksus muutub → avaneb");
var qty = With(i => Rows(i)[0].Quantity = 10);
Check(FinalCheckPolicy.ShouldOpen(FinalCheckMode.OnChange, qty, Eval(qty), st), "OnChange: kogus muutub (sõrmejälg muutus) → avaneb");
var stWarn = FinalCheckPolicy.Confirm(With(i => Rows(i)[0].PriceMissing = true), Eval(With(i => Rows(i)[0].PriceMissing = true)), false, now);
Check(stWarn.AcknowledgedWarnings.SequenceEqual(new[] { "H15" }), "Confirm: kinnitatud hoiatuste koodid (H15)");
var ksState = FinalCheckPolicy.Confirm(ks, ksIssues, false, now);
Check(ksState.AcknowledgedWarnings.SequenceEqual(new[] { "H1", "H4", "H5", "H6", "H10", "H11", "H14", "H15", "H18", "H20", "H21", "H22" }),
    "Confirm: hoiatuste koodid kordusteta, numbri järjekorras (viga ja Info ei lähe sisse)");

// ── 24. Poliitika: vaigistus kuni masina/materjali/paksuse muutuseni ──────
var sup = FinalCheckPolicy.Confirm(Base(), baseIssues, true, now);
Check(sup.SuppressUntilChange && FinalCheckPolicy.IsSuppressed(Base(), sup), "vaigistus: Confirm(suppressUntilChange: true) → IsSuppressed");
Check(!FinalCheckPolicy.IsSuppressed(Base(), st) && !FinalCheckPolicy.IsSuppressed(Base(), null) && !FinalCheckPolicy.IsSuppressed(Thick6(), sup),
    "IsSuppressed: vaigistamata olek, olek puudub, paksus muutus → false");
Check(!FinalCheckPolicy.ShouldOpen(FinalCheckMode.OnChange, qty, Eval(qty), sup), "vaigistus: materjal sama, ainult kogus muutub → ei avane");
var cut = With(i => { Rows(i)[0].CutTimeMin = 2; i.SelectedGas = "N2"; });
Check(!FinalCheckPolicy.ShouldOpen(FinalCheckMode.OnChange, cut, Eval(cut), sup), "vaigistus: lõikeaeg ja gaas muutuvad → ei avane");
Check(FinalCheckPolicy.ShouldOpen(FinalCheckMode.OnChange, Thick6(), Eval(Thick6()), sup), "vaigistus: paksus muutub → avaneb");
var otherMat = With(i => { i.SelectedMaterialKey = "must_teras__5__s235"; foreach (var r in Rows(i)) r.MaterialKey = "must_teras__5__s235"; });
Check(FinalCheckPolicy.ShouldOpen(FinalCheckMode.OnChange, otherMat, Eval(otherMat), sup), "vaigistus: materjal muutub → avaneb");
var otherMachine = With(i => { i.MachineId = "laser1"; i.Nest = null; });
Check(Eval(otherMachine).Count == 0 && FinalCheckPolicy.ShouldOpen(FinalCheckMode.OnChange, otherMachine, Eval(otherMachine), sup), "vaigistus: masin muutub → avaneb");
var blocked = With(i => Rows(i)[0].ImportBlocked = true);
Check(FinalCheckPolicy.ShouldOpen(FinalCheckMode.OnChange, blocked, Eval(blocked), sup)
      && FinalCheckPolicy.ShouldOpen(FinalCheckMode.WarningsOnly, blocked, Eval(blocked), sup)
      && FinalCheckPolicy.ShouldOpen(FinalCheckMode.OnChange, With(i => Rows(i)[0].ImportBlocked = true, T.ExportXlsx), Eval(With(i => Rows(i)[0].ImportBlocked = true, T.ExportXlsx)), sup),
    "vaigistus: vigadega → avaneb (vigu vaigistada ei saa; OnChange, WarningsOnly, eksport)");
var supQtyExport = With(i => Rows(i)[0].Quantity = 10, T.ExportXlsx);
Check(!FinalCheckPolicy.ShouldOpen(FinalCheckMode.OnChange, supQtyExport, Eval(supQtyExport), sup), "vaigistus kehtib ka väljundpäästikul (kogus muutus, vigu pole) → ei avane");

// ── 25. Poliitika: Always, WarningsOnly, Manual ───────────────────────────
Check(FinalCheckPolicy.ShouldOpen(FinalCheckMode.Always, Base(), baseIssues, st), "Always: kinnitatud ja muutmata → avaneb");
Check(FinalCheckPolicy.ShouldOpen(FinalCheckMode.Always, Base(), baseIssues, null) && FinalCheckPolicy.ShouldOpen(FinalCheckMode.Always, Base(), baseIssues, sup),
    "Always: olekuta ja vaigistatud olekuga → avaneb");
Check(!FinalCheckPolicy.ShouldOpen(FinalCheckMode.WarningsOnly, Base(), baseIssues, null), "WarningsOnly: hoiatusteta (olekut pole) → ei avane");
Check(!FinalCheckPolicy.ShouldOpen(FinalCheckMode.WarningsOnly, Base(), baseIssues, st), "WarningsOnly: hoiatusteta, kinnitatud → ei avane");
var warnIn = With(i => Rows(i)[0].PriceMissing = true); var warnIssues = Eval(warnIn);
Check(FinalCheckPolicy.ShouldOpen(FinalCheckMode.WarningsOnly, warnIn, warnIssues, null), "WarningsOnly: kinnitamata hoiatus H15 (olekut pole) → avaneb");
Check(FinalCheckPolicy.ShouldOpen(FinalCheckMode.WarningsOnly, warnIn, warnIssues, st), "WarningsOnly: H15 pole kinnitatud (olek ilma hoiatusteta) → avaneb");
Check(!FinalCheckPolicy.ShouldOpen(FinalCheckMode.WarningsOnly, warnIn, warnIssues, stWarn), "WarningsOnly: H15 kinnitatud → ei avane");
var warn2 = With(i => { Rows(i)[0].PriceMissing = true; Rows(i)[1].GasMismatch = true; });
Check(FinalCheckPolicy.ShouldOpen(FinalCheckMode.WarningsOnly, warn2, Eval(warn2), stWarn), "WarningsOnly: uus hoiatus H14 → avaneb");
var infoOnly = With(i => Rows(i)[0].LttEstimatedContours = true);
Check(!FinalCheckPolicy.ShouldOpen(FinalCheckMode.WarningsOnly, infoOnly, Eval(infoOnly), null), "WarningsOnly: ainult Info (H8) → ei avane");
Check(FinalCheckPolicy.ShouldOpen(FinalCheckMode.WarningsOnly, blocked, Eval(blocked), null), "WarningsOnly: viga → avaneb");
Check(!FinalCheckPolicy.ShouldOpen(FinalCheckMode.WarningsOnly, warnIn, warnIssues, sup),
    "WarningsOnly: vaigistatud (sama masin/materjal/paksus), uus kinnitamata hoiatus H15 → ei avane");
Check(Enum.GetValues<FinalCheckMode>().All(m => FinalCheckPolicy.ShouldOpen(m, Base(T.Manual), baseIssues, st) && FinalCheckPolicy.ShouldOpen(m, Base(T.Manual), baseIssues, sup)
                                              && FinalCheckPolicy.ShouldOpen(m, Base(T.Manual), baseIssues, null)),
    "Manual → alati avaneb (kõik režiimid, kinnitatud ja vaigistatud olek)");
Check(FinalCheckPolicy.ShouldOpen(FinalCheckMode.OnChange, Base(T.SendToNesting), baseIssues, null) && !FinalCheckPolicy.ShouldOpen(FinalCheckMode.OnChange, Base(T.BuildNest), baseIssues, st),
    "SendToNesting / BuildNest järgivad režiimi (olekuta avaneb, kinnitatud sõrmejäljega ei avane)");

// ── 26. Poliitika: väljundpäästikud ───────────────────────────────────────
Check(outputTriggers.All(FinalCheckPolicy.IsOutputTrigger) && !new[] { T.Calculate, T.SendToNesting, T.BuildNest, T.Manual }.Any(FinalCheckPolicy.IsOutputTrigger),
    "IsOutputTrigger: XLSX, Kalkulatsiooni Excel, PDF, DXF, XML, pakkumine – jah; Arvuta, → Nesting, Arvuta nesting, Manual – ei");
foreach (var t in outputTriggers)
{
    var o = Base(t);
    Check(!FinalCheckPolicy.ShouldOpen(FinalCheckMode.OnChange, o, Eval(o), st), $"väljund {t}: pärast Confirm-i ilma muutuseta → ei avane");
}
Check(outputTriggers.All(t => !FinalCheckPolicy.ShouldOpen(FinalCheckMode.Always, Base(t), baseIssues, st) && !FinalCheckPolicy.ShouldOpen(FinalCheckMode.WarningsOnly, Base(t), baseIssues, st)),
    "väljundpäästik: režiimist sõltumatu (Always ja WarningsOnly muutuseta → ei avane; ptk 5.1 tabel ja 5.4 väljundite reegel)");
Check(new[] { T.Calculate, T.SendToNesting, T.BuildNest }.All(t => FinalCheckPolicy.ShouldOpen(FinalCheckMode.Always, Base(t), baseIssues, st)),
    "Always kehtib Arvuta / → Nesting / Arvuta nesting päästikutel (kinnitatud ja muutmata → avaneb)");
var nest3 = With(i => i.Nest!.PhysicalSheets = 3, T.ExportXlsx);
Check(FinalCheckPolicy.ShouldOpen(FinalCheckMode.OnChange, nest3, Eval(nest3), st), "väljund: nesti lehtede arv muutus (2 → 3) → avaneb");
var stNoNest = FinalCheckPolicy.Confirm(With(i => i.Nest = null), Eval(With(i => i.Nest = null)), false, now);
Check(stNoNest.NestSheetsAtConfirm == -1 && FinalCheckPolicy.ShouldOpen(FinalCheckMode.OnChange, Base(T.ExportPdf), baseIssues, stNoNest),
    "väljund: kinnitati enne nestingut (-1), nüüd nest 2 lehte → avaneb");
var stOtherSheets = FinalCheckPolicy.Confirm(Base(), baseIssues, false, now); stOtherSheets.NestSheetsAtConfirm = 5;
Check(FinalCheckPolicy.ShouldOpen(FinalCheckMode.OnChange, Base(T.ExportDxf), baseIssues, stOtherSheets), "väljund: sama sõrmejälg, aga NestSheetsAtConfirm erineb → avaneb");
var qtyExcel = With(i => Rows(i)[1].Quantity = 7, T.ExportExcel);
Check(FinalCheckPolicy.ShouldOpen(FinalCheckMode.OnChange, qtyExcel, Eval(qtyExcel), st), "väljund ExportExcel: sõrmejälg muutus → avaneb");
Check(FinalCheckPolicy.ShouldOpen(FinalCheckMode.OnChange, Base(T.QuoteSave), baseIssues, null), "väljund: olekut pole → avaneb");
var h2Calc = With(i => i.SelectedMaterialThicknessMm = 4); var h2CalcIssues = Eval(h2Calc);
var h2State = FinalCheckPolicy.Confirm(h2Calc, h2CalcIssues, false, now);
var h2Xlsx = With(i => i.SelectedMaterialThicknessMm = 4, T.ExportXlsx);
Check(h2CalcIssues.Single().Level == L.Warning && !FinalCheckPolicy.ShouldOpen(FinalCheckMode.OnChange, h2Calc, h2CalcIssues, h2State)
      && FinalCheckPolicy.ShouldOpen(FinalCheckMode.OnChange, h2Xlsx, Eval(h2Xlsx), h2State),
    "H2 kinnitati Arvutamisel hoiatusena, XLSX-eksport → viga → avaneb (sama sõrmejälg)");

// ── 27. CanConfirm ────────────────────────────────────────────────────────
Check(FinalCheckPolicy.CanConfirm(Array.Empty<FinalCheckIssue>(), Array.Empty<string>()), "CanConfirm: leide pole → true");
Check(!FinalCheckPolicy.CanConfirm(Eval(blocked), new[] { "H9" }), "CanConfirm: viga (H9) → false ka „kinnitatuna”");
Check(!FinalCheckPolicy.CanConfirm(warnIssues, Array.Empty<string>()), "CanConfirm: kinnitamata hoiatus → false");
Check(!FinalCheckPolicy.CanConfirm(warnIssues, null!), "CanConfirm: kinnitatud koodide loend null → false");
Check(FinalCheckPolicy.CanConfirm(warnIssues, new[] { "H15" }) && FinalCheckPolicy.CanConfirm(warnIssues, new[] { "h15" }), "CanConfirm: hoiatus kinnitatud (tõstutundetu kood) → true");
Check(!FinalCheckPolicy.CanConfirm(Eval(warn2), new[] { "H15" }), "CanConfirm: üks kahest hoiatusest kinnitamata → false");
Check(FinalCheckPolicy.CanConfirm(Eval(infoOnly), Array.Empty<string>()), "CanConfirm: ainult Info → true");
Check(!FinalCheckPolicy.CanConfirm(h6Both, new[] { "H6" }), "CanConfirm: H6 viga ja hoiatus – hoiatuse kinnitus ei luba viga");
Check(!FinalCheckPolicy.CanConfirm(ksIssues, allCodes), "CanConfirm: kõik reeglid korraga → false");
Check(FinalCheckPolicy.HasErrors(ksIssues) && !FinalCheckPolicy.HasErrors(warnIssues) && !FinalCheckPolicy.HasErrors(null), "HasErrors");
var overrideState = FinalCheckPolicy.Confirm(blocked, Eval(blocked), false, now);
Check(overrideState.Fingerprint == FinalCheck.Fingerprint(blocked) && FinalCheckPolicy.ShouldOpen(FinalCheckMode.OnChange, blocked, Eval(blocked), overrideState),
    "H9 põhjendusega ülekirjutus: Confirm annab oleku, aga viga avab akna edaspidi uuesti");

// ── 28. FinalCheckHooks ───────────────────────────────────────────────────
FinalCheckHooks.Gate = null; FinalCheckHooks.ManualOpen = null;
Check(allTriggers.All(FinalCheckHooks.Ensure), "FinalCheckHooks.Ensure ilma registreerimiseta → true kõigil päästikutel");
FinalCheckHooks.ShowManual();
Check(true, "FinalCheckHooks.ShowManual ilma registreerimiseta ei viska");
var asked = new List<T>();
FinalCheckHooks.Gate = t => { asked.Add(t); return t != T.ExportXlsx; };
Check(!FinalCheckHooks.Ensure(T.ExportXlsx) && FinalCheckHooks.Ensure(T.Calculate) && FinalCheckHooks.Ensure(T.QuoteSave)
      && asked.SequenceEqual(new[] { T.ExportXlsx, T.Calculate, T.QuoteSave }), "registreeritud Gate: Ensure annab selle vastuse, päästik jõuab väravani");
int manualOpened = 0;
FinalCheckHooks.ManualOpen = () => manualOpened++;
FinalCheckHooks.ShowManual();
Check(manualOpened == 1, "registreeritud ManualOpen: ShowManual kutsub selle");
FinalCheckHooks.Gate = null; FinalCheckHooks.ManualOpen = null;
Check(FinalCheckHooks.Ensure(T.ExportXlsx), "Gate eemaldatud → Ensure jälle true");

// ── 29. Režiim final_check.mode ───────────────────────────────────────────
Check(FinalCheckModes.Parse("on_change") == FinalCheckMode.OnChange && FinalCheckModes.Parse("always") == FinalCheckMode.Always
      && FinalCheckModes.Parse("warnings_only") == FinalCheckMode.WarningsOnly, "FinalCheckModes.Parse: on_change / always / warnings_only");
Check(FinalCheckModes.Parse(" ALWAYS ") == FinalCheckMode.Always && FinalCheckModes.Parse("WarningsOnly") == FinalCheckMode.WarningsOnly
      && FinalCheckModes.Parse("warnings-only") == FinalCheckMode.WarningsOnly, "FinalCheckModes.Parse: tõstutundetu, tühikud ja -/_ ei loe");
Check(FinalCheckModes.Parse(null) == FinalCheckMode.OnChange && FinalCheckModes.Parse("") == FinalCheckMode.OnChange && FinalCheckModes.Parse("never") == FinalCheckMode.OnChange,
    "FinalCheckModes.Parse: tundmatu, tühi või null → OnChange");
Check(Enum.GetValues<FinalCheckMode>().All(m => FinalCheckModes.Parse(FinalCheckModes.ToKey(m)) == m) && FinalCheckModes.ToKey(FinalCheckMode.WarningsOnly) == "warnings_only",
    "FinalCheckModes.ToKey ↔ Parse edasi-tagasi");

// ── 30. DTO leping (nimed, mida w2-check-ui ja w2-total-ui kasutavad) ─────
bool HasMembers(Type type, params string[] names)
    => names.All(n => type.GetProperty(n, BindingFlags.Public | BindingFlags.Instance) != null || type.GetField(n, BindingFlags.Public | BindingFlags.Instance) != null);
Check(HasMembers(typeof(FinalCheckInput), "Trigger", "Language", "ClientName", "MachineId", "MachineCode", "MachineVendor", "MachineBedWidthMm", "MachineBedHeightMm",
          "MaxSheetWidthMm", "MaxSheetHeightMm", "SourceOrder", "CutTimeSourceMode", "CutTimeProfile", "SelectedMaterialKey", "SelectedMaterialName",
          "SelectedMaterialFamily", "SelectedMaterialFound", "SelectedThicknessMm", "SelectedMaterialThicknessMm", "SelectedGas", "UsedGasesText", "Rows", "Nest",
          "HumanFactor", "LttTimeCorrectionPct", "ActivityFactorScalesTime", "ShowLegacyTime", "LegacyDiffInfoPct", "Require", "HeavyPartWarnClass",
          "MachineTimeFieldsHash", "HumanFactorFileHash", "SelectedMaterialMark", "MachineActivityFactorPct"),
    "leping: FinalCheckInput väljad (sh MaxSheetWidthMm/HeightMm ja lisad SelectedMaterialMark, MachineActivityFactorPct)");
Check(HasMembers(typeof(FinalCheckRow), "RowId", "Name", "Quantity", "ThicknessMm", "SourceThicknessMm", "SourceMaterialText", "MaterialKey", "MaterialMatchesSelected",
          "BoxMaterialMissing", "PriceMissing", "WidthMm", "HeightMm", "WeightKgPerPiece", "CutTimeMin", "LegacyCutTimeMin", "SourceKind", "LttRowMissing", "PierceMissing",
          "LttUnverified", "LowAccuracy", "Extrapolated", "LttEstimatedContours", "EstimateOnly", "ImportBlocked", "LowAccuracyText", "DxfInches", "DxfUnitsUnconfirmed",
          "GasMismatch", "PartClassId", "DoesNotFitSheet"),
    "leping: FinalCheckRow väljad");
Check(HasMembers(typeof(FinalCheckNest), "PhysicalSheets", "Partial", "MachineId", "ThicknessMm")
      && HasMembers(typeof(FinalCheckHumanFactor), "Unconfirmed", "LegacyMachine", "SheetsEstimated", "DefaultSheetExceedsBed", "DefaultSheetText", "HeavyPartsCount", "HeavyExtraMin")
      && HasMembers(typeof(FinalCheckIssue), "Code", "Level", "Message", "MessageEn", "RowIds")
      && HasMembers(typeof(FinalCheckState), "Fingerprint", "ConfirmedAt", "AcknowledgedWarnings", "SuppressUntilChange", "SuppressKey", "NestSheetsAtConfirm"),
    "leping: FinalCheckNest, FinalCheckHumanFactor, FinalCheckIssue, FinalCheckState väljad");
Check(string.Join(",", Enum.GetNames<T>()) == "Calculate,SendToNesting,BuildNest,ExportXlsx,ExportPdf,ExportDxf,ExportXml,ExportExcel,QuoteSave,Manual"
      && string.Join(",", Enum.GetNames<L>()) == "Info,Warning,Error" && string.Join(",", Enum.GetNames<FinalCheckMode>()) == "OnChange,Always,WarningsOnly",
    "leping: FinalCheckTrigger (sh ExportExcel), FinalCheckLevel, FinalCheckMode nimed ja järjekord");
Check(typeof(FinalCheck).GetMethod("Evaluate") != null && typeof(FinalCheck).GetMethod("Fingerprint") != null && typeof(FinalCheck).GetMethod("SuppressKey") != null
      && typeof(FinalCheckPolicy).GetMethod("ShouldOpen") != null && typeof(FinalCheckPolicy).GetMethod("CanConfirm") != null && typeof(FinalCheckPolicy).GetMethod("Confirm") != null
      && typeof(FinalCheckPolicy).GetMethod("IsSuppressed") != null && typeof(FinalCheckHooks).GetMethod("Ensure") != null && typeof(FinalCheckHooks).GetMethod("ShowManual") != null
      && typeof(FinalCheckHooks).GetProperty("Gate") != null && typeof(FinalCheckHooks).GetProperty("ManualOpen") != null && typeof(FinalCheckModes).GetMethod("Parse") != null,
    "leping: FinalCheck.Evaluate/Fingerprint/SuppressKey, FinalCheckPolicy.ShouldOpen/CanConfirm/Confirm/IsSuppressed, FinalCheckHooks.Ensure/ShowManual/Gate/ManualOpen, FinalCheckModes.Parse");
Check(typeof(FinalCheckInput).Namespace == "FinestSteelCalculator.Core.Models" && typeof(FinalCheck).Namespace == "FinestSteelCalculator.Core.Services"
      && typeof(FinalCheckPolicy).Namespace == "FinestSteelCalculator.Core.Services" && typeof(FinalCheckHooks).Namespace == "FinestSteelCalculator.Core.Services",
    "leping: nimeruumid Core.Models (DTO) ja Core.Services (FinalCheck, FinalCheckPolicy, FinalCheckHooks)");
var defaults = new FinalCheckInput();
Check(defaults.Language == "et" && defaults.CutTimeSourceMode == "auto" && defaults.CutTimeProfile == "2.7.16" && defaults.LttTimeCorrectionPct == 100
      && defaults.LegacyDiffInfoPct == 30 && defaults.Require.SequenceEqual(new[] { "material", "thickness" }) && defaults.HeavyPartWarnClass == "P3"
      && defaults.Rows.Count == 0 && defaults.SourceOrder.Count == 0 && defaults.Nest == null && defaults.HumanFactor != null
      && defaults.MachineActivityFactorPct == null && defaults.SelectedMaterialMark == ""
      && new FinalCheckRow().MaterialMatchesSelected && new FinalCheckState().NestSheetsAtConfirm == -1,
    "leping: vaikeväärtused (et, auto, 2.7.16, 100 %, 30 %, material+thickness, P3, MaterialMatchesSelected, NestSheetsAtConfirm -1)");

// ── 31. FinalCheckState projektifailis (System.Text.Json, nagu ProjectFile) ──
var stJson = JsonSerializer.Serialize(ksState);
var stBack = JsonSerializer.Deserialize<FinalCheckState>(stJson)!;
Check(stBack.Fingerprint == ksState.Fingerprint && stBack.ConfirmedAt == ksState.ConfirmedAt && stBack.AcknowledgedWarnings.SequenceEqual(ksState.AcknowledgedWarnings)
      && stBack.SuppressUntilChange == ksState.SuppressUntilChange && stBack.SuppressKey == ksState.SuppressKey && stBack.NestSheetsAtConfirm == ksState.NestSheetsAtConfirm
      && stJson.Contains("\"Fingerprint\""), "FinalCheckState: System.Text.Json edasi-tagasi (omadused salvestuvad)");

// ── 32. Core on puhas ─────────────────────────────────────────────────────
var coreRefs = typeof(FinalCheck).Assembly.GetReferencedAssemblies().Select(a => a.Name ?? "").ToList();
string[] forbidden = { "PresentationFramework", "PresentationCore", "WindowsBase", "System.Windows.Forms", "Calculaator.Infrastructure", "Calculaator", "ClosedXML", "Microsoft.Data.Sqlite" };
Check(!coreRefs.Any(r => forbidden.Contains(r, StringComparer.OrdinalIgnoreCase)), "Core ei viita WPF-ile, Infrastructure'ile ega rakendusele: " + string.Join(", ", coreRefs));

// ── 33. Kõik teated: eesti ja inglise, mittetühjad ────────────────────────
var distinct = seen.GroupBy(i => (i.Code, i.Level, i.Message)).Select(g => g.First()).ToList();
string[] estonianWords = { "rida", "detail", "paksus", "materjal", "masin", "leht", "nest", "puudub", "valitud", "kontrollimata", "hind", "gaas", "aeg" };
bool IsEstonian(string s) => Regex.IsMatch(s, "[õäöüšžÕÄÖÜŠŽ]") || estonianWords.Any(w => s.Contains(w, StringComparison.OrdinalIgnoreCase));
Check(allCodes.All(c => distinct.Any(i => i.Code == c)), $"teated: testid katsid kõik 25 koodi ({distinct.Count} eri teadet)");
Check(distinct.All(i => !string.IsNullOrWhiteSpace(i.Message) && !string.IsNullOrWhiteSpace(i.MessageEn)), "teated: Message ja MessageEn mittetühjad");
Check(distinct.All(i => IsEstonian(i.Message)), "teated: Message on eesti keeles (täpitäht või tuntud sõna): "
      + string.Join(" | ", distinct.Where(i => !IsEstonian(i.Message)).Select(i => i.Message)));
Check(distinct.All(i => !Regex.IsMatch(i.MessageEn, "[õäöüÕÄÖÜ]") && i.MessageEn != i.Message), "teated: MessageEn on inglise keeles (täpitähtedeta, erineb eesti tekstist)");
Check(distinct.All(i => i.RowIds != null && i.RowIds.All(id => id != null)), "teated: RowIds pole null");

Console.WriteLine($"FinalCheck: {passed} checks passed.");
return 0;
