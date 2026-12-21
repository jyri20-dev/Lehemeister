using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Infrastructure.Persistence;
using FinestSteelCalculator.Infrastructure.Services;

// Lõikeaja kalibreerimise testid: tarnitav tabel (ConfigData/cut_time_calibration.json), materjalide kaardistus,
// gaas, interpolatsioon, kalibreerimata tagavara ja kuldväärtused. Kuldväärtused muutuvad ainult teadliku
// ümberkalibreerimisega (tools/cut_time_calibration) — siis uuenda need siin.

// Testarvuti kasutajaprofiili server.json ei tohi teste serverirežiimi lülitada: olematu tee = kohalik režiim.
Environment.SetEnvironmentVariable("CALCULAATOR_SERVER_JSON", System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"calculaator-test-{Guid.NewGuid():N}", "server.json"));
int passed = 0;
// Ebaõnnestunud kontroll ei katkesta komplekti: kõik FAIL-read tulevad ühe jooksuga ja väljumiskood on 1.
var failed = new List<string>();
void Check(bool condition, string name) { if (!condition) { failed.Add(name); Console.WriteLine("FAIL: " + name); return; } Console.WriteLine("PASS: " + name); passed++; }
bool Near(double a, double b, double tol = 1e-4) => Math.Abs(a - b) <= tol;

var repo = new SettingsRepository(Path.Combine(AppContext.BaseDirectory, "ConfigData"));
var cal = await repo.LoadCutTimeCalibrationAsync() ?? throw new Exception("FAIL: cut_time_calibration.json puudub");
// Testid ei sõltu arendaja kohalikust PAR-vahemälust (testiprojekt kopeerib ConfigData\*.json väljundisse, sh gitignore'itud
// bysoft_par.json): PAR-i vajavad testid kasutavad sünteetilist tabelit (BySoftParTests).
Console.WriteLine(cal.Par != null ? $"NB: kohalik bysoft_par.json leitud ({cal.Par.Rows.Count} rida) – testides eemaldatud" : "kohalikku bysoft_par.json-i pole");
cal.Par = null;
var rules = (await repo.LoadTechnologyRulesAsync()).Where(t => t.Enabled).ToList();
var machines = (await repo.LoadMachinesAsync()).ToDictionary(m => m.Id);
// Jüri 28.10: tarnitud masinatel on aja kordaja (laser1 1,17, fiiber 1,38, star12 1,82); lõikeaja mudeli testid kontrollivad aega ilma kordajata.
foreach (var m in machines.Values) m.TimeMultiplier = 1.0;
var star12 = machines["star12"];
var disc = machines["disc"];
var settings = new AppSettings();
MaterialConfig Mat(string group, string mark, double t) =>
    new() { Key = $"{group}__{mark}__{t}", Group = group, Mark = mark, ThicknessMm = t, Density = 7.85 };
CalcResult Calc(string group, string mark, double t, double perimeter, int pierces, string gas = "",
    MachineConfig? machine = null, int qty = 1, CutTimeCalibration? calibration = null, bool noCalibration = false, AppSettings? s = null)
    => PricingService.Calculate(0, 0, 0, perimeter, t, pierces, qty, Mat(group, mark, t), machine ?? star12, s ?? settings, rules,
        noCalibration ? null : calibration ?? cal, gas);
// Profiil 2.7.15 (spetsifikatsioon ptk 1.6): fiiber ["ltt","rules"], teised 2.7.15 „auto”.
var profile2715 = SourceOrderTests.Profile2715();

// ── Tabel ja päritolu ─────────────────────────────────────────────────────────
Check(cal.Source.Contains("BySoft") && cal.ProgramsUsed > 1000 && cal.DateFrom.Length == 10 && cal.DateTo.Length == 10,
    $"päritolu: {cal.ProgramsUsed} BySofti programmi, {cal.DateFrom}…{cal.DateTo}");
// 2.7.16: tabelis on STAR12 41 kihti (muutmata) + FIBER1 28 kihti (machine_id = fiiber).
var star12Entries = cal.Entries.Where(e => e.MachineId == "star12").ToList();
Check(star12Entries.Count == 41 && star12Entries.All(e => e.CutSpeedMmMin > 0 && e.PierceTimeSec >= 0 && e.PartTimeSec >= 0 && e.N >= 30)
      && cal.Entries.All(e => e.MachineId is "star12" or "fiiber") && cal.Entries.Count(e => e.MachineId == "fiiber") == 28,
    $"{cal.Entries.Count} kihti: star12 41 (positiivsed koefitsiendid, n >= 30) + fiiber 28");
