using System.IO;
using System.Text.Json;
using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>2.7.31: lisatööde kataloog (ConfigData\part_operations.json, sama mis Lisatööd aknas) Alt+G valikule ja töökavade redaktorile.</summary>
public static class OperationCatalog
{
    public sealed record Entry(string Code, string Name, string Unit, double SetupMin, double RunMin)
    {
        public string Display => string.IsNullOrWhiteSpace(Name) ? Code : $"{Code} – {Name}";
    }

    private static readonly Entry[] Defaults =
    {
        new("PAINDE1", "Painutus 1", "painet", 15, 0.35), new("PAINDE2", "Painutus 2", "painet", 15, 0.35),
        new("KEERE", "Keermestamine", "ava", 15, 0.25), new("LIHV", "Lihvimine", "tk", 15, 0.35),
        // Kiri v2 (Jüri 08.11): WELD (Keevitus) ja PAINT (Värvimine) eemaldatud – neid töökeskusi Monitoris pole (OperationCatalogRules).
        new("ALLHANGE", "Allhange", "tk", 0, 0), new("LISATOO", "Muu lisatöö", "tk", 15, 0.5),
    };

    /// <summary>Kataloog ilma KOMPL-i ja JOONEST-ita (need on igas marsruudis niikuinii), koodi järgi. Tarnitud kujul WELD/PAINT jäetakse
    /// välja (Monitoris neid töökeskusi pole, <see cref="Core.Services.OperationCatalogRules"/>); kasutaja oma kirjed jäävad.</summary>
    public static IReadOnlyList<Entry> Load()
    {
        var list = new List<Entry>();
        try
        {
            string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ConfigData", "part_operations.json");
            if (File.Exists(path))
                foreach (var item in JsonSerializer.Deserialize<List<JsonElement>>(File.ReadAllText(path)) ?? new())
                {
                    string code = item.TryGetProperty("code", out var c) ? c.GetString() ?? "" : "";
                    if (code.Trim().Length == 0) continue;
                    string name = item.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                    if (Core.Services.OperationCatalogRules.IsRetiredDefault(code, name)) continue;   // vana tarnitud WELD/PAINT: Monitoris pole
                    list.Add(new Entry(code.Trim().ToUpperInvariant(), name,
                        item.TryGetProperty("unit", out var u) ? u.GetString() ?? "" : "",
                        item.TryGetProperty("setup_min", out var s) && s.TryGetDouble(out var sv) ? sv : 0,
                        item.TryGetProperty("run_min", out var r) && r.TryGetDouble(out var rv) ? rv : 0));
                }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or InvalidOperationException)
        {
            AppLogger.LogException("Lisatööd", ex, "part_operations.json lugemine");
        }
        if (list.Count == 0) list.AddRange(Defaults);
        return list.Where(e => e.Code != Core.Services.WorkPlans.Drawing && e.Code != Core.Services.WorkPlans.Assembly)
            .GroupBy(e => e.Code).Select(g => g.First()).OrderBy(e => e.Code, StringComparer.Ordinal).ToList();
    }

    /// <summary>Uus lisatöö detailile (nagu Lisatööd aknas: kogus 1, hind 0 – hinda saab tabelis muuta).</summary>
    public static PartOperation NewOperation(string code, IReadOnlyList<Entry>? catalog = null)
    {
        var e = (catalog ?? Load()).FirstOrDefault(x => string.Equals(x.Code, code, StringComparison.OrdinalIgnoreCase));
        return new PartOperation { Code = code.Trim().ToUpperInvariant(), Name = e?.Name ?? code, Unit = e?.Unit ?? "tk", Quantity = 1, UnitPrice = 0,
            SetupMin = e?.SetupMin ?? 0, RunMin = e?.RunMin ?? 0 };
    }
}
