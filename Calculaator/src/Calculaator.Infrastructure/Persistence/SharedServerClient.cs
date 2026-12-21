using FinestSteelCalculator.Core.Models;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using System.Net.Http.Json;
using System.Text.Json;

namespace FinestSteelCalculator.Infrastructure.Persistence;

/// <summary>Optional server connection; no config file means the original local workflow.</summary>
public sealed class SharedServerClient
{
    private readonly HttpClient _http;
    private long? _clientsRevision;
    private readonly Dictionary<string, long> _configRevisions = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _configGate = new(1, 1);
    private SharedServerClient(HttpClient http) => _http = http;

    /// <summary>Kasutaja server.json tee. Keskkonnamuutuja CALCULAATOR_SERVER_JSON asendab selle: automaattestid viitavad
    /// olematule failile, et testarvuti kasutajaprofiili serveriseadistus ei lülitaks neid serverirežiimi.</summary>
    public static string ConfigPath =>
        Environment.GetEnvironmentVariable("CALCULAATOR_SERVER_JSON") is { Length: > 0 } custom
            ? custom
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "FinestSteelCalculator", "server.json");

    public static ServerConfig ReadConfig()
    {
        if (!File.Exists(ConfigPath)) return new ServerConfig { Mode = "local" };
        try
        {
            var result = JsonSerializer.Deserialize<ServerConfig>(File.ReadAllText(ConfigPath),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
                ?? throw new InvalidDataException($"server.json on tühi ({ConfigPath}).");
            if (result.ProtectedPassword.Length > 0)
            {
                if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Serveri parool on kaitstud Windowsi DPAPI-ga.");
                result.Password = Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(result.ProtectedPassword), null, DataProtectionScope.CurrentUser));
            }
            return result;
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"server.json ei ole korrektne JSON ({ConfigPath}): {ex.Message}", ex);
        }
    }

    public static void SaveConfig(ServerConfig config)
    {
        if (config.Mode != "local" && config.Mode != "server" && config.Mode != "host")
            throw new ArgumentException("Vali kohalik arvuti, peaarvuti või tööarvuti.");
        if (config.Mode != "local") Validate(config);
        if (config.Password.Length == 0) config.ProtectedPassword = "";
        else
        {
            if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Serveri parool kaitstakse Windowsi DPAPI-ga.");
            config.ProtectedPassword = Convert.ToBase64String(
                ProtectedData.Protect(Encoding.UTF8.GetBytes(config.Password), null, DataProtectionScope.CurrentUser));
        }
        Directory.CreateDirectory(Path.GetDirectoryName(ConfigPath)!);
        var temp = ConfigPath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(config, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temp, ConfigPath, true);
    }

    public static bool CanChooseStartupMode(ServerConfig config)
    {
        if (!config.ShowStartupChoice || (config.Mode != "host" && config.Mode != "server")) return false;
        try { Validate(config); return true; }
        catch (Exception ex) when (ex is ArgumentException or InvalidDataException) { return false; }
    }

    public static async Task<string> TestConnectionAsync(ServerConfig config, CancellationToken ct = default)
    {
        Validate(config);
        using var http = CreateHttpClient(config);
        using var response = await http.GetAsync("api/v1/clients", ct);
        response.EnsureSuccessStatusCode();
        using var cutting = await http.GetAsync("api/v1/cutting-parameters", ct);
        if (cutting.StatusCode != HttpStatusCode.NotFound) cutting.EnsureSuccessStatusCode();
        return cutting.StatusCode == HttpStatusCode.NotFound
            ? "Ühendus töötab. Serveris pole veel lõikeparameetreid."
            : "Ühendus töötab. Kliendid ja lõikeparameetrid on saadaval.";
    }

    /// <summary>
    /// Serveriklient kasutaja server.json-i järgi; null = kohalik režiim. Vigane fail (katkine JSON, http:// mitte-loopback,
    /// lühike võti) ei viska: rakendus käivitub kohalikus režiimis ja <paramref name="configError"/> nimetab faili ja põhjuse,
    /// et kasutaja saaks Seadete lehel seadistuse parandada (erind siin sulgeks rakenduse enne Seadete lehele jõudmist).
    /// </summary>
    public static SharedServerClient? FromUserConfig(out string configError)
    {
        configError = string.Empty;
        try
        {
            var config = ReadConfig();
            if (config.Mode == "local") return null;
            Validate(config);
            return new SharedServerClient(CreateHttpClient(config));
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or FormatException or ArgumentException or CryptographicException or PlatformNotSupportedException)
        {
            configError = ex.Message.Contains(ConfigPath, StringComparison.OrdinalIgnoreCase)
                ? ex.Message : $"{ex.Message} ({ConfigPath})";
            return null;
        }
    }

    internal static void Validate(ServerConfig config)
    {
        if (!Uri.TryCreate(config.Url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttps && !(uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback)) ||
            uri.UserInfo.Length > 0 || uri.Query.Length > 0 || uri.Fragment.Length > 0)
            throw new InvalidDataException("Sisesta serveri nimi või IP ja port. Võrguühendus kasutab HTTPS-i; HTTP on lubatud ainult selle arvuti sees.");
        if (config.Username.Length > 0)
        {
            if (config.Username.Contains(':') || config.Password.Length < 10)
                throw new InvalidDataException("Sisesta kasutajanimi (ilma koolonita) ja vähemalt 10 märgiga parool.");
        }
        else if (config.Key.Length < 32)
            throw new InvalidDataException("Sisesta kasutajanimi ja parool või senise serveri ühendusvõti.");
    }

    internal static HttpClient CreateHttpClient(ServerConfig config)
    {
        var handler = new HttpClientHandler();
        if (config.CertificateFingerprint.Length > 0)
        {
            var expected = config.CertificateFingerprint.Replace(" ", "").ToUpperInvariant();
            if (expected.Length != 64 || !expected.All(Uri.IsHexDigit))
                throw new InvalidDataException("Serveri sertifikaadi SHA-256 sõrmejälg peab sisaldama 64 kuueteistkümnendmärki.");
            handler.ServerCertificateCustomValidationCallback = (_, cert, _, _) => cert != null &&
                DateTime.UtcNow >= cert.NotBefore.ToUniversalTime() && DateTime.UtcNow <= cert.NotAfter.ToUniversalTime() &&
                string.Equals(Convert.ToHexString(SHA256.HashData(cert.RawData)), expected, StringComparison.Ordinal);
        }
        var http = new HttpClient(handler) { BaseAddress = new Uri(config.Url.TrimEnd('/') + "/"), Timeout = TimeSpan.FromSeconds(30) };
        if (config.Username.Length > 0)
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(config.Username + ":" + config.Password)));
        else http.DefaultRequestHeaders.Add("X-FS-Key", config.Key);
        return http;
    }

    public sealed record UserView(string Username, string Role, bool Enabled, long Revision) { public string RoleLabel => Role == "admin" ? "Administraator" : "Kasutaja"; }
    public sealed record UserUpdate(string Username, string Role, bool Enabled, string Password, long Revision);
    public static async Task<List<UserView>> LoadUsersAsync()
    {
        var config = ReadConfig(); if (config.Mode == "local") throw new InvalidOperationException("Seadista kõigepealt peaarvuti või tööarvuti serveriühendus.");
        Validate(config); using var http = CreateHttpClient(config); using var response = await http.GetAsync("api/v1/users");
        if (response.StatusCode == HttpStatusCode.Forbidden) throw new InvalidOperationException("Kasutajaid saab hallata ainult administraator.");
        response.EnsureSuccessStatusCode(); return await response.Content.ReadFromJsonAsync<List<UserView>>() ?? new();
    }
    public static async Task SaveUserAsync(UserUpdate user)
    {
        var config = ReadConfig(); Validate(config); using var http = CreateHttpClient(config); using var response = await http.PostAsJsonAsync("api/v1/users",user);
        if (!response.IsSuccessStatusCode) { var body = await response.Content.ReadAsStringAsync(); throw new InvalidOperationException("Kasutaja salvestamine ebaõnnestus ("+(int)response.StatusCode+"). "+body); }
    }

    public async Task<string?> LoadConfigurationAsync(string name, CancellationToken ct = default)
    {
        using var response = await _http.GetAsync("api/v1/config/" + Uri.EscapeDataString(name), ct);
        if (response.StatusCode == HttpStatusCode.NotFound) { _configRevisions[name] = 0; return null; }
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<ConfigEnvelope>(cancellationToken: ct)
            ?? throw new InvalidDataException("Serveri seadistuse vastus on tühi.");
        _configRevisions[name] = result.Revision;
        return result.Json;
    }

    public async Task SaveConfigurationAsync(string name, string json, CancellationToken ct = default)
    {
        await _configGate.WaitAsync(ct);
        try
        {
            if (!_configRevisions.TryGetValue(name, out var revision))
                throw new InvalidOperationException("Laadi serveri andmed enne salvestamist uuesti.");
            using var response = await _http.PutAsJsonAsync("api/v1/config/" + Uri.EscapeDataString(name), new ConfigEnvelope(revision, json), ct);
            if (response.StatusCode == HttpStatusCode.Conflict)
                throw new InvalidOperationException("Teine kasutaja muutis serveris andmeid. Laadi andmed uuesti; sinu muudatust ei kirjutatud teiste muudatuste peale.");
            response.EnsureSuccessStatusCode();
            var result = await response.Content.ReadFromJsonAsync<RevisionResponse>(cancellationToken: ct);
            _configRevisions[name] = result?.Revision ?? throw new InvalidDataException("Uus versioon puudub.");
        }
        finally { _configGate.Release(); }
    }

    public async Task<IReadOnlyList<ClientConfig>> LoadClientsAsync(CancellationToken ct)
    {
        var result = await _http.GetFromJsonAsync<ClientEnvelope>("api/v1/clients", ct)
            ?? throw new InvalidDataException("Server ei tagastanud kliente.");
        _clientsRevision = result.Revision;
        return result.Clients;
    }

    public async Task SaveClientsAsync(IReadOnlyList<ClientConfig> clients, CancellationToken ct)
    {
        if (_clientsRevision == null) throw new InvalidOperationException("Laadi klientide loend enne salvestamist.");
        using var response = await _http.PutAsJsonAsync("api/v1/clients",
            new ClientEnvelope(_clientsRevision.Value, clients.ToList()), ct);
        if (response.StatusCode == HttpStatusCode.Conflict)
            throw new InvalidOperationException("Kliendid muutusid serveris. Laadi loend uuesti ja korda muudatust.");
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<RevisionResponse>(cancellationToken: ct);
        _clientsRevision = result?.Revision ?? throw new InvalidDataException("Server ei tagastanud uut versiooni.");
    }

    public async Task<byte[]?> GetCuttingParametersAsync(CancellationToken ct)
    {
        using var response = await _http.GetAsync("api/v1/cutting-parameters", ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsByteArrayAsync(ct);
    }

    public sealed class ServerConfig
    {
        public bool ShowStartupChoice { get; set; } = false;
        public string Mode { get; set; } = "server"; // Existing server.json files remain enabled.
        public string Url { get; set; } = "";
        public string Key { get; set; } = "";
        public string Username { get; set; } = "";
        [JsonIgnore] public string Password { get; set; } = "";
        public string ProtectedPassword { get; set; } = "";
        public string PublicCertificate { get; set; } = "";
        public string CertificateFingerprint { get; set; } = "";
    }
    public sealed record ConfigEnvelope(long Revision, string Json);
    public sealed record ClientEnvelope(long Revision, List<ClientConfig> Clients);
    public sealed record RevisionResponse(long Revision);
}