Check(cal.Entries.GroupBy(e => (e.MachineId, e.Family, e.Gas, e.ThicknessMm)).All(g => g.Count() == 1), "kiht (masin × perekond × gaas × paksus) on unikaalne");
Check(cal.Entries.All(e => e.HoldoutMdapePct is > 0), "igal kihil on kontrollvalimi viga (päritolu)");

// ── Materjalide kaardistus (kalkulaatori grupp + mark → perekond) ───────────────
(string Group, string Mark, string Family)[] mapping =
{
    ("must_teras", "S355 J2+N", "must_teras"),
    ("must_teras", "HARDOX450", "must_teras"),
    ("must_teras", "DC01", "must_teras"),
    ("must_teras", "AW5754", "alumiinium"),          // vales grupis alumiinium
    ("must_teras", "253MA", "roostevaba"),           // EN 1.4835
    ("roostevaba", "EN1.4301 2B", "roostevaba"),
    ("roostevaba", "EN 1.4162 1D", "roostevaba"),
    ("roostevaba", "EN1,4410", "roostevaba"),
    ("roostevaba", "AiSi321 KLIENDI MAT", "roostevaba"),
    ("roostevaba", "vedruteras EN1.4310", "roostevaba"),
    ("roostevaba", "Aisi5140 kliendi mat", ""),      // AISI 5140 ei ole roostevaba
    ("roostevaba", "13CrMo4-5 (KLIENDI MAT)", ""),
    ("roostevaba", "Kumm (kliendi materjal)", ""),
    ("roostevaba", "MereAlumiinium kliendimaterjal", "alumiinium"),
    ("alumiinium", "AW6082 T6", "alumiinium"),
    ("alumiinium", "(9,5) AW5754 rihvel", "alumiinium"),
    ("eri", "DX51D+Z275", "tsingitud"),
    ("eri", "DC01+ZE", "tsingitud"),
    ("eri", "Messing CW508L", "messing"),
    ("eri", "vask (CW008A)", "vask"),
    ("eri", "Vedruteras C75S+ QT 300x1000mm", ""),
};
foreach (var (g, m, f) in mapping)
    Check(CutTimeModel.ResolveFamily(cal, Mat(g, m, 5)) == f, $"kaardistus: {g} / {m} → {(f.Length == 0 ? "kalibreerimata" : f)}");

var materials = await repo.LoadMaterialsAsync();
Console.WriteLine("materials.json → perekond: " + string.Join(", ", materials
    .GroupBy(m => CutTimeModel.ResolveFamily(cal, m)).OrderByDescending(g => g.Count())
    .Select(g => $"{(g.Key.Length == 0 ? "kalibreerimata" : g.Key)} {g.Count()}")));
Check(materials.Where(m => m.Mark.Contains("1.4301")).All(m => CutTimeModel.ResolveFamily(cal, m) == "roostevaba"),
    "materials.json: kõik EN1.4301 → roostevaba");
Check(materials.Where(m => m.Group == "must_teras" && m.Mark.StartsWith("S355")).All(m => CutTimeModel.ResolveFamily(cal, m) == "must_teras"),
    "materials.json: kõik S355 → must_teras");

// ── Gaas ──────────────────────────────────────────────────────────────────────
Check(CutTimeModel.ResolveGas(cal, "star12", Mat("must_teras", "S355 J2", 4), 4, "") == "N2", "automaatne gaas: must teras 4 mm → N2");
// Automaatne gaas järgib viimase 12 kuu praktikat: must teras 8–15 mm lõigatakse alates 2025. a teisest poolest valdavalt N2-ga.
Check(CutTimeModel.ResolveGas(cal, "star12", Mat("must_teras", "S355 J2", 12), 12, "") == "N2", "automaatne gaas: must teras 12 mm → N2 (viimase 12 kuu praktika)");
Check(CutTimeModel.ResolveGas(cal, "star12", Mat("must_teras", "S355 J2", 20), 20, "") == "O2", "automaatne gaas: must teras 20 mm → O2");
Check(CutTimeModel.ResolveGas(cal, "star12", Mat("roostevaba", "EN1.4301 2B", 10), 10, "") == "N2", "automaatne gaas: roostevaba 10 mm → N2");
Check(CutTimeModel.ResolveGas(cal, "star12", Mat("must_teras", "S355 J2", 12), 12, " o2 ") == "O2", "valitud gaas normaliseeritakse");
// Automaatne gaas on masina oma: kalibreerimata masin ei päri STAR12 gaasi (reegel valitakse gaasist sõltumata).
foreach (var mid in new[] { "laser1", "disc" })
    Check(CutTimeModel.ResolveGas(cal, mid, Mat("must_teras", "S355 J2", 10), 10, "") == "", $"automaatne gaas kalibreerimata masinal {mid} → tühi");
