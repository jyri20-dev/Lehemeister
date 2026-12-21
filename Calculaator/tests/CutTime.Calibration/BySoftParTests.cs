using System.IO.Compression;
using System.Text;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Persistence;
using FinestSteelCalculator.Infrastructure.Services;

/// <summary>
/// 2.7.16 BySofti allikad: FIBER1 kalibreering (b), PAR-mudel sünteetilisel tabelil (c), PAR-vahemälu puudub/vigane (d),
/// väljalülitatud kiht (e), madal täpsus (f), PAR-importija sünteetilistel failidel (g). Kõik PAR-andmed on testis välja mõeldud.
/// </summary>
internal static class BySoftParTests
{
    // Välispiir 300 × 200 (4 nurka) + ava Ø10; ava Ø1.
    private static ContourInfo Outer() => new() { LengthMm = 1000, BBoxWMm = 300, BBoxHMm = 200, IsOuter = true, CornerCount = 4, AreaMm2 = 60000 };
    private static ContourInfo Hole(double d) => new() { LengthMm = Math.PI * d, BBoxWMm = d, BBoxHMm = d, AreaMm2 = Math.PI * d * d / 4 };

    private static BySoftParRow Row(string m, string fam, string gas, double t, int set, double v, double tp, string file = "")
        => new() { MachineId = m, Family = fam, Gas = gas, ThicknessMm = t, Set = set, SpeedMmMin = v, PierceS = tp,
                   File = file.Length > 0 ? file : $"SYN_{fam}_{t}_{gas}.PAR" };

    /// <summary>Ülesande vektor (c): must teras N2 4 ja 6 mm, S0 20 000 / 12 000 mm/min, torge 0,1 / 0,2 s, S3 10 000 / 6 000 (torge sama);
    /// reegel N2 5 mm: 0–2,5 → S1, 2,5–12 → S3. S1 kiirust pole. Lisaks read, mida teised testid kasutavad.</summary>
    public static BySoftParTable SyntheticTableFor(IEnumerable<string> machineIds)
    {
        var t = new BySoftParTable { Generated = "test" };
        foreach (var m in machineIds)
        {
            t.Rows.AddRange(new[]
            {
                Row(m, "must_teras", "N2", 4, 0, 20000, 0.1), Row(m, "must_teras", "N2", 4, 3, 10000, 0.1),
                Row(m, "must_teras", "N2", 6, 0, 12000, 0.2), Row(m, "must_teras", "N2", 6, 3, 6000, 0.2),
                Row(m, "alumiinium", "N2", 25, 0, 800, 1.0), Row(m, "alumiinium", "N2", 25, 3, 500, 1.0),
                Row(m, "roostevaba", "N2", 1.5, 0, 30000, 0), Row(m, "roostevaba", "N2", 2, 0, 27000, 0), Row(m, "roostevaba", "N2", 2, 3, 15000, 0),
                Row(m, "alumiinium", "N2", 6, 0, 14000, 0.15), Row(m, "alumiinium", "N2", 6, 3, 7000, 0.15),
            });
            t.Rules.AddRange(new[]
            {
                new BySoftRuleRow { MachineId = m, Gas = "N2", ThicknessMm = 5, FromMm = 0, ToMm = 2.5, OpMode = 2, Set = 1, RuleSet = "ByFiber_N2" },
                new BySoftRuleRow { MachineId = m, Gas = "N2", ThicknessMm = 5, FromMm = 2.5, ToMm = 12, OpMode = 4, Set = 3, RuleSet = "ByFiber_N2" },
            });
        }
        t.Fingerprint = t.ComputeFingerprint();
        return t;
    }

