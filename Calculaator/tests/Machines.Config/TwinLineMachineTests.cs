using System.Text.Json;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Infrastructure.Persistence;

/// <summary>
/// 2.7.29 (Jüri 14.10): TwinLine on lubatud ainult masinatel, mille seadetes see on sees (machines.json <c>twinline</c>): tarnitud Laser 1 ja Star 12 sees,
/// Disc, Fiiber ja Gaas väljas. Puuduv võti = need kaks masinat (id või Monitori kood), muud ei; kasutaja valik jääb; laadimine/salvestus edasi-tagasi;
/// validaator (tõeväärtus); tundmatud võtmed säilivad.
/// </summary>
public static class TwinLineMachineTests
{
    public static void Run(Action<bool, string> check, string tempRoot)
    {
        string dir = Path.Combine(tempRoot, "twinline_machines");
        Directory.CreateDirectory(dir);

        // ── Tarnitud machines.json ────────────────────────────────────────────
        string shippedDir = Path.Combine(AppContext.BaseDirectory, "ConfigData");
        var shipped = new SettingsRepository(shippedDir).LoadMachinesAsync().GetAwaiter().GetResult().ToDictionary(m => m.Id);
        check(shipped["laser1"].TwinLine && shipped["star12"].TwinLine && !shipped["disc"].TwinLine && !shipped["fiiber"].TwinLine && !shipped["gaas"].TwinLine,
            "tarnitud machines.json: twinline true ainult Laser 1 ja Star 12 jaoks (Disc, Fiiber, Gaas väljas)");
        string shippedText = File.ReadAllText(Path.Combine(shippedDir, "machines.json"));
        check(System.Text.RegularExpressions.Regex.Matches(shippedText, "\"twinline\": true").Count == 2 && System.Text.RegularExpressions.Regex.Matches(shippedText, "\"twinline\": false").Count == 3,
            "tarnitud machines.json: võti \"twinline\" igal viiel masinal (2 × true, 3 × false)");
        check(ConfigValidator.ValidateMachinesJson(shippedText).Count == 0, "tarnitud machines.json läbib validaatori koos uue võtmega");

        // ── Puuduv võti: vaikimisi Laser 1 ja Star 12 (id või Monitori kood), muud ei ──
        string cfg = Path.Combine(dir, "ConfigData");
        Directory.CreateDirectory(cfg);
        File.WriteAllText(Path.Combine(cfg, "machines.json"), """
            [
              {"id":"laser1","name":"24kW Laser 1","monitor_code":"LASER1"},
              {"id":"star12","name":"Star 12","monitor_code":"STAR12"},
              {"id":"uus1","name":"Teine laser","monitor_code":"LASER1"},
              {"id":"disc","name":"8kW Disc","monitor_code":"DISCL1"},
              {"id":"oma","name":"Oma masin"},
              {"id":"star12","name":"Star 12 kaksik","monitor_code":"STAR12"}
            ]
            """);
        var repo = new SettingsRepository(cfg);
        var loaded = repo.LoadMachinesAsync().GetAwaiter().GetResult().ToList();
        check(loaded[0].TwinLine && loaded[1].TwinLine && loaded[2].TwinLine && !loaded[3].TwinLine && !loaded[4].TwinLine && loaded[5].TwinLine,
            "machines.json ilma \"twinline\" võtmeta: Laser 1 ja Star 12 (id või Monitori kood LASER1 / STAR12) sees, Disc ja tundmatu masin väljas");
        check(MachineConfig.TwinLineDefaultFor("LASER1", "") && MachineConfig.TwinLineDefaultFor("x", "star12") && !MachineConfig.TwinLineDefaultFor("disc", "DISCL1") && !MachineConfig.TwinLineDefaultFor(null, null) && !MachineConfig.TwinLineDefaultFor("laser2", ""),
            "TwinLineDefaultFor: laser1 / star12 (suur-väiketäht ei loe), muud ei");

        // ── Kasutaja valik jääb (ka selle vastu, mida vaikimisi oleks) ──
        File.WriteAllText(Path.Combine(cfg, "machines.json"), """
            [
              {"id":"laser1","name":"24kW Laser 1","monitor_code":"LASER1","twinline":false},
              {"id":"disc","name":"8kW Disc","monitor_code":"DISCL1","twinline":true,"oma_voti":[1,2]}
            ]
            """);
        var explicitSet = repo.LoadMachinesAsync().GetAwaiter().GetResult().ToDictionary(m => m.Id);
        check(!explicitSet["laser1"].TwinLine && explicitSet["disc"].TwinLine, "selgesti seatud twinline jääb: laser1 false, disc true");

        // ── Edasi-tagasi: salvestus kirjutab võtme, tundmatud võtmed säilivad ──
        var list = repo.LoadMachinesAsync().GetAwaiter().GetResult().ToList();
        list[0].TwinLine = true; list[1].TwinLine = false;
        repo.SaveMachinesAsync(list).GetAwaiter().GetResult();
        string saved = File.ReadAllText(Path.Combine(cfg, "machines.json"));
        var again = repo.LoadMachinesAsync().GetAwaiter().GetResult().ToDictionary(m => m.Id);
        check(again["laser1"].TwinLine && !again["disc"].TwinLine && saved.Contains("\"twinline\": true") && saved.Contains("\"twinline\": false") && saved.Contains("\"oma_voti\""),
            "salvestus kirjutab twinline (true / false) ja laadimine annab sama tagasi; tundmatu võti oma_voti säilib");
        string serialized = SettingsRepository.SerializeMachines(list);
        check(JsonDocument.Parse(serialized).RootElement.EnumerateArray().All(e => e.TryGetProperty("twinline", out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False),
            "SerializeMachines (eksport) kirjutab twinline igale masinale tõeväärtusena");
        // Uus (mallita) masin: twinline väljas
        var created = new MachineConfig { Id = "uus", Name = "Uus" };
        check(!created.TwinLine, "uus masin: TwinLine väljas");

        // ── Validaator ──
        bool Bad(string value) => ConfigValidator.ValidateMachinesJson("[{\"id\":\"a\",\"name\":\"A\",\"monitor_code\":\"A\",\"twinline\":" + value + "}]").Any(i => i.Message.Contains("twinline"));
        check(!Bad("true") && !Bad("false") && Bad("\"true\"") && Bad("1") && Bad("null") && Bad("[]"), "ConfigValidator: twinline peab olema tõeväärtus true / false (\"true\", 1, null ja massiiv on vead)");

        // ── Vana fail, kus on vale tüüp: laadija ei kuku, kasutab vaikeväärtust ──
        File.WriteAllText(Path.Combine(cfg, "machines.json"), "[{\"id\":\"star12\",\"name\":\"Star 12\",\"monitor_code\":\"STAR12\",\"twinline\":\"jah\"}]");
        check(repo.LoadMachinesAsync().GetAwaiter().GetResult().Single().TwinLine, "tekstina kirjutatud twinline ei kuku laadijat: kasutatakse vaikeväärtust (star12 = sees)");
    }
}
