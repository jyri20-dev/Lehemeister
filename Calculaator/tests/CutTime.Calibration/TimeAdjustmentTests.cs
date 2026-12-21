using System.Text.Json;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Infrastructure.Persistence;
using FinestSteelCalculator.Infrastructure.Services;

internal static class TimeAdjustmentTests
{
    public static async Task Run(Action<bool, string> check, IReadOnlyList<TechnologyRule> rules,
        IReadOnlyDictionary<string, MachineConfig> machines, CutTimeCalibration calibration)
    {
        string dir = Path.Combine(Path.GetTempPath(), "Calculaator-time-adjustments-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var repo = new SettingsRepository(dir, useSharedServer: false);
        async Task<AppSettings> Load(string entries)
        {
            await File.WriteAllTextAsync(Path.Combine(dir, "settings.json"),
                "{ \"unrelated\": 42, \"cut_time_adjustments\": " + entries + " }");
            return await repo.LoadSettingsAsync();
        }
        bool Near(double actual, double expected) => Math.Abs(actual - expected) < 0.0002;
        var originalPar = calibration.Par;
        calibration.Par = BySoftParTests.SyntheticTableFor(new[] { machines["star12"].Id });
        try
        {
            var empty = await Load("[]");
            var adjusted = await Load("""[{"material_group":" MUST_TERAS ","thickness_mm":3,"percent":20,"minutes_per_part":0.5},{"material_group":"must_teras","thickness_mm":4,"percent":20,"minutes_per_part":0.5}]""");
            var mat = new MaterialConfig { Key = "synthetic-steel-3", Group = "must_teras", Mark = "S355", ThicknessMm = 3, Density = 7.85 };
            var machine = JsonSerializer.Deserialize<MachineConfig>(JsonSerializer.Serialize(machines["star12"]))!;
            machine.SetupTimeMin = 4;
            machine.HandlingPerPartS = 30;
            machine.HourlyRate = 60;
            foreach (var source in new[] { "rules", "calibration", "ltt", "bysoft_par" })
            {
                double thickness = source == "bysoft_par" ? 4 : 3;
                mat.ThicknessMm = thickness;
                var ltt = Golden2715.SyntheticLtt();
                machine.LttGroup = "TC44";
                machine.LttPowerW = 24000;
                machine.LttEnabled = true;
                empty.CutTimeSourceByMachine = new() { [machine.Id] = new() { source } };
                adjusted.CutTimeSourceByMachine = new() { [machine.Id] = new() { source } };
                foreach (int quantity in new[] { 1, 4, 7 })
                {
                    CalcResult Price(AppSettings s) => PricingService.Calculate(300, 200, 60000, 1000, thickness, 1, quantity,
                        mat, machine, s, rules, calibration, "N2", ltt);
                    var baseline = Price(empty);
                    var result = Price(adjusted);
                    string expectedKind = source == "ltt" ? "ltt" : source;
                    check(result.CutTimeSourceKind == expectedKind, $"Time adjustment: actually selects {source} ({result.CutTimeSourceKind})");
                    check(Math.Abs(result.CutTimeMin * quantity - (baseline.CutTimeMin * 1.2 + 0.5) * quantity) < 0.0002 * quantity,
                        $"Time adjustment: {source}, qty {quantity}, percent plus minutes once per piece");
                    check(result.SetupTimeMin == baseline.SetupTimeMin && result.HumanFactorMin == baseline.HumanFactorMin,
                        $"Time adjustment: {source}, setup and handling unchanged");
                    check(Near(result.CutCostEur - baseline.CutCostEur, (result.CutTimeMin - baseline.CutTimeMin) * machine.HourlyRate / 60),
                        $"Time adjustment: {source}, corrected machine cost");
                    check(Math.Abs(result.CutTimeMin - result.CutTimeCutOnly - result.CutTimePierceMin
                        - result.CutTimeRapidMin - result.CutTimeAdjustmentMin) < 0.0003,
                        $"Time adjustment: {source}, explicit audit component balances total");
                    var again = PricingService.ApplyQuantityCosts(result.Clone(), quantity, machine, adjusted);
                    check(JsonSerializer.Serialize(result) == JsonSerializer.Serialize(again), $"Time adjustment: {source}, repeat pricing is idempotent");
                }
            }
            mat.ThicknessMm = 3;
            var exactMachine = new MachineConfig { Id = "exact", HourlyRate = 60 };
            var exactCalibration = new CutTimeCalibration
            {
                MaterialRules = calibration.MaterialRules,
                Entries = new() { new() { MachineId = "exact", Family = "must_teras", Gas = "N2", ThicknessMm = 3,
                    CutSpeedMmMin = 400, N = 100 } }
            };
            adjusted.CutTimeSourceByMachine = new() { ["exact"] = new() { "calibration" } };
            var exact = PricingService.Calculate(300, 200, 60000, 1000, 3, 1, 4, mat, exactMachine, adjusted, rules, exactCalibration, "N2");
            check(exact.CutTimeSourceKind == "calibration" && exact.CutTimeMin * 4 == 14,
                "Time adjustment: approved example 10 min +20% +4×0.5 min =14 min");
            var baselineRules = new AppSettings { CutTimeSourceByMachine = new() { [machine.Id] = new() { "rules" } } };
            CalcResult Rules(AppSettings s, MaterialConfig? material = null, double t = 3) =>
                PricingService.Calculate(300, 200, 60000, 1000, t, 1, mat: material ?? mat, machine: machine,
                    settings: s, technologies: rules, calibration: calibration, gas: "N2");
            foreach (var value in new[] { (Pct: 20, Min: 0.0), (Pct: 0, Min: 0.5), (Pct: 0, Min: 0.0) })
            {
                var settings = await Load(JsonSerializer.Serialize(new[] { new { material_group = "must_teras", thickness_mm = 3, percent = value.Pct, minutes_per_part = value.Min } }));
                settings.CutTimeSourceByMachine = baselineRules.CutTimeSourceByMachine;
                check(Near(Rules(settings).CutTimeMin, Rules(baselineRules).CutTimeMin * (1 + value.Pct / 100.0) + value.Min),
                    $"Time adjustment: independent percent {value.Pct} and minutes {value.Min}");
            }
            adjusted.CutTimeSourceByMachine = baselineRules.CutTimeSourceByMachine;
            var other = new MaterialConfig { Group = "alumiinium", Mark = "AW5754", ThicknessMm = 3, Density = 2.7 };
            check(Rules(adjusted, other).CutTimeMin == Rules(baselineRules, other).CutTimeMin, "Time adjustment: other material group unchanged");
            check(Rules(adjusted, t: 3.01).CutTimeMin == Rules(baselineRules, t: 3.01).CutTimeMin, "Time adjustment: nearby thickness not interpolated");
            await repo.SaveSettingsAsync(adjusted);
            var loaded = await repo.LoadSettingsAsync();
            check(Near(Rules(loaded).CutTimeMin, Rules(adjusted).CutTimeMin), "Time adjustment: save/load roundtrip");
            using var saved = JsonDocument.Parse(SettingsRepository.SerializeSettings(loaded));
            check(saved.RootElement.GetProperty("cut_time_adjustments")[0].GetProperty("percent").GetDouble() == 20
                && saved.RootElement.GetProperty("unrelated").GetInt32() == 42, "Time adjustment: export persists rules and unknown settings");
            string Hash(AppSettings s) => PricingService.MakeInputHash(300, 200, 3, 4, mat.Key, 1000, 1, machine, s);
            check(Hash(loaded) != Hash(baselineRules), "Time adjustment: nonzero table changes audit hash");
            var zero = await Load("""[{"material_group":"must_teras","thickness_mm":3,"percent":0,"minutes_per_part":0}]""");
            zero.CutTimeSourceByMachine = baselineRules.CutTimeSourceByMachine;
            check(Hash(zero) == Hash(baselineRules), "Time adjustment: zero table preserves previous audit hash");
            foreach (var bad in new[]
            {
                """[{"material_group":"must_teras","thickness_mm":3,"percent":-1,"minutes_per_part":0}]""",
                """[{"material_group":"must_teras","thickness_mm":0,"percent":20,"minutes_per_part":0}]""",
                """[{"material_group":"must_teras","thickness_mm":3,"percent":20,"minutes_per_part":-1}]""",
                """[{"material_group":"must_teras","thickness_mm":3,"percent":20,"minutes_per_part":0},{"material_group":" MUST_TERAS ","thickness_mm":3,"percent":30,"minutes_per_part":0}]""",
                """[{"material_group":"must_teras","thickness_mm":3,"percent":"oops","minutes_per_part":0}]""",
                """{"wrong":"shape"}"""
            })
            {
                check(ConfigFileExchange.HasErrors(ConfigValidator.ValidateSettingsJson("{\"cut_time_adjustments\":" + bad + "}")),
                    "Time adjustment: invalid/duplicate table blocks import");
                var invalid = await Load(bad);
                invalid.CutTimeSourceByMachine = baselineRules.CutTimeSourceByMachine;
                check(Rules(invalid).CutTimeMin == Rules(baselineRules).CutTimeMin, "Time adjustment: invalid local table is not applied");
            }
            check(SettingsRepository.SharedCutTimeKeys.Contains("cut_time_adjustments"), "Time adjustment: shared across desktop and web settings");
        }
        finally { calibration.Par = originalPar; Directory.Delete(dir, true); }
    }
}
