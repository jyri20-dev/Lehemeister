using System.Text.Json.Nodes;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Persistence;

/// <summary>
/// 2.7.17 jõudluse võtmed (<c>perf_*</c>) seadete paketis: need on settings.json-is ja liiguvad paketiga teise arvutisse (eelvaade
/// näitab muutust võtme kaupa); 2.7.16 pakett (võtmeteta, config_version 2.7.16) on 2.7.17-s vana allikas – import käivitab
/// konfiguratsiooni uuenduse, mis lisab võtmed vaikeväärtustega ilma profiilivalikut küsimata.
/// </summary>
static class Perf2717PackageTests
{
    public static void Run(Action<bool, string> check, string root)
    {
        Directory.CreateDirectory(root);
        // Sünteetiline 2.7.17 ConfigDefaults = 2.7.16 vaikefailid + jõudluse võtmed koodi vaikeväärtustega + versioon.
        string defaults = Fixture.CreateDefaults(Path.Combine(root, "defaults"));
        var codeDefaults = JsonNode.Parse(SettingsRepository.SerializeSettings(new AppSettings()))!.AsObject();
        var ds = Fixture.Read(defaults, "settings.json").AsObject();
        ds.Remove("config_version");
        foreach (var key in PerformanceSettings.Keys) ds[key] = codeDefaults[key]?.DeepClone();
        ds["config_version"] = ConfigUpgrade.TargetVersion;                 // 2.7.28: sama versioon mis koodil (2.7.17 oli enne twinline_beam_mm lisamist)
        Fixture.Write(defaults, "settings.json", ds);

        SettingsPackageOptions Opts(string name, bool? upgrade) => new()
        {
            BackupsDir = Path.Combine(root, name + "-backups"),
            AssetsDir = Path.Combine(root, name + "-assets"),
            StateFile = Path.Combine(root, name + "-state", "upgrade_state.json"),
            DefaultsDir = defaults,
            RunUpgrade = upgrade,
        };
        string Copy(string from, string to)
        {
            Directory.CreateDirectory(to);
            foreach (var f in Directory.GetFiles(from, "*.json")) File.Copy(f, Path.Combine(to, Path.GetFileName(f)), overwrite: true);
            return to;
        }

        // ── 2.7.17 → 2.7.17: kasutaja jõudluse seaded liiguvad paketiga ─────────────────────────────
        {
            string src = Copy(defaults, Path.Combine(root, "src2717"));
            var ss = Fixture.Read(src, "settings.json").AsObject();
            ss["perf_nest_memory_mode"] = "mb"; ss["perf_nest_memory_mb"] = 8192; ss["perf_nest_cpu_mode"] = "count"; ss["perf_nest_cpu_count"] = 6;
            ss["perf_nest_priority"] = "idle"; ss["perf_render_mode"] = "software"; ss["perf_redraw_min_interval_ms"] = 750; ss["perf_log_heartbeat_s"] = 0;
            ss["perf_failed_runs_keep"] = 12;
            Fixture.Write(src, "settings.json", ss);
            string zip = Path.Combine(root, "out", "perf2717.zip");
            var export = SettingsPackage.Export(src, new SettingsPackageExportOptions { AppVersion = ConfigUpgrade.TargetVersion, Source = "TEST-PC" }, zip);
            string target = Copy(defaults, Path.Combine(root, "target2717"));
            var preview = SettingsPackage.Open(zip, target, Opts("t2717", upgrade: null));
            var items = preview["settings.json"]!.Diff.Groups.SelectMany(g => g.Items).ToList();
            var perfItems = items.Where(i => i.Path.StartsWith("perf_", StringComparison.Ordinal)).ToList();
            check(export.IncludedFiles.Contains("settings.json") && preview.IsValid && !preview.IsLegacySource && preview["settings.json"]!.State == ConfigFileState.Changed
                  && perfItems.Any(i => i.Path == "perf_nest_memory_mb" && i.NewValue == "8192") && perfItems.Any(i => i.Path == "perf_render_mode" && (i.NewValue ?? "").Contains("software"))
                  && perfItems.Count == 9,
                "pakett 2.7.17 → 2.7.17: ei ole vana allikas; eelvaade näitab 9 muudetud jõudluse võtit võtme kaupa: "
                + string.Join(", ", perfItems.Select(i => $"{i.Path} → {i.NewValue}")));
            var applied = SettingsPackage.Apply(preview, preview.DefaultSelection, target, Opts("t2717", upgrade: null));
            var loaded = new SettingsRepository(target).LoadSettingsAsync().GetAwaiter().GetResult();
            check(applied.Upgrade == null && loaded.PerfNestMemoryMode == "mb" && loaded.PerfNestMemoryMb == 8192 && loaded.PerfNestCpuMode == "count" && loaded.PerfNestCpuCount == 6
                  && loaded.PerfNestPriority == "idle" && loaded.PerfRenderMode == "software" && loaded.PerfRedrawMinIntervalMs == 750 && loaded.PerfLogHeartbeatS == 0
                  && loaded.PerfFailedRunsKeep == 12 && loaded.PerfNestMemoryPct == 50 && loaded.PerfNestCpuReserve == 1 && loaded.ConfigVersion == ConfigUpgrade.TargetVersion,
                "pakett 2.7.17 → 2.7.17: pärast importi on sihtarvutis kõik 11 jõudluse seadet nagu lähtearvutis (uuendust ei käivitata)");
            // Teise arvuti 8192 MB on väikese mäluga arvutis piiratud arvuti mäluga (PerformanceSettings), mitte paketis.
            check(PerformanceSettings.NestMemoryLimitBytes(loaded, 4L << 30, 2L << 30) == 4L << 30 && PerformanceSettings.NestCpuCount(loaded, 4) == 4,
                "imporditud 8192 MB ja 6 tuuma 4 GB / 4 tuumaga arvutis → piir 4 GB ja 4 tuuma (arvutist suuremat väärtust ei kasutata)");
        }

        // ── 2.7.16 pakett 2.7.17-sse: vana allikas → uuendus lisab jõudluse võtmed ─────────────────────────────
        {
            string src = Fixture.CreateDefaults(Path.Combine(root, "src2716"));        // sünteetiline 2.7.16 paigaldus (config_version 2.7.16)
            var ss = Fixture.Read(src, "settings.json").AsObject();
            ss["margin_pct"] = 31.0;
            Fixture.Write(src, "settings.json", ss);
            string zip = Path.Combine(root, "out", "perf2716.zip");
            SettingsPackage.Export(src, new SettingsPackageExportOptions { AppVersion = "2.7.16", Source = "VANA-PC" }, zip);
            string target = Copy(defaults, Path.Combine(root, "target2716"));
            var opts = Opts("t2716", upgrade: null);
            var preview = SettingsPackage.Open(zip, target, opts);
            var removed = preview["settings.json"]!.Diff.Groups.SelectMany(g => g.Items)
                .Where(i => i.Kind == ConfigChangeKind.Removed && i.Path.StartsWith("perf_", StringComparison.Ordinal)).ToList();
            check(preview.IsValid && preview.IsLegacySource && preview["settings.json"]!.UpgradePreview && removed.Count == 0,
                "pakett 2.7.16 → 2.7.17: vana allikas (config_version 2.7.16 < 2.7.17); eelvaade näitab seisu pärast uuendust – jõudluse võtmed ei „eemaldu”");
            var applied = SettingsPackage.Apply(preview, preview.DefaultSelection, target, opts);
            var ts = Fixture.Read(target, "settings.json").AsObject();
            check(applied.Upgrade != null && applied.Upgrade.Applied && !applied.ProfileChoicePending && PerformanceSettings.Keys.All(ts.ContainsKey)
                  && (string?)ts["perf_nest_memory_mode"] == "auto" && (int)ts["perf_nest_memory_pct"]! == 50 && (string?)ts["perf_nest_priority"] == "below_normal"
                  && (string?)ts["config_version"] == ConfigUpgrade.TargetVersion && Fixture.Num(ts["margin_pct"]) == 31
                  && !ConfigUpgrade.IsProfileChoicePending(opts.StateFile!, target),
                "pakett 2.7.16 → 2.7.17: pärast importi lisas uuendus 11 jõudluse võtit vaikeväärtustega, config_version 2.7.17, paketi margin_pct 31 alles, profiilivalikut ei küsita");
        }
    }
}
