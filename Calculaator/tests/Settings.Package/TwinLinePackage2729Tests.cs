using System.Text.Json.Nodes;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Persistence;

/// <summary>
/// 2.7.29 masina väli <c>twinline</c> (machines.json) seadete paketis: teisele arvutile liigub masina TwinLine'i luba (eelvaade näitab muutust masina ja
/// välja kaupa); 2.7.28 pakett (masinatel twinline'i pole, config_version 2.7.28) on 2.7.29-s vana allikas – import käivitab uuenduse ja lisab võtme
/// tarnitud väärtusega (Laser 1 ja Star 12 sees), paketi enda muud masinaväärtused jäävad. Kõik ajutises kaustas.
/// </summary>
static class TwinLinePackage2729Tests
{
    static readonly string[] OnIds = { "laser1", "star12" };

    public static void Run(Action<bool, string> check, string root)
    {
        Directory.CreateDirectory(root);
        string defaults = Fixture.CreateDefaults(Path.Combine(root, "defaults"));
        var codeDefaults = JsonNode.Parse(SettingsRepository.SerializeSettings(new AppSettings()))!.AsObject();
        var ds = Fixture.Read(defaults, "settings.json").AsObject();
        ds.Remove("config_version");
        foreach (var key in PerformanceSettings.Keys) ds[key] = codeDefaults[key]?.DeepClone();
        ds["twinline_beam_mm"] = codeDefaults["twinline_beam_mm"]?.DeepClone();
        ds["config_version"] = ConfigUpgrade.TargetVersion;
        Fixture.Write(defaults, "settings.json", ds);
        var dm = Fixture.Read(defaults, "machines.json").AsArray();
        foreach (var id in Fixture.MachineIds) Fixture.Machine(dm, id)["twinline"] = OnIds.Contains(id);
        Fixture.Write(defaults, "machines.json", dm);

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

        // ── 2.7.29 → 2.7.29: masina TwinLine'i luba liigub paketiga ─────────────────────────────
        {
            string src = Copy(defaults, Path.Combine(root, "src2729"));
            var machines = Fixture.Read(src, "machines.json").AsArray();
            Fixture.Machine(machines, "disc")["twinline"] = true;      // Jüri lubas Discil
            Fixture.Machine(machines, "star12")["twinline"] = false;   // ja keelas Star 12-l
            Fixture.Write(src, "machines.json", machines);
            string zip = Path.Combine(root, "out", "twinline2729.zip");
            var export = SettingsPackage.Export(src, new SettingsPackageExportOptions { AppVersion = ConfigUpgrade.TargetVersion, Source = "TEST-PC" }, zip);
            string target = Copy(defaults, Path.Combine(root, "target2729"));
            var preview = SettingsPackage.Open(zip, target, Opts("t2729", upgrade: null));
            var items = preview["machines.json"]!.Diff.Groups.SelectMany(g => g.Items).Where(i => i.Path.Contains("twinline")).ToList();
            check(export.IncludedFiles.Contains("machines.json") && preview.IsValid && !preview.IsLegacySource && items.Count == 2,
                "pakett 2.7.29 → 2.7.29: ei ole vana allikas; eelvaade näitab kaks twinline muutust (disc → true, star12 → false): " + string.Join("; ", items.Select(i => i.Path + " " + i.OldValue + "→" + i.NewValue)));
            var applied = SettingsPackage.Apply(preview, preview.DefaultSelection, target, Opts("t2729", upgrade: null));
            var loaded = new SettingsRepository(target).LoadMachinesAsync().GetAwaiter().GetResult().ToDictionary(m => m.Id);
            check(applied.Upgrade == null && loaded["disc"].TwinLine && !loaded["star12"].TwinLine && loaded["laser1"].TwinLine && !loaded["gaas"].TwinLine,
                "pakett 2.7.29 → 2.7.29: pärast importi on sihtarvutis Disc TwinLine sees ja Star 12 väljas nagu lähtearvutis");
        }

        // ── 2.7.28 pakett 2.7.29-sse: vana allikas → uuendus lisab twinline ─────────────────────────
        {
            string src = Copy(defaults, Path.Combine(root, "src2728"));
            var ss = Fixture.Read(src, "settings.json").AsObject();
            ss["config_version"] = "2.7.28";
            ss["margin_pct"] = 31.0;
            Fixture.Write(src, "settings.json", ss);
            var machines = Fixture.Read(src, "machines.json").AsArray();
            foreach (var id in Fixture.MachineIds) ((JsonObject)Fixture.Machine(machines, id)).Remove("twinline");
            Fixture.Machine(machines, "disc")["hourly_rate"] = 123.0;
            Fixture.Write(src, "machines.json", machines);
            string zip = Path.Combine(root, "out", "twinline2728.zip");
            SettingsPackage.Export(src, new SettingsPackageExportOptions { AppVersion = "2.7.28", Source = "VANA-PC" }, zip);
            string target = Copy(defaults, Path.Combine(root, "target2728"));
            var opts = Opts("t2728", upgrade: null);
            var preview = SettingsPackage.Open(zip, target, opts);
            var removed = preview["machines.json"]!.Diff.Groups.SelectMany(g => g.Items)
                .Where(i => i.Kind == ConfigChangeKind.Removed && i.Path.Contains("twinline")).ToList();
            check(preview.IsValid && preview.IsLegacySource && removed.Count == 0,
                "pakett 2.7.28 → 2.7.29: vana allikas (config_version 2.7.28 < 2.7.29); eelvaade näitab seisu pärast uuendust – twinline ei „eemaldu”");
            var applied = SettingsPackage.Apply(preview, preview.DefaultSelection, target, opts);
            var loaded = new SettingsRepository(target).LoadMachinesAsync().GetAwaiter().GetResult().ToDictionary(m => m.Id);
            var tm = Fixture.Read(target, "machines.json").AsArray();
            check(applied.Upgrade != null && applied.Upgrade.Applied && (bool?)Fixture.Machine(tm, "laser1")["twinline"] == true && (bool?)Fixture.Machine(tm, "disc")["twinline"] == false
                  && loaded["star12"].TwinLine && !loaded["gaas"].TwinLine && loaded["disc"].HourlyRate == 123,
                "pakett 2.7.28 → 2.7.29: pärast importi lisas uuendus masinatele twinline (Laser 1 ja Star 12 sees), paketi disc hourly_rate 123 alles");
        }
    }
}
