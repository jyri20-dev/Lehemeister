using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace FinestSteelCalculator.Infrastructure.Persistence;

/// <summary>Serveri töö lukk: kes, mis arvutis ja milleni (UTC).</summary>
public sealed class SharedProjectLock
{
    public string User { get; set; } = "";
    public string Machine { get; set; } = "";
    public DateTimeOffset Until { get; set; }
}

/// <summary>Ühise töö kirje serveri loendis (api/v1/projects).</summary>
public sealed class SharedProjectInfo
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Client { get; set; } = "";
    public string Summary { get; set; } = "";
    public string Author { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public string ModifiedBy { get; set; } = "";
    public DateTimeOffset ModifiedAt { get; set; }
    public long Revision { get; set; }
    public long SizeBytes { get; set; }
    public SharedProjectLock? Lock { get; set; }

    /// <summary>Kehtiv lukk, mis ei ole selle kasutaja oma (kasutajanimi tõstutundetult).</summary>
    public bool IsLockedByOther(string user, DateTimeOffset now)
        => Lock is { } l && l.Until > now && !string.Equals(l.User, user, StringComparison.OrdinalIgnoreCase);
}

public enum SharedProjectSaveStatus { Saved, Conflict, Locked }

/// <summary>Salvestuse tulemus. Conflict (409) ja Locked (423) korral on <see cref="Current"/> serveri praegune kirje (võib puududa).</summary>
public sealed record SharedProjectSaveResult(SharedProjectSaveStatus Status, string Id, long Revision, SharedProjectInfo? Current);

public sealed record SharedProjectDownload(byte[] Content, long Revision);

/// <summary>Luku tulemus: Acquired = lukk on selle kasutaja oma (uus või pikendatud); muidu hoiab seda <see cref="Current"/>.Lock.</summary>
public sealed record SharedProjectLockResult(bool Acquired, SharedProjectInfo? Current);

/// <summary>Ühiste tööde päringu viga; teade on kasutajale (eesti keeles).</summary>
public sealed class SharedProjectsException : Exception
{
    public HttpStatusCode? StatusCode { get; }
    /// <summary>Jüri 10.11: serveril pole seda API-t (404 ilma veatekstita – vanem serveri versioon); võrguta järjekord jääb siis alles.</summary>
    public bool MissingApi { get; init; }
    public SharedProjectsException(string message, HttpStatusCode? statusCode = null, Exception? inner = null) : base(message, inner) => StatusCode = statusCode;
}

/// <summary>
/// Ühised tööd serveris (api/v1/projects): loend, allalaadimine, salvestus versiooni kontrolliga, lukk.
/// Autor tuleb Basic-kasutajast; ainult võtmega ühenduses loeb server päist X-FS-User – see saadetakse alati.
/// </summary>
public sealed partial class SharedProjectsClient : IDisposable
{
    public const long MaxContentBytes = 64L * 1024 * 1024;
    private const string Base = "api/v1/projects";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private const HttpStatusCode LockedStatus = (HttpStatusCode)423;
    /// <summary>Üldine piir (FromUserConfig): töö üles- ja allalaadimine võib olla ~85 MB base64-JSON-i.</summary>
    public static readonly TimeSpan TransferTimeout = TimeSpan.FromMinutes(10);
    /// <summary>Väikesed päringud (loend, lukk, number): kättesaamatu server ei hoia kasutajat minuteid ootel.</summary>
    internal static readonly TimeSpan SmallCallTimeout = TimeSpan.FromSeconds(30);
    /// <summary>Pakkumise lugemine ja salvestus (read kuni 16 MB).</summary>
    internal static readonly TimeSpan QuoteCallTimeout = TimeSpan.FromMinutes(2);

    private readonly HttpClient _http;
    private readonly bool _ownsHttp;

    /// <summary>Selle arvuti kasutaja serveri jaoks (server.json Username, muidu Windowsi kasutajanimi).</summary>
    public string User { get; }
    public string Machine { get; }

