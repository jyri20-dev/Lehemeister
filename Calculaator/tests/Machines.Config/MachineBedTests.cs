using System.Text.Json.Nodes;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Persistence;

/// <summary>
/// 2.7.17 nc N3: masina laud (bed_width_mm × bed_height_mm) tarnitavas machines.json-is. Väärtused on masina enda failiväljadest:
/// Bystronic ConfigValues.cfg MachineSizeX/MachineSizeY (STAR12 6250 × 2600, FIBER1 3106 × 1582), TRUMPF LST EINRICHTEPLAN_INFO
/// WorkingRangeX/WorkingRangeY (L76 Laser 1 6000 × 2000, L68 Disc 3000 × 1500). Gaasi laud jääb 3000 × 1500 (tõendid
/// on vastuolus, küsimus Jürile). Kontrollib tarnitavaid väärtusi, et tarnitud vaikelehed (human_factor) mahuvad lauale (H23 ei teata
/// vaikimisi lehe pärast), lõppkontrolli H16 ja olemasoleva paigalduse laua väärtuste säilimist uuenduses.
/// </summary>
internal static class MachineBedTests
{
    // masin → (laius, kõrgus) mm; Gaas muutmata
    private static readonly Dictionary<string, (double W, double H)> Expected = new()
    {
        ["star12"] = (6250, 2600),
        ["fiiber"] = (3000, 1500),
        ["laser1"] = (6000, 2000),
        ["disc"] = (3000, 1500),
        ["gaas"] = (6000, 2500),
    };

    private static JobPartInput Part(double t, string key, string family) => new()
    {
        Id = "a", Name = "a", Quantity = 5, WidthMm = 100, HeightMm = 100, AreaMm2 = 10000, ThicknessMm = t, DensityGCm3 = 7.85,
        MaterialKey = key, MaterialFamily = family, CutTimeMinPerPiece = 0.1,
    };

