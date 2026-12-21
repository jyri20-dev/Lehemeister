using System.Text.Json;
using System.Text.Json.Nodes;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Infrastructure.Persistence;
using FinestSteelCalculator.Infrastructure.Services;

/// <summary>
/// 2.7.16 lõikeaja allikate järjekord (CutTimeSources.Order, PricingService): 2.7.15 kuldvektorid võtmeta ja profiiliga 2.7.15,
/// tarnitud järjekord (star12/fiiber ilma LTT-ta), üldine ülekirjutus, praktika gaasi reegel, auditi räsi, Monitori hoiatus.
/// </summary>
internal static class SourceOrderTests
{
    /// <summary>Profiil 2.7.15 (spetsifikatsioon ptk 1.6): fiiber ["ltt","rules"], teised ["ltt","calibration","rules"].</summary>
    public static AppSettings Profile2715(string source = "auto") => new()
    {
        CutTimeSource = source,
        CutTimeSourceByMachine = new(StringComparer.OrdinalIgnoreCase)
        {
            ["fiiber"] = new() { "ltt", "rules" },
            ["star12"] = new() { "ltt", "calibration", "rules" },
            ["disc"] = new() { "ltt", "calibration", "rules" },
            ["laser1"] = new() { "ltt", "calibration", "rules" },
            ["gaas"] = new() { "ltt", "calibration", "rules" },
        },
    };

    /// <summary>Tarnitud tabel ilma 2.7.16 lisanditeta: ainult star12 kirjed, uued tipptaseme võtmed eemaldatud (= c5c875e sisu).</summary>
    public static CutTimeCalibration Table2715(string shippedJson)
    {
        var root = JsonNode.Parse(shippedJson)!.AsObject();
        var entries = root["entries"]!.AsArray();
        foreach (var e in entries.Where(e => e!["machine_id"]!.GetValue<string>() != "star12").ToList()) entries.Remove(e);
        foreach (var k in new[] { "par_model", "par_model_source", "par_accuracy", "sheet_time_s", "provenance_by_machine" }) root.Remove(k);
        var strata = root["uncalibrated_strata"]!.AsArray();
        foreach (var s in strata.Where(s => s!["machine_id"] != null).ToList()) strata.Remove(s);
        return CutTimeModel.Parse(root.ToJsonString());
    }

