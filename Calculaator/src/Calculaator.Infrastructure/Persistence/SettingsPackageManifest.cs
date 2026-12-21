using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace FinestSteelCalculator.Infrastructure.Persistence;

/// <summary>
/// Seadete paketi (<c>Calculaator_seaded_&lt;arvuti&gt;_&lt;yyyyMMdd_HHmm&gt;.zip</c>) <c>manifest.json</c> (spetsifikatsioon ptk 4.3):
/// vorming, skeem (uuem skeem → import keeldub), rakenduse versioon, loomise aeg, arvuti, failid koos SHA-256 ja suurusega
/// ning välja jäetud failid ja saladuste võtmed (<c>settings.json:monitor_api_password</c>).
/// </summary>
public sealed class SettingsPackageManifest
{
    public const string FormatId = "calculaator-settings-package";
    public const int CurrentSchema = 1;
    public const string FileName = "manifest.json";

    [JsonPropertyName("format")] public string Format { get; set; } = FormatId;
    [JsonPropertyName("schema")] public int Schema { get; set; } = CurrentSchema;
    [JsonPropertyName("app_version")] public string AppVersion { get; set; } = string.Empty;
    [JsonPropertyName("created_at")] public string CreatedAt { get; set; } = string.Empty;
    [JsonPropertyName("source")] public string Source { get; set; } = string.Empty;
    [JsonPropertyName("options")] public SettingsPackageManifestOptions Options { get; set; } = new();
    [JsonPropertyName("files")] public List<SettingsPackageManifestFile> Files { get; set; } = new();
    [JsonPropertyName("excluded")] public List<string> Excluded { get; set; } = new();
    [JsonPropertyName("warnings")] public List<string> Warnings { get; set; } = new();

    public string ToJson() => JsonSerializer.Serialize(this, ConfigJson.WriteOptions);

    /// <summary>Loeb manifesti; <paramref name="errors"/> = põhjused, miks paketti ei saa importida (vorming, skeem, kuju).
    /// null = manifest on loetamatu.</summary>
    public static SettingsPackageManifest? Parse(string json, List<string> errors)
    {
        JsonNode? node;
        try { node = JsonNode.Parse(json); }
        catch (JsonException ex)
        {
            errors.Add($"manifest.json on vigane JSON: {ex.Message}");
            return null;
        }
        if (node is not JsonObject root)
        {
            errors.Add("manifest.json ei ole JSON-objekt");
            return null;
        }
        string? format = ConfigUpgrade.Str(root, "format");
        if (!string.Equals(format, FormatId, StringComparison.Ordinal))
            errors.Add($"Tundmatu paketi vorming „{format ?? "(puudub)"}” – oodati „{FormatId}”");
        int schema = 0;
        if (root["schema"] is JsonValue sv && sv.TryGetValue<int>(out var s)) schema = s;
        else if (ConfigUpgrade.Num(root, "schema") is { } sd && sd == Math.Floor(sd) && sd >= int.MinValue && sd <= int.MaxValue) schema = (int)sd;
        else errors.Add("manifest.json: schema puudub või ei ole täisarv");
        if (schema > CurrentSchema)
            errors.Add($"Pakett on uuemast Calculaatori versioonist (skeem {schema}, see programm toetab skeemi {CurrentSchema}) – uuenda programm");
        else if (schema < 1 && root.ContainsKey("schema") && errors.Count == 0)
            errors.Add($"manifest.json: vigane skeem {schema}");
        SettingsPackageManifest? manifest = null;
        try { manifest = root.Deserialize<SettingsPackageManifest>(); }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        {
            errors.Add($"manifest.json kuju on vigane: {ex.Message}");
        }
        if (manifest != null && manifest.Files.Count == 0) errors.Add("manifest.json: failide loend on tühi");
        return manifest;
    }
}

public sealed class SettingsPackageManifestFile
{
    /// <summary>Tee paketis: <c>config/settings.json</c>, <c>assets/logo.png</c>.</summary>
    [JsonPropertyName("path")] public string Path { get; set; } = string.Empty;
    /// <summary>settings, machines, materials, human_factor, technologies, cut_time_calibration, technology_table, clients, config, logo.</summary>
    [JsonPropertyName("kind")] public string Kind { get; set; } = string.Empty;
    [JsonPropertyName("sha256")] public string Sha256 { get; set; } = string.Empty;
    [JsonPropertyName("bytes")] public long Bytes { get; set; }
}

/// <summary>Ekspordi valikud (info impordi eelvaatele).</summary>
public sealed class SettingsPackageManifestOptions
{
    [JsonPropertyName("materials")] public bool Materials { get; set; } = true;
    [JsonPropertyName("technology_tables")] public bool TechnologyTables { get; set; }
    [JsonPropertyName("clients")] public bool Clients { get; set; }
}