    public SharedProjectsClient(HttpClient http, string user, string? machine = null, bool ownsHttp = true)
    {
        _http = http;
        _ownsHttp = ownsHttp;
        User = string.IsNullOrWhiteSpace(user) ? Environment.UserName : user.Trim();
        Machine = string.IsNullOrWhiteSpace(machine) ? Environment.MachineName : machine;
    }

    /// <summary>Klient kasutaja server.json järgi; null = kohalik režiim või vigane seadistus (<paramref name="error"/> ütleb põhjuse).</summary>
    public static SharedProjectsClient? FromUserConfig(out string error)
    {
        error = "";
        try
        {
            var config = SharedServerClient.ReadConfig();
            if (config.Mode == "local") { error = "Serveriühendus pole seadistatud (Seaded → Server ja failid)."; return null; }
            SharedServerClient.Validate(config);
            var http = SharedServerClient.CreateHttpClient(config);
            http.Timeout = TransferTimeout;   // SharedServerClient-i 30 s jääb tema enda päringutele; siin väikestel päringutel oma piir
            return new SharedProjectsClient(http, config.Username);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or FormatException
                                       or ArgumentException or System.Security.Cryptography.CryptographicException or PlatformNotSupportedException)
        {
            error = "Serveri seadistus on vigane: " + ex.Message;
            return null;
        }
    }

    public void Dispose() { if (_ownsHttp) _http.Dispose(); }

    public async Task<List<SharedProjectInfo>> ListAsync(CancellationToken ct = default)
    {
        using var response = await SendAsync(HttpMethod.Get, Base, null, ct, SmallCallTimeout);
        if (response.StatusCode == HttpStatusCode.NotFound)
            throw new SharedProjectsException("Server ei toeta ühiseid töid. Uuenda peaarvuti programm.", response.StatusCode);
        await EnsureOkAsync(response, ct);
        return await ReadJsonAsync<List<SharedProjectInfo>>(response, ct) ?? new();
    }

