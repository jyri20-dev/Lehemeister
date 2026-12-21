using System.Globalization;
using System.Text;
using System.Text.Json;
using ClosedXML.Excel;
using FinestSteelCalculator.Core.Common;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Infrastructure.Persistence;
using FinestSteelCalculator.Infrastructure.Services;

// Masinate konfiguratsioon: tarnitav machines.json (gaas TC16/5000, Monitori koodid, ConfigValidator), import/eksport
// edasi-tagasi (tundmatud võtmed säilivad tüübiga), range kontroll enne importi, atomaarne asendus varukoopiaga,
// Masinagruppid.xlsx seose uuendus (sobitamine, võimsus laseriallikast, sobitamata ja vigased read), lisa/eemalda reeglid,
// settings.json import/eksport tundmatute võtmetega.
// dotnet run -c Release --project tests\Machines.Config

Console.OutputEncoding = Encoding.UTF8;
CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("et-EE"); // komakohaga keel: JSON ja xlsx peavad olema keelest sõltumatud
int passed = 0;
void Check(bool condition, string name) { if (!condition) throw new Exception("FAIL: " + name); Console.WriteLine("PASS: " + name); passed++; }

string dir = Path.Combine(Path.GetTempPath(), "machines-config-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(dir);
try
{
    // ── 1. Tarnitav machines.json ─────────────────────────────────────────────
    string shippedDir = Path.Combine(AppContext.BaseDirectory, "ConfigData");
    var shipped = await new SettingsRepository(shippedDir).LoadMachinesAsync();
    var byId = shipped.ToDictionary(m => m.Id);
    Check(shipped.Count == 5 && byId.ContainsKey("gaas"), "tarnitav machines.json: 5 masinat, sh gaas");
    var gaas = byId["gaas"];
    Check(gaas.Name == "Gaas" && gaas.Visible && gaas.Enabled && gaas.LttGroup == "TC16" && gaas.LttPowerW == 5000 && gaas.LttEnabled && gaas.PowerKw == 5
          && gaas.MonitorCode == "GAAS" && gaas.LttGas == "" && gaas.BedWidthMm == 6000 && gaas.BedHeightMm == 2500,
        "gaas: nähtav ja aktiivne, LTT TC16 / 5000 W, 5 kW, Monitori kood GAAS, gaas automaatne, laud 6000×2500");
    Check(gaas.Notes.Contains("kontrollida") && gaas.HourlyRate == byId["fiiber"].HourlyRate && gaas.PierceTimeSec == byId["fiiber"].PierceTimeSec,
        "gaas: tunnimäär ja torkeaeg kopeeritud lähimalt masinalt (Fiiber 6kW), märkus „kontrollida”");
    Check(gaas.TruTopsMachine == "TruLaser 5030 classic (L15)" && gaas.TruTopsLaser == "TruFlow 5000" && gaas.TruTopsMachineId == 2000
          && gaas.TruTopsLabel == "TruFlow 5000 · id 2000", "gaas: TruTopsi masin, laser ja id Masinagruppid.xlsx järgi");
    Check(byId["star12"].LttGroup == "TC30" && byId["star12"].LttPowerW == 8000 && byId["star12"].TruTopsMachineId == 10053 && byId["star12"].TruTopsLaser == "TruDisk 8000"
          && byId["disc"].LttGroup == "TC41" && byId["disc"].LttPowerW == 8000 && byId["disc"].TruTopsMachineId == 10001 && byId["disc"].TruTopsLaser == "TruDisk 8000"
          && byId["fiiber"].LttGroup == "TC41" && byId["fiiber"].LttPowerW == 6000 && byId["fiiber"].TruTopsMachineId == 10001 && byId["fiiber"].TruTopsLaser == "TruDisk 6000"
          && byId["laser1"].LttGroup == "TC44" && byId["laser1"].LttPowerW == 24000 && byId["laser1"].TruTopsMachineId == 99001,
        "LTT seos ja TruTopsi id Masinagruppid.xlsx järgi: star12 TC30/8000 (10053), disc TC41/8000, fiiber TC41/6000 (10001), laser1 TC44/24000 (99001)");
    Check(byId["gaas"].MonitorCode == "GAAS" && byId["star12"].MonitorCode == "STAR12" && byId["disc"].MonitorCode == "DISCL1"
          && byId["fiiber"].MonitorCode == "FIBER1" && byId["laser1"].MonitorCode == "LASER1", "Monitori koodid GAAS / STAR12 / DISCL1 (TruTops TcArbeitsplatz id 21; oli DISC1) / FIBER1 / LASER1");
    Check(byId["disc"].Notes.Contains("DISCL1") && byId["disc"].Notes.Contains("DISC1"), "disc: märkus ütleb, et kood DISCL1 tuleb TruTopsi töökohast (oli DISC1)");
    // TruTops Calculate (25.09): aktiivsusfaktor tööplaanide järgi (STAR12/FIBER1 50, teised 100), LTT aja korrektsioon 100 = TruTopsi aeg.
    Check(byId["star12"].ActivityFactorPct == 50 && byId["fiiber"].ActivityFactorPct == 50 && byId["disc"].ActivityFactorPct == 100
          && byId["gaas"].ActivityFactorPct == 100 && byId["laser1"].ActivityFactorPct == 100,
        "tarnitav activity_factor: star12 50, fiiber 50, disc/gaas/laser1 100 (TcWorkingStep m_taetigkeitsFaktor)");
    Check(shipped.All(m => m.LttTimeCorrectionPct == 100 && m.LttTimeCorrectionFactor == 1.0), "tarnitav ltt_time_correction_pct 100 kõigil: LTT aeg = TruTopsi aeg");
    var shippedTm = shipped.ToDictionary(m => m.Id, m => m.TimeMultiplier);
    Check(shipped.All(m => m.Raw.ContainsKey("time_multiplier")) && shippedTm["laser1"] == 1.17 && shippedTm["fiiber"] == 1.38 && shippedTm["star12"] == 1.82
          && shippedTm["disc"] == 1.0 && shippedTm["gaas"] == 1.0,
        "tarnitav time_multiplier: laser1 1,17 (+17 %), fiiber 1,38 (+38 %), star12 1,82 (+82 %), disc ja gaas 1,00 (TruTopsi võrdlus, Jüri 28.10)");
    // Inimfaktor (Jüri 25.09): käsitsemisajad on tarnitavas failis kõigil olemas ja 0 (FinEstil TruTopsis 0) – aeg ega hind ei muutu.
    Check(shipped.All(m => m.HandlingSheetLoadMin == 0 && m.HandlingSheetUnloadMin == 0 && m.HandlingTableCleanMin == 0
                           && m.HandlingPalletChangeMin == 0 && m.HandlingPerPartS == 0 && !FinestSteelCalculator.Core.Services.HumanFactor.IsConfigured(m)),
        "tarnitav inimfaktor 0 kõigil (handling_* võtmed, HumanFactor.IsConfigured = false)");
    string shippedMachinesText = File.ReadAllText(Path.Combine(shippedDir, "machines.json"));
    Check(new[] { "handling_sheet_load_min", "handling_sheet_unload_min", "handling_table_clean_min", "handling_pallet_change_min", "handling_per_part_s" }
            .All(k => System.Text.RegularExpressions.Regex.Matches(shippedMachinesText, "\"" + k + "\": 0\\.0").Count == 5),
        "tarnitav machines.json: viis handling_* võtit igal masinal väärtusega 0.0");
    Check(shipped.All(m => m.Visible && m.Enabled && m.LttEnabled && m.LttCornerAccelMs2 == 1.8 && m.LttContourOverheadS == 0), "kõik tarnitavad masinad aktiivsed, LTT lubatud, nurga kiirendus 1,8");
    var shippedIssues = await ConfigValidator.ValidateAllAsync(shippedDir);
    var machineIssues = shippedIssues.Where(i => i.Source.StartsWith("machines.json")).ToList();
    Check(machineIssues.Count == 0, "tarnitav machines.json läbib ConfigValidatori: " + string.Join(" | ", machineIssues));
    string shippedJson = File.ReadAllText(Path.Combine(shippedDir, "machines.json"));
    var strict = ConfigValidator.ValidateMachinesJson(shippedJson);
    Check(strict.Count == 0, "tarnitav machines.json läbib range importkontrolli: " + string.Join(" | ", strict));
    Check(shipped.All(m => m.Raw.ContainsKey("parameter_profile") && m.Raw["parameter_profile"] is JsonElement { ValueKind: JsonValueKind.String }
                           && m.Raw["power_w"] is JsonElement { ValueKind: JsonValueKind.Number }), "Raw hoiab tundmatud võtmed JsonElement-kloonidena tüübiga");

    // ── 2. Import/eksport edasi-tagasi tundmatute võtmetega ───────────────────
    string cfg = Path.Combine(dir, "ConfigData");
    Directory.CreateDirectory(cfg);
    string original = """
        [
          {"id":"a","name":"Masin A","power_kw":6.0,"hourly_rate":100.5,"custom_flag":true,"custom_obj":{"x":[1,2,3],"y":"tekst õäöü"},"monitor_code":"A1","ltt_group":"tc41","ltt_power_w":6000},
          {"id":"b","name":"Masin B","power_kw":8,"hourly_rate":95,"custom_num":12.5,"custom_null":null}
        ]
        """;
    File.WriteAllText(Path.Combine(cfg, "machines.json"), original);
    var repo = new SettingsRepository(cfg);
    var loaded = (await repo.LoadMachinesAsync()).ToList();
    Check(loaded.Count == 2 && loaded[0].LttGroup == "TC41" && loaded[0].MonitorCode == "A1" && loaded[1].TruTopsMachineId == 0 && loaded[1].Notes == "",
        "import: 2 masinat, ltt_group suurtähtedeks, puuduv TruTopsi id = 0, märkus tühi");
    Check(loaded.All(m => m.ActivityFactorPct == 100 && m.LttTimeCorrectionPct == 100 && m.LttTimeCorrectionFactor == 1.0),
        "import: puuduv activity_factor = 100, puuduv ltt_time_correction_pct = 100 (aeg muutmata)");
    Check(loaded.All(m => m.TimeMultiplier == 1.0 && m.TimeMultiplierFactor == 1.0), "import: puuduv time_multiplier = 1,00 (aja kordaja, aeg muutmata)");
    Check(loaded.All(m => m.HandlingSheetLoadMin == 0 && m.HandlingSheetUnloadMin == 0 && m.HandlingTableCleanMin == 0 && m.HandlingPalletChangeMin == 0 && m.HandlingPerPartS == 0),
        "import: puuduvad handling_* võtmed = 0 (inimfaktorit ei arvestata)");
    string exported = SettingsRepository.SerializeMachines(loaded);
    using (var doc = JsonDocument.Parse(exported))
    {
        var a = doc.RootElement[0];
        var b = doc.RootElement[1];
        Check(a.GetProperty("custom_flag").ValueKind == JsonValueKind.True && a.GetProperty("custom_obj").GetProperty("x").GetArrayLength() == 3
              && a.GetProperty("custom_obj").GetProperty("y").GetString() == "tekst õäöü" && b.GetProperty("custom_num").GetDouble() == 12.5
              && b.GetProperty("custom_null").ValueKind == JsonValueKind.Null,
            "eksport: tundmatud võtmed (tõeväärtus, objekt, massiiv, arv, null) samal kujul");
        Check(a.GetProperty("hourly_rate").GetDouble() == 100.5 && a.GetProperty("ltt_group").GetString() == "TC41"
              && a.GetProperty("trutops_machine_id").ValueKind == JsonValueKind.Null && a.GetProperty("notes").GetString() == "" && a.GetProperty("ltt_lens").ValueKind == JsonValueKind.Null,
            "eksport: tuntud võtmed tüübitud väljadest (TruTopsi id null = teadmata, ltt_lens null = automaatne)");
    }
    Check(exported.Contains("\"hourly_rate\": 100.5") && exported.Contains("õäöü") && !exported.Contains("\\u00") && exported.Contains("\n  {"),
        "eksport: kena JSON, arvud punktiga (et-EE lokaadis), eesti tähed tähtedena");
    loaded[1].HourlyRate = 99.25;
    loaded[1].ActivityFactorPct = 50;
    loaded[1].LttTimeCorrectionPct = 110;
    loaded[1].TimeMultiplier = 1.38;
    loaded[1].TruTopsMachineId = 10001;
    loaded[1].TruTopsLaser = "TruDisk 8000";
    loaded[1].Notes = "kontrollida";
    loaded[1].HandlingSheetLoadMin = 2.5;
    loaded[1].HandlingSheetUnloadMin = 3;
    loaded[1].HandlingTableCleanMin = 1.25;
    loaded[1].HandlingPalletChangeMin = 0.5;
    loaded[1].HandlingPerPartS = 12;
    await repo.SaveMachinesAsync(loaded);
    var again = (await repo.LoadMachinesAsync()).ToList();
    string savedMachines = File.ReadAllText(Path.Combine(cfg, "machines.json"));
    Check(again[1].HandlingSheetLoadMin == 2.5 && again[1].HandlingSheetUnloadMin == 3 && again[1].HandlingTableCleanMin == 1.25
          && again[1].HandlingPalletChangeMin == 0.5 && again[1].HandlingPerPartS == 12 && again[0].HandlingPerPartS == 0
          && savedMachines.Contains("\"handling_sheet_load_min\": 2.5") && savedMachines.Contains("\"handling_sheet_unload_min\": 3")
          && savedMachines.Contains("\"handling_table_clean_min\": 1.25") && savedMachines.Contains("\"handling_pallet_change_min\": 0.5")
          && savedMachines.Contains("\"handling_per_part_s\": 12"),
        "inimfaktor: salvesta → loe uuesti, viis handling_* võtit failis punktiga (et-EE lokaadis) ja tagasi");
    using (var hfDoc = JsonDocument.Parse(SettingsRepository.SerializeMachines(again)))
        Check(hfDoc.RootElement[1].GetProperty("handling_per_part_s").GetDouble() == 12 && hfDoc.RootElement[1].GetProperty("handling_table_clean_min").GetDouble() == 1.25
              && hfDoc.RootElement[0].GetProperty("handling_sheet_load_min").GetDouble() == 0,
            "inimfaktor: SerializeMachines (eksport) kirjutab handling_* võtmed");
    Check(again[1].ActivityFactorPct == 50 && again[1].LttTimeCorrectionPct == 110 && Math.Abs(again[1].LttTimeCorrectionFactor - 1.1) < 1e-12
          && File.ReadAllText(Path.Combine(cfg, "machines.json")).Contains("\"activity_factor\": 50") && File.ReadAllText(Path.Combine(cfg, "machines.json")).Contains("\"ltt_time_correction_pct\": 110"),
        "salvesta → loe uuesti: activity_factor 50 ja ltt_time_correction_pct 110 failis ja tagasi (kordaja 1,1)");
    Check(again[1].TimeMultiplier == 1.38 && again[1].TimeMultiplierFactor == 1.38 && again[0].TimeMultiplier == 1.0
          && savedMachines.Contains("\"time_multiplier\": 1.38")
          && JsonDocument.Parse(SettingsRepository.SerializeMachines(again)).RootElement[1].GetProperty("time_multiplier").GetDouble() == 1.38,
        "Jüri 28.10 aja kordaja: time_multiplier 1,38 salvestub punktiga (et-EE lokaadis), loetakse tagasi ja eksport kirjutab selle; teine masin 1,00");
    Check(new MachineConfig { TimeMultiplier = 0 }.TimeMultiplierFactor == 1.0 && new MachineConfig { TimeMultiplier = double.NaN }.TimeMultiplierFactor == 1.0
          && new MachineConfig { TimeMultiplier = 9 }.TimeMultiplierFactor == MachineConfig.TimeMultiplierMax && new MachineConfig { TimeMultiplier = 0.1 }.TimeMultiplierFactor == MachineConfig.TimeMultiplierMin,
        "aja kordaja: 0 / NaN = 1,00 (muutmata), väljaspool 0,2…5,0 piiratakse");
    // Jüri 28.10: aja kordaja ka protsendina (TimeMultiplierText; Masinad leht ja Seaded loevad sellega, salvestub ainult kordaja).
    static bool Near(double a, double b) => Math.Abs(a - b) < 1e-9;
    Check(TimeMultiplierText.TryParsePercent("+38", out double pPlus) && Near(pPlus, 38) && Near(TimeMultiplierText.FromPercent(pPlus), 1.38)
          && TimeMultiplierText.TryParsePercent("-10", out double pMinus) && Near(pMinus, -10) && Near(TimeMultiplierText.FromPercent(pMinus), 0.9)
          && TimeMultiplierText.TryParsePercent("\u221210", out double pUnicode) && Near(pUnicode, -10)
          && TimeMultiplierText.TryParsePercent("38 %", out double pSuffix) && Near(pSuffix, 38) && TimeMultiplierText.TryParsePercent("+12,5%", out double pComma) && Near(pComma, 12.5)
          && TimeMultiplierText.TryParsePercent("0", out double pZero) && pZero == 0 && TimeMultiplierText.FromPercent(pZero) == 1.0,
        "aja muutus %: „+38” → 1,38, „-10” / „−10” → 0,90, „38 %” ja „+12,5%” loetakse, „0” → 1,00");
    Check(TimeMultiplierText.TryParseFactor("1,38", out double fComma) && Near(fComma, 1.38) && TimeMultiplierText.TryParseFactor("0.9", out double fDot) && Near(fDot, 0.9)
          && TimeMultiplierText.TryParseFactor("0,2", out _) && TimeMultiplierText.TryParseFactor("5", out _),
        "aja kordaja: „1,38” ja „0.9” loetakse, piirid 0,2 ja 5 lubatud");
    Check(!TimeMultiplierText.TryParsePercent("-81", out _) && !TimeMultiplierText.TryParsePercent("401", out _) && TimeMultiplierText.TryParsePercent("-80", out _) && TimeMultiplierText.TryParsePercent("+400 %", out _)
          && !TimeMultiplierText.TryParsePercent("abc", out _) && !TimeMultiplierText.TryParsePercent("+", out _) && !TimeMultiplierText.TryParsePercent("", out _)
          && !TimeMultiplierText.TryParseFactor("0,19", out _) && !TimeMultiplierText.TryParseFactor("5.01", out _) && !TimeMultiplierText.TryParseFactor("9", out _) && !TimeMultiplierText.TryParseFactor("1,3,8", out _),
        "aja kordaja / %: väljaspool −80…+400 % ja 0,2…5,0 ning tekst või pooleli „+” on viga");
    Check(TimeMultiplierText.Label(1.38) == "1,38 (+38 %)" && TimeMultiplierText.Label(1.0) == "1,00 (0 %)" && TimeMultiplierText.Label(0.9) == "0,90 (\u221210 %)"
          && TimeMultiplierText.Label(1.38, english: true) == "1.38 (+38 %)" && TimeMultiplierText.Label(1.125) == "1,125 (+12,5 %)"
          && TimeMultiplierText.PercentField(1.38) == "+38" && TimeMultiplierText.PercentField(0.9) == "-10" && TimeMultiplierText.PercentField(1.0) == "0"
          && TimeMultiplierText.FactorField(1.38) == "1.38" && TimeMultiplierText.FactorField(1.0) == "1.00" && Near(TimeMultiplierText.ToPercent(1.38), 38),
        "aja kordaja tekst: tabel „1,38 (+38 %)” / „1,00 (0 %)” / „0,90 (−10 %)”, väljad „+38” / „-10” / „0” ja „1.38” / „1.00”");
    Check(TimeMultiplierText.TryFromTimes(0.40, 0.29, out double fTimes) && fTimes == 1.38 && TimeMultiplierText.Percent(fTimes) == "+38 %"
          && !TimeMultiplierText.TryFromTimes(0.40, 0, out _) && !TimeMultiplierText.TryFromTimes(-1, 0.29, out _) && !TimeMultiplierText.TryFromTimes(10, 1, out double fHigh) && fHigh == 10,
        "aja kordaja kalkulaator: 0,40 / 0,29 = 1,38 (+38 %); aeg ≤ 0 või suhe üle 5,0 on viga");
    foreach (double f in new[] { 0.2, 0.5, 0.9, 1.0, 1.17, 1.38, 1.82, 2.5, 5.0 })
        Check(TimeMultiplierText.TryParsePercent(TimeMultiplierText.PercentField(f), out double back) && Near(TimeMultiplierText.FromPercent(back), f),
            $"aja kordaja {f}: kordaja → % → kordaja on sama ({TimeMultiplierText.PercentField(f)} %)");
    var tmIssues = ConfigValidator.ValidateMachinesJson("""[{"id":"a","name":"A","time_multiplier":7},{"id":"b","name":"B","time_multiplier":"1.38"},{"id":"c","name":"C","time_multiplier":1.38}]""");
    Check(tmIssues.Any(i => i.Source == "machines.json[0]" && i.Message.Contains("time_multiplier")) && tmIssues.Any(i => i.Source == "machines.json[1]" && i.Message.Contains("time_multiplier"))
          && !tmIssues.Any(i => i.Source == "machines.json[2]" && i.Message.Contains("time_multiplier")),
        "ConfigValidator: time_multiplier 7 (väljaspool 0,2…5,0) ja tekst \"1.38\" märgitakse, 1.38 on korras: " + string.Join(" | ", tmIssues));
    Check(again[1].HourlyRate == 99.25 && again[1].TruTopsMachineId == 10001 && again[1].TruTopsLaser == "TruDisk 8000" && again[1].Notes == "kontrollida"
          && ((JsonElement)again[1].Raw["custom_num"]).GetDouble() == 12.5 && ((JsonElement)again[0].Raw["custom_obj"]).GetProperty("y").GetString() == "tekst õäöü"
          && !File.Exists(Path.Combine(cfg, "machines.json.tmp")),
        "salvesta → loe uuesti: muudetud väljad ja tundmatud võtmed failis alles, ajutist faili ei jää");
    Check(SettingsRepository.SerializeMachines(again) == SettingsRepository.SerializeMachines((await repo.LoadMachinesAsync()).ToList()),
        "eksport on determineeritud: sama loend → sama tekst");
    // Uus masin (pole failis): kirje tuleb mälus olevast Raw-st (mallilt kopeeritud võtmed), mitte failist.
    var fromTemplate = MachineCatalog.CreateFromTemplate("Masin C", again[0], again);
    again.Add(fromTemplate);
    await repo.SaveMachinesAsync(again);
    var three = (await repo.LoadMachinesAsync()).ToList();
    Check(three.Count == 3 && three[2].Id == "masin_c" && ((JsonElement)three[2].Raw["custom_flag"]).ValueKind == JsonValueKind.True
          && three[2].MonitorCode == "" && three[2].MonitorCodeOrDefault == "MASINC" && three[2].Notes.Contains("kontrollida"),
        "uus masin mallist salvestub koos malli tundmatute võtmetega, oma id ja Monitori vaikekoodiga");

    // ── 3. Range kontroll enne importi ───────────────────────────────────────
    string[] bad =
    {
        "{\"id\":\"x\"}",                                                   // objekt, mitte massiiv
        "[]",                                                               // tühi
        "[1, 2]",                                                           // elemendid pole objektid
        "[{\"name\":\"ilma id-ta\"}]",                                      // id puudub
        "[{\"id\":\"a\",\"name\":\"A\"},{\"id\":\"A\",\"name\":\"B\"}]",    // korduv id (tõstutundetult)
        "[{\"id\":\"a\",\"name\":\"\"}]",                                   // tühi nimi
        "[{\"id\":\"a\",\"name\":\"A\",",                                   // vigane JSON
        "",                                                                 // tühi fail
    };
    foreach (var json in bad)
    {
        var issues = ConfigValidator.ValidateMachinesJson(json);
        Check(ConfigFileExchange.HasErrors(issues) && issues.All(i => i.Message.Length > 0), "import keeldub: " + (json.Length == 0 ? "(tühi)" : json));
    }
    var warnOnly = ConfigValidator.ValidateMachinesJson("[{\"id\":\"a\",\"name\":\"A\",\"monitor_code\":\"A 1\",\"hourly_rate\":-5}]");
    Check(!ConfigFileExchange.HasErrors(warnOnly) && warnOnly.Count == 2 && ConfigFileExchange.Describe(warnOnly).Contains("[Warning] machines.json[0]"),
        "tühikuga monitor_code ja negatiivne tunnimäär on hoiatused, import lubatud: " + string.Join(" | ", warnOnly));
    Check(!ConfigFileExchange.HasErrors(ConfigValidator.ValidateMachinesJson(original)) && ConfigFileExchange.Validate("machines", original).Count == 0
          && ConfigFileExchange.Validate("settings", "{}").Count == 0, "korrektne fail läbib kontrolli (Validate: machines / settings)");
    var dup = ConfigValidator.ValidateMachinesJson("[{\"id\":\"a\",\"name\":\"A\"},{\"id\":\"A\",\"name\":\"B\"}]");
    Check(dup.Single().Source == "machines.json[1]" && dup.Single().Message.Contains("kordub"), "korduv id: teade näitab teist kirjet");

    // F2: masinavalik ei tohi jääda tühjaks – vähemalt üks masin peab olema korraga aktiivne (enabled) ja nähtav (visible).
    var allOff = ConfigValidator.ValidateMachinesJson("[{\"id\":\"x\",\"name\":\"X\",\"enabled\":false}]");
    var allHidden = ConfigValidator.ValidateMachinesJson("[{\"id\":\"x\",\"name\":\"X\",\"visible\":false},{\"id\":\"y\",\"name\":\"Y\",\"enabled\":false}]");
    var oneOn = ConfigValidator.ValidateMachinesJson("[{\"id\":\"x\",\"name\":\"X\",\"visible\":false},{\"id\":\"y\",\"name\":\"Y\"}]");
    Check(ConfigFileExchange.HasErrors(allOff) && allOff.Single().Message.Contains("aktiivne") && allOff.Single().Message.Contains("nähtav")
          && ConfigFileExchange.HasErrors(allHidden) && allHidden.Single().Severity == Severity.Error && oneOn.Count == 0,
        "F2: import keeldub, kui ükski masin pole korraga aktiivne ja nähtav (viga, mitte hoiatus); üks aktiivne nähtav masin piisab");
    var offByText = ConfigValidator.ValidateMachinesJson("[{\"id\":\"x\",\"name\":\"X\",\"enabled\":0},{\"id\":\"y\",\"name\":\"Y\",\"visible\":\"false\"}]");
    Check(offByText.Any(i => i.Severity == Severity.Error && i.Message.Contains("aktiivne")), "F2: enabled 0 ja visible \"false\" loeb laadija välja lülitatuks – ka siis on viga");

    // F3: tuntud arvuvõti tekstina ("100,5") või tõeväärtus tekstina ("true") on viga võtme ja masina id-ga, mitte vaikne vaikeväärtus.
    var typed = ConfigValidator.ValidateMachinesJson("[{\"id\":\"a\",\"name\":\"A\",\"hourly_rate\":\"100,5\",\"enabled\":\"true\",\"ltt_lens\":null,\"trutops_machine_id\":null,"
        + "\"ltt_power_w\":\"6000\",\"pierce_time\":40,\"setup_time\":999,\"rapid_mm_min\":999999}]");
    var typedErrors = typed.Where(i => i.Severity == Severity.Error).ToList();
    Check(typedErrors.Count == 3 && typedErrors.All(i => i.Source == "machines.json[0]" && i.Message.Contains("Masin \"a\""))
          && typedErrors.Any(i => i.Message.Contains("'hourly_rate'") && i.Message.Contains("\"100,5\"") && i.Message.Contains("arv"))
          && typedErrors.Any(i => i.Message.Contains("'enabled'") && i.Message.Contains("true või false"))
          && typedErrors.Any(i => i.Message.Contains("'ltt_power_w'")),
        "F3: hourly_rate \"100,5\", ltt_power_w \"6000\" ja enabled \"true\" on vead võtme ja masina id-ga: " + string.Join(" | ", typedErrors));
    var typedWarnings = typed.Where(i => i.Severity == Severity.Warning).Select(i => i.Message).ToList();
    Check(typedWarnings.Count == 3 && typedWarnings.Any(m => m.StartsWith("'pierce_time'")) && typedWarnings.Any(m => m.StartsWith("'setup_time'")) && typedWarnings.Any(m => m.StartsWith("'rapid_mm_min'")),
        "F3: vahemikuhoiatused võtmetel, mida laadija loeb (pierce_time, setup_time, rapid_mm_min): " + string.Join(" | ", typedWarnings));
    Check(!typed.Any(i => i.Message.Contains("ltt_lens") || i.Message.Contains("trutops_machine_id")), "F3: ltt_lens null ja trutops_machine_id null on lubatud");
    // TruTops Calculate: activity_factor 0…100 ja ltt_time_correction_pct 10…300 – väljaspool hoiatus; tekstina viga.
    var actIssues = ConfigValidator.ValidateMachinesJson("[{\"id\":\"a\",\"name\":\"A\",\"activity_factor\":150,\"ltt_time_correction_pct\":0},{\"id\":\"b\",\"name\":\"B\",\"activity_factor\":\"50\"},{\"id\":\"c\",\"name\":\"C\",\"activity_factor\":50,\"ltt_time_correction_pct\":110}]");
    Check(!ConfigFileExchange.HasErrors(ConfigValidator.ValidateMachinesJson("[{\"id\":\"c\",\"name\":\"C\",\"activity_factor\":50,\"ltt_time_correction_pct\":110}]"))
          && actIssues.Count(i => i.Severity == Severity.Warning && i.Source == "machines.json[0]" && i.Message.Contains("'activity_factor'")) == 1
          && actIssues.Count(i => i.Severity == Severity.Warning && i.Source == "machines.json[0]" && i.Message.Contains("'ltt_time_correction_pct'")) == 1
          && actIssues.Count(i => i.Severity == Severity.Error && i.Source == "machines.json[1]" && i.Message.Contains("'activity_factor'")) == 1
          && !actIssues.Any(i => i.Source == "machines.json[2]"),
        "TruTops Calculate: activity_factor 150 ja ltt_time_correction_pct 0 on hoiatused, \"50\" tekstina viga, 50 / 110 korras: " + string.Join(" | ", actIssues));
    // Inimfaktor: negatiivne käsitsemisaeg on viga, üle 120 min lehe kohta (7200 s tüki kohta) hoiatus, tekstina viga; 0…120 korras.
    var hfIssues = ConfigValidator.ValidateMachinesJson("[{\"id\":\"a\",\"name\":\"A\",\"handling_sheet_load_min\":-1,\"handling_per_part_s\":-0.5}," +
        "{\"id\":\"b\",\"name\":\"B\",\"handling_table_clean_min\":121,\"handling_per_part_s\":7201}," +
        "{\"id\":\"c\",\"name\":\"C\",\"handling_pallet_change_min\":\"2\"}," +
        "{\"id\":\"d\",\"name\":\"D\",\"handling_sheet_load_min\":2,\"handling_sheet_unload_min\":3.5,\"handling_table_clean_min\":120,\"handling_pallet_change_min\":0,\"handling_per_part_s\":15}]");
    Check(hfIssues.Count(i => i.Severity == Severity.Error && i.Source == "machines.json[0]" && i.Message.Contains("'handling_sheet_load_min'")) == 1
          && hfIssues.Count(i => i.Severity == Severity.Error && i.Source == "machines.json[0]" && i.Message.Contains("'handling_per_part_s'")) == 1
          && hfIssues.Count(i => i.Severity == Severity.Warning && i.Source == "machines.json[1]" && i.Message.Contains("'handling_table_clean_min'")) == 1
          && hfIssues.Count(i => i.Severity == Severity.Warning && i.Source == "machines.json[1]" && i.Message.Contains("'handling_per_part_s'")) == 1
          && hfIssues.Count(i => i.Severity == Severity.Error && i.Source == "machines.json[2]" && i.Message.Contains("'handling_pallet_change_min'")) == 1
          && !hfIssues.Any(i => i.Source == "machines.json[3]") && hfIssues.Count == 5,
        "inimfaktor: handling_* < 0 viga, > 120 min / > 7200 s hoiatus, \"2\" tekstina viga, 0…120 korras: " + string.Join(" | ", hfIssues));
    Check(ConfigValidator.ValidateMachinesJson("[{\"id\":\"a\",\"name\":\"A\",\"hourly_rate\":100.5,\"enabled\":true,\"ltt_lens\":7.5,\"trutops_machine_id\":10001,\"visible\":false},{\"id\":\"b\",\"name\":\"B\"}]").Count == 0,
        "F3: õiget tüüpi väärtused läbivad");
    Check(ConfigFileExchange.HasErrors(ConfigValidator.ValidateMachinesJson("[{\"id\":\"a\",\"name\":\"A\",\"ltt_lens\":\"7,5\",\"visible\":1}]")),
        "F3: ltt_lens tekstina ja visible arvuna on vead");
    // Otsus: vana fail laetakse endiselt leebelt (tekst-arv → vaikeväärtus, et rakendus käivituks), aga sama kontroll failist
    // (ValidateMachinesFileAsync) käib käivitusel ja MainWindow näitab vead – need ei jää vaikseks.
    string oldDir = Path.Combine(dir, "old");
    Directory.CreateDirectory(oldDir);
    File.WriteAllText(Path.Combine(oldDir, "machines.json"), "[{\"id\":\"a\",\"name\":\"A\",\"hourly_rate\":\"100,5\",\"power_kw\":\"6\",\"enabled\":\"true\"}]");
    var oldLoaded = await new SettingsRepository(oldDir).LoadMachinesAsync();
    var oldIssues = await ConfigValidator.ValidateMachinesFileAsync(oldDir);
    Check(oldLoaded.Single().HourlyRate == 0 && oldLoaded.Single().PowerKw == 6 && oldLoaded.Single().Enabled
          && ConfigFileExchange.HasErrors(oldIssues) && oldIssues.Count(i => i.Severity == Severity.Error) == 3,
        "F3: vana fail laetakse leebelt (\"100,5\" → 0, \"6\" → 6, \"true\" → true) ja käivituse kontroll failist annab 3 viga");
    var startupAll = await ConfigValidator.ValidateAllAsync(oldDir);
    Check(startupAll.Count(i => i.Source.StartsWith("machines.json") && i.Severity == Severity.Error) == 3, "F3: ValidateAllAsync kasutab sama range kontrolli");
    Check((await ConfigValidator.ValidateMachinesFileAsync(Path.Combine(dir, "puudub"))).Single().Message.Contains("puudub"), "käivituse kontroll: puuduv machines.json on hoiatus");

    // F6: id ja nimi äärmiste tühikuteta laadimisel ja salvestusel; äärmised tühikud on hoiatus, tühi id pärast trimmi viga.
    string padDir = Path.Combine(dir, "pad");
    Directory.CreateDirectory(padDir);
    File.WriteAllText(Path.Combine(padDir, "machines.json"), "[{\"id\":\" star12 \",\"name\":\" Star 12 \",\"custom\":1}]");
    var padIssues = await ConfigValidator.ValidateMachinesFileAsync(padDir);
    Check(!ConfigFileExchange.HasErrors(padIssues) && padIssues.Single().Severity == Severity.Warning && padIssues.Single().Message.Contains("tühikutega"),
        "F6: id äärmiste tühikutega on hoiatus, import lubatud: " + padIssues.Single());
    var padRepo = new SettingsRepository(padDir);
    var padLoaded = (await padRepo.LoadMachinesAsync()).ToList();
    Check(padLoaded.Single().Id == "star12" && padLoaded.Single().Name == "Star 12", "F6: laadimine trimmib id ja nime");
    padLoaded[0].Id = " star12";
    padLoaded[0].Name = "  Star 12  ";
    await padRepo.SaveMachinesAsync(padLoaded);
    using (var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(padDir, "machines.json"))))
        Check(doc.RootElement[0].GetProperty("id").GetString() == "star12" && doc.RootElement[0].GetProperty("name").GetString() == "Star 12" && doc.RootElement[0].GetProperty("custom").GetInt32() == 1,
            "F6: salvestus trimmib id ja nime; faili kirje leitakse trimmitud id järgi (tundmatu võti alles)");
    Check(SettingsRepository.SerializeMachines(new[] { new MachineConfig { Id = " x ", Name = " X " } }).Contains("\"id\": \"x\"") , "F6: eksport trimmib id");
    Check(ConfigFileExchange.HasErrors(ConfigValidator.ValidateMachinesJson("[{\"id\":\"   \",\"name\":\"A\"}]"))
          && ConfigValidator.ValidateMachinesJson("[{\"id\":\" a \",\"name\":\"A\"},{\"id\":\"a\",\"name\":\"B\"}]").Any(i => i.Severity == Severity.Error && i.Message.Contains("kordub")),
        "F6: tühi id pärast trimmi on viga; „ a ” ja „a” on korduv id");

    // ── 4. ReplaceFile: atomaarne asendus + varukoopia ────────────────────────
    string target = Path.Combine(cfg, "machines.json");
    string before = File.ReadAllText(target);
    string backup = ConfigFileExchange.ReplaceFile(target, exported);
    // Varukoopia nimemuster on Jüri oma (<fail>.backup_yyyyMMdd_HHmmss): sama, mida Tehnoloogiad leht, clients.json ja
    // cutting_parameters.json kasutavad, et ConfigData kaustas oleks üks muster.
    Check(File.Exists(backup) && System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(backup), @"^machines\.json\.backup_\d{8}_\d{6}$")
          && File.ReadAllText(backup) == before
          && File.ReadAllText(target) == exported && !File.Exists(target + ".tmp"),
        "ReplaceFile: uus sisu paigas, vana fail machines.json.backup_<aeg> all (Jüri muster), ajutist faili ei jää");
    string backup2 = ConfigFileExchange.ReplaceFile(target, exported);
    Check(backup2 != backup && File.Exists(backup2) && File.Exists(backup), "ReplaceFile: sama sekundi teine varukoopia saab eri nime, esimene jääb alles");
    string fresh = Path.Combine(dir, "fresh", "machines.json");
    Check(ConfigFileExchange.ReplaceFile(fresh, "[]") == "" && File.ReadAllText(fresh) == "[]", "ReplaceFile: puuduv sihtfail luuakse ilma varukoopiata");
    Check(!File.ReadAllBytes(target).Take(3).SequenceEqual(new byte[] { 0xEF, 0xBB, 0xBF }) && Encoding.UTF8.GetString(File.ReadAllBytes(target)).Contains("õäöü"),
        "ReplaceFile: UTF-8 ilma BOM-ita");
    var afterImport = (await repo.LoadMachinesAsync()).ToList();
    Check(afterImport.Count == 2 && afterImport[0].Name == "Masin A" && ((JsonElement)afterImport[0].Raw["custom_obj"]).GetProperty("x").GetArrayLength() == 3,
        "import (eksporditud fail) → laadimine annab sama loendi tundmatute võtmetega");

    // ── 5. Masinagruppid.xlsx: seose uuendus ──────────────────────────────────
    string xlsx = Path.Combine(dir, "Masinagruppid.xlsx");
    using (var wb = new XLWorkbook())
    {
        var ws = wb.AddWorksheet("Leht1");
        string[] header = { "Nimi", "Nimetus1", "Nimetus2", "Id", "Gruppi id" };
        for (int c = 0; c < header.Length; c++) ws.Cell(1, c + 1).Value = header[c];
        (string Name, string M, string L, int Id, string G)[] rows =
        {
            ("Gaas", "TruLaser 5030 classic (L15)", "TruFlow 5000", 2000, "TC16"),
            ("Star12", "TruLaser 3060 (L66) -1 (Sin 840D)", "TruDisk 8000", 10053, "TC30"),
            ("DISC1", "TruLaser 5030 (L68) - (SIN 840D)", "TruDisk 8000", 10001, "TC41"),
            ("Fiber1", "TruLaser 5030 (L68) - (SIN 840D)", "TruDisk 6000 (L68)", 10001, "TC41"), // sufiks (L68) ei ole võimsus
            ("LASER1", "TruLaser 5060 (L76)", "TruDisk 24000", 99001, "TC44"),
            ("Tundmatu", "TruLaser 1030", "TruDisk 3000", 123, "TC10"),
            ("Vigane", "TruLaser 1030", "TruDisk", 124, "TC10"),
            ("Kahtlane", "TruLaser 1030", "8000 2019", 125, "TC10"), // kaks sobivat arvu ilma laseri nimeta: mitmeti mõistetav
        };
        for (int r = 0; r < rows.Length; r++)
        {
            ws.Cell(r + 2, 1).Value = rows[r].Name;
            ws.Cell(r + 2, 2).Value = rows[r].M;
            ws.Cell(r + 2, 3).Value = rows[r].L;
            ws.Cell(r + 2, 4).Value = rows[r].Id;
            ws.Cell(r + 2, 5).Value = rows[r].G;
        }
        ws.Cell(10, 1).Value = ""; // tühi rida jäetakse vahele
        wb.SaveAs(xlsx);
    }
    var read = MachineGroupsXlsx.Read(xlsx);
    Check(read.Count == 8 && read[1].Name == "Star12" && read[1].MachineId == "10053" && read[1].Group == "TC30" && read[0].Laser == "TruFlow 5000" && read[6].RowNumber == 8,
        "xlsx: 8 rida, veerud nime järgi, arv-id tekstina, rea number teate jaoks");
    Check(MachineGroupsXlsx.TryParsePowerW("TruDisk 8000", out var p1) && p1 == 8000 && MachineGroupsXlsx.TryParsePowerW("TruFlow 5000", out var p2) && p2 == 5000
          && MachineGroupsXlsx.TryParsePowerW("TruDisk 24000", out var p3) && p3 == 24000 && MachineGroupsXlsx.TryParsePowerW("6 kW", out var p4) && p4 == 6000
          && MachineGroupsXlsx.TryParsePowerW("TruDisk 6001.5", out var p5) && p5 == 6002 && !MachineGroupsXlsx.TryParsePowerW("TruDisk", out _) && !MachineGroupsXlsx.TryParsePowerW("", out _),
        "võimsus laseriallikast: 8000, 5000, 24000, „6 kW” → 6000, ilma arvuta → viga");
    // F1: võimsus on laseriallika nimele järgnev arv, sufiks ei loe kunagi; ilma nimeta üks arv 750–30 000 W; mitu erinevat → viga.
    int P(string s) => MachineGroupsXlsx.TryParsePowerW(s, out var w) ? w : -1;
    Check(P("TruDisk 6000 (L68)") == 6000 && P("TruDisk 8000 v2") == 8000 && P("TruDisk 8000 2019") == 8000 && P("TruDisk 6 kW") == 6000 && P("TruFlow 5000") == 5000
          && P("TruLaser 5030 (L68) TruDisk 6000") == 6000 && P("6 kW") == 6000 && P("6000 W") == 6000 && P("8000") == 8000 && P("TruFiber 3000 / 2019") == 3000
          && P("trudisk 8,5 kW") == 8500,
        "F1: TruDisk 6000 (L68) → 6000, TruDisk 8000 v2 → 8000, TruDisk 8000 2019 → 8000, TruDisk 6 kW → 6000; TruLaser 5030 ei ole võimsus");
    Check(!MachineGroupsXlsx.TryParsePowerW("8000 2019", out _, out var amb) && amb.Contains("mitmeti") && amb.Contains("8000 W") && amb.Contains("2019 W")
          && !MachineGroupsXlsx.TryParsePowerW("TruDisk 6000 / TruDisk 8000", out _, out var amb2) && amb2.Contains("mitmeti")
          && !MachineGroupsXlsx.TryParsePowerW("(L68)", out _, out var none) && none.Contains("ei saa võimsust lugeda")
          && !MachineGroupsXlsx.TryParsePowerW("TruDisk 68", out _) && !MachineGroupsXlsx.TryParsePowerW("TruDisk 500", out _) && !MachineGroupsXlsx.TryParsePowerW("TruDisk 40000", out _),
        "F1: mitu erinevat sobivat arvu või vahemikust väljas → viga teatega, mitte arvamine: " + amb);
    // Masinad nagu enne Jüri tabelit: star12 TC41/6000, disc vana koodiga DISC, fiiber FIBER1, laser1; gaas puudub; „Vigane” on olemas.
    var machines = new List<MachineConfig>
    {
        new() { Id = "laser1", Name = "24kW Laser 1", MonitorCode = "LASER1", LttGroup = "TC44", LttPowerW = 24000, TruTopsMachine = "TruLaser 5060 (L76)", TruTopsLaser = "TruDisk 24000", TruTopsMachineId = 99001 },
        new() { Id = "disc", Name = "8kW Disc", MonitorCode = "DISC", LttGroup = "TC41", LttPowerW = 8000 },
        new() { Id = "fiiber", Name = "Fiiber 6kW", MonitorCode = "FIBER1", LttGroup = "TC41", LttPowerW = 6000 },
        new() { Id = "star12", Name = "Star 12", LttGroup = "TC41", LttPowerW = 6000 },
        new() { Id = "vigane", Name = "Vigane", LttGroup = "TC10", LttPowerW = 3000 },
        new() { Id = "kahtlane", Name = "Kahtlane", LttGroup = "TC10", LttPowerW = 3000 },
    };
    Check(MachineGroupsXlsx.Find("Fiber1", machines)?.Id == "fiiber" && MachineGroupsXlsx.Find("Star12", machines)?.Id == "star12" && MachineGroupsXlsx.Find("star 12", machines)?.Id == "star12"
          && MachineGroupsXlsx.Find("LASER1", machines)?.Id == "laser1" && MachineGroupsXlsx.Find("DISC1", machines)?.Id == "disc" && MachineGroupsXlsx.Find("Gaas", machines) == null
          && MachineGroupsXlsx.Find("", machines) == null,
        "sobitamine: Fiber1 → fiiber (Monitori kood), Star12 / star 12 → star12 (id, nimi), DISC1 → disc (vana kood DISC: lõpunumbrita), Gaas → puudub");
    var plan = MachineGroupsXlsx.Match(read, machines);
    Check(plan.Items.Count == 4 && plan.Items.Select(i => i.Machine.Id).SequenceEqual(new[] { "star12", "disc", "fiiber", "laser1" })
          && plan.Unmatched.Select(r => r.Name).SequenceEqual(new[] { "Gaas", "Tundmatu" }) && plan.Invalid.Count == 2 && plan.Invalid[0].Row.Name == "Vigane"
          && plan.Invalid[0].Reason.Contains("võimsust") && plan.Invalid[1].Row.Name == "Kahtlane" && plan.Invalid[1].Reason.Contains("mitmeti"),
        "plaan: 4 sobitunud (star12, disc, fiiber, laser1), Gaas ja Tundmatu sobitamata (ei looda), Vigane ilma võimsuseta, Kahtlane mitmeti mõistetav");
    Check(plan.Items.Single(i => i.Machine.Id == "fiiber").PowerW == 6000 && plan.Items.Single(i => i.Machine.Id == "fiiber").Laser == "TruDisk 6000 (L68)",
        "F1: rida „TruDisk 6000 (L68)” annab 6000 W, mitte 68 000 W");
    var star = plan.Items.Single(i => i.Machine.Id == "star12");
    var laser = plan.Items.Single(i => i.Machine.Id == "laser1");
    Check(star.Changed && star.Description.Contains("LTT TC41 6000 W → TC30 8000 W") && star.Description.Contains("TruDisk 8000") && !laser.Changed && plan.ChangedCount == 3,
        "plaan: star12 TC41/6000 → TC30/8000 kirjeldusega, laser1 muutusteta, 3 muudatust (star12, disc, fiiber)");
    string described = plan.Describe();
    Check(described.Contains("Tundmatu (rida 7): masinat ei leitud – ei looda") && described.Contains("Vigane (rida 8)") && described.Contains("Kahtlane (rida 9)")
          && described.Contains("mitmeti mõistetav") && described.Contains("24kW Laser 1 (laser1): muutusteta"),
        "plaani kirjeldus loetleb sobitamata ja vigased read ning muutusteta masinad");
    Check(machines[3].LttGroup == "TC41" && machines[3].LttPowerW == 6000, "enne Apply-d masinaid ei muudeta");
    int changed = plan.Apply();
    Check(changed == 3 && machines[3].LttGroup == "TC30" && machines[3].LttPowerW == 8000 && machines[3].TruTopsMachineId == 10053 && machines[3].TruTopsLaser == "TruDisk 8000"
          && machines[3].TruTopsMachine == "TruLaser 3060 (L66) -1 (Sin 840D)" && machines[1].TruTopsLaser == "TruDisk 8000" && machines[2].LttPowerW == 6000 && machines[1].MonitorCode == "DISC"
          && machines[4].LttGroup == "TC10" && machines[5].LttPowerW == 3000 && machines.Count == 6,
        "Apply: star12 → TC30/8000 + TruTops, disc/fiiber TruTops; Monitori koodi ja vigaseid ridu ei muudeta, masinaid ei lisata");
    Check(MachineGroupsXlsx.Match(read, machines).ChangedCount == 0, "teine import samast failist: muutusteta");
    // Kaks rida samale masinale: teine on vigane.
    var twice = MachineGroupsXlsx.Match(new[] { read[1], read[1] with { RowNumber = 99, Group = "TC41" } }, machines);
    Check(twice.Items.Count == 1 && twice.Invalid.Count == 1 && twice.Invalid[0].Reason.Contains("juba rea 3"), "kaks rida samale masinale: teine rida jääb vigaseks");
    // Päis mujal kui 1. real ja teise nimega leht
    string xlsx2 = Path.Combine(dir, "Masinagruppid2.xlsx");
    using (var wb = new XLWorkbook())
    {
        var ws = wb.AddWorksheet("Masinad");
        ws.Cell(1, 1).Value = "Jüri tabel";
        string[] header = { "nimi", "NIMETUS1", "Nimetus2", "ID", "Grupi_id" };
        for (int c = 0; c < header.Length; c++) ws.Cell(3, c + 2).Value = header[c];
        ws.Cell(4, 2).Value = "Gaas"; ws.Cell(4, 3).Value = "TruLaser 5030 classic (L15)"; ws.Cell(4, 4).Value = "TruFlow 5000"; ws.Cell(4, 5).Value = "2000"; ws.Cell(4, 6).Value = "tc16";
        wb.SaveAs(xlsx2);
    }
    var read2 = MachineGroupsXlsx.Read(xlsx2);
    Check(read2.Count == 1 && read2[0].RowNumber == 4 && read2[0].MachineId == "2000" && read2[0].Group == "tc16", "xlsx: päis 3. realt 2. veerust, veerunimed tõstu- ja tühikutundetult");
    var gaasPlan = MachineGroupsXlsx.Match(read2, shipped.ToList());
    Check(gaasPlan.Items.Single().Machine.Id == "gaas" && gaasPlan.Items.Single().Group == "TC16" && !gaasPlan.Items.Single().Changed, "tarnitav gaas sobitub Masinagruppid.xlsx reaga „Gaas” muutusteta");
    string noHeader = Path.Combine(dir, "vale.xlsx");
    using (var wb = new XLWorkbook()) { wb.AddWorksheet("X").Cell(1, 1).Value = "Nimi"; wb.SaveAs(noHeader); }
    try { MachineGroupsXlsx.Read(noHeader); Check(false, "puuduv päis viskab"); }
    catch (InvalidDataException ex) { Check(ex.Message.Contains("Gruppi id"), "xlsx ilma päiseta: selge viga"); }

    // ── 6. Lisa / eemalda reeglid ─────────────────────────────────────────────
    Check(MachineCatalog.DeriveId("Star12") == "star12" && MachineCatalog.DeriveId("Star 12") == "star_12" && MachineCatalog.DeriveId("Fiber-1") == "fiber_1"
          && MachineCatalog.DeriveId("Gaas") == "gaas" && MachineCatalog.DeriveId("Õhk & vesi") == "ohk_vesi" && MachineCatalog.DeriveId("  Ülemine  ") == "ulemine"
          && MachineCatalog.DeriveId("") == "masin" && MachineCatalog.DeriveId("---") == "masin" && MachineCatalog.DeriveId(null) == "masin",
        "id nimest: väiketähed, eesti tähed ladina tähtedeks, muu → _, tühi → masin");
    Check(MachineCatalog.UniqueId("Gaas", new[] { "gaas" }) == "gaas_2" && MachineCatalog.UniqueId("Gaas", new[] { "GAAS", "gaas_2" }) == "gaas_3"
          && MachineCatalog.UniqueId("Uus", new[] { "gaas" }) == "uus", "kordumatu id: _2, _3 … tõstutundetult");
    var list = shipped.ToList();
    Check(MachineCatalog.ValidateNewName("", list) != null && MachineCatalog.ValidateNewName("   ", list) != null
          && MachineCatalog.ValidateNewName("star 12", list)!.Contains("Star 12") && MachineCatalog.ValidateNewName("GAAS", list) != null
          && MachineCatalog.ValidateNewName("Uus masin", list) == null, "uue nime kontroll: tühi ja olemasolev (tõstutundetult) keelatud");
    // F4: Monitori kood (antud või nimest) peab olema kordumatu – "Discl 1" ja "DISCL-1" annavad DISCL1 nagu masin disc.
    var discClash = MachineCatalog.ValidateNewName("Discl 1", list);
    Check(discClash != null && discClash.Contains("„DISCL1”") && discClash.Contains("8kW Disc") && discClash.Contains("id disc") && discClash.Contains("Monitori")
          && MachineCatalog.ValidateNewName("DISCL-1", list) != null && MachineCatalog.ValidateNewName("fiber 1", list)!.Contains("Fiiber 6kW")
          && MachineCatalog.NameError("Discl 1", list) == null,
        "F4: nimest tuletatud Monitori kood, mis on juba teisel masinal, keelatakse teatega (kood, masina nimi ja id): " + discClash);
    var codeClash = MachineCatalog.ValidateNewName("Uus", list, "gaas");
    Check(codeClash != null && codeClash.Contains("„gaas”") && codeClash.Contains("Gaas") && MachineCatalog.ValidateNewName("Discl 1", list, "DISC9") == null
          && MachineCatalog.MonitorCodeError("Uus", "", list) == null && MachineCatalog.MonitorCodeError("Star 12", "", list.Where(m => m.Id != "star12").ToList()) == null
          && MachineCatalog.MonitorCodeError("Star 12", " STAR12 ", list) != null,
        "F4: antud kood tõstutundetult kordumatu; oma kood lahendab nimest tuletatud kokkulangevuse; muudetav masin ise ei ole takistus");
    // F2: kalkulatsiooni loend ei jää tühjaks – ilma aktiivse nähtava masinata esimene aktiivne (või esimene) masin.
    var mixed = new List<MachineConfig> { new() { Id = "off", Name = "Off", Enabled = false }, new() { Id = "hidden", Name = "Hidden", Visible = false }, new() { Id = "on", Name = "On" } };
    var published = MachineCatalog.ActiveMachines(mixed);
    Check(published.Select(m => m.Id).SequenceEqual(new[] { "on" })
          && MachineCatalog.ActiveMachines(mixed.Take(2).ToList()).Select(m => m.Id).SequenceEqual(new[] { "hidden" })
          && MachineCatalog.ActiveMachines(mixed.Take(1).ToList()).Select(m => m.Id).SequenceEqual(new[] { "off" })
          && MachineCatalog.ActiveMachines(new List<MachineConfig>()).Count == 0,
        "F2: aktiivsed nähtavad masinad; muidu esimene aktiivne (nähtamatu), muidu esimene; tühi ainult ilma masinateta");
    Check(MachineCatalog.SelectedOrFirst(published, "on") == "on" && MachineCatalog.SelectedOrFirst(published, "off") == "on"
          && MachineCatalog.SelectedOrFirst(published, "") == "on" && MachineCatalog.SelectedOrFirst(new List<MachineConfig>(), "x") == "",
        "F2: valitud masin jääb, kui on loendis, muidu loendi esimene");
    var created = MachineCatalog.CreateFromTemplate(" Gaas 2 ", gaas, list);
    Check(created.Id == "gaas_2" && created.Name == "Gaas 2" && created.MonitorCode == "" && created.MonitorCodeOrDefault == "GAAS2" && created.HourlyRate == gaas.HourlyRate
          && created.LttGroup == "TC16" && created.LttPowerW == 5000 && created.PowerKw == 5 && created.Vendor == "TRUMPF" && created.Enabled && created.Visible
          && created.TruTopsMachine == "" && created.TruTopsLaser == "" && created.TruTopsMachineId == 0 && created.Notes.Contains("Gaas") && created.Notes.Contains("kontrollida")
          && created.Raw.ContainsKey("parameter_profile") && !created.Raw.ContainsKey("id") && !created.Raw.ContainsKey("monitor_code") && !created.Raw.ContainsKey("trutops_laser") && !created.Raw.ContainsKey("notes"),
        "uus masin mallist: id gaas_2, seaded ja tundmatud võtmed mallilt, kood/TruTops/märkus mitte");
    var bare = MachineCatalog.CreateFromTemplate("Tühi", null, list);
    Check(bare.Id == "tuhi" && bare.HourlyRate == 0 && bare.LttGroup == "" && bare.Raw.Count == 0 && bare.Notes.Contains("kontrollida"), "uus masin ilma mallita: mudeli vaikeväärtused");
    var one = new List<MachineConfig> { list[0] };
    Check(MachineCatalog.RemoveError(one, list[0])!.Contains("Viimast") && MachineCatalog.RemoveError(list, null) != null
          && MachineCatalog.RemoveError(list, new MachineConfig { Id = "x", Name = "X" }) != null && MachineCatalog.RemoveError(list, list[0]) == null,
        "eemaldamine: viimast masinat, valimata või võõrast masinat ei eemaldata");
    var remaining = list.Where(m => m.Id != "star12").ToList();
    Check(MachineCatalog.NextSelectedId(remaining, "star12", "star12") == remaining.First(m => m.Enabled && m.Visible).Id
          && MachineCatalog.NextSelectedId(remaining, "star12", "disc") == "disc" && MachineCatalog.NextSelectedId(remaining, "star12", "puudub") == remaining[0].Id
          && MachineCatalog.NextSelectedId(new List<MachineConfig>(), "star12", "star12") == "",
        "eemaldatud valitud masina asemel esimene aktiivne, muu valik jääb");
    var disabledFirst = new List<MachineConfig> { new() { Id = "off", Name = "Off", Enabled = false }, new() { Id = "on", Name = "On" } };
    Check(MachineCatalog.NextSelectedId(disabledFirst, "x", "x") == "on", "eemaldatud valitud masina asemel esimene aktiivne, mitte välja lülitatud");

    // ── 7. settings.json import/eksport tundmatute võtmetega ──────────────────
    string settingsJson = """
        {"theme":"light","margin_pct":27.5,"ui_font_size":14,"monitor_api_host":"192.168.1.1","custom":{"a":[1,2]},"visible_machine_ids":[],"show_pricing":true,"nimi":"Ülo"}
        """;
    File.WriteAllText(Path.Combine(cfg, "settings.json"), settingsJson);
    var settings = await repo.LoadSettingsAsync();
    Check(settings.Theme == "light" && settings.MarginPct == 27.5 && settings.UiFontSize == 14 && settings.ShowPricing && settings.Raw["custom"] is JsonElement,
        "settings.json laadimine: tuntud väljad + Raw JsonElement-kloonidena");
    settings.MarginPct = 30;
    string settingsOut = SettingsRepository.SerializeSettings(settings);
    using (var doc = JsonDocument.Parse(settingsOut))
    {
        var r = doc.RootElement;
        Check(r.GetProperty("margin_pct").GetDouble() == 30 && r.GetProperty("custom").GetProperty("a").GetArrayLength() == 2 && r.GetProperty("monitor_api_host").GetString() == "192.168.1.1"
              && r.GetProperty("visible_machine_ids").GetArrayLength() == 0 && r.GetProperty("nimi").GetString() == "Ülo" && r.GetProperty("show_pricing").ValueKind == JsonValueKind.True
              && r.GetProperty("ltt_kk_factor").GetDouble() == 5 && r.GetProperty("company_name").GetString() == ""
              && r.GetProperty("operator_hourly_rate").GetDouble() == 0 && r.GetProperty("activity_factor_scales_time").ValueKind == JsonValueKind.False
              && r.GetProperty("human_factor_in_monitor").ValueKind == JsonValueKind.False && r.GetProperty("human_factor_in_pdf").ValueKind == JsonValueKind.True
              && FinestSteelCalculator.Core.Services.PerformanceSettings.Keys.All(key => r.TryGetProperty(key, out _)),
            "settings eksport: muudetud väli, tundmatud võtmed (objekt, massiiv, tekst) ja vaikeväärtused kaasas");
    }
    Check(settingsOut.Contains("Ülo") && !settingsOut.Contains("\\u00") && settingsOut.Contains("\"margin_pct\": 30"), "settings eksport: eesti tähed tähtedena, arvud punktiga");
    Check(ConfigFileExchange.HasErrors(ConfigValidator.ValidateSettingsJson("[]")) && ConfigFileExchange.HasErrors(ConfigValidator.ValidateSettingsJson("{"))
          && ConfigFileExchange.HasErrors(ConfigValidator.ValidateSettingsJson("")) && !ConfigFileExchange.HasErrors(ConfigValidator.ValidateSettingsJson(settingsOut)),
        "settings import keeldub: massiiv, vigane JSON, tühi; korrektne läbib");
    var rangeWarn = ConfigValidator.ValidateSettingsJson("{\"margin_pct\": 9999}");
    Check(!ConfigFileExchange.HasErrors(rangeWarn) && rangeWarn.Count == 1 && rangeWarn[0].Severity == Severity.Warning, "settings import: vahemikust väljas väärtus on hoiatus");
    string settingsBackup = ConfigFileExchange.ReplaceFile(Path.Combine(cfg, "settings.json"), settingsOut);
    var imported = await repo.LoadSettingsAsync();
    Check(File.ReadAllText(settingsBackup) == settingsJson && imported.MarginPct == 30 && ((JsonElement)imported.Raw["custom"]).GetProperty("a").GetArrayLength() == 2,
        "settings import: varukoopia = vana fail, uus fail laetud tundmatute võtmetega");
    imported.OverheadPct = 17;
    await repo.SaveSettingsAsync(imported);
    // TruTops Calculate seaded: operaatori tunnihind ja aktiivsusfaktori aja-lüliti salvestuvad ja loetakse tagasi; puuduv = 0 / väljas.
    Check(imported.OperatorHourlyRate == 0 && !imported.ActivityFactorScalesTime, "settings: puuduv operator_hourly_rate = 0, activity_factor_scales_time = false");
    imported.OperatorHourlyRate = 25.5;
    imported.ActivityFactorScalesTime = true;
    await repo.SaveSettingsAsync(imported);
    var opBack = await repo.LoadSettingsAsync();
    Check(opBack.OperatorHourlyRate == 25.5 && opBack.ActivityFactorScalesTime && File.ReadAllText(Path.Combine(cfg, "settings.json")).Contains("\"activity_factor_scales_time\": true"),
        "settings: operator_hourly_rate 25,5 ja activity_factor_scales_time true failis ja tagasi");
    // Inimfaktori lülitid: puuduv = Monitor väljas, PDF sees; salvesta → loe uuesti.
    Check(!opBack.HumanFactorInMonitor && opBack.HumanFactorInPdf, "settings: puuduv human_factor_in_monitor = false, human_factor_in_pdf = true");
    opBack.HumanFactorInMonitor = true;
    opBack.HumanFactorInPdf = false;
    await repo.SaveSettingsAsync(opBack);
    var hfBack = await repo.LoadSettingsAsync();
    string hfSettingsFile = File.ReadAllText(Path.Combine(cfg, "settings.json"));
    Check(hfBack.HumanFactorInMonitor && !hfBack.HumanFactorInPdf && hfSettingsFile.Contains("\"human_factor_in_monitor\": true")
          && hfSettingsFile.Contains("\"human_factor_in_pdf\": false") && hfBack.OperatorHourlyRate == 25.5,
        "settings: human_factor_in_monitor true ja human_factor_in_pdf false failis ja tagasi");
    var opRange = ConfigValidator.ValidateSettingsJson("{\"operator_hourly_rate\": -1}");
    Check(!ConfigFileExchange.HasErrors(opRange) && opRange.Count == 1 && opRange[0].Severity == Severity.Warning && opRange[0].Message.Contains("operator_hourly_rate"),
        "settings import: negatiivne operator_hourly_rate on hoiatus");
    using (var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(cfg, "settings.json"))))
        Check(doc.RootElement.GetProperty("overhead_pct").GetDouble() == 17 && doc.RootElement.GetProperty("custom").GetProperty("a").GetArrayLength() == 2 && doc.RootElement.GetProperty("nimi").GetString() == "Ülo",
            "settings salvestus pärast importi: tundmatud võtmed failis alles");
    BoostKeysTests.Run(Check, cfg);
    await MachineBedTests.Run(Check);
    // 2.7.16 laine 2 (w2-settings): vahekaardi „Lõikeaeg ja inimfaktor” salvestusteed ilma WPF-ita.
    SettingsTabTests.Run(Check, cfg);
    // 2.7.17: Seaded → „Jõudlus” – PerformanceSettings, 11 võtit perf_*, ConfigValidator vahemikud (ilma WPF-ita).
    PerformanceSettingsTests.Run(Check, cfg);
    TwinLineMachineTests.Run(Check, cfg);
}
finally
{
    try { Directory.Delete(dir, recursive: true); } catch { }
}

Console.WriteLine($"Machines.Config: {passed} checks passed.");
return 0;