// 2.7.16: fiiberil on oma kihid (must teras N2 1–6 mm): seal annab automaatne gaas N2, väljaspool (10 mm) jääb tühjaks;
// profiiliga 2.7.15 (fiiber ilma kalibreeringuta) on fiiberi kihid peidetud → tühi nagu 2.7.15-s.
Check(CutTimeModel.ResolveGas(cal, "fiiber", Mat("must_teras", "S355 J2", 3), 3, "") == "N2"
      && CutTimeModel.ResolveGas(cal, "fiiber", Mat("must_teras", "S355 J2", 10), 10, "") == ""
      && CutTimeModel.ResolveGas(CutTimeModel.ForMachine(cal, profile2715, "fiiber"), "fiiber", Mat("must_teras", "S355 J2", 3), 3, "") == "",
    "automaatne gaas fiiberil: 3 mm → N2 (FIBER1 kiht), 10 mm → tühi; profiil 2.7.15 → tühi");
// Mitme kalibreeritud masinaga tabelis loeb ainult selle masina praktika (mitte esimese masina kiht).
var twoMachines = CutTimeModel.Parse("""
{ "entries": [
    { "machine_id": "star12", "family": "must_teras", "gas": "N2", "thickness_mm": 10, "cut_speed_mm_min": 5000, "n": 100, "n_recent": 90 },
    { "machine_id": "star12", "family": "must_teras", "gas": "O2", "thickness_mm": 10, "cut_speed_mm_min": 2000, "n": 100, "n_recent": 10 },
    { "machine_id": "m2",     "family": "must_teras", "gas": "N2", "thickness_mm": 10, "cut_speed_mm_min": 4000, "n": 50,  "n_recent": 5 },
    { "machine_id": "m2",     "family": "must_teras", "gas": "O2", "thickness_mm": 10, "cut_speed_mm_min": 1500, "n": 50,  "n_recent": 40 } ],
  "material_rules": [ { "family": "must_teras", "groups": ["must_teras"] } ] }
""");
Check(CutTimeModel.ResolveGas(twoMachines, "star12", Mat("must_teras", "S355", 10), 10, "") == "N2"
      && CutTimeModel.ResolveGas(twoMachines, "m2", Mat("must_teras", "S355", 10), 10, "") == "O2"
      && CutTimeModel.Lookup(twoMachines, "m2", Mat("must_teras", "S355", 10), 10, "").Match is { MachineId: "m2", Gas: "O2", CutSpeedMmMin: 1500 },
    "automaatne gaas mitme masinaga: iga masin oma n_recent järgi (star12 → N2, m2 → O2)");

// ── Kuldtestid (kalibreeritud) ────────────────────────────────────────────────
var g1 = Calc("must_teras", "S355 J2+N", 10, 1200, 3, "O2");
Check(g1.CutTimeCalibrated && g1.CutGas == "O2" && Near(g1.CutTimeMin, 0.70615),
    $"kuld: must teras 10 mm O2, 1200 mm, 3 läbistust = {g1.CutTimeMin:0.0000} min");
var g1n = Calc("must_teras", "S355 J2+N", 10, 1200, 3);
Check(g1n.CutTimeCalibrated && g1n.CutGas == "O2" && Near(g1n.CutTimeMin, 0.70615),
    $"kuld: must teras 10 mm materjali soovitus (→ O2), 1200 mm, 3 läbistust = {g1n.CutTimeMin:0.0000} min");
var explicitN2 = Calc("must_teras", "S355 J2+N", 10, 1200, 3, "N2");
Check(explicitN2.CutTimeCalibrated && explicitN2.CutGas == "N2" && Near(explicitN2.CutTimeMin, 0.2532),
    "kuld: eraldi valitud N2 säilitab algse kalibreeringu 0.2532 min");
var g2 = Calc("roostevaba", "EN1.4301 2B", 5, 800, 4);
Check(g2.CutTimeCalibrated && g2.CutGas == "N2" && Near(g2.CutTimeMin, 0.0852), $"kuld: roostevaba 5 mm N2, 800 mm, 4 läbistust = {g2.CutTimeMin:0.0000} min");
var g3 = Calc("must_teras", "S355 J2+N", 7, 1000, 2, "N2");
var g3m = CutTimeModel.Lookup(cal, "star12", Mat("must_teras", "S355 J2+N", 7), 7, "N2").Match!;
Check(g3.CutTimeCalibrated && g3m.Interpolated && g3m.FromThicknessMm == 6 && g3m.ToThicknessMm == 8
      && Near(g3m.CutSpeedMmMin, 10606.0, 0.5) && Near(g3.CutTimeMin, 0.1176),
    $"kuld: must teras 7 mm N2 interpoleeritud 6–8 mm (v={g3m.CutSpeedMmMin:0} mm/min) = {g3.CutTimeMin:0.0000} min");
