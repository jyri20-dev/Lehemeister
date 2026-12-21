using System.IO.Compression;
using System.Text.Json.Nodes;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Persistence;

/// <summary>
/// 2.7.17 konfiguratsiooni uuendus: 2.7.16 paigaldus (sünteetiline 2.7.16 ConfigData kasutaja muudatustega) saab ConfigDefaults-ist
/// (2.7.17) 11 jõudluse võtit <c>perf_*</c> ja <c>config_version</c> „2.7.17”; kasutaja väärtused jäävad, teisi faile ei puudutata,
/// profiilivalikut ei küsita, teine käivitus ei muuda baitigi. Jõudluse võtmete väärtused loetakse päris tarnitud settings.json-ist.
/// </summary>
static class Upgrade2717Tests
{
    public static void Run(Action<bool, string> check, string root)
    {
        // ── Päris tarnitud settings.json: 11 võtit ja versioon ─────────────────────────────
        var shipped = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Shipped", "settings.json")))!.AsObject();
        check(PerformanceSettings.Keys.All(shipped.ContainsKey) && (string?)shipped["config_version"] == "2.7.29"
              && ConfigUpgrade.TargetVersion == "2.7.29",
            "tarnitud settings.json: 11 jõudluse võtit perf_* ja config_version 2.7.29 (= ConfigUpgrade.TargetVersion; 2.7.28 lisas twinline_beam_mm, 2.7.29 machines.json twinline)");

        // Sünteetiline 2.7.17 ConfigDefaults = 2.7.16 vaikefailid + tarnitud perf_* võtmed + versioon.
        string defaults = Fixture.CreateDefaults(Path.Combine(root, "defaults"));
        var defSettings = Fixture.Read(defaults, "settings.json").AsObject();
        defSettings.Remove("config_version");
        foreach (var key in PerformanceSettings.Keys) defSettings[key] = shipped[key]?.DeepClone();
        defSettings["config_version"] = "2.7.17";
        Fixture.Write(defaults, "settings.json", defSettings);

        // ── 2.7.16 → 2.7.17 käivitusel (RunSilent) ─────────────────────────────
        {
            string cfg = User2716(Path.Combine(root, "user"));
            string backups = Path.Combine(root, "user-backups"), state = Path.Combine(root, "user-state", "upgrade_state.json");
            var before = Fixture.Snapshot(cfg);
            var keysBefore = Fixture.Read(cfg, "settings.json").AsObject().Select(kv => kv.Key).ToList();

            var plan = ConfigUpgrade.Plan(cfg, defaults);
            check(plan.NeedsUpgrade && plan.UserVersion == "2.7.16" && plan.DefaultsVersion == "2.7.17" && plan.HasWrites
                  && plan.PendingContent.Keys.SequenceEqual(new[] { "settings.json" }),
                "plaan: config_version 2.7.16 < 2.7.17 → uuendus vajalik, muutub ainult settings.json");
            var added = plan.Changes.Where(c => c.Kind == UpgradeChangeKinds.Added).Select(c => c.Key).ToList();
            check(added.SequenceEqual(PerformanceSettings.Keys) && plan.Changes.Count(c => c.Kind != UpgradeChangeKinds.Note) == PerformanceSettings.Keys.Count + 1
                  && plan.Changes.Count(c => c.Kind == UpgradeChangeKinds.Changed && c.Key == "config_version" && c.OldValue == "2.7.16" && c.NewValue == "2.7.17") == 1,
                "plaan: 11 lisatud võtit (perf_*) + config_version 2.7.16 → 2.7.17, muid muudatusi pole: " + string.Join(", ", added));
            check(!plan.ProfileChoicePending && plan.NewModelMachines.Count == 0 && plan.Warnings.Count == 0 && plan.UnknownMachines.SequenceEqual(new[] { "oma1" }),
                "plaan: lõikeaja profiilivalikut ei küsita (masinate mudel ei muutu), hoiatusi pole");
            check(Fixture.Snapshot(cfg).All(kv => Fixture.SameBytes(kv.Value, before[kv.Key])) && !Directory.Exists(backups), "plaan ei kirjuta midagi");

            var result = ConfigUpgrade.RunSilent(cfg, defaults, backups, state);
            var settings = Fixture.Read(cfg, "settings.json").AsObject();
            check(result.Applied && result.WrittenFiles.SequenceEqual(new[] { "settings.json" }) && !result.ProfileChoicePending,
                "RunSilent kirjutab ainult settings.json: " + string.Join(", ", result.WrittenFiles));
            check(PerformanceSettings.Keys.All(k => Fixture.JsonEquals(settings[k], shipped[k]))
                  && (string?)settings["perf_nest_memory_mode"] == "auto" && (int)settings["perf_nest_memory_pct"]! == 50 && (int)settings["perf_nest_memory_mb"]! == 4096
                  && (string?)settings["perf_nest_cpu_mode"] == "auto" && (int)settings["perf_nest_cpu_count"]! == 4 && (int)settings["perf_nest_cpu_reserve"]! == 1
                  && (string?)settings["perf_nest_priority"] == "below_normal" && (string?)settings["perf_render_mode"] == "auto"
                  && (int)settings["perf_redraw_min_interval_ms"]! == 500 && (int)settings["perf_log_heartbeat_s"]! == 10 && (int)settings["perf_failed_runs_keep"]! == 5,
                "11 jõudluse võtit lisatud tarnitud vaikeväärtustega (auto / 50 / 4096, auto / 4 / 1, below_normal, auto, 500, 10, 5)");
            check(Fixture.Num(settings["margin_pct"]) == 31 && Fixture.Num(settings["operator_hourly_rate"]) == 25 && Fixture.Num(settings["low_accuracy_mdape_pct"]) == 18
                  && Fixture.JsonEquals(settings["cut_time_source_by_machine"]!["disc"], Fixture.Order("calibration", "rules"))
                  && (string?)settings["bysoft_rule_folder"] == @"D:\oma\reeglid" && (bool)settings["total_time_in_price"]! && (string?)settings["oma_voti"] == "jääb",
                "kasutaja väärtused alles: margin_pct 31, operator_hourly_rate 25, low_accuracy_mdape_pct 18, disc järjekord, kaust, total_time_in_price, tundmatu võti");
            var keysAfter = settings.Select(kv => kv.Key).ToList();
            check((string?)settings["config_version"] == "2.7.17" && keysAfter.Count == keysBefore.Count + PerformanceSettings.Keys.Count
                  && keysAfter.Where(k => !PerformanceSettings.Keys.Contains(k)).SequenceEqual(keysBefore)
                  && keysAfter.Skip(keysBefore.Count).SequenceEqual(PerformanceSettings.Keys),
                "config_version = 2.7.17; senised võtmed samas järjekorras, uued lõpus");
            check(new[] { "machines.json", "cut_time_calibration.json" }.All(f => Fixture.SameBytes(File.ReadAllBytes(Path.Combine(cfg, f)), before[f])),
                "machines.json ja cut_time_calibration.json jäid baitidena samaks (kasutaja masin oma1, hourly_rate 123)");

            var zips = Directory.GetFiles(backups, "ConfigData_*_pre-2.7.17.zip");
            check(zips.Length == 1 && result.BackupZip == zips[0] && Directory.GetFiles(backups).Length == 1,
                "varukoopia ConfigData_<aeg>_pre-2.7.17.zip (põhjus = sihtversioon)");
            using (var zip = ZipFile.OpenRead(zips[0]))
                check(before.All(kv => zip.GetEntry(kv.Key) is { } e && Fixture.SameBytes(ReadAll(e), kv.Value)) && zip.Entries.Count == before.Count,
                    $"varukoopias on kõik {before.Count} faili uuenduse-eelsete baitidega");
            var st = ConfigUpgradeState.Load(state);
            check(st != null && !st.ProfileChoicePending && st.PendingMachines.Count == 0 && st.FromVersion == "2.7.16" && st.ToVersion == "2.7.17"
                  && st.Changes.Count == plan.Changes.Count && st.Changes.Count(c => c.Kind != UpgradeChangeKinds.Note) == PerformanceSettings.Keys.Count + 1 && !ConfigUpgrade.IsProfileChoicePending(state, cfg),
                "upgrade_state.json: 2.7.16 → 2.7.17, 12 muudatust, profiilivalik ei ole ootel (dialoogi ei avata)");
            check(result.Summary().Contains("2.7.16 → 2.7.17") && result.Summary().Contains($"{PerformanceSettings.Keys.Count + 1} muudatust") && !result.Summary().Contains("profiilivalik ootel"),
                "logirida: " + result.Summary());

            // Päris laadija ja kontroll uuendatud failiga.
            var loaded = new SettingsRepository(cfg).LoadSettingsAsync().GetAwaiter().GetResult();
            check(loaded.PerfNestMemoryMode == "auto" && loaded.PerfNestMemoryPct == 50 && loaded.PerfNestCpuReserve == 1 && loaded.PerfNestPriority == "below_normal"
                  && loaded.PerfRenderMode == "auto" && loaded.PerfRedrawMinIntervalMs == 500 && loaded.PerfLogHeartbeatS == 10 && loaded.PerfFailedRunsKeep == 5
                  && loaded.MarginPct == 31 && loaded.ConfigVersion == "2.7.17",
                "SettingsRepository loeb uuendatud faili: jõudluse vaikeväärtused, kasutaja margin_pct 31, config_version 2.7.17");
            check(!ConfigValidator.ValidateSettingsJson(File.ReadAllText(Path.Combine(cfg, "settings.json"))).Any(i => i.Message.Contains("perf_")),
                "ConfigValidator: uuendatud failis jõudluse võtmetel hoiatusi pole");

            // Idempotentne: teine käivitus ei muuda baitigi ega tee uut varukoopiat; sunnitud plaan ei leia midagi.
            var after = Fixture.Snapshot(cfg);
            var second = ConfigUpgrade.RunSilent(cfg, defaults, backups, state);
            check(!second.Applied && !second.Plan.NeedsUpgrade && Fixture.Snapshot(cfg).Count == after.Count
                  && Fixture.Snapshot(cfg).All(kv => Fixture.SameBytes(kv.Value, after[kv.Key])) && Directory.GetFiles(backups).Length == 1,
                "teine käivitus ei muuda baitigi ega tee uut varukoopiat");
            var forced = ConfigUpgrade.Plan(cfg, defaults, force: true);
            check(forced.NeedsUpgrade && !forced.HasWrites && forced.Changes.All(c => c.Kind == UpgradeChangeKinds.Note),
                "sunnitud plaan pärast uuendust ei leia puuduvaid võtmeid (idempotentne)");

            // „Taasta vana” leiab uusima uuenduse-eelse varukoopia ka siis, kui see on pre-2.7.17.
            var restored = ConfigUpgrade.RestorePreUpgrade(cfg, backups, state);
            check(restored != null && before.All(kv => Fixture.SameBytes(File.ReadAllBytes(Path.Combine(cfg, kv.Key)), kv.Value))
                  && ConfigUpgradeState.Load(state)!.DeclinedVersion == "2.7.17",
                "„Taasta vana”: pre-2.7.17 varukoopia taastab 2.7.16 seisu baitidena, tagasivõtt märgitud versioonile 2.7.17");
            var afterRestore = ConfigUpgrade.RunSilent(cfg, defaults, backups, state);
            check(!afterRestore.Applied && afterRestore.SkipReason.Contains("tagasi"), "pärast „Taasta vana” käivitusel uuendust uuesti ei tehta");
        }

        // ── Kasutajal on osa jõudluse võtmeid juba olemas (oma väärtustega): need jäävad, puuduvad lisatakse ─────────────
        {
            string cfg = User2716(Path.Combine(root, "partial"), s =>
            {
                s["perf_nest_memory_mode"] = "mb";
                s["perf_nest_memory_mb"] = 8192;
                s["perf_nest_priority"] = "idle";
            });
            var r = ConfigUpgrade.RunSilent(cfg, defaults, Path.Combine(root, "partial-b"), Path.Combine(root, "partial-s.json"));
            var s2 = Fixture.Read(cfg, "settings.json").AsObject();
            check(r.Applied && (string?)s2["perf_nest_memory_mode"] == "mb" && (int)s2["perf_nest_memory_mb"]! == 8192 && (string?)s2["perf_nest_priority"] == "idle"
                  && r.Plan.Changes.Count(c => c.Kind == UpgradeChangeKinds.Added) == PerformanceSettings.Keys.Count - 3 && PerformanceSettings.Keys.All(s2.ContainsKey)
                  && (int)s2["perf_nest_memory_pct"]! == 50 && (string?)s2["config_version"] == "2.7.17",
                "osaliselt olemas: kasutaja mb / 8192 / idle jäävad, 8 puuduvat võtit lisatakse vaikeväärtusega");
        }

        // ── 2.7.15 → 2.7.17 otse: 2.7.16 võtmed + jõudluse võtmed ühe uuendusega, profiilivalik ootel ─────────────
        {
            string cfg = Fixture.CreateUser2715(Path.Combine(root, "from2715"));
            string backups = Path.Combine(root, "from2715-b"), state = Path.Combine(root, "from2715-s.json");
            var r = ConfigUpgrade.RunSilent(cfg, defaults, backups, state);
            var s = Fixture.Read(cfg, "settings.json").AsObject();
            check(r.Applied && PerformanceSettings.Keys.All(s.ContainsKey) && s.ContainsKey("cut_time_source_by_machine") && (string?)s["config_version"] == "2.7.17"
                  && Fixture.Num(s["operator_hourly_rate"]) == 25 && r.ProfileChoicePending && ConfigUpgrade.IsProfileChoicePending(state, cfg)
                  && Directory.GetFiles(backups, "ConfigData_*_pre-2.7.17.zip").Length == 1,
                "2.7.15 → 2.7.17 otse: 2.7.16 võtmed ja 11 jõudluse võtit, config_version 2.7.17, profiilivalik ootel (masinad said ltt_model-i), varukoopia pre-2.7.17");
        }

        // ── Ülevaatus (voor 1): „Taasta vana” 2.7.16-s, siis 2.7.17 esimene käivitus → tagasivõtt jääb kehtima ─────────────
        {
            string defaults2716 = Fixture.CreateDefaults(Path.Combine(root, "declined-defaults-2716"));
            string cfg = Fixture.CreateUser2715(Path.Combine(root, "declined"));
            string backups = Path.Combine(root, "declined-b"), state = Path.Combine(root, "declined-s.json");
            var before = Fixture.Snapshot(cfg);
            var first2716 = ConfigUpgrade.RunSilent(cfg, defaults2716, backups, state);                  // 2.7.16 esimene käivitus
            var restored = ConfigUpgrade.RestorePreUpgrade(cfg, backups, state);                          // dialoogis „Taasta vana”
            check(first2716.Applied && first2716.ProfileChoicePending && restored != null && ConfigUpgradeState.Load(state)!.DeclinedVersion == "2.7.16"
                  && before.All(kv => Fixture.SameBytes(File.ReadAllBytes(Path.Combine(cfg, kv.Key)), kv.Value)),
                "tagasivõtt 2.7.16-s: uuendus tehti, „Taasta vana” taastas 2.7.15 failid ja märkis tagasivõtu versioonile 2.7.16");

            var declinedFiles = Fixture.Snapshot(cfg);
            byte[] stateBytes = File.ReadAllBytes(state);
            int zipsBefore = Directory.GetFiles(backups).Length;
            var start2717 = ConfigUpgrade.RunSilent(cfg, defaults, backups, state);                       // 2.7.17 esimene käivitus
            var settings = Fixture.Read(cfg, "settings.json").AsObject();
            var machines = Fixture.Read(cfg, "machines.json").AsArray();
            var afterStart = Fixture.Snapshot(cfg);
            check(!start2717.Applied && start2717.SkipReason.Contains("tagasi") && start2717.SkipReason.Contains("2.7.16") && !start2717.ProfileChoicePending
                  && afterStart.Count == declinedFiles.Count && afterStart.All(kv => Fixture.SameBytes(kv.Value, declinedFiles[kv.Key]))
                  && Directory.GetFiles(backups).Length == zipsBefore && Fixture.SameBytes(File.ReadAllBytes(state), stateBytes),
                "tagasivõtt 2.7.16-s + 2.7.17 käivitus: uuendust ei tehta, ükski fail ega olekufail ei muutu, uut varukoopiat ei teki (" + start2717.SkipReason + ")");
            check(!settings.ContainsKey("config_version") && !settings.ContainsKey("cut_time_source_by_machine") && !PerformanceSettings.Keys.Any(settings.ContainsKey)
                  && machines.OfType<JsonObject>().All(m => !m.ContainsKey("ltt_model")) && !ConfigUpgrade.IsProfileChoicePending(state, cfg)
                  && ConfigUpgradeState.Load(state)!.DeclinedVersion == "2.7.16",
                "tagasivõtt jääb kehtima: lõikeaja mudeli võtmeid (ltt_model, cut_time_source_by_machine) ei lisata, profiilivalikut ei avata, märge on endiselt 2.7.16");
            var second2717 = ConfigUpgrade.RunSilent(cfg, defaults, backups, state);
            check(!second2717.Applied && second2717.SkipReason.Contains("tagasi") && Fixture.Snapshot(cfg).All(kv => Fixture.SameBytes(kv.Value, declinedFiles[kv.Key])),
                "tagasivõtt jääb kehtima ka järgmistel 2.7.17 käivitustel");
            var loaded = new SettingsRepository(cfg).LoadSettingsAsync().GetAwaiter().GetResult();
            var dflt = new FinestSteelCalculator.Core.Models.AppSettings();
            check(loaded.PerfNestMemoryMode == dflt.PerfNestMemoryMode && loaded.PerfNestMemoryPct == dflt.PerfNestMemoryPct && loaded.PerfNestMemoryMb == dflt.PerfNestMemoryMb
                  && loaded.PerfNestCpuMode == dflt.PerfNestCpuMode && loaded.PerfNestCpuCount == dflt.PerfNestCpuCount && loaded.PerfNestCpuReserve == dflt.PerfNestCpuReserve
                  && loaded.PerfNestPriority == dflt.PerfNestPriority && loaded.PerfRenderMode == dflt.PerfRenderMode && loaded.PerfRedrawMinIntervalMs == dflt.PerfRedrawMinIntervalMs
                  && loaded.PerfLogHeartbeatS == dflt.PerfLogHeartbeatS && loaded.PerfFailedRunsKeep == dflt.PerfFailedRunsKeep && loaded.OperatorHourlyRate == 25,
                "tagasi võetud konfiguratsioon 2.7.17-s: puuduvad perf_* võtmed = koodi vaikeväärtused (jõudluse leht töötab), kasutaja väärtused alles");

            // Seaded → „Käivita konfiguratsiooni uuendus uuesti”: tehakse kogu uuendus 2.7.17-ni ja märge kustub.
            var rerun = ConfigUpgrade.RunForced(cfg, defaults, backups, state);
            var s2 = Fixture.Read(cfg, "settings.json").AsObject();
            check(rerun.Applied && (string?)s2["config_version"] == "2.7.17" && PerformanceSettings.Keys.All(s2.ContainsKey) && s2.ContainsKey("cut_time_source_by_machine")
                  && Fixture.Num(s2["operator_hourly_rate"]) == 25 && ConfigUpgradeState.Load(state)!.DeclinedVersion == "" && ConfigUpgrade.IsProfileChoicePending(state, cfg)
                  && Directory.GetFiles(backups, "ConfigData_*_pre-2.7.17.zip").Length == 1,
                "tagasi võetud konfiguratsioon: Seadetes käivitatud uuendus (RunForced) viib 2.7.17-ni (2.7.16 võtmed + perf_*), märge kustub, profiilivalik ootel");
            var afterRerun = ConfigUpgrade.RunSilent(cfg, defaults, backups, state);
            check(!afterRerun.Applied && afterRerun.SkipReason.Length == 0 && !afterRerun.Plan.NeedsUpgrade, "pärast seda on käivitusel konfiguratsioon ajakohane (tagasivõtu märget enam pole)");
        }

        // ── Ülevaatus (voor 2): 2.7.16 profiilivalik jäi tegemata, siis 2.7.17 esimene käivitus (teine uuenduse-eelne varukoopia) ─────────────
        // „Taasta vana” peab taastama selle uuenduse eelse (2.7.15) seisu, mille profiilivalik on ootel, mitte 2.7.16 uuendatud seisu.
        foreach (bool stripNewField in new[] { true, false })    // true = olekufail on 2.7.16 programmi kirjutatud (välja pending_backup pole)
        {
            string tag = stripNewField ? "pending-old" : "pending-new";
            string defaults2716 = Fixture.CreateDefaults(Path.Combine(root, tag + "-defaults-2716"));
            string cfg = Fixture.CreateUser2715(Path.Combine(root, tag));
            string backups = Path.Combine(root, tag + "-b"), state = Path.Combine(root, tag + "-s.json");
            var before2715 = Fixture.Snapshot(cfg);
            var first2716 = ConfigUpgrade.RunSilent(cfg, defaults2716, backups, state);                  // 2.7.16 esimene käivitus, dialoog jäi vastamata
            if (stripNewField)
            {
                var stateJson = JsonNode.Parse(File.ReadAllText(state))!.AsObject();
                stateJson.Remove("pending_backup");
                File.WriteAllText(state, stateJson.ToJsonString());
            }
            var start2717 = ConfigUpgrade.RunSilent(cfg, defaults, backups, state);                      // 2.7.17 esimene käivitus
            bool twoBackups = Directory.GetFiles(backups, "ConfigData_*_pre-2.7.16.zip").Length == 1 && Directory.GetFiles(backups, "ConfigData_*_pre-2.7.17.zip").Length == 1;
            check(first2716.Applied && first2716.ProfileChoicePending && start2717.Applied && twoBackups && ConfigUpgrade.IsProfileChoicePending(state, cfg)
                  && (string?)Fixture.Read(cfg, "settings.json").AsObject()["config_version"] == "2.7.17",
                $"profiilivalik ootel (2.7.16 dialoog vastamata) + 2.7.17 esimene käivitus ({(stripNewField ? "2.7.16 olekufail" : "uus olekufail")}): kaks uuenduse-eelset varukoopiat, valik jääb ootele");
            var restored = ConfigUpgrade.RestorePreUpgrade(cfg, backups, state);
            check(restored != null && before2715.All(kv => Fixture.SameBytes(File.ReadAllBytes(Path.Combine(cfg, kv.Key)), kv.Value))
                  && !ConfigUpgrade.IsProfileChoicePending(state, cfg) && ConfigUpgradeState.Load(state)!.DeclinedVersion == "2.7.17",
                $"„Taasta vana” ootel valikuga ({(stripNewField ? "2.7.16 olekufail" : "uus olekufail")}): taastab 2.7.15 failid baitidena (valikuga uuenduse eelne varukoopia, mitte uusim pre-2.7.17), valik pole enam ootel");
            var after = ConfigUpgrade.RunSilent(cfg, defaults, backups, state);
            check(!after.Applied && after.SkipReason.Contains("tagasi"), "pärast seda käivitusel uuendust uuesti ei tehta");
        }

        // Kui kasutaja profiilivaliku ära tegi, on ootel valiku varukoopia märge kustunud ja „Taasta vana” taastab uusima (pre-2.7.17).
        {
            string defaults2716 = Fixture.CreateDefaults(Path.Combine(root, "answered-defaults-2716"));
            string cfg = Fixture.CreateUser2715(Path.Combine(root, "answered"));
            string backups = Path.Combine(root, "answered-b"), state = Path.Combine(root, "answered-s.json");
            ConfigUpgrade.RunSilent(cfg, defaults2716, backups, state);
            var after2716 = Fixture.Snapshot(cfg);
            ConfigUpgrade.RunSilent(cfg, defaults, backups, state);
            bool pendingWithBackup = JsonNode.Parse(File.ReadAllText(state))!.AsObject()["pending_backup"]?.GetValue<string>() is { Length: > 0 } pb && pb.Contains("pre-2.7.16");
            ConfigUpgrade.ApplyProfileChoice(cfg, defaults, new Dictionary<string, string>(), false, state);
            var cleared = JsonNode.Parse(File.ReadAllText(state))!.AsObject();
            var restoredNewest = ConfigUpgrade.RestorePreUpgrade(cfg, backups, state);
            check(pendingWithBackup && !ConfigUpgrade.IsProfileChoicePending(state, cfg) && (cleared["pending_backup"]?.GetValue<string>() ?? "") == ""
                  && restoredNewest != null
                  && new[] { "settings.json", "machines.json" }.All(f => Fixture.SameBytes(File.ReadAllBytes(Path.Combine(cfg, f)), after2716[f])),
                "profiilivalik tehtud: ootel valiku varukoopia märge kustub ja „Taasta vana” taastab uusima uuenduse-eelse varukoopia (pre-2.7.17 = 2.7.16 seis), mitte pre-2.7.16");
        }

        // ── Juba 2.7.17 või uuem → uuendust ei tehta ─────────────
        {
            string cfg = User2716(Path.Combine(root, "current"), s => s["config_version"] = "2.7.17");
            string newer = User2716(Path.Combine(root, "newer"), s => s["config_version"] = "2.8.0");
            check(!ConfigUpgrade.Plan(cfg, defaults).NeedsUpgrade && !ConfigUpgrade.Plan(newer, defaults).NeedsUpgrade
                  && !ConfigUpgrade.RunSilent(cfg, defaults, Path.Combine(root, "current-b"), Path.Combine(root, "current-s.json")).Applied,
                "config_version 2.7.17 või uuem (2.8.0) → käivitusel uuendust ei tehta (puuduv perf_* võti = koodi vaikeväärtus)");
        }

        // ── Uuenduse-eelse varukoopia põhjus ─────────────
        check(ConfigUpgrade.BackupReasonFor("2.7.17") == "pre-2.7.17" && ConfigUpgrade.IsPreUpgradeReason("pre-2.7.16") && ConfigUpgrade.IsPreUpgradeReason("pre-2.7.17")
              && ConfigUpgrade.IsPreUpgradeReason("pre-2.7.17_2") && !ConfigUpgrade.IsPreUpgradeReason("pre-import") && !ConfigUpgrade.IsPreUpgradeReason("pre-restore")
              && !ConfigUpgrade.IsPreUpgradeReason("") && !ConfigUpgrade.IsPreUpgradeReason("2.7.17"),
            "varukoopia põhjus: pre-<versioon> on uuenduse-eelne (pre-2.7.16, pre-2.7.17, pre-2.7.17_2), pre-import ja pre-restore mitte");
    }

