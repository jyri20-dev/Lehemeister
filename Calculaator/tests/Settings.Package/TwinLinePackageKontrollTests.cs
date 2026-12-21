using System.Text.Json.Nodes;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Persistence;

/// <summary>
/// 2.7.28 TwinLine sõltumatu kontroll (kontroll/2728-twinline-b): seadete pakett, mille <c>twinline_beam_mm</c> on vahemikust (0–2) väljas (käsitsi muudetud fail): hoiatus eelvaates, väärtus piiratakse laadimisel 0–2 peale.
/// </summary>
static class TwinLinePackageKontrollTests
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

        SettingsPackageOptions Opts(string name) => new()
        {
            BackupsDir = Path.Combine(root, name + "-backups"),
            AssetsDir = Path.Combine(root, name + "-assets"),
            StateFile = Path.Combine(root, name + "-state", "upgrade_state.json"),
            DefaultsDir = defaults,
            RunUpgrade = null,
        };
        string Copy(string from, string to)
        {
            Directory.CreateDirectory(to);
            foreach (var f in Directory.GetFiles(from, "*.json")) File.Copy(f, Path.Combine(to, Path.GetFileName(f)), overwrite: true);
            return to;
        }

        // Vahemikust väljas väärtus on (nagu kõigil teistel arvuseadetel) hoiatus, mitte viga: pakett imporditakse, aga laadija piirab väärtuse 0–2 peale,
        // nii et kahe detaili vahe ei saa kunagi olla üle 2 mm ega alla 0 (nesting ei lähe katki).
        foreach (var (bad, expected) in new[] { ("5", 2.0), ("-0.5", 0.0), ("2.0001", 2.0) })
        {
            string src = Copy(defaults, Path.Combine(root, "src-" + bad));
            var ss = Fixture.Read(src, "settings.json").AsObject();
            ss["twinline_beam_mm"] = JsonNode.Parse(bad);
            Fixture.Write(src, "settings.json", ss);
            string zip = Path.Combine(root, "out", "bad" + bad + ".zip");
            SettingsPackage.Export(src, new SettingsPackageExportOptions { AppVersion = ConfigUpgrade.TargetVersion, Source = "TEST-PC" }, zip);
            string target = Copy(defaults, Path.Combine(root, "target-" + bad));
            var opts = Opts("bad" + bad);
            var preview = SettingsPackage.Open(zip, target, opts);
            bool warned = preview["settings.json"]!.Issues.Any(i => i.Severity == Severity.Warning && i.Message.Contains("twinline_beam_mm"));
            SettingsPackage.Apply(preview, preview.DefaultSelection, target, opts);
            var loaded = new SettingsRepository(target).LoadSettingsAsync().GetAwaiter().GetResult();
            check(preview.IsValid && warned && Math.Abs(loaded.TwinLineBeamMm - expected) < 1e-12,
                $"pakett twinline_beam_mm = {bad}: hoiatus eelvaates, import käib ja laaditud kiire laius on piiratud ({loaded.TwinLineBeamMm} mm, ootus {expected})");
        }
        // Vahemiku servad liiguvad paketiga
        foreach (string edge in new[] { "0", "2" })
        {
            string src = Copy(defaults, Path.Combine(root, "src-edge" + edge));
            var ss = Fixture.Read(src, "settings.json").AsObject();
            ss["twinline_beam_mm"] = JsonNode.Parse(edge);
            Fixture.Write(src, "settings.json", ss);
            string zip = Path.Combine(root, "out", "edge" + edge + ".zip");
            SettingsPackage.Export(src, new SettingsPackageExportOptions { AppVersion = ConfigUpgrade.TargetVersion, Source = "TEST-PC" }, zip);
            string target = Copy(defaults, Path.Combine(root, "target-edge" + edge));
            var opts = Opts("edge" + edge);
            var preview = SettingsPackage.Open(zip, target, opts);
            SettingsPackage.Apply(preview, preview.DefaultSelection, target, opts);
            var loaded = new SettingsRepository(target).LoadSettingsAsync().GetAwaiter().GetResult();
            check(preview.IsValid && Math.Abs(loaded.TwinLineBeamMm - double.Parse(edge, System.Globalization.CultureInfo.InvariantCulture)) < 1e-12,
                $"pakett twinline_beam_mm = {edge}: vahemiku serv on korras ja jõuab sihtarvutisse");
        }
    }
}
