using System.Text.Json;
using System.Text.Json.Nodes;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Infrastructure.Persistence;
using FinestSteelCalculator.Infrastructure.Services;

/// <summary>
/// 2.7.16 settings.json võtmed (h): 8 uut võtit edasi-tagasi, puuduvad → koodi vaikeväärtused, validaator, atomaarne salvestus;
/// tarnitud settings.json; kalibreerimistabeli salvestus (i).
/// </summary>
internal static class SettingsKeysTests
{
    public static readonly string[] NewKeys =
    {
        "cut_time_source_by_machine", "low_accuracy_mdape_pct", "bysoft_par_folders", "bysoft_rule_folder", "bysoft_par_cache_path",
        "lst_import_folders", "total_time_in_price", "config_version",
    };

    public static async Task Run(Action<bool, string> check)
    {
        string configDir = Path.Combine(AppContext.BaseDirectory, "ConfigData");
        string dir = Path.Combine(Path.GetTempPath(), "cuttime-settings-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var repo = new SettingsRepository(dir);
            string path = Path.Combine(dir, "settings.json");

            // ── Puuduvad võtmed → koodi vaikeväärtused (= 2.7.15) ──────────────────
            File.WriteAllText(path, "{ \"theme\": \"dark\" }");
            var def = await repo.LoadSettingsAsync();
            check(def.CutTimeSourceByMachine.Count == 0 && def.LowAccuracyMdapePct == 25 && def.BySoftParFolders.Count == 0 && def.BySoftRuleFolder == ""
                  && def.BySoftParCachePath == "" && def.LstImportFolders.Count == 0 && !def.TotalTimeInPrice && def.ConfigVersion == ""
                  && new AppSettings().CutTimeSourceByMachine.Count == 0 && new AppSettings().LowAccuracyMdapePct == 25,
                "(h) puuduvad võtmed → koodi vaikeväärtused (tühjad sõnastikud, 25, \"\", false)");

            // ── 8 võtit edasi-tagasi (SerializeSettings → LoadSettingsAsync) ────────
            var s = new AppSettings
            {
                CutTimeSourceByMachine = new() { ["star12"] = new() { "calibration", "bysoft_par", "rules" }, ["disc"] = new() { "ltt", "calibration", "rules" } },
                LowAccuracyMdapePct = 30.5,
                BySoftParFolders = new() { ["star12"] = @"\\192.168.0.5\Data\Bystronic\X", ["fiiber"] = @"C:\PAR\Ü" },
                BySoftRuleFolder = @"\\192.168.0.5\Data\Bystronic\BystronicData\BySoft7\System\CuttingRuleSets",
                BySoftParCachePath = @"D:\vahemälu\bysoft_par.json",
                LstImportFolders = new() { ["disc"] = @"\\192.168.0.5\Data\TruTopsFiiber" },
                TotalTimeInPrice = true,
                ConfigVersion = "2.7.16",
            };
            string json = SettingsRepository.SerializeSettings(s);
            File.WriteAllText(path, json);
            var back = await repo.LoadSettingsAsync();
            using (var doc = JsonDocument.Parse(json))
                check(NewKeys.All(k => doc.RootElement.TryGetProperty(k, out _)) && json.Contains(@"C:\\PAR\\Ü"),
                    "(h) eksport kirjutab kõik 8 võtit (eesti tähed tähtedena)");
            check(back.CutTimeSourceByMachine["STAR12"].SequenceEqual(new[] { "calibration", "bysoft_par", "rules" }) && back.CutTimeSourceByMachine.Count == 2
                  && back.LowAccuracyMdapePct == 30.5 && back.BySoftParFolders["fiiber"] == @"C:\PAR\Ü" && back.BySoftParFolders.Count == 2
                  && back.BySoftRuleFolder == s.BySoftRuleFolder && back.BySoftParCachePath == s.BySoftParCachePath
                  && back.LstImportFolders["disc"] == s.LstImportFolders["disc"] && back.TotalTimeInPrice && back.ConfigVersion == "2.7.16",
                "(h) 8 võtit edasi-tagasi (SerializeSettings → LoadSettingsAsync), masina id tõstutundetult");
            using (var doc = JsonDocument.Parse(SettingsRepository.SerializeSettings(new AppSettings())))
            {
                var r = doc.RootElement;
                check(NewKeys.All(k => r.TryGetProperty(k, out _)) && r.GetProperty("cut_time_source_by_machine").ValueKind == JsonValueKind.Object
                      && !r.GetProperty("cut_time_source_by_machine").EnumerateObject().Any() && r.GetProperty("bysoft_par_folders").ValueKind == JsonValueKind.Object
                      && r.GetProperty("lst_import_folders").ValueKind == JsonValueKind.Object && r.GetProperty("low_accuracy_mdape_pct").GetDouble() == 25
                      && r.GetProperty("total_time_in_price").ValueKind == JsonValueKind.False && r.GetProperty("config_version").GetString() == "",
                    "(h) vaikeseaded: kõik 8 võtit kirjutatakse alati, ka tühjad sõnastikud");
            }

            // ── Validaator ────────────────────────────────────────────────────
            var bad = ConfigValidator.ValidateSettingsJson("""
{ "cut_time_source_by_machine": { "star12": ["calibration", "bysoft", "rules"], "disc": "ltt" }, "low_accuracy_mdape_pct": 500,
  "bysoft_par_folders": { "star12": 5 }, "total_time_in_price": "jah", "config_version": 2716 }
""");
            check(bad.Any(i => i.Severity == Severity.Warning && i.Message.Contains("tundmatu allikas \"bysoft\""))
                  && bad.Any(i => i.Message.Contains("cut_time_source_by_machine.disc") && i.Message.Contains("massiiv"))
                  && bad.Any(i => i.Message.Contains("low_accuracy_mdape_pct") && i.Message.Contains("1–200"))
                  && bad.Any(i => i.Message.Contains("bysoft_par_folders.star12")) && bad.Any(i => i.Message.Contains("total_time_in_price"))
                  && bad.Any(i => i.Message.Contains("config_version")) && !ConfigFileExchange.HasErrors(bad),
                $"(h) validaator: tundmatu järjekorra sõne, vale kuju, lävi väljas ja vale tüüp → hoiatused (mitte vead): {bad.Count}");
            var shippedIssues = ConfigValidator.ValidateSettingsJson(File.ReadAllText(Path.Combine(configDir, "settings.json")));
            var okIssues = ConfigValidator.ValidateSettingsJson(json);
            check(shippedIssues.Count == 0 && okIssues.Count == 0, "(h) validaator: tarnitud ja eksporditud settings.json ilma hoiatusteta");

            // ── SaveSettingsAsync atomaarne; tundmatud võtmed alles ──────────────────
            File.WriteAllText(path, "{ \"tundmatu_voti\": { \"a\": [1, 2] }, \"monitor_api_host\": \"192.168.1.1\", \"theme\": \"dark\" }");
            await repo.SaveSettingsAsync(new AppSettings { ConfigVersion = "2.7.16", LowAccuracyMdapePct = 20 });
            string saved = File.ReadAllText(path);
            using (var doc = JsonDocument.Parse(saved))
            {
                var r = doc.RootElement;
                check(!File.Exists(path + ".tmp") && Directory.GetFiles(dir, "*.tmp").Length == 0
                      && r.GetProperty("tundmatu_voti").GetProperty("a").GetArrayLength() == 2 && r.GetProperty("monitor_api_host").GetString() == "192.168.1.1"
                      && r.GetProperty("config_version").GetString() == "2.7.16" && r.GetProperty("low_accuracy_mdape_pct").GetDouble() == 20
                      && NewKeys.All(k => r.TryGetProperty(k, out _)),
                    "(h) SaveSettingsAsync atomaarne: ajutist faili ei jää, tundmatud võtmed alles, uued võtmed kirjutatud");
            }

            // ── Tarnitud settings.json ──────────────────────────────────────────
            var shippedRepo = new SettingsRepository(configDir);
            var sh = await shippedRepo.LoadSettingsAsync();
            check(sh.CutTimeSourceByMachine.Count == 5
                  && sh.CutTimeSourceByMachine["star12"].SequenceEqual(new[] { "calibration", "bysoft_par", "rules" })
                  && sh.CutTimeSourceByMachine["fiiber"].SequenceEqual(new[] { "calibration", "bysoft_par", "rules" })
                  && new[] { "disc", "laser1", "gaas" }.All(m => sh.CutTimeSourceByMachine[m].SequenceEqual(new[] { "ltt", "calibration", "rules" }))
                  && sh.LowAccuracyMdapePct == 25 && sh.BySoftParFolders["star12"].EndsWith(@"\ByStarFiber6225_L605_12000_SSC2_20190913")
                  && sh.BySoftParFolders["fiiber"].EndsWith(@"\ByLaser_6000_Fiber\L300\BIMO2\ByStar_Fiber_3015")
                  && sh.BySoftRuleFolder == @"\\192.168.0.5\Data\Bystronic\BystronicData\BySoft7\System\CuttingRuleSets" && sh.BySoftParCachePath == ""
                  && sh.LstImportFolders["disc"] == @"\\192.168.0.5\Data\TruTopsFiiber" && sh.LstImportFolders["laser1"] == @"\\192.168.0.5\Data\Laser1"
                  && !sh.TotalTimeInPrice && sh.ConfigVersion == "2.7.29" && sh.CutTimeSource == CutTimeSources.Auto,
                "tarnitud settings.json: star12/fiiber calibration → bysoft_par → rules, disc/laser1/gaas ltt → calibration → rules, kaustad, 25 %, config_version 2.7.29 (2.7.17 lisas jõudluse võtmed)");

            // ── (i) SaveCutTimeCalibrationAsync ─────────────────────────────────────
            string calPath = Path.Combine(dir, "cut_time_calibration.json");
            File.Copy(Path.Combine(configDir, "cut_time_calibration.json"), calPath);
            string original = File.ReadAllText(calPath);
            var cal = (await repo.LoadCutTimeCalibrationAsync())!;
            var order = cal.Entries.Select(e => (e.MachineId, e.Family, e.Gas, e.ThicknessMm)).ToList();
            await repo.SaveCutTimeCalibrationAsync(cal);
            string same = File.ReadAllText(calPath);
            check(JsonNode.DeepEquals(JsonNode.Parse(original), JsonNode.Parse(same)) && Directory.GetFiles(dir, "cut_time_calibration.json.backup_*").Length == 1
                  && same.Contains("\"thickness_mm\": 2.0") && cal.Fingerprint == CutTimeModel.Parse(same).Fingerprint,
                "(i) muutmata edasi-tagasi: JSON sisult identne (tundmatud võtmed, arvukuju 2.0), varukoopia tekib, sõrmejälg uueneb");
            var fibEntry = cal.Entries.First(e => e.MachineId == "fiiber" && e.Family == "roostevaba" && e.ThicknessMm == 2);
            fibEntry.Disabled = true;
            cal.Entries.First(e => e.MachineId == "star12").CutSpeedMmMin = 12345;
            cal.ParModel["fiiber"].CPart = 0.2;
            cal.ParAccuracy.RemoveAt(0);
            await Task.Delay(1100); // varukoopia nimes on sekundid
            await repo.SaveCutTimeCalibrationAsync(cal);
            var reread = (await repo.LoadCutTimeCalibrationAsync())!;
            var root = JsonNode.Parse(File.ReadAllText(calPath))!.AsObject();
            var firstStar = root["entries"]!.AsArray()[0]!.AsObject();
            check(reread.Entries.Select(e => (e.MachineId, e.Family, e.Gas, e.ThicknessMm)).SequenceEqual(order)
                  && reread.Entries.Single(e => e.MachineId == "fiiber" && e.Family == "roostevaba" && e.ThicknessMm == 2).Disabled
                  && reread.Entries.Count(e => e.Disabled) == 1 && reread.Entries.First(e => e.MachineId == "star12").CutSpeedMmMin == 12345
                  && reread.ParModel["fiiber"].CPart == 0.2 && reread.ParAccuracy.Count == cal.ParAccuracy.Count
                  && firstStar.ContainsKey("bysoft_codes") && firstStar.ContainsKey("fit_mdape_pct") && root.ContainsKey("bysoft_material_map")
                  && root.ContainsKey("uncalibrated_strata") && root.ContainsKey("par_model_source") && !firstStar.ContainsKey("disabled")
                  && Directory.GetFiles(dir, "cut_time_calibration.json.backup_*").Length == 2 && !File.Exists(calPath + ".tmp"),
                "(i) muudetud salvestus: kirjete järjekord ja tundmatud võtmed alles, disabled/kiirus/par_model muutus loetakse tagasi, 2. varukoopia");

            // Vigane või puuduv alusfail: material_rules ja ülemine provenance tulevad mudelist (perekonnad leitakse ka pärast laadimist).
            var mats = new[] { ("must_teras", "S355 J2+N", "must_teras"), ("roostevaba", "EN1.4301 2B", "roostevaba"),
                ("alumiinium", "AW5754 H111", "alumiinium"), ("eri", "DX51D+Z275", "tsingitud"), ("roostevaba", "Kumm (kliendi materjal)", "") };
            bool FamiliesOk(CutTimeCalibration c) => mats.All(m => CutTimeModel.ResolveFamily(c, new MaterialConfig { Group = m.Item1, Mark = m.Item2, ThicknessMm = 5 }) == m.Item3);
            File.WriteAllText(calPath, "{ \"entries\": [ { \"machine_id\": ");
            await repo.SaveCutTimeCalibrationAsync(reread);
            var fromBroken = (await repo.LoadCutTimeCalibrationAsync())!;
            File.Delete(calPath);
            await repo.SaveCutTimeCalibrationAsync(reread);
            var fromMissing = (await repo.LoadCutTimeCalibrationAsync())!;
            check(FamiliesOk(reread) && FamiliesOk(fromBroken) && FamiliesOk(fromMissing)
                  && fromBroken.MaterialRules.Count == reread.MaterialRules.Count && fromBroken.Entries.Count == reread.Entries.Count
                  && fromBroken.Source == reread.Source && fromBroken.DateFrom == reread.DateFrom && fromBroken.ProgramsUsed == reread.ProgramsUsed
                  && fromMissing.MaterialRules.Count == reread.MaterialRules.Count && fromMissing.ParModel.Count == reread.ParModel.Count
                  && Directory.GetFiles(dir, "cut_time_calibration.json.backup_*").Length == 3,
                "(i) vigane / puuduv alusfail: salvestus kirjutab material_rules ja provenance mudelist, perekonnad leitakse pärast laadimist, vigane fail varukoopiaks");
        }
        finally { Directory.Delete(dir, true); }
    }
}