    /// <summary>2.7.16 paigalduse ConfigData: sünteetilised 2.7.16 failid (config_version 2.7.16, kõik 2.7.16 võtmed) + kasutaja muudatused.</summary>
    private static string User2716(string dir, Action<JsonObject>? tweak = null)
    {
        Fixture.CreateDefaults(dir);
        var settings = Fixture.Read(dir, "settings.json").AsObject();
        settings["margin_pct"] = 31.0;
        settings["operator_hourly_rate"] = 25.0;
        settings["low_accuracy_mdape_pct"] = 18.0;
        settings["cut_time_source_by_machine"]!["disc"] = Fixture.Order("calibration", "rules");
        settings["bysoft_rule_folder"] = @"D:\oma\reeglid";
        settings["total_time_in_price"] = true;
        settings["oma_voti"] = "jääb";
        tweak?.Invoke(settings);
        Fixture.Write(dir, "settings.json", settings);
        var machines = Fixture.Read(dir, "machines.json").AsArray();
        Fixture.Machine(machines, "disc")["hourly_rate"] = 123.0;
        var own = Fixture.Machine(machines, "star12").DeepClone().AsObject();
        own["id"] = "oma1";
        own["name"] = "Oma masin";
        machines.Add(own);
        Fixture.Write(dir, "machines.json", machines);
        return dir;
    }

    private static byte[] ReadAll(ZipArchiveEntry entry)
    {
        using var s = entry.Open();
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }
}
