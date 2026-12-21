using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>
/// 27.10 (Jüri): selle arvuti ja Windowsi kasutaja seaded failis <c>%LocalAppData%\FinestSteelCalculator\local.json</c> (sama kaust mis
/// server.json). ConfigData/settings.json võib võrgukettal paigalduse korral olla mitme arvuti ühine – arvutipõhine kaust sinna ei sobi.
/// Puuduv või vigane fail = vaikeväärtused; salvestus on atomaarne (ajutine fail + asendus); tundmatud võtmed jäävad alles.
/// WPF-ist sõltumatu (test: tests/Workspace).
/// </summary>
public sealed class LocalSettings
{
    /// <summary>Monitori failide (Nestingu XLSX, Kalkulatsiooni Excel) ekspordi kaust; tühi = küsitakse iga kord.</summary>
    [JsonPropertyName("export_folder")] public string ExportFolder { get; set; } = "";
    /// <summary>Viimane dialoogiga valitud ekspordi kaust (dialoog avaneb seal).</summary>
    [JsonPropertyName("last_export_folder")] public string LastExportFolder { get; set; } = "";
    /// <summary>Vihje „Määra Seadetes ekspordi kaust …” on korra näidatud (ei korrata).</summary>
    [JsonPropertyName("export_folder_hint_shown")] public bool ExportFolderHintShown { get; set; }

    // Jüri 28.10: kasutusandmed (Seaded → Kasutusandmed). null = veel küsimata – enne nõusolekut ei koguta midagi.
    /// <summary>Kasutusandmete kogumine ja saatmine ettevõtte serverisse: true = lubatud, false = keelatud, null = küsimata.</summary>
    [JsonPropertyName("usage_data_enabled")] public bool? UsageDataEnabled { get; set; }
    /// <summary>Saada ilma kasutajanimeta (server salvestab kasutajaks „anonüümne” ja jätab arvuti tunnuse välja).</summary>
    [JsonPropertyName("usage_data_anonymous")] public bool UsageDataAnonymous { get; set; }
    /// <summary>Selle arvuti juhuslik püsiv tunnus kasutusandmetes (GUID, luuakse esimesel nõusolekul; ei sisalda arvuti ega kasutaja nime).</summary>
    [JsonPropertyName("usage_client_id")] public string UsageClientId { get; set; } = "";

    /// <summary>Kiri v2 (Jüri 08.11): impordiakna linnuke „Võta kogus failinimest” (<c>detail_16TK.dxf</c> → 16). Vaikimisi väljas: iga fail kogusega 1.</summary>
    [JsonPropertyName("quantity_from_file_name")] public bool QuantityFromFileName { get; set; }

    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// <summary>local.json tee. Keskkonnamuutuja CALCULAATOR_LOCAL_JSON asendab selle (testid ei puuduta kasutaja faili).</summary>
    public static string FilePath =>
        Environment.GetEnvironmentVariable("CALCULAATOR_LOCAL_JSON") is { Length: > 0 } custom
            ? custom
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FinestSteelCalculator", "local.json");

    /// <summary>Loeb faili; puuduv, lukus või vigane fail annab vaikeväärtused (programm töötab edasi).</summary>
    public static LocalSettings Load(string? path = null)
    {
        path ??= FilePath;
        try
        {
            if (!File.Exists(path)) return new LocalSettings();
            var loaded = JsonSerializer.Deserialize<LocalSettings>(File.ReadAllText(path), Json) ?? new LocalSettings();
            loaded.ExportFolder ??= "";
            loaded.LastExportFolder ??= "";
            loaded.UsageClientId ??= "";
            return loaded;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            return new LocalSettings();
        }
    }

    /// <summary>Salvestab atomaarselt (ajutine fail samas kaustas, siis asendus). false = ei õnnestunud (<paramref name="error"/>); eksport ei katke.</summary>
    public bool Save(out string? error, string? path = null)
    {
        path ??= FilePath;
        string temp = path + ".tmp";
        try
        {
            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(temp, JsonSerializer.Serialize(this, Json));
            File.Move(temp, path, overwrite: true);
            error = null;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            error = ex.Message;
            return false;
        }
    }
}
