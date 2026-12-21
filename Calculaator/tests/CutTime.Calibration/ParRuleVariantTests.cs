using System.Text.Json.Nodes;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Persistence;
using FinestSteelCalculator.Infrastructure.Services;

/// <summary>
/// 2.7.17 nc N1: BySofti ava-reeglite variandid PAR-mudelis (cut_time_calibration.json par_model.&lt;masin&gt;: rule_o2_source,
/// rule_upper_bound, rule_diameter). Kõik andmed on testis välja mõeldud (sünteetiline reeglistik ja PAR-read), proprietaarseid
/// väärtusi ei ole. Vana käitumine (own / exclusive / bbox) on valitav ja annab sama tulemuse nagu 2.7.16.
/// </summary>
internal static class ParRuleVariantTests
{
    // Reeglistik 5 mm: N2 0–2,5 → S1, 2,5–12 → S3, ≥ 12 → S0; O2 0–5 → S1, 5–10 → S3, ≥ 10 → S0 (O2 lävendid erinevad).
    private static BySoftParTable Table(bool withN2Rules = true)
    {
        var t = new BySoftParTable { Generated = "test" };
        BySoftParRow Row(string gas, double th, int set, double v) => new()
        {
            MachineId = "star12", Family = "must_teras", Gas = gas, ThicknessMm = th, Set = set, SpeedMmMin = v, PierceS = 0.1, File = $"SYN_{gas}_{th}_S{set}.PAR",
        };
        foreach (var gas in new[] { "N2", "O2" })
            foreach (var th in new[] { 4.0, 6.0 })
            {
                t.Rows.Add(Row(gas, th, 0, th == 4 ? 20000 : 12000));
                t.Rows.Add(Row(gas, th, 1, th == 4 ? 30000 : 18000));
                t.Rows.Add(Row(gas, th, 3, th == 4 ? 10000 : 6000));
            }
        BySoftRuleRow Rule(string gas, double from, double? to, int op) => new()
        {
            MachineId = "star12", Gas = gas, ThicknessMm = 5, FromMm = from, ToMm = to, OpMode = op, Set = BySoftRuleRow.OpModeToSet(op), RuleSet = "ByFiber_" + gas,
        };
        if (withN2Rules)
            t.Rules.AddRange(new[] { Rule("N2", 0, 2.5, 2), Rule("N2", 2.5, 12, 4), Rule("N2", 12, null, 1) });
        t.Rules.AddRange(new[] { Rule("O2", 0, 5, 2), Rule("O2", 5, 10, 4), Rule("O2", 10, null, 1) });
        t.Rules.Sort(BySoftRuleRow.Compare);
        t.Fingerprint = t.ComputeFingerprint();
        return t;
    }

    private static ContourInfo Outer() => new() { LengthMm = 1000, BBoxWMm = 300, BBoxHMm = 200, IsOuter = true, CornerCount = 4, AreaMm2 = 60000 };
    private static ContourInfo Circle(double d) => new() { LengthMm = Math.PI * d, BBoxWMm = d, BBoxHMm = d, AreaMm2 = Math.PI * d * d / 4 };
    /// <summary>Pikk kitsas pilu 45° all: piirdekast 20 × 20, pindala 50 mm² (pindalaekvivalent läbimõõt ≈ 7,98 mm).</summary>
    private static ContourInfo Slot(double area = 50) => new() { LengthMm = 62, BBoxWMm = 20, BBoxHMm = 20, AreaMm2 = area, CornerCount = 4 };

    private static BySoftParParams P(string o2, string bound, string diam) => new()
    {
        KV = 1.0, ACorner = 4.28, AStart = 4.28, CPierce = 0.18, CContour = 0.30, CPart = 0.57,
        RuleO2Source = o2, RuleUpperBound = bound, RuleDiameter = diam,
    };

    private static int[] Sets(BySoftParTable par, BySoftParParams p, string gas, params ContourInfo[] holes)
    {
        var list = new List<ContourInfo> { Outer() };
        list.AddRange(holes);
        return BySoftParModel.PartTime(par, p, "star12", "must_teras", gas, 5, list)!.SetCounts;
    }

