using System.Collections.Concurrent;

namespace FinestSteelCalculator.Infrastructure.Persistence;

public static class SharedConfiguration
{
    public static readonly string[] FileNames = { "cut_time_settings.json", "machines.json", "materials.json", "technologies.json", "cut_time_calibration.json", "human_factor.json", "bysoft_par.json", "trutops_rules.json", "ltt_lst.json" };
    private static readonly ConcurrentDictionary<string, SharedServerClient> Sessions = new(StringComparer.OrdinalIgnoreCase);
    public static void Register(string dir, SharedServerClient client) => Sessions.TryAdd(Path.GetFullPath(dir), client);
    public static async Task RefreshAsync(string dir, CancellationToken ct = default)
    {
        if (!Sessions.TryGetValue(Path.GetFullPath(dir), out var client)) return;
        // Download and validate everything first; a failed connection cannot produce a partly refreshed cache.
        var files = new Dictionary<string, string?>();
        foreach (var name in FileNames)
        {
            var json = await client.LoadConfigurationAsync(name, ct);
            if (json != null) { using var doc = System.Text.Json.JsonDocument.Parse(json); }
            files[name] = json;
        }
        if (files["machines.json"] == null || files["materials.json"] == null)
            throw new InvalidDataException("Serveris puuduvad masinad või materjalid. Paigalda server peaarvuti täieliku andmestikuga; kohalikke andmeid ei asendatud.");
        Directory.CreateDirectory(dir);
        foreach (var (name, json) in files)
        {
            var path = Path.Combine(dir, name);
            if (json == null)
            {
                // Preserve a backup, but never let another PC's local data impersonate the server's data.
                if (File.Exists(path)) File.Move(path, path + ".before_shared", true);
            }
            else if (!File.Exists(path) || await File.ReadAllTextAsync(path, ct) != json)
                ConfigFileExchange.ReplaceFile(path, json);
        }
    }
    public static async Task SaveAsync(string dir, string name, string json, CancellationToken ct = default)
    {
        if (!FileNames.Contains(name)) return;
        if (Sessions.TryGetValue(Path.GetFullPath(dir), out var client))
            await client.SaveConfigurationAsync(name, json, ct);
    }
}