    public static async Task Run(Action<bool, string> check)
    {
        string shippedDir = Path.Combine(AppContext.BaseDirectory, "ConfigData");
        var shipped = (await new SettingsRepository(shippedDir).LoadMachinesAsync()).ToDictionary(m => m.Id);
        check(Expected.All(e => shipped.TryGetValue(e.Key, out var m) && m.BedWidthMm == e.Value.W && m.BedHeightMm == e.Value.H),
            "N3 tarnitav machines.json laud: star12 6250×2600, fiiber 3000×1500, laser1 6000×2000, disc 3000×1500, gaas 6000×2500");

        // Laud on masina enda failist: tarnitud vaikelehed (human_factor) mahuvad lauale, seega vaikelehe ja laua kontroll (H23) vaikib.
        var hf = HumanFactorConfig.Defaults();
        bool Fits(double w, double h, MachineConfig m) => (w <= m.BedWidthMm && h <= m.BedHeightMm) || (h <= m.BedWidthMm && w <= m.BedHeightMm);
        var tooBig = new List<string>();
        foreach (var (id, block) in hf.Machines)
            foreach (var s in block.Estimate?.DefaultSheets ?? new List<HumanFactorDefaultSheet>())
                if (shipped.TryGetValue(id, out var m) && !Fits(s.W, s.H, m)) tooBig.Add($"{id} {s.W}×{s.H}");
        check(tooBig.Count == 0, "N3 kõik tarnitud vaikelehed (laser1 4000×1500 ja 6000×2000, star12 3000×1500 / 4000×1500 / 6000×1500, …) mahuvad masina lauale" + (tooBig.Count > 0 ? ": " + string.Join(", ", tooBig) : ""));

        // JobTime: hinnangu leht masina vaikelehtedest, H23 lipp. Enne (laud 3000×1500) teatas see iga Laser 1 ja Star 12 töö kohta.
        var old = shipped.ToDictionary(kv => kv.Key, kv => Clone(kv.Value));
        foreach (var m in old.Values) { m.BedWidthMm = 3000; m.BedHeightMm = 1500; }
        var cases = new (string Machine, double T, string Key, string Family, string Sheet)[]
        {
            ("laser1", 5, "must_teras__5", "must_teras", "4000×1500"),
            ("laser1", 15, "must_teras__15", "must_teras", "6000×2000"),
            ("star12", 5, "must_teras__5", "must_teras", "4000×1500"),
            ("star12", 15, "must_teras__15", "must_teras", "6000×1500"),
            ("star12", 2, "alumiinium__2", "alumiinium", "3000×1500"),
        };
        var now = cases.Select(c => JobTime.Compute(new JobInput { Parts = { Part(c.T, c.Key, c.Family) } }, shipped[c.Machine], hf)).ToList();
        var before = cases.Select(c => JobTime.Compute(new JobInput { Parts = { Part(c.T, c.Key, c.Family) } }, old[c.Machine], hf)).ToList();
        check(now.Zip(cases).All(p => p.First.SheetFormatText == p.Second.Sheet && !p.First.DefaultSheetExceedsBed)
              && before.Zip(cases).Count(p => p.First.DefaultSheetExceedsBed) == 4
              && now.Zip(before).All(p => p.First.SheetsCount == p.Second.SheetsCount),
            "N3 JobTime: laser1 5/15 mm ja star12 5/15 mm vaikeleht ei ületa lauda (varem H23 laua 3000×1500 pärast); lehtede arv ja leht ei muutu (laud ei mõjuta, kui masinal on vaikelehed)");

        // Masina laua järgi lõppkontrolli H16: detail 5500×2000 mahub Star 12 lauale, ei mahtunud 3000×1500-le.
        var fcStar = FitError(shipped["star12"], 5500, 2000);
        var fcOld = FitError(old["star12"], 5500, 2000);
        var fcLaser = FitError(shipped["laser1"], 5900, 1900);
        var fcFiber = FitError(shipped["fiiber"], 2900, 1500);
        check(!fcStar && fcOld && !fcLaser && !fcFiber && FitError(shipped["fiiber"], 3100, 1500) && FitError(shipped["laser1"], 6100, 1500) && !FitError(shipped["disc"], 3000, 1500),
            "N3 H16: 5500×2000 mahub Star 12 lauale (3000×1500 korral viga), Laser 1 5900×1900 ja Fiiber 2900×1500 mahuvad; Fiiberile 3100×1500 ja Laser 1-le 6100×1500 ei mahu; Disc 3000×1500 mahub");

        // Olemasolev paigaldus jätab oma laua väärtused: uuendus lisab ainult puuduvad võtmed.
        string dir = Path.Combine(Path.GetTempPath(), "bed-upgrade-" + Guid.NewGuid().ToString("N"));
        string cfg = Path.Combine(dir, "ConfigData");
        Directory.CreateDirectory(cfg);
        try
        {
            foreach (var f in Directory.GetFiles(shippedDir, "*.json")) if (!f.EndsWith("bysoft_par.json") && !f.EndsWith("ltt_lst.json")) File.Copy(f, Path.Combine(cfg, Path.GetFileName(f)));
            var machines = JsonNode.Parse(File.ReadAllText(Path.Combine(cfg, "machines.json")))!.AsArray();
            foreach (var m in machines.OfType<JsonObject>())
            {
                m["bed_width_mm"] = 3000; m["bed_height_mm"] = 1500;
                if (m["id"]!.GetValue<string>() == "laser1") m["bed_width_mm"] = 4000; // kasutaja enda väärtus
                m.Remove("ltt_corner_cycle_s"); // puuduv võti, et uuendus midagi lisaks
            }
            File.WriteAllText(Path.Combine(cfg, "machines.json"), machines.ToJsonString());
            var settings = JsonNode.Parse(File.ReadAllText(Path.Combine(cfg, "settings.json")))!.AsObject();
            settings["config_version"] = "2.7.15";
            File.WriteAllText(Path.Combine(cfg, "settings.json"), settings.ToJsonString());
            var plan = ConfigUpgrade.Plan(cfg, shippedDir);
            var pending = plan.PendingContent.TryGetValue(ConfigUpgrade.MachinesFile, out var node) ? node as JsonArray : null;
            bool bedsKept = pending == null || pending.OfType<JsonObject>().All(m => (m["bed_width_mm"]!.GetValue<double>() == (m["id"]!.GetValue<string>() == "laser1" ? 4000 : 3000))
                                                                                     && m["bed_height_mm"]!.GetValue<double>() == 1500);
            check(plan.NeedsUpgrade && pending != null && bedsKept && !plan.Changes.Any(c => c.Key.StartsWith("bed_", StringComparison.Ordinal)),
                "N3 uuendus: olemasoleva paigalduse laud (sh kasutaja enda laser1 4000 × 1500) jääb alles, ükski laua väli ei muutu (uuendus lisab ainult puuduvaid võtmeid)");
        }
        finally { try { Directory.Delete(dir, true); } catch { /* ajutine kaust */ } }
    }

    /// <summary>Masina koopia (kõik kirjutatavad omadused; kollektsioonid jagatud) – ainult laua võrdluseks.</summary>
    private static MachineConfig Clone(MachineConfig m)
    {
        var c = new MachineConfig();
        foreach (var p in typeof(MachineConfig).GetProperties().Where(p => p.CanRead && p.CanWrite && p.GetIndexParameters().Length == 0))
            p.SetValue(c, p.GetValue(m));
        return c;
    }

    /// <summary>H16 viga: detail ei mahu lauale ega ühelegi teadaolevale lehele (lehti ei anta).</summary>
    private static bool FitError(MachineConfig m, double w, double h)
    {
        var input = new FinalCheckInput
        {
            MachineId = m.Id, MachineBedWidthMm = m.BedWidthMm, MachineBedHeightMm = m.BedHeightMm,
            Rows = new List<FinalCheckRow> { new() { RowId = "r1", Name = "d", Quantity = 1, WidthMm = w, HeightMm = h, ThicknessMm = 2 } },
        };
        return FinalCheck.Evaluate(input).Any(i => i.Code == "H16" && i.Level == FinalCheckLevel.Error);
    }
}
