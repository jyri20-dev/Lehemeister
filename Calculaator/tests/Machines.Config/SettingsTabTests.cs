using System.Globalization;
using System.Text.Json;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Persistence;

/// <summary>
/// 2.7.16 (w2-settings) Seadete vahekaardi „Lõikeaeg ja inimfaktor” salvestusteed ilma WPF-ita (ainult Infrastructure ja Core):
/// 9 seni muutmatut võtit edasi-tagasi (masinad ja seaded), lõikeaja profiil (CutTimeProfile.ApplyLegacy / Apply2716 tarnitud
/// väärtustega, salvestus → laadimine → sama), human_factor.json masina ploki ja cut_time_source_by_machine võtme eemaldus.
/// </summary>
internal static class SettingsTabTests
{
    public static void Run(Action<bool, string> check, string cfg)
    {
        RunAsync(check, cfg).GetAwaiter().GetResult();
    }

    private static async Task RunAsync(Action<bool, string> check, string cfg)
    {
        string dir = Path.Combine(Path.GetTempPath(), "settings-tab-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string shippedDir = Path.Combine(AppContext.BaseDirectory, "ConfigData");
            foreach (var name in new[] { "machines.json", "settings.json", "cut_time_calibration.json" })
                File.Copy(Path.Combine(shippedDir, name), Path.Combine(dir, name));
            var repo = new SettingsRepository(dir);

            // ── 9 seni muutmatut võtit edasi-tagasi ──────────────────────────────────
            var machines = (await repo.LoadMachinesAsync()).ToList();
            var disc = machines.First(m => m.Id == "disc");
            disc.LttCornerModel = LttCornerModels.Cycle;
            disc.LttCornerCycleS = 0.2;
            disc.LttLeadIn = true;
            disc.LttOptionPcs = false;
            disc.GasHourlyRate = 12.5;
            disc.ConsumablesHourlyRate = 3.25;
            string machinesJson = SettingsRepository.SerializeMachines(machines);
            File.WriteAllText(Path.Combine(dir, "machines.json"), machinesJson);
            var discBack = (await repo.LoadMachinesAsync()).First(m => m.Id == "disc");
            check(discBack.LttCornerModel == LttCornerModels.Cycle && discBack.LttCornerCycleS == 0.2 && discBack.LttLeadIn && !discBack.LttOptionPcs
                  && discBack.GasHourlyRate == 12.5 && discBack.ConsumablesHourlyRate == 3.25
                  && machinesJson.Contains("\"ltt_corner_model\": \"cycle\"") && machinesJson.Contains("\"gas_hourly_rate\": 12.5"),
                "vahekaart: 6 seni muutmatut masina võtit (ltt_corner_model, ltt_corner_cycle_s, ltt_lead_in, ltt_option_pcs, gas_hourly_rate, consumables_hourly_rate) edasi-tagasi");
            var settings = await repo.LoadSettingsAsync();
            settings.LttKkFactor = 6;
            settings.LttMkFactor = 18;
            settings.NestPatienceSeconds = 42.5;
            File.WriteAllText(Path.Combine(dir, "settings.json"), SettingsRepository.SerializeSettings(settings));
            var settingsBack = await repo.LoadSettingsAsync();
            check(settingsBack.LttKkFactor == 6 && settingsBack.LttMkFactor == 18 && settingsBack.NestPatienceSeconds == 42.5,
                "vahekaart: 3 seni muutmatut seadete võtit (ltt_kk_factor, ltt_mk_factor, nest_patience_s) edasi-tagasi");

            // ── Kiri v2 (Jüri 08.11): jäägi miinimum laius nest_min_remnant_mm – puudub = 300, edasi-tagasi, vahemikust väljas → piir ──
            check(settings.NestMinRemnantMm == 300 && new AppSettings().NestMinRemnantMm == 300,
                $"kiri v2: nest_min_remnant_mm puudub tarnitud settings.json-is → vaikimisi 300 mm ({settings.NestMinRemnantMm})");
            settingsBack.NestMinRemnantMm = 450;
            string minJson = SettingsRepository.SerializeSettings(settingsBack);
            File.WriteAllText(Path.Combine(dir, "settings.json"), minJson);
            var minBack = await repo.LoadSettingsAsync();
            check(minBack.NestMinRemnantMm == 450 && minJson.Contains("\"nest_min_remnant_mm\": 450"),
                "kiri v2: nest_min_remnant_mm 450 salvestatakse ja loetakse tagasi");
            File.WriteAllText(Path.Combine(dir, "settings.json"), minJson.Replace("\"nest_min_remnant_mm\": 450", "\"nest_min_remnant_mm\": 99999"));
            var clamped = await repo.LoadSettingsAsync();
            check(clamped.NestMinRemnantMm == 5000, $"kiri v2: nest_min_remnant_mm 99999 → 5000 (vahemik 0–5000) ({clamped.NestMinRemnantMm})");
            File.WriteAllText(Path.Combine(dir, "settings.json"), SettingsRepository.SerializeSettings(settingsBack));

            // ── Lõikeaja profiil: ApplyLegacy → IsLegacy; Apply2716 tarnitud väärtustega; salvestus → laadimine → sama ──
            var shippedRepo = new SettingsRepository(shippedDir);
            var shippedMachines = await shippedRepo.LoadMachinesAsync();
            var shippedSettings = await shippedRepo.LoadSettingsAsync();
            var all = (await repo.LoadMachinesAsync()).ToList();
            var s = await repo.LoadSettingsAsync();
            var laser1 = all.First(m => m.Id == "laser1");
            check(!CutTimeProfile.IsLegacy(laser1, s) && laser1.LttModel == LttModels.Boost && laser1.LttTableSource == LttTableSources.Lst,
                "profiil: tarnitud laser1 on 2.7.16 (boost, lst)");
            CutTimeProfile.ApplyLegacy(laser1, s);
            check(CutTimeProfile.IsLegacy(laser1, s) && laser1.LttModel == LttModels.Calculate && laser1.LttClassMode == LttClassModes.RulesArea
                  && laser1.LttTableSource == LttTableSources.Rpt && s.CutTimeSourceByMachine["laser1"].SequenceEqual(new[] { "ltt", "calibration", "rules" }),
                "profiil: ApplyLegacy(laser1) → IsLegacy true (calculate, rules_area, rpt, ltt → calibration → rules)");
            await repo.SaveMachinesAsync(all, backup: true);
            await repo.SaveSettingsAsync(s);
            var reloaded = (await repo.LoadMachinesAsync()).First(m => m.Id == "laser1");
            var reloadedSettings = await repo.LoadSettingsAsync();
            check(CutTimeProfile.IsLegacy(reloaded, reloadedSettings) && reloaded.LttBoost.CornerAccel == laser1.LttBoost.CornerAccel && reloaded.LttVariantRules.Count == laser1.LttVariantRules.Count,
                "profiil: salvestus → laadimine → 2.7.15 profiil alles, boost-parameetrid ja variandi reeglid jäid");
            var shippedLaser1 = shippedMachines.First(m => m.Id == "laser1");
            CutTimeProfile.Apply2716(reloaded, reloadedSettings, shippedLaser1, CutTimeSources.MachineList(shippedSettings, "laser1"));
            check(!CutTimeProfile.IsLegacy(reloaded, reloadedSettings) && reloaded.LttModel == shippedLaser1.LttModel && reloaded.LttClassMode == shippedLaser1.LttClassMode
                  && reloaded.LttTableSource == shippedLaser1.LttTableSource
                  && reloadedSettings.CutTimeSourceByMachine["laser1"].SequenceEqual(shippedSettings.CutTimeSourceByMachine["laser1"]),
                "profiil: Apply2716 tarnitud masinaga → tarnitud mudel, klass, tabel ja järjekord");
            var allAgain = (await repo.LoadMachinesAsync()).ToList();
            allAgain[allAgain.FindIndex(m => m.Id == "laser1")] = reloaded;
            await repo.SaveMachinesAsync(allAgain, backup: true);
            await repo.SaveSettingsAsync(reloadedSettings);
            var final = (await repo.LoadMachinesAsync()).First(m => m.Id == "laser1");
            check(!CutTimeProfile.IsLegacy(final, await repo.LoadSettingsAsync()) && final.LttModel == LttModels.Boost && final.LttTableSource == LttTableSources.Lst
                  && Directory.GetFiles(dir, "machines.json.backup_*").Length >= 2 && (await repo.LoadMachinesAsync()).Count == all.Count,
                "profiil: 2.7.16 salvestus → laadimine → sama; täisloend jäi (backup tehtud)");

            // ── human_factor.json masina ploki ja cut_time_source_by_machine võtme eemaldus salvestuvad ──
            var (hf, _) = await HumanFactorRepository.LoadAsync(dir, await repo.LoadMachinesAsync());
            check(hf.BlockFor("laser1") != null && hf.BlockFor("gaas") != null, "human_factor.json: vaikefail loodud masinaplokkidega");
            hf.Machines.Remove("laser1");
            await HumanFactorRepository.SaveAsync(dir, hf);
            var (hfBack, _) = await HumanFactorRepository.LoadAsync(dir, await repo.LoadMachinesAsync());
            check(hfBack.BlockFor("laser1") == null && hfBack.BlockFor("gaas") != null && hfBack.Machines.Count == hf.Machines.Count
                  && File.ReadAllText(HumanFactorRepository.PathIn(dir)).Contains("\"gaas\"") && !File.ReadAllText(HumanFactorRepository.PathIn(dir)).Contains("\"laser1\""),
                "human_factor.json: masina ploki eemaldus (HumanFactorConfig.Machines.Remove) salvestub ja loeb tagasi ilma plokita");
            var s2 = await repo.LoadSettingsAsync();
            s2.CutTimeSourceByMachine.Remove("laser1");
            await repo.SaveSettingsAsync(s2);
            var s3 = await repo.LoadSettingsAsync();
            using (var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "settings.json"))))
                check(!s3.CutTimeSourceByMachine.ContainsKey("laser1") && s3.CutTimeSourceByMachine.ContainsKey("disc")
                      && !doc.RootElement.GetProperty("cut_time_source_by_machine").TryGetProperty("laser1", out _),
                    "settings.json: cut_time_source_by_machine võtme eemaldus salvestub (võtmeta masin = 2.7.15 järjekord)");
            check(CutTimeSources.Order(s3, final).SequenceEqual(new[] { "ltt", "calibration", "rules" }) && !CutTimeProfile.IsLegacy(final, s3),
                "settings.json: võtmeta laser1 järjekord on 2.7.15 auto, kuid boost + lst mudeliga pole ta profiil 2.7.15");
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }
}