var g4 = Calc("alumiinium", "AW5754 H111", 6, 2500, 6);
Check(g4.CutTimeCalibrated && Near(g4.CutTimeMin, 0.2514), $"kuld: alumiinium 6 mm N2, 2500 mm, 6 läbistust = {g4.CutTimeMin:0.0000} min");
var g5 = Calc("must_teras", "S355 J2+N", 8, 5000, 10, "O2");
Check(g5.CutTimeCalibrated && Near(g5.CutTimeMin, 2.3544), $"kuld: must teras 8 mm O2, 5000 mm, 10 läbistust = {g5.CutTimeMin:0.0000} min");
var exact = CutTimeModel.Lookup(cal, "star12", Mat("must_teras", "S355", 8), 8, "O2").Match!;
Check(!exact.Interpolated && exact.CutSpeedMmMin == cal.Entries.Single(e => e.Family == "must_teras" && e.Gas == "O2" && e.ThicknessMm == 8).CutSpeedMmMin,
    "täpne paksus annab kihi enda väärtused (ei interpoleeri)");
Check(Near(g1.CutTimeCutOnly + g1.CutTimePierceMin + g1.CutTimeRapidMin, g1.CutTimeMin, 3e-4) && g1.KerfMm == 0 && g1.LeadInMm == 0,
    "kalibreeritud aeg = lõige + läbistused + detaili lisaaeg (kerf ja sisenemine koefitsientides)");
Check(g1.CutTimeSource.StartsWith("kalibreeritud") && g1.CutTimeSource.Contains("n="), "kalibreeritud allikas on kirjeldatud (kiht, n, viga)");
var g1m = CutTimeModel.Lookup(cal, "star12", Mat("must_teras", "S355 J2+N", 10), 10, "O2").Match!;
Check(Near(g1m.PartMinutes(1200, 3), g1.CutTimeMin), "CutTimeCalibrationMatch.PartMinutes = PricingService lõikeaeg (sama valem)");

// ── Seadistus ei ole lõikeaja sees ────────────────────────────────────────────
var q10 = Calc("must_teras", "S355 J2+N", 10, 1200, 3, "O2", qty: 10);
Check(q10.CutTimeMin == g1.CutTimeMin && Near(g1.SetupTimeMin, star12.SetupTimeMin) && Near(q10.SetupTimeMin, star12.SetupTimeMin / 10),
    "lõikeaeg ei sõltu kogusest; seadistus jagatakse koguse peale eraldi");
Check(Near(q10.CutCostEur, (q10.CutTimeMin + q10.SetupTimeMin) / 60 * star12.HourlyRate, 1e-3),
    "masina kulu = (lõikeaeg + seadistuse osa) × tunnihind");

// ── Kalibreerimata tagavara ja märgistus ──────────────────────────────────────
var f1 = Calc("must_teras", "S355 J2+N", 10, 1200, 3, "O2", machine: disc);
Check(!f1.CutTimeCalibrated && f1.CutTimeSource.StartsWith("kalibreerimata") && f1.CutTimeSource.Contains("masinal disc") && f1.CutTimeMin > 0,
    $"kalibreerimata masin (disc) → reeglid, märgitud: {f1.CutTimeSource}");
var f2 = Calc("eri", "Messing CW508L", 4, 1200, 3);
Check(!f2.CutTimeCalibrated && f2.CutTimeSource.StartsWith("kalibreerimata") && f2.CutTimeMin > 0, $"kalibreerimata perekond (messing) → märgitud: {f2.CutTimeSource}");
var f3 = Calc("must_teras", "DC01", 0.4, 1200, 3);
Check(!f3.CutTimeCalibrated && !f3.CutTimeNearestLayer && f3.CutTimeSource.Contains("väljaspool kalibreeritud paksusi"),
    $"paksus kaugemal kui {CutTimeModel.EdgeClampMm} mm vahemikust → reeglid, märgitud: {f3.CutTimeSource}");