    public static async Task Run(Action<bool, string> check, SettingsRepository repo, CutTimeCalibration cal, IReadOnlyList<TechnologyRule> rules,
        IReadOnlyDictionary<string, MachineConfig> machines)
    {
        bool Near(double a, double b, double tol = 1e-6) => Math.Abs(a - b) <= tol;
        string configDir = Path.Combine(AppContext.BaseDirectory, "ConfigData");
        string shippedJson = File.ReadAllText(Path.Combine(configDir, "cut_time_calibration.json"));
        var shipped = await repo.LoadSettingsAsync();
        MaterialConfig Mat(string group, string mark, double t) => new() { Key = $"{group}__{mark}__{t}", Group = group, Mark = mark, ThicknessMm = t, Density = 7.85 };

        // ── (b) FIBER1 kalibreering ───────────────────────────────────────────
        var fib = cal.Entries.Where(e => e.MachineId == "fiiber").ToList();
        check(fib.Count == 28 && fib.GroupBy(e => (e.Family, e.Gas, e.ThicknessMm)).All(g => g.Count() == 1)
              && fib.All(e => e.HoldoutMdapePct is > 0 && e.N >= 30 && e.CutSpeedMmMin > 0 && !e.Disabled),
            "(b) FIBER1: 28 kihti, machine_id fiiber, kihid unikaalsed, igal kontrollviga ja n >= 30");
        check(cal.SheetTimeS.TryGetValue("fiiber", out var sheet) && sheet == 52 && !cal.SheetTimeS.ContainsKey("star12")
              && cal.ProvenanceByMachine.TryGetValue("fiiber", out var fp) && fp.ProgramsUsed > 1000 && fp.HoldoutPooled["after_mdape"] is > 4 and < 6,
            "(b) sheet_time_s.fiiber = 52; provenance_by_machine.fiiber (kontroll MdAPE ≈ 5,1 %)");
        // Kuldväärtus: fiiber roostevaba N2 2 mm, perimeeter 1000 mm, 3 läbistust = 1000/17912 + 3·0,381/60 + 0,093/60 min
        // (tarnitud kiht v = 17 912 mm/min, t_läbistus 0,381 s, t_detail 0,093 s; lehe konstant 52 s ei ole detaili ajas).
        var rv2 = fib.Single(e => e.Family == "roostevaba" && e.Gas == "N2" && e.ThicknessMm == 2);
        const double goldFib = 1000.0 / 17912 + 3 * 0.381 / 60 + 0.093 / 60; // = 0,076428 min
        var fibRes = PricingService.Calculate(0, 0, 0, 1000, 2, 3, 1, Mat("roostevaba", "EN1.4301 2B", 2), machines["fiiber"], shipped, rules, cal, "");
        check(rv2.CutSpeedMmMin == 17912 && rv2.PierceTimeSec == 0.381 && rv2.PartTimeSec == 0.093 && fibRes.CutTimeCalibrated
              && fibRes.CutGas == "N2" && Math.Abs(fibRes.CutTimeMin - goldFib) <= 1e-4 && fibRes.CutTimeSourceKind == CutTimeSourceKinds.Calibration,
            $"(b) kuld: fiiber roostevaba N2 2 mm, 1000 mm, 3 läbistust = {fibRes.CutTimeMin:0.0000} min (1000/17912 + 3·0,381/60 + 0,093/60 = {goldFib:0.00000})");
        check(CutTimeModel.ResolveGas(cal, "fiiber", Mat("roostevaba", "EN1.4301 2B", 2), 2, "") == "N2", "(b) automaatne gaas fiiberil roostevaba 2 mm → N2");
        check(cal.ParModel.TryGetValue("fiiber", out var pf) && pf.IsValid && pf.KV is > 0.8 and < 0.9 && pf.CContour == 0
              && cal.ParModel.TryGetValue("star12", out var ps) && ps.KV == 1 && ps.ACorner == 4.28 && ps.AStart == 4.28 && ps.CPierce == 0.18
              && ps.CContour == 0.30 && ps.CPart == 0.57,
            $"par_model: star12 [S §4.2 M2] 1 / 4,28 / 4,28 / 0,18 / 0,30 / 0,57; fiiber ümbersobitus 52 s-ga (k_v {pf?.KV}, a {pf?.ACorner}/{pf?.AStart}, c_p {pf?.CPierce}, c_d {pf?.CPart})");
        check(cal.ParAccuracy.Count > 40 && cal.ParAccuracy.All(a => a.N >= 10 && a.HoldoutMdapePct > 0)
              && cal.ParAccuracy.Any(a => a.MachineId == "star12" && a.Family == "alumiinium" && a.Gas == "N2" && a.ThicknessMm == 6 && a.HoldoutMdapePct == 55.6),
            $"par_accuracy: {cal.ParAccuracy.Count} kihti (n >= 10), sh star12 alumiinium N2 6 mm 55,6 %");

        // ── (c) PAR-mudel sünteetilisel tabelil ─────────────────────────────────
        var par = SyntheticTableFor(new[] { "star12", "fiiber" });
        var p12 = new BySoftParParams { KV = 1.0, ACorner = 4.28, AStart = 4.28, CPierce = 0.18, CContour = 0.30, CPart = 0.57 };
        var part = new List<ContourInfo> { Outer(), Hole(10) };
        var r5 = BySoftParModel.PartTime(par, p12, "star12", "must_teras", "N2", 5, part)!;
        // t = 5 mm (4 ja 6 mm vahel, w = 0,5): 1/v lineaarselt → S0 v = 1/((1/20000 + 1/12000)/2) = 15 000 mm/min, torge 0,15 s;
        // S3 v = 1/((1/10000 + 1/6000)/2) = 7 500 mm/min, torge 0,15 s. Ava Ø10: reegel 5 mm, 2,5 ≤ 10 < 12 → S3.
        // välispiir: 1000/(15000/60) = 4,0 + 0,15 + 0,18 + 4·0,25/4,28 + 0,25/4,28 + 0,30 = 4,9220561 s
        // ava:       31,4159/(7500/60) = 0,2513274 + 0,15 + 0,18 + 0 + 0,125/4,28 + 0,30  = 0,9105330 s
        // detail: + 0,57 → kokku 6,4025891 s = 0,1067098 min
        double expected5 = 1000 / 250.0 + 0.15 + 0.18 + 4 * 0.25 / 4.28 + 0.25 / 4.28 + 0.30
                         + Math.PI * 10 / 125.0 + 0.15 + 0.18 + 0.125 / 4.28 + 0.30 + 0.57;
        check(Near(r5.TimeS, expected5, 1e-9) && Near(expected5, 6.4025891, 1e-6) && r5.SetCounts[0] == 1 && r5.SetCounts[3] == 1
              && r5.Interpolated && !r5.Extrapolated && r5.FallbackToS0 == 0 && Near(r5.S0SpeedMmMin, 15000, 1e-6) && r5.SetSummary == "S0 × 1, S3 × 1",
            $"(c) PAR t = 5 mm: S0 + S3, 1/v ja torke interpolatsioon → {r5.TimeS:0.0000000} s (käsitsi 6,4025891 s)");
        var rS1 = BySoftParModel.PartTime(par, p12, "star12", "must_teras", "N2", 5, new List<ContourInfo> { Outer(), Hole(1) })!;
        check(rS1.SetCounts[0] == 2 && rS1.SetCounts[1] == 0 && rS1.FallbackToS0 == 1
              && BySoftParModel.RuleSet(par, "star12", "N2", 5, Hole(1)) == 1 && BySoftParModel.RuleSet(par, "star12", "N2", 5, Hole(13)) == -1,
            "(c) ava Ø1 → reegel S1, S1 kiirus puudub → S0 (FallbackToS0); Ø13 → reeglit pole → S0");
        var r69 = BySoftParModel.PartTime(par, p12, "star12", "must_teras", "N2", 6.9, part)!;
        double expected69 = 1000 / 200.0 + 0.2 + 0.18 + 4 * 0.2 / 4.28 + 0.2 / 4.28 + 0.30 + Math.PI * 10 / 100.0 + 0.2 + 0.18 + 0.1 / 4.28 + 0.30 + 0.57;
        check(r69.Extrapolated && r69.FromThicknessMm == 6 && Near(r69.TimeS, expected69, 1e-9) && r69.SetCounts[3] == 1,
            $"(c) t = 6,9 mm → lähim PAR-paksus 6 mm (ekstrapoleeritud), {r69.TimeS:0.000} s");
        check(BySoftParModel.PartTime(par, p12, "star12", "must_teras", "N2", 7.5, part, out var why75) == null && why75.Contains("väljaspool PAR-paksusi")
              && BySoftParModel.PartTime(par, p12, "star12", "must_teras", "O2", 5, part) == null
              && BySoftParModel.PartTime(null, p12, "star12", "must_teras", "N2", 5, part) == null
              && BySoftParModel.PartTime(par, new BySoftParParams { ACorner = 0 }, "star12", "must_teras", "N2", 5, part) == null,
            "(c) t = 7,5 mm (1,5 mm väljas), teine gaas, vahemälu või parameetrid puuduvad → allikas ei kehti");

        // PricingService: PAR-järjekord, allikatekst, olekud; 7,5 mm → reeglid.
        var calPar = CutTimeModel.Parse(shippedJson);
        calPar.Par = par;
        var parFirst = new AppSettings { CutTimeSourceByMachine = new() { ["star12"] = new() { "bysoft_par", "rules" } } };
        CalcResult PS(double t, AppSettings s, IReadOnlyList<ContourInfo>? contours, string gas = "N2", CutTimeCalibration? c = null, string fam = "must_teras", string mark = "S355 J2+N")
            => PricingService.Calculate(300, 200, 60000, 1000 + Math.PI * 10, t, 2, 1, Mat(fam, mark, t), machines["star12"], s, rules, c ?? calPar, gas, null, contours);
        var pr5 = PS(5, parFirst, part);
        check(pr5.CutTimeBySoftPar && pr5.CutTimeCalibrated && !pr5.CutTimeNearestLayer && pr5.CutTimeSourceKind == CutTimeSourceKinds.BySoftPar
              && pr5.CutTimeMin == Math.Round(expected5 / 60, 4) && pr5.CutGas == "N2" && pr5.TechnologyRuleId == "" && !pr5.Extrapolated && !pr5.LowAccuracy
              && pr5.CutTimeSource.StartsWith("BySoft PAR: SYN_must_teras_4_N2.PAR, SYN_must_teras_6_N2.PAR, komplektid S0 × 1, S3 × 1; interpoleeritud 4–6 mm")
              && Near(pr5.CutTimeCutOnly + pr5.CutTimePierceMin + pr5.CutTimeRapidMin, pr5.CutTimeMin, 3e-4),
            $"(c) PricingService PAR-aeg {pr5.CutTimeMin:0.0000} min, olek kalibreeritud, allikas „{pr5.CutTimeSource}”");
        var pr69 = PS(6.9, parFirst, part);
        check(pr69.CutTimeBySoftPar && pr69.Extrapolated && pr69.CutTimeSource.Contains("ekstrapoleeritud (lähim PAR-paksus 6 mm)"),
            "(c) PricingService 6,9 mm → PAR, Extrapolated ja märge allikas");
        var pr75 = PS(7.5, parFirst, part);
        check(!pr75.CutTimeBySoftPar && pr75.CutTimeSourceKind == CutTimeSourceKinds.Rules && !pr75.CutTimeCalibrated && pr75.TechnologyRuleId.Length > 0
              && pr75.CutTimeSource.Contains("BySoft PAR: PAR: must_teras N2 7.5 mm väljaspool PAR-paksusi"),
            $"(c) PricingService 7,5 mm → PAR ei kehti → tehnoloogiareeglid: {pr75.CutTimeSource}");
        var prEst = PS(5, parFirst, null);
        check(prEst.CutTimeBySoftPar && prEst.CutTimeSource.Contains("(kontuurideta hinnang: ristkülik + augud)"),
            "(c) kontuurideta rida → ContourGeometry.Estimate nagu LTT-haru, märgitud");
        // Tarnitud järjekord: kalibreeritud kiht võidab PAR-i; kalibreerimata paksusel (star12 alumiinium N2 25 mm) PAR.
        var sh5 = PS(5, shipped, part);
        var sh25 = PS(25, shipped, part, fam: "alumiinium", mark: "AW5754 H111");
        check(sh5.CutTimeSourceKind == CutTimeSourceKinds.Calibration && !sh5.CutTimeBySoftPar
              && sh25.CutTimeSourceKind == CutTimeSourceKinds.BySoftPar && sh25.CutTimeSource.Contains("; kalibreerimata: alumiinium N2 25 mm väljaspool kalibreeritud paksusi"),
            $"(c) tarnitud järjekord star12: kiht olemas → kalibreering; alumiinium N2 25 mm (kalibreerimata) → BySofti PAR: {sh25.CutTimeSource}");

        // PAR-indeks: paralleelsed otsingud koos InvalidateIndex-iga ei viska (iga otsing kasutab oma hetktõmmist).
        var sharedPar = SyntheticTableFor(new[] { "star12", "fiiber" });
        int indexErrors = 0;
        Parallel.For(0, 4000, i =>
        {
            try
            {
                if (i % 5 == 0) sharedPar.InvalidateIndex();
                if (sharedPar.Thicknesses("star12", "must_teras", "N2").Count != 2 || sharedPar.RuleThicknesses("fiiber", "N2").Count != 1)
                    Interlocked.Increment(ref indexErrors);
            }
            catch (Exception) { Interlocked.Increment(ref indexErrors); }
        });
        check(indexErrors == 0, "PAR-indeks: 4000 paralleelset otsingut koos InvalidateIndex-iga ilma veata ja õigete tulemustega");

        // ── (d) PAR-vahemälu puudub / vigane / tee seadetest ──────────────────────
        string dir = Path.Combine(Path.GetTempPath(), "cuttime-par-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.Copy(Path.Combine(configDir, "cut_time_calibration.json"), Path.Combine(dir, "cut_time_calibration.json"));
            File.Copy(Path.Combine(configDir, "settings.json"), Path.Combine(dir, "settings.json"));
            var tmpRepo = new SettingsRepository(dir);
            var c1 = (await tmpRepo.LoadCutTimeCalibrationAsync())!;
            CalcResult A25(CutTimeCalibration c) => PS(25, shipped, part, c: c, fam: "alumiinium", mark: "AW5754 H111");
            var d1 = A25(c1);
            check(c1.Par == null && tmpRepo.LastBySoftParError == "" && d1.CutTimeSourceKind == CutTimeSourceKinds.Rules
                  && d1.CutTimeSource.Contains("BySoft PAR: PAR-vahemälu puudub"),
                "(d) bysoft_par.json puudub → Par = null ilma veata, järjekorras järgmine (reeglid)");
            File.WriteAllText(Path.Combine(dir, "bysoft_par.json"), "{ \"rows\": [ { \"machine_id\": ");
            var c2 = (await tmpRepo.LoadCutTimeCalibrationAsync())!;
            check(c2.Par == null && tmpRepo.LastBySoftParError.Contains("bysoft_par.json on vigane") && A25(c2).CutTimeSourceKind == CutTimeSourceKinds.Rules
                  && c2.Entries.Count == cal.Entries.Count,
                $"(d) vigane bysoft_par.json → LastBySoftParError ({tmpRepo.LastBySoftParError[..Math.Min(40, tmpRepo.LastBySoftParError.Length)]}…), reeglid, kalibreering laetakse ikka");
            File.WriteAllText(Path.Combine(dir, "bysoft_par.json"), "[1, 2]");
            check(await tmpRepo.LoadBySoftParAsync() == null && tmpRepo.LastBySoftParError.Length > 0, "(d) vale kujuga bysoft_par.json → null + viga");
            File.Delete(Path.Combine(dir, "bysoft_par.json"));
            await tmpRepo.SaveBySoftParAsync(SyntheticTableFor(new[] { "star12" }));
            var c3 = (await tmpRepo.LoadCutTimeCalibrationAsync())!;
            check(c3.Par != null && c3.Par.Fingerprint == SyntheticTableFor(new[] { "star12" }).ComputeFingerprint() && c3.Par.Rows.Count == 11
                  && A25(c3).CutTimeSourceKind == CutTimeSourceKinds.BySoftPar,
                "(d) SaveBySoftParAsync → LoadCutTimeCalibrationAsync paneb Par külge (sõrmejälg sama), star12 alumiinium 25 mm → PAR");
            await tmpRepo.SaveBySoftParAsync(SyntheticTableFor(new[] { "star12", "fiiber" }));
            check(Directory.GetFiles(dir, "bysoft_par.json.backup_*").Length == 1 && !File.Exists(Path.Combine(dir, "bysoft_par.json.tmp")),
                "(d) PAR-vahemälu salvestus: atomaarne, vana fail varukoopiaks");
            var s = await tmpRepo.LoadSettingsAsync();
            s.BySoftParCachePath = Path.Combine("alt", "par_cache.json");
            await tmpRepo.SaveSettingsAsync(s);
            check(await tmpRepo.LoadBySoftParAsync() == null && tmpRepo.LastBySoftParError == ""
                  && await tmpRepo.BySoftParPathAsync() == Path.Combine(dir, "alt", "par_cache.json"),
                "(d) bysoft_par_cache_path (suhteline) → seal faili pole → null; vaiketee faili ei loeta");
            await tmpRepo.SaveBySoftParAsync(SyntheticTableFor(new[] { "fiiber" }));
            check(File.Exists(Path.Combine(dir, "alt", "par_cache.json")) && (await tmpRepo.LoadBySoftParAsync())!.Rows.All(r => r.MachineId == "fiiber"),
                "(d) bysoft_par_cache_path: salvestus ja lugemine seadete teelt");
            // SaveBySoftParAsync ei muuda kutsuja tabelit (see võib olla arvutuses kasutusel): järjekord ja indeks samad, sõrmejälg uus.
            var live = SyntheticTableFor(new[] { "star12" });
            live.Rows.Reverse();
            var liveOrder = live.Rows.ToList();
            var liveHits = live.Thicknesses("star12", "must_teras", "N2");
            await tmpRepo.SaveBySoftParAsync(live);
            var savedBack = (await tmpRepo.LoadBySoftParAsync())!;
            check(live.Rows.SequenceEqual(liveOrder) && live.Fingerprint == live.ComputeFingerprint() && savedBack.Fingerprint == live.Fingerprint
                  && savedBack.Rows.Zip(savedBack.Rows.Skip(1)).All(p => BySoftParRow.Compare(p.First, p.Second) <= 0)
                  && ReferenceEquals(live.Thicknesses("star12", "must_teras", "N2"), liveHits),
                "(d) SaveBySoftParAsync: kutsuja tabelit ei sorteerita ega indeksit ei tühistata; fail kanoonilises järjekorras");
        }
        finally { Directory.Delete(dir, true); }

        // ── (e) väljalülitatud kiht ───────────────────────────────────────────
        var calOff = CutTimeModel.Parse(shippedJson);
        calOff.Entries.Single(e => e.MachineId == "fiiber" && e.Family == "roostevaba" && e.Gas == "N2" && e.ThicknessMm == 2).Disabled = true;
        CalcResult F(double t, CutTimeCalibration c) => PricingService.Calculate(300, 200, 60000, 1000 + Math.PI * 10, t, 2, 1,
            Mat("roostevaba", "EN1.4301 2B", t), machines["fiiber"], shipped, rules, c, "N2", null, part);
        var e2 = F(2, calOff);
        var e18 = F(1.8, calOff);
        var e3 = F(3, calOff);
        check(!e2.CutTimeCalibrated && e2.CutTimeSourceKind == CutTimeSourceKinds.Rules && e2.CutTimeSource.Contains("; kalibreeringu kiht fiiber roostevaba N2 2 mm välja lülitatud")
              && !e18.CutTimeCalibrated && e18.CutTimeSource.Contains("välja lülitatud") && e3.CutTimeSourceKind == CutTimeSourceKinds.Calibration,
            $"(e) disabled kiht (fiiber roostevaba N2 2 mm), PAR-i pole → reeglid + „välja lülitatud”; 1,8 mm (interpolatsioon) samuti; 3 mm kalibreeritud: {e2.CutTimeSource}");
        calOff.Par = par;
        var e2p = F(2, calOff);
        check(e2p.CutTimeBySoftPar && e2p.CutTimeCalibrated && e2p.CutTimeSource.StartsWith("BySoft PAR:") && e2p.CutTimeSource.Contains("; kalibreeringu kiht fiiber roostevaba N2 2 mm välja lülitatud"),
            $"(e) disabled kiht → järgmine allikas BySofti PAR: {e2p.CutTimeSource}");
        var parsedOff = CutTimeModel.Parse("""
{ "entries": [ { "machine_id": "star12", "family": "must_teras", "gas": "N2", "thickness_mm": 4, "cut_speed_mm_min": 20000, "disabled": true },
               { "machine_id": "star12", "family": "must_teras", "gas": "N2", "thickness_mm": 5, "cut_speed_mm_min": 18000 } ],
  "material_rules": [ { "family": "must_teras", "groups": ["must_teras"] } ] }
""");
        var lk = CutTimeModel.Lookup(parsedOff, "star12", Mat("must_teras", "S355", 4), 4, "N2");
        var lk45 = CutTimeModel.Lookup(parsedOff, "star12", Mat("must_teras", "S355", 4.5), 4.5, "N2");
        check(parsedOff.Entries[0].Disabled && !parsedOff.Entries[1].Disabled && lk.Match == null && lk.DisabledLayer == "star12 must_teras N2 4 mm"
              && lk45.Match == null && lk.Gas == "N2" && CutTimeModel.Lookup(parsedOff, "star12", Mat("must_teras", "S355", 5), 5, "N2").Match != null
              && CutTimeModel.Lookup(parsedOff, "star12", Mat("must_teras", "S355", 3.5), 3.5, "N2").Match == null,
            "(e) JSON \"disabled\": true → Lookup jätab kihi vahele (ka interpolatsioon ja lähim kiht), naaberkiht kehtib");

        // ── (f) madal täpsus ──────────────────────────────────────────────────
        var calLow = CutTimeModel.Parse("""
{ "entries": [ { "machine_id": "star12", "family": "must_teras", "gas": "N2", "thickness_mm": 4, "cut_speed_mm_min": 20000, "pierce_time_s": 0.5,
                 "part_time_s": 0.2, "n": 40, "date_from": "2024-01-01", "date_to": "2025-01-01", "holdout_mdape_pct": 30 } ],
  "material_rules": [ { "family": "must_teras", "groups": ["must_teras"] } ] }
""");
        CalcResult L(AppSettings s) => PricingService.Calculate(0, 0, 0, 1200, 4, 3, 1, Mat("must_teras", "S355", 4), machines["star12"], s, rules, calLow, "N2");
        var low = L(new AppSettings());
        var low40 = L(new AppSettings { LowAccuracyMdapePct = 40 });
        check(low.LowAccuracy && low.LowAccuracyMdapePct == 30 && low.CutTimeSource.Contains("kontrollvalimi mediaanviga 30 % – madal täpsus")
              && !low40.LowAccuracy && low40.LowAccuracyMdapePct == 30 && !low40.CutTimeSource.Contains("madal täpsus") && low40.CutTimeMin == low.CutTimeMin,
            $"(f) kalibreeringukiht 30 % > 25 → LowAccuracy, allikas 2.7.15 kujul; lävi 40 → ei: {low.CutTimeSource}");
        var parLow = PricingService.Calculate(300, 200, 60000, 1000, 6, 2, 1, Mat("alumiinium", "AW5754 H111", 6), machines["star12"], parFirst, rules, calPar, "N2", null, part);
        check(parLow.CutTimeBySoftPar && parLow.LowAccuracy && parLow.LowAccuracyMdapePct == 55.6 && parLow.CutTimeSource.Contains("; madal täpsus (MdAPE 55,6 %)"),
            $"(f) PAR-kiht par_accuracy 55,6 % (star12 alumiinium N2 6 mm) → LowAccuracy: {parLow.CutTimeSource}");
        check(!pr5.LowAccuracy && pr5.LowAccuracyMdapePct == 11.6,
            "(f) PAR-kiht star12 must teras N2 4–6 mm: par_accuracy 6,9 / 11,6 % (suurem) ≤ 25 → madalat täpsust pole");

        // ── (g) PAR-importija sünteetilistel failidel ─────────────────────────────
        RunImporter(check);
    }