    public static async Task Run(Action<bool, string> check, SettingsRepository repo, CutTimeCalibration cal, IReadOnlyList<TechnologyRule> rules,
        IReadOnlyDictionary<string, MachineConfig> machines)
    {
        string configDir = Path.Combine(AppContext.BaseDirectory, "ConfigData");
        string shippedJson = File.ReadAllText(Path.Combine(configDir, "cut_time_calibration.json"));
        var shipped = await repo.LoadSettingsAsync();

        // ── Järjekord ────────────────────────────────────────────────────────
        var m12 = machines["star12"];
        string O(AppSettings s, MachineConfig m) => string.Join(",", CutTimeSources.Order(s, m));
        var custom = new AppSettings
        {
            CutTimeSourceByMachine = new()
            {
                ["STAR12"] = new() { " BySoft_Par ", "calibration", "rules", "foo", "calibration" },
                ["disc"] = new(),
                ["gaas"] = new() { "rules", "ltt" },
            },
        };
        check(O(new AppSettings(), m12) == "ltt,calibration,rules" && O(shipped, machines["star12"]) == "calibration,bysoft_par,rules"
              && O(shipped, machines["fiiber"]) == "calibration,bysoft_par,rules" && O(shipped, machines["disc"]) == "ltt,calibration,rules"
              && O(shipped, new MachineConfig { Id = "uus" }) == "ltt,calibration,rules",
            "järjekord: võtmeta = ltt,calibration,rules; tarnitud star12/fiiber = calibration,bysoft_par,rules; disc ja võtmeta masin = ltt,calibration,rules");
        check(O(new AppSettings { CutTimeSource = "ltt" }, m12) == "ltt,rules" && O(new AppSettings { CutTimeSource = "calibration" }, m12) == "calibration,rules"
              && O(new AppSettings { CutTimeSource = " LTT", CutTimeSourceByMachine = shipped.CutTimeSourceByMachine }, m12) == "ltt,rules"
              && O(new AppSettings { CutTimeSource = "calibration", CutTimeSourceByMachine = shipped.CutTimeSourceByMachine }, machines["disc"]) == "calibration,rules",
            "järjekord: üldine ltt → ltt,rules ja calibration → calibration,rules ka masina võtmega (ülekirjutus nagu 2.7.15)");
        check(O(custom, m12) == "bysoft_par,calibration,rules" && O(custom, machines["disc"]) == "rules" && O(custom, machines["gaas"]) == "ltt,rules"
              && CutTimeSources.UnknownSources(custom.CutTimeSourceByMachine["STAR12"]).SequenceEqual(new[] { "foo" }),
            "järjekord: normaliseeritud (tõstutundetu id ja sõne), tundmatu ja kordus välja, rules lõppu, tühi loend = rules");
        check(CutTimeSources.BySoftPar == "bysoft_par" && CutTimeSources.Rules == "rules" && CutTimeSourceKinds.NearestLayer == "nearest_layer"
              && CutTimeSourceKinds.BySoftPar == "bysoft_par" && CutTimeSourceKinds.Ltt == "ltt" && CutTimeSourceKinds.Calibration == "calibration"
              && CutTimeSourceKinds.Rules == "rules",
            "lepingu konstandid: CutTimeSources.BySoftPar/Rules, CutTimeSourceKinds");

        // ── (a) 2.7.15 kuldvektorid ──────────────────────────────────────────
        using var gdoc = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, Golden2715.FileName)));
        var gm = gdoc.RootElement.GetProperty("machines").EnumerateArray().Select(Golden2715.MachineFromJson).ToDictionary(m => m.Id);
        var digests = gdoc.RootElement.GetProperty("digests").EnumerateArray().Select(e => e.GetString()!).ToList();
        var ltt = Golden2715.SyntheticLtt();
        check(ltt.Fingerprint == gdoc.RootElement.GetProperty("ltt_fingerprint").GetString(), $"kuldvektorid: sünteetiline LTT tabel sama ({ltt.Fingerprint})");
        var cal2715 = Table2715(shippedJson);
        check(cal2715.Entries.Count == 41 && cal2715.ParModel.Count == 0 && cal2715.Fingerprint.Length == 12,
            "c5c875e tabel = tarnitud tabel ilma FIBER1 kirjete ja uute võtmeteta (41 star12 kihti)");
        var vectors = Golden2715.Vectors(gm).ToList();
        var resultDigests = digests.Select(d => d.Split(' ')[0]).ToList();
        check(vectors.Count == digests.Count && digests.Count == 4725, $"kuldvektoreid {digests.Count}");
        var parForProfile = BySoftParTests.SyntheticTableFor(new[] { "star12", "fiiber" });
        var calProfile = CutTimeModel.Parse(shippedJson);
        var calProfilePar = CutTimeModel.Parse(shippedJson);
        calProfilePar.Par = parForProfile;

        // Jüri L7 (07.10.2026): valitud gaas jääb alati kehtima, tühi gaas = materjali soovitus. 2.7.15 bitt-täpsus kehtib edasi L7-st mõjutamata
        // vektoritel (2835: kõik valitud N2, O2 must terasel/tsingitul/messingil, tühi gaas messingil); mõjutatud 1890 vektoril kontrollitakse L7 gaasi
        // ja muutunud vektorite arv on kinnitatud (1601 = 630 valitud O2 roostevabal/alumiiniumil + 971 soovitusega tühja gaasi rida).
        var kinds = vectors.Select(v => Golden2715.Classify(v, cal2715)).ToList();
        check(kinds.Count(k => k == Golden2715.L7Kind.Unaffected) == Golden2715.ExpectedUnaffected
              && kinds.Count(k => k == Golden2715.L7Kind.SelectedGasSwapped2715) == Golden2715.ExpectedSwapped
              && kinds.Count(k => k == Golden2715.L7Kind.EmptyGasRecommended) == Golden2715.ExpectedRecommended,
            $"kuldvektorid L7 järgi: {kinds.Count(k => k == Golden2715.L7Kind.Unaffected)} mõjutamata + {kinds.Count(k => k == Golden2715.L7Kind.SelectedGasSwapped2715)} valitud gaas, mille 2.7.15 asendas + {kinds.Count(k => k == Golden2715.L7Kind.EmptyGasRecommended)} soovitusega tühi gaas");
        var keylessCmp = Golden2715.CompareL7(vectors, resultDigests, cal2715,
            (i, v) => Golden2715.Run(v, new AppSettings { CutTimeSource = v.Source }, rules, cal2715, ltt), log: Console.WriteLine);
        check(keylessCmp.Ok && keylessCmp.Unaffected == Golden2715.ExpectedUnaffected && keylessCmp.Changed == Golden2715.ExpectedChanged
              && keylessCmp.SwappedChanged == Golden2715.ExpectedSwapped && keylessCmp.RecommendedChanged == 971,
            "(a) võtmeta + c5c875e tabel: aeg, allikatekst, gaas, reegel, olek ja hind = 2.7.15 L7-st mõjutamata vektoritel; L7 gaas mõjutatutel; " + keylessCmp.Text);

        // (k) MakeInputHash: 2.7.15 valem (väljad ja järjekord) sõltumatult teostatuna = golden räsid; toode = see valem + mootori versioon.
        // Mootori versioon 2.3.0-cs → 2.7.18-cs (L7 muutis tulemusi) muudab teadlikult kõik 4725 räsi; muud välja ei muutu.
        int badLegacyHash = 0, badProductHash = 0, sameAsGolden = 0;
        for (int i = 0; i < vectors.Count; i++)
        {
            var v = vectors[i];
            var keyless = new AppSettings { CutTimeSource = v.Source };
            var r = Golden2715.Run(v, keyless, rules, cal2715, ltt);
            string product = Golden2715.HashText(v, keyless, r), goldenHash = digests[i].Split(' ')[1];
            if (product != Golden2715.LegacyInputHash(v, keyless, r.CutGas, r.LttKey, PricingService.EngineVersion)) badProductHash++;
            if (kinds[i] == Golden2715.L7Kind.Unaffected && Golden2715.Sha8(Golden2715.LegacyInputHash(v, keyless, r.CutGas, r.LttKey, "2.3.0-cs")) != goldenHash) badLegacyHash++;
            if (Golden2715.Sha8(product) == goldenHash) sameAsGolden++;
        }
        check(badLegacyHash == 0, $"(k) 2.7.15 räsi valem sõltumatu teostusega = golden räsi kõigil {Golden2715.ExpectedUnaffected} L7-st mõjutamata vektoril (erinevusi {badLegacyHash})");
        check(badProductHash == 0, $"(k) MakeInputHash võtmeta = 2.7.15 valem + mootori versioon {PricingService.EngineVersion} kõigil {vectors.Count} vektoril (erinevusi {badProductHash})");
        check(PricingService.EngineVersion != "2.3.0-cs" && sameAsGolden == 0,
            $"(k) mootori versioon 2.3.0-cs → {PricingService.EngineVersion}: ükski {vectors.Count} räsist ei võrdu enam 2.7.15 omaga (võrdseid {sameAsGolden}); vana tulemus tunnistatakse mootori versiooni järgi");

        var profileCmp = Golden2715.CompareL7(vectors, resultDigests, cal2715,
            (i, v) => Golden2715.Run(v, Profile2715(v.Source), rules, calProfile, ltt), log: Console.WriteLine);
        check(profileCmp.Ok && profileCmp.Unaffected == Golden2715.ExpectedUnaffected && profileCmp.Changed == Golden2715.ExpectedChanged,
            "(a) profiil 2.7.15 + tarnitud 2.7.16 tabel (FIBER1 kihtidega): " + profileCmp.Text);
        var profileParCmp = Golden2715.CompareL7(vectors, resultDigests, cal2715,
            (i, v) => Golden2715.Run(v, Profile2715(v.Source), rules, calProfilePar, ltt));
        check(profileParCmp.Ok && profileParCmp.Changed == Golden2715.ExpectedChanged,
            "(a) profiil 2.7.15 + PAR-vahemälu olemas: PAR-i ei kasutata, tulemus sama mis ilma PAR-ita; " + profileParCmp.Text);

        // FIBER1 kihid ei muuda teiste masinate tulemust (ülevaatus, voor 1): tarnitud järjekorraga disc/laser1/gaas = 2.7.15
        // (ptk 1.4.1 tabel); võtmeta + tarnitud tabel: star12/disc/laser1/gaas = 2.7.15 (tabelis pole nende uusi kihte); teise masina
        // järjekorra muutus (star12 ilma kalibreeringuta) ei muuda disc/laser1/gaas tulemust. Seaded = koodi vaikeväärtused + järjekord.
        // Kõik need väidavad 2.7.15 võrdsust L7-st mõjutamata vektoritel ja L7 gaasi mõjutatutel.
        AppSettings WithOrder(string src, Dictionary<string, List<string>> map) => new() { CutTimeSource = src, CutTimeSourceByMachine = map };
        var shippedMap = new Dictionary<string, List<string>>(shipped.CutTimeSourceByMachine, StringComparer.OrdinalIgnoreCase);
        var star12NoCalMap = new Dictionary<string, List<string>>(shippedMap, StringComparer.OrdinalIgnoreCase) { ["star12"] = new() { "bysoft_par", "rules" } };
        var calShippedNoPar = CutTimeModel.Parse(shippedJson);
        bool IsTrumpf(Golden2715.Vector v) => v.Machine.Id is "disc" or "laser1" or "gaas";
        var trumpfCmp = Golden2715.CompareL7(vectors, resultDigests, cal2715,
            (i, v) => Golden2715.Run(v, WithOrder(v.Source, shippedMap), rules, calShippedNoPar, ltt), IsTrumpf, Console.WriteLine);
        var otherOrderCmp = Golden2715.CompareL7(vectors, resultDigests, cal2715,
            (i, v) => Golden2715.Run(v, WithOrder(v.Source, star12NoCalMap), rules, calShippedNoPar, ltt), IsTrumpf);
        var keylessShippedCmp = Golden2715.CompareL7(vectors, resultDigests, cal2715,
            (i, v) => Golden2715.Run(v, new AppSettings { CutTimeSource = v.Source }, rules, calShippedNoPar, ltt), v => v.Machine.Id != "fiiber", Console.WriteLine);
        check(trumpfCmp.Total == 2835 && trumpfCmp.Ok,
            "(a) tarnitud järjekord + tarnitud 2.7.16 tabel: disc/laser1/gaas = 2.7.15 L7-st mõjutamata vektoritel; " + trumpfCmp.Text);
        check(keylessShippedCmp.Total == 3780 && keylessShippedCmp.Ok,
            "(a) võtmeta + tarnitud 2.7.16 tabel: star12/disc/laser1/gaas = 2.7.15 L7-st mõjutamata vektoritel; " + keylessShippedCmp.Text);
        check(otherOrderCmp.Total == 2835 && otherOrderCmp.Ok && otherOrderCmp.Changed == trumpfCmp.Changed,
            $"(a) star12 järjekord ilma kalibreeringuta ([\"bysoft_par\",\"rules\"]) ei muuda disc/laser1/gaas tulemust (L7 muutunud {otherOrderCmp.Changed} = {trumpfCmp.Changed}, mõjutamata erinevusi {otherOrderCmp.UnaffectedDiffer})");

        // Nurgajuht nimeliselt: disc tsingitud (DX51D) 1 mm valitud O2, LTT rida puudub → O2 kehtib nagu 2.7.15 (FIBER1 tsingitud N2
        // kihid seda ei tühista); fiiberil endal tühistab (oma kihid ainult N2) → automaatne N2, kalibreeritud.
        var galv = ("must_teras", "DX51D+Z275", 7.85);
        foreach (var t in new[] { 1.0, 2 })
        {
            var vd = new Golden2715.Vector(gm["disc"], Golden2715.Mat(galv, t), t, "O2", "auto", false, true);
            var dNew = Golden2715.Run(vd, WithOrder("auto", shippedMap), rules, calShippedNoPar, ltt);
            var dOld = Golden2715.Run(vd, new AppSettings(), rules, cal2715, ltt);
            check(dNew.CutGas == "O2" && !dNew.CutTimeSource.Contains("ei kehti") && dNew.CutTimeMin == dOld.CutTimeMin
                  && dNew.TechnologyRuleId == dOld.TechnologyRuleId && dNew.CutTimeSource == dOld.CutTimeSource,
                $"disc tsingitud {t} mm valitud O2, LTT-ta, tarnitud seaded ja tabel → O2 ja reegel „{dNew.TechnologyRuleId}” nagu 2.7.15 ({dNew.CutTimeMin:0.0000} min)");
            var vf = new Golden2715.Vector(gm["fiiber"], Golden2715.Mat(galv, t), t, "O2", "auto", false, true);
            var fNew = Golden2715.Run(vf, WithOrder("auto", shippedMap), rules, calShippedNoPar, ltt);
            // L7: 2.7.15 tühistas valitud O2 (oma kihid ainult N2) ja lõikas automaatse N2-ga; 2.7.26 jätab operaatori valiku kehtima.
            check(fNew.CutGas == "O2" && !fNew.CutTimeCalibrated && fNew.CutTimeSource.StartsWith("kalibreerimata") && fNew.CutTimeSource.Contains("tsingitud O2")
                  && !fNew.CutTimeSource.Contains("ei kehti"),
                $"fiiber tsingitud {t} mm valitud O2 → jääb O2 (L7), kalibreerimata, FIBER1 N2 kihte ei kasutata: {fNew.CutTimeSource}");
            var vfN = new Golden2715.Vector(gm["fiiber"], Golden2715.Mat(galv, t), t, "N2", "auto", false, true);
            var fN2 = Golden2715.Run(vfN, WithOrder("auto", shippedMap), rules, calShippedNoPar, ltt);
            check(fN2.CutGas == "N2" && fN2.CutTimeCalibrated && fN2.CutTimeSource.StartsWith("kalibreeritud: fiiber"),
                $"fiiber tsingitud {t} mm valitud N2 → oma FIBER1 N2 kiht, kalibreeritud: {fN2.CutTimeSource}");
        }
        check(CutTimeModel.GasPracticeMachines.SequenceEqual(new[] { "star12" }), "gaasi kehtivuse üldine alus: ainult 2.7.15 tabeli masin star12");

        // Profiil 2.7.15 sünteetilisel detailil = võtmeta ilma FIBER1 kirjeteta (fiiber, ka LTT automaatne gaas).
        // Valitud N2: tarnitud tabeli FIBER1 N2 kihid kalibreerivad võtmeta fiiberi, profiil 2.7.15 peidab need. Tühi gaas: L7 soovitus O2 –
        // FIBER1-l on ainult N2 kihid, seega ei kalibreeri need ka võtmeta (n) ja profiil 2.7.15 annab sama tulemuse.
        var fib = gm["fiiber"];
        foreach (var gas in new[] { "N2", "" })
        foreach (var withLtt in new[] { false, true })
        foreach (var t in new[] { 2.0, 3, 5 })
        {
            var v = new Golden2715.Vector(fib, Golden2715.Mat(("must_teras", "S355 J2+N", 7.85), t), t, gas, "auto", withLtt, true);
            var a = Golden2715.Run(v, Profile2715(), rules, calProfile, ltt);
            var b = Golden2715.Run(v, new AppSettings(), rules, cal2715, ltt);
            var n = Golden2715.Run(v, new AppSettings(), rules, calProfile, ltt);
            bool layers = gas.Length > 0 ? n.CutTimeCalibrated && !a.CutTimeCalibrated : !n.CutTimeCalibrated && a.CutGas == "O2";
            check(a.CutTimeMin == b.CutTimeMin && a.CutGas == b.CutGas && a.CutTimeSource == b.CutTimeSource && a.TechnologyRuleId == b.TechnologyRuleId
                  && (withLtt || layers),
                $"profiil 2.7.15 fiiber must teras {t} mm {(gas.Length > 0 ? "valitud " + gas : "tühi gaas (L7 soovitus)")} {(withLtt ? "LTT-ga" : "LTT-ta")}: aeg, gaas ja allikatekst = 2.7.15 ({a.CutTimeMin:0.0000} min, gaas „{a.CutGas}”)"
                + (withLtt ? "" : $"; võtmeta tarnitud tabeliga {(n.CutTimeCalibrated ? "kalibreeritud" : "kalibreerimata")} {n.CutTimeMin:0.0000} min"));
        }

        // ── Tarnitud seaded: star12 ja fiiber ei kasuta LTT-d ka siis, kui rida on olemas ───────────────
        var ms5 = Golden2715.Mat(("must_teras", "S355 J2+N", 7.85), 5);
        CalcResult R(MachineConfig m, AppSettings s, CutTimeCalibration? c, string gas = "N2")
            => PricingService.Calculate(Golden2715.W, Golden2715.H, Golden2715.Area, Golden2715.Perimeter, 5, 3, 1, ms5, m, s, rules, c, gas, ltt, Golden2715.Contours(), null);
        var calNoPar = CutTimeModel.Parse(shippedJson);
        foreach (var id in new[] { "star12", "fiiber" })
        {
            var withKey = R(machines[id], shipped, calNoPar);
            var keyless = R(machines[id], new AppSettings(), calNoPar);
            check(!withKey.CutTimeLtt && withKey.CutTimeSourceKind == CutTimeSourceKinds.Calibration && withKey.CutTimeCalibrated && withKey.LttKey == ""
                  && !withKey.CutTimeSource.Contains("LTT") && keyless.CutTimeLtt && keyless.CutTimeSourceKind == CutTimeSourceKinds.Ltt,
                $"tarnitud seaded: {id} must teras 5 mm N2, LTT tabel ja rida olemas → kalibreering, mitte LTT ({withKey.CutTimeSource}); võtmeta → LTT");
        }
        var discShipped = R(machines["disc"], shipped, calNoPar);
        check(discShipped.CutTimeLtt && discShipped.CutTimeSourceKind == CutTimeSourceKinds.Ltt && !discShipped.LttUnverified,
            "tarnitud seaded: disc (ltt → calibration → rules) kasutab LTT rida");
        var discCal = R(machines["disc"], new AppSettings { CutTimeSource = "calibration", CutTimeSourceByMachine = shipped.CutTimeSourceByMachine }, calNoPar);
        check(!discCal.CutTimeLtt && discCal.CutTimeSourceKind == CutTimeSourceKinds.Rules
              && discCal.CutTimeSource.EndsWith("; allikas: ainult BySofti kalibreering (TruTops LTT vahele jäetud)"),
            "üldine „calibration” kirjutab masina järjekorra üle: disc → kalibreering (puudub) → reeglid, allika märge nagu 2.7.15");
        var star12Ltt = R(machines["star12"], new AppSettings { CutTimeSource = "ltt", CutTimeSourceByMachine = shipped.CutTimeSourceByMachine }, calNoPar);
        check(star12Ltt.CutTimeLtt && star12Ltt.CutTimeSource.EndsWith("; allikas: ainult TruTops LTT"),
            "üldine „ltt” kirjutab masina järjekorra üle: star12 → LTT (nagu 2.7.15)");

        // ── Praktika gaas ainult siis, kui masinal pole võtit või selle loendis on calibration ─────────
        var calO2 = new CutTimeCalibration
        {
            Fingerprint = "TESTCAL00001",
            MaterialRules = { new CutTimeMaterialRule { Family = "must_teras", Groups = { "must_teras" } } },
            Entries = { new CutTimeCalibrationEntry { MachineId = "star12", Family = "must_teras", Gas = "O2", ThicknessMm = 3, CutSpeedMmMin = 3000, PierceTimeSec = 1, PartTimeSec = 5, N = 50, NRecent = 50 } },
        };
        var ms3 = Golden2715.Mat(("must_teras", "S355 J2+N", 7.85), 3);
        CalcResult P(AppSettings s, string gas = "") => PricingService.Calculate(Golden2715.W, Golden2715.H, Golden2715.Area, Golden2715.Perimeter, 3, 3, 1, ms3,
            gm["star12"], s, rules, calO2, gas, ltt, Golden2715.Contours(), null);
        var pKeyless = P(new AppSettings());
        var pNoCal = P(new AppSettings { CutTimeSourceByMachine = new() { ["star12"] = new() { "ltt", "rules" } } });
        var pWithCal = P(new AppSettings { CutTimeSourceByMachine = new() { ["star12"] = new() { "ltt", "calibration", "rules" } } });
        // L7: tühi gaas = materjali soovitus (must teras O2), järjekorrast ja praktikast sõltumatult; 2.7.15-s võis loendis ilma calibration-ita
        // tulla LTT vaikegaas N2. Valitud N2 võidab nii soovituse kui ka praktika gaasi (O2).
        var pSelectedN2 = P(new AppSettings(), "N2");
        check(pKeyless.CutTimeLtt && pKeyless.CutGas == "O2" && pWithCal.CutGas == "O2" && pWithCal.CutTimeMin == pKeyless.CutTimeMin
              && pNoCal.CutTimeLtt && pNoCal.CutGas == "O2" && pNoCal.CutTimeMin == pKeyless.CutTimeMin
              && pSelectedN2.CutTimeLtt && pSelectedN2.CutGas == "N2" && pSelectedN2.CutTimeMin != pKeyless.CutTimeMin,
            "LTT gaas (L7): tühi gaas = materjali soovitus O2 järjekorrast ja praktikast sõltumatult; valitud N2 võidab soovituse ja praktika gaasi");

        // ── (k) MakeInputHash: järjekord ja PAR-i sõrmejälg ainult masina võtmega ──────────────────
        string Hash(AppSettings s, string? par = null) => PricingService.MakeInputHash(300, 200, 5, 1, "k", 1200, 3, machines["star12"], s, "", "N2", "cal", "", par);
        var withOrder = new AppSettings { CutTimeSourceByMachine = new() { ["star12"] = new() { "calibration", "bysoft_par", "rules" } } };
        var otherOrder = new AppSettings { CutTimeSourceByMachine = new() { ["star12"] = new() { "bysoft_par", "calibration", "rules" } } };
        var otherMachineKey = new AppSettings { CutTimeSourceByMachine = new() { ["disc"] = new() { "calibration", "rules" } } };
        check(Hash(new AppSettings()) == Hash(new AppSettings(), "PARFP1") && Hash(new AppSettings()) == Hash(otherMachineKey)
              && Hash(withOrder) != Hash(new AppSettings()) && Hash(withOrder) != Hash(otherOrder) && Hash(withOrder, "A") != Hash(withOrder, "B")
              && Hash(withOrder, "A") == Hash(withOrder, "A"),
            "(k) räsi: võtmeta = 2.7.15 (PAR-i sõrmejälg ja teise masina võti ei mõjuta); võtmega sõltub järjekorrast ja PAR-tabeli sõrmejäljest");

        // ── (j) LttUnverified (w1-trumpf leping: LttLookup.Note sisaldab „LTT kontrollimata”) ────────────
        check(PricingService.IsLttUnverified(new LttLookup(null, "N2", "", "LTT kontrollimata: LST-tabel puudub, kasutatud rpt"))
              && PricingService.IsLttUnverified(new LttLookup(null, "N2", "", "tsingitud = must teras LTT-s; LTT kontrollimata: rea nimi O2, gaas N2 (TC44 rpt kohatäide)"))
              && !PricingService.IsLttUnverified(new LttLookup(null, "N2", "", "tsingitud = must teras LTT-s")) && !PricingService.IsLttUnverified(null)
              && PricingService.LttUnverifiedMarker == "LTT kontrollimata",
            "(j) LttUnverified: märkus „LTT kontrollimata” → true, muu märkus → false");
        var discLtt = R(machines["disc"], shipped, calNoPar);
        check(discLtt.CutTimeLtt && !discLtt.LttUnverified, "(j) tavaline LTT rida → LttUnverified = false");

        // ── Monitori ekspordi hoiatus (TimeCorrectionWarning) ─────────────────────────────────
        var plain = new MachineConfig { Id = "star12", Name = "Star 12" };
        // Mudel tüübitud väljast (laine 2 eeltöö; varem machines.json toorvõtmest), vt ka CutTimeProfileTests.
        var boost = new MachineConfig { Id = "disc", Name = "Disc", LttModel = LttModels.Boost };
        var corrected = new MachineConfig { Id = "star12", Name = "Star 12", LttTimeCorrectionPct = 110 };
        check(PricingService.TimeCorrectionWarning(plain, new AppSettings()) == null
              && PricingService.TimeCorrectionWarning(plain, shipped) == "ajad: BySoft (2.7.16), mitte TruTops Calculate"
              && PricingService.TimeCorrectionWarning(new MachineConfig { Id = "disc", Name = "Disc" }, shipped) == null
              && PricingService.TimeCorrectionWarning(boost, new AppSettings()) == "ajad: TruTops Boost (2.7.16), mitte TruTops Calculate"
              && PricingService.TimeCorrectionWarning(corrected, new AppSettings()) == "Lõikeaeg on korrigeeritud (LTT × 110 %), ei võrdu TruTopsiga"
              && PricingService.TimeCorrectionWarning(corrected, shipped) == "Lõikeaeg on korrigeeritud (LTT × 110 %), ei võrdu TruTopsiga; ajad: BySoft (2.7.16), mitte TruTops Calculate"
              && PricingService.TimeCorrectionWarning(plain, shipped, english: true) == "times: BySoft (2.7.16), not TruTops Calculate"
              && PricingService.TimeCorrectionWarning(plain, Profile2715()) == null,
            "Monitori hoiatus: BySoft enne LTT-d / boost-mudel → „ajad: … (2.7.16), mitte TruTops Calculate”; võtmeta ja profiil 2.7.15 muutmata");
    }
}
