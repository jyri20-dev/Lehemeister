using System.Text.Json.Nodes;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Persistence;

/// <summary>human_factor.json hoidla: migratsioon (j), vigane fail (k), SyncLegacyToMachines (l), kontrolli reeglid, salvestus,
/// varukoopiad, eksport ja import. Kõik failid ajutises kaustas.</summary>
internal static class RepositoryTests
{
    static MachineConfig M(string id, double load = 0, double unload = 0, double clean = 0, double pallet = 0, double perPart = 0, bool visible = true)
        => new() { Id = id, Name = id, Visible = visible, Enabled = visible, HandlingSheetLoadMin = load, HandlingSheetUnloadMin = unload,
                   HandlingTableCleanMin = clean, HandlingPalletChangeMin = pallet, HandlingPerPartS = perPart };

    static string FilePath(string dir) => HumanFactorRepository.PathIn(dir);
    static string[] Backups(string dir) => Directory.GetFiles(dir, HumanFactorRepository.FileName + ".backup_*");
    static string NewDir()
    {
        string dir = Path.Combine(Path.GetTempPath(), "human-factor-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    /// <summary>Vaikeväärtuste JSON, milles <paramref name="edit"/> muudab ühte kohta.</summary>
    static string Mutated(Action<JsonObject> edit)
    {
        var node = JsonNode.Parse(HumanFactorConfig.Defaults().ToJson())!.AsObject();
        edit(node);
        return node.ToJsonString();
    }

    static bool HasError(string json, string sourcePart, IReadOnlyList<MachineConfig>? machines = null)
        => HumanFactorRepository.ValidateJson(json, machines).Any(i => i.Severity == Severity.Error && i.Source.Contains(sourcePart));
    static bool HasOnlyWarning(string json, string sourcePart, IReadOnlyList<MachineConfig>? machines = null)
    {
        var issues = HumanFactorRepository.ValidateJson(json, machines);
        return !issues.Any(i => i.Severity == Severity.Error) && issues.Any(i => i.Severity == Severity.Warning && i.Source.Contains(sourcePart));
    }

    public static async Task RunAsync(Action<bool, string> check)
    {
        var dirs = new List<string>();
        string Dir() { var d = NewDir(); dirs.Add(d); return d; }
        try
        {
            string today = DateTime.Now.ToString("yyyy-MM-dd");
            string defaultsJson = HumanFactorConfig.Defaults().ToJson();

            // ── (j) Migratsioon: fail puudub, masinal handling > 0 (ka peidetud masinal) ─────────────
            string dir1 = Dir();
            var machines = new List<MachineConfig>
            {
                M("disc", 2, 3, 0, 1.25, 45),
                M("star12"),
                M("peidus", perPart: 12, visible: false),
            };
            var (cfg1, w1) = await HumanFactorRepository.LoadAsync(dir1, machines);
            check(File.Exists(FilePath(dir1)) && Backups(dir1).Length == 0 && w1.Any(w => w.Contains("loodud vaikeväärtustest") && w.Contains("disc") && w.Contains("peidus")),
                "(j) fail puudub → luuakse vaikeväärtustest + migratsioon, logirida nimetab masinad: " + string.Join(" | ", w1));
            var legacy = cfg1.Machines["disc"].Legacy!;
            check(cfg1.IsLegacy("disc") && legacy.SheetLoadMin == 2 && legacy.SheetUnloadMin == 3 && legacy.TableCleanMin == 0 && legacy.PalletChangeMin == 1.25 && legacy.PerPartS == 45
                  && cfg1.Machines["disc"].MachineSide!.SheetCycleS == 28,
                "(j) handling > 0 → legacy-plokk täpselt samade arvudega (2 / 3 / 0 / 1,25 / 45), vaikeplokk (machine_side) alles");
            check(cfg1.IsLegacy("peidus") && cfg1.Machines["peidus"].Legacy!.PerPartS == 12,
                "(j) peidetud/väljalülitatud masin migreeritakse ka (LoadAsync saab kõik masinad)");
            check(!cfg1.IsLegacy("star12") && cfg1.Machines["star12"].Mode == null && cfg1.Machines["star12"].Legacy == null,
                "(j) kõik handling 0 → weighted (plokk muutmata)");
            var mf = cfg1.MigratedFrom!;
            check(mf.Source == "machines.json handling_*" && mf.AppVersion == "2.7.15" && mf.Date == today && mf.Machines.SequenceEqual(new[] { "disc", "peidus" }),
                "(j) migrated_from: source, date, app_version 2.7.15, machines [disc, peidus]");
            string saved1 = File.ReadAllText(FilePath(dir1));
            check(saved1.Contains("\"mode\": \"legacy\"") && saved1.Contains("\"pallet_change_min\": 1.25") && saved1.Contains("\"migrated_from\": {")
                  && HumanFactorConfig.FromJson(saved1).ToJson() == cfg1.ToJson() && !Directory.GetFiles(dir1, "*.tmp*").Any(),
                "(j) failis legacy-plokk ja migrated_from (punktiga et-EE lokaadis), ajutist faili ei jää");

            // Teine laadimine ei muuda midagi (idempotentne).
            byte[] bytes1 = File.ReadAllBytes(FilePath(dir1));
            var (cfg1b, w1b) = await HumanFactorRepository.LoadAsync(dir1, machines);
            check(File.ReadAllBytes(FilePath(dir1)).SequenceEqual(bytes1) && Backups(dir1).Length == 0 && cfg1b.ToJson() == cfg1.ToJson()
                  && !w1b.Any(w => w.Contains("migreeriti") || w.Contains("loodud")),
                "(j) teine laadimine ei muuda faili, varukoopiat ei tehta, uut migratsiooni pole (ainult kontrolli hoiatused): " + string.Join(" | ", w1b));

            // Kõik 0 → weighted, fail = vaikeväärtused.
            string dir2 = Dir();
            var (cfg2, _) = await HumanFactorRepository.LoadAsync(dir2, new[] { M("disc"), M("star12") });
            check(cfg2.ToJson() == defaultsJson && cfg2.MigratedFrom == null && cfg2.Machines.Values.All(b => b.Mode == null),
                "(j) kõik handling 0 → kõik kaalupõhised, fail = Defaults()");

            // Olemasolev fail ilma masina plokita + handling > 0 → legacy-plokk, salvestus varukoopiaga.
            string dir3 = Dir();
            await HumanFactorRepository.SaveAsync(dir3, HumanFactorConfig.Defaults());
            check(Backups(dir3).Length == 0 && File.ReadAllText(FilePath(dir3)).Replace("\n", "").Replace("\r", "") == defaultsJson.Replace("\r", "").Replace("\n", ""),
                "(j) SaveAsync uude kausta: fail = Defaults(), varukoopiat pole (eelmist faili polnud)");
            var (cfg3, w3) = await HumanFactorRepository.LoadAsync(dir3, new[] { M("uus_masin", load: 1.5), M("disc") });
            check(cfg3.IsLegacy("uus_masin") && cfg3.Machines["uus_masin"].Legacy!.SheetLoadMin == 1.5 && cfg3.Machines["uus_masin"].MachineSide == null
                  && cfg3.MigratedFrom!.Machines.SequenceEqual(new[] { "uus_masin" }) && !cfg3.IsLegacy("disc"),
                "(j) olemasolev fail ilma masina plokita + handling > 0 → legacy-plokk, migrated_from");
            check(Backups(dir3).Length == 1 && HumanFactorConfig.FromJson(File.ReadAllText(Backups(dir3)[0])).ToJson() == defaultsJson
                  && w3.Any(w => w.Contains("uus_masin") && w.Contains("varukoopia")),
                "(j) migreeritud fail salvestati atomaarselt, eelmine versioon human_factor.json.backup_<aeg>");
            byte[] bytes3 = File.ReadAllBytes(FilePath(dir3));
            await HumanFactorRepository.LoadAsync(dir3, new[] { M("uus_masin", load: 1.5), M("disc") });
            check(File.ReadAllBytes(FilePath(dir3)).SequenceEqual(bytes3) && Backups(dir3).Length == 1, "(j) olemasoleva faili migratsioon on idempotentne");

            // Kasutaja vahetas kaalupõhisele (mode weighted) → ei migreerita uuesti; migrated_from-is olev masin ilma mode'ita samuti mitte.
            var switched = HumanFactorConfig.FromJson(File.ReadAllText(FilePath(dir3)));
            switched.Machines["uus_masin"].Mode = "weighted";
            switched.Machines["uus_masin"].Legacy = null;
            await HumanFactorRepository.SaveAsync(dir3, switched);
            var (cfg3b, _) = await HumanFactorRepository.LoadAsync(dir3, new[] { M("uus_masin", load: 1.5) });
            check(!cfg3b.IsLegacy("uus_masin") && cfg3b.Machines["uus_masin"].Mode == "weighted", "(j) mode weighted (vahetatud) → handling > 0 ei migreeri uuesti");
            var removedMode = HumanFactorConfig.FromJson(File.ReadAllText(FilePath(dir3)));
            removedMode.Machines["uus_masin"].Mode = null;
            await HumanFactorRepository.SaveAsync(dir3, removedMode);
            var (cfg3c, _) = await HumanFactorRepository.LoadAsync(dir3, new[] { M("uus_masin", load: 1.5) });
            check(!cfg3c.IsLegacy("uus_masin"), "(j) masin on migrated_from-is → ploki mode puudumine ei migreeri teist korda");

            // ── (k) Vigane fail → vaikeväärtused + hoiatus, faili üle ei kirjutata ─────────────────
            var invalid = new (string Name, string Json)[]
            {
                ("vigane JSON", "{ \"schema\": \"finest.human_factor\", \"version\": 1, "),
                ("version 2", Mutated(n => n["version"] = 2)),
                ("kasvamatu max_kg", Mutated(n => n["sheet_classes"]![1]!["max_kg"] = 20)),
                ("viimane klass ilma null-ita", Mutated(n => n["part_classes"]![4]!["max_kg"] = 999)),
                ("sheet_classes puudub", Mutated(n => n.Remove("sheet_classes"))),
                ("part_classes null", Mutated(n => n["part_classes"] = null)),
            };
            foreach (var (name, json) in invalid)
            {
                string dir = Dir();
                File.WriteAllText(FilePath(dir), json);
                byte[] before = File.ReadAllBytes(FilePath(dir));
                var (cfg, warnings) = await HumanFactorRepository.LoadAsync(dir, new[] { M("disc") });
                check(cfg.ToJson() == defaultsJson && warnings.Count >= 1 && warnings[0].Contains("vigane") && warnings[0].Contains("faili üle ei kirjutatud")
                      && File.ReadAllBytes(FilePath(dir)).SequenceEqual(before) && Backups(dir).Length == 0,
                    $"(k) {name} → vaikeväärtused, hoiatus, fail muutmata: {warnings.FirstOrDefault()}");
                var (cfgLegacy, _) = await HumanFactorRepository.LoadAsync(dir, new[] { M("disc", load: 2, perPart: 30) });
                check(cfgLegacy.IsLegacy("disc") && cfgLegacy.Machines["disc"].Legacy!.PerPartS == 30 && File.ReadAllBytes(FilePath(dir)).SequenceEqual(before),
                    $"(k) {name}: handling > 0 masin jääb mälus legacy-režiimi (2.7.15 ajad ei kao), fail ikka muutmata");
            }

            // ── (l) SyncLegacyToMachines ──────────────────────────────────────────────────────────
            var syncCfg = HumanFactorConfig.Defaults();
            syncCfg.Machines["disc"].Mode = "legacy";
            syncCfg.Machines["disc"].Legacy = new HumanFactorLegacy { SheetLoadMin = 1, SheetUnloadMin = 2, TableCleanMin = 3, PalletChangeMin = 4, PerPartS = 5 };
            syncCfg.Machines["laser1"].Mode = "weighted";
            syncCfg.MigratedFrom = new HumanFactorMigration { Date = today, Machines = new() { "gaas" } };
            var syncMachines = new List<MachineConfig>
            {
                M("disc", 9, 9, 9, 9, 9),         // legacy → 1/2/3/4/5
                M("laser1", 7, 7, 7, 7, 7),       // kaalupõhine (mode weighted) → 0
                M("star12"),                      // kaalupõhine, handling 0 → 0
                M("gaas", 6, 0, 0, 0, 6),         // migrated_from-is, mode puudub (vahetatud) → 0
                M("ootel", 8, 0, 0, 0, 0),        // migreerimata (plokk ja migrated_from puuduvad) → puutumata
            };
            var synced = HumanFactorRepository.SyncLegacyToMachines(syncCfg, syncMachines);
            var byId = synced.ToDictionary(m => m.Id);
            check(ReferenceEquals(synced, syncMachines) && byId["disc"].HandlingSheetLoadMin == 1 && byId["disc"].HandlingSheetUnloadMin == 2 && byId["disc"].HandlingTableCleanMin == 3
                  && byId["disc"].HandlingPalletChangeMin == 4 && byId["disc"].HandlingPerPartS == 5,
                "(l) legacy väärtus → Handling* (1/2/3/4/5), sama loend (salvestab kutsuja täisloendiga)");
            check(new[] { "laser1", "star12", "gaas" }.All(id => !HumanFactorRepository.HasHandling(byId[id])),
                "(l) kaalupõhine → Handling* = 0 (ka migreeritud ja vahetatud masin)");
            check(byId["ootel"].HandlingSheetLoadMin == 8, "(l) migreerimata masina handling_* jääb puutumata (andmeid ei kustutata enne migratsiooni)");

            // ── Kontrolli reeglid (ptk 2.3) ───────────────────────────────────────────────────────
            check(HasError(Mutated(n => n["schema"] = "muu"), "schema") && HasError(Mutated(n => n["version"] = 0), "version") && HasError(Mutated(n => n.Remove("version")), "version"),
                "kontroll: vale schema, version 0 või puuduv → viga");
            check(HasError(Mutated(n => n["activities"]!["sheet_prepare"]!["min_per_sheet"] = -0.5), "activities.sheet_prepare.min_per_sheet")
                  && HasError(Mutated(n => n["conditions"] = new JsonArray(new JsonObject { ["activity"] = "part_handling", ["factor"] = -1, ["add_s"] = 0 })), "conditions[0].factor")
                  && HasError(Mutated(n => n["machines"]!["disc"]!["machine_side"]!["sheet_cycle_s"] = -28), "machines.disc.machine_side.sheet_cycle_s"),
                "kontroll: negatiivne aeg või tegur (ka tingimuses ja masina plokis) → viga");
            check(HasError(Mutated(n => n["activities"]!["sheet_unload"]!["unload_mode"] = "throw"), "unload_mode")
                  && HasError(Mutated(n => n["estimate"]!["sheet_count_mode"] = "round"), "sheet_count_mode")
                  && HasError(Mutated(n => n["final_check"]!["mode"] = "never"), "final_check.mode")
                  && HasError(Mutated(n => n["activities"]!["sheet_load"]!["class_table"] = "box_classes"), "class_table"),
                "kontroll: tundmatu unload_mode, sheet_count_mode, final_check.mode, class_table → viga");
            check(HasError(Mutated(n => n["estimate"]!["utilization_by_thickness"]![0]!["pct"] = 0), "utilization_by_thickness[0].pct")
                  && HasError(Mutated(n => n["estimate"]!["utilization_by_thickness"]![2]!["pct"] = 100.5), "utilization_by_thickness[2].pct")
                  && !HumanFactorRepository.ValidateJson(Mutated(n => n["estimate"]!["utilization_by_thickness"]![2]!["pct"] = 100)).Any(i => i.Severity == Severity.Error),
                "kontroll: utilization pct ∉ (0, 100] → viga; 100 lubatud");
            check(HasError(Mutated(n => n["part_classes"] = new JsonArray()), "part_classes") && HasError(Mutated(n => n["sheet_classes"]![1]!["max_kg"] = null), "sheet_classes[1].max_kg")
                  && HasError(Mutated(n => n["sheet_classes"]![2]!["max_kg"] = 35), "sheet_classes[2].max_kg"),
                "kontroll: tühi klassitabel, null keskel, võrdne max_kg (ei kasva) → viga");
            check(HasError(Mutated(n => n.Remove("sheet_classes")), "sheet_classes") && HasError(Mutated(n => n.Remove("part_classes")), "part_classes")
                  && HasError(Mutated(n => n["sheet_classes"] = null), "sheet_classes") && HasError(Mutated(n => n["part_classes"] = null), "part_classes"),
                "kontroll: juurtasemel puuduv või null sheet_classes/part_classes → viga (muidu klassiajad vaikselt 0)");
            var inheritClasses = Mutated(n => { n["machines"]!["disc"]!["sheet_classes"] = null; n["machines"]!["laser1"]!["part_classes"] = null; });
            check(!HumanFactorRepository.ValidateJson(inheritClasses).Any() && HumanFactorConfig.FromJson(inheritClasses).EffectiveFor("disc").SheetClasses.Count == 4
                  && HumanFactorConfig.FromJson(inheritClasses).EffectiveFor("laser1").PartClasses.Count == 5,
                "kontroll: masina plokis puuduv/null klassitabel pärib globaalse (ei ole viga)");
            string noUtilization = Mutated(n => n["estimate"]!.AsObject().Remove("utilization_by_thickness"));
            var noUtilizationCfg = HumanFactorConfig.FromJson(noUtilization);
            check(HasOnlyWarning(noUtilization, "estimate.utilization_by_thickness")
                  && HasOnlyWarning(Mutated(n => n["estimate"]!["utilization_by_thickness"] = new JsonArray()), "estimate.utilization_by_thickness")
                  && HasOnlyWarning(Mutated(n => n["machines"]!["disc"]!["estimate"]!["utilization_by_thickness"] = new JsonArray()), "machines.disc.estimate.utilization_by_thickness")
                  && JobTime.Utilization(noUtilizationCfg.EffectiveFor("disc").Estimate, 2) == 0.67 && JobTime.Utilization(noUtilizationCfg.Estimate, 15) == 0.58
                  && JobTime.Utilization(noUtilizationCfg.Estimate, 30) == 0.30,
                "kontroll: utilization_by_thickness puudub/tühi → hoiatus, hinnang vaiketabeliga 67 / 58 / 30 % (mitte 65 %)");
            check(HasError(Mutated(n => n["machines"]!["disc"]!["mode"] = "manual"), "machines.disc.mode") && HasError(Mutated(n => n["machines"]!["disc"]!["mode"] = "legacy"), "machines.disc.legacy")
                  && HasError(Mutated(n => n["machines"]!["disc"]!["estimate"]!["default_sheets"]![0]!["w"] = 0), "default_sheets[0].w")
                  && HasError(Mutated(n => n["estimate"]!["default_sheet"] = "suur"), "estimate.default_sheet")
                  && HasError(Mutated(n => n["pricing"]!["count_persons"] = "jah"), "human_factor.json"),
                "kontroll: tundmatu masina režiim, legacy ilma plokita, vaikelehe mõõt 0, vigane default_sheet, vale tüüp → viga");
            check(HasOnlyWarning(Mutated(n => n["activities"]!["sheet_prepare"]!["min_per_sheet"] = 61), "sheet_prepare.min_per_sheet")
                  && HasOnlyWarning(Mutated(n => n["part_classes"]![4]!["s"] = 601), "part_classes[4].s")
                  && HasOnlyWarning(Mutated(n => n["conditions"] = new JsonArray(new JsonObject { ["activity"] = "kohvi_keetmine", ["factor"] = 1, ["add_s"] = 0 })), "conditions[0].activity")
                  && HasOnlyWarning(defaultsJson, "machines.gaas", new[] { M("disc"), M("laser1"), M("star12"), M("fiiber") }),
                "kontroll: > 60 min lehe kohta, > 600 s detaili kohta, tundmatu tegevus tingimuses, tundmatu masina id → hoiatus (mitte viga)");
            // w1-check (integraatorile, valikuline): lõppkontroll kontrollib materjali ja paksust alati, loendist eemaldamine ei mõju.
            var onlyThickness = HumanFactorRepository.ValidateJson(Mutated(n => n["final_check"]!["require"] = new JsonArray("thickness")));
            check(HasOnlyWarning(Mutated(n => n["final_check"]!["require"] = new JsonArray("machine")), "final_check.require")
                  && HasOnlyWarning(Mutated(n => n["final_check"]!["require"] = new JsonArray()), "final_check.require")
                  && onlyThickness.Single(i => i.Source.Contains("final_check.require")).Message.StartsWith("puudub material:")
                  && !HumanFactorRepository.ValidateJson(Mutated(n => n["final_check"]!["require"] = new JsonArray(" Material", "THICKNESS", "gas"))).Any(),
                "kontroll: final_check.require ilma material/thickness-ita → hoiatus (lõppkontroll kontrollib neid alati); tõstutundetu, lisad lubatud");
            var shipped = await new SettingsRepository(Path.Combine(AppContext.BaseDirectory, "ConfigData")).LoadMachinesAsync();
            var shippedIssues = HumanFactorRepository.ValidateJson(defaultsJson, shipped);
            // 2.7.17 nc N3: tarnitud laud on masina enda failiväljadest (laser1 6000×2000, star12 6250×2600, fiiber 3106×1582), seega tarnitud
            // vaikelehed mahuvad lauale ja H23 hoiatust pole; vana laud 3000×1500 (K13) annab laser1 6000×2000 kohta endiselt hoiatuse.
            var oldBedMachines = shipped.Select(m => new MachineConfig { Id = m.Id, BedWidthMm = 3000, BedHeightMm = 1500 }).ToList();
            var oldBedIssues = HumanFactorRepository.ValidateJson(defaultsJson, oldBedMachines);
            check(shipped.Count == 5 && !shippedIssues.Any(i => i.Severity == Severity.Error)
                  && !shippedIssues.Any(i => i.Message.Contains("suurem kui masina laud"))
                  && oldBedIssues.Any(i => i.Source.Contains("machines.laser1.estimate") && i.Message.Contains("6000×2000") && i.Message.Contains("H23"))
                  && !shippedIssues.Any(i => i.Message.Contains("tundmatu masina")),
                "kontroll tarnitud machines.json-iga: vigu ega laua hoiatust pole (vaikelehed mahuvad lauale); vana laud 3000×1500 → laser1 6000×2000 hoiatus (H23, K13): "
                + string.Join(" | ", shippedIssues.Select(i => i.Source)));
            Func<string, IReadOnlyList<ValidationIssue>> validator = HumanFactorRepository.ValidateJson; // SettingsPackage.RegisterValidator (w1-config/w2-settings)
            check(validator(defaultsJson).Count == 0 && validator(Mutated(n => n["version"] = 2)).Any(i => i.Severity == Severity.Error),
                "kontroll: ValidateJson sobib meetodigrupina Func<string, IReadOnlyList<ValidationIssue>>-ks (seadete paketi validaator)");
            check(HumanFactorRepository.ValidateJson("[]").Any(i => i.Severity == Severity.Error) && HumanFactorRepository.ValidateJson("").Any(i => i.Severity == Severity.Error),
                "kontroll: juur massiiv või tühi tekst → viga");
            check(!HumanFactorRepository.ValidateJson("// kommentaar\n" + defaultsJson.TrimEnd().TrimEnd('}') + ", \"tulevane_voti\": {\"x\": 1} }").Any(i => i.Severity == Severity.Error)
                  && HumanFactorConfig.FromJson(defaultsJson.TrimEnd().TrimEnd('}') + ", \"tulevane_voti\": {\"x\": 1} }").ToJson().Contains("\"tulevane_voti\""),
                "kontroll: kommentaarid lubatud; tundmatu juurvõti säilib salvestusel");

            // ── Salvestus: varukoopiad (10 viimast), vigast ei salvestata ─────────────────────────
            string dir5 = Dir();
            var cfg5 = HumanFactorConfig.Defaults();
            for (int i = 0; i < 13; i++)
            {
                cfg5.Notes = $"salvestus {i}";
                await HumanFactorRepository.SaveAsync(dir5, cfg5);
            }
            var backups5 = Backups(dir5);
            check(backups5.Length == 10 && HumanFactorConfig.FromJson(File.ReadAllText(FilePath(dir5))).Notes == "salvestus 12"
                  && backups5.Select(b => HumanFactorConfig.FromJson(File.ReadAllText(b)).Notes).OrderBy(s => int.Parse(s.Split(' ')[1])).First() == "salvestus 2"
                  && !Directory.GetFiles(dir5, "*.tmp*").Any(),
                "salvestus: 13 salvestust → 10 viimast varukoopiat (salvestus 2…11), fail = viimane, ajutist faili ei jää");
            var bad = HumanFactorConfig.Defaults();
            bad.Estimate.SheetCountMode = "round";
            byte[] before5 = File.ReadAllBytes(FilePath(dir5));
            bool refused = false;
            try { await HumanFactorRepository.SaveAsync(dir5, bad); } catch (InvalidOperationException ex) { refused = ex.Message.Contains("sheet_count_mode"); }
            check(refused && File.ReadAllBytes(FilePath(dir5)).SequenceEqual(before5) && Backups(dir5).Length == 10, "salvestus: vigast seadistust ei salvestata (fail ja varukoopiad muutmata)");

            // ── Eksport ja import ────────────────────────────────────────────────────────────────
            string dir6 = Dir();
            await HumanFactorRepository.SaveAsync(dir6, HumanFactorConfig.Defaults());
            var exported = HumanFactorConfig.Defaults();
            exported.UpdatedBy = "Jüri";
            exported.Machines["disc"].MachineSide!.AutoLoader = true;
            string exportPath = Path.Combine(Dir(), "alamkaust", "inimfaktor_eksport.json");
            await HumanFactorRepository.ExportAsync(exported, exportPath);
            var (imported, importIssues) = await HumanFactorRepository.ImportAsync(dir6, exportPath);
            check(imported != null && imported.ToJson() == exported.ToJson() && imported.IsConfirmed && !importIssues.Any(i => i.Severity == Severity.Error)
                  && HumanFactorConfig.FromJson(File.ReadAllText(FilePath(dir6))).EffectiveFor("disc").MachineSide.AutoLoader == true && Backups(dir6).Length == 1,
                "eksport → import: sama sisu (kinnitus, auto_loader), eelmine fail varukoopiaks, asendus");
            string badImport = Path.Combine(Dir(), "vigane.json");
            File.WriteAllText(badImport, Mutated(n => n["version"] = 2));
            byte[] before6 = File.ReadAllBytes(FilePath(dir6));
            var (rejected, rejectIssues) = await HumanFactorRepository.ImportAsync(dir6, badImport);
            check(rejected == null && rejectIssues.Any(i => i.Severity == Severity.Error && i.Source.Contains("version")) && File.ReadAllBytes(FilePath(dir6)).SequenceEqual(before6) && Backups(dir6).Length == 1,
                "import: vigane fail (version 2) → keeldumine, olemasolev fail ja varukoopiad muutmata");
        }
        finally
        {
            foreach (var d in dirs)
                try { Directory.Delete(d, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