    private static string ParXml(double s0, double s1, double s3, double pierce1, double pierce2 = 0)
    {
        var sb = new StringBuilder("<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<ParameterValues>\n");
        sb.Append("  <Parameter Name=\"Thickness\" Idx=\"0\" Val=\"5\" />\n  <Parameter Name=\"GasText\" Idx=\"0\" Val=\"N2\" />\n");
        double[] speeds = { s0, s1, 12000, s3, 9000, 1000, 9000, 20000 };
        for (int i = 0; i < 8; i++)
        {
            sb.Append($"  <Parameter Name=\"Speed\" Idx=\"{i}\" Val=\"{speeds[i].ToString(System.Globalization.CultureInfo.InvariantCulture)}\" Show=\"1\" />\n");
            sb.Append($"  <Parameter Name=\"Pierce1Time\" Idx=\"{i}\" Val=\"{pierce1.ToString(System.Globalization.CultureInfo.InvariantCulture).Replace('.', ',')}\" />\n");
            sb.Append($"  <Parameter Name=\"Pierce2Time\" Idx=\"{i}\" Val=\"{pierce2.ToString(System.Globalization.CultureInfo.InvariantCulture)}\" />\n");
            sb.Append($"  <Parameter Name=\"Pierce3Time\" Idx=\"{i}\" Val=\"0\" />\n");
        }
        return sb.Append("</ParameterValues>\n").ToString();
    }