var f4 = Calc("must_teras", "S355 J2+N", 3, 1200, 3, "O2");
Check(!f4.CutTimeCalibrated && f4.CutGas == "O2" && f4.CutTimeSource.Contains("5–25"), $"valitud gaasil (O2 3 mm) kalibreering puudub → märgitud: {f4.CutTimeSource}");
var f5 = Calc("roostevaba", "Kumm (kliendi materjal)", 5, 1200, 3);
Check(!f5.CutTimeCalibrated && f5.CutTimeSource.Contains("pole kalibreeritud perekonnas"), "mitte-metall roostevaba grupis → kalibreerimata");
var f6 = Calc("must_teras", "S355 J2+N", 10, 1200, 3, "O2", noCalibration: true);
Check(!f6.CutTimeCalibrated && f6.CutTimeSource.Contains("kalibreerimistabel puudub"), "tabel puudub → kõik kalibreerimata");
Check(await new SettingsRepository(Path.Combine(AppContext.BaseDirectory, "puuduv")).LoadCutTimeCalibrationAsync() == null,
    "puuduv cut_time_calibration.json → null (mitte viga)");

// ── Tehnoloogiareegel arvestab gaasi (PRICE-3) ───────────────────────────────
Check(Calc("must_teras", "S355", 5, 1000, 2, "N2", disc).TechnologyRuleId == "ms-n2-medium", "reegel: 5 mm N2 → ms-n2-medium");
Check(Calc("must_teras", "S355", 5, 1000, 2, "O2", disc).TechnologyRuleId == "ms-o2-medium", "reegel: 5 mm O2 → ms-o2-medium");
// Automaatne gaas kalibreerimata masinal = gaasist sõltumatu reeglivalik nagu 2bcc55d (ms-o2-medium, prioriteet 55).
Check(Calc("must_teras", "S355", 5, 1000, 2, "", disc).TechnologyRuleId == "ms-o2-medium", "reegel: automaatne gaas kalibreerimata masinal → ms-o2-medium (nagu enne)");

// ── Kalibreerimata masin + automaatne gaas = käitumine enne gaasivalikut (2bcc55d) ─
// Kuldväärtus 0,9233 min = 2bcc55d PricingService (ilma seadistuseta), ms-o2-medium: 1200 mm, 3 läbistust.
// laser1 ja disc võtmeta seadetega (nagu 2.7.15); fiiber profiiliga 2.7.15 (tarnitud 2.7.16 tabelis on FIBER1 kihid, spetsifikatsioon
// ptk 1.4.1 „Võtmeta käitumise täpsustus”) – sama reegel ja aeg nagu kalibreerimistabelita.
foreach (var (mid, s) in new[] { ("laser1", settings), ("disc", settings), ("fiiber", profile2715) })
{
    var m = machines[mid];
    foreach (var t in new[] { 5.0, 6, 8, 10, 12 })
    {
        var r = Calc("must_teras", "S355 J2+N", t, 1200, 3, "", m, s: s);
        Check(r.TechnologyRuleId == "ms-o2-medium" && r.CutGas == "O2" && Near(r.CutTimeMin, 0.9233),
            $"{mid}{(s == settings ? "" : " (profiil 2.7.15)")} must teras {t} mm automaatne → ms-o2-medium, {r.CutTimeMin:0.0000} min (2bcc55d: 0,9233)");
    }
    bool same = true;
    foreach (var (g, mk) in new[] { ("must_teras", "S355 J2+N"), ("roostevaba", "EN1.4301 2B"), ("alumiinium", "AW5754 H111") })
    foreach (var t in new[] { 1.0, 2, 3, 4, 5, 6, 8, 10, 12, 15, 16, 20, 25 })
    {
        var withCal = Calc(g, mk, t, 1200, 3, "", m, s: s);
        var noCal = Calc(g, mk, t, 1200, 3, "", m, noCalibration: true, s: s);
        same &= !withCal.CutTimeCalibrated && withCal.CutTimeMin == noCal.CutTimeMin && withCal.TechnologyRuleId == noCal.TechnologyRuleId
                && withCal.CutGas == noCal.CutGas;
    }
    Check(same, $"{mid}{(s == settings ? "" : " (profiil 2.7.15)")}: automaatne gaas annab kõigil perekondadel ja paksustel sama reegli ja aja kui kalibreerimistabelita");
}
// fiiber tarnitud tabeliga võtmeta: FIBER1 kihtides (must teras N2 1–6 mm) kalibreeritud aeg ja allikatekst „kalibreeritud”.
// L7 (Jüri, 07.10.2026): kihte kasutab operaatori valitud N2; tühi gaas = materjali soovitus O2, mille kihte FIBER1-l pole (kalibreerimata).
{
    var fib = machines["fiiber"];
    bool calibratedInLayers = true, suggestionIsO2 = true;
    foreach (var t in new[] { 1.0, 1.5, 2, 3, 4, 5, 6 })
    {
        var r = Calc("must_teras", "S355 J2+N", t, 1200, 3, "N2", fib);
        calibratedInLayers &= r.CutTimeCalibrated && r.CutGas == "N2" && r.CutTimeSourceKind == CutTimeSourceKinds.Calibration
            && r.CutTimeSource.StartsWith($"kalibreeritud: fiiber must_teras N2") && r.TechnologyRuleId == "";
        var auto = Calc("must_teras", "S355 J2+N", t, 1200, 3, "", fib);
        suggestionIsO2 &= auto.CutGas == "O2" && !auto.CutTimeCalibrated && auto.CutTimeSource.StartsWith("kalibreerimata");
    }
    var r10 = Calc("must_teras", "S355 J2+N", 10, 1200, 3, "N2", fib);
    Check(calibratedInLayers && !r10.CutTimeCalibrated && r10.CutGas == "N2",
        "fiiber võtmeta + tarnitud tabel: valitud N2 must teras 1–6 mm kalibreeritud (FIBER1 kiht), 10 mm reeglid");
    Check(suggestionIsO2, "fiiber võtmeta + tarnitud tabel: tühi gaas must terasel 1–6 mm = soovitus O2, FIBER1 N2 kihte ei kasutata (kalibreerimata)");
}

