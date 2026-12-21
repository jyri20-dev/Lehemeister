using System.Text.Json.Nodes;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Persistence;

/// <summary>
/// 2.7.28 TwinLine kiire laius (<c>twinline_beam_mm</c>) seadete paketis: seade liigub paketiga teise arvutisse (eelvaade näitab muutust
/// võtme kaupa); 2.7.17 pakett (võtmeta, config_version 2.7.17) on 2.7.28-s vana allikas – import käivitab uuenduse ja lisab võtme
/// vaikeväärtusega 0,125, paketi enda väärtused jäävad. Kõik ajutises kaustas.
/// </summary>
static class TwinLinePackageTests
{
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

        check(Math.Abs((double)codeDefaults["twinline_beam_mm"]! - 0.125) < 1e-12, "koodi vaikeväärtused serialiseeritult: twinline_beam_mm 0.125");

        // ── 2.7.28 → 2.7.28: kasutaja kiire laius liigub paketiga ─────────────────────────────
        {
            string src = Copy(defaults, Path.Combine(root, "src2728"));
            var ss = Fixture.Read(src, "settings.json").AsObject();
            ss["twinline_beam_mm"] = 0.2;
            Fixture.Write(src, "settings.json", ss);
            string zip = Path.Combine(root, "out", "twinline.zip");
            var export = SettingsPackage.Export(src, new SettingsPackageExportOptions { AppVersion = ConfigUpgrade.TargetVersion, Source = "TEST-PC" }, zip);
            string target = Copy(defaults, Path.Combine(root, "target2728"));
            var preview = SettingsPackage.Open(zip, target, Opts("t2728", upgrade: null));
            var items = preview["settings.json"]!.Diff.Groups.SelectMany(g => g.Items).ToList();
            var beam = items.Where(i => i.Path == "twinline_beam_mm").ToList();
            check(export.IncludedFiles.Contains("settings.json") && preview.IsValid && !preview.IsLegacySource && beam.Count == 1 && (beam[0].NewValue ?? "").Contains("0.2") && items.Count == 1,
                "pakett 2.7.28 → 2.7.28: ei ole vana allikas; eelvaade näitab ühe muutuse – twinline_beam_mm → " + beam.FirstOrDefault()?.NewValue);
            var applied = SettingsPackage.Apply(preview, preview.DefaultSelection, target, Opts("t2728", upgrade: null));
            var loaded = new SettingsRepository(target).LoadSettingsAsync().GetAwaiter().GetResult();
            check(applied.Upgrade == null && Math.Abs(loaded.TwinLineBeamMm - 0.2) < 1e-12 && loaded.ConfigVersion == ConfigUpgrade.TargetVersion,
                "pakett 2.7.28 → 2.7.28: pärast importi on sihtarvutis kiire laius 0,2 mm nagu lähtearvutis (uuendust ei käivitata)");
        }

        // ── 2.7.17 pakett 2.7.28-sse: vana allikas → uuendus lisab twinline_beam_mm ─────────────────────────────
        {
            string src = Copy(defaults, Path.Combine(root, "src2717"));
            var ss = Fixture.Read(src, "settings.json").AsObject();
            ss.Remove("twinline_beam_mm");
            ss["config_version"] = "2.7.17";
            ss["margin_pct"] = 31.0;
            Fixture.Write(src, "settings.json", ss);
            string zip = Path.Combine(root, "out", "twinline2717.zip");
            SettingsPackage.Export(src, new SettingsPackageExportOptions { AppVersion = "2.7.17", Source = "VANA-PC" }, zip);
            string target = Copy(defaults, Path.Combine(root, "target2717"));
            var opts = Opts("t2717", upgrade: null);
            var preview = SettingsPackage.Open(zip, target, opts);
            var removed = preview["settings.json"]!.Diff.Groups.SelectMany(g => g.Items)
                .Where(i => i.Kind == ConfigChangeKind.Removed && i.Path == "twinline_beam_mm").ToList();
            check(preview.IsValid && preview.IsLegacySource && preview["settings.json"]!.UpgradePreview && removed.Count == 0,
                "pakett 2.7.17 → 2.7.28: vana allikas (config_version 2.7.17 < 2.7.28); eelvaade näitab seisu pärast uuendust – twinline_beam_mm ei „eemaldu”");
            var applied = SettingsPackage.Apply(preview, preview.DefaultSelection, target, opts);
            var ts = Fixture.Read(target, "settings.json").AsObject();
            check(applied.Upgrade != null && applied.Upgrade.Applied && Math.Abs(Fixture.Num(ts["twinline_beam_mm"]) - 0.125) < 1e-12
                  && (string?)ts["config_version"] == ConfigUpgrade.TargetVersion && Fixture.Num(ts["margin_pct"]) == 31,
                "pakett 2.7.17 → 2.7.28: pärast importi lisas uuendus twinline_beam_mm 0,125, config_version 2.7.28, paketi margin_pct 31 alles");
        }
    }
}