    private static void RunImporter(Action<bool, string> check)
    {
        string root = Path.Combine(Path.GetTempPath(), "bysoft-import-" + Guid.NewGuid().ToString("N"));
        string parDir = Path.Combine(root, "par"), ruleDir = Path.Combine(root, "rules");
        Directory.CreateDirectory(parDir);
        Directory.CreateDirectory(ruleDir);
        try
        {
            const string P = "ByStarFiber6225_L605_12000_";
            File.WriteAllText(Path.Combine(parDir, P + "DD11_5_N2.PAR"), ParXml(18900, 5360, 9450, 0.1, 0.05));
            File.WriteAllText(Path.Combine(parDir, P + "DD11_5_N2_Quality.PAR"), ParXml(10000, 1000, 5000, 0.9));
            File.WriteAllText(Path.Combine(parDir, P + "AW5754_2_N2_Quality.PAR"), ParXml(40000, 0, 20000, 0));
            File.WriteAllText(Path.Combine(parDir, P + "AW5754_2_N2_Speed.PAR"), ParXml(50000, 0, 25000, 0));
            File.WriteAllText(Path.Combine(parDir, P + "1.4301_2_N2_Plastic Foil.PAR"), ParXml(30000, 0, 15000, 0));
            File.WriteAllText(Path.Combine(parDir, P + "1.4301_2.5_N2_EnduranceTest.PAR"), ParXml(30000, 0, 15000, 0));
            File.WriteAllText(Path.Combine(parDir, P + "Sensor_20_N2.PAR"), ParXml(30000, 0, 15000, 0));
            File.WriteAllText(Path.Combine(parDir, "ByStarFiber3015_L300_6000_DC01_1_200_N2.PAR"), ParXml(22000, 0, 11000, 0));
            File.WriteAllText(Path.Combine(parDir, "loe_mind.txt"), "ei ole PAR");
            string box = """
<?xml version="1.0" encoding="utf-8"?>
<CuttingRuleSet box:version="1.0" Name="ByFiber_N2" xmlns:box="http://www.bystronic.com/bysoft7/scheme">
  <Thicknesses>
    <CuttingRuleThickness Thickness="2" EngravingOperationModeL="OpMode3">
      <ContourCuttingRules>
        <ContourCuttingRule ToDiameter="0" OperationModeL="OpMode1" />
        <ContourCuttingRule ToDiameter="0.5" OperationModeL="OpMode4" />
        <ContourCuttingRule FromDiameter="0.5" ToDiameter="24" OperationModeL="OpMode4" />
        <ContourCuttingRule FromDiameter="24" OperationModeL="OpMode1" />
      </ContourCuttingRules>
    </CuttingRuleThickness>
    <CuttingRuleThickness Thickness="5">
      <ContourCuttingRules>
        <ContourCuttingRule ToDiameter="2.5" OperationModeL="OpMode2" />
        <ContourCuttingRule FromDiameter="2.5" ToDiameter="12" OperationModeL="OpMode4" />
        <ContourCuttingRule FromDiameter="12" OperationModeL="OpMode1" />
      </ContourCuttingRules>
    </CuttingRuleThickness>
  </Thicknesses>
</CuttingRuleSet>
""";
            using (var fs = File.Create(Path.Combine(ruleDir, "ByFiber_N2.box")))
            using (var gz = new GZipStream(fs, CompressionLevel.Optimal))
                gz.Write(Encoding.UTF8.GetBytes(box));
            File.WriteAllText(Path.Combine(ruleDir, "Byjet_S235JR_Abrasive.box"), "ei loeta");

            var (table, report) = BySoftParImporter.Import("star12", parDir, ruleDir);
            var dd = table.Rows.Where(r => r.Family == "must_teras" && r.ThicknessMm == 5 && r.Gas == "N2").ToDictionary(r => r.Set);
            var al = table.Rows.Where(r => r.Family == "alumiinium" && r.ThicknessMm == 2).ToList();
            check(report.ParFilesFound == 8 && report.FilesUsed == 2 && report.Prefix == "ByStarFiber6225_L605_12000"
                  && dd.Count == 8 && dd[0].SpeedMmMin == 18900 && dd[1].SpeedMmMin == 5360 && dd[3].SpeedMmMin == 9450
                  && Math.Abs(dd[0].PierceS - 0.15) < 1e-9 && dd[0].File == P + "DD11_5_N2.PAR" && dd[0].MaterialCode == "DD11" && dd[0].Variant == ""
                  && al.Count == 8 && al.All(r => r.Variant == "Quality" && r.File.EndsWith("_Quality.PAR")) && al.Single(r => r.Set == 0).SpeedMmMin == 40000
                  && al.Single(r => r.Set == 1).SpeedMmMin == 0 && table.Rows.All(r => r.MachineId == "star12"),
                $"(g) importija: {report.Summary()}");
            check(report.Skipped.Any(s => s.File.EndsWith("DD11_5_N2_Quality.PAR") && s.Reason.Contains("eelistatud"))
                  && report.Skipped.Any(s => s.File.EndsWith("AW5754_2_N2_Speed.PAR") && s.Reason.Contains("eelistatud"))
                  && report.Skipped.Any(s => s.File.EndsWith("Plastic Foil.PAR") && s.Reason.Contains("jäetakse vahele"))
                  && report.Skipped.Any(s => s.File.EndsWith("EnduranceTest.PAR") && s.Reason.Contains("tundmatu variant"))
                  && report.Skipped.Any(s => s.File.EndsWith("Sensor_20_N2.PAR") && s.Reason.Contains("tundmatu materjalikood"))
                  && report.Skipped.Any(s => s.File.StartsWith("ByStarFiber3015") && s.Reason.Contains("teine masin/pea/võimsus")),
                "(g) variandi eelistus alus → Quality → Speed; Plastic Foil, tundmatu variant ja materjal ning teine pea jäetakse vahele (põhjusega)");
            var r2 = table.Rules.Where(r => r.ThicknessMm == 2).ToList();
            var r5 = table.Rules.Where(r => r.ThicknessMm == 5).ToList();
            check(report.RuleSets.SequenceEqual(new[] { "ByFiber_N2" }) && table.Rules.All(r => r.Gas == "N2" && r.MachineId == "star12") && r2.Count == 4 && r5.Count == 3
                  && r5[0].OpMode == 2 && r5[0].Set == 1 && r5[0].FromMm == 0 && r5[0].ToMm == 2.5 && r5[1].Set == 3 && r5[1].OpMode == 4
                  && r5[2].Set == 0 && r5[2].ToMm == null && r2.Any(r => r.ToMm == 0 && r.Set == 0)
                  && BySoftRuleRow.OpModeToSet(1) == 0 && BySoftRuleRow.OpModeToSet(2) == 1 && BySoftRuleRow.OpModeToSet(4) == 3 && BySoftRuleRow.OpModeToSet(3) == 0,
                "(g) reeglistik gzip .box: CuttingRuleThickness → ContourCuttingRule; OpMode1 → S0, OpMode2 → S1, OpMode4 → S3, ToDiameter puudub = piiranguta");
            // Mudel importitud tabelil: ava Ø10 paksusel 5 mm → S3 (reegel 2,5–12), Ø30 → S0.
            check(BySoftParModel.RuleSet(table, "star12", "N2", 5, Hole(10)) == 3 && BySoftParModel.RuleSet(table, "star12", "N2", 5, Hole(30)) == 0
                  && BySoftParModel.RuleSet(table, "star12", "N2", 3, Hole(10)) == 3 && BySoftParModel.RuleSet(table, "star12", "N2", 1, Hole(30)) == 0,
                "(g) importitud reeglid: lähim reegli paksus ≤ t (muidu väikseim), From ≤ d < To");
            var name = BySoftParImporter.ParseFileName("ByStarFiber3015_L300_6000_AW5754_2.5_200_N2_QUALITY.PAR", out _);
            check(name is { Machine: "ByStarFiber3015", Head: "L300", PowerW: 6000, MaterialCode: "AW5754", ThicknessMm: 2.5, Gas: "N2", Variant: "QUALITY" }
                  && BySoftParImporter.VariantRank("QUALITY", out var nv) == 1 && nv == "Quality" && BySoftParImporter.VariantRank("", out _) == 0
                  && BySoftParImporter.VariantRank("beamsh", out _) == -1 && BySoftParImporter.FamilyOf("DC01+ZE") == "tsingitud"
                  && BySoftParImporter.ParseFileName("Sensor_70_1.7_N2_KREISFORMTEST.par", out var err) == null && err.Length > 0,
                "(g) failinimi: FIBER1 fookuse väli (_200_), variant tõstutundetu, materjal → perekond");

            // Vahemälu fail: masina read asendatakse, teised jäävad; JSON edasi-tagasi.
            var existing = SyntheticTableFor(new[] { "star12", "fiiber" });
            int fiberRows = existing.Rows.Count(r => r.MachineId == "fiiber");
            existing.ReplaceMachine("star12", table);
            string path = Path.Combine(root, "out", "bysoft_par.json");
            BySoftParImporter.Save(existing, path);
            var back = BySoftParImporter.Load(path)!;
            check(back.Rows.Count(r => r.MachineId == "fiiber") == fiberRows && back.Rows.Count(r => r.MachineId == "star12") == table.Rows.Count
                  && back.Rules.Count(r => r.MachineId == "star12") == table.Rules.Count && back.Fingerprint == existing.ComputeFingerprint()
                  && back.Sources.Any(s => s.MachineId == "star12" && s.FilesUsed == 2) && File.ReadAllText(path).Contains("\"speed_mm_min\"")
                  && BySoftParImporter.Load(Path.Combine(root, "puudub.json")) == null,
                "(g) vahemälu: ReplaceMachine asendab ainult selle masina read, fail edasi-tagasi (snake_case), sõrmejälg sama");
            bool threw = false;
            try { BySoftParImporter.Import("star12", Path.Combine(root, "puudub"), ruleDir); }
            catch (DirectoryNotFoundException) { threw = true; }
            var (noRules, noRulesReport) = BySoftParImporter.Import("fiiber", parDir, Path.Combine(root, "puudub"));
            check(threw && noRules.Rules.Count == 0 && noRulesReport.Warnings.Any(w => w.Contains("S0")) && noRules.Rows.All(r => r.MachineId == "fiiber"),
                "(g) PAR-kaust puudub → DirectoryNotFoundException; reeglistik puudub → hoiatus (kõik augud S0)");
        }
        finally { Directory.Delete(root, true); }
    }
}