// ── Valitud gaas ainult perekonnale, mida selle gaasiga lõigatakse ────────────
foreach (var (g, mk) in new[] { ("roostevaba", "EN1.4301 2B"), ("alumiinium", "AW5754 H111") })
{
    // L7 (Jüri, 07.10.2026): operaatori valitud gaas kehtib alati. 2.7.15 asendas O2 roostevabal ja alumiiniumil automaatse N2-ga
    // (star12 kihtides O2-d pole); nüüd jääb O2, aega kalibreeringust ei võeta (kalibreerimata, märgitud) ja N2 kihti vaikides ei kasutata.
    // Tühi gaas = materjali soovitus N2 → kalibreeritud nagu enne.
    var o2 = Calc(g, mk, 5, 1200, 3, "O2");
    var auto = Calc(g, mk, 5, 1200, 3);
    var n2 = Calc(g, mk, 5, 1200, 3, "N2");
    Check(o2.CutGas == "O2" && !o2.CutTimeCalibrated && o2.CutTimeSource.StartsWith("kalibreerimata") && o2.CutTimeSource.Contains($"{g} O2")
          && !o2.CutTimeSource.Contains("ei kehti") && o2.CutTimeMin > 0,
        $"{g} 5 mm valitud O2 → jääb O2, kalibreerimata ({o2.CutTimeMin:0.000} min): {o2.CutTimeSource}");
    Check(auto.CutGas == "N2" && auto.CutTimeCalibrated && auto.CutTimeMin == n2.CutTimeMin && n2.CutTimeCalibrated && o2.CutTimeMin != auto.CutTimeMin,
        $"{g} 5 mm tühi gaas = soovitus N2, kalibreeritud {auto.CutTimeMin:0.000} min (= valitud N2); valitud O2 annab teise aja ({o2.CutTimeMin:0.000} min)");
}
// Kalibreerimata masin (disc): valitud O2 roostevabal → O2 ja reegel O2-le (ss-n2-medium on N2 reegel ega kehti); tühi gaas = soovitus N2 → ss-n2-medium.
var ssDiscO2 = Calc("roostevaba", "EN1.4301 2B", 5, 1200, 3, "O2", disc);
var ssDiscO2NoCal = Calc("roostevaba", "EN1.4301 2B", 5, 1200, 3, "O2", disc, noCalibration: true);
var ssDiscAuto = Calc("roostevaba", "EN1.4301 2B", 5, 1200, 3, "", disc);
Check(ssDiscO2.CutGas == "O2" && ssDiscO2.TechnologyRuleId != "ss-n2-medium" && ssDiscO2.CutTimeMin == ssDiscO2NoCal.CutTimeMin
      && ssDiscAuto.CutGas == "N2" && ssDiscAuto.TechnologyRuleId == "ss-n2-medium",
    $"disc roostevaba 5 mm valitud O2 → O2 ja reegel „{ssDiscO2.TechnologyRuleId}” (N2 reegel ss-n2-medium ei kehti); tühi gaas → soovitus N2 → ss-n2-medium");
Check(Calc("must_teras", "S355 J2+N", 10, 1200, 3, "O2").CutGas == "O2" && Calc("must_teras", "S355 J2+N", 10, 1200, 3, "N2").CutGas == "N2",
    "must teras: valitud N2 ja O2 kehtivad (mõlemaga lõigatakse)");

