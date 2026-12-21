using System.Text.Json.Nodes;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Infrastructure.Persistence;

static class TimeAdjustmentPackageTests
{
    public static void Run(Action<bool, string> check, string root)
    {
        string source = Fixture.CreateDefaults(Path.Combine(root, "source"));
        string target = Fixture.CreateDefaults(Path.Combine(root, "target"));
        var settings = Fixture.Read(source, "settings.json").AsObject();
        settings["config_version"] = ConfigUpgrade.TargetVersion;
        settings["cut_time_adjustments"] = JsonNode.Parse("""
            [{"material_group":"must_teras","thickness_mm":3,"percent":20,"minutes_per_part":0.5}]
            """);
        Fixture.Write(source, "settings.json", settings);
        string zip = Path.Combine(root, "time-additions.zip");
        var exported = SettingsPackage.Export(source,
            new SettingsPackageExportOptions { AppVersion = ConfigUpgrade.TargetVersion, Source = "TEST-PC" }, zip);
        var options = new SettingsPackageOptions
        {
            BackupsDir = Path.Combine(root, "backups"), AssetsDir = Path.Combine(root, "assets"),
            StateFile = Path.Combine(root, "state.json"), DefaultsDir = target, RunUpgrade = false
        };
        var preview = SettingsPackage.Open(zip, target, options);
        check(exported.IncludedFiles.Contains("settings.json") && preview.IsValid,
            "time additions package: valid export and import preview");
        SettingsPackage.Apply(preview, preview.DefaultSelection, target, options);
        var imported = new SettingsRepository(target, false).LoadSettingsAsync().GetAwaiter().GetResult();
        check(imported.CutTimeAdjustments.Count == 1 && imported.CutTimeAdjustments[0].MaterialGroup == "must_teras"
            && imported.CutTimeAdjustments[0].ThicknessMm == 3 && imported.CutTimeAdjustments[0].Percent == 20
            && imported.CutTimeAdjustments[0].MinutesPerPart == 0.5,
            "time additions package: material, thickness, percentage and minutes survive transfer to another computer");
    }
}
