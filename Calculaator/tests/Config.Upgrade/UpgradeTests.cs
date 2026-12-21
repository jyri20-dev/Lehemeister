using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using FinestSteelCalculator.Infrastructure.Persistence;

/// <summary>ConfigUpgrade (spetsifikatsioon ptk 4.4, D8): 2.7.15 kasutaja ConfigData + sünteetiline 2.7.16 ConfigDefaults.</summary>
static class UpgradeTests
{
    public static void Run(Action<bool, string> check, string root)
    {
        string defaults = Fixture.CreateDefaults(Path.Combine(root, "defaults"));

        // ── (a)–(e), (i): päris üleminek 2.7.15 → 2.7.16 RunSilent-iga ─────────────────────────────
        {
            string cfg = Fixture.CreateUser2715(Path.Combine(root, "user"));
            string backups = Path.Combine(root, "user-backups"), state = Path.Combine(root, "user-state", "upgrade_state.json");
            var before = Fixture.Snapshot(cfg);
            var oma1Before = Fixture.Machine(Fixture.Read(cfg, "machines.json"), "oma1").ToJsonString();
            var star12Before = Fixture.Read(cfg, "cut_time_calibration.json")["entries"]!.AsArray()
                .Where(e => (string?)e!["machine_id"] == "star12").Select(e => e!.ToJsonString()).ToList();

            var plan = ConfigUpgrade.Plan(cfg, defaults);
            check(plan.NeedsUpgrade && plan.UserVersion == "" && plan.DefaultsVersion == "2.7.16" && plan.HasWrites,
                "plaan: config_version puudub → uuendus vajalik, vaikefaili versioon 2.7.16");
            check(Fixture.Snapshot(cfg).All(kv => Fixture.SameBytes(kv.Value, before[kv.Key])) && !Directory.Exists(backups),
                "plaan ei kirjuta midagi (failid baitidena samad, varukoopiat pole)");

            var result = ConfigUpgrade.RunSilent(cfg, defaults, backups, state);
            check(result.Applied && result.WrittenFiles.SequenceEqual(new[] { "cut_time_calibration.json", "machines.json", "settings.json" }),
                "RunSilent kirjutab settings.json, machines.json ja cut_time_calibration.json: " + string.Join(", ", result.WrittenFiles));

            var settings = Fixture.Read(cfg, "settings.json").AsObject();
            var machines = Fixture.Read(cfg, "machines.json");
            var calibration = Fixture.Read(cfg, "cut_time_calibration.json");
            // (a) kasutaja väärtused alles
            check(Fixture.Num(Fixture.Machine(machines, "disc")["hourly_rate"]) == 123 && Fixture.Num(Fixture.Machine(machines, "star12")["ltt_corner_accel"]) == 2.2
                  && Fixture.Num(Fixture.Machine(machines, "disc")["handling_sheet_load_min"]) == 1.5 && Fixture.Num(settings["operator_hourly_rate"]) == 25,
                "(a) kasutaja väärtused alles: disc hourly_rate 123, star12 ltt_corner_accel 2,2, disc handling_sheet_load_min 1,5, operator_hourly_rate 25");
            // (b) uued võtmed olemas
            var def = Fixture.Read(defaults, "machines.json");
            bool machineKeys = Fixture.MachineIds.All(id =>
                new[] { "ltt_model", "ltt_class_mode", "ltt_table_source", "ltt_variant_rules", "ltt_boost" }
                    .All(k => Fixture.JsonEquals(Fixture.Machine(machines, id)[k], Fixture.Machine(def, id)[k])));
            check(machineKeys, "(b) igal tarnitud masinal ltt_model, ltt_class_mode, ltt_table_source, ltt_variant_rules, ltt_boost vaikefaili väärtusega");
            check((string?)Fixture.Machine(machines, "disc")["ltt_model"] == "boost" && (string?)Fixture.Machine(machines, "star12")["ltt_model"] == "calculate"
                  && (string?)Fixture.Machine(machines, "laser1")["ltt_table_source"] == "lst" && Fixture.Num(Fixture.Machine(machines, "disc")["ltt_boost"]!["corner_accel"]) == 16.6,
                "(b) disc boost (corner_accel 16,6), star12 calculate, laser1 lst");
            var newSettingKeys = new[] { "cut_time_source_by_machine", "low_accuracy_mdape_pct", "bysoft_par_folders", "bysoft_rule_folder", "bysoft_par_cache_path", "lst_import_folders", "total_time_in_price" };
            check(newSettingKeys.All(settings.ContainsKey) && settings["cut_time_source_by_machine"]!.AsObject().Count == 5
                  && Fixture.JsonEquals(settings["cut_time_source_by_machine"]!["star12"], Fixture.Order("calibration", "bysoft_par", "rules")),
                "(b) settings.json: 7 uut võtit + config_version, cut_time_source_by_machine 5 masinaga (star12 calibration → bysoft_par → rules)");
            // (c) ltt_corner_cycle_s erireegel
            check(Fixture.Num(Fixture.Machine(machines, "laser1")["ltt_corner_cycle_s"]) == Fixture.Num(Fixture.Machine(def, "laser1")["ltt_corner_cycle_s"])
                  && Fixture.Num(Fixture.Machine(machines, "disc")["ltt_corner_cycle_s"]) == 0.138 && Fixture.Num(Fixture.Machine(machines, "gaas")["ltt_corner_cycle_s"]) == 0.147,
                "(c) ltt_corner_cycle_s 0,09 → vaikefaili väärtus: laser1 = vaikefail, disc 0,138, gaas 0,147");
            check(Fixture.Num(Fixture.Machine(machines, "fiiber")["ltt_corner_cycle_s"]) == 0.1
                  && plan.Changes.Any(c => c.MachineId == "fiiber" && c.Key == "ltt_corner_cycle_s" && c.Kind == UpgradeChangeKinds.Note),
                "(c) fiiber ltt_corner_cycle_s 0,1 (kasutaja väärtus) jääb, plaanis märkus");
            // (d) kalibreering
            var entries = calibration["entries"]!.AsArray();
            check(entries.Count(e => (string?)e!["machine_id"] == "fiiber") == Fixture.FiberLayers
                  && entries.Where(e => (string?)e!["machine_id"] == "star12").Select(e => e!.ToJsonString()).SequenceEqual(star12Before)
                  && Fixture.Num(entries[0]!["cut_speed_mm_min"]) == 25000,
                $"(d) fiiberi {Fixture.FiberLayers} kalibreeringukihti lisatud, star12 kirjed muutmata (sh kasutaja kiirus 25 000)");
            check(new[] { "sheet_time_s", "par_model", "par_accuracy", "provenance_by_machine" }.All(k => calibration.AsObject().ContainsKey(k)),
                "(d) cut_time_calibration.json: sheet_time_s, par_model, par_accuracy, provenance_by_machine lisatud");
            // (e) versioon ja varukoopia
            var zips = Directory.GetFiles(backups, "ConfigData_*_pre-2.7.16.zip");
            check((string?)settings["config_version"] == "2.7.16" && zips.Length == 1 && result.BackupZip == zips[0],
                "(e) config_version = 2.7.16, varukoopia ConfigData_<aeg>_pre-2.7.16.zip olemas");
            using (var zip = ZipFile.OpenRead(zips[0]))
                check(before.All(kv => zip.GetEntry(kv.Key) is { } e && Fixture.SameBytes(ReadAll(e), kv.Value)) && zip.Entries.Count == before.Count,
                    $"(e) varukoopias on kõik {before.Count} faili uuenduse-eelsete baitidega");
            // (i) tundmatu masin
            check(Fixture.Machine(machines, "oma1").ToJsonString() == oma1Before && plan.UnknownMachines.SequenceEqual(new[] { "oma1" })
                  && plan.Changes.Any(c => c.MachineId == "oma1" && c.Kind == UpgradeChangeKinds.Note)
                  && !settings["cut_time_source_by_machine"]!.AsObject().ContainsKey("oma1"),
                "(i) tundmatu masin oma1 jääb muutmata (ka järjekorra kirjet ei saa) ja on aruandes");
            // Olekufail: päris üleminek → valik ootel masinatega.
            var st = ConfigUpgradeState.Load(state);
            check(st != null && st.ProfileChoicePending && st.PendingMachines.Count == 5 && st.ToVersion == "2.7.16" && st.FromVersion == ""
                  && st.Changes.Count == plan.Changes.Count && ConfigUpgrade.IsProfileChoicePending(state, cfg) && !ConfigUpgrade.IsProfileChoicePending(state, Path.Combine(root, "muu")),
                "upgrade_state.json: profiilivalik ootel 5 masinale, muudatuste loend, ainult selle ConfigData jaoks");
            // Kirjutamise kuju: taane 2, eesti tähed tähtedena, tundmatud võtmed ja järjekord alles.
            string machinesText = File.ReadAllText(Path.Combine(cfg, "machines.json"));
            var keysBefore = JsonNode.Parse(before["machines.json"])!.AsArray().Select(m => m!.AsObject().Select(kv => kv.Key).ToList()).ToList();
            var keysAfter = machines.AsArray().Select(m => m!.AsObject().Select(kv => kv.Key).ToList()).ToList();
            check(machinesText.Contains("\n    \"id\": \"laser1\"") && !machinesText.Contains("\\u") && keysBefore.Zip(keysAfter).All(p => p.Second.Take(p.First.Count).SequenceEqual(p.First)),
                "machines.json loetav (taane 2, ilma \\u põgenemiseta), senised võtmed samas järjekorras, uued lõpus");
            string settingsText = File.ReadAllText(Path.Combine(cfg, "settings.json"));
            check(settingsText.Contains("\"single_machine_display_name\": \"24kW Laser 1\"") && settingsText.Contains("\"_selected_cut_gas\": \"N2\""),
                "settings.json: tundmatud võtmed (_selected_cut_gas jt) alles");

            // (f) teine käivitus ei muuda baitigi
            var after = Fixture.Snapshot(cfg);
            var second = ConfigUpgrade.RunSilent(cfg, defaults, backups, state);
            check(!second.Applied && !second.Plan.NeedsUpgrade && Fixture.Snapshot(cfg).All(kv => Fixture.SameBytes(kv.Value, after[kv.Key]))
                  && Fixture.Snapshot(cfg).Count == after.Count && Directory.GetFiles(backups).Length == 1,
                "(f) teine käivitus ei muuda baitigi ega tee uut varukoopiat");
            var forced = ConfigUpgrade.Plan(cfg, defaults, force: true);
            check(forced.NeedsUpgrade && !forced.HasWrites, "(f) ka sunnitud plaan pärast uuendust ei leia puuduvaid võtmeid (idempotentne)");

            // Profiilivalik: disc 2.7.15, teised 2.7.16; siis „Taasta vana”.
            var choice = ConfigUpgrade.ApplyProfileChoice(cfg, defaults, Fixture.MachineIds.ToDictionary(id => id, id => id == "disc" ? CutTimeProfiles.V2715 : CutTimeProfiles.V2716),
                setCutTimeSourceAuto: true, stateFile: state);
            var m2 = Fixture.Read(cfg, "machines.json");
            var s2 = Fixture.Read(cfg, "settings.json").AsObject();
            check(CutTimeProfiles.IsLegacy(Fixture.Machine(m2, "disc"), s2, "disc") && !CutTimeProfiles.IsLegacy(Fixture.Machine(m2, "laser1"), s2, "laser1")
                  && (string?)Fixture.Machine(m2, "disc")["ltt_model"] == "calculate" && Fixture.Num(Fixture.Machine(m2, "disc")["hourly_rate"]) == 123
                  && Fixture.Machine(m2, "disc")["ltt_boost"] != null && !ConfigUpgrade.IsProfileChoicePending(state, cfg)
                  && ConfigUpgradeState.Load(state)!.ProfileChoice["disc"] == "2.7.15" && choice.WrittenFiles.Contains("machines.json"),
                "profiilivalik: disc 2.7.15 (calculate, ltt_boost alles, hourly_rate 123), laser1 2.7.16, valik pole enam ootel");
            check(!choice.CutTimeSourceSetToAuto && (string?)s2["cut_time_source"] is null or "auto",
                "profiilivalik: cut_time_source oli juba auto (võti puudub) – midagi ei muudetud");

            var restored = ConfigUpgrade.RestorePreUpgrade(cfg, backups, state);
            check(restored != null && before.All(kv => Fixture.SameBytes(File.ReadAllBytes(Path.Combine(cfg, kv.Key)), kv.Value)),
                "„Taasta vana”: pre-2.7.16 varukoopia taastab kõik failid baitidena");
            var afterRestore = ConfigUpgrade.RunSilent(cfg, defaults, backups, state);
            check(!afterRestore.Applied && afterRestore.SkipReason.Contains("tagasi") && Fixture.SameBytes(File.ReadAllBytes(Path.Combine(cfg, "settings.json")), before["settings.json"]),
                "pärast „Taasta vana” käivitusel uuendust ei tehta (märge olekufailis)");
            var rerun = ConfigUpgrade.RunForced(cfg, defaults, backups, state);
            check(rerun.Applied && (string?)Fixture.Read(cfg, "settings.json")["config_version"] == "2.7.16" && ConfigUpgradeState.Load(state)!.DeclinedVersion == ""
                  && ConfigUpgrade.IsProfileChoicePending(state, cfg),
                "„Käivita konfiguratsiooni uuendus uuesti” (RunForced): uuendus tehakse, tagasivõtu märge kustub, valik jälle ootel");
        }

        // ── (c) cycle-mudeliga masin: 0,09 jääb, plaanis märkus ─────────────────────────────
        {
            string cfg = Fixture.CreateUser2715(Path.Combine(root, "cycle"), (s, m, c) => Fixture.Machine(m, "disc")["ltt_corner_model"] = "cycle");
            var plan = ConfigUpgrade.Plan(cfg, defaults);
            var disc = Fixture.Machine(plan.PendingContent["machines.json"], "disc");
            check(Fixture.Num(disc["ltt_corner_cycle_s"]) == 0.09 && plan.Changes.Any(c => c.MachineId == "disc" && c.Key == "ltt_corner_cycle_s"
                  && c.Kind == UpgradeChangeKinds.Note && c.Text.Contains("cycle")),
                "(c) disc ltt_corner_model cycle ja 0,09 → jääb 0,09, plaanis märkus „cycle”");
        }

        // ── (c) cycle-mudeliga masin ilma ltt_corner_cycle_s võtmeta (= koodi vaikeväärtus 0,09): lisatakse 0,09, mitte tarnitud ──
        {
            string cfg = Fixture.CreateUser2715(Path.Combine(root, "cycle-nokey"), (s, m, c) =>
            {
                Fixture.Machine(m, "disc")["ltt_corner_model"] = "cycle";
                Fixture.Machine(m, "disc").Remove("ltt_corner_cycle_s");
                Fixture.Machine(m, "gaas").Remove("ltt_corner_cycle_s");
            });
            var plan = ConfigUpgrade.Plan(cfg, defaults);
            var pm = plan.PendingContent["machines.json"];
            var disc = Fixture.Machine(pm, "disc");
            check(Fixture.Num(disc["ltt_corner_cycle_s"]) == 0.09
                  && plan.Changes.Any(c => c.MachineId == "disc" && c.Key == "ltt_corner_cycle_s" && c.Kind == UpgradeChangeKinds.Added && c.NewValue == "0.09")
                  && plan.Changes.Any(c => c.MachineId == "disc" && c.Key == "ltt_corner_cycle_s" && c.Kind == UpgradeChangeKinds.Note && c.Text.Contains("cycle")),
                "(c) disc cycle-mudel, ltt_corner_cycle_s puudub → lisatakse 0,09 (koodi vaikeväärtus, profiil 2.7.15 bitt-täpne), mitte tarnitud 0,138; plaanis märkus");
            check(Fixture.Num(Fixture.Machine(pm, "gaas")["ltt_corner_cycle_s"]) == 0.147,
                "(c) gaas (nurgamudel ei ole cycle), ltt_corner_cycle_s puudub → tarnitud 0,147");
            var r = ConfigUpgrade.RunSilent(cfg, defaults, Path.Combine(root, "cycle-nokey-b"), Path.Combine(root, "cycle-nokey-s.json"));
            var again = ConfigUpgrade.Plan(cfg, defaults, force: true);
            check(r.Applied && Fixture.Num(Fixture.Machine(Fixture.Read(cfg, "machines.json"), "disc")["ltt_corner_cycle_s"]) == 0.09 && !again.HasWrites,
                "(c) … kirjutatud 0,09 jääb ka järgmisel (sunnitud) uuendusel (idempotentne)");
        }

        // ── Olekufaili kirjutamise viga pärast kirjutatud faile: uuendus ei viska, viga on tulemuses ─────────────
        {
            string cfg = Fixture.CreateUser2715(Path.Combine(root, "state-error"));
            string blocker = Path.Combine(root, "state-error-blocker");
            File.WriteAllText(blocker, "fail, mitte kaust");
            string badState = Path.Combine(blocker, "upgrade_state.json");
            UpgradeResult? r = null;
            Exception? thrown = null;
            try { r = ConfigUpgrade.RunForced(cfg, defaults, Path.Combine(root, "state-error-b"), badState); }
            catch (Exception ex) { thrown = ex; }
            check(thrown == null && r != null && r.Applied && r.StateError.Contains("upgrade_state.json") && r.Summary().Contains(r.StateError)
                  && (string?)Fixture.Read(cfg, "settings.json")["config_version"] == "2.7.16",
                "olekufaili viga pärast uuendatud faile: RunForced ei viska (UI ei ütle „seaded jäid muutmata”), StateError tulemuses ja kokkuvõttes: "
                + (thrown?.Message ?? r?.StateError));
        }

        // ── (c2) versiooni võrdlus System.Version-iga ─────────────────────────────
        {
            string cfg = Fixture.CreateUser2715(Path.Combine(root, "v279"), (s, m, c) => s["config_version"] = "2.7.9");
            check(ConfigUpgrade.Plan(cfg, defaults).NeedsUpgrade, "(c2) config_version „2.7.9” < „2.7.16” (System.Version, mitte sõne) → uuendus käivitub");
            string cfg2 = Fixture.CreateUser2715(Path.Combine(root, "v2716"), (s, m, c) => s["config_version"] = "2.7.16");
            var p2 = ConfigUpgrade.Plan(cfg2, defaults);
            check(!p2.NeedsUpgrade && !p2.HasWrites && !ConfigUpgrade.RunSilent(cfg2, defaults, Path.Combine(root, "v2716-b"), Path.Combine(root, "v2716-s.json")).Applied,
                "(c2) config_version „2.7.16” → uuendust ei tehta");
            string cfg3 = Fixture.CreateUser2715(Path.Combine(root, "vbad"), (s, m, c) => s["config_version"] = "uus");
            check(ConfigUpgrade.Plan(cfg3, defaults).NeedsUpgrade && ConfigUpgrade.ParseVersion("uus") == null && ConfigUpgrade.ParseVersion("2.7.9") < ConfigUpgrade.ParseVersion("2.7.16"),
                "(c2) parsimatu config_version = puudub → uuendus käivitub");
            string cfg4 = Fixture.CreateUser2715(Path.Combine(root, "v2717"), (s, m, c) => s["config_version"] = "2.7.17");
            check(!ConfigUpgrade.Plan(cfg4, defaults).NeedsUpgrade, "(c2) uuem config_version 2.7.17 → uuendust ei tehta");

            // Tühi config_version, kõik uued võtmed olemas (2.7.15 seadete faili import 2.7.16-s) → ainult config_version, dialoogi ei ole.
            string cfg5 = Path.Combine(root, "empty-version");
            Fixture.CopySource(cfg5);
            foreach (var f in new[] { "machines.json", "cut_time_calibration.json" }) File.Copy(Path.Combine(defaults, f), Path.Combine(cfg5, f), true);
            var s5 = Fixture.Read(defaults, "settings.json").AsObject();
            s5["config_version"] = "";
            s5["margin_pct"] = 30.0;
            Fixture.Write(cfg5, "settings.json", s5);
            var before5 = Fixture.Snapshot(cfg5);
            string state5 = Path.Combine(root, "empty-version-state.json");
            var r5 = ConfigUpgrade.RunSilent(cfg5, defaults, Path.Combine(root, "empty-version-b"), state5);
            var after5 = Fixture.Snapshot(cfg5);
            var s5after = Fixture.Read(cfg5, "settings.json").AsObject();
            check(r5.Applied && r5.WrittenFiles.SequenceEqual(new[] { "settings.json" }) && (string?)s5after["config_version"] == "2.7.16"
                  && Fixture.Num(s5after["margin_pct"]) == 30 && after5.Where(kv => kv.Key != "settings.json" && !kv.Key.Contains(".backup_")).All(kv => Fixture.SameBytes(kv.Value, before5[kv.Key]))
                  && r5.Plan.Changes.Count == 1,
                "(c2) tühi config_version ja kõik uued võtmed olemas → kirjutatakse ainult config_version");
            check(!r5.ProfileChoicePending && ConfigUpgradeState.Load(state5) is { ProfileChoicePending: false },
                "(c2) … ja profiilivalik EI ole ootel (dialoogi ei avata)");
        }

        // ── (c3) IsFreshInstall ─────────────────────────────
        {
            string fresh = Path.Combine(root, "fresh");
            Directory.CreateDirectory(fresh);
            foreach (var f in Directory.GetFiles(defaults)) File.Copy(f, Path.Combine(fresh, Path.GetFileName(f)));
            File.WriteAllText(Path.Combine(fresh, "human_factor.json"), "{\"schema\":\"finest.human_factor\"}");   // teisi faile ei võrrelda
            string state = Path.Combine(root, "fresh-state", "upgrade_state.json");
            check(ConfigUpgrade.IsFreshInstall(fresh, defaults, state), "(c3) vaikefailidega identne kaust + olekufail puudub → värske paigaldus (human_factor.json ei sega)");
            var r = ConfigUpgrade.RunSilent(fresh, defaults, Path.Combine(root, "fresh-b"), state);
            check(!r.Applied && r.SkipReason.Length > 0 && !File.Exists(state) && ConfigUpgrade.IsFreshInstall(fresh, defaults, state),
                "(c3) värskes kaustas RunSilent ei kirjuta midagi (ka olekufaili mitte) – küsimus jääb alles");
            string changed = Path.Combine(root, "fresh-changed");
            Directory.CreateDirectory(changed);
            foreach (var f in Directory.GetFiles(defaults)) File.Copy(f, Path.Combine(changed, Path.GetFileName(f)));
            File.AppendAllText(Path.Combine(changed, "settings.json"), " ");
            check(!ConfigUpgrade.IsFreshInstall(changed, defaults, state), "(c3) muudetud settings.json → ei ole värske");
            ConfigUpgrade.MarkFreshImportAnswered(state, fresh, imported: false);
            check(!ConfigUpgrade.IsFreshInstall(fresh, defaults, state) && ConfigUpgradeState.Load(state)!.FreshImportAnswer == "no",
                "(c3) olekufail olemas (vastus „Ei”) → ei küsita uuesti");
            string missing = Path.Combine(root, "fresh-missing");
            Directory.CreateDirectory(missing);
            File.Copy(Path.Combine(defaults, "settings.json"), Path.Combine(missing, "settings.json"));
            check(!ConfigUpgrade.IsFreshInstall(missing, defaults, Path.Combine(root, "none.json")) && !ConfigUpgrade.IsFreshInstall(fresh, Path.Combine(root, "no-defaults"), Path.Combine(root, "none.json")),
                "(c3) puuduv vaikefail või puuduv ConfigDefaults → ei ole värske");
        }

        // ── (g) vigane machines.json ─────────────────────────────
        {
            string cfg = Fixture.CreateUser2715(Path.Combine(root, "broken"));
            File.WriteAllText(Path.Combine(cfg, "machines.json"), "[ { \"id\": \"disc\", ");
            var brokenBytes = File.ReadAllBytes(Path.Combine(cfg, "machines.json"));
            var r = ConfigUpgrade.RunSilent(cfg, defaults, Path.Combine(root, "broken-b"), Path.Combine(root, "broken-s.json"));
            var s = Fixture.Read(cfg, "settings.json").AsObject();
            check(Fixture.SameBytes(File.ReadAllBytes(Path.Combine(cfg, "machines.json")), brokenBytes) && r.Plan.Warnings.Any(w => w.Contains("machines.json"))
                  && !r.WrittenFiles.Contains("machines.json"),
                "(g) vigane machines.json: seda ei muudeta ja tuleb hoiatus");
            check(r.Applied && s.ContainsKey("cut_time_source_by_machine") && Fixture.Read(cfg, "cut_time_calibration.json")["par_model"] != null,
                "(g) teised failid (settings.json, cut_time_calibration.json) uuendatakse");
            check(!s.ContainsKey("config_version") && r.Plan.Warnings.Any(w => w.Contains("config_version")),
                "(g) config_version jääb kirjutamata, et uuendus prooviks pärast parandamist uuesti (hoiatus)");
        }

        // ── settings.json cut_time_source ≠ auto: plaan teab (dialoog pakub „Automaatne”) ─────────────
        {
            string cfg = Fixture.CreateUser2715(Path.Combine(root, "ltt-source"), (s, m, c) => s["cut_time_source"] = "ltt");
            var plan = ConfigUpgrade.Plan(cfg, defaults);
            var r = ConfigUpgrade.Apply(plan, cfg, Path.Combine(root, "ltt-source-b"));
            check(plan.CutTimeSource == "ltt" && r.Applied && (string?)Fixture.Read(cfg, "settings.json")["cut_time_source"] == "ltt",
                "cut_time_source „ltt”: uuendus ei muuda seda vaikselt (plaan annab selle dialoogile)");
            var choice = ConfigUpgrade.ApplyProfileChoice(cfg, defaults, new Dictionary<string, string> { ["disc"] = CutTimeProfiles.V2716 }, setCutTimeSourceAuto: true);
            check(choice.CutTimeSourceSetToAuto && (string?)Fixture.Read(cfg, "settings.json")["cut_time_source"] == "auto",
                "„Sea üldiseks allikaks Automaatne” muudab cut_time_source-i ainult „Rakenda” kutsel");
        }

        // ── Vaikefailid puuduvad → uuendust ei tehta, midagi ei kirjutata ─────────────
        {
            string cfg = Fixture.CreateUser2715(Path.Combine(root, "nodefaults"));
            var before = Fixture.Snapshot(cfg);
            var r = ConfigUpgrade.RunSilent(cfg, Path.Combine(root, "no-such-defaults"), Path.Combine(root, "nodefaults-b"), Path.Combine(root, "nodefaults-s.json"));
            check(!r.Applied && r.SkipReason.Contains("ConfigDefaults") && Fixture.Snapshot(cfg).All(kv => Fixture.SameBytes(kv.Value, before[kv.Key])),
                "ConfigDefaults puudub → RunSilent ei muuda midagi");
        }
    }

    private static byte[] ReadAll(ZipArchiveEntry entry)
    {
        using var s = entry.Open();
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }
}