// ── Kalibreeritud vahemiku serv: lähim kiht kuni 1 mm (kalibreerimata) ─────────
// Valitud N2 (L7: tühi gaas = soovitus O2, millel 1 mm juures lähimat kihti ei ole – vt allpool).
var e10 = Calc("must_teras", "DC01", 1.0, 1200, 3, "N2");
var e15 = Calc("must_teras", "DC01", 1.5, 1200, 3, "N2");
Check(!e10.CutTimeCalibrated && e10.CutTimeNearestLayer && e10.CutGas == "N2" && e10.CutTimeMin == e15.CutTimeMin
      && e10.CutTimeSource.StartsWith("kalibreerimata") && e10.CutTimeSource.Contains("väljaspool kalibreeritud paksusi")
      && e10.CutTimeSource.Contains("lähim kiht star12 must_teras N2 1.5 mm"),
    $"must teras 1 mm → lähim kiht 1,5 mm N2 ({e10.CutTimeMin:0.000} min, kalibreerimata): {e10.CutTimeSource}");
var e10Auto = Calc("must_teras", "DC01", 1.0, 1200, 3);
Check(!e10Auto.CutTimeCalibrated && e10Auto.CutGas == "O2" && e10Auto.CutTimeSource.StartsWith("kalibreerimata") && e10Auto.CutTimeSource.Contains("väljaspool kalibreeritud paksusi"),
    $"must teras 1 mm tühi gaas = soovitus O2 → O2 kihte 1 mm juures pole, kalibreerimata ({e10Auto.CutTimeMin:0.000} min): {e10Auto.CutTimeSource}");
var e255 = Calc("must_teras", "S355 J2+N", 25.5, 1200, 3);
var e25 = Calc("must_teras", "S355 J2+N", 25, 1200, 3);
Check(e255.CutTimeNearestLayer && !e255.CutTimeCalibrated && e255.CutGas == "O2" && e255.CutTimeMin == e25.CutTimeMin,
    $"must teras 25,5 mm → lähim kiht 25 mm O2, aeg ei hüppa ({e255.CutTimeMin:0.000} = {e25.CutTimeMin:0.000} min)");
var e4 = Calc("must_teras", "S355 J2+N", 4, 1200, 3, "O2");
Check(e4.CutTimeNearestLayer && e4.CutGas == "O2" && e4.CutTimeMin == Calc("must_teras", "S355 J2+N", 5, 1200, 3, "O2").CutTimeMin,
    "must teras O2 4 mm → lähim kiht O2 5 mm");
var e31 = Calc("roostevaba", "EN1.4301 2B", 31.5, 1200, 3);
Check(!e31.CutTimeNearestLayer && !e31.CutTimeCalibrated && (e31.CutTimeSource.Contains("baastabel") || e31.CutTimeSource.Contains("tehnoloogiareegel")),
    $"roostevaba 31,5 mm (1,5 mm üle) → reeglid: {e31.CutTimeSource}");
var e16 = Calc("must_teras", "S355 J2+N", 16, 1200, 3);
Check(e16.CutTimeCalibrated && e16.CutGas == "O2", "must teras 16 mm automaatne → O2 kalibreeritud (vahemikku kattev kiht enne N2 serva 15 mm)");
Check(Calc("must_teras", "S355 J2+N", 14, 1200, 3, "N2").CutTimeCalibrated && Calc("must_teras", "S355 J2+N", 15.8, 1200, 3, "N2").CutTimeNearestLayer,
    "valitud N2: 14 mm kalibreeritud, 15,8 mm lähim kiht 15 mm");

// ── Madala täpsusega kiht märgitakse vihjes ──────────────────────────────────
var lowConf = Calc("roostevaba", "EN1.4301 2B", 2, 200, 1);
Check(lowConf.CutTimeCalibrated && lowConf.CutTimeSource.Contains("madal täpsus"), $"roostevaba N2 2 mm (kontrollviga 41 %) → madal täpsus: {lowConf.CutTimeSource}");
Check(!g2.CutTimeSource.Contains("madal täpsus"), "roostevaba N2 5 mm (kontrollviga 7 %) ei ole madala täpsusega");

// ── Auditi räsi: kasutatud gaas ja tabeli versioon ────────────────────────────
Check(cal.Fingerprint.Length == 12 && CutTimeModel.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "ConfigData", "cut_time_calibration.json")) + " ").Fingerprint != cal.Fingerprint,
    $"tabeli sõrmejälg {cal.Fingerprint} muutub koos sisuga");
