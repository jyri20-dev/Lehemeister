// 2.7.29 sõltumatu kontroll: veebitöö reeglid ilma serverita. Tarnitud ConfigData (machines.json, materials.json, settings.json …) laetakse nagu server seda teeb
// (SettingsRepository), seejärel kontrollitakse WebCalculation.Validate / Calculate:
//  - detailide vahe vähemalt paksuse väikseim (0 mm ei ole lubatud), kiire laiune vahe on ainult TwinLine'iga;
//  - TwinLine kehtib ainult masinal, mis seda lubab (Laser 1, Star 12); teisel masinal vahe jääb tavaliseks ja tulemus ütleb seda.
// Ainult sünteetilised detailid. Võrku ei kasutata.
using Calculaator.Server;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Infrastructure.Persistence;

int passed = 0, failed = 0;
void Check(bool condition, string name)
{
    if (condition) { passed++; Console.WriteLine("PASS: " + name); }
    else { failed++; Console.WriteLine("FAIL: " + name); }
}

string temp = Path.Combine(Path.GetTempPath(), "CalculaatorWebTwinLine-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(temp);
try
{
    foreach (var file in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "ConfigData"), "*.json"))
        File.Copy(file, Path.Combine(temp, Path.GetFileName(file)));
    var repo = new SettingsRepository(temp, useSharedServer: false);
    var machines = await repo.LoadMachinesAsync();
    // Jüri 28.10: tarnitud masinatel on aja kordaja (laser1 1,17, fiiber 1,38, star12 1,82); lõikeaja mudeli testid kontrollivad aega ilma kordajata.
    foreach (var m in machines) m.TimeMultiplier = 1.0;
    var materials = await repo.LoadMaterialsAsync();
    var snapshot = new WebData.Snapshot(await repo.LoadSettingsAsync(), MachineCatalog.ActiveMachines(machines), materials,
        (await repo.LoadTechnologyRulesAsync()).Where(t => t.Enabled).OrderByDescending(t => t.Priority).ToList(),
        await repo.LoadCutTimeCalibrationAsync(), null, await repo.LoadTruTopsRulesAsync(), null, new List<ClientConfig>());

    var laser = snapshot.Machines.FirstOrDefault(m => m.Id == "laser1");
    var star = snapshot.Machines.FirstOrDefault(m => m.Id == "star12");
    var disc = snapshot.Machines.FirstOrDefault(m => m.Id == "disc");
    Check(laser is { TwinLine: true } && star is { TwinLine: true } && disc is { TwinLine: false }, "shipped machines: Laser 1 and Star 12 allow TwinLine, the 8kW Disc does not");
    Check(snapshot.Machines.Where(m => m.TwinLine).Select(m => m.Id).OrderBy(x => x).SequenceEqual(new[] { "laser1", "star12" }), "shipped machines: exactly Laser 1 and Star 12 allow TwinLine, no other machine");
    var thin = materials.FirstOrDefault(m => Math.Abs(m.ThicknessMm - 3) < 1e-9);
    var eight = materials.FirstOrDefault(m => Math.Abs(m.ThicknessMm - 8) < 1e-9);
    if (laser == null || star == null || disc == null || thin == null || eight == null) { Console.WriteLine("FAIL: shipped configuration misses a machine or a 3 / 8 mm material"); return 1; }

    Part Rect(string id, double w, double h, int qty) => new()
    {
        Id = id, Name = id, WidthMm = w, HeightMm = h, Quantity = qty, PerimeterMm = 2 * (w + h), PierceCount = 1,
        Outlines = new() { new() { new(0, 0), new(w, 0), new(w, h), new(0, h) } }, Contours = new(), SourceMeta = new(),
    };
    WebWork Work(string machine, MaterialConfig material, double gap, bool twin)
        => new(new List<Part> { Rect("A", 100, 50, 4), Rect("B", 60, 60, 3) }, machine, material.Key, new() { new(1000, 500) }, Gap: gap, Margin: 5, RotationStepDeg: 90,
            UseHoles: false, TimeLimitSeconds: 30, ClientName: "", TwinLine: twin);
    string Error(Func<object?> run) { try { run(); return ""; } catch (ArgumentException ex) { return ex.Message; } }

    // 0 mm ja liiga väike vahe: keelatud, ka TwinLine'iga ja ka TwinLine'i masinal
    foreach (var (name, machine) in new[] { ("Laser 1", laser.Id), ("Star 12", star.Id), ("Disc", disc.Id) })
        foreach (bool twin in new[] { false, true })
        {
            Check(Error(() => WebCalculation.Validate(Work(machine, thin, 0, twin), snapshot)).Contains("0 mm ei ole lubatud"), $"web: spacing 0 mm is refused ({name}, 3 mm, TwinLine {(twin ? "on" : "off")})");
            Check(Error(() => WebCalculation.Validate(Work(machine, thin, 4.9, twin), snapshot)).Contains("vähemalt 5"), $"web: spacing 4.9 mm at 3 mm is refused ({name}, TwinLine {(twin ? "on" : "off")})");
            Check(Error(() => WebCalculation.Validate(Work(machine, eight, 7.4, twin), snapshot)).Contains("vähemalt 7.5") || Error(() => WebCalculation.Validate(Work(machine, eight, 7.4, twin), snapshot)).Contains("vähemalt 7,5"),
                $"web: spacing 7.4 mm at 8 mm (minimum 7.5) is refused ({name}, TwinLine {(twin ? "on" : "off")})");
        }
    Check(Error(() => WebCalculation.Validate(Work(laser.Id, thin, 5, true), snapshot)) == "" && Error(() => WebCalculation.Validate(Work(disc.Id, eight, 7.5, false), snapshot)) == "",
        "web: the minimum spacing (5 mm at 3 mm, 7.5 mm at 8 mm) is accepted");
    Check(Error(() => WebCalculation.Validate(Work(laser.Id, thin, double.NaN, false), snapshot)) != "" && Error(() => WebCalculation.Validate(Work(laser.Id, thin, -1, false), snapshot)) != "",
        "web: NaN and negative spacing are refused");

    // TwinLine ainult masinal, mis seda lubab
    var onLaser = WebCalculation.Calculate(Work(laser.Id, thin, 5, true), snapshot);
    var onStar = WebCalculation.Calculate(Work(star.Id, thin, 5, true), snapshot);
    var onDisc = WebCalculation.Calculate(Work(disc.Id, thin, 5, true), snapshot);
    var offLaser = WebCalculation.Calculate(Work(laser.Id, thin, 5, false), snapshot);
    Check(onLaser.TwinLine && onStar.TwinLine, "web: TwinLine on with Laser 1 / Star 12 is applied");
    Check(!onDisc.TwinLine && onDisc.Warnings.Any(w => w.Contains("TwinLine ei ole masinaga") && w.Contains("Laser 1 ja Star 12")), "web: TwinLine on with the Disc is not applied and the result says why");
    Check(!offLaser.TwinLine && !offLaser.Warnings.Any(w => w.Contains("TwinLine")), "web: TwinLine off with Laser 1: no TwinLine, no TwinLine warning");
    Check(onLaser.Gap == 5 && onDisc.Gap == 5 && onLaser.Warnings.Any(w => w.Contains("kahe TwinLine-detaili vahe on kiire laius") && w.Contains("5 mm")), "web: the result keeps the ordinary spacing (5 mm) and names the beam for two TwinLine parts");
    Check(Math.Abs(onLaser.TotalPrice - offLaser.TotalPrice) < 1e-9 && Math.Abs(onLaser.CutTimeMin - offLaser.CutTimeMin) < 1e-9, "web: TwinLine changes neither the price nor the cut time (only the room between parts)");
    // Tundmatu / vale masin: Validate ütleb
    Check(Error(() => WebCalculation.Validate(Work("olematu", thin, 5, true), snapshot)).Contains("Vali masin"), "web: an unknown machine is refused");

    // Masin kasutaja muudetud seadega: Disc lubatud, Laser 1 keelatud
    var changed = new WebData.Snapshot(snapshot.Settings, snapshot.Machines.Select(m => m.Id == "disc" ? CloneWith(m, true) : m.Id == "laser1" ? CloneWith(m, false) : m).ToList(), snapshot.Materials,
        snapshot.Technologies, snapshot.Calibration, null, snapshot.Rules, null, snapshot.Clients);
    Check(WebCalculation.Calculate(Work(disc.Id, thin, 5, true), changed).TwinLine && !WebCalculation.Calculate(Work(laser.Id, thin, 5, true), changed).TwinLine,
        "web: the machine setting decides (Disc switched on is allowed, Laser 1 switched off is not)");
}
finally
{
    try { if (Path.GetFileName(temp).StartsWith("CalculaatorWebTwinLine-", StringComparison.Ordinal)) Directory.Delete(temp, true); } catch (IOException) { }
}
Console.WriteLine($"Web TwinLine: {passed} checks passed, {failed} failed.");
return failed == 0 ? 0 : 1;

static MachineConfig CloneWith(MachineConfig m, bool twinLine)
{
    var copy = (MachineConfig)typeof(object).GetMethod("MemberwiseClone", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(m, null)!;
    copy.TwinLine = twinLine;
    return copy;
}
