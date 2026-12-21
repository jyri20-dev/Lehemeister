using System.Globalization;
using System.Text.Json;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Infrastructure.Persistence;

/// <summary>
/// 2.7.16 TRUMPF „boost” masinavõtmed (ltt_model, ltt_class_mode, ltt_table_source, ltt_variant_rules, ltt_boost): tarnitud
/// machines.json (disc/laser1/gaas boost, star12/fiiber calculate, laser1 lst, validaator puhas), võtmete edasi-tagasi kõigi
/// ltt_boost väljadega, puuduvad võtmed = 2.7.15, validaatori piirid (vahemikust väljas = üks viga, tundmatu mudel = hoiatus,
/// vigane regex = viga), Masinad lehe salvestus säilitab võtmed, CreateFromTemplate sügavkoopia.
/// </summary>
public static class BoostKeysTests
{
    public static void Run(Action<bool, string> check, string tempRoot)
    {
        string dir = Path.Combine(tempRoot, "boost_keys");
        Directory.CreateDirectory(dir);

        // ── Tarnitud machines.json ────────────────────────────────────────────
        string shippedDir = Path.Combine(AppContext.BaseDirectory, "ConfigData");
        var shipped = new SettingsRepository(shippedDir).LoadMachinesAsync().GetAwaiter().GetResult().ToDictionary(m => m.Id);
        check(shipped["disc"].LttModel == LttModels.Boost && shipped["laser1"].LttModel == LttModels.Boost && shipped["gaas"].LttModel == LttModels.Boost
              && shipped["star12"].LttModel == LttModels.Calculate && shipped["fiiber"].LttModel == LttModels.Calculate,
            "tarnitud machines.json: disc/laser1/gaas ltt_model boost, star12/fiiber calculate");
        check(shipped["disc"].LttClassMode == LttClassModes.Size && shipped["laser1"].LttClassMode == LttClassModes.Size && shipped["gaas"].LttClassMode == LttClassModes.Size
              && shipped["star12"].LttClassMode == LttClassModes.RulesArea && shipped["fiiber"].LttClassMode == LttClassModes.RulesArea
              && shipped["laser1"].LttTableSource == LttTableSources.Lst && shipped.Values.Where(m => m.Id != "laser1").All(m => m.LttTableSource == LttTableSources.Rpt),
            "tarnitud machines.json: klass size (boost) / rules_area (calculate), laser1 ltt_table_source lst, teised rpt");
        check(shipped["disc"].LttVariantRules.Count > 0 && shipped["laser1"].LttVariantRules.Count > 0 && shipped["gaas"].LttVariantRules.Count == 0
              && shipped["star12"].LttVariantRules.Count == 0 && shipped["fiiber"].LttVariantRules.Count == 0
              && shipped.Values.SelectMany(m => m.LttVariantRules).All(r => LttVariantRule.TryRegex(r.Match) != null && r.MinMm <= r.MaxMm),
            "tarnitud machines.json: variandi reeglid disc/laser1-l (kehtivad regexid), gaas/star12/fiiber []");
        check(shipped["disc"].LttBoost.CornerAccel > 1.8 && shipped["laser1"].LttBoost.CornerAccel > 1.8 && shipped["gaas"].LttBoost.CornerAccel > 0
              && shipped.Values.All(m => m.LttBoost.KkSizeFactor == 1.0 && m.LttBoost.MkSizeFactor == 0 && m.LttBoost.FeedFactor == 1.0)
              && shipped["star12"].LttBoost.CornerAccel == LttBoostParams.DefaultCornerAccel && shipped["fiiber"].LttBoost.ContourS == LttBoostParams.DefaultContourS,
            $"tarnitud ltt_boost: disc a {Inv(shipped["disc"].LttBoost.CornerAccel)} c_k {Inv(shipped["disc"].LttBoost.ContourS)}, laser1 a {Inv(shipped["laser1"].LttBoost.CornerAccel)} c_k {Inv(shipped["laser1"].LttBoost.ContourS)}, gaas a {Inv(shipped["gaas"].LttBoost.CornerAccel)} c_k {Inv(shipped["gaas"].LttBoost.ContourS)}; KK 1,0·t, MK väljas; star12/fiiber koodi vaikeväärtused");
        check(shipped["disc"].LttCornerCycleS == 0.138 && shipped["fiiber"].LttCornerCycleS == 0.138 && shipped["gaas"].LttCornerCycleS == 0.147
              && shipped["laser1"].LttCornerCycleS == 0.09 && shipped["star12"].LttCornerCycleS == 0.09 && shipped.Values.All(m => m.LttCornerModel == LttCornerModels.Stop),
            "tarnitud ltt_corner_cycle_s: disc/fiiber 0,138, gaas 0,147, laser1/star12 0,09 (andmeparandus; nurgamudel stop)");
        string shippedText = File.ReadAllText(Path.Combine(shippedDir, "machines.json"));
        var shippedIssues = ConfigValidator.ValidateMachinesJson(shippedText);
        check(shippedIssues.Count == 0 && new[] { "\"ltt_model\"", "\"ltt_class_mode\"", "\"ltt_table_source\"", "\"ltt_variant_rules\"", "\"ltt_boost\"" }
                  .All(k => System.Text.RegularExpressions.Regex.Matches(shippedText, k).Count == 5),
            "tarnitud machines.json: uued võtmed igal viiel masinal, validaator ilma vigade ja hoiatusteta: " + string.Join(" | ", shippedIssues));

        // ── Edasi-tagasi kõigi ltt_boost väljadega ────────────────────────────
        var full = new MachineConfig
        {
            Id = "x", Name = "X", LttGroup = "TC41", LttPowerW = 8000, LttModel = LttModels.Boost, LttClassMode = LttClassModes.RulesArea, LttTableSource = LttTableSources.Lst,
            LttVariantRules = new()
            {
                new LttVariantRule { Match = "^(ST|SS|AL)", Gas = "", MinMm = 0, MaxMm = 999, Score = 10, Note = "eelistus õäöü" },
                new LttVariantRule { Match = "-O2B0", Gas = "O2", MinMm = 10, MaxMm = 25, Score = -2.5, Note = "" },
            },
            LttBoost = new LttBoostParams
            {
                CornerAccel = 16.6, StartAccel = 9.5, CornerS = 0.013, ContourS = 0.41, FeedFactor = 1.02, PierceFactor = 1.39, LeadInFactor = 0.78, RapidMMin = 105,
                KkSizeFactor = 0.8, MkSizeFactor = 2.5, CornerCoolFactor = 1.38, RowAccelMaterials = new() { "AlMg3", "Cu" },
                KkSizeTable = new() { new LttKkSizeEntry { Material = "1.4301", MinMm = 12, MaxMm = 15, K = 3.0 }, new LttKkSizeEntry { Material = "AlMg3", MinMm = 5, MaxMm = 10, K = 2.7 } },
                PierceFallback = new() { new LttPierceFallbackEntry { Gas = "O2", MinMm = 18, MaxMm = 22, S = 1.9 }, new LttPierceFallbackEntry { Gas = "N2", MinMm = 22, MaxMm = 999, S = 3.5 } },
            },
        };
        string json = SettingsRepository.SerializeMachines(new[] { full });
        File.WriteAllText(Path.Combine(dir, "machines.json"), json);
        var back = new SettingsRepository(dir).LoadMachinesAsync().GetAwaiter().GetResult().Single();
        var bb = back.LttBoost;
        check(back.LttModel == LttModels.Boost && back.LttClassMode == LttClassModes.RulesArea && back.LttTableSource == LttTableSources.Lst
              && LttBoostParams.NumberRanges.All(r => bb.Get(r.Key) == full.LttBoost.Get(r.Key))
              && bb.RowAccelMaterials.SequenceEqual(new[] { "AlMg3", "Cu" })
              && bb.KkSizeTable.Count == 2 && bb.KkSizeTable[1].Material == "AlMg3" && bb.KkSizeTable[1].MinMm == 5 && bb.KkSizeTable[1].MaxMm == 10 && bb.KkSizeTable[1].K == 2.7
              && bb.PierceFallback.Count == 2 && bb.PierceFallback[0].Gas == "O2" && bb.PierceFallback[0].S == 1.9 && bb.PierceFallback[1].MaxMm == 999
              && back.LttVariantRules.Count == 2 && back.LttVariantRules[0].Note == "eelistus õäöü" && back.LttVariantRules[1].Gas == "O2" && back.LttVariantRules[1].Score == -2.5
              && back.LttVariantRules[1].MinMm == 10 && back.LttVariantRules[1].MaxMm == 25,
            "edasi-tagasi: SerializeMachines → LoadMachinesAsync – kõik 11 ltt_boost arvu, kk_size_table, pierce_fallback, row_accel_materials, reeglid");
        check(SettingsRepository.SerializeMachines(new[] { back }) == json && ConfigValidator.ValidateMachinesJson(json).Count == 0
              && json.Contains("\"ltt_boost\": {") && json.Contains("\"corner_accel\": 16.6") && json.Contains("\"row_accel_materials\": [") && json.Contains("\"ltt_variant_rules\": ["),
            "edasi-tagasi: teine serialiseerimine identne, validaator puhas, kõik võtmed kirjutatud");
        using (var doc = JsonDocument.Parse(json))
        {
            var b = doc.RootElement[0].GetProperty("ltt_boost");
            check(LttBoostParams.Keys.All(k => b.TryGetProperty(k, out _)) && b.EnumerateObject().Count() == LttBoostParams.Keys.Length,
                $"edasi-tagasi: ltt_boost objektis kõik {LttBoostParams.Keys.Length} võtit");
        }

        // ── Puuduvad võtmed = 2.7.15 ───────────────────────────────────────────
        File.WriteAllText(Path.Combine(dir, "machines.json"), """[{"id":"a","name":"A","ltt_group":"TC41","ltt_power_w":8000},{"id":"b","name":"B","ltt_model":"boost"}]""");
        var bare = new SettingsRepository(dir).LoadMachinesAsync().GetAwaiter().GetResult().ToList();
        check(bare[0].LttModel == LttModels.Calculate && bare[0].LttClassMode == LttClassModes.RulesArea && bare[0].LttTableSource == LttTableSources.Rpt
              && bare[0].LttVariantRules.Count == 0 && bare[0].LttBoost.CornerAccel == 12.0 && bare[0].LttBoost.ContourS == 0.4 && bare[0].LttBoost.KkSizeFactor == 1.0
              && bare[0].LttBoost.PierceFallback.Count == 0 && bare[0].LttBoost.KkSizeTable.Count == 0 && bare[0].LttBoost.RowAccelMaterials.Count == 0
              && bare[1].LttModel == LttModels.Boost && bare[1].LttClassMode == LttClassModes.Size,
            "puuduvad võtmed: calculate / rules_area / rpt / tühjad reeglid / koodi vaikeväärtused; boost ilma ltt_class_mode-ta → size");
        // Klassireegel määramata = mudeli järgi ka koodis (vaikeväärtus pole kinnistatud rules_area): uus eksemplar, hiljem
        // boost-iks muudetud võtmeta masin; selgelt seatud väärtus jääb, tühi/tundmatu → mudeli vaikeväärtus.
        var noKey = bare[0];
        noKey.LttModel = LttModels.Boost;
        var explicitRa = new MachineConfig { LttModel = LttModels.Boost, LttClassMode = LttClassModes.RulesArea };
        var explicitSize = new MachineConfig { LttClassMode = " Size " };
        check(new MachineConfig().LttClassMode == LttClassModes.RulesArea && new MachineConfig { LttModel = LttModels.Boost }.LttClassMode == LttClassModes.Size
              && noKey.LttClassMode == LttClassModes.Size && explicitRa.LttClassMode == LttClassModes.RulesArea && explicitSize.LttClassMode == LttClassModes.Size
              && new MachineConfig { LttModel = LttModels.Boost, LttClassMode = "pindala" }.LttClassMode == LttClassModes.Size
              && new MachineConfig { LttModel = LttModels.Boost, LttClassMode = null! }.LttClassMode == LttClassModes.Size
              && SettingsRepository.SerializeMachines(new[] { new MachineConfig { Id = "c", Name = "C", LttModel = LttModels.Boost } }).Contains("\"ltt_class_mode\": \"size\""),
            "LttClassMode määramata: new MachineConfig() → rules_area, { LttModel = boost } → size, võtmeta masin boost-iks → size; seatud rules_area/size jääb; salvestus kirjutab size");
        // Leebe laadimine: tundmatu väärtus → vaikeväärtus, vale tüüp → vaikeväärtus (validaator märgib).
        File.WriteAllText(Path.Combine(dir, "machines.json"), """[{"id":"a","name":"A","ltt_model":"turbo","ltt_class_mode":"x","ltt_table_source":5,"ltt_variant_rules":"^ST","ltt_boost":{"corner_accel":"abc","contour_s":0.3,"kk_size_table":{}}}]""");
        var lenient = new SettingsRepository(dir).LoadMachinesAsync().GetAwaiter().GetResult().Single();
        check(lenient.LttModel == LttModels.Calculate && lenient.LttClassMode == LttClassModes.RulesArea && lenient.LttTableSource == LttTableSources.Rpt
              && lenient.LttVariantRules.Count == 0 && lenient.LttBoost.CornerAccel == 12.0 && lenient.LttBoost.ContourS == 0.3 && lenient.LttBoost.KkSizeTable.Count == 0,
            "leebe laadimine: tundmatud väärtused ja vale tüüp → vaikeväärtused, kehtiv väli (contour_s 0,3) jääb");

        // ── Validaatori piirid ──────────────────────────────────────────────────
        List<ValidationIssue> V(string machineJson) => ConfigValidator.ValidateMachinesJson($"[{{\"id\":\"v\",\"name\":\"V\",{machineJson}}}]");
        foreach (var (key, min, max, _) in LttBoostParams.NumberRanges)
        {
            double below = min - (min == 0 ? 0.001 : Math.Max(0.001, min * 0.01)), above = max + 0.001;
            var lo = V($"\"ltt_boost\":{{\"{key}\":{below.ToString(CultureInfo.InvariantCulture)}}}");
            var hi = V($"\"ltt_boost\":{{\"{key}\":{above.ToString(CultureInfo.InvariantCulture)}}}");
            var okMin = V($"\"ltt_boost\":{{\"{key}\":{min.ToString(CultureInfo.InvariantCulture)}}}");
            var okMax = V($"\"ltt_boost\":{{\"{key}\":{max.ToString(CultureInfo.InvariantCulture)}}}");
            check(lo.Count == 1 && lo[0].Severity == Severity.Error && lo[0].Message.Contains(key) && hi.Count == 1 && hi[0].Severity == Severity.Error
                  && okMin.Count == 0 && okMax.Count == 0,
                $"validaator: ltt_boost.{key} {Inv(below)} / {Inv(above)} → üks viga; servad {Inv(min)} ja {Inv(max)} lubatud");
        }
        var kkLo = V("\"ltt_boost\":{\"kk_size_table\":[{\"material\":\"1.4301\",\"min_mm\":1,\"max_mm\":2,\"k\":10.5}]}");
        var kkMinMax = V("\"ltt_boost\":{\"kk_size_table\":[{\"material\":\"1.4301\",\"min_mm\":16,\"max_mm\":12,\"k\":3}]}");
        var pfHi = V("\"ltt_boost\":{\"pierce_fallback\":[{\"gas\":\"O2\",\"min_mm\":18,\"max_mm\":22,\"s\":60.5}]}");
        var pfOk = V("\"ltt_boost\":{\"pierce_fallback\":[{\"gas\":\"O2\",\"min_mm\":18,\"max_mm\":22,\"s\":60}],\"kk_size_table\":[{\"material\":\"AlMg3\",\"min_mm\":5,\"max_mm\":5,\"k\":0}]}");
        var raBad = V("\"ltt_boost\":{\"row_accel_materials\":[\"AlMg3\",3]}");
        check(kkLo.Count == 1 && kkLo[0].Severity == Severity.Error && kkMinMax.Count == 1 && kkMinMax[0].Severity == Severity.Error && kkMinMax[0].Message.Contains("min_mm")
              && pfHi.Count == 1 && pfHi[0].Severity == Severity.Error && pfOk.Count == 0 && raBad.Count == 1 && raBad[0].Severity == Severity.Error,
            "validaator: kk_size_table k 10,5 / min > max, pierce_fallback s 60,5, row_accel_materials mitte-tekst → viga; servad lubatud");
        var typeErr = V("\"ltt_boost\":{\"corner_accel\":\"16,6\"}");
        var notObj = V("\"ltt_boost\":[1,2]");
        var unknownKey = V("\"ltt_boost\":{\"corner_acel\":16.6}");
        check(typeErr.Count == 1 && typeErr[0].Severity == Severity.Error && notObj.Count == 1 && notObj[0].Severity == Severity.Error
              && unknownKey.Count == 1 && unknownKey[0].Severity == Severity.Warning && unknownKey[0].Message.Contains("corner_acel"),
            "validaator: tekst arvu asemel / ltt_boost mitte-objekt → viga; tundmatu ltt_boost võti (kirjaviga) → hoiatus");
        var model = V("\"ltt_model\":\"turbo\"");
        var cls = V("\"ltt_model\":\"boost\",\"ltt_class_mode\":\"pindala\"");
        var src = V("\"ltt_table_source\":\"xlsx\"");
        var modelNum = V("\"ltt_model\":1");
        check(model.Count == 1 && model[0].Severity == Severity.Warning && model[0].Message.Contains("\"calculate\"")
              && cls.Count == 1 && cls[0].Severity == Severity.Warning && cls[0].Message.Contains("\"size\"")
              && src.Count == 1 && src[0].Severity == Severity.Warning && modelNum.Count == 1 && modelNum[0].Severity == Severity.Warning
              && V("\"ltt_model\":\"Boost\",\"ltt_class_mode\":\"SIZE\",\"ltt_table_source\":\"LST\"").Count == 0,
            "validaator: tundmatu ltt_model / ltt_class_mode / ltt_table_source → hoiatus ja vaikeväärtus; suurtähed lubatud");
        var badRegex = V("\"ltt_variant_rules\":[{\"match\":\"^(ST\",\"score\":10}]");
        var ruleMinMax = V("\"ltt_variant_rules\":[{\"match\":\"^ST\",\"min_mm\":20,\"max_mm\":10,\"score\":10}]");
        var ruleScore = V("\"ltt_variant_rules\":[{\"match\":\"^ST\",\"score\":\"10\"}]");
        var rulesNotArray = V("\"ltt_variant_rules\":{\"match\":\"^ST\"}");
        var rulesOk = V("\"ltt_variant_rules\":[{\"match\":\"^(ST|SS|AL)\",\"gas\":\"\",\"min_mm\":0,\"max_mm\":999,\"score\":10,\"note\":\"x\"},{\"match\":\"MD5.*-N2\",\"score\":-5}]");
        check(badRegex.Count == 1 && badRegex[0].Severity == Severity.Error && badRegex[0].Message.Contains("regulaaravaldis")
              && ruleMinMax.Count == 1 && ruleMinMax[0].Severity == Severity.Error && ruleScore.Count == 1 && ruleScore[0].Severity == Severity.Error
              && rulesNotArray.Count == 1 && rulesNotArray[0].Severity == Severity.Error && rulesOk.Count == 0,
            "validaator: ltt_variant_rules vigane regex / min_mm > max_mm / score tekstina / mitte-massiiv → viga; korrektsed reeglid puhtad");

        // ── Masinad lehe salvestus: sama MachineConfig eksemplar → uued väljad säilivad ──
        File.Copy(Path.Combine(shippedDir, "machines.json"), Path.Combine(dir, "machines.json"), true);
        var repo = new SettingsRepository(dir);
        var list = repo.LoadMachinesAsync().GetAwaiter().GetResult().ToList();
        var disc = list.Single(m => m.Id == "disc");
        disc.HourlyRate += 1;                       // Masinad lehel muudetakse vana välja
        disc.LttBoost.CornerAccel = 20;             // ja uut välja (laine 2 Seaded)
        repo.SaveMachinesAsync(list).GetAwaiter().GetResult();
        var saved = repo.LoadMachinesAsync().GetAwaiter().GetResult().ToDictionary(m => m.Id);
        check(saved["disc"].HourlyRate == disc.HourlyRate && saved["disc"].LttBoost.CornerAccel == 20 && saved["disc"].LttModel == LttModels.Boost
              && saved["disc"].LttVariantRules.Count == shipped["disc"].LttVariantRules.Count && saved["laser1"].LttTableSource == LttTableSources.Lst
              && saved["laser1"].LttBoost.ContourS == shipped["laser1"].LttBoost.ContourS && saved["star12"].LttModel == LttModels.Calculate
              && ConfigValidator.ValidateMachinesJson(File.ReadAllText(Path.Combine(dir, "machines.json"))).Count == 0,
            "Masinad lehe salvestus (SaveMachinesAsync sama eksemplariga): boost-võtmed säilivad, muudetud väärtus salvestub");

        // ── CreateFromTemplate: uued väljad sügavkoopiana ─────────────────────
        var template = saved["laser1"];
        template.LttCornerModel = LttCornerModels.Cycle; template.LttCornerCycleS = 0.11; template.LttLeadIn = true; template.LttOptionPcs = false;
        var copy = MachineCatalog.CreateFromTemplate("Laser 2", template, saved.Values.ToList());
        check(copy.LttModel == template.LttModel && copy.LttClassMode == template.LttClassMode && copy.LttTableSource == template.LttTableSource
              && copy.LttVariantRules.Count == template.LttVariantRules.Count && copy.LttVariantRules[0].Match == template.LttVariantRules[0].Match
              && LttBoostParams.NumberRanges.All(r => copy.LttBoost.Get(r.Key) == template.LttBoost.Get(r.Key))
              && copy.LttCornerModel == LttCornerModels.Cycle && copy.LttCornerCycleS == 0.11 && copy.LttLeadIn && !copy.LttOptionPcs
              && !ReferenceEquals(copy.LttBoost, template.LttBoost) && !ReferenceEquals(copy.LttVariantRules, template.LttVariantRules),
            "CreateFromTemplate: ltt_model/class/source, reeglid, ltt_boost ja nurgamudel/tsükkel/pealesõit/PCS kopeeritakse");
        double before = template.LttBoost.CornerAccel;
        int beforeFallback = template.LttBoost.PierceFallback.Count;
        string beforeMatch = template.LttVariantRules[0].Match;
        copy.LttBoost.CornerAccel = 99; copy.LttBoost.PierceFallback.Add(new LttPierceFallbackEntry { Gas = "O2", S = 1 });
        copy.LttVariantRules[0].Match = "^XX"; copy.LttVariantRules.Add(new LttVariantRule { Match = "^YY" });
        check(template.LttBoost.CornerAccel == before && template.LttBoost.PierceFallback.Count == beforeFallback && template.LttVariantRules[0].Match == beforeMatch
              && template.LttVariantRules.Count == copy.LttVariantRules.Count - 1,
            "CreateFromTemplate: muudatus koopias ei muuda malli (sügavkoopia)");
    }

    private static string Inv(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
}
