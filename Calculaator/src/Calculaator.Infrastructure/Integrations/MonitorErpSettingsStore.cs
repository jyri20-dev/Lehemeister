using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace FinestSteelCalculator.Infrastructure.Integrations;

/// <summary>
/// Monitori ühenduse seaded arvuti ja Windowsi kasutaja kohta: <c>%LOCALAPPDATA%\FinestSteelCalculator\monitor.json</c>
/// (nagu server.json, <see cref="Persistence.SharedServerClient.SaveConfig"/>). Parool on kaitstud DPAPI-ga (CurrentUser):
/// fail ei sobi teisele kasutajale ega arvutile ning seda ei panda settings.json-i ega seadete paketti. Kirjutus on aatomiline.
/// </summary>
public static class MonitorErpSettingsStore
{
    /// <summary>Faili tee; keskkonnamuutuja CALCULAATOR_MONITOR_JSON asendab selle (testid).</summary>
    public static string ConfigPath =>
        Environment.GetEnvironmentVariable("CALCULAATOR_MONITOR_JSON") is { Length: > 0 } custom
            ? custom
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FinestSteelCalculator", "monitor.json");

    /// <summary>Faili puudumisel tühjad seaded. Vigane JSON → <see cref="InvalidDataException"/>; teise kasutaja parool → <see cref="CryptographicException"/>.</summary>
    public static MonitorErpSettings Read()
    {
        string path = ConfigPath;
        if (!File.Exists(path)) return new MonitorErpSettings();
        MonitorErpSettings result;
        try
        {
            result = JsonSerializer.Deserialize<MonitorErpSettings>(File.ReadAllText(path), new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
                ?? throw new InvalidDataException($"monitor.json on tühi ({path}).");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"monitor.json ei ole korrektne JSON ({path}): {ex.Message}", ex);
        }
        if (result.ProtectedPassword.Length > 0)
        {
            if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Monitori parool on kaitstud Windowsi DPAPI-ga.");
            result.Password = Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(result.ProtectedPassword), null, DataProtectionScope.CurrentUser));
        }
        return result;
    }

    /// <summary>Kontrollib (ilma paroolita ka lubatud: siis saatmine ei ole seadistatud) ja kirjutab aatomiliselt.</summary>
    public static void Save(MonitorErpSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var copy = settings.Clone();
        copy.Host = MonitorErpUrls.NormalizeHost(copy.Host);
        copy.Language = (copy.Language ?? "en").Trim().ToLowerInvariant();
        copy.CompanyNumber = (copy.CompanyNumber ?? "").Trim();
        copy.Username = (copy.Username ?? "").Trim();
        copy.CertificateFingerprint = MonitorCertificatePinning.Normalize(copy.CertificateFingerprint);
        if (copy.Host.Length > 0) MonitorErpUrls.Validate(copy, requireCredentials: false);
        if (copy.Password.Length == 0) copy.ProtectedPassword = "";
        else
        {
            if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Monitori parool kaitstakse Windowsi DPAPI-ga.");
            copy.ProtectedPassword = Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(copy.Password), null, DataProtectionScope.CurrentUser));
        }
        string path = ConfigPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(copy, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temp, path, true);
    }
}
