using System.Text.Json;
using System.Text.Json.Serialization;
using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.Core.Services;

/// <summary>
/// 2.7.31 (kiri p 1.2.1): töökava mall nagu TruTopsi „Work plans”: „0. FIBER1” = 10 JOONEST, 20 FIBER1, 30 KOMPL; „1.1. FIBER1_P1” lisab
/// pingi ja komplekteerimise vahele PAINDE1. Impordiaknas valitud mall annab partiile pingi ja igale detailile lisaoperatsioonid. Mallid on
/// failis ConfigData\work_plans.json ja neid saab Seadetes lisada, muuta ja kustutada.
/// </summary>
public sealed class WorkPlan
{
    /// <summary>Nimi nimekirjas, nt „1.1. FIBER1_P1”.</summary>
    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
    /// <summary>Pink (machines.json id).</summary>
    [JsonPropertyName("machine_id")] public string MachineId { get; set; } = string.Empty;
    /// <summary>Lisaoperatsioonid pingi ja KOMPL-i vahel, järjekorras (part_operations.json koodid, nt PAINDE1).</summary>
    [JsonPropertyName("operations")] public List<string> Operations { get; set; } = new();
}

/// <summary>Ühe detaili marsruudi rida: operatsiooni number (10, 20, …), kood ja kas see on fikseeritud (JOONEST, pink, KOMPL).</summary>
public sealed record RouteStep(int Number, string Code, bool Fixed, int ExtraIndex)
{
    /// <summary>„10 / JOONEST” – sama kuju mis Monitori veerus B (ilma „Operation:” sõnata).</summary>
    public string Label => $"{Number} / {Code}";
}

public static class WorkPlans
{
    public const string Drawing = "JOONEST";
    public const string Assembly = "KOMPL";
    public const string FileName = "work_plans.json";

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Vaikimisi mallid igale pingile: „0. KOOD” (ainult lõikus), „1.1. KOOD_P1” (+ PAINDE1), „1.2. KOOD_P2” (+ PAINDE2).</summary>
    public static List<WorkPlan> Defaults(IEnumerable<MachineConfig> machines)
    {
        var list = machines.Where(m => !string.IsNullOrWhiteSpace(m.Id)).ToList();
        var result = new List<WorkPlan>();
        foreach (var m in list) result.Add(new WorkPlan { Name = $"0. {m.MonitorCodeOrDefault}", MachineId = m.Id });
        foreach (var m in list) result.Add(new WorkPlan { Name = $"1.1. {m.MonitorCodeOrDefault}_P1", MachineId = m.Id, Operations = new() { "PAINDE1" } });
        foreach (var m in list) result.Add(new WorkPlan { Name = $"1.2. {m.MonitorCodeOrDefault}_P2", MachineId = m.Id, Operations = new() { "PAINDE2" } });
        return result;
    }

    /// <summary>Loeb mallid; puuduv või vigane fail → vaikimisi mallid (vigase faili korral <paramref name="error"/>).</summary>
    public static List<WorkPlan> Load(string path, IEnumerable<MachineConfig> machines, out string error)
    {
        error = string.Empty;
        try
        {
            if (File.Exists(path))
            {
                var loaded = JsonSerializer.Deserialize<List<WorkPlan>>(File.ReadAllText(path), Json);
                if (loaded is { Count: > 0 }) return Normalize(loaded);
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            error = $"{FileName} on vigane ({ex.Message}); kasutatakse vaikimisi töökavasid.";
        }
        return Defaults(machines);
    }

    public static void Save(string path, IEnumerable<WorkPlan> plans)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
        string tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(Normalize(plans), Json));
        File.Move(tmp, path, overwrite: true);
    }

    /// <summary>Tühjad nimed ja koodid välja, koodid suurtähtedega, JOONEST/KOMPL ei ole lisaoperatsioonid (need on igal detailil niikuinii);
    /// sama nimega teine mall jäetakse välja.</summary>
    public static List<WorkPlan> Normalize(IEnumerable<WorkPlan> plans)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<WorkPlan>();
        foreach (var p in plans)
        {
            string name = (p.Name ?? string.Empty).Trim();
            if (name.Length == 0 || !seen.Add(name)) continue;
            result.Add(new WorkPlan
            {
                Name = name,
                MachineId = (p.MachineId ?? string.Empty).Trim(),
                Operations = CleanExtras(p.Operations ?? new()),
            });
        }
        return result;
    }

    /// <summary>Lisaoperatsioonid ilma tühjade, JOONEST-i, KOMPL-i ja pingikoodita (pink on marsruudis 20).</summary>
    public static List<string> CleanExtras(IEnumerable<string> codes, string? machineCode = null)
        => codes.Select(c => (c ?? string.Empty).Trim().ToUpperInvariant())
            .Where(c => c.Length > 0 && c != Drawing && c != Assembly && !string.Equals(c, machineCode, StringComparison.OrdinalIgnoreCase))
            .ToList();

    /// <summary>Detaili marsruut: 10 JOONEST, 20 pink, lisaoperatsioonid (30, 40, …), viimasena KOMPL. Number kasvab 10 kaupa, nii et lisamine
    /// nummerdab kõik järgnevad ümber (kiri p 2.1.5.2: PAINDE1 saab 30, KOMPL 40).</summary>
    public static List<RouteStep> Route(string machineCode, IReadOnlyList<string> extras)
    {
        var steps = new List<RouteStep> { new(10, Drawing, true, -1), new(20, string.IsNullOrWhiteSpace(machineCode) ? "?" : machineCode.Trim(), true, -1) };
        var clean = CleanExtras(extras, machineCode);
        for (int i = 0; i < clean.Count; i++) steps.Add(new(30 + 10 * i, clean[i], false, i));
        steps.Add(new(30 + 10 * clean.Count, Assembly, true, -1));
        return steps;
    }

    /// <summary>Uue operatsiooni koht lisaoperatsioonide loendis, kui marsruudis on valitud rida <paramref name="selectedStep"/> (Alt+G): see lisatakse
    /// valitud operatsiooni ETTE. JOONEST-i ja pingi ette ei saa (lõikus on alati esimene) – siis pingi järele; KOMPL valitud või midagi valimata →
    /// KOMPL-i ette (loendi lõppu).</summary>
    public static int InsertIndex(IReadOnlyList<RouteStep> route, int selectedStep)
    {
        if (selectedStep < 0 || selectedStep >= route.Count) return route.Count(s => !s.Fixed);
        var step = route[selectedStep];
        if (!step.Fixed) return step.ExtraIndex;
        return step.Code == Assembly ? route.Count(s => !s.Fixed) : 0;
    }

    /// <summary>Operatsiooni lisamine valitud rea ette (<see cref="InsertIndex"/>); tagastab uue lisaoperatsioonide loendi.</summary>
    public static List<string> Insert(IReadOnlyList<string> extras, string machineCode, int selectedStep, string code)
    {
        var clean = CleanExtras(extras, machineCode);
        var route = Route(machineCode, clean);
        string c = (code ?? string.Empty).Trim().ToUpperInvariant();
        if (c.Length == 0 || c == Drawing || c == Assembly) return clean;
        clean.Insert(Math.Clamp(InsertIndex(route, selectedStep), 0, clean.Count), c);
        return clean;
    }
}
