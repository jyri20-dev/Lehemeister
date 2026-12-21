using System.Globalization;
using System.Text;
using System.Text.Json;
using CuttingParameters;
using FinestSteelCalculator.App.Wpf.Models;
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Infrastructure.Persistence;
using FinestSteelCalculator.Infrastructure.Services;

// TruTops LTT lõikeparameetrite testid: fikseeritud laiusega .rpt parser (sünteetiline ≤ 30 rea fail, sh tolli-, toru-,
// -1/-1000/NULL read ja duplikaadid), rpt/xlsx/csv edasi-tagasi, JSON hoidla, rea valik (gaas, paksus, duplikaadid),
// aja valemi kuldväärtused, kontuuride nurgad, eelisjärjekord PricingService'is (LTT > kalibreering > reeglid), Seadete
// lõikeaja allika lüliti (auto / ainult LTT / ainult kalibreering), TruTopsi reeglistikud (trutops_rules.json: klass pindala
// järgi, torge optionPCS järgi, nurgamudel "cycle", pealesõit) ja lokaalne kuldtest 20 TB Works detailiga (JYRI_LTT_GOLDEN_DIR).
// dotnet run -c Release --project tests\CuttingParameters

// Testarvuti kasutajaprofiili server.json ei tohi teste serverirežiimi lülitada: olematu tee = kohalik režiim.
Environment.SetEnvironmentVariable("CALCULAATOR_SERVER_JSON", System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"calculaator-test-{Guid.NewGuid():N}", "server.json"));
Console.OutputEncoding = Encoding.UTF8;
CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("et-EE"); // komakohaga keel: parser peab olema keelest sõltumatu
int passed = 0;
// Ebaõnnestunud kontroll ei katkesta komplekti: kõik FAIL-read tulevad ühe jooksuga ja väljumiskood on 1.
var failed = new List<string>();
void Check(bool condition, string name) { if (!condition) { failed.Add(name); Console.WriteLine("FAIL: " + name); return; } Console.WriteLine("PASS: " + name); passed++; }
bool Near(double a, double b, double tol = 1e-4) => Math.Abs(a - b) <= tol;
string Inv(double v) => v.ToString("0.####", CultureInfo.InvariantCulture);

