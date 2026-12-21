using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace FinestSteelCalculator.Infrastructure.Persistence;

/// <summary>Üks kasutusandmete sündmus (POST api/v1/usage). Väljad ja piirid vastavad serveri lepingule (tagasiside-API):
/// kind = page | action | timing | error | session; name ≤ 120, page ≤ 60, detail ≤ 200. Sisu ei tohi kunagi sisaldada failinimesid,
/// kliente ega sisestatud teksti – selle eest vastutab koguja (<see cref="Feedback.UsagePrivacy"/>).</summary>
public sealed class UsageEvent
{
    /// <summary>Sündmuse tunnus (GUID): server salvestab sama tunnusega sündmuse ühe korra, nii et korduv saatmine (kadunud vastus,
    /// sulgemisel katkestatud saatmine) ei loe seda kaks korda.</summary>
    public string Id { get; set; } = "";
    /// <summary>Anonüümsuse valik SALVESTAMISE hetkel (ei saadeta sündmuse sees – pakk saadetakse selle järgi). Hiljem muudetud valik ei
    /// muuda juba kogutud sündmusi. null = vanem järjekorrafail (loetakse anonüümseks).</summary>
    public bool? Anonymous { get; set; }
    /// <summary>UTC aeg kujul yyyy-MM-ddTHH:mm:ss.fffZ.</summary>
    public string At { get; set; } = "";
    /// <summary>Programmi käivituse GUID.</summary>
    public string Session { get; set; } = "";
    public string Kind { get; set; } = "";
    public string Name { get; set; } = "";
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Page { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? Value { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Detail { get; set; }

    public const string KindPage = "page", KindAction = "action", KindTiming = "timing", KindError = "error", KindSession = "session";

    public static string NewId() => Guid.NewGuid().ToString("N");

    public static string FormatTime(DateTimeOffset time)
        => time.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary>Serveri vastus kasutusandmete paketile: vastu võetud ja vahele jäetud (vigased) sündmused.</summary>
public sealed record UsagePostResult(int Accepted, int Rejected);

/// <summary>Ettepanek või soov (api/v1/suggestions).</summary>
public sealed class SharedSuggestion
{
    public string Id { get; set; } = "";
    public int Number { get; set; }
    public string Title { get; set; } = "";
    public string Text { get; set; } = "";
    public string Category { get; set; } = SuggestionCodes.CategoryOther;
    public string Status { get; set; } = SuggestionCodes.StatusNew;
    public string Author { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ModifiedAt { get; set; }
    public string? Page { get; set; }
    public string? AppVersion { get; set; }
    public int Votes { get; set; }
    public bool VotedByMe { get; set; }
    public string? AdminReply { get; set; }
    public string? RepliedBy { get; set; }
    public DateTimeOffset? RepliedAt { get; set; }

    public bool IsOpen => Status is SuggestionCodes.StatusNew or SuggestionCodes.StatusPlanned or SuggestionCodes.StatusInProgress;

    /// <summary>Autor saab muuta ja kustutada ainult staatuses „Uus” (server kontrollib sama).</summary>
    public bool CanAuthorEdit(string user)
        => Status == SuggestionCodes.StatusNew && string.Equals(Author, user, StringComparison.OrdinalIgnoreCase);
}

/// <summary>Uue ettepaneku keha. <see cref="Id"/> annab klient (võrguta salvestatud ettepanek saadetakse hiljem sama id-ga – idempotentne).</summary>
public sealed record SuggestionCreate(string Id, string Title, string Text, string Category, string? Page, string? AppVersion);

/// <summary>PUT keha: null = väli jääb muutmata.</summary>
public sealed record SuggestionUpdate(string? Title = null, string? Text = null, string? Category = null, string? Status = null, string? AdminReply = null);

public sealed record SuggestionVoteResult(int Votes, bool VotedByMe);

/// <summary>Kategooriate ja staatuste koodid ning nende sildid (eesti / inglise).</summary>
public static class SuggestionCodes
{
    public const string CategoryBug = "bug", CategoryFeature = "feature", CategoryUi = "ui", CategoryOther = "other";
    public const string StatusNew = "new", StatusPlanned = "planned", StatusInProgress = "in_progress", StatusDone = "done", StatusRejected = "rejected";

    public static readonly string[] Categories = { CategoryBug, CategoryFeature, CategoryUi, CategoryOther };
    public static readonly string[] Statuses = { StatusNew, StatusPlanned, StatusInProgress, StatusDone, StatusRejected };

    public const int TitleMin = 3, TitleMax = 120, TextMax = 4000;

    public static string CategoryLabel(string? code, bool english = false) => code switch
    {
        CategoryBug => english ? "Bug" : "Viga",
        CategoryFeature => english ? "New feature" : "Uus võimalus",
        CategoryUi => english ? "User interface" : "Kasutajaliides",
        _ => english ? "Other" : "Muu",
    };

    public static string StatusLabel(string? code, bool english = false) => code switch
    {
        StatusNew => english ? "New" : "Uus",
        StatusPlanned => english ? "Planned" : "Plaanis",
        StatusInProgress => english ? "In progress" : "Töös",
        StatusDone => english ? "Done" : "Tehtud",
        StatusRejected => english ? "Won't do" : "Ei tee",
        _ => code ?? "",
    };

    /// <summary>Pealkirja kontroll enne saatmist (3–120 märki); tagastab eestikeelse vea või null.</summary>
    public static string? ValidateTitle(string? title, bool english = false)
    {
        int length = (title ?? "").Trim().Length;
        if (length < TitleMin) return english ? "The title must be at least 3 characters." : "Pealkiri peab olema vähemalt 3 märki.";
        if (length > TitleMax) return english ? "The title may be at most 120 characters." : "Pealkiri võib olla kuni 120 märki.";
        return null;
    }
}

public sealed partial class SharedProjectsClient
{
    private const string UsagePath = "api/v1/usage";
    private const string SuggestionsBase = "api/v1/suggestions";
    /// <summary>Server võtab ühes päringus kuni 500 sündmust (keha ≤ 512 KB).</summary>
    public const int MaxUsageBatch = 500;
    /// <summary>Paki keha piir kliendis (serveri piir 512 KB, varu ümbrikule ja päistele).</summary>
    public const int MaxUsageBodyBytes = 448 * 1024;
    /// <summary>Paki ümbrik ilma sündmusteta (clientId ≤ 64, appVersion ≤ 32, anonymous, sulud) – ülemine hinnang baitides.</summary>
    public const int UsageEnvelopeBytes = 512;

    /// <summary>Ühe sündmuse suurus päringu kehas baitides (UTF-8, sama serialiseerija kui saatmisel – ka \uXXXX paojadad), koos komaga.</summary>
    public static int UsageEventWireBytes(UsageEvent e) => System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(Wire(e), Json).Length + 1;

    private static UsageEventWire Wire(UsageEvent e) => new(string.IsNullOrEmpty(e.Id) ? null : e.Id, e.At, e.Session, e.Kind, e.Name, e.Page, e.Value, e.Detail);

    /// <summary>Saadab ühe kasutusandmete paketi (≤ <see cref="MaxUsageBatch"/> sündmust). <paramref name="anonymous"/> = server salvestab
    /// kasutajaks „anonüümne” ja jätab arvuti tunnuse välja. Viga visatakse (<see cref="SharedProjectsException"/>; katkestus = OperationCanceledException).</summary>
    public async Task<UsagePostResult> PostUsageAsync(string clientId, string appVersion, bool anonymous, IReadOnlyList<UsageEvent> events,
        CancellationToken ct = default)
    {
        if (events.Count > MaxUsageBatch) throw new ArgumentException($"Ühes paketis võib olla kuni {MaxUsageBatch} sündmust.", nameof(events));
        if (events.Count == 0) return new UsagePostResult(0, 0);
        var body = new UsageRequest(Clip(clientId, 64), Clip(appVersion, 32), anonymous, events.Select(Wire).ToList());
        using var response = await SendAsync(HttpMethod.Post, UsagePath, JsonContent.Create(body, options: Json), ct, SmallCallTimeout);
        if (response.StatusCode == HttpStatusCode.NotFound)
            throw new SharedProjectsException("Server ei toeta kasutusandmeid. Uuenda peaarvuti programm.", response.StatusCode);
        if (response.StatusCode == HttpStatusCode.BadRequest)
            throw new SharedProjectsException("Server ei võtnud kasutusandmeid vastu (400): " + await ErrorTextAsync(response, ct), response.StatusCode);
        await EnsureOkAsync(response, ct);
        return await ReadJsonAsync<UsagePostResult>(response, ct) ?? new UsagePostResult(events.Count, 0);
    }

    /// <summary>Kõik ettepanekud (kõik kasutajad näevad kõiki). Tühjad filtrid jäetakse päringust välja.</summary>
    public async Task<List<SharedSuggestion>> ListSuggestionsAsync(string? status = null, bool mine = false, CancellationToken ct = default)
    {
        var query = new List<string>();
        if (!string.IsNullOrWhiteSpace(status)) query.Add("status=" + Uri.EscapeDataString(status));
        if (mine) query.Add("mine=true");
        string path = query.Count == 0 ? SuggestionsBase : SuggestionsBase + "?" + string.Join("&", query);
        using var response = await SendAsync(HttpMethod.Get, path, null, ct, SmallCallTimeout);
        if (response.StatusCode == HttpStatusCode.NotFound)
            throw new SharedProjectsException("Server ei toeta ettepanekuid. Uuenda peaarvuti programm.", response.StatusCode);
        await EnsureOkAsync(response, ct);
        return await ReadJsonAsync<List<SharedSuggestion>>(response, ct) ?? new();
    }

    /// <summary>Uus ettepanek. Sama id ja sama autor juba serveris → server tagastab olemasoleva (korduv saatmine on ohutu);
    /// sama id teise autoriga → 409.</summary>
    public async Task<SharedSuggestion> CreateSuggestionAsync(SuggestionCreate suggestion, CancellationToken ct = default)
    {
        if (SuggestionCodes.ValidateTitle(suggestion.Title) is { } titleError) throw new SharedProjectsException(titleError);
        var body = suggestion with
        {
            Title = suggestion.Title.Trim(),
            Text = Clip(suggestion.Text ?? "", SuggestionCodes.TextMax),
            Category = NormalizeCategory(suggestion.Category),
            Page = string.IsNullOrWhiteSpace(suggestion.Page) ? null : Clip(suggestion.Page, 60),
            AppVersion = string.IsNullOrWhiteSpace(suggestion.AppVersion) ? null : Clip(suggestion.AppVersion, 32),
        };
        using var response = await SendAsync(HttpMethod.Post, SuggestionsBase, JsonContent.Create(body, options: Json), ct, SmallCallTimeout);
        await EnsureSuggestionOkAsync(response, ct, "Ettepanekut ei saanud salvestada");
        return await ReadJsonAsync<SharedSuggestion>(response, ct) ?? throw new SharedProjectsException("Server tagastas tühja ettepaneku.");
    }

    /// <summary>Muudab ettepanekut (autor: pealkiri, tekst, kategooria staatuses „Uus”; administraator kõike). Vastus on uuendatud ettepanek.</summary>
    public async Task<SharedSuggestion> UpdateSuggestionAsync(string id, SuggestionUpdate update, CancellationToken ct = default)
    {
        if (update.Title != null && SuggestionCodes.ValidateTitle(update.Title) is { } titleError) throw new SharedProjectsException(titleError);
        var body = update with
        {
            Title = update.Title?.Trim(),
            Text = update.Text == null ? null : Clip(update.Text, SuggestionCodes.TextMax),
            Category = update.Category == null ? null : NormalizeCategory(update.Category),
        };
        using var response = await SendAsync(HttpMethod.Put, $"{SuggestionsBase}/{Escape(id)}",
            JsonContent.Create(body, options: JsonSkipNulls), ct, SmallCallTimeout);
        await EnsureSuggestionOkAsync(response, ct, "Ettepanekut ei saanud muuta");
        return await ReadJsonAsync<SharedSuggestion>(response, ct) ?? throw new SharedProjectsException("Server tagastas tühja ettepaneku.");
    }

    /// <summary>Hääl (true) või hääle tagasivõtmine (false); üks hääl kasutaja kohta.</summary>
    public async Task<SuggestionVoteResult> VoteSuggestionAsync(string id, bool vote, CancellationToken ct = default)
    {
        using var response = await SendAsync(HttpMethod.Post, $"{SuggestionsBase}/{Escape(id)}/vote",
            JsonContent.Create(new VoteRequest(vote), options: Json), ct, SmallCallTimeout);
        await EnsureSuggestionOkAsync(response, ct, "Häält ei saanud salvestada");
        return await ReadJsonAsync<SuggestionVoteResult>(response, ct) ?? throw new SharedProjectsException("Server ei tagastanud häälte arvu.");
    }

    /// <summary>Kustutab ettepaneku (autor staatuses „Uus”, administraator alati). Juba kustutatud (404) ei ole viga.</summary>
    public async Task DeleteSuggestionAsync(string id, CancellationToken ct = default)
    {
        using var response = await SendAsync(HttpMethod.Delete, $"{SuggestionsBase}/{Escape(id)}", null, ct, SmallCallTimeout);
        if (response.StatusCode == HttpStatusCode.NotFound) return;
        await EnsureSuggestionOkAsync(response, ct, "Ettepanekut ei saanud kustutada");
    }

    /// <summary>Ettepanekute vead kasutaja keeles: 403 (pole autor või staatus pole „Uus”), 404, 409 (id teisel autoril), 400 serveri tekstiga.</summary>
    private static async Task EnsureSuggestionOkAsync(HttpResponseMessage response, CancellationToken ct, string what)
    {
        if (response.IsSuccessStatusCode) return;
        switch (response.StatusCode)
        {
            case HttpStatusCode.BadRequest:
                string detail = await ErrorTextAsync(response, ct);
                throw new SharedProjectsException($"{what} (400)" + (detail.Length > 0 ? ": " + detail : "."), response.StatusCode);
            case HttpStatusCode.Forbidden:
                throw new SharedProjectsException(
                    "Ettepanekut saab muuta ja kustutada ainult selle autor, kuni staatus on „Uus”, või administraator (403).", response.StatusCode);
            case HttpStatusCode.NotFound:
                throw new SharedProjectsException("Seda ettepanekut serveris enam pole (kustutatud?). Värskenda loendit.", response.StatusCode);
            case HttpStatusCode.Conflict:
                throw new SharedProjectsException("Sama tunnusega ettepanek on serveris teise kasutaja nimel (409).", response.StatusCode);
            case HttpStatusCode.TooManyRequests:
                string limit = await ErrorTextAsync(response, ct);
                throw new SharedProjectsException((limit.Length > 0 ? limit : "Liiga palju päringuid. Proovi hiljem uuesti.") + " (429)", response.StatusCode);
        }
        await EnsureOkAsync(response, ct);
    }

    private static string NormalizeCategory(string? category)
        => SuggestionCodes.Categories.Contains(category ?? "", StringComparer.Ordinal) ? category! : SuggestionCodes.CategoryOther;

    private static string Clip(string? text, int max)
    {
        text = (text ?? "").Trim();
        return text.Length > max ? text[..max] : text;
    }

    private static readonly System.Text.Json.JsonSerializerOptions JsonSkipNulls =
        new(System.Text.Json.JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    private sealed record UsageRequest(string ClientId, string AppVersion, bool Anonymous, IReadOnlyList<UsageEventWire> Events);
    /// <summary>Sündmus päringus (lepingu väljad; anonüümsus on paki tasemel).</summary>
    private sealed record UsageEventWire(
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Id, string At, string Session, string Kind, string Name,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Page,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? Value,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Detail);
    private sealed record VoteRequest(bool Vote);
}
