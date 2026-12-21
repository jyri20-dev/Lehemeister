using System.Text.Json.Nodes;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Persistence;

/// <summary>
/// 2.7.29 (Jüri 14.10): masina väli <c>twinline</c> machines.json-is. Tarnitud ConfigDefaults-is Laser 1 ja Star 12 true, teised false, config_version 2.7.29.
/// 2.7.28 (ja 2.7.17) paigaldus saab uuendusega igale masinale selle võtme tarnitud väärtusega; kasutaja enda väärtus jääb, tundmatu masin (oma1) jääb
/// muutmata; teine käivitus ei muuda midagi; ilma uuenduseta (config_version juba uus) annab laadija sama vaikeväärtuse. Kõik ajutises kaustas.
/// </summary>
static class Upgrade2729Tests
{
    static readonly string[] OnIds = { "laser1", "star12" };

    public static void Run(Action<bool, string> check, string root)
    {
        Directory.CreateDirectory(root);
        var shipped = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Shipped", "machines.json")))!.AsArray();
        var shippedSettings = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Shipped", "settings.json")))!.AsObject();
        check(Fixture.MachineIds.All(id => (bool?)Fixture.Machine(shipped, id)["twinline"] == OnIds.Contains(id)) && (string?)shippedSettings["config_version"] == "2.7.29",
            "tarnitud machines.json: twinline true ainult laser1 ja star12 jaoks, tarnitud settings.json config_version 2.7.29");

        // Sünteetiline 2.7.29 ConfigDefaults = 2.7.16 vaikefailid + perf_* ja twinline_beam_mm + masinate twinline + versioon
        string defaults = Fixture.CreateDefaults(Path.Combine(root, "defaults"));
        var defSettings = Fixture.Read(defaults, "settings.json").AsObject();
        defSettings.Remove("config_version");
        foreach (var key in PerformanceSettings.Keys) defSettings[key] = shippedSettings[key]?.DeepClone();
        defSettings["twinline_beam_mm"] = shippedSettings["twinline_beam_mm"]!.DeepClone();
        defSettings["config_version"] = "2.7.29";
        Fixture.Write(defaults, "settings.json", defSettings);
        var defMachines = Fixture.Read(defaults, "machines.json").AsArray();
        foreach (var id in Fixture.MachineIds) Fixture.Machine(defMachines, id)["twinline"] = OnIds.Contains(id);
        Fixture.Write(defaults, "machines.json", defMachines);

        // ── 2.7.28 paigaldus → 2.7.29: igale masinale twinline ──────────────────────────────────────
        {
            string cfg = User2728(Path.Combine(root, "user"), defSettings, null);
            string backups = Path.Combine(root, "user-b"), state = Path.Combine(root, "user-s", "upgrade_state.json");
            var before = Fixture.Snapshot(cfg);
            var beforeMachines = Fixture.Read(cfg, "machines.json").AsArray();
            var plan = ConfigUpgrade.Plan(cfg, defaults);
            var added = plan.Changes.Where(c => c.Kind == UpgradeChangeKinds.Added && c.File == "machines.json").ToList();
            check(plan.NeedsUpgrade && plan.UserVersion == "2.7.28" && plan.DefaultsVersion == "2.7.29" && added.Count == 5 && added.All(c => c.Key == "twinline")
                  && Fixture.MachineIds.All(id => added.Any(c => c.MachineId == id)) && !added.Any(c => c.MachineId == "oma1")
                  && plan.Changes.Count(c => c.Kind != UpgradeChangeKinds.Note) == 6,
                "plaan: config_version 2.7.28 < 2.7.29 → igale viiele tarnitud masinale lisatakse twinline (+ versioon), tundmatule oma1 mitte");
            var result = ConfigUpgrade.RunSilent(cfg, defaults, backups, state);
            var machines = Fixture.Read(cfg, "machines.json").AsArray();
            check(result.Applied && Fixture.MachineIds.All(id => (bool?)Fixture.Machine(machines, id)["twinline"] == OnIds.Contains(id)),
                "RunSilent: laser1 ja star12 twinline true, disc / fiiber / gaas false");
            // muud väljad masinatel jäävad baitidena samaks (võtmed peale twinline)
            bool othersSame = Fixture.MachineIds.All(id =>
            {
                var a = Fixture.Machine(beforeMachines, id).DeepClone().AsObject(); var b = Fixture.Machine(machines, id).DeepClone().AsObject();
                b.Remove("twinline");
                return Fixture.JsonEquals(a, b);
            });
            check(othersSame, "masinate muud väljad (disc hourly_rate 123, star12 ltt_corner_accel 2,2 jne) jäävad samaks; lisandus on ainult twinline");
            var oma = machines.OfType<JsonObject>().Single(m => (string?)m["id"] == "oma1");
            check(oma["twinline"] == null || (bool?)oma["twinline"] == false, "tundmatu masin (oma1) ei saa tarnitud väärtust: twinline puudub (laadija: väljas, sest id ei ole laser1 / star12)");
            var settings = Fixture.Read(cfg, "settings.json").AsObject();
            check((string?)settings["config_version"] == "2.7.29" && Fixture.Num(settings["margin_pct"]) == 31 && (string?)settings["oma_voti"] == "jääb",
                "settings.json: config_version 2.7.29, kasutaja margin_pct 31 ja tundmatu võti alles");
            var zips = Directory.GetFiles(backups, "ConfigData_*_pre-2.7.29.zip");
            check(zips.Length == 1 && Directory.GetFiles(backups).Length == 1, "varukoopia ConfigData_<aeg>_pre-2.7.29.zip");
            var loaded = new SettingsRepository(cfg).LoadMachinesAsync().GetAwaiter().GetResult().ToDictionary(m => m.Id);
            check(loaded["laser1"].TwinLine && loaded["star12"].TwinLine && !loaded["disc"].TwinLine && !loaded["fiiber"].TwinLine && !loaded["gaas"].TwinLine && !loaded["oma1"].TwinLine,
                "SettingsRepository loeb uuendatud faili: Laser 1 ja Star 12 TwinLine sees, muud väljas");
            check(!ConfigValidator.ValidateMachinesJson(File.ReadAllText(Path.Combine(cfg, "machines.json"))).Any(i => i.Message.Contains("twinline")), "ConfigValidator: uuendatud machines.json-i twinline väljad on korras");
            var after = Fixture.Snapshot(cfg);
            var second = ConfigUpgrade.RunSilent(cfg, defaults, backups, state);
            check(!second.Applied && Fixture.Snapshot(cfg).All(kv => Fixture.SameBytes(kv.Value, after[kv.Key])) && Directory.GetFiles(backups).Length == 1,
                "teine käivitus ei muuda baitigi ega tee uut varukoopiat");
        }

        // ── Kasutaja oli ise lisanud twinline (nt Disc true, Laser 1 false): jääb ──────────────────────
        {
            string cfg = User2728(Path.Combine(root, "own"), defSettings, machines =>
            {
                Fixture.Machine(machines, "disc")["twinline"] = true;
                Fixture.Machine(machines, "laser1")["twinline"] = false;
            });
            var r = ConfigUpgrade.RunSilent(cfg, defaults, Path.Combine(root, "own-b"), Path.Combine(root, "own-s.json"));
            var machines = Fixture.Read(cfg, "machines.json").AsArray();
            check(r.Applied && (bool?)Fixture.Machine(machines, "disc")["twinline"] == true && (bool?)Fixture.Machine(machines, "laser1")["twinline"] == false
                  && (bool?)Fixture.Machine(machines, "star12")["twinline"] == true && (bool?)Fixture.Machine(machines, "gaas")["twinline"] == false,
                "kasutaja enda twinline jääb (disc true, laser1 false); puuduvatele lisatakse tarnitud väärtus (star12 true, gaas false)");
        }

        // ── 2.7.17 paigaldus → 2.7.29: sama ─────────────────────────────────────────────────────────
        {
            string cfg = User2728(Path.Combine(root, "old2717"), defSettings, null, version: "2.7.17", withBeam: false);
            var r = ConfigUpgrade.RunSilent(cfg, defaults, Path.Combine(root, "o17-b"), Path.Combine(root, "o17-s.json"));
            var machines = Fixture.Read(cfg, "machines.json").AsArray();
            var settings = Fixture.Read(cfg, "settings.json").AsObject();
            check(r.Applied && (bool?)Fixture.Machine(machines, "laser1")["twinline"] == true && (bool?)Fixture.Machine(machines, "disc")["twinline"] == false
                  && Math.Abs(Fixture.Num(settings["twinline_beam_mm"]) - 0.125) < 1e-12 && (string?)settings["config_version"] == "2.7.29",
                "2.7.17 paigaldus: uuendus lisab twinline_beam_mm 0,125 ja masinate twinline, config_version 2.7.29");
        }

        // ── Ilma uuenduseta (config_version juba 2.7.29, masinal võtit pole): laadija annab sama vaikeväärtuse ───────────────
        {
            string cfg = User2728(Path.Combine(root, "noupgrade"), defSettings, null, version: "2.7.29");
            var plan = ConfigUpgrade.Plan(cfg, defaults);
            var loaded = new SettingsRepository(cfg).LoadMachinesAsync().GetAwaiter().GetResult().ToDictionary(m => m.Id);
            check(!plan.NeedsUpgrade && loaded["laser1"].TwinLine && loaded["star12"].TwinLine && !loaded["disc"].TwinLine,
                "config_version juba 2.7.29, masinal võtit pole: uuendust ei tehta, laadija vaikeväärtus on sama (Laser 1 ja Star 12 sees)");
        }
    }

