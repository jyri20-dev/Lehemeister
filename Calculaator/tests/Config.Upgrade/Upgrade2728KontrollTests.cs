using System.Text.Json.Nodes;
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Infrastructure.Persistence;

/// <summary>
/// 2.7.28 TwinLine sõltumatu kontroll (kontroll/2728-twinline-b): käsitsi muudetud või vigane <c>twinline_beam_mm</c> settings.json-is ei tohi nestingut katki teha
/// (tekst, null, tõene/väär väärtus, koma → vaikeväärtus 0,125), arv jääb täpselt (0,125 / 0,3 ilma ujukomamüra), salvestus ei kaota teisi võtmeid.
/// </summary>
static class Upgrade2728KontrollTests
{
    public static void Run(Action<bool, string> check, string root)
    {
        Directory.CreateDirectory(root);
        double Load(string json)
        {
            string dir = Path.Combine(root, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "settings.json"), json);
            return new SettingsRepository(dir).LoadSettingsAsync().GetAwaiter().GetResult().TwinLineBeamMm;
        }
        check(Load("{ \"twinline_beam_mm\": \"abc\" }") == 0.125, "twinline_beam_mm = tekst „abc”: laaditakse vaikeväärtus 0,125 (mitte 0)");
        check(Load("{ \"twinline_beam_mm\": null }") == 0.125, "twinline_beam_mm = null: vaikeväärtus 0,125");
        check(Load("{ \"twinline_beam_mm\": true }") == 0.125, "twinline_beam_mm = true: vaikeväärtus 0,125");
        check(Load("{ \"twinline_beam_mm\": \"0.3\" }") == 0.3, "twinline_beam_mm = tekst „0.3”: loetakse 0,3 (nagu teised arvuseaded)");
        check(Load("{ \"twinline_beam_mm\": \"0,3\" }") == 0.125, "twinline_beam_mm = tekst „0,3” (koma): ei loeta, vaikeväärtus 0,125");
        check(Load("{ \"twinline_beam_mm\": 0 }") == 0 && Load("{ \"twinline_beam_mm\": 2 }") == 2 && Load("{ \"twinline_beam_mm\": 1e-3 }") == 0.001, "twinline_beam_mm 0, 2 ja 0,001 jäävad täpselt");
        check(Load("{ \"twinline_beam_mm\": 1e308 }") == PartSpacingPolicy.MaxTwinLineBeamMm && Load("{ \"twinline_beam_mm\": -1e308 }") == 0, "twinline_beam_mm ±1e308: piiratakse 2 / 0 peale");

        // Salvestus: arv ilma ujukomamürata ja ilma teisi võtmeid kaotamata
        string cfg = Path.Combine(root, "save");
        Directory.CreateDirectory(cfg);
        File.WriteAllText(Path.Combine(cfg, "settings.json"), "{ \"margin_pct\": 33, \"oma_voti\": \"jääb\", \"min_part_spacing\": 7.5 }");
        var repo = new SettingsRepository(cfg);
        var s = repo.LoadSettingsAsync().GetAwaiter().GetResult();
        s.TwinLineBeamMm = 0.3;
        repo.SaveSettingsAsync(s).GetAwaiter().GetResult();
        var json = JsonNode.Parse(File.ReadAllText(Path.Combine(cfg, "settings.json")))!.AsObject();
        check(Math.Abs(json["twinline_beam_mm"]!.GetValue<double>() - 0.3) < 1e-15 && File.ReadAllText(Path.Combine(cfg, "settings.json")).Contains("\"twinline_beam_mm\": 0.3,")
              || File.ReadAllText(Path.Combine(cfg, "settings.json")).Contains("\"twinline_beam_mm\": 0.3\r") || File.ReadAllText(Path.Combine(cfg, "settings.json")).Contains("\"twinline_beam_mm\": 0.3\n"),
            "salvestus kirjutab twinline_beam_mm täpselt 0.3 (ilma 0.30000000000000004 mürata)");
        check((string?)json["oma_voti"] == "jääb" && json["margin_pct"]!.GetValue<double>() == 33 && json["min_part_spacing"]!.GetValue<double>() == 7.5,
            "salvestus ei kaota teisi võtmeid (tundmatu võti, margin_pct, min_part_spacing 7,5 – tavaline detaili vahe seade jääb puutumata)");
        s.TwinLineBeamMm = 0.125;
        repo.SaveSettingsAsync(s).GetAwaiter().GetResult();
        check(File.ReadAllText(Path.Combine(cfg, "settings.json")).Replace("\r", "").Contains("\"twinline_beam_mm\": 0.125"), "0,125 salvestub täpselt kujul 0.125");
        check(Math.Abs(new AppSettings().MinPartSpacing - 5) < 1e-12 && s.MinPartSpacing == 7.5, "min_part_spacing (tavaline vahe) ja twinline_beam_mm on eraldi seaded: üks ei mõjuta teist");
    }
}
