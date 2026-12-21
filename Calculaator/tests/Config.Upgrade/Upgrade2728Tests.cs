using System.IO.Compression;
using System.Text.Json.Nodes;
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Persistence;

/// <summary>
/// 2.7.28 (Jüri 13.10) TwinLine: seade <c>twinline_beam_mm</c> (kiire laius, mm; TwinLine sees on see kahe detaili vahe). Tarnitud
/// settings.json-is 0,125 ja config_version 2.7.28; 2.7.17 paigaldus saab uuendusega ainult selle ühe võtme (ja uue versiooni), kasutaja väärtused
/// jäävad; vana settings.json ilma võtmeta laetakse vaikeväärtusega 0,125; salvestus kirjutab võtme; ConfigValidator piirab vahemikku 0–2.
/// </summary>
static class Upgrade2728Tests
{
    public static void Run(Action<bool, string> check, string root)
    {
        Directory.CreateDirectory(root);
        var shipped = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Shipped", "settings.json")))!.AsObject();
        check(Math.Abs(Fixture.Num(shipped["twinline_beam_mm"]) - 0.125) < 1e-12 && (string?)shipped["config_version"] == "2.7.29" && ConfigUpgrade.TargetVersion == "2.7.29",
            "tarnitud settings.json: twinline_beam_mm 0.125 ja config_version 2.7.29 (= ConfigUpgrade.TargetVersion; 2.7.29 lisas machines.json twinline)");

        // Sünteetiline 2.7.28 ConfigDefaults = 2.7.16 vaikefailid + tarnitud perf_* ja twinline_beam_mm + versioon.
        string defaults = Fixture.CreateDefaults(Path.Combine(root, "defaults"));
        var defSettings = Fixture.Read(defaults, "settings.json").AsObject();
        defSettings.Remove("config_version");
        foreach (var key in PerformanceSettings.Keys) defSettings[key] = shipped[key]?.DeepClone();
        defSettings["twinline_beam_mm"] = shipped["twinline_beam_mm"]!.DeepClone();
        defSettings["config_version"] = "2.7.28";
        Fixture.Write(defaults, "settings.json", defSettings);

        // ── 2.7.17 paigaldus → 2.7.28: ainult twinline_beam_mm ja versioon ─────────────────────────────
        {
            string cfg = User2717(Path.Combine(root, "user"), defSettings, null);
            string backups = Path.Combine(root, "user-b"), state = Path.Combine(root, "user-s", "upgrade_state.json");
            var before = Fixture.Snapshot(cfg);
            var keysBefore = Fixture.Read(cfg, "settings.json").AsObject().Select(kv => kv.Key).ToList();
            var plan = ConfigUpgrade.Plan(cfg, defaults);
            var added = plan.Changes.Where(c => c.Kind == UpgradeChangeKinds.Added).Select(c => c.Key).ToList();
            check(plan.NeedsUpgrade && plan.UserVersion == "2.7.17" && plan.DefaultsVersion == "2.7.28" && added.SequenceEqual(new[] { "twinline_beam_mm" })
                  && plan.Changes.Count(c => c.Kind != UpgradeChangeKinds.Note) == 2 && !plan.ProfileChoicePending && plan.PendingContent.Keys.SequenceEqual(new[] { "settings.json" }),
                "plaan: config_version 2.7.17 < 2.7.28 → lisatakse ainult twinline_beam_mm (+ versioon), muutub ainult settings.json: " + string.Join(", ", added));
            var result = ConfigUpgrade.RunSilent(cfg, defaults, backups, state);
            var settings = Fixture.Read(cfg, "settings.json").AsObject();
            check(result.Applied && result.WrittenFiles.SequenceEqual(new[] { "settings.json" }) && Math.Abs(Fixture.Num(settings["twinline_beam_mm"]) - 0.125) < 1e-12
                  && (string?)settings["config_version"] == "2.7.28" && Fixture.Num(settings["margin_pct"]) == 31 && (string?)settings["oma_voti"] == "jääb"
                  && Fixture.SameBytes(File.ReadAllBytes(Path.Combine(cfg, "machines.json")), before["machines.json"]),
                "RunSilent: twinline_beam_mm 0.125 lisatud, config_version 2.7.28, kasutaja margin_pct 31 ja tundmatu võti alles, machines.json baitidena sama");
            var keysAfter = settings.Select(kv => kv.Key).ToList();
            check(keysAfter.Count == keysBefore.Count + 1 && keysAfter.Take(keysBefore.Count).SequenceEqual(keysBefore) && keysAfter.Contains("twinline_beam_mm"),
                "senised võtmed samas järjekorras, uus võti lisatud lõppu");
            var zips = Directory.GetFiles(backups, "ConfigData_*_pre-2.7.28.zip");
            check(zips.Length == 1 && Directory.GetFiles(backups).Length == 1, "varukoopia ConfigData_<aeg>_pre-2.7.28.zip");
            var loaded = new SettingsRepository(cfg).LoadSettingsAsync().GetAwaiter().GetResult();
            check(Math.Abs(loaded.TwinLineBeamMm - 0.125) < 1e-12 && loaded.ConfigVersion == "2.7.28" && loaded.MarginPct == 31, "SettingsRepository loeb uuendatud faili: twinline_beam_mm 0,125");
            check(!ConfigValidator.ValidateSettingsJson(File.ReadAllText(Path.Combine(cfg, "settings.json"))).Any(i => i.Message.Contains("twinline")), "ConfigValidator: uuendatud failis twinline_beam_mm on korras");
            var after = Fixture.Snapshot(cfg);
            var second = ConfigUpgrade.RunSilent(cfg, defaults, backups, state);
            check(!second.Applied && Fixture.Snapshot(cfg).All(kv => Fixture.SameBytes(kv.Value, after[kv.Key])) && Directory.GetFiles(backups).Length == 1,
                "teine käivitus ei muuda baitigi ega tee uut varukoopiat");
        }

        // ── Kasutajal on võti juba olemas oma väärtusega (nt käsitsi lisatud): see jääb ─────────────────────────────
        {
            string cfg = User2717(Path.Combine(root, "own"), defSettings, s => s["twinline_beam_mm"] = 0.2);
            var r = ConfigUpgrade.RunSilent(cfg, defaults, Path.Combine(root, "own-b"), Path.Combine(root, "own-s.json"));
            var s2 = Fixture.Read(cfg, "settings.json").AsObject();
            check(r.Applied && Math.Abs(Fixture.Num(s2["twinline_beam_mm"]) - 0.2) < 1e-12 && (string?)s2["config_version"] == "2.7.28" && !r.Plan.Changes.Any(c => c.Kind == UpgradeChangeKinds.Added),
                "olemasolev twinline_beam_mm 0.2 jääb uuenduses puutumata");
        }

        // ── Vana settings.json (ilma võtme ja versioonita): laaditakse vaikeväärtusega, salvestus kirjutab võtme ─────────────
        {
            string cfg = Path.Combine(root, "old");
            Directory.CreateDirectory(cfg);
            File.WriteAllText(Path.Combine(cfg, "settings.json"), "{ \"margin_pct\": 33, \"min_part_spacing\": 5.0 }");
            var repo = new SettingsRepository(cfg);
            var loaded = repo.LoadSettingsAsync().GetAwaiter().GetResult();
            check(Math.Abs(loaded.TwinLineBeamMm - 0.125) < 1e-12 && loaded.MarginPct == 33, "vana settings.json ilma twinline_beam_mm: laaditakse vaikeväärtusega 0,125");
            loaded.TwinLineBeamMm = 0.3;
            repo.SaveSettingsAsync(loaded).GetAwaiter().GetResult();
            string json = File.ReadAllText(Path.Combine(cfg, "settings.json"));
            var back = new SettingsRepository(cfg).LoadSettingsAsync().GetAwaiter().GetResult();
            check(json.Contains("\"twinline_beam_mm\": 0.3") && Math.Abs(back.TwinLineBeamMm - 0.3) < 1e-12 && back.MarginPct == 33,
                "salvestus kirjutab twinline_beam_mm 0.3 ja laadimine annab sama tagasi");
            // Vigane väärtus failis: loader parandab (üle 2 → 2, negatiivne → 0), mitte ei jäta nestingut katki.
            File.WriteAllText(Path.Combine(cfg, "settings.json"), "{ \"twinline_beam_mm\": 7.5 }");
            double high = new SettingsRepository(cfg).LoadSettingsAsync().GetAwaiter().GetResult().TwinLineBeamMm;
            File.WriteAllText(Path.Combine(cfg, "settings.json"), "{ \"twinline_beam_mm\": -3 }");
            double low = new SettingsRepository(cfg).LoadSettingsAsync().GetAwaiter().GetResult().TwinLineBeamMm;
            check(high == PartSpacingPolicy.MaxTwinLineBeamMm && low == 0, "laadija parandab vigase väärtuse: 7,5 → 2 mm, -3 → 0 mm");
        }

        // ── Kontroll: vahemik 0–2 ──────────────────────────────────────────────────────────────────────
        {
            bool Bad(string value) => ConfigValidator.ValidateSettingsJson("{ \"twinline_beam_mm\": " + value + " }").Any(i => i.Message.Contains("twinline_beam_mm"));
            check(!Bad("0") && !Bad("0.125") && !Bad("2") && Bad("2.5") && Bad("-0.1") && Bad("100"),
                "ConfigValidator: twinline_beam_mm 0, 0.125, 2 sobivad; 2.5, -0.1 ja 100 on vahemikust (0–2) väljas");
        }
    }

    /// <summary>2.7.17 paigalduse ConfigData: 2.7.16 failid + tarnitud perf_* võtmed (twinline_beam_mm'ita), config_version 2.7.17 + kasutaja muudatused.</summary>
    private static string User2717(string dir, JsonObject defSettings, Action<JsonObject>? tweak)
    {
        Fixture.CreateDefaults(dir);
        var settings = Fixture.Read(dir, "settings.json").AsObject();
        settings.Remove("config_version");
        foreach (var key in PerformanceSettings.Keys) settings[key] = defSettings[key]?.DeepClone();
        settings["margin_pct"] = 31.0;
        settings["oma_voti"] = "jääb";
        tweak?.Invoke(settings);
        settings["config_version"] = "2.7.17";
        Fixture.Write(dir, "settings.json", settings);
        return dir;
    }
}