    /// <summary>2.7.28 paigalduse ConfigData: 2.7.16 failid + perf_* + twinline_beam_mm + kasutaja muudatused; masinatel twinline'i pole.</summary>
    private static string User2728(string dir, JsonObject defSettings, Action<JsonArray>? tweakMachines, string version = "2.7.28", bool withBeam = true)
    {
        Fixture.CreateDefaults(dir);
        var settings = Fixture.Read(dir, "settings.json").AsObject();
        settings.Remove("config_version");
        foreach (var key in PerformanceSettings.Keys) settings[key] = defSettings[key]?.DeepClone();
        if (withBeam) settings["twinline_beam_mm"] = defSettings["twinline_beam_mm"]!.DeepClone();
        settings["margin_pct"] = 31.0;
        settings["oma_voti"] = "jääb";
        settings["config_version"] = version;
        Fixture.Write(dir, "settings.json", settings);
        var machines = Fixture.Read(dir, "machines.json").AsArray();
        Fixture.Machine(machines, "disc")["hourly_rate"] = 123.0;
        Fixture.Machine(machines, "star12")["ltt_corner_accel"] = 2.2;
        var own = Fixture.Machine(machines, "star12").DeepClone().AsObject();
        own["id"] = "oma1"; own["name"] = "Oma masin"; own["monitor_code"] = "OMA1";
        machines.Add(own);
        tweakMachines?.Invoke(machines);
        Fixture.Write(dir, "machines.json", machines);
        return dir;
    }
}