string dir = Path.Combine(Path.GetTempPath(), "ltt-tests-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(dir);
try
{
    // ── 1. Parser ─────────────────────────────────────────────────────────────
    string rpt = Fixtures.WriteRpt(dir);
    var table = CuttingParameterFile.ParseFile(rpt);
    var fixtureRows = Fixtures.Rows();
    Check(table.ColumnNames.Length == 86 && table.ColumnNames.SequenceEqual(Fixtures.Names), "parser: 86 veerunime päisest");
    Check(table.ColumnWidths.SequenceEqual(Fixtures.Widths), "parser: veerulaiused kriipsurealt");
    Check(table.RowCount == fixtureRows.Count && table.Rows.All(r => r.Raw.Length == 86), $"parser: {fixtureRows.Count} rida, lõpurida „rows affected”/„Completion time” jäetakse vahele, Raw 86 väärtust");
    Check(table.SourceFile == "ltt_fixture.rpt" && table.SourceBytes == new FileInfo(rpt).Length && table.Fingerprint.Length == 12 && table.ImportedAt.Length >= 19,
        $"parser: päritolu (fail, baidid, sõrmejälg {table.Fingerprint}, aeg)");
    var r4859 = table.Rows.Single(r => r.Id == 4859);
    Check(r4859.Raw[85] == "0" && table.Rows.Single(r => r.Id == 5030).IsTube, "parser: viimane veerg (m_isTubeLtt) loetakse ka polsterduseta realt");
    Check(r4859.Group == "TC30" && r4859.PowerW == 6000 && r4859.Material == "AlMg3" && r4859.MaterialId == 20003 && r4859.ThicknessMm == 2
          && r4859.LensInch == 7.9 && r4859.Nozzle == "EAA20" && r4859.GasId == 2 && r4859.Gas == "N2"
          && r4859.FeedGK == 12 && r4859.FeedMK == 2.4 && r4859.FeedKK == 2.4 && r4859.FeedRedGK == 12.2 && r4859.KerfGK == 0.4
          && r4859.PiercePcsMs == 45 && r4859.PiercePcsRedMs == 75 && r4859.PiercePcsTopsMs == 15 && r4859.AccelMs2 == 6 && r4859.AccelRedMs2 == 4
          && r4859.LttVariant == 1 && r4859.MaterialStandard == 0 && !r4859.IsTube && !r4859.IsInchTable && r4859.LaserOnly,
        "parser: rida 4859 tüübitud väljad (komakohad 7,9 / 2,4 / 12,2 / 0,4)");
    Check(r4859.PierceNormMs == null && r4859.PierceRedMs == null, "parser: -1000 torkeaeg → null");
    Check(table.Rows.Single(r => r.Id == 5010).FeedMK == null && table.Rows.Single(r => r.Id == 5010).FeedKK == 1.5, "parser: -1 ettenihe (MK) → null");
    var r5011 = table.Rows.Single(r => r.Id == 5011);
    Check(r5011.AccelRedMs2 == null && r5011.AccelMs2 == 2 && r5011.PiercePcsMs == null && r5011.PierceNormMs == 200 && !r5011.LaserOnly && r5011.Nozzle == "1.4",
        "parser: NULL kiirendus → null, PCS puudub, TNorm 200, laserOnly 0, düüs „1.4” jääb tekstiks");
    Check(table.Rows.Single(r => r.Id == 5040).Gas == "O2" && table.Rows.Single(r => r.Id == 5090).Gas == "AIR" && table.Rows.Single(r => r.Id == 5060).Gas == "AR"
          && LttValue.GasName(2) == "N2" && LttValue.GasName(-1) == "" && LttValue.GasId("AIR") == 4,
        "parser: gaasi id 1/2/3/4 → O2/N2/AR/AIR");
    Check(table.Rows.Single(r => r.Id == 5020).IsInchTable && table.Rows.Single(r => r.Id == 5020).NameVariant == "IA"
          && table.Rows.Single(r => r.Id == 5070).IsInchTable && !table.Rows.Single(r => r.Id == 5001).IsInchTable
          && LttValue.IsInchThickness(1.016) && LttValue.IsInchThickness(12.7) && !LttValue.IsInchThickness(2.5) && !LttValue.IsInchThickness(1.0) && !LttValue.IsInchThickness(25),
        "parser: tollitabel nimevariandist IA või tollipaksusest (1,016; 2,54; 12,7), mitte 1 / 2,5 / 25 mm");
    Check(r4859.ProcessCode == "S0" && r4859.NameVariant == "MD" && table.Rows.Single(r => r.Id == 4990).ProcessCode == "H0"
          && table.Rows.Single(r => r.Id == 4909).NameVariant == "MG" && table.Rows.Single(r => r.Id == 5080).ProcessCode == "" && table.Rows.Single(r => r.Id == 5080).NameVariant == "",
        "parser: protsessikood ja nimevariant nimest; vana nimekuju („32SU008N”) → tühi");
    Check(LttValue.Num("0,5") == 0.5 && LttValue.Num("0.5") == 0.5 && LttValue.Num("-1") == null && LttValue.Num("NULL") == null && LttValue.Num("") == null
          && LttValue.Int("-1") == -1 && LttValue.Format(2.5) == "2,5" && LttValue.Format(13) == "13",
        "LttValue: koma/punkt, negatiivne ja NULL → null, Format komaga");

    // Veergude järjekord võib muutuda: sama sisu teises järjekorras annab samad tüübitud väärtused.
    var shuffledNames = Fixtures.Names.Reverse().ToArray();
    var shuffledWidths = Fixtures.Widths.Reverse().ToArray();
    var shuffled = CuttingParameterFile.ParseFile(Fixtures.WriteRpt(dir, "shuffled.rpt", fixtureRows, shuffledNames, shuffledWidths));
    var s4859 = shuffled.Rows.Single(r => r.Id == 4859);
    Check(shuffled.ColumnNames[0] == "m_isTubeLtt" && s4859.FeedGK == 12 && s4859.PiercePcsRedMs == 75 && s4859.Gas == "N2" && s4859.LensInch == 7.9 && s4859.Name == r4859.Name,
        "parser: veerud nime järgi – vastupidises järjekorras fail annab samad väärtused");
    // Lühem viimane rida, LF ilma CR-ita ja puuduv lõpurida
    var lfText = File.ReadAllText(rpt).Replace("\r\n", "\n");
    lfText = lfText[..lfText.IndexOf("\n\n(", StringComparison.Ordinal)] + "\n";
    var lf = CuttingParameterFile.Parse(lfText);
    Check(lf.RowCount == fixtureRows.Count && lf.Fingerprint == table.Fingerprint, "parser: LF-realõpud ja puuduv lõpurida → sama tabel ja sõrmejälg");
    bool badDash = false;
    try { CuttingParameterFile.Parse("m_id m_x\n1 2\n"); } catch (InvalidDataException) { badDash = true; }
    Check(badDash, "parser: kriipsureata fail annab selge vea");

    // ── 2. Edasi-tagasi: rpt → rpt, xlsx, csv ─────────────────────────────────
    string rpt2 = Path.Combine(dir, "roundtrip.rpt");
    CuttingParameterFile.WriteRpt(table, rpt2);
    var again = CuttingParameterFile.ParseFile(rpt2);
    var origLines = File.ReadAllLines(rpt, Encoding.UTF8);
    var newLines = File.ReadAllLines(rpt2, Encoding.UTF8);
    bool dataIdentical = origLines.Take(fixtureRows.Count + 2).SequenceEqual(newLines.Take(fixtureRows.Count + 2))
                         && newLines[fixtureRows.Count + 3] == $"({fixtureRows.Count} rows affected)" && newLines.Last(l => l.Length > 0).StartsWith("Completion time: ");
    Check(dataIdentical && File.ReadAllBytes(rpt2).Take(3).SequenceEqual(new byte[] { 0xEF, 0xBB, 0xBF }) && File.ReadAllText(rpt2).Contains("\r\n") && !File.ReadAllText(rpt2).Replace("\r\n", "").Contains('\n'),
        "rpt → rpt: päis, kriipsud ja andmeread baidihaaval samad, BOM + CRLF, lõpurida");
    Check(again.Fingerprint == table.Fingerprint && again.Rows.Zip(table.Rows).All(p => p.First.Raw.SequenceEqual(p.Second.Raw)), "rpt → rpt → parse: Raw ja sõrmejälg samad");

    string xlsx = Path.Combine(dir, "ltt.xlsx");
    CuttingParameterFile.WriteXlsx(table, xlsx);
    var fromXlsx = CuttingParameterFile.ReadXlsx(xlsx);
    Check(fromXlsx.ColumnNames.SequenceEqual(table.ColumnNames) && fromXlsx.ColumnWidths.SequenceEqual(table.ColumnWidths) && fromXlsx.RowCount == table.RowCount
          && fromXlsx.Rows.Zip(table.Rows).All(p => p.First.Raw.SequenceEqual(p.Second.Raw)) && fromXlsx.Fingerprint == table.Fingerprint,
        "xlsx → xlsx: veerud, laiused (Info leht), Raw ja sõrmejälg samad");
    Check(fromXlsx.Rows.Single(r => r.Id == 4859).Raw[table.ColumnIndex("m_schnVorschub_MK")] == "2,4" && fromXlsx.Rows.Single(r => r.Id == 5011).Raw[table.ColumnIndex("m_schnBeschleuRed")] == "NULL"
          && fromXlsx.Rows.Single(r => r.Id == 5080).Raw[table.ColumnIndex("m_duesenDurchmesser")] == "1.40000",
        "xlsx: „2,4”, „NULL” ja düüs „1.40000” jäävad tekstiks");
    string rpt3 = Path.Combine(dir, "from_xlsx.rpt");
    CuttingParameterFile.WriteRpt(fromXlsx, rpt3);
    Check(File.ReadAllLines(rpt3, Encoding.UTF8).Take(fixtureRows.Count + 2).SequenceEqual(origLines.Take(fixtureRows.Count + 2)), "xlsx → rpt: andmeread baidihaaval nagu algne .rpt");
    string csv = Path.Combine(dir, "ltt.csv");
    CuttingParameterFile.WriteCsv(table, csv);
    var fromCsv = CuttingParameterFile.ReadCsv(csv);
    Check(fromCsv.ColumnNames.SequenceEqual(table.ColumnNames) && fromCsv.Rows.Zip(table.Rows).All(p => p.First.Raw.SequenceEqual(p.Second.Raw)) && fromCsv.Fingerprint == table.Fingerprint
          && File.ReadAllLines(csv)[0].TrimStart('﻿').StartsWith("m_id;m_bezeichnung;"),
        "csv → csv: eraldaja ;, Raw ja sõrmejälg samad");
    Check(CuttingParameterFile.Read(xlsx).Fingerprint == table.Fingerprint && CuttingParameterFile.Read(csv).Fingerprint == table.Fingerprint && CuttingParameterFile.Read(rpt).Fingerprint == table.Fingerprint,
        "Read: laiendi järgi .rpt / .xlsx / .csv");

    // ── 3. JSON hoidla (SettingsRepository) ───────────────────────────────────
    string cfg = Path.Combine(dir, "ConfigData");
    Directory.CreateDirectory(cfg);
    var repo = new SettingsRepository(cfg);
    Check(await repo.LoadCuttingParametersAsync() == null && repo.LastCuttingParametersError.Length == 0, "hoidla: puuduv cutting_parameters.json → null ilma veata");
    await repo.SaveCuttingParametersAsync(table);
    var loaded = await repo.LoadCuttingParametersAsync();
    Check(loaded != null && loaded.RowCount == table.RowCount && loaded.ColumnNames.SequenceEqual(table.ColumnNames) && loaded.ColumnWidths.SequenceEqual(table.ColumnWidths)
          && loaded.Rows.Zip(table.Rows).All(p => p.First.Raw.SequenceEqual(p.Second.Raw)) && loaded.Fingerprint == table.Fingerprint
          && loaded.SourceFile == table.SourceFile && loaded.ImportedAt == table.ImportedAt && loaded.SourceBytes == table.SourceBytes,
        "hoidla: salvesta → laadi: read, laiused, päritolu ja sõrmejälg samad");
    Check(loaded!.Rows.Single(r => r.Id == 4859).FeedKK == 2.4 && loaded.Rows.Single(r => r.Id == 5011).AccelRedMs2 == null, "hoidla: tüübitud read ehitatakse laadimisel uuesti");
    var json = File.ReadAllText(Path.Combine(cfg, SettingsRepository.CuttingParametersFileName));
    Check(json.Contains("\"schema_version\":1") && json.Contains("\"provenance\"") && json.Contains("\"fingerprint\"") && !json.Contains("\n"), "hoidla: kompaktne JSON päritoluga");
    File.WriteAllText(Path.Combine(cfg, SettingsRepository.CuttingParametersFileName), "{ \"columns\": [\"m_id\"], \"rows\": [[\"1\"");
    Check(await repo.LoadCuttingParametersAsync() == null && repo.LastCuttingParametersError.Contains("vigane"), "hoidla: vigane JSON → null + veateade, erindit ei visata");
    File.WriteAllText(Path.Combine(cfg, SettingsRepository.CuttingParametersFileName), "{ \"schema_version\": 1, \"rows\": [] }");
    Check(await repo.LoadCuttingParametersAsync() == null && repo.LastCuttingParametersError.Length > 0, "hoidla: veergudeta JSON → null + veateade");
    foreach (var f in new[] { "machines.json", "materials.json" }) File.Copy(Path.Combine(AppContext.BaseDirectory, "ConfigData", f), Path.Combine(cfg, f), true);
    await repo.ValidateKnownConfigFilesAsync();
    Check((await repo.LoadMachinesAsync()).Count > 0, "hoidla: vigane cutting_parameters.json ei peata konfiguratsiooni laadimist");

    // ── 3b. Serverist sünkroonimine: sama kontroll kui impordil, sama sisu ei kirjuta, erinev sisu varundab ──
    string lttPath = Path.Combine(cfg, SettingsRepository.CuttingParametersFileName);
    await repo.SaveCuttingParametersAsync(table);
    var good = File.ReadAllBytes(lttPath);
    Check(SettingsRepository.ValidateServerCuttingParameters(good).Fingerprint == table.Fingerprint, "sünk: korrektne serveri fail läbib kontrolli, sõrmejälg sama");
    bool Refuses(string body, string reason)
    {
        try { SettingsRepository.ValidateServerCuttingParameters(Encoding.UTF8.GetBytes(body)); return false; }
        catch (InvalidDataException ex) { return ex.Message.Contains(reason); }
    }
    Check(Refuses("{ \"columns\": [\"m_id\"], \"rows\": [[\"1\"", "vigane") && Refuses("{ \"schema_version\": 1, \"rows\": [] }", "veerud või read puuduvad")
          && Refuses("{ \"columns\": [\"m_id\"], \"rows\": [] }", "ühtegi andmerida") && Refuses("{ \"columns\": [\"m_id\", \"m_gruppe\"], \"rows\": [[\"1\", \"TC30\"]] }", "m_laserLeistung"),
        "sünk: katkine JSON, veergudeta, ridadeta või kohustusliku veeruta fail → keeldub põhjusega");
    string[] Backups() => Directory.GetFiles(cfg, SettingsRepository.CuttingParametersFileName + ".backup_*");
    await repo.ApplyServerCuttingParametersAsync(good);
    Check(Backups().Length == 0 && repo.LastCuttingParametersSyncMessage.Contains("samad") && File.ReadAllBytes(lttPath).SequenceEqual(good),
        "sünk: samad baidid → faili ei kirjutata ega varundata");
    var spaced = Encoding.UTF8.GetBytes("{ " + Encoding.UTF8.GetString(good)[1..]);
    await repo.ApplyServerCuttingParametersAsync(spaced);
    Check(Backups().Length == 0 && repo.LastCuttingParametersSyncMessage.Contains("sama sisuga") && File.ReadAllBytes(lttPath).SequenceEqual(good),
        "sünk: sama sisu teisel failikujul → sõrmejälg sama, faili ei kirjutata");
    var smallRepo = new SettingsRepository(Path.Combine(dir, "server"));
    await smallRepo.SaveCuttingParametersAsync(CuttingParameterFile.ParseFile(Fixtures.WriteRpt(dir, "small.rpt", Fixtures.Rows().Take(5).ToList())));
    var changed = File.ReadAllBytes(Path.Combine(dir, "server", SettingsRepository.CuttingParametersFileName));
    await repo.ApplyServerCuttingParametersAsync(changed);
    Check(Backups().Length == 1 && File.ReadAllBytes(Backups()[0]).SequenceEqual(good) && File.ReadAllBytes(lttPath).SequenceEqual(changed)
          && repo.LastCuttingParametersSyncMessage.Contains("5 rida") && repo.LastCuttingParametersSyncMessage.Contains(Path.GetFileName(Backups()[0]))
          && (await repo.LoadCuttingParametersAsync())!.RowCount == 5,
        "sünk: erinev tabel → eelmine fail varukoopiasse, uus kasutusele, teade nimetab varukoopia");
    bool refused = false;
    try { await repo.ApplyServerCuttingParametersAsync(Encoding.UTF8.GetBytes("{ \"columns\": [\"m_id\"], \"rows\": [] }")); }
    catch (InvalidDataException) { refused = true; }
    Check(refused && Backups().Length == 1 && File.ReadAllBytes(lttPath).SequenceEqual(changed), "sünk: vigane serveri fail → kohalik tabel ja varukoopia jäävad puutumata");

    // ── 4. Materjal ja rea valik ──────────────────────────────────────────────
    MaterialConfig Mat(string group, string mark, double t) => new() { Key = $"{group}__{mark}__{t}", Group = group, Mark = mark, ThicknessMm = t, Density = 7.85 };
    foreach (var (g, m, ltt) in new[]
             {
                 ("must_teras", "S355 J2+N", "1.0038"), ("must_teras", "DC01", "1.0038"), ("roostevaba", "EN1.4301 2B", "1.4301"), ("roostevaba", "AiSi321 KLIENDI MAT", "1.4301"),
                 ("alumiinium", "AW5754 H111", "AlMg3"), ("must_teras", "AW5754", "AlMg3"), ("eri", "Messing CW508L", "CuZn"), ("eri", "vask (CW008A)", "Cu"),
                 ("eri", "DX51D+Z275", "1.0038"), ("eri", "Titaan Grade 2", "Ti"), ("roostevaba", "Kumm (kliendi materjal)", ""), ("roostevaba", "Aisi5140 kliendi mat", ""),
                 ("eri", "Vedruteras C75S+ QT", ""),
             })
        Check(LttCutTimeModel.ResolveMaterial(Mat(g, m, 2), out _) == ltt, $"materjal: {g} / {m} → {(ltt.Length == 0 ? "LTT-s puudub" : ltt)}");
    LttCutTimeModel.ResolveMaterial(Mat("eri", "DX51D+Z275", 2), out var zincNote);
    Check(zincNote.Contains("tsingitud"), "materjal: tsingitud → 1.0038 märkusega");

    MachineConfig Machine(string group = "TC30", int power = 6000, string gas = "", double? lens = null, bool enabled = true)
        => new() { Id = "star12", Name = "Star 12", LttGroup = group, LttPowerW = power, LttGas = gas, LttLensInch = lens, LttEnabled = enabled };
    var tc30 = Machine();
    var al = Mat("alumiinium", "AW5754 H22", 2);
    var exact = LttCutTimeModel.Lookup(table, tc30, al, 2, "");
    Check(exact.Usable && exact.Match!.RowId == 4859 && !exact.Match.Interpolated && exact.Gas == "N2" && exact.Reason.Length == 0,
        $"valik: AlMg3 2 mm automaatne → rida 4859 (variant 1, standard 0, sagedasim objektiiv 7,9″, S0): {exact.Match!.Description}");
    Check(LttCutTimeModel.Lookup(table, Machine(lens: 9.8), al, 2, "").Match!.RowId == 4990, "valik: masina eelistatud objektiiv 9,8″ → rida 4990 (standard 0 enne MG-standardit 3)");
    Check(exact.Match.Description.StartsWith("LTT TC30 6 kW N2 AlMg3 2 mm, rida 4859") && exact.Match.Description.Contains("7,9″") && exact.Match.Description.Contains("EAA20"),
        "valik: kirjeldus grupi, võimsuse, gaasi, materjali, paksuse, rea, objektiivi ja düüsiga");
    var ss3 = LttCutTimeModel.Lookup(table, tc30, Mat("roostevaba", "EN1.4301 2B", 3), 3, "").Match!;
    Check(ss3.RowId == 5010 && ss3.FeedMmMin(LttContourClass.MK) == 1.5 && ss3.FeedMmMin(LttContourClass.KK) == 1.5 && ss3.FeedMmMin(LttContourClass.GK) == 6,
        "valik: MK ettenihe puudub (-1) → KK ettenihe");
    var interp = LttCutTimeModel.Lookup(table, tc30, Mat("alumiinium", "AW5754", 1.016), 1.016, "").Match!;
    Check(interp.Interpolated && interp.RowLo.Id == 5002 && interp.RowHi.Id == 4859 && Near(interp.Weight, 0.016), "valik: tollirida 1,016 mm jäetakse välja → interpolatsioon 1–2 mm");
    var steel2 = LttCutTimeModel.Lookup(table, tc30, Mat("must_teras", "S355", 2), 2, "").Match!;
    Check(steel2.Interpolated && steel2.RowLo.Id == 5091 && steel2.RowHi.Id == 5042 && steel2.Gas == "N2", "valik: torurida 2 mm jäetakse välja → 1.0038 N2 interpolatsioon 1–3 mm");
    Check(LttCutTimeModel.Lookup(table, tc30, Mat("must_teras", "S355", 5), 5, "").Match!.RowId == 5041 && LttCutTimeModel.Lookup(table, tc30, Mat("must_teras", "S355", 5), 5, "").Gas == "O2",
        "gaas: automaatne must teras 5 mm → ainult O2 rida → O2");
    Check(LttCutTimeModel.Lookup(table, tc30, Mat("must_teras", "S355", 3), 3, "").Match!.RowId == 5042, "gaas: automaatne must teras 3 mm → N2 (eelistatud, kui rida on)");
    Check(LttCutTimeModel.Lookup(table, tc30, Mat("must_teras", "S355", 3), 3, "O2").Match!.RowId == 5040, "gaas: valitud O2 3 mm → O2 rida 5040");
    Check(LttCutTimeModel.Lookup(table, tc30, Mat("must_teras", "S355", 1), 1, "AIR").Match!.RowId == 5090 && LttCutTimeModel.Lookup(table, tc30, Mat("must_teras", "S355", 1), 1, "").Match!.RowId == 5091,
        "gaas: valitud AIR 1 mm → AIR rida; automaatne → N2");
    Check(LttCutTimeModel.Lookup(table, Machine(gas: "O2"), Mat("must_teras", "S355", 3), 3, "").Match!.RowId == 5040, "gaas: masina vaikegaas O2 → O2 rida, kui valik on automaatne");
    var ssO2 = LttCutTimeModel.Lookup(table, tc30, Mat("roostevaba", "EN1.4301", 3), 3, "O2");
    Check(!ssO2.Usable && ssO2.Gas == "O2" && ssO2.Match == null && ssO2.Reason.Contains("valitud gaasiga O2 rida puudub"),
        "gaas: kasutaja valitud O2 säilib ka puuduva roostevaba LTT rea korral; automaatset N2 asendust ei tehta");
    Check(LttCutTimeModel.Lookup(table, tc30, Mat("eri", "Titaan Grade 2", 2), 2, "").Match!.RowId == 5060, "gaas: titaan automaatne → argoon (AR) enne N2");
    // Praktika gaas (BySofti kalibreering, PricingService annab CutTimeModel.ResolveGas tulemuse): automaatsel valikul N2/O2 vaikimisi ees,
    // valitud gaasi ja masina vaikegaasi järel; kui praktika gaasiga rida puudub, jääb allikasse märkus.
    var ms3 = Mat("must_teras", "S355 J2+N", 3);
    var practiceO2 = LttCutTimeModel.Lookup(table, tc30, ms3, 3, "", "O2");
    Check(practiceO2.Match!.RowId == 5040 && practiceO2.Gas == "O2" && practiceO2.Note.Length == 0, "gaas: praktikas O2 (BySoft) → O2 rida 5040 automaatse N2 asemel, märkuseta");
    var practiceAir = LttCutTimeModel.Lookup(table, tc30, ms3, 3, "", "AIR");
    Check(practiceAir.Match!.RowId == 5042 && practiceAir.Gas == "N2" && practiceAir.Note.Contains("praktikas AIR (BySoft)") && practiceAir.Note.Contains("gaas N2"),
        $"gaas: praktikas AIR, LTT-s 3 mm AIR rida puudub → N2 märkusega: {practiceAir.Note}");
    Check(LttCutTimeModel.Lookup(table, tc30, ms3, 3, "N2", "O2").Match!.RowId == 5042 && LttCutTimeModel.Lookup(table, Machine(gas: "N2"), ms3, 3, "", "O2").Match!.RowId == 5042
          && LttCutTimeModel.Lookup(table, Machine(gas: "N2"), ms3, 3, "", "O2").Note.Length == 0 && LttCutTimeModel.Lookup(table, tc30, ms3, 3, "", "").Match!.RowId == 5042,
        "gaas: valitud gaas ja masina vaikegaas on praktika gaasist ees (märkuseta); praktika puudumisel automaatne N2");
    var half = LttCutTimeModel.Lookup(table, tc30, Mat("alumiinium", "AW5754", 2.5), 2.5, "").Match!;
    Check(half.Interpolated && half.RowLo.Id == 4859 && half.RowHi.Id == 5001 && Near(half.Weight, 0.5) && Near(half.FeedMmMin(LttContourClass.GK), 1 / (0.5 / 12 + 0.5 / 9))
          && Near(half.PierceMs(LttContourClass.GK), 52.5) && Near(half.PierceMs(LttContourClass.KK), 87.5) && half.Description.Contains("read 4859/5001") && half.Key.Contains("4859/5001"),
        "paksus: 2,5 mm → interpoleeritud 2–3 mm: 1/v lineaarne, torge lineaarne, kirjeldus ja räsivõti ridadega");
    var clamped = LttCutTimeModel.Lookup(table, tc30, Mat("alumiinium", "AW5754", 3.8), 3.8, "");
    Check(clamped.Match is { Clamped: true, RowId: 5001 } && !clamped.Usable && clamped.Reason.Contains("väljaspool") && clamped.Match.Description.StartsWith("lähim LTT rida 3 mm"),
        $"paksus: 3,8 mm (kuni 1 mm üle 3 mm) → lähim rida, Clamped, aega ei anna: {clamped.Reason}");
    var far = LttCutTimeModel.Lookup(table, tc30, Mat("alumiinium", "AW5754", 5), 5, "");
    Check(far.Match == null && far.Reason.Contains("väljaspool") && far.Reason.Contains("1–3 mm"), $"paksus: 5 mm → rida puudub: {far.Reason}");
    Check(LttCutTimeModel.Lookup(table, new MachineConfig { Id = "disc" }, al, 2, "").Reason.Contains("pole LTT grupiga seotud")
          && LttCutTimeModel.Lookup(table, Machine(enabled: false), al, 2, "").Reason.Contains("pole LTT grupiga seotud")
          && LttCutTimeModel.Lookup(null, tc30, al, 2, "").Reason == "LTT tabel puudub"
          && LttCutTimeModel.Lookup(table, tc30, Mat("roostevaba", "Kumm", 2), 2, "").Reason.Contains("pole LTT tabelis")
          && LttCutTimeModel.Lookup(table, Machine("TC44", 24000), Mat("roostevaba", "EN1.4301", 2), 2, "").Reason.Contains("materjalil 1.4301 pole ridu")
          && LttCutTimeModel.Lookup(table, Machine("TC99", 6000), al, 2, "").Reason.Contains("pole lehetabeli ridu"),
        "valik: sidumata masin, keelatud LTT, tabel puudub, materjal / grupp puudub → põhjus");
    Check(LttCutTimeModel.Lookup(table, Machine("TC44", 24000), al, 2, "").Match!.RowId == 23073 && LttCutTimeModel.Lookup(table, Machine("TC44", 24000), al, 2, "").Gas == "O2",
        "valik: TC44 24 kW AlMg3 2 mm → O2 rida 23073 (ainus)");
    var tc3 = LttCutTimeModel.Lookup(table, Machine("TC3", 2000), Mat("must_teras", "S235", 1), 1, "").Match!;
    Check(tc3.RowId == 5011 && tc3.PierceMs(LttContourClass.GK) == 200 && tc3.PierceMs(LttContourClass.KK) == 300, "torge: PCS puudub → TNorm/TRed (vana masin TC3)");
    var cu = LttCutTimeModel.Lookup(table, tc30, Mat("eri", "vask", 2), 2, "").Match!;
    Check(cu.RowId == 5050 && cu.PierceMs(LttContourClass.GK) == 0 && cu.PierceMs(LttContourClass.KK) == 0, "torge: kõik -1000 → 0");
    var topsRaw = CuttingParameterRow.FromRaw(table.Rows.Single(r => r.Id == 4859).Raw.ToArray(), CuttingParameterTable.BuildIndex(table.ColumnNames));
    topsRaw.PiercePcsMs = null; topsRaw.PierceNormMs = null; topsRaw.PiercePcsTopsMs = 16; topsRaw.PiercePcsRedMs = null; topsRaw.PierceRedMs = null; topsRaw.PiercePcsRedTopsMs = 33;
    Check(LttMatch.Pierce(topsRaw, LttContourClass.GK) == 16 && LttMatch.Pierce(topsRaw, LttContourClass.KK) == 33, "torge: PCS ja TNorm puuduvad → _Tops");
    // Kohatäide: tabelis on torkeaja väärtustena ≤ 1 ms ainult 0 ja 1 (TC44 ridadel TPCSRed = 1 ms, päris väärtus _Tops veerus) → loetakse määramata.
    topsRaw.PiercePcsMs = 0; topsRaw.PierceNormMs = 1; topsRaw.PiercePcsRedMs = 1; topsRaw.PierceRedMs = 0; topsRaw.PiercePcsRedTopsMs = null;
    Check(LttMatch.Pierce(topsRaw, LttContourClass.GK) == 16 && LttMatch.PierceOrNull(topsRaw, LttContourClass.KK) == null && LttMatch.Pierce(topsRaw, LttContourClass.KK) == 0
          && LttCutTimeModel.PlaceholderPierceMs == 1 && LttMatch.PierceOrNull(new CuttingParameterRow { PiercePcsMs = 1.5 }, LttContourClass.GK) == 1.5,
        "torge: 0 ja 1 ms on kohatäide (→ _Tops või puudub), 1,5 ms on väärtus");
    var r23931 = table.Rows.Single(r => r.Id == 23931);
    Check(r23931.PiercePcsRedMs == 1 && LttMatch.PierceOrNull(r23931, LttContourClass.GK) == null && LttMatch.Pierce(r23931, LttContourClass.GK) == 0 && LttMatch.Pierce(r23931, LttContourClass.KK) == 500,
        "torge: TC44 rida (PCS/TNorm -1000, _Tops -1, PCS red 1 ms) → GK puudub, KK PCSRed_Tops 500 ms (mitte kohatäide 1 ms)");
    var tc44 = Machine("TC44", 24000);
    var ms6 = Mat("must_teras", "S355 J2+N", 6);
    var m6 = LttCutTimeModel.Lookup(table, tc44, ms6, 6, "").Match!;
    var m7 = LttCutTimeModel.Lookup(table, tc44, Mat("must_teras", "S355 J2+N", 7), 7, "").Match!;
    var m8 = LttCutTimeModel.Lookup(table, tc44, Mat("must_teras", "S355 J2+N", 8), 8, "").Match!;
    Check(m6.RowId == 23931 && !m6.HasPierce(LttContourClass.GK) && m6.HasPierce(LttContourClass.KK) && m6.PierceMs(LttContourClass.GK) == 0 && m6.PierceMs(LttContourClass.KK) == 500
          && m8.HasPierce(LttContourClass.GK) && m8.PierceMs(LttContourClass.GK) == 900
          && m7.Interpolated && !m7.HasPierce(LttContourClass.GK) && m7.PierceMs(LttContourClass.GK) == 0 && m7.HasPierce(LttContourClass.KK) && Near(m7.PierceMs(LttContourClass.KK), 850),
        "torge: HasPierce klassi kaupa; interpoleeritud 7 mm: GK puudub (6 mm real pole) → 0, mitte pool 8 mm torkest; KK 500–1200 → 850");
    Check(LttCutTimeModel.UsableRows(table, "TC30", 6000).All(r => !r.IsTube && !r.IsInchTable && r.FeedGK > 0) && LttCutTimeModel.UsableRows(table, "TC30", 6000).Count == 16,
        "UsableRows: TC30 6 kW ilma toru- ja tolliridadeta = 16");

    // ── 5. Aja valem ─────────────────────────────────────────────────────────
    var part = new List<ContourInfo>
    {
        new() { LengthMm = 300, BBoxWMm = 100, BBoxHMm = 50, IsOuter = true, CornerCount = 4 },
        new() { LengthMm = 8 * Math.PI, BBoxWMm = 8, BBoxHMm = 8 },
        new() { LengthMm = 8 * Math.PI, BBoxWMm = 8, BBoxHMm = 8 },
    };
    var match = exact.Match!;
    // Käsitsi: v_GK = 12 m/min = 200 mm/s = 0,2 m/s; v_KK = 2,4 m/min = 40 mm/s = 0,04 m/s; a = 1,75; lisaaeg 0,04
    double vG = 12 * 1000 / 60.0, vK = 2.4 * 1000 / 60.0, a = 1.75, oh = 0.04;
    double outer = 300 / vG + 0.045 + 4 * (12 / 60.0 / a) + 12 / 60.0 / a + oh;
    double hole = 8 * Math.PI / vK + 0.075 + 2.4 / 60.0 / a + oh;
    double expected = outer + 2 * hole;
    var t1 = LttCutTimeModel.PartTime(match, part, 2, new LttTimeOptions(5, 15, a, oh));
    Check(Near(t1.TotalS, expected, 1e-3) && Near(t1.TotalS, 3.6888, 1e-3), $"aeg: 100×50 + 2×Ø8, 12/2,4 m/min, 45/75 ms, a 1,75, lisaaeg 0,04 → {Inv(t1.TotalS)} s (käsitsi {Inv(expected)})");
    Check(Near(t1.CutS, 300 / vG + 2 * 8 * Math.PI / vK, 1e-6) && Near(t1.PierceS, 0.045 + 0.15, 1e-9) && Near(t1.MotionS, 5 * 12 / 60.0 / a + 2 * 2.4 / 60.0 / a + 3 * oh, 1e-9) && t1.Corners == 4
          && !t1.PierceMissing && t1.MissingPierceClasses.Length == 0,
        "aeg: lõige / torked / nurgad+algus-lõpp+lisaaeg eraldi; torkeajad olemas");
    var t2 = LttCutTimeModel.PartTime(match, part, 2, LttTimeOptions.Default);
    double expected2 = 300 / vG + 0.045 + 5 * (12 / 60.0 / 1.8) + 2 * (8 * Math.PI / vK + 0.075 + 2.4 / 60.0 / 1.8);
    Check(Near(t2.TotalS, expected2, 1e-6) && LttTimeOptions.Default.CornerAccelMs2 == 1.8 && LttTimeOptions.Default.ContourOverheadS == 0,
        $"aeg: vaikeseaded a = 1,8 m/s², lisaaeg 0 → {Inv(t2.TotalS)} s");
    Check(t1.ClassSummary == "GK 1 × 300 mm; KK 2 × 25 mm; 4 nurka" && t1.Count(LttContourClass.KK) == 2, $"aeg: klasside kokkuvõte „{t1.ClassSummary}”");
    var noCorners = LttCutTimeModel.PartTime(match, new[] { new ContourInfo { LengthMm = 300, BBoxWMm = 100, BBoxHMm = 50, IsOuter = true, CornerCount = 0 } }, 2, new LttTimeOptions(5, 15, a, oh));
    var fourCorners = LttCutTimeModel.PartTime(match, new[] { new ContourInfo { LengthMm = 300, BBoxWMm = 100, BBoxHMm = 50, IsOuter = true, CornerCount = 4 } }, 2, new LttTimeOptions(5, 15, a, oh));
    Check(Near(fourCorners.TotalS - noCorners.TotalS, 4 * 12 / 60.0 / a, 1e-9), "aeg: iga nurk maksab v/a (12 m/min, 1,75 m/s² → 0,114 s)");
    var hole8 = new ContourInfo { LengthMm = 25, BBoxWMm = 8, BBoxHMm = 8 };
    Check(LttCutTimeModel.Classify(hole8, 2, 5, 15) == LttContourClass.KK && LttCutTimeModel.Classify(hole8, 1, 5, 15) == LttContourClass.MK
          && LttCutTimeModel.Classify(new ContourInfo { LengthMm = 600, BBoxWMm = 200, BBoxHMm = 200 }, 2, 5, 15) == LttContourClass.GK
          && LttCutTimeModel.Classify(new ContourInfo { LengthMm = 25, BBoxWMm = 8, BBoxHMm = 8, IsOuter = true }, 2, 5, 15) == LttContourClass.GK
          && LttCutTimeModel.Classify(new ContourInfo { LengthMm = 59, BBoxWMm = 25, BBoxHMm = 8 }, 2, 5, 15) == LttContourClass.MK,
        "klass: Ø8 auk 2 mm → KK, 1 mm → MK; 200 mm auk → GK; välispiir alati GK; pilu 25×8 2 mm → MK (suurim külg)");
    var mkTime = LttCutTimeModel.PartTime(ss3, new[] { new ContourInfo { LengthMm = 60, BBoxWMm = 30, BBoxHMm = 30 } }, 3, new LttTimeOptions(5, 15, a, 0));
    Check(Near(mkTime.CutS, 60 / (1.5 * 1000 / 60.0), 1e-9) && Near(mkTime.PierceS, 0.1, 1e-9), "aeg: MK klass ilma MK ettenihketa → KK ettenihe, torge PCS (mitte PCS red)");
    // Torkeaeg puudub: torge 0 s (mitte vaikeväärtus) ja detail märgitakse klassi kaupa; 6 mm-l on Ø8 auk KK (≤ 5 × t).
    var noPierce6 = LttCutTimeModel.PartTime(m6, part, 6, LttTimeOptions.Default);
    Check(noPierce6.PierceMissing && noPierce6.MissingPierceClasses == "GK" && Near(noPierce6.PierceS, 2 * 0.5, 1e-9) && noPierce6.Count(LttContourClass.KK) == 2,
        $"aeg: GK torkeaeg puudub → torge 0 s välispiirile, KK torked 2 × 0,5 s, märge „{noPierce6.MissingPierceClasses}”");
    var noPierceBoth = LttCutTimeModel.PartTime(cu, part, 2, LttTimeOptions.Default);
    Check(noPierceBoth.PierceMissing && noPierceBoth.MissingPierceClasses == "GK, KK" && noPierceBoth.PierceS == 0, "aeg: kõik torkeajad -1000 → torge 0, märge „GK, KK”");
    Check(!LttCutTimeModel.PartTime(m8, part, 8, LttTimeOptions.Default).PierceMissing && LttCutTimeModel.PartTime(m7, part, 7, LttTimeOptions.Default).MissingPierceClasses == "GK",
        "aeg: 8 mm real torked olemas; interpoleeritud 7 mm GK puudub");

    // ── 6. Kontuurid geomeetriast ─────────────────────────────────────────────
    List<Point2D> Rect(double w, double h, double x0 = 0, double y0 = 0) => new() { new(x0, y0), new(x0 + w, y0), new(x0 + w, y0 + h), new(x0, y0 + h) };
    var rect = ContourGeometry.Analyze(Rect(100, 50), true, true);
    Check(Near(rect.LengthMm, 300) && rect.BBoxWMm == 100 && rect.BBoxHMm == 50 && rect.CornerCount == 4 && rect.IsOuter && !rect.IsOpen, "kontuur: ristkülik 100×50 → 300 mm, 4 nurka");
    var oct = new List<Point2D> { new(2.8, 0), new(97.2, 0), new(100, 2.8), new(100, 47.2), new(97.2, 50), new(2.8, 50), new(0, 47.2), new(0, 2.8) };
    Check(ContourGeometry.Analyze(oct, true, true).CornerCount == 8, "kontuur: 45° faasidega ristkülik → 8 nurka (à 45°)");
    var circle = Enumerable.Range(0, 72).Select(i => new Point2D(4 * Math.Cos(i * Math.PI / 36), 4 * Math.Sin(i * Math.PI / 36))).ToList();
    var circ = ContourGeometry.Analyze(circle, true, false);
    Check(circ.CornerCount == 0 && Near(circ.BBoxWMm, 8, 1e-9) && Near(circ.LengthMm, 72 * 2 * 4 * Math.Sin(Math.PI / 72), 1e-9), "kontuur: 5° sammuga tükeldatud Ø8 ring → 0 nurka, kast 8×8");
    var tiny = Enumerable.Range(0, 16).Select(i => new Point2D(Math.Cos(i * Math.PI / 8), Math.Sin(i * Math.PI / 8))).ToList();
    Check(ContourGeometry.Analyze(tiny, true, false).CornerCount == 0, "kontuur: r = 1 mm ring 22,5° sammuga (kõõl 0,39 mm) → tükeldustipud ei ole nurgad");
    var gapped = new List<Point2D> { new(0, 0), new(99.9, 0), new(100, 0.1), new(100, 50), new(0, 50) };
    Check(ContourGeometry.CountCorners(gapped, true) == 4, "kontuur: suletud pilu 0,14 mm nurgas → ikka 4 nurka (lühike lõik liidetakse)");
    var open = ContourGeometry.Analyze(new List<Point2D> { new(0, 0), new(50, 0), new(50, 20) }, false, false);
    Check(open.IsOpen && open.CornerCount == 1 && Near(open.LengthMm, 70), "kontuur: avatud joon → 1 nurk, 70 mm, avatud");
    var outlines = new List<List<Point2D>> { Rect(100, 50).Append(new Point2D(0, 0)).ToList(), Rect(10, 10, 20, 20).Append(new Point2D(20, 20)).ToList(), circle.Select(p => new Point2D(p.X + 70, p.Y + 25)).ToList() };
    var derived = ContourGeometry.FromOutlines(outlines);
    Check(derived.Count == 3 && derived[0].IsOuter && !derived[1].IsOuter && !derived[2].IsOuter && derived[1].CornerCount == 4 && derived[2].CornerCount == 0 && Near(derived[0].LengthMm, 300),
        "kontuur: Outlines-ist (korduva lõpp-punktiga rõngad) → välispiir sisalduvuse järgi, augud");
    var est = ContourGeometry.Estimate(100, 50, 300 + 2 * 25.13, 3);
    Check(est.Count == 3 && est[0].IsOuter && est[0].CornerCount == 4 && Near(est[0].LengthMm, 300) && Near(est[1].LengthMm, 25.13) && Near(est[1].BBoxWMm, 25.13 / Math.PI) && !est[1].IsOuter,
        "kontuur: kontuurideta hinnang = ristkülik 4 nurgaga + augud võrdse pikkusega");

    // ── 7. Eelisjärjekord PricingService'is ───────────────────────────────────
    var realRepo = new SettingsRepository(Path.Combine(AppContext.BaseDirectory, "ConfigData"));
    var cal = await realRepo.LoadCutTimeCalibrationAsync() ?? throw new Exception("FAIL: cut_time_calibration.json puudub");
    var rules = (await realRepo.LoadTechnologyRulesAsync()).Where(t => t.Enabled).ToList();
    var machines = (await realRepo.LoadMachinesAsync()).ToDictionary(m => m.Id);
    // Jüri 28.10: tarnitud masinatel on aja kordaja (laser1 1,17, fiiber 1,38, star12 1,82); lõikeaja mudeli testid kontrollivad aega ilma kordajata.
    foreach (var m in machines.Values) m.TimeMultiplier = 1.0;
    var settings = new AppSettings();
    Check(machines.Values.All(m => m.LttGroup.Length > 0 && m.LttPowerW > 0 && m.LttEnabled) && machines["laser1"].LttGroup == "TC44" && machines["laser1"].LttPowerW == 24000
          && machines["star12"].LttGroup == "TC30" && machines["star12"].LttPowerW == 8000 && machines["disc"].LttGroup == "TC41" && machines["disc"].LttPowerW == 8000
          && machines["fiiber"].LttGroup == "TC41" && machines["fiiber"].LttPowerW == 6000 && machines["gaas"].LttGroup == "TC16" && machines["gaas"].LttPowerW == 5000,
        "machines.json: kõik masinad LTT grupiga Masinagruppid.xlsx järgi (laser1 TC44 24 kW, star12 TC30 8 kW, disc TC41 8 kW, fiiber TC41 6 kW, gaas TC16 5 kW)");
    Check(machines.Values.All(m => m.LttCornerAccelMs2 == 1.8 && m.LttContourOverheadS == 0 && m.LttLensInch == null && m.LttGas == ""), "machines.json: nurga kiirendus 1,8, lisaaeg 0, objektiiv ja gaas automaatsed");
    var star12 = machines["star12"];
    CalcResult Calc(MachineConfig m, MaterialConfig mat, double t, string gas = "", CuttingParameterTable? ltt = null, IReadOnlyList<ContourInfo>? contours = null)
        => PricingService.Calculate(100, 50, 5000, 1200, t, 3, 1, mat, m, settings, rules, cal, gas, ltt, contours);
    // Sidumata masin (või LTT keelatud): sama aeg kui enne, CutTime.Calibration kuldväärtus 0,70615 min.
    var unmapped = new MachineConfig { Id = "star12", Name = "Star 12", HourlyRate = star12.HourlyRate, SetupTimeMin = star12.SetupTimeMin, PierceTimeSec = star12.PierceTimeSec };
    var disabled = new MachineConfig { Id = "star12", Name = "Star 12", HourlyRate = star12.HourlyRate, SetupTimeMin = star12.SetupTimeMin, PierceTimeSec = star12.PierceTimeSec, LttGroup = "TC30", LttPowerW = 6000, LttEnabled = false };
    var ms10 = Mat("must_teras", "S355 J2+N", 10);
    var g1 = Calc(unmapped, ms10, 10, "O2", table);
    Check(g1.CutTimeCalibrated && !g1.CutTimeLtt && Near(g1.CutTimeMin, 0.70615) && !g1.CutTimeSource.Contains("LTT") && g1.LttKey == "",
        $"eelisjärjekord: sidumata masin + LTT tabel → BySofti kalibreering nagu enne ({g1.CutTimeMin:0.0000} min, kuld 0,70615)");
    Check(Calc(disabled, ms10, 10, "O2", table).CutTimeMin == g1.CutTimeMin && Calc(disabled, ms10, 10, "O2", table).CutTimeSource == g1.CutTimeSource, "eelisjärjekord: LTT keelatud masinal → sama kui sidumata");
    Check(Calc(unmapped, ms10, 10, "O2", null).CutTimeMin == g1.CutTimeMin, "eelisjärjekord: tabelita → sama");
    var mapped = new MachineConfig { Id = "star12", Name = "Star 12", HourlyRate = star12.HourlyRate, SetupTimeMin = star12.SetupTimeMin, LttGroup = "TC30", LttPowerW = 6000 };
    var lttRes = Calc(mapped, al, 2, "", table, part);
    var lttTime = LttCutTimeModel.PartTime(exact.Match!, part, 2, LttTimeOptions.From(settings, mapped));
    Check(lttRes.CutTimeLtt && !lttRes.CutTimeCalibrated && !lttRes.CutTimeNearestLayer && lttRes.LttRowId == 4859 && lttRes.CutGas == "N2"
          && lttRes.CutTimeSource.StartsWith("LTT: LTT TC30 6 kW N2 AlMg3 2 mm, rida 4859") && lttRes.CutTimeSource.Contains("GK 1 × 300 mm")
          && Near(lttRes.CutTimeMin, lttTime.TotalS / 60, 1e-4) && Near(lttRes.CutTimeCutOnly, lttTime.CutS / 60, 1e-4) && Near(lttRes.CutTimePierceMin, lttTime.PierceS / 60, 1e-4)
          && Near(lttRes.CutTimeRapidMin, lttTime.MotionS / 60, 1e-4) && Near(lttRes.CutSpeedMmMin, 12000) && lttRes.KerfMm == 0.4 && lttRes.TechnologyRuleId == ""
          && lttRes.LttKey == table.Fingerprint + ":4859" && lttRes.LttClassSummary.Length > 0 && !lttRes.LttEstimatedContours && !lttRes.LttPierceMissing && !lttRes.LttInterpolated,
        $"eelisjärjekord: seotud masin + rida → LTT aeg {lttRes.CutTimeMin:0.0000} min, allikas „{lttRes.CutTimeSource}”");
    var estimated = Calc(mapped, al, 2, "", table, null);
    Check(estimated.CutTimeLtt && estimated.LttEstimatedContours && estimated.CutTimeSource.Contains("kontuurideta hinnang") && estimated.CutTimeMin > 0,
        "eelisjärjekord: kontuurideta rida → LTT ristküliku + aukude hinnang, märgitud");
    var q5 = PricingService.Calculate(100, 50, 5000, 1200, 2, 3, 5, al, mapped, settings, rules, cal, "", table, part);
    Check(q5.CutTimeMin == lttRes.CutTimeMin && Near(q5.SetupTimeMin, mapped.SetupTimeMin / 5) && Near(q5.CutCostEur, (q5.CutTimeMin + q5.SetupTimeMin) / 60 * mapped.HourlyRate, 1e-3),
        "eelisjärjekord: LTT aeg ei sõltu kogusest, seadistus jagatakse eraldi");
    var interp10 = Calc(mapped, ms10, 10, "O2", table);
    Check(interp10.CutTimeLtt && interp10.LttInterpolated && interp10.CutTimeSource.Contains("read 5041/5043 (interpoleeritud 5–20 mm)") && interp10.LttKey.Contains("5041/5043"),
        "eelisjärjekord: paksus kahe rea vahel → interpoleeritud LTT aeg (LttInterpolated), mõlemad read allikas ja räsivõtmes");
    var ms25 = Mat("must_teras", "S355 J2+N", 25);
    var g25 = Calc(unmapped, ms25, 25, "O2", table);
    var fallback = Calc(mapped, ms25, 25, "O2", table);
    Check(g25.CutTimeCalibrated && fallback.CutTimeCalibrated && !fallback.CutTimeLtt && fallback.CutTimeMin == g25.CutTimeMin
          && fallback.CutTimeSource.Contains("; LTT: LTT TC30 6 kW 1.0038: paksus 25 mm väljaspool") && fallback.LttReason.Length > 0,
        $"eelisjärjekord: seotud masin, LTT rida puudub (25 mm) → BySoft + põhjus: {fallback.CutTimeSource}");
    var noMat = Calc(new MachineConfig { Id = "star12", LttGroup = "TC44", LttPowerW = 24000 }, ms10, 10, "N2", table);
    Check(noMat.CutTimeCalibrated && noMat.CutTimeSource.Contains("LTT: LTT TC44 24 kW 1.0038: paksus 10 mm väljaspool ridu (6–8 mm, N2)"),
        $"eelisjärjekord: grupis pole seda paksust (TC44 1.0038 ainult 6–8 mm) → BySoft + põhjus: {noMat.CutTimeSource}");
    // L7 (Jüri, 07.10.2026): valitud O2 jääb kehtima ka siis, kui TC44 1.0038 ridadel on ainult N2; põhjus nimetab gaasi (mitte paksust), aeg tuleb BySoftilt O2-ga.
    var noMatO2 = Calc(new MachineConfig { Id = "star12", LttGroup = "TC44", LttPowerW = 24000 }, ms10, 10, "O2", table);
    Check(noMatO2.CutTimeCalibrated && noMatO2.CutGas == "O2" && !noMatO2.CutTimeLtt && noMatO2.CutTimeSource.Contains("LTT: LTT TC44 24 kW 1.0038 10 mm: valitud gaasiga O2 rida puudub (saadaval N2)"),
        $"eelisjärjekord (L7): TC44 1.0038 ainult N2 read, valitud O2 → O2 jääb, LTT põhjus „valitud gaasiga O2 rida puudub”: {noMatO2.CutTimeSource}");
    var rulesOnly = Calc(new MachineConfig { Id = "disc", Name = "Disc", LttGroup = "TC30", LttPowerW = 6000, HourlyRate = 95 }, ms25, 25, "O2", table);
    Check(!rulesOnly.CutTimeCalibrated && !rulesOnly.CutTimeLtt && rulesOnly.CutTimeSource.StartsWith("kalibreerimata") && rulesOnly.CutTimeSource.Contains("LTT:"),
        "eelisjärjekord: seotud masin ilma kalibreeringuta ja LTT reata → reeglid + põhjus");
    var clampedRes = Calc(mapped, Mat("alumiinium", "AW5754", 3.8), 3.8, "", table, part);
    Check(!clampedRes.CutTimeLtt && clampedRes.CutTimeSource.Contains("LTT:") && clampedRes.CutTimeSource.Contains("väljaspool"), "eelisjärjekord: Clamped rida ei anna LTT aega");
    // Torkeaeg puudub LTT reast (TC44 read): aeg on LTT-st, aga märgitud (LttPierceMissing, allikas), torge 0 s – mitte puhas „LTT”.
    var mapped44 = new MachineConfig { Id = "star12", Name = "Star 12", HourlyRate = star12.HourlyRate, SetupTimeMin = star12.SetupTimeMin, LttGroup = "TC44", LttPowerW = 24000 };
    var missing = Calc(mapped44, ms6, 6, "N2", table, part);
    Check(missing.CutTimeLtt && missing.LttPierceMissing && missing.LttRowId == 23931 && missing.CutTimeSource.Contains("; torkeaeg LTT reas puudub (GK), torge arvestatud 0 s")
          && Near(missing.CutTimePierceMin, 2 * 0.5 / 60, 1e-4) && missing.PierceTimeSec == 0 && missing.CutTimeMin > 0,
        $"eelisjärjekord: TC44 6 mm → LTT aeg torkeajata märkega: {missing.CutTimeSource}");
    Check(!Calc(mapped44, Mat("must_teras", "S355 J2+N", 8), 8, "N2", table, part).LttPierceMissing && Calc(mapped44, Mat("must_teras", "S355 J2+N", 7), 7, "N2", table, part).LttPierceMissing,
        "eelisjärjekord: 8 mm real torked olemas → puhas LTT; 7 mm interpolatsioon 6 mm reaga → märgitud");
    // Automaatne gaas järgib BySofti praktikat (CutTimeModel.ResolveGas): sünteetiline kalibreering ütleb, et star12 lõikab 3 mm must terast O2-ga.
    var calO2 = new CutTimeCalibration
    {
        Fingerprint = "TESTCAL00001",
        MaterialRules = { new CutTimeMaterialRule { Family = "must_teras", Groups = { "must_teras" } } },
        Entries = { new CutTimeCalibrationEntry { MachineId = "star12", Family = "must_teras", Gas = "O2", ThicknessMm = 3, CutSpeedMmMin = 3000, PierceTimeSec = 1, PartTimeSec = 5, N = 50, NRecent = 50 } },
    };
    Check(CutTimeModel.ResolveGas(calO2, "star12", ms3, 3, "") == "O2", "praktika gaas: sünteetiline kalibreering → O2");
    var practiceRes = PricingService.Calculate(100, 50, 5000, 1200, 3, 3, 1, ms3, mapped, settings, rules, calO2, "", table, part);
    var autoRes = PricingService.Calculate(100, 50, 5000, 1200, 3, 3, 1, ms3, mapped, settings, rules, null, "", table, part);
    var chosenRes = PricingService.Calculate(100, 50, 5000, 1200, 3, 3, 1, ms3, mapped, settings, rules, calO2, "N2", table, part);
    // L7 (Jüri, 07.10.2026): tühi gaas = materjali soovitus (must teras O2), kalibreeringust sõltumatult; valitud N2 võidab soovituse (rida 5042).
    // 2.7.15: kalibreeringuta tühi gaas andis N2 (5042). Praktika gaas jääb ainult materjalidele, millel soovitust pole (vt LttCutTimeModel.Lookup allpool).
    Check(practiceRes.CutTimeLtt && practiceRes.CutGas == "O2" && practiceRes.LttRowId == 5040 && !practiceRes.CutTimeSource.Contains("praktikas")
          && autoRes.CutTimeLtt && autoRes.CutGas == "O2" && autoRes.LttRowId == 5040
          && chosenRes.CutGas == "N2" && chosenRes.LttRowId == 5042 && !chosenRes.CutTimeSource.Contains("praktikas"),
        "eelisjärjekord (L7): tühi gaas = soovitus O2 (rida 5040) ka kalibreeringuta; valitud N2 võidab soovituse ja praktika (5042)");
    var ssMapped = Calc(mapped, Mat("roostevaba", "EN1.4301", 3), 3, "", table, part);
    var alMapped = Calc(mapped, al, 2, "", table, part);
    Check(ssMapped.CutTimeLtt && ssMapped.CutGas == "N2" && alMapped.CutTimeLtt && alMapped.CutGas == "N2",
        "eelisjärjekord (L7): tühi gaas roostevabal ja alumiiniumil = soovitus N2 → LTT N2 rida");
    var practiceGone = PricingService.Calculate(100, 50, 5000, 1200, 5, 3, 1, Mat("must_teras", "S355 J2+N", 5), mapped, settings, rules,
        new CutTimeCalibration { MaterialRules = { new CutTimeMaterialRule { Family = "must_teras", Groups = { "must_teras" } } },
            Entries = { new CutTimeCalibrationEntry { MachineId = "star12", Family = "must_teras", Gas = "N2", ThicknessMm = 5, CutSpeedMmMin = 2000, N = 5 } } }, "", table, part);
    // L7: tühi gaas must terasel = soovitus O2 → LTT O2 rida 5041 otse, BySofti praktika N2 ei loe (märkust „praktikas N2” ei tule).
    Check(practiceGone.CutTimeLtt && practiceGone.CutGas == "O2" && practiceGone.LttRowId == 5041 && !practiceGone.CutTimeSource.Contains("praktikas"),
        $"eelisjärjekord (L7): praktika N2, LTT-s 5 mm ainult O2, gaas tühi → soovitus O2, rida 5041: {practiceGone.CutTimeSource}");
    // Valitud N2: LTT-s 5 mm kohal N2 rida pole (on ainult O2 rida 5041) → N2 jääb (O2 vastu ei vahetata), aeg tuleb BySoftilt N2 kihist.
    var selectedGone = PricingService.Calculate(100, 50, 5000, 1200, 5, 3, 1, Mat("must_teras", "S355 J2+N", 5), mapped, settings, rules,
        new CutTimeCalibration { MaterialRules = { new CutTimeMaterialRule { Family = "must_teras", Groups = { "must_teras" } } },
            Entries = { new CutTimeCalibrationEntry { MachineId = "star12", Family = "must_teras", Gas = "N2", ThicknessMm = 5, CutSpeedMmMin = 2000, N = 5 } } }, "N2", table, part);
    Check(!selectedGone.CutTimeLtt && selectedGone.CutGas == "N2" && selectedGone.CutTimeCalibrated && selectedGone.LttRowId == 0
          && selectedGone.CutTimeSource.StartsWith("kalibreeritud: star12 must_teras N2 5 mm") && selectedGone.CutTimeSource.Contains("LTT: LTT TC30 6 kW 1.0038: paksus 5 mm väljaspool ridu"),
        $"eelisjärjekord (L7): valitud N2, LTT-s 5 mm ainult O2 → N2 jääb, ei vahetata O2 vastu: {selectedGone.CutTimeSource}");
    // Praktika gaas (BySofti kalibreering) kehtib ainult materjalil, millel soovitust pole (siis jõuab tühi gaas LttCutTimeModel.Lookup-ni):
    // praktika N2 puudub LTT-s → järgmine gaas O2 märkusega.
    var practiceLookup = LttCutTimeModel.Lookup(table, mapped, Mat("must_teras", "S355 J2+N", 5), 5, "", "N2");
    Check(practiceLookup.Usable && practiceLookup.Gas == "O2" && practiceLookup.Match!.RowId == 5041
          && practiceLookup.Note.Contains("praktikas N2 (BySoft), LTT TC30 6 kW 1.0038 5 mm N2-ga puudub, gaas O2"),
        $"LttCutTimeModel.Lookup: tühi gaas + praktika N2, LTT-s 5 mm ainult O2 → O2 märkusega: {practiceLookup.Note}");
    string H(string? key) => PricingService.MakeInputHash(100, 50, 2, 1, "k", 1200, 3, mapped, settings, "", "N2", cal.Fingerprint, key);
    Check(H(lttRes.LttKey) != H("") && H(lttRes.LttKey) != H("x:4860") && H(lttRes.LttKey) == H(table.Fingerprint + ":4859"), "auditi räsi sõltub LTT tabeli sõrmejäljest ja reast");

    // ── 7b. Lõikeaja allika lüliti (AppSettings.CutTimeSource, Seaded) ───────
    Check(CutTimeSources.Normalize(null) == "auto" && CutTimeSources.Normalize("") == "auto" && CutTimeSources.Normalize("x") == "auto"
          && CutTimeSources.Normalize(" LTT ") == "ltt" && CutTimeSources.Normalize("Calibration") == "calibration" && new AppSettings().CutTimeSource == "auto",
        "allikas: vaikimisi auto; tundmatu/tühi väärtus = auto; suur-väiketähed ja tühikud ei loe");
    var onlyLtt = new AppSettings { CutTimeSource = CutTimeSources.Ltt };
    var onlyCal = new AppSettings { CutTimeSource = CutTimeSources.Calibration };
    CalcResult CalcWith(AppSettings s, MachineConfig m, MaterialConfig mat, double t, string gas = "", CuttingParameterTable? ltt = null, IReadOnlyList<ContourInfo>? contours = null)
        => PricingService.Calculate(100, 50, 5000, 1200, t, 3, 1, mat, m, s, rules, cal, gas, ltt, contours);
    // auto = senine eelisjärjekord (sama kui vaikimisi seaded).
    var autoLtt = CalcWith(new AppSettings { CutTimeSource = "auto" }, mapped, al, 2, "", table, part);
    var autoFallback = CalcWith(new AppSettings { CutTimeSource = "auto" }, mapped, ms25, 25, "O2", table);
    Check(autoLtt.CutTimeLtt && autoLtt.CutTimeMin == lttRes.CutTimeMin && autoLtt.CutTimeSource == lttRes.CutTimeSource
          && autoFallback.CutTimeCalibrated && autoFallback.CutTimeMin == fallback.CutTimeMin && autoFallback.CutTimeSource == fallback.CutTimeSource,
        "allikas auto: LTT rida → LTT aeg; rida puudub → kalibreering, allikatekst nagu enne (režiimi ei mainita)");
    // ltt = ainult TruTops LTT: rida on → sama LTT aeg, allikas nimetab režiimi.
    var lttOnly = CalcWith(onlyLtt, mapped, al, 2, "", table, part);
    Check(lttOnly.CutTimeLtt && lttOnly.CutTimeMin == lttRes.CutTimeMin && lttOnly.LttRowId == 4859 && lttOnly.LttKey == lttRes.LttKey
          && lttOnly.CutTimeSource == lttRes.CutTimeSource + "; allikas: ainult TruTops LTT",
        $"allikas ltt: rida on → LTT aeg, režiim allikas: {lttOnly.CutTimeSource}");
    // ltt: rida puudub (25 mm) → EI kalibreeringut (auto annab kalibreeritud 25 mm), vaid reeglid; olek kalibreerimata + põhjus.
    var lttMissing = CalcWith(onlyLtt, mapped, ms25, 25, "O2", table);
    var pureRules = PricingService.Calculate(100, 50, 5000, 1200, 25, 3, 1, ms25, mapped, settings, rules, null, "O2", null);
    Check(!lttMissing.CutTimeLtt && !lttMissing.CutTimeCalibrated && !lttMissing.CutTimeNearestLayer && lttMissing.LttKey == "" && lttMissing.CutTimeMin > 0
          && !pureRules.CutTimeCalibrated && lttMissing.CutTimeMin == pureRules.CutTimeMin && lttMissing.CutTimeMin != fallback.CutTimeMin
          && lttMissing.TechnologyRuleId == pureRules.TechnologyRuleId
          && lttMissing.CutTimeSource.StartsWith("kalibreerimata: LTT rida puudub (allikas: ainult TruTops LTT); ")
          && lttMissing.CutTimeSource.Contains("; LTT: LTT TC30 6 kW 1.0038: paksus 25 mm väljaspool"),
        $"allikas ltt: rida puudub → reeglid (mitte kalibreering), kalibreerimata + põhjus: {lttMissing.CutTimeSource}");
    // ltt: sidumata masin → samuti reeglid, põhjus nimetab sidumata masina.
    var lttUnmapped = CalcWith(onlyLtt, unmapped, ms10, 10, "O2", table);
    Check(!lttUnmapped.CutTimeLtt && !lttUnmapped.CutTimeCalibrated && lttUnmapped.CutTimeMin != g1.CutTimeMin && lttUnmapped.CutTimeMin > 0
          && lttUnmapped.CutTimeSource.StartsWith("kalibreerimata: LTT rida puudub (allikas: ainult TruTops LTT); ")
          && lttUnmapped.CutTimeSource.EndsWith("; LTT: masin star12 pole LTT grupiga seotud"),
        $"allikas ltt: sidumata masin → reeglid, kalibreerimata + põhjus: {lttUnmapped.CutTimeSource}");
    // calibration = LTT vahele: seotud masin + LTT rida olemas → ikkagi BySofti kalibreering (g1 aeg), LTT rida ei mainita, režiim allikas.
    var calOnly = CalcWith(onlyCal, mapped, ms10, 10, "O2", table);
    Check(!calOnly.CutTimeLtt && calOnly.CutTimeCalibrated && calOnly.CutTimeMin == g1.CutTimeMin && calOnly.LttRowId == 0 && calOnly.LttKey == "" && calOnly.LttReason == ""
          && !calOnly.CutTimeSource.Contains("LTT:") && calOnly.CutTimeSource == g1.CutTimeSource + "; allikas: ainult BySofti kalibreering (TruTops LTT vahele jäetud)",
        $"allikas calibration: LTT rida olemas, aga vahele → kalibreering: {calOnly.CutTimeSource}");
    // calibration: kalibreering puudub (disc) → reeglid, LTT ikka vahele.
    var calRules = CalcWith(onlyCal, new MachineConfig { Id = "disc", Name = "Disc", LttGroup = "TC30", LttPowerW = 6000, HourlyRate = 95 }, ms10, 10, "O2", table);
    Check(!calRules.CutTimeLtt && !calRules.CutTimeCalibrated && calRules.CutTimeSource.StartsWith("kalibreerimata (") && !calRules.CutTimeSource.Contains("LTT:")
          && calRules.CutTimeSource.EndsWith("; allikas: ainult BySofti kalibreering (TruTops LTT vahele jäetud)"),
        $"allikas calibration: kalibreeringuta masin → reeglid, LTT vahele: {calRules.CutTimeSource}");
    // Räsi: sama sisend, teine allikas → teine aeg, seega teine räsi.
    string HSrc(AppSettings s) => PricingService.MakeInputHash(100, 50, 2, 1, "k", 1200, 3, mapped, s, "", "N2", cal.Fingerprint, "");
    Check(HSrc(settings) == HSrc(new AppSettings { CutTimeSource = "auto" }) && HSrc(settings) != HSrc(onlyLtt) && HSrc(onlyLtt) != HSrc(onlyCal),
        "auditi räsi sõltub lõikeaja allika lülitist");

    // ── 7c. TruTops Calculate: LTT aja korrektsioon, aktiivsusfaktori aja-lüliti, operaatori kulu ──
    // Vaikimisi (100 %, lüliti väljas, faktor 50) on aeg ja allikatekst täpselt samad kui enne: faktor ei skaleeri aega.
    var act50 = new MachineConfig { Id = "star12", Name = "Star 12", HourlyRate = star12.HourlyRate, SetupTimeMin = star12.SetupTimeMin, LttGroup = "TC30", LttPowerW = 6000, ActivityFactorPct = 50 };
    var same = Calc(act50, al, 2, "", table, part);
    Check(same.CutTimeMin == lttRes.CutTimeMin && same.CutTimeSource == lttRes.CutTimeSource && same.LttTimeCorrectionFactor == 1.0 && !same.ActivityFactorScaledTime
          && same.ActivityFactorPct == 50 && same.OperatorCostEur == 0 && same.NetCostEur == lttRes.NetCostEur,
        "aktiivsusfaktor 50 % ei muuda LTT aega ega allikateksti (TruTops = LTT aeg × 1,0); operaatori kulu 0 €/h korral 0");
    var corr110 = new MachineConfig { Id = "star12", Name = "Star 12", HourlyRate = star12.HourlyRate, SetupTimeMin = star12.SetupTimeMin, LttGroup = "TC30", LttPowerW = 6000, LttTimeCorrectionPct = 110 };
    var c110 = Calc(corr110, al, 2, "", table, part);
    Check(Near(c110.CutTimeMin, lttRes.CutTimeMin * 1.1, 1e-3) && Near(c110.CutTimeCutOnly, lttRes.CutTimeCutOnly * 1.1, 1e-3) && Near(c110.CutTimePierceMin, lttRes.CutTimePierceMin * 1.1, 1e-3)
          && Near(c110.CutTimeRapidMin, lttRes.CutTimeRapidMin * 1.1, 1e-3) && Near(c110.LttTimeCorrectionFactor, 1.1, 1e-12) && c110.CutTimeLtt
          && c110.CutTimeSource == lttRes.CutTimeSource + "; LTT × 1,10" && Near(c110.CutCostEur, (c110.CutTimeMin + c110.SetupTimeMin) / 60 * star12.HourlyRate, 1e-3),
        $"ltt_time_correction_pct 110 → LTT aeg × 1,1 (kõik kolm osa), allikas „…; LTT × 1,10”, kulu korrigeeritud ajast: {c110.CutTimeSource}");
    Check(Calc(new MachineConfig { Id = "star12", Name = "Star 12", HourlyRate = star12.HourlyRate, LttGroup = "TC30", LttPowerW = 6000, LttTimeCorrectionPct = 0 }, al, 2, "", table, part).CutTimeMin == lttRes.CutTimeMin
          && Calc(new MachineConfig { Id = "star12", Name = "Star 12", HourlyRate = star12.HourlyRate, LttGroup = "TC30", LttPowerW = 6000, LttTimeCorrectionPct = 100 }, al, 2, "", table, part).CutTimeSource == lttRes.CutTimeSource,
        "ltt_time_correction_pct 0 või 100 → aeg ja tekst muutumatud");
    // Korrektsioon puudutab ainult LTT aega: kalibreeritud (BySoft) aeg jääb samaks.
    var corrCal = Calc(new MachineConfig { Id = "star12", Name = "Star 12", HourlyRate = star12.HourlyRate, SetupTimeMin = star12.SetupTimeMin, PierceTimeSec = star12.PierceTimeSec, LttTimeCorrectionPct = 110 }, ms10, 10, "O2", table);
    Check(corrCal.CutTimeCalibrated && corrCal.CutTimeMin == g1.CutTimeMin && corrCal.LttTimeCorrectionFactor == 1.0 && !corrCal.CutTimeSource.Contains("LTT ×"),
        "korrektsioon ei puuduta BySofti kalibreeritud aega (sidumata masin)");
    // Lüliti „aktiivsusfaktor skaleerib aega” (vaikimisi väljas): sees → aeg / 0,5, allikas „/ aktiivsus 50 %”; faktor 100 või 0 → ei jaga.
    var scales = new AppSettings { ActivityFactorScalesTime = true };
    var s50 = CalcWith(scales, act50, al, 2, "", table, part);
    Check(Near(s50.CutTimeMin, lttRes.CutTimeMin / 0.5, 1e-3) && s50.ActivityFactorScaledTime && s50.LttTimeCorrectionFactor == 1.0
          && s50.CutTimeSource == lttRes.CutTimeSource + "; / aktiivsus 50 %",
        $"lüliti sees + faktor 50 → LTT aeg / 0,5, allikas „…; / aktiivsus 50 %”: {s50.CutTimeSource}");
    Check(CalcWith(scales, mapped, al, 2, "", table, part).CutTimeMin == lttRes.CutTimeMin && !CalcWith(scales, mapped, al, 2, "", table, part).ActivityFactorScaledTime
          && CalcWith(scales, new MachineConfig { Id = "star12", Name = "Star 12", HourlyRate = star12.HourlyRate, LttGroup = "TC30", LttPowerW = 6000, ActivityFactorPct = 0 }, al, 2, "", table, part).CutTimeMin == lttRes.CutTimeMin,
        "lüliti sees, faktor 100 (või 0) → aeg muutmata");
    var both = CalcWith(scales, new MachineConfig { Id = "star12", Name = "Star 12", HourlyRate = star12.HourlyRate, LttGroup = "TC30", LttPowerW = 6000, ActivityFactorPct = 50, LttTimeCorrectionPct = 110 }, al, 2, "", table, part);
    Check(Near(both.CutTimeMin, lttRes.CutTimeMin * 1.1 / 0.5, 1e-3) && both.CutTimeSource.EndsWith("; LTT × 1,10; / aktiivsus 50 %"), "korrektsioon 110 ja lüliti 50 koos → × 1,1 / 0,5, mõlemad allikas");
    // Operaatori kulu = masinaaeg (lõikeaeg + seadistus, nagu masina kulu) × tunnihind × faktor/100; neto sisaldab seda; kogusega jagatakse seadistus.
    var opSettings = new AppSettings { OperatorHourlyRate = 20 };
    var op = CalcWith(opSettings, act50, al, 2, "", table, part);
    Check(op.CutTimeMin == lttRes.CutTimeMin && Near(op.OperatorCostEur, (op.CutTimeMin + op.SetupTimeMin) / 60 * 20 * 0.5, 1e-3) && op.OperatorHourlyRate == 20 && op.ActivityFactorPct == 50
          && Near(op.NetCostEur, lttRes.NetCostEur + op.OperatorCostEur, 1e-3) && op.TotalPriceEur > lttRes.TotalPriceEur,
        $"operaatori kulu = (lõikeaeg + seadistus)/60 × 20 €/h × 50 % = {op.OperatorCostEur:0.0000} €, neto sees; aeg muutmata");
    var op100 = CalcWith(opSettings, mapped, al, 2, "", table, part);
    var opQ5 = PricingService.Calculate(100, 50, 5000, 1200, 2, 3, 5, al, act50, opSettings, rules, cal, "", table, part);
    Check(Near(op100.OperatorCostEur, op.OperatorCostEur * 2, 1e-3) && Near(opQ5.OperatorCostEur, (opQ5.CutTimeMin + act50.SetupTimeMin / 5) / 60 * 20 * 0.5, 1e-3) && Near(opQ5.NetCostEur, opQ5.MaterialCostEur + opQ5.RemnantCostEur + opQ5.CutCostEur + opQ5.GasCostEur + opQ5.ConsumablesCostEur + opQ5.OperatorCostEur, 1e-3),
        "faktor 100 → kahekordne operaatori kulu; kogusega 5 jagatakse seadistus ja neto sisaldab operaatorit");
    Check(PricingService.OperatorCost(60, act50, opSettings) == 10 && PricingService.OperatorCost(60, act50, settings) == 0 && PricingService.OperatorCost(0, act50, opSettings) == 0,
        "OperatorCost: 60 min × 20 €/h × 50 % = 10 €; tunnihind 0 või aeg 0 → 0");

    // ── 7d. Inimfaktor (Jüri 25.09): käsitsemisajad masina küljes, Core.Services.HumanFactor ──
    // Valemid: lehe minutid = pealepanek + mahavõtt + puhastus + palett; detaili minutid = s/tk × kogus / 60;
    // töö = Σ füüsilised lehed (RepeatCount) × lehe minutid + Σ toodetud detailid × s/tk / 60. Negatiivne seade = 0.
    var hfM = new MachineConfig { Id = "hf", Name = "HF", HandlingSheetLoadMin = 2, HandlingSheetUnloadMin = 3, HandlingTableCleanMin = 1.25,
        HandlingPalletChangeMin = 0.75, HandlingPerPartS = 12 };
    Check(FinestSteelCalculator.Core.Services.HumanFactor.SheetMinutes(hfM) == 7 && FinestSteelCalculator.Core.Services.HumanFactor.SheetMinutes(null) == 0
          && FinestSteelCalculator.Core.Services.HumanFactor.SheetMinutes(new MachineConfig()) == 0,
        "HumanFactor.SheetMinutes: 2 + 3 + 1,25 + 0,75 = 7 min; masinata või seadmata 0");
    Check(Near(FinestSteelCalculator.Core.Services.HumanFactor.PartMinutes(hfM, 10), 2, 1e-12) && FinestSteelCalculator.Core.Services.HumanFactor.PartMinutes(hfM, 0) == 0
          && FinestSteelCalculator.Core.Services.HumanFactor.PartMinutes(null, 5) == 0 && Near(FinestSteelCalculator.Core.Services.HumanFactor.PartMinutes(hfM, 1), 0.2, 1e-12),
        "HumanFactor.PartMinutes: 12 s × 10 / 60 = 2 min; 1 tk = 0,2 min; kogus 0 või masinata 0");
    var hfNeg = new MachineConfig { HandlingSheetLoadMin = -5, HandlingSheetUnloadMin = 1, HandlingPerPartS = -30 };
    Check(FinestSteelCalculator.Core.Services.HumanFactor.SheetMinutes(hfNeg) == 1 && FinestSteelCalculator.Core.Services.HumanFactor.PartMinutes(hfNeg, 4) == 0
          && FinestSteelCalculator.Core.Services.HumanFactor.IsConfigured(hfNeg) && !FinestSteelCalculator.Core.Services.HumanFactor.IsConfigured(new MachineConfig { HandlingPerPartS = -1 })
          && FinestSteelCalculator.Core.Services.HumanFactor.IsConfigured(new MachineConfig { HandlingPerPartS = 1 }) && !FinestSteelCalculator.Core.Services.HumanFactor.IsConfigured(null),
        "HumanFactor: negatiivne seade loetakse 0-ks; IsConfigured ainult positiivse ajaga");
    var hfPart = new Part { Id = "p", Name = "P", WidthMm = 10, HeightMm = 10, Quantity = 1 };
    PlacedPart HfPlace() => new() { Part = hfPart, Width = 10, Height = 10 };
    var hfSheets = new List<NestSheet>
    {
        new() { RepeatCount = 3, PlacedParts = new() { HfPlace(), HfPlace(), HfPlace(), HfPlace() } }, // 3 lehte, 12 tk
        new() { RepeatCount = 0, PlacedParts = new() { HfPlace(), HfPlace() } },                     // RepeatCount 0 = 1 leht, 2 tk
        new() { RepeatCount = 5, PlacedParts = new() },                                              // tühi leht ei loe
    };
    var hfJob = FinestSteelCalculator.Core.Services.HumanFactor.Job(hfM, hfSheets);
    Check(hfJob.PhysicalSheets == 4 && hfJob.Parts == 14 && hfJob.SheetMinutesEach == 7 && hfJob.PartSecondsEach == 12
          && Near(hfJob.SheetsMinutes, 28, 1e-12) && Near(hfJob.PartsMinutes, 2.8, 1e-12) && Near(hfJob.TotalMinutes, 30.8, 1e-12)
          && Near(FinestSteelCalculator.Core.Services.HumanFactor.JobMinutes(hfM, hfSheets), 30.8, 1e-12),
        $"HumanFactor.JobMinutes: 4 füüsilist lehte × 7 + 14 tk × 12 s / 60 = 30,8 min (RepeatCount, tühi leht välja): {hfJob}");
    Check(FinestSteelCalculator.Core.Services.HumanFactor.JobMinutes(hfM, null) == 0 && FinestSteelCalculator.Core.Services.HumanFactor.JobMinutes(null, hfSheets) == 0
          && FinestSteelCalculator.Core.Services.HumanFactor.Job(null, hfSheets).PhysicalSheets == 4,
        "HumanFactor.JobMinutes: lehtedeta või masinata 0 (jaotus loeb lehed ikka)");
    // Hinnastus: inimfaktor (tüki käsitsemine) ei muuda lõikeaega ega masina kulu; operaatori kulu = (masinaaeg + inimfaktor) × tunnihind × faktor.
    var act50hf = new MachineConfig { Id = "star12", Name = "Star 12", HourlyRate = star12.HourlyRate, SetupTimeMin = star12.SetupTimeMin, LttGroup = "TC30", LttPowerW = 6000,
        ActivityFactorPct = 50, HandlingPerPartS = 30, HandlingSheetLoadMin = 4 };
    var hfZeroRate = Calc(act50hf, al, 2, "", table, part);
    Check(hfZeroRate.HumanFactorMin == 0.5 && hfZeroRate.CutTimeMin == same.CutTimeMin && hfZeroRate.CutCostEur == same.CutCostEur
          && hfZeroRate.OperatorCostEur == 0 && hfZeroRate.TotalPriceEur == same.TotalPriceEur && same.HumanFactorMin == 0,
        "inimfaktor 30 s/tk → HumanFactorMin 0,5 min; tunnihind 0 → lõikeaeg, masina kulu ja hind muutumatud");
    var hfOp = CalcWith(opSettings, act50hf, al, 2, "", table, part);
    Check(Near(hfOp.OperatorCostEur, (hfOp.CutTimeMin + hfOp.SetupTimeMin + 0.5) / 60 * 20 * 0.5, 1e-3) && Near(hfOp.OperatorCostEur - op.OperatorCostEur, 0.5 / 60 * 20 * 0.5, 1e-3)
          && hfOp.CutTimeMin == op.CutTimeMin && hfOp.CutCostEur == op.CutCostEur && Near(hfOp.NetCostEur, op.NetCostEur + 0.5 / 60 * 20 * 0.5, 1e-3),
        $"operaatori kulu = (lõikeaeg + seadistus + inimfaktor 0,5 min)/60 × 20 €/h × 50 % = {hfOp.OperatorCostEur:0.0000} € (lehe käsitsemine on nestingu asi)");
    // Räsi: korrektsioon ja lüliti muudavad aega, seega ka räsi; faktor üksi (lüliti väljas) mitte.
    string HM(MachineConfig m, AppSettings s) => PricingService.MakeInputHash(100, 50, 2, 1, "k", 1200, 3, m, s, "", "N2", cal.Fingerprint, "");
    Check(HM(act50, settings) == HM(mapped, settings) && HM(corr110, settings) != HM(mapped, settings) && HM(act50, scales) != HM(act50, settings) && HM(mapped, scales) == HM(mapped, settings),
        "auditi räsi: korrektsioon 110 ja lüliti+faktor muudavad räsi; faktor ilma lülitita või faktor 100 lülitiga mitte");

    // ── 8. Projektifail salvestab kontuurid ──────────────────────────────────
    var row = new ProjectRow { Name = "D", Contours = part };
    var back = JsonSerializer.Deserialize<ProjectRow>(JsonSerializer.Serialize(row))!;
    var old = JsonSerializer.Deserialize<ProjectRow>("""{ "Name": "vana", "Outlines": [] }""")!;
    Check(back.Contours.Count == 3 && back.Contours[0].IsOuter && back.Contours[0].CornerCount == 4 && Near(back.Contours[1].LengthMm, 8 * Math.PI) && old.Contours.Count == 0,
        "projektifail: kontuurid salvestuvad ja loetakse; vanas failis puuduvad → tühi loend");

    // ── 9. TruTopsi reeglistikud (trutops_rules.json): laadimine, valik, klass pindala järgi, torge optionPCS, nurgamudel B, pealesõit ──
    File.WriteAllText(Path.Combine(cfg, SettingsRepository.TruTopsRulesFileName), Fixtures.RulesJson());
    var trr = await repo.LoadTruTopsRulesAsync() ?? throw new Exception("FAIL: reeglistikufail jäi laadimata: " + repo.LastTruTopsRulesError);
    Check(trr.RuleCount == 9 && trr.LinkCount == 10 && trr.LttRules.Count == 7 && trr.Rules[9001].Id == 9001 && trr.Rules[9001].Variant == "1P" && trr.Rules[9001].Name.EndsWith(":1P")
          && trr.Rules[9001].AreaMinGkCm2 == 8 && trr.Rules[9001].AreaMinKkCm2 == 0.5 && trr.Rules[9001].AnfahrWegGk == 3 && trr.Rules[9001].AnfahrRedGk && trr.Rules[9001].OptionPcs
          && !trr.Rules[9021].OptionPcs && trr.Rules[9021].Variant == "4" && trr.Machines[10053].AccelMs2 == 9 && trr.Machines[10053].NcCycle01ClassS == 0.1 && trr.Machines[10053].NcCyclesS[25] == 0.8
          && trr.Source.Groups.SequenceEqual(new[] { "TC16", "TC30" }) && trr.LttNames[4859].EndsWith("-200") && repo.LastTruTopsRulesError.Length == 0,
        "reeglistik: laadimine – 9 reeglit, 10 seost 7 reale, id võtmest, variant, piirid, pealesõit, optionPCS, masin 10053, LTT nimed");
    var trrBack = JsonSerializer.Deserialize<TruTopsRules>(SettingsRepository.SerializeTruTopsRules(trr), new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
    trrBack.Normalize();
    Check(trrBack.RuleCount == 9 && trrBack.Rules[9010].AreaMinMkCm2 == 16 && trrBack.LttRules[4859].SequenceEqual(new[] { 9000, 9002, 9001 }) && SettingsRepository.SerializeTruTopsRules(trr).Contains("\"lttRules\""),
        "reeglistik: serialiseerimine edasi-tagasi camelCase võtmetega");
    File.Delete(Path.Combine(cfg, SettingsRepository.TruTopsRulesFileName));
    Check(await repo.LoadTruTopsRulesAsync() == null && repo.LastTruTopsRulesError.Length == 0, "reeglistik: puuduv fail → null ilma veata (varureegel 5×t/15×t)");
    File.WriteAllText(Path.Combine(cfg, SettingsRepository.TruTopsRulesFileName), "{ \"schema\": 1, \"rules\": { \"1\": ");
    Check(await repo.LoadTruTopsRulesAsync() == null && repo.LastTruTopsRulesError.Contains("vigane"), "reeglistik: vigane JSON → null + veateade, erindit ei visata");
    File.WriteAllText(Path.Combine(cfg, SettingsRepository.TruTopsRulesFileName), "{ \"schema\": 1, \"rules\": {}, \"lttRules\": {} }");
    Check(await repo.LoadTruTopsRulesAsync() == null && repo.LastTruTopsRulesError.Contains("puuduvad"), "reeglistik: tühi fail → null + põhjus");
    File.Delete(Path.Combine(cfg, SettingsRepository.TruTopsRulesFileName));

    // Valik: 1P enne väiksema id-ga 4P ja 5P; masina optionPCS = 0 eelistab P-ta varianti; reata rida → null.
    Check(trr.Select(4859)!.Id == 9001 && trr.Select(4859, optionPcs: false)!.Id == 9001 && trr.Select(4909)!.Id == 9001 && trr.Select(5001) == null
          && trr.Select(5120)!.Id == 9020 && trr.Select(5120, optionPcs: false)!.Id == 9021 && trr.RulesForLtt(4859).Count == 3 && trr.RulesForLtt(5001).Count == 0
          && TruTopsRules.VariantRank("1P") == 0 && TruTopsRules.VariantRank("5") == 1 && TruTopsRules.VariantRank("4P") == 2,
        "reeglistik: valik – 1P (9001) enne 4P (9000) ja 5P (9002); TC16 optionPCS 1 → 4P, 0 → 4; reeglita rida → null");
    Check(trr.LttNameMatches(4859, "AL020MD0-N2S0-30-2:TC30-DK-6000-0-99999-12-ALMG3-1-100-1-0-200") && !trr.LttNameMatches(5042, table.Rows.Single(r => r.Id == 5042).Name)
          && trr.LttNameMatches(5041, "mis tahes") && trr.LttNameMatches(4859, ""),
        "reeglistik: LTT rea nimi vastab failile (4859), 5042 nimi ei vasta (id-nihke kaitse), nimeta rida ei kontrollita");

    // Klass pindala järgi (reegel 9001: GK ≥ 800 mm², MK ≥ 200 mm², KK ≥ 50 mm²), varureegel pindalata.
    var r9001 = trr.Rules[9001];
    ContourInfo Hole(double d, double? area = null) => new() { LengthMm = Math.PI * d, BBoxWMm = d, BBoxHMm = d, AreaMm2 = area ?? Math.PI * d * d / 4 };
    Check(LttCutTimeModel.Classify(Hole(8), r9001, 2, 5, 15) == LttContourClass.KK && LttCutTimeModel.Classify(Hole(16), r9001, 2, 5, 15) == LttContourClass.MK
          && LttCutTimeModel.Classify(Hole(31), r9001, 2, 5, 15) == LttContourClass.MK && LttCutTimeModel.Classify(Hole(33), r9001, 2, 5, 15) == LttContourClass.GK
          && LttCutTimeModel.Classify(new ContourInfo { LengthMm = 25, BBoxWMm = 8, BBoxHMm = 8, IsOuter = true, AreaMm2 = 50 }, r9001, 2, 5, 15) == LttContourClass.GK
          && LttCutTimeModel.Classify(Hole(8, area: 0), r9001, 2, 5, 15) == LttContourClass.KK && LttCutTimeModel.Classify(Hole(8, area: 0), r9001, 1, 5, 15) == LttContourClass.MK
          && LttCutTimeModel.Classify(Hole(31), null, 2, 5, 15) == LttContourClass.GK && LttCutTimeModel.Classify(Hole(31), r9001, 2, 5, 15, out bool byArea31, out _) == LttContourClass.MK && byArea31,
        "klass pindala järgi: Ø8 (50 mm²) → KK, Ø16 (201) → MK, Ø31 (755 < 800) → MK, Ø33 → GK; välispiir GK; pindalata → 5×t/15×t; reeglita → varureegel");
    LttCutTimeModel.Classify(Hole(7), r9001, 2, 5, 15, out bool byArea7, out bool below7);
    LttCutTimeModel.Classify(Hole(8, area: 0), r9001, 2, 5, 15, out bool byArea0, out bool below0);
    Check(byArea7 && below7 && !byArea0 && !below0, "klass pindala järgi: Ø7 (38 mm² < KK piir 50) → KK + „alla KK piiri”; pindalata kontuur varureegliga");
    var r9010 = trr.Rules[9010];
    Check(LttCutTimeModel.Classify(Hole(30), r9010, 3, 5, 15) == LttContourClass.KK && LttCutTimeModel.Classify(Hole(30), null, 3, 5, 15) == LttContourClass.MK
          && LttCutTimeModel.Classify(Hole(50), r9010, 3, 5, 15) == LttContourClass.MK && LttCutTimeModel.Classify(Hole(72), r9010, 3, 5, 15) == LttContourClass.GK,
        "klass pindala järgi: 3 mm O2 reegel (GK ≥ 4000, MK ≥ 1600 mm²): Ø30 auk (707) → KK, varureegliga MK (30 ≤ 15×t); Ø50 → MK; Ø72 → GK");

    // Aeg reeglistikuga: pindalaga kontuurid (klassid samad kui varureeglil) → sama kuldväärtus 3,6888 s; pindalata → varureegel + märkus.
    var part2 = new List<ContourInfo>
    {
        new() { LengthMm = 300, BBoxWMm = 100, BBoxHMm = 50, IsOuter = true, CornerCount = 4, AreaMm2 = 5000 },
        Hole(8), Hole(8),
    };
    var optRule = new LttTimeOptions(5, 15, a, oh) { Rule = r9001 };
    var tRule = LttCutTimeModel.PartTime(match, part2, 2, optRule);
    var tRuleNoArea = LttCutTimeModel.PartTime(match, part, 2, optRule);
    Check(Near(tRule.TotalS, 3.6888, 1e-3) && tRule.RuleId == 9001 && tRule.RuleLabel == "9001 1P" && tRule.ClassByAreaCount == 2 && tRule.ClassFallbackCount == 0 && tRule.BelowKkCount == 0
          && tRule.RuleNote == "reeglistik 9001 1P, klass pindala järgi" && tRule.LeadInS == 0,
        $"aeg reeglistikuga: pindalaklassid = varureegel → {Inv(tRule.TotalS)} s (kuld 3,6888), märkus „{tRule.RuleNote}”");
    Check(Near(tRuleNoArea.TotalS, t1.TotalS, 1e-9) && tRuleNoArea.ClassFallbackCount == 2 && tRuleNoArea.RuleNote == "reeglistik 9001 1P, kontuuridel pindala puudub: klass 5×t/15×t",
        $"aeg reeglistikuga: pindalata kontuurid (vana projekt) → varureegel, sama aeg, märkus „{tRuleNoArea.RuleNote}”");
    Check(LttCutTimeModel.PartTime(match, part2, 2, new LttTimeOptions(5, 15, a, oh)).RuleNote == "" && Near(LttCutTimeModel.PartTime(match, part2, 2, LttTimeOptions.Default).TotalS, t2.TotalS, 1e-9)
          && Near(LttCutTimeModel.PartTime(match, part2, 2, new LttTimeOptions(5, 15, a, oh)).TotalS, t1.TotalS, 1e-9),
        "aeg reeglistikuta: vanad kuldväärtused muutumatud (a 1,75 / 0,04 → 3,6888 s; vaikeseaded), märkus tühi");
    // Ø30 auk 3 mm O2 reegliga: pindala järgi KK (v_KK 1,5 m/min, torge PCS-red 400), varureegliga GK (4,5 m/min, PCS 300).
    var o2 = LttCutTimeModel.Lookup(table, tc30, Mat("must_teras", "S355", 3), 3, "O2").Match!;
    var tKk = LttCutTimeModel.PartTime(o2, new[] { Hole(30) }, 3, new LttTimeOptions(5, 15, a, 0) { Rule = r9010 });
    var tGk = LttCutTimeModel.PartTime(o2, new[] { Hole(30) }, 3, new LttTimeOptions(5, 15, a, 0));
    Check(tKk.Count(LttContourClass.KK) == 1 && Near(tKk.CutS, 30 * Math.PI / (1.5 * 1000 / 60.0), 1e-9) && Near(tKk.PierceS, 0.4, 1e-9)
          && tGk.Count(LttContourClass.MK) == 1 && Near(tGk.CutS, 30 * Math.PI / (1.5 * 1000 / 60.0), 1e-9) && Near(tGk.PierceS, 0.3, 1e-9),
        "aeg reeglistikuga: Ø30 auk 3 mm O2 → KK (1,5 m/min, PCS-red 400 ms) pindalareegliga, MK (1,5 m/min, PCS 300 ms) varureegliga");

    // Torge optionPCS järgi: TC16 rida 5120 (PCS 300/400, TNorm/TRed 500/700).
    var tc16 = LttCutTimeModel.Lookup(table, Machine("TC16", 5000), Mat("must_teras", "S355", 3), 3, "O2").Match!;
    Check(tc16.RowId == 5120 && tc16.PierceMs(LttContourClass.GK) == 300 && tc16.PierceMs(LttContourClass.KK) == 400
          && tc16.PierceMs(LttContourClass.GK, optionPcs: false) == 500 && tc16.PierceMs(LttContourClass.KK, optionPcs: false) == 700 && tc16.HasPierce(LttContourClass.KK, false)
          && LttMatch.PierceOrNull(table.Rows.Single(r => r.Id == 5011), LttContourClass.GK, optionPcs: false) == 200 && LttMatch.Pierce(table.Rows.Single(r => r.Id == 4859), LttContourClass.GK, optionPcs: false) == 45,
        "torge optionPCS: 1 → PCS 300/400; 0 → TNorm/TRed 500/700; TNorm puudumisel PCS (4859 → 45), PCS puudumisel TNorm (5011 → 200)");
    var pcsOff = LttCutTimeModel.PartTime(tc16, part2, 3, new LttTimeOptions(5, 15, a, 0) { Rule = trr.Rules[9021] });
    var pcsOn = LttCutTimeModel.PartTime(tc16, part2, 3, new LttTimeOptions(5, 15, a, 0) { Rule = trr.Rules[9020] });
    Check(Near(pcsOff.PierceS, 0.5 + 2 * 0.7, 1e-9) && Near(pcsOn.PierceS, 0.3 + 2 * 0.4, 1e-9) && Near(pcsOff.CutS, pcsOn.CutS, 1e-9),
        "torge optionPCS: reegel 9021 (optionPCS 0) → TNorm/TRed 0,5 + 2 × 0,7 s; reegel 9020 → PCS 0,3 + 2 × 0,4 s");

    // Nurgamudel B ("cycle"): t_nurk = v/a_rida + c; rida 4859 a = 6 (GK), a_red = 4 (MK/KK).
    var optB = new LttTimeOptions(5, 15, a, oh) { CornerModel = LttCornerModels.Cycle, CornerCycleS = 0.09 };
    var tB = LttCutTimeModel.PartTime(match, part, 2, optB);
    double cornerGk = 12 / 60.0 / 6 + 0.09;
    Check(Near(tB.MotionS, 4 * cornerGk + 12 / 60.0 / 6 + 2 * (2.4 / 60.0 / 4) + 3 * oh, 1e-9) && Near(tB.CutS, t1.CutS, 1e-9) && Near(tB.PierceS, t1.PierceS, 1e-9)
          && Near(LttCutTimeModel.StartTimeS(12 / 60.0, match, LttContourClass.GK, optB), 12 / 60.0 / 6, 1e-9) && Near(LttCutTimeModel.StartTimeS(12 / 60.0, match, LttContourClass.GK, new LttTimeOptions(5, 15, 1.8, 0)), 12 / 60.0 / 1.8, 1e-9)
          && Near(LttCutTimeModel.CornerTimeS(13 / 60.0, match, LttContourClass.GK, optB), 13 / 60.0 / 6 + 0.09, 1e-9)
          && Near(LttCutTimeModel.CornerTimeS(13 / 60.0, match, LttContourClass.GK, new LttTimeOptions(5, 15, 1.8, 0)), 13 / 60.0 / 1.8, 1e-9)
          && Near(LttCutTimeModel.CornerTimeS(2.5 / 60.0, match, LttContourClass.KK, optB), 2.5 / 60.0 / 4 + 0.09, 1e-9),
        $"nurgamudel B: 13 m/min, a 6, c 0,09 → {Inv(13 / 60.0 / 6 + 0.09)} s nurga kohta (A: {Inv(13 / 60.0 / 1.8)} s); 2,5 m/min a_red 4 → {Inv(2.5 / 60.0 / 4 + 0.09)} s; detail: 4 nurka + kontuuri algus v/a_rida (GK 6, KK 4) tsüklikuluta");
    Check(match.AccelMs2(LttContourClass.GK) == 6 && match.AccelMs2(LttContourClass.KK) == 4 && half.AccelMs2(LttContourClass.GK) == 6 && tc3.AccelMs2(LttContourClass.KK) == 2
          && Near(LttCutTimeModel.CornerTimeS(5 / 60.0, tc3, LttContourClass.KK, optB), 5 / 60.0 / 2 + 0.09, 1e-9),
        "nurgamudel B: a_rida GK / Red; vähendatud kiirendus NULL (TC3) → GK kiirendus 2");
    var noAccel = new LttMatch(new CuttingParameterRow { Id = 1, FeedGK = 12, FeedKK = 2.4 }, new CuttingParameterRow { Id = 1, FeedGK = 12, FeedKK = 2.4 }, 0, false, false);
    Check(Near(LttCutTimeModel.CornerTimeS(0.2, noAccel, LttContourClass.GK, optB), 0.2 / a, 1e-9) && Near(LttCutTimeModel.StartTimeS(0.2, noAccel, LttContourClass.GK, optB), 0.2 / a, 1e-9),
        "nurgamudel B: rea kiirendus puudub → nagu „stop” (v/a_nurk, tsüklikuluta)");
    var cycleMachine = new MachineConfig { Id = "x", LttCornerModel = "cycle", LttCornerCycleS = 0.11, LttLeadIn = true, LttOptionPcs = false, LttCornerAccelMs2 = 1.8 };
    var fromCycle = LttTimeOptions.From(settings, cycleMachine, r9001);
    Check(fromCycle.CornerModel == LttCornerModels.Cycle && fromCycle.CornerCycleS == 0.11 && fromCycle.UseLeadIn && fromCycle.Rule == r9001 && fromCycle.KkFactor == 5
          && LttTimeOptions.From(settings, mapped).CornerModel == LttCornerModels.Stop && !LttTimeOptions.From(settings, mapped).UseLeadIn && LttTimeOptions.From(settings, mapped).Rule == null
          && LttCornerModels.Normalize(" Cycle ") == "cycle" && LttCornerModels.Normalize("xyz") == "stop" && LttCornerModels.Normalize(null) == "stop" && LttTimeOptions.Default.CornerCycleS == 0.09,
        "nurgamudel: LttTimeOptions.From masina ltt_corner_model / ltt_corner_cycle_s / ltt_lead_in järgi; vaikimisi stop, 0,09, pealesõit väljas");

    // Pealesõit (ltt_lead_in): reegel 9001 GK 3 mm vähendatud kiirusel 12,2 m/min, KK 1 mm 2,4 m/min; lipp väljas → aeg muutumatu.
    var tLead = LttCutTimeModel.PartTime(match, part2, 2, new LttTimeOptions(5, 15, a, oh) { Rule = r9001, UseLeadIn = true });
    double leadS = 3 / (12.2 * 1000 / 60.0) + 2 * (1 / (2.4 * 1000 / 60.0));
    Check(Near(tLead.LeadInS, leadS, 1e-9) && Near(tLead.TotalS, tRule.TotalS + leadS, 1e-9) && Near(tLead.CutS, tRule.CutS + leadS, 1e-9)
          && LttCutTimeModel.LeadInMm(r9001, LttContourClass.KK) == 1 && LttCutTimeModel.LeadInReduced(r9001, LttContourClass.GK) && !LttCutTimeModel.LeadInReduced(r9010, LttContourClass.GK)
          && match.FeedRedMmMin(LttContourClass.GK) == 12.2 && match.FeedRedMmMin(LttContourClass.KK) == 2.4,
        $"pealesõit: lipp sees → +{Inv(leadS)} s (GK 3 mm / 12,2 m/min, 2 × KK 1 mm / 2,4 m/min); lipp väljas → muutumatu");
    var tLeadFull = LttCutTimeModel.PartTime(o2, new[] { Hole(72) }, 3, new LttTimeOptions(5, 15, a, 0) { Rule = r9010, UseLeadIn = true });
    Check(Near(tLeadFull.LeadInS, 4 / (4.5 * 1000 / 60.0), 1e-9), "pealesõit: m_anfahrRed = 0 → pealesõit klassi ettenihkel (GK 4 mm / 4,5 m/min)");

    // Kontuuri pindala: shoelace geomeetriast, Outlines-ist ja hinnangust.
    Check(Near(rect.AreaMm2, 5000, 1e-9) && Near(ContourGeometry.Area(Rect(100, 50)), 5000, 1e-9) && Near(ContourGeometry.Area(Rect(100, 50).Append(new Point2D(0, 0)).ToList()), 5000, 1e-9)
          && Near(circ.AreaMm2, 72 / 2.0 * 16 * Math.Sin(2 * Math.PI / 72), 1e-9) && open.AreaMm2 == 0 && Near(derived[0].AreaMm2, 5000, 1e-9) && Near(derived[1].AreaMm2, 100, 1e-9)
          && Near(est[0].AreaMm2, 5000, 1e-9) && Near(est[1].AreaMm2, Math.PI * Math.Pow(25.13 / Math.PI, 2) / 4, 1e-6) && ContourGeometry.Area(new List<Point2D> { new(0, 0), new(1, 1) }) == 0,
        "kontuuri pindala: ristkülik 100×50 → 5000 mm² (ka korduva lõpp-punktiga), Ø8 72-nurk ≈ 50,2, avatud joon 0, Outlines-ist ja hinnangust");
    var rowArea = JsonSerializer.Deserialize<ProjectRow>(JsonSerializer.Serialize(new ProjectRow { Name = "A", Contours = part2 }))!;
    var oldRow = JsonSerializer.Deserialize<ProjectRow>("""{ "Name": "vana", "Contours": [ { "LengthMm": 25, "BBoxWMm": 8, "BBoxHMm": 8 } ] }""")!;
    Check(rowArea.Contours[0].AreaMm2 == 5000 && oldRow.Contours[0].AreaMm2 == 0 && LttCutTimeModel.Classify(oldRow.Contours[0], r9001, 2, 5, 15) == LttContourClass.KK,
        "projektifail: pindala salvestub; vana fail ilma pindalata → 0 → varureegel");

    // PricingService: reeglistik allikas ja räsis; failita muutumatu.
    CalcResult CalcR(MachineConfig m, MaterialConfig mt, double t, string gas, IReadOnlyList<ContourInfo>? contours, TruTopsRules? rr)
        => PricingService.Calculate(100, 50, 5000, 1200, t, 3, 1, mt, m, settings, rules, cal, gas, table, contours, rr);
    var withRules = CalcR(mapped, al, 2, "", part2, trr);
    var withoutRules = CalcR(mapped, al, 2, "", part2, null);
    Check(withRules.CutTimeLtt && withRules.LttRuleId == 9001 && withRules.LttKey == table.Fingerprint + ":4859+r9001" && withRules.CutTimeSource.Contains("; reeglistik 9001 1P, klass pindala järgi")
          && withRules.LttRuleNote == "reeglistik 9001 1P, klass pindala järgi" && Near(withRules.CutTimeMin, withoutRules.CutTimeMin, 1e-9)
          && withoutRules.LttRuleId == 0 && withoutRules.LttKey == table.Fingerprint + ":4859" && !withoutRules.CutTimeSource.Contains("reeglistik") && withoutRules.CutTimeSource == lttRes.CutTimeSource,
        $"eelisjärjekord + reeglistik: allikas „{withRules.CutTimeSource}”, räsivõti reegliga; failita nagu enne");
    var noRule = CalcR(mapped, Mat("alumiinium", "AW5754", 3), 3, "", part2, trr);
    Check(noRule.CutTimeLtt && noRule.LttRowId == 5001 && noRule.LttRuleId == 0 && noRule.CutTimeSource.Contains("; reeglistik puudub, klass 5×t/15×t") && noRule.LttKey == table.Fingerprint + ":5001",
        $"eelisjärjekord + reeglistik: LTT real reeglistik puudub → varureegel + märkus: {noRule.CutTimeSource}");
    var shifted = CalcR(mapped, ms3, 3, "N2", part2, trr);
    Check(shifted.CutTimeLtt && shifted.LttRowId == 5042 && shifted.LttRuleId == 0 && shifted.CutTimeSource.Contains("LTT rea 5042 nimi ei vasta reeglistikufailile") && Near(shifted.CutTimeMin, CalcR(mapped, ms3, 3, "N2", part2, null).CutTimeMin, 1e-9),
        $"eelisjärjekord + reeglistik: LTT rea nimi ei vasta failile (id-nihe) → varureegel + hoiatus: {shifted.CutTimeSource}");
    var interpRule = CalcR(mapped, ms10, 10, "O2", part2, trr);
    Check(interpRule.CutTimeLtt && interpRule.LttInterpolated && interpRule.LttRuleId == 9011 && interpRule.CutTimeSource.Contains("reeglistik 9011 1P") && interpRule.CutTimeSource.Contains("ülemise rea 5043 reeglistiku 9012 1P klassipiirid erinevad"),
        $"eelisjärjekord + reeglistik: interpoleeritud paksus → alumise rea reeglistik, ülemise erinevus märkusena: {interpRule.CutTimeSource}");
    var pcsMachine = new MachineConfig { Id = "gaas", Name = "Gaas", HourlyRate = 105, LttGroup = "TC16", LttPowerW = 5000, LttOptionPcs = false };
    var gaasRes = CalcR(pcsMachine, ms3, 3, "O2", part2, trr);
    var gaasPcs = CalcR(new MachineConfig { Id = "gaas", Name = "Gaas", HourlyRate = 105, LttGroup = "TC16", LttPowerW = 5000 }, ms3, 3, "O2", part2, trr);
    Check(gaasRes.LttRuleId == 9021 && Near(gaasRes.CutTimePierceMin, (0.5 + 2 * 0.7) / 60, 1e-4) && gaasRes.PierceTimeSec == 0.5
          && gaasPcs.LttRuleId == 9020 && Near(gaasPcs.CutTimePierceMin, (0.3 + 2 * 0.4) / 60, 1e-4) && gaasPcs.PierceTimeSec == 0.3,
        "eelisjärjekord + reeglistik: TC16 masin ltt_option_pcs 0 → reegel 4 (TNorm/TRed), 1 → 4P (PCS)");
    var cycleRes = CalcR(new MachineConfig { Id = "star12", Name = "Star 12", HourlyRate = 115, LttGroup = "TC30", LttPowerW = 6000, LttCornerModel = "cycle" }, al, 2, "", part2, trr);
    Check(cycleRes.CutTimeLtt && cycleRes.CutTimeSource.Contains("; nurgamudel cycle") && Math.Abs(cycleRes.CutTimeMin - withRules.CutTimeMin) > 1e-6
          && Near(cycleRes.CutTimeRapidMin, (4 * (12 / 60.0 / 6 + 0.09) + 12 / 60.0 / 6 + 2 * (2.4 / 60.0 / 4)) / 60, 1e-4),
        "eelisjärjekord + nurgamudel cycle: allikas nimetab mudeli, nurgaaeg v/a_rida + 0,09, kontuuri algus v/a_rida");
    var leadRes = CalcR(new MachineConfig { Id = "star12", Name = "Star 12", HourlyRate = 115, LttGroup = "TC30", LttPowerW = 6000, LttLeadIn = true }, al, 2, "", part2, trr);
    Check(leadRes.CutTimeSource.Contains("; pealesõit 0,06 s") || leadRes.CutTimeSource.Contains("; pealesõit 0.06 s"), $"eelisjärjekord + pealesõit: allikas näitab pealesõidu aega: {leadRes.CutTimeSource}");
    Check(H(withRules.LttKey) != H(withoutRules.LttKey), "auditi räsi sõltub reeglistikust (räsivõti +r9001)");

    // machines.json: uued võtmed vaikimisi (stop, 0,09, pealesõit väljas, PCS), laadimine ja salvestus, vigane mudel → stop + hoiatus.
    Check(machines.Values.All(m => m.LttCornerModel == "stop" && m.LttCornerCycleS == (m.Id is "disc" or "fiiber" ? 0.138 : m.Id == "gaas" ? 0.147 : 0.09) && !m.LttLeadIn && m.LttOptionPcs),
        "machines.json: kõigil masinatel ltt_corner_model stop, ltt_corner_cycle_s masinapõhine (disc/fiiber 0,138, gaas 0,147, laser1/star12 0,09), ltt_lead_in false, ltt_option_pcs true");
    string mjson = """[{"id":"a","name":"A","ltt_group":"TC30","ltt_power_w":8000,"ltt_corner_model":"cycle","ltt_corner_cycle_s":0.12,"ltt_lead_in":true,"ltt_option_pcs":false},{"id":"b","name":"B","ltt_corner_model":"xyz"}]""";
    string mdir = Path.Combine(dir, "mcfg"); Directory.CreateDirectory(mdir);
    File.WriteAllText(Path.Combine(mdir, "machines.json"), mjson);
    var mloaded = (await new SettingsRepository(mdir).LoadMachinesAsync()).ToList();
    string mexport = SettingsRepository.SerializeMachines(mloaded);
    var mIssues = ConfigValidator.ValidateMachinesJson(mjson);
    Check(mloaded[0].LttCornerModel == "cycle" && mloaded[0].LttCornerCycleS == 0.12 && mloaded[0].LttLeadIn && !mloaded[0].LttOptionPcs
          && mloaded[1].LttCornerModel == "stop" && mloaded[1].LttCornerCycleS == 0.09 && !mloaded[1].LttLeadIn && mloaded[1].LttOptionPcs
          && mexport.Contains("\"ltt_corner_model\": \"cycle\"") && mexport.Contains("\"ltt_corner_cycle_s\": 0.12") && mexport.Contains("\"ltt_lead_in\": true") && mexport.Contains("\"ltt_option_pcs\": false")
          && mIssues.Any(i => i.Message.Contains("ltt_corner_model")) && ConfigValidator.ValidateMachinesJson(SettingsRepository.SerializeMachines(machines.Values.ToList())).Count == 0,
        "machines.json: ltt_corner_model / ltt_corner_cycle_s / ltt_lead_in / ltt_option_pcs laetakse ja salvestatakse; \"xyz\" → stop + ConfigValidatori hoiatus");

    BoostTests.Run(Check); LstImportTests.Run(Check); LstColumnIdTests.Run(Check);
    ProfileGoldenTests.Run(Check, machines);
    // ── 10. Kuldtest 20 TB Works detailiga (lokaalne; JYRI_LTT_GOLDEN_DIR) ──
    GoldenTbWorks.Run(Check);
}
finally
{
    try { Directory.Delete(dir, true); } catch { /* ajutine kaust */ }
}

Console.WriteLine($"Lõikeparameetrid (LTT): {passed} kontrolli läbitud, {failed.Count} ebaõnnestunud.");
return failed.Count == 0 ? 0 : 1;