    public async Task<SharedProjectDownload> DownloadAsync(string id, CancellationToken ct = default)
    {
        using var response = await SendAsync(HttpMethod.Get, $"{Base}/{Escape(id)}/file", null, ct);
        if (response.StatusCode == HttpStatusCode.NotFound)
            throw new SharedProjectsException("Seda tööd serveris enam pole (kustutatud?). Värskenda loendit.", response.StatusCode);
        await EnsureOkAsync(response, ct);
        long revision = 0;
        if (response.Headers.TryGetValues("X-Revision", out var values))
            long.TryParse(values.FirstOrDefault(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out revision);
        var bytes = await ReadBytesAsync(response, ct);
        return new SharedProjectDownload(bytes, revision);
    }

    /// <summary>Loob (<paramref name="expectedRevision"/> = 0) või uuendab töö. 409/423 tagastatakse tulemusena, muu viga visatakse.</summary>
    public async Task<SharedProjectSaveResult> SaveAsync(string id, string name, string client, string summary, long expectedRevision,
        byte[] content, CancellationToken ct = default)
    {
        name = (name ?? "").Trim();
        if (name.Length is < 1 or > 200) throw new SharedProjectsException("Töö nimi peab olema 1–200 märki.");
        if (content.LongLength > MaxContentBytes) throw new SharedProjectsException("Töö on serveri jaoks liiga suur (üle 64 MB).");
        var body = new SaveRequest(name, client ?? "", summary ?? "", expectedRevision, Convert.ToBase64String(content));
        HttpResponseMessage sent;
        try { sent = await SendAsync(HttpMethod.Put, $"{Base}/{Escape(id)}", JsonContent.Create(body, options: Json), ct); }
        catch (SharedProjectsException ex) when (ex.InnerException is OperationCanceledException)
        {
            throw new SharedProjectsException("Server ei vastanud õigel ajal. Salvestus võis siiski serverisse jõuda – ava enne uuesti salvestamist " +
                "Fail → Ühised tööd serveris ja kontrolli töö versiooni ja aega.", null, ex);
        }
        using var response = sent;
        if (response.StatusCode == HttpStatusCode.Conflict)
        {
            var current = await TryReadInfoAsync(response, ct);
            if (await IsOwnEarlierSaveAsync(id, expectedRevision, content, current, ct))
                return new SharedProjectSaveResult(SharedProjectSaveStatus.Saved, id, current!.Revision, null);
            return new SharedProjectSaveResult(SharedProjectSaveStatus.Conflict, id, expectedRevision, current);
        }
        if (response.StatusCode == LockedStatus)
            return new SharedProjectSaveResult(SharedProjectSaveStatus.Locked, id, expectedRevision, await TryReadInfoAsync(response, ct));
        if (response.StatusCode == HttpStatusCode.NotFound && expectedRevision > 0)   // server: uuendus olematule id-le = 404 (admin kustutas)
            throw new SharedProjectsException("Seda tööd serveris enam pole (administraator kustutas selle). Töö on sinu arvutis alles – salvesta see uue ühise tööna.", response.StatusCode);
        await EnsureOkAsync(response, ct);
        var saved = await ReadJsonAsync<SaveResponse>(response, ct)
            ?? throw new SharedProjectsException("Server ei tagastanud töö uut versiooni.");
        return new SharedProjectSaveResult(SharedProjectSaveStatus.Saved, string.IsNullOrEmpty(saved.Id) ? id : saved.Id, saved.Revision, null);
    }

    /// <summary>409, aga server on täpselt ühe versiooni võrra ees, viimane salvestaja oleme meie ja fail on baitideni sama: see on meie enda
    /// varasem salvestus, mille vastus kadus (aegumine, katkenud ühendus) – mitte teise kasutaja muudatus.</summary>
    private async Task<bool> IsOwnEarlierSaveAsync(string id, long expectedRevision, byte[] content, SharedProjectInfo? current, CancellationToken ct)
    {
        if (current == null || current.Revision != expectedRevision + 1 || current.SizeBytes != content.LongLength
            || !string.Equals(current.ModifiedBy, User, StringComparison.OrdinalIgnoreCase)) return false;
        try
        {
            var server = await DownloadAsync(id, ct);
            return server.Revision == current.Revision && server.Content.AsSpan().SequenceEqual(content);
        }
        catch (SharedProjectsException) { return false; }
    }

    /// <summary>Võtab või pikendab luku (server hoiab 120 s). 423 = teine kasutaja hoiab lukku.</summary>
    public async Task<SharedProjectLockResult> LockAsync(string id, CancellationToken ct = default)
    {
        using var response = await SendAsync(HttpMethod.Post, $"{Base}/{Escape(id)}/lock", JsonContent.Create(new LockRequest(Machine), options: Json), ct, SmallCallTimeout);
        if (response.StatusCode == LockedStatus) return new SharedProjectLockResult(false, await TryReadInfoAsync(response, ct));
        if (response.StatusCode == HttpStatusCode.NotFound)
            throw new SharedProjectsException("Seda tööd serveris enam pole (kustutatud?).", response.StatusCode);
        await EnsureOkAsync(response, ct);
        return new SharedProjectLockResult(true, await TryReadInfoAsync(response, ct));
    }

    public async Task UnlockAsync(string id, CancellationToken ct = default)
    {
        using var response = await SendAsync(HttpMethod.Post, $"{Base}/{Escape(id)}/unlock", null, ct, SmallCallTimeout);
        if (response.StatusCode == HttpStatusCode.NotFound) return;   // töö kustutatud: lukku pole ka
        await EnsureOkAsync(response, ct);
    }

    // ── abi ──

    private static string Escape(string id) => Uri.EscapeDataString(id ?? "");

    /// <summary>Päring; <paramref name="timeout"/> = selle päringu piir (vastus loetakse SendAsync-is puhvrisse), null = HttpClient-i üldpiir.</summary>
    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, HttpContent? content, CancellationToken ct, TimeSpan? timeout = null)
    {
        using var request = new HttpRequestMessage(method, path) { Content = content };
        request.Headers.TryAddWithoutValidation("X-FS-User", Uri.EscapeDataString(User));   // HTTP päis on ASCII: „Jüri” → „J%C3%BCri”, server dekodeerib
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        using var limit = timeout is TimeSpan t ? CancellationTokenSource.CreateLinkedTokenSource(ct) : null;
        if (limit != null) limit.CancelAfter(timeout!.Value);
        try
        {
            return await _http.SendAsync(request, limit?.Token ?? ct);
        }
        catch (HttpRequestException ex)
        {
            throw new SharedProjectsException($"Serveriga ei saa ühendust ({_http.BaseAddress?.GetLeftPart(UriPartial.Authority)}). Kontrolli, et peaarvuti töötab ja võrk on olemas.\n{ex.Message}", null, ex);
        }
        catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw new SharedProjectsException("Server ei vastanud õigel ajal. Proovi uuesti.", null, ex);
        }
    }

    private static async Task EnsureOkAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode) return;
        string detail = await ErrorTextAsync(response, ct);
        string message = response.StatusCode switch
        {
            HttpStatusCode.Unauthorized => "Server ei tunnistanud kasutajat, parooli või ühendusvõtit (401). Kontrolli Seaded → Server ja failid.",
            HttpStatusCode.Forbidden => "Sul pole selleks serveris õigust (403).",
            HttpStatusCode.Conflict => "Keegi salvestas selle töö vahepeal (409). Ava töö uuesti.",
            LockedStatus => "Töö on teise kasutaja lukus (423).",
            HttpStatusCode.BadRequest => "Server ei võtnud tööd vastu (400)" + (detail.Length > 0 ? ": " + detail : "."),
            HttpStatusCode.RequestEntityTooLarge => "Töö on serveri jaoks liiga suur (413).",
            _ => $"Serveri viga ({(int)response.StatusCode})" + (detail.Length > 0 ? ": " + detail : "."),
        };
        throw new SharedProjectsException(message, response.StatusCode);
    }

    /// <summary>Vea keha: JSON-i „error” väli või lühike tekst.</summary>
    private static async Task<string> ErrorTextAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            string text = (await response.Content.ReadAsStringAsync(ct)).Trim();
            if (text.StartsWith('{'))
            {
                using var doc = JsonDocument.Parse(text);
                foreach (var prop in doc.RootElement.EnumerateObject())
                    if (prop.NameEquals("error") || prop.NameEquals("message") || prop.NameEquals("title"))
                        if (prop.Value.ValueKind == JsonValueKind.String) return prop.Value.GetString() ?? "";
            }
            return text.Length > 300 ? text[..300] + "…" : text;
        }
        catch (Exception ex) when (ex is JsonException or HttpRequestException or IOException) { return ""; }
    }

    private static async Task<SharedProjectInfo?> TryReadInfoAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try { return await response.Content.ReadFromJsonAsync<SharedProjectInfo>(Json, ct); }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or HttpRequestException or IOException) { return null; }
    }

    private static async Task<T?> ReadJsonAsync<T>(HttpResponseMessage response, CancellationToken ct)
    {
        try { return await response.Content.ReadFromJsonAsync<T>(Json, ct); }
        // NotSupportedException: vastus ei ole JSON (nt proksi HTML-leht staatusega 200).
        catch (Exception ex) when (ex is JsonException or NotSupportedException) { throw new SharedProjectsException("Serveri vastus ei ole loetav (vale serveri versioon või aadress?).", null, ex); }
        catch (Exception ex) when (ex is IOException or HttpRequestException) { throw new SharedProjectsException("Ühendus katkes vastuse lugemisel. Proovi uuesti.", null, ex); }
    }

    private static async Task<byte[]> ReadBytesAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try { return await response.Content.ReadAsByteArrayAsync(ct); }
        catch (Exception ex) when (ex is IOException or HttpRequestException) { throw new SharedProjectsException("Ühendus katkes töö allalaadimisel. Proovi uuesti.", null, ex); }
    }

    private sealed record SaveRequest(string Name, string Client, string Summary, long Revision, string ContentBase64);
    private sealed record SaveResponse(string Id, long Revision);
    private sealed record LockRequest(string Machine);
}