string H(string? gasUsed, string? fp) => PricingService.MakeInputHash(100, 50, 10, 1, "k", 1200, 3, star12, settings, "", gasUsed, fp);
Check(H("N2", cal.Fingerprint) != H("O2", cal.Fingerprint) && H("N2", cal.Fingerprint) != H("N2", "000000000000") && H("N2", "a") == H("N2", "a"),
    "sisendräsi sõltub kasutatud gaasist ja kalibreerimistabeli versioonist");

// ── Projektifail salvestab gaasi ──────────────────────────────────────────────
var pf = System.Text.Json.JsonSerializer.Deserialize<FinestSteelCalculator.App.Wpf.Models.ProjectFile>(
    System.Text.Json.JsonSerializer.Serialize(new FinestSteelCalculator.App.Wpf.Models.ProjectFile { MachineId = "star12", CutGas = "O2" }))!;
var pfOld = System.Text.Json.JsonSerializer.Deserialize<FinestSteelCalculator.App.Wpf.Models.ProjectFile>("""{ "MachineId": "star12", "Rows": [] }""")!;
Check(pf.CutGas == "O2" && CutTimeModel.NormalizeGas(pfOld.CutGas) == "", "projektifail: gaas salvestub; vanas failis puudub → automaatne");

// ── Tabeli lugemine on vastupidav ─────────────────────────────────────────────
var bad = CutTimeModel.Parse("""
{ "entries": [ { "machine_id": "star12", "family": "must_teras", "gas": "N2", "thickness_mm": 3, "cut_speed_mm_min": 0 },
               { "machine_id": "star12", "family": "must_teras", "gas": "N2", "thickness_mm": 4, "cut_speed_mm_min": 20000, "pierce_time_s": 0.5, "part_time_s": 0.2, "n": 40 } ],
  "material_rules": [ { "family": "must_teras", "groups": ["must_teras"] } ] }
""");
Check(bad.Entries.Count == 1 && bad.Entries[0].ThicknessMm == 4, "vigane kiht (kiirus 0) jäetakse vahele");
Check(CutTimeModel.Lookup(bad, "star12", Mat("must_teras", "S355", 4), 4, "").Match is { CutSpeedMmMin: 20000 }, "minimaalne tabel töötab");
bad.MaterialRules.Insert(0, new CutTimeMaterialRule { Family = "vask", MarkRegex = "([" });
Check(CutTimeModel.ResolveFamily(bad, Mat("must_teras", "S355", 4)) == "must_teras", "vigane regulaaravaldis jäetakse vahele (ei viska erindit)");

// Süntaktiliselt vigane cut_time_calibration.json ei peata konfiguratsiooni valideerimist (valikuline tabel);
// laadimine viskab JsonException, mille MainWindow püüab: tabel puudub, kõik ajad kalibreerimata.
var brokenDir = Path.Combine(Path.GetTempPath(), "cuttime-broken-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(brokenDir);
try
{
    foreach (var f in new[] { "machines.json", "materials.json", "technologies.json" })
        File.Copy(Path.Combine(AppContext.BaseDirectory, "ConfigData", f), Path.Combine(brokenDir, f));
    File.WriteAllText(Path.Combine(brokenDir, "cut_time_calibration.json"), """{ "entries": [ { "machine_id": "star12", """);
    var brokenRepo = new SettingsRepository(brokenDir);
    Exception? validateError = null, loadError = null;
    try { await brokenRepo.ValidateKnownConfigFilesAsync(); } catch (Exception ex) { validateError = ex; }
    try { await brokenRepo.LoadCutTimeCalibrationAsync(); } catch (Exception ex) { loadError = ex; }
    Check(validateError == null && loadError is System.Text.Json.JsonException && (await brokenRepo.LoadMachinesAsync()).Count > 0,
        "vigane cut_time_calibration.json: valideerimine ei viska, laadimine viskab JsonException, masinad laetakse");
}
finally { Directory.Delete(brokenDir, true); }

// ── 2.7.16: allikate järjekord, BySofti PAR, FIBER1, seadete võtmed ─────────────
await SourceOrderTests.Run(Check, repo, cal, rules, machines);
await BySoftParTests.Run(Check, repo, cal, rules, machines);
await ParRuleVariantTests.Run(Check, rules, machines);
await SettingsKeysTests.Run(Check);
await CutTimeProfileTests.Run(Check, repo, rules, machines);
PriceExtrasTests.Run(Check, rules, machines, cal);
await TimeAdjustmentTests.Run(Check, rules, machines, cal);

Console.WriteLine($"Lõikeaja kalibreerimine: {passed} kontrolli läbitud, {failed.Count} ebaõnnestunud.");
return failed.Count == 0 ? 0 : 1;