    public static async Task Run(Action<bool, string> check, IReadOnlyList<TechnologyRule> rulesForPricing, IReadOnlyDictionary<string, MachineConfig> machinesForPricing)
    {
        var par = Table();
        var legacy = P("own", "exclusive", "bbox");

        // (a) O2 reeglite allikas: own = ByFiber_O2 (Ø7 → S3, Ø3 → S1), n2 = ByFiber_N2 lävendid (Ø7 → S3, Ø3 → S3; Ø11 O2 own S0, n2 S3)
        check(Sets(par, legacy, "O2", Circle(3))[1] == 1 && Sets(par, P("n2", "exclusive", "bbox"), "O2", Circle(3))[3] == 1,
            "N1(a) O2 Ø3: own → ByFiber_O2 (0–5 → S1); n2 → ByFiber_N2 lävendid (2,5–12 → S3)");
        check(Sets(par, legacy, "O2", Circle(11))[0] == 2 && Sets(par, P("n2", "exclusive", "bbox"), "O2", Circle(11))[3] == 1,
            "N1(a) O2 Ø11: own → S0 (≥ 10), n2 → S3 (N2 reegel 2,5–12)");
        check(Sets(par, P("n2", "exclusive", "bbox"), "N2", Circle(3))[3] == 1 && Sets(par, legacy, "N2", Circle(3))[3] == 1,
            "N1(a) N2 gaasil allikas ei mõjuta (alati N2 reeglid)");
        // N2 reeglid masinal puuduvad → n2 ei saa kehtida, kasutatakse ByFiber_O2 (mitte S0 tühjalt)
        var noN2 = Table(withN2Rules: false);
        check(Sets(noN2, P("n2", "exclusive", "bbox"), "O2", Circle(3))[1] == 1,
            "N1(a) N2 reeglistikku pole → O2 oma reeglid (tagavara)");

        // (b) ülempiir: BySoft From ≤ d ≤ To; vana d < To
        check(Sets(par, legacy, "N2", Circle(12))[0] == 2 && Sets(par, P("own", "inclusive", "bbox"), "N2", Circle(12))[3] == 1,
            "N1(b) N2 Ø12 (täpselt piiril): exclusive → S0 (≥ 12), inclusive → S3 (≤ 12)");
        check(Sets(par, legacy, "N2", Circle(2.5))[3] == 1 && Sets(par, P("own", "inclusive", "bbox"), "N2", Circle(2.5))[1] == 1,
            "N1(b) N2 Ø2,5: exclusive → S3, inclusive → S1 (madalam reegel võidab piiril)");
        check(Sets(par, P("own", "inclusive", "bbox"), "N2", Circle(12.001))[0] == 2 && Sets(par, P("own", "inclusive", "bbox"), "N2", Circle(11.999))[3] == 1,
            "N1(b) inclusive: 12,001 → S0, 11,999 → S3");
        // ujukomamüra: pindalast tuletatud läbimõõt võib olla 1e-15 üle nominaali; inclusive peab sellest hoolimata madalama reegli andma
        var noisy = new ContourInfo { LengthMm = Math.PI * 12, BBoxWMm = 12, BBoxHMm = 12, AreaMm2 = Math.PI * 144 / 4 * (1 + 1e-14) };
        check(Sets(par, P("own", "inclusive", "area"), "N2", noisy)[3] == 1, "N1(b) ujukomamüra (+1e-14) piiril ei vii üle järgmisele reeglile");
        // reeglite järjekorrast sõltumatu: inclusive valib madalaima From-iga sobiva reegli
        var shuffled = Table();
        shuffled.Rules.Reverse();
        shuffled.InvalidateIndex();
        check(Sets(shuffled, P("own", "inclusive", "bbox"), "N2", Circle(12))[3] == 1, "N1(b) inclusive: reeglite järjekord tabelis ei muuda tulemust");

        // (c) läbimõõt: piirdekasti suurem külg (vana) vs pindalaekvivalent 2·√(A/π)
        check(Sets(par, legacy, "N2", Slot())[0] == 2 && Sets(par, P("own", "exclusive", "area"), "N2", Slot())[3] == 1,
            "N1(c) pilu (kast 20 × 20, pindala 50): bbox → Ø20 → S0; area → Ø7,98 → S3");
        check(BySoftParModel.HoleDiameter(Slot(), "area") is > 7.97 and < 7.99 && BySoftParModel.HoleDiameter(Slot(), "bbox") == 20
              && BySoftParModel.HoleDiameter(Circle(10), "area") is > 9.999999 and < 10.000001,
            "N1(c) HoleDiameter: pilu 7,98 / 20; ring Ø10 → 10");
        check(Sets(par, P("own", "exclusive", "area"), "N2", Slot(0))[0] == 2 && BySoftParModel.HoleDiameter(Slot(0), "area") == 20,
            "N1(c) pindala teadmata (0, avatud joon / vana projekt) → piirdekasti suurem külg");

        // RuleSet avalik: sama reegel p-ga
        check(BySoftParModel.RuleSet(par, "star12", "N2", 5, Circle(12)) == BySoftParModel.RuleSet(par, "star12", "N2", 5, Circle(12), new BySoftParParams())
              && BySoftParModel.RuleSet(par, "star12", "O2", 5, Slot()) == BySoftParModel.RuleSet(par, "star12", "O2", 5, Slot(), new BySoftParParams()),
            "N1 RuleSet ilma p-ta = RuleSet vaikeparameetritega");
        // vaikeväärtused own / inclusive / area: O2 Ø3 → ByFiber_O2 (S1), N2 Ø12 täpselt piiril → S3, pilu → pindalaekvivalent (S3)
        check(BySoftParModel.RuleSet(par, "star12", "O2", 5, Circle(3)) == 1 && BySoftParModel.RuleSet(par, "star12", "O2", 5, Circle(3), P("n2", "inclusive", "area")) == 3
              && BySoftParModel.RuleSet(par, "star12", "N2", 5, Circle(12)) == 3 && BySoftParModel.RuleSet(par, "star12", "N2", 5, Slot()) == 3,
            "N1 vaikeväärtused: O2 oma reeglid (n2 valitav), ülempiir kaasa arvatud, läbimõõt pindalast");
        check(BySoftParModel.RuleSet(par, "star12", "N2", 5, Circle(12), legacy) == 0
              && BySoftParModel.RuleSet(par, "star12", "N2", 5, Circle(12), P("own", "inclusive", "bbox")) == 3
              && BySoftParModel.RuleSet(par, "star12", "O2", 5, Circle(11), P("n2", "exclusive", "bbox")) == 3
              && BySoftParModel.RuleSet(par, "star12", "O2", 5, Circle(11), legacy) == 0
              && BySoftParModel.RuleSet(par, "star12", "N2", 5, Outer(), legacy) == 0,
            "N1 RuleSet(…, p): vana käitumine valitav, välispiir alati S0");

        // Vana käitumine (own/exclusive/bbox) = 2.7.16 valem: sama aeg bitt-bitis nagu ilma variantideta arvutus (käsitsi valem)
        var holes = new[] { Circle(3), Circle(11), Circle(12), Slot() };
        var rOld = BySoftParModel.PartTime(par, legacy, "star12", "must_teras", "O2", 5, new List<ContourInfo> { Outer(), holes[0], holes[1], holes[2] })!;
        // O2 own, exclusive, bbox: Ø3 → S1 (0–5), Ø11 → S0 (≥ 10), Ø12 → S0
        check(rOld.SetCounts[0] == 3 && rOld.SetCounts[1] == 1 && rOld.SetCounts[3] == 0 && rOld.FallbackToS0 == 0,
            "N1 vana käitumine O2: Ø3 → S1, Ø11 ja Ø12 → S0 (ByFiber_O2, d < To, kast)");

        // Parameetrite normaliseerimine ja kehtivus
        var bad = new BySoftParParams { RuleO2Source = "xx", RuleUpperBound = "", RuleDiameter = "õ" };
        check(BySoftParParams.NormalizeO2Source("N2") == "n2" && BySoftParParams.NormalizeO2Source(" OWN ") == "own"
              && BySoftParParams.NormalizeO2Source("xx", "own") == "own" && BySoftParParams.NormalizeUpperBound("Inclusive") == "inclusive"
              && BySoftParParams.NormalizeUpperBound(null, "exclusive") == "exclusive" && BySoftParParams.NormalizeDiameter("AREA") == "area"
              && BySoftParParams.NormalizeDiameter("bbox") == "bbox" && bad.IsValid,
            "N1 par_model väärtuste normaliseerimine (tundmatu → vaikeväärtus); tundmatu väärtus ei tee mudelit kehtetuks");
        // tundmatu väärtus PartTime'is = vaikevariant, ei viska
        check(BySoftParModel.PartTime(par, bad, "star12", "must_teras", "N2", 5, new List<ContourInfo> { Outer(), Circle(3) }) != null,
            "N1 tundmatu variandi väärtus ei muuda PAR-allikat kehtetuks");

        // JSON: par_model.<masin> võtmed → BySoftParParams; puuduvad võtmed → koodi vaikeväärtused
        string cfg = Path.Combine(AppContext.BaseDirectory, "ConfigData");
        string shippedJson = File.ReadAllText(Path.Combine(cfg, "cut_time_calibration.json"));
        // tarnitud fail: mõlemal masinal on rule_* võtmed otse failis; vaikeväärtus = own / inclusive / area (komplekti kokkulangevus paraneb,
        // aja viga ei halvene). "n2" (O2 → ByFiber_N2) EI ole vaikeväärtus: par_model konstandid on sobitatud vana O2 komplektidega ja
        // O2 aja viga halveneb (ülevaatuse leid, FIBER1 O2 +1,1 pp) – see lukustab vaikeväärtuse, kuni O2 konstandid on ümber sobitatud.
        var shipped = CutTimeModel.Parse(shippedJson);
        var codeDefaults = new BySoftParParams();
        var shippedPm = JsonNode.Parse(shippedJson)!["par_model"]!.AsObject();
        check(shipped.ParModel.Count == 2
              && shipped.ParModel.Values.All(m => m.RuleO2Source == "own" && m.RuleUpperBound == "inclusive" && m.RuleDiameter == "area")
              && codeDefaults.RuleO2Source == "own" && codeDefaults.RuleUpperBound == "inclusive" && codeDefaults.RuleDiameter == "area"
              && BySoftParParams.NormalizeO2Source(null) == "own" && BySoftParParams.NormalizeO2Source("") == "own"
              && shippedPm.All(kv => kv.Value!["rule_o2_source"]!.GetValue<string>() == "own" && kv.Value!["rule_upper_bound"]!.GetValue<string>() == "inclusive"
                                     && kv.Value!["rule_diameter"]!.GetValue<string>() == "area"),
            "N1 tarnitud cut_time_calibration.json: par_model star12 ja fiiber sisaldavad rule_* võtmeid (own / inclusive / area = koodi vaikeväärtus; O2 allikas n2 ei ole vaikeväärtus)");
        var root = JsonNode.Parse(shippedJson)!.AsObject();
        var pm = root["par_model"]!.AsObject();
        pm["star12"]!.AsObject()["rule_o2_source"] = "n2";
        pm["star12"]!.AsObject()["rule_upper_bound"] = "exclusive";
        pm["star12"]!.AsObject()["rule_diameter"] = "bbox";
        pm["fiiber"]!.AsObject().Remove("rule_o2_source");
        pm["fiiber"]!.AsObject().Remove("rule_upper_bound");
        pm["fiiber"]!.AsObject().Remove("rule_diameter");
        var parsed = CutTimeModel.Parse(root.ToJsonString());
        var defaults = new BySoftParParams();
        check(parsed.ParModel["star12"] is { RuleO2Source: "n2", RuleUpperBound: "exclusive", RuleDiameter: "bbox" }
              && parsed.ParModel["fiiber"].RuleO2Source == defaults.RuleO2Source && parsed.ParModel["fiiber"].RuleUpperBound == defaults.RuleUpperBound
              && parsed.ParModel["fiiber"].RuleDiameter == defaults.RuleDiameter,
            "N1 par_model JSON: rule_* võtmed loetakse, puuduvad võtmed → koodi vaikeväärtus");
        pm["star12"]!.AsObject()["rule_diameter"] = "kuup";
        check(CutTimeModel.Parse(root.ToJsonString()).ParModel["star12"].RuleDiameter == defaults.RuleDiameter,
            "N1 par_model JSON: tundmatu väärtus → vaikeväärtus");

        // PricingService otsast otsani: tarnitud par_model (own / inclusive / area) vs sama fail rule_* vana käitumisega (own / exclusive / bbox)
        // vs sama fail O2 allikaga n2 (valitav, ei ole vaikeväärtus).
        // O2 detail 5 mm: välispiir + Ø3 + Ø11. own: ByFiber_O2 (Ø3 → S1, Ø11 ≥ 10 → S0); n2: mõlemad augud ByFiber_N2 järgi (2,5–12 → S3).
        // Tarnitud ja vana annavad sellel detailil sama komplektid (O2 reeglid), n2 erineb.
        {
            var pricingPar = Table();
            var calShipped = CutTimeModel.Parse(shippedJson);
            calShipped.Par = pricingPar;
            CutTimeCalibration WithRules(string o2, string bound, string diam)
            {
                var r = JsonNode.Parse(shippedJson)!.AsObject();
                foreach (var m in r["par_model"]!.AsObject())
                {
                    m.Value!["rule_o2_source"] = o2; m.Value["rule_upper_bound"] = bound; m.Value["rule_diameter"] = diam;
                }
                var c = CutTimeModel.Parse(r.ToJsonString());
                c.Par = pricingPar;
                return c;
            }
            var calOld = WithRules("own", "exclusive", "bbox");
            var calN2 = WithRules("n2", "inclusive", "area");
            var parFirst = new AppSettings { CutTimeSourceByMachine = new() { ["star12"] = new() { "bysoft_par", "rules" } } };
            var contours = new List<ContourInfo> { Outer(), Circle(3), Circle(11) };
            var material = new MaterialConfig { Key = "must_teras__S355 J2+N__5", Group = "must_teras", Mark = "S355 J2+N", ThicknessMm = 5, Density = 7.85 };
            CalcResult Calc(CutTimeCalibration c) => PricingService.Calculate(300, 200, 60000, 1000 + Math.PI * 14, 5, 3, 1, material, machinesForPricing["star12"], parFirst, rulesForPricing, c, "O2", null, contours);
            var e2eShipped = Calc(calShipped);
            var e2eOld = Calc(calOld);
            var e2eN2 = Calc(calN2);
            double expShipped = BySoftParModel.PartTime(pricingPar, calShipped.ParModel["star12"], "star12", "must_teras", "O2", 5, contours)!.TimeS;
            double expOld = BySoftParModel.PartTime(pricingPar, calOld.ParModel["star12"], "star12", "must_teras", "O2", 5, contours)!.TimeS;
            double expN2 = BySoftParModel.PartTime(pricingPar, calN2.ParModel["star12"], "star12", "must_teras", "O2", 5, contours)!.TimeS;
            check(e2eShipped.CutTimeSourceKind == CutTimeSourceKinds.BySoftPar && e2eOld.CutTimeSourceKind == CutTimeSourceKinds.BySoftPar
                  && e2eN2.CutTimeSourceKind == CutTimeSourceKinds.BySoftPar
                  && e2eShipped.CutTimeMin == Math.Round(expShipped / 60, 4) && e2eOld.CutTimeMin == Math.Round(expOld / 60, 4)
                  && e2eN2.CutTimeMin == Math.Round(expN2 / 60, 4)
                  && e2eShipped.CutTimeMin == e2eOld.CutTimeMin && e2eShipped.CutTimeMin != e2eN2.CutTimeMin
                  && e2eShipped.CutTimeSource.Contains("S0 × 2, S1 × 1") && e2eOld.CutTimeSource.Contains("S0 × 2, S1 × 1")
                  && e2eN2.CutTimeSource.Contains("S0 × 1, S3 × 2"),
                $"N1 PricingService O2: tarnitud par_model (own/inclusive/area) {e2eShipped.CutTimeMin} min [{e2eShipped.CutTimeSource}] = vana käitumine {e2eOld.CutTimeMin} min; " +
                $"valitav n2 {e2eN2.CutTimeMin} min [{e2eN2.CutTimeSource}]");
        }

        // Salvestus (Seadete „Salvesta kalibreering”) ei kaota rule_* võtmeid
        string dir = Path.Combine(Path.GetTempPath(), $"par-rule-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            foreach (var f in Directory.GetFiles(cfg, "*.json")) if (!f.EndsWith("bysoft_par.json")) File.Copy(f, Path.Combine(dir, Path.GetFileName(f)));
            pm["star12"]!.AsObject()["rule_diameter"] = "bbox";
            File.WriteAllText(Path.Combine(dir, "cut_time_calibration.json"), root.ToJsonString());
            var repo = new SettingsRepository(dir);
            var cal = (await repo.LoadCutTimeCalibrationAsync())!;
            cal.ParModel["star12"] = new BySoftParParams { KV = 1.1, ACorner = 5, AStart = 5, CPierce = 0.2, CContour = 0.3, CPart = 0.6 }; // Seadete vorm: uus objekt
            await repo.SaveCutTimeCalibrationAsync(cal);
            var again = JsonNode.Parse(File.ReadAllText(Path.Combine(dir, "cut_time_calibration.json")))!["par_model"]!["star12"]!.AsObject();
            check(again["k_v"]!.GetValue<double>() == 1.1 && again["rule_o2_source"]!.GetValue<string>() == "n2"
                  && again["rule_upper_bound"]!.GetValue<string>() == "exclusive" && again["rule_diameter"]!.GetValue<string>() == "bbox",
                "N1 salvestus: par_model muutus kirjutatakse, rule_* võtmed jäävad failis alles");
        }
        finally { Directory.Delete(dir, true); }
    }
}
