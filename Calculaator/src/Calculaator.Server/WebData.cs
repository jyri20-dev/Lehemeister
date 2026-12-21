using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using System.Text.Json;

namespace Calculaator.Server;

/// <summary>A read-only snapshot from the same database used by the desktop clients.</summary>
public sealed class WebData(string dataDir)
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private string _stamp = "";
    private Snapshot? _snapshot;
    public sealed record Snapshot(AppSettings Settings, IReadOnlyList<MachineConfig> Machines, IReadOnlyList<MaterialConfig> Materials,
        IReadOnlyList<TechnologyRule> Technologies, CutTimeCalibration? Calibration, CuttingParameterTable? Ltt,
        TruTopsRules? Rules, HumanFactorConfig? HumanFactor, IReadOnlyList<ClientConfig> Clients);

    public async Task<Snapshot> LoadAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            using var conn = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Path.Combine(dataDir, "shared.sqlite") }.ToString());
            await conn.OpenAsync(ct);
            using var tx = conn.BeginTransaction(deferred: true);
            using var read = conn.CreateCommand(); read.Transaction = tx;
            read.CommandText = "SELECT name,revision,json FROM configurations ORDER BY name";
            var documents = new Dictionary<string, string>(); var revisions = new List<string>();
            using (var reader = read.ExecuteReader())
                while (reader.Read()) { documents[reader.GetString(0)] = reader.GetString(2); revisions.Add(reader.GetString(0) + ":" + reader.GetInt64(1)); }
            var clients = new List<ClientConfig>();
            using var customers = conn.CreateCommand(); customers.Transaction = tx;
            customers.CommandText = "SELECT id,name FROM clients ORDER BY name";
            using (var reader = customers.ExecuteReader())
                while (reader.Read()) clients.Add(new ClientConfig { Id = reader.GetString(0), Name = reader.GetString(1) });
            tx.Commit();
            var lttPath = Path.Combine(dataDir, "cutting_parameters.json");
            var settingsPath = Path.Combine(dataDir, "ConfigStore", "settings.json");
            string stamp = string.Join(";", revisions) + "|" + File.GetLastWriteTimeUtc(lttPath).Ticks + "|" + File.GetLastWriteTimeUtc(settingsPath).Ticks
                + "|" + string.Join(";", clients.Select(c => c.Id + ":" + c.Name));
            if (_snapshot != null && stamp == _stamp) return _snapshot;
            if (!documents.ContainsKey("machines.json") || !documents.ContainsKey("materials.json"))
                throw new InvalidDataException("Serveris puuduvad masinate või materjalide andmed. Uuenda peaarvuti paigaldust täieliku andmestikuga.");
            var dir = Path.Combine(dataDir, "WebRuntime"); Directory.CreateDirectory(dir);
            foreach (var name in SharedConfiguration.FileNames)
            {
                var path = Path.Combine(dir, name);
                if (documents.TryGetValue(name, out var json)) await File.WriteAllTextAsync(path, json, ct);
                else if (File.Exists(path)) File.Delete(path);
            }
            using var baseSettings = JsonDocument.Parse(File.Exists(settingsPath) ? await File.ReadAllTextAsync(settingsPath, ct) : "{}");
            var settings = baseSettings.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone());
            if (documents.TryGetValue("cut_time_settings.json", out var common))
            {
                using var parsed = JsonDocument.Parse(common);
                foreach (var property in parsed.RootElement.EnumerateObject())
                    if (SettingsRepository.SharedCutTimeKeys.Contains(property.Name)) settings[property.Name] = property.Value.Clone();
            }
            // Paths on a workstation are not meaningful in the server process.
            settings["bysoft_par_cache_path"] = JsonSerializer.SerializeToElement("");
            await File.WriteAllTextAsync(Path.Combine(dir, "settings.json"), JsonSerializer.Serialize(settings), ct);
            var repo = new SettingsRepository(dir, useSharedServer: false);
            var machines = await repo.LoadMachinesAsync(ct);
            var (human, _) = await HumanFactorRepository.LoadAsync(dir, machines, ct);
            var loaded = new Snapshot(await repo.LoadSettingsAsync(ct), MachineCatalog.ActiveMachines(machines),
                await repo.LoadMaterialsAsync(ct), (await repo.LoadTechnologyRulesAsync(ct)).Where(t => t.Enabled).OrderByDescending(t => t.Priority).ToList(),
                await repo.LoadCutTimeCalibrationAsync(ct), await LoadLtt(repo, lttPath, dir, ct), await repo.LoadTruTopsRulesAsync(ct), human, clients);
            _stamp = stamp; _snapshot = loaded;
            return loaded;
        }
        finally { _gate.Release(); }
    }
    private static async Task<CuttingParameterTable?> LoadLtt(SettingsRepository repo, string source, string dir, CancellationToken ct)
    {
        var target = Path.Combine(dir, "cutting_parameters.json");
        if (File.Exists(source)) File.Copy(source, target, true); else if (File.Exists(target)) File.Delete(target);
        return await repo.LoadCuttingParametersAsync(ct);
    }
}
