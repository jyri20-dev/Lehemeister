using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace FinestSteelCalculator.Infrastructure.Integrations;

// Monitor ERP API otseühendus (https://api.monitor.se): sisselogimine, kliendi ja artikli otsing, artikli ja pakkumise loomine.
// Fail ei sõltu WPF-ist, ClosedXML-ist ega DPAPI-st (seaded salvestab MonitorErpSettingsStore), et seda saaks testida eraldi.

/// <summary>Mida teha nesti detailiga, mille artikli koodi Monitoris ei ole.</summary>
public enum MonitorUnknownPartMode
{
    /// <summary>Luuakse uus artikkel (Inventory/Parts/Create) ja pakkumise rida viitab sellele.</summary>
    CreatePart = 0,
    /// <summary>Lisatakse lisarea (OrderRowType 2) koodi ja kirjeldusega, artiklit ei looda.</summary>
    AdditionalRow = 1,
    /// <summary>Saatmine peatub: kõik artiklid peavad Monitoris olemas olema.</summary>
    Abort = 2,
}

/// <summary>Monitori artikli tüübid (Inventory.Part.Type).</summary>
public static class MonitorPartTypes
{
    public const int Purchased = 0, Manufactured = 1, Fictitious = 2, Service = 5, Subcontract = 6;
}

/// <summary>Monitori pakkumise rea tüübid (AddQuoteRow.OrderRowType).</summary>
public static class MonitorOrderRowTypes
{
    public const int Part = 1, Additional = 2, Sum = 3, FreeText = 4;
}

/// <summary>Ühenduse seaded – arvuti ja Windowsi kasutaja kohta failis monitor.json (parool DPAPI-ga, vt MonitorErpSettingsStore).</summary>
public sealed class MonitorErpSettings
{
    public const int DefaultPort = 8001;

    public string Host { get; set; } = "";
    public int Port { get; set; } = DefaultPort;
    /// <summary>ISO 639-1 kahetäheline keel URL-is (Monitori vastuste ja veateadete keel); eesti keelt Monitor tõenäoliselt ei paku.</summary>
    public string Language { get; set; } = "en";
    /// <summary>"&lt;andmebaasi number&gt;.&lt;ettevõtte id&gt;", nt "004.1".</summary>
    public string CompanyNumber { get; set; } = "";
    public string Username { get; set; } = "";
    /// <summary>Ainult mälus; faili läheb <see cref="ProtectedPassword"/>.</summary>
    [JsonIgnore] public string Password { get; set; } = "";
    public string ProtectedPassword { get; set; } = "";
    /// <summary>Usaldatud serveri sertifikaadi SHA-256 sõrmejälg (64 kuueteistkümnendmärki); tühi = ainult Windowsi usaldatud sertifikaat.</summary>
    public string CertificateFingerprint { get; set; } = "";
    /// <summary>true = sisselogimine sulgeb sama kasutaja teised Monitori seansid.</summary>
    public bool ForceRelogin { get; set; }
    /// <summary>Pakkumise tüüp (QuoteTypeId); null = Monitor kasutab viimati kasutatud tüüpi.</summary>
    public long? DefaultQuoteTypeId { get; set; }
    /// <summary>Uue artikli põhiühik (StandardUnitId, Common/Units); lisareal rea ühik.</summary>
    public long? StandardUnitId { get; set; }
    public int NewPartType { get; set; } = MonitorPartTypes.Manufactured;
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public MonitorUnknownPartMode UnknownPartMode { get; set; } = MonitorUnknownPartMode.AdditionalRow;

    /// <summary>Saatmiseks vajalikud väljad on täidetud (kehtivust kontrollib <see cref="MonitorErpUrls.Validate"/>).</summary>
    [JsonIgnore]
    public bool IsConfigured => Host.Trim().Length > 0 && CompanyNumber.Trim().Length > 0 && Username.Trim().Length > 0 && Password.Length > 0;

    public MonitorErpSettings Clone() => (MonitorErpSettings)MemberwiseClone();
}

/// <summary>Monitori veateade kasutajale (eesti keeles, ilma paroolita).</summary>
public sealed class MonitorErpException : Exception
{
    public HttpStatusCode? StatusCode { get; }
    public MonitorErpException(string message, HttpStatusCode? status = null, Exception? inner = null) : base(message, inner) => StatusCode = status;
}

/// <summary>URL-id ja päringu osad (puhtad funktsioonid).</summary>
public static class MonitorErpUrls
{
    // 2.7.36: andmebaasi koopiatel (test, arendus) on number kujul 001_1.1 – alakriips ja koopia number enne punkti.
    private static readonly Regex CompanyPattern = new(@"^\d+(_\d+)?\.\d+$", RegexOptions.CultureInvariant);

    /// <summary>Kas ettevõtte number on andmebaasi koopia (test- või arenduskeskkond, nt 001_1.1), mitte põhiandmebaas (001.1).</summary>
    public static bool IsCopyDatabase(string? companyNumber) => (companyNumber ?? "").Contains('_');
    private static readonly Regex LanguagePattern = new(@"^[A-Za-z]{2}$", RegexOptions.CultureInvariant);

    /// <summary>Serveri nimi ilma skeemi, pordi ja kaldkriipsuta ("https://erp:8001/" → "erp").</summary>
    public static string NormalizeHost(string? host)
    {
        string h = (host ?? "").Trim();
        int scheme = h.IndexOf("://", StringComparison.Ordinal);
        if (scheme >= 0) h = h[(scheme + 3)..];
        h = h.TrimEnd('/');
        // "erp:8001" → "erp"; IPv6 ("[::1]" või "::1") jääb alles.
        if (Uri.CheckHostName(h) != UriHostNameType.IPv6 && h.Count(c => c == ':') == 1)
            h = h[..h.IndexOf(':')];
        return h.Trim('[', ']');
    }

    /// <summary>Kontrollib seaded enne ühendust; viga = <see cref="ArgumentException"/> selge tekstiga.</summary>
    public static void Validate(MonitorErpSettings s, bool requireCredentials = true)
    {
        ArgumentNullException.ThrowIfNull(s);
        string host = NormalizeHost(s.Host);
        if (host.Length == 0 || host.Contains('/') || host.Any(char.IsWhiteSpace) || Uri.CheckHostName(host) == UriHostNameType.Unknown)
            throw new ArgumentException("Sisesta Monitori serveri nimi või IP-aadress (ilma https:// ja pordita).");
        if (s.Port is < 1 or > 65535)
            throw new ArgumentException("Port peab olema 1…65535 (Monitori API vaikimisi 8001).");
        if (!LanguagePattern.IsMatch(s.Language ?? ""))
            throw new ArgumentException("Keel peab olema kahetäheline ISO 639-1 kood, nt en või sv.");
        if (!CompanyPattern.IsMatch((s.CompanyNumber ?? "").Trim()))
            throw new ArgumentException("Ettevõtte number on kujul <andmebaasi number>.<ettevõtte id>, nt 004.1 (testkeskkond: 004_1.1).");
        if (requireCredentials && (string.IsNullOrWhiteSpace(s.Username) || string.IsNullOrEmpty(s.Password)))
            throw new ArgumentException("Sisesta Monitori kasutajanimi ja parool.");
        string fp = MonitorCertificatePinning.Normalize(s.CertificateFingerprint);
        if (fp.Length > 0 && !MonitorCertificatePinning.IsValid(fp))
            throw new ArgumentException("Sertifikaadi SHA-256 sõrmejälg peab olema 64 kuueteistkümnendmärki (vajuta „Usalda sertifikaati”).");
    }

    /// <summary>https://{host}:{port}/{keel}/{ettevõte}/</summary>
    public static Uri CompanyRoot(MonitorErpSettings s)
    {
        var builder = new UriBuilder(Uri.UriSchemeHttps, NormalizeHost(s.Host), s.Port,
            $"/{s.Language.Trim().ToLowerInvariant()}/{s.CompanyNumber.Trim()}/");
        return builder.Uri;
    }

    public static Uri Login(MonitorErpSettings s) => new(CompanyRoot(s), "login");

    /// <summary>…/api/v1/{relative} – relative võib sisaldada juba kodeeritud päringuosa (<see cref="Query"/>).</summary>
    public static Uri Api(MonitorErpSettings s, string relative) => new(CompanyRoot(s), "api/v1/" + relative.TrimStart('/'));

    /// <summary>OData stringiliteraal: ülakomad ümber, sees olev ülakoma kahekordseks ("O'Neil" → 'O''Neil').</summary>
    public static string ODataString(string value) => "'" + (value ?? "").Replace("'", "''") + "'";

    /// <summary>Päringuosa ("$filter=…&amp;$top=…"); väärtused URL-kodeeritakse, null jäetakse välja.</summary>
    public static string Query(params (string Key, string? Value)[] options)
        => string.Join("&", options.Where(o => o.Value != null).Select(o => o.Key + "=" + Uri.EscapeDataString(o.Value!)));

    /// <summary>Andmebaasi number ja ettevõtte id eraldi ("004.1" → ("004", 1)).</summary>
    public static (string Database, long CompanyId) SplitCompany(string companyNumber)
    {
        var parts = (companyNumber ?? "").Trim().Split('.');
        return parts.Length == 2 && long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out long id)
            ? (parts[0], id) : ((companyNumber ?? "").Trim(), 0);
    }
}

/// <summary>Sertifikaadi kinnitamine SHA-256 sõrmejälje järgi (Monitori server kasutab isetehtud sertifikaati).</summary>
public static class MonitorCertificatePinning
{
    public enum Result { Ok, NoCertificate, Mismatch, NotYetValid, Expired }

    /// <summary>Eemaldab tühikud, koolonid ja sidekriipsud ning teeb suurtähtedeks.</summary>
    public static string Normalize(string? fingerprint)
        => new string((fingerprint ?? "").Where(c => !char.IsWhiteSpace(c) && c != ':' && c != '-').ToArray()).ToUpperInvariant();

    public static bool IsValid(string normalized) => normalized.Length == 64 && normalized.All(Uri.IsHexDigit);

    public static string Fingerprint(byte[] rawData) => Convert.ToHexString(SHA256.HashData(rawData));

    /// <summary>"AB:CD:…" – kuvamiseks.</summary>
    public static string Format(string fingerprint)
    {
        string n = Normalize(fingerprint);
        return string.Join(":", Enumerable.Range(0, n.Length / 2).Select(i => n.Substring(i * 2, 2)));
    }

    /// <summary>Kinnitatud sertifikaat: sõrmejälg võrdub oodatuga ja kehtivusaeg kestab.</summary>
    public static Result Check(byte[]? rawData, DateTime notBeforeUtc, DateTime notAfterUtc, string expected, DateTime nowUtc)
    {
        if (rawData == null || rawData.Length == 0) return Result.NoCertificate;
        if (!string.Equals(Fingerprint(rawData), Normalize(expected), StringComparison.Ordinal)) return Result.Mismatch;
        if (nowUtc < notBeforeUtc) return Result.NotYetValid;
        if (nowUtc > notAfterUtc) return Result.Expired;
        return Result.Ok;
    }

    public static Result Check(X509Certificate2? cert, string expected, DateTime nowUtc)
        => cert == null ? Result.NoCertificate
            : Check(cert.RawData, cert.NotBefore.ToUniversalTime(), cert.NotAfter.ToUniversalTime(), expected, nowUtc);

    public static string Describe(Result result) => result switch
    {
        Result.NoCertificate => "Monitori server ei saatnud sertifikaati.",
        Result.Mismatch => "Monitori serveri sertifikaat ei vasta usaldatud sõrmejäljele. Kui server sai uue sertifikaadi, vajuta Seadetes uuesti „Usalda sertifikaati” – muidu võib keegi ühendust pealt kuulata.",
        Result.NotYetValid => "Monitori serveri sertifikaat ei kehti veel (kontrolli arvuti kella).",
        Result.Expired => "Monitori serveri usaldatud sertifikaat on aegunud. Uuenda sertifikaat serveris ja vajuta Seadetes uuesti „Usalda sertifikaati”.",
        _ => "",
    };
}

/// <summary>Serveri sertifikaadi andmed enne usaldamist.</summary>
public sealed record MonitorCertificateInfo(string Fingerprint, string Subject, string Issuer, DateTime NotBefore, DateTime NotAfter,
    bool TrustedBySystem, string SystemErrors);

public sealed record MonitorCustomer(long Id, string Code, string Name)
{
    public string Label => string.IsNullOrWhiteSpace(Code) ? Name : $"{Code} – {Name}";
}

public sealed record MonitorPart(long Id, string PartNumber, string Description);

public sealed record MonitorUnit(long Id, string Code, string Description);

/// <summary>Ühenduse testi tulemus: ettevõtte nimi GetMonitorConfiguration vastusest (kui leiti).</summary>
public sealed record MonitorTestResult(string? CompanyName, int DatabaseCount);

/// <summary>Loodud pakkumine: id ja Monitori number (null, kui numbrit ei õnnestunud lugeda – pakkumine on siiski loodud).</summary>
public sealed record MonitorQuoteResult(long QuoteId, string? QuoteNumber, IReadOnlyList<string> CreatedPartNumbers);

/// <summary>Mida pakkumise reaga Monitoris tehakse.</summary>
public enum MonitorRowAction { Unresolved, ExistingPart, CreatePart, AdditionalRow, Blocked }

/// <summary>Pakkumise eelvaate rida: väärtused Monitori xlsx-i kaardistusest ja otsingu tulemus.</summary>
public sealed class MonitorQuoteLine
{
    public string PartNumber { get; init; } = "";
    public string Description { get; init; } = "";
    public decimal Quantity { get; init; }
    /// <summary>Tüki hind pakkumise valuutas; null = Monitor arvutab ise.</summary>
    public decimal? Price { get; init; }
    public decimal? WeightPerUnit { get; init; }
    /// <summary>Partii silt (mitme partiiga töös), muidu tühi.</summary>
    public string Source { get; init; } = "";
    public long? PartId { get; set; }
    public MonitorRowAction Action { get; set; } = MonitorRowAction.Unresolved;
    public string Problem { get; set; } = "";
}

/// <summary>Sales/Quotes/AddRow (AddQuoteRow) – Create.Rows sees ilma QuoteId-ta.</summary>
public sealed class MonitorAddRow
{
    public long? QuoteId { get; set; }
    public long? PartId { get; set; }
    public string? AdditionalPartCode { get; set; }
    public string? PartDescription { get; set; }
    public decimal OrderedQuantity { get; set; }
    public decimal? Price { get; set; }
    public int OrderRowType { get; set; }
    public decimal? WeightPerUnit { get; set; }
    public long? UnitId { get; set; }
}

/// <summary>Ridade koostamine ja otsuste reeglid (puhtad funktsioonid).</summary>
public static class MonitorQuotePlanner
{
    public const int PartNumberMax = 20, AdditionalCodeMax = 20, RowDescriptionMax = 80, PartDescriptionMax = 400;

    /// <summary>Üks rida xlsx-i väärtustest: A nimi → artikli kood, E materjal → kirjeldus, G kogus (vähemalt 1), F tüki kaal
    /// (2 kohta nagu xlsx-is); hind = kalkulatsiooni tüki hind (0 → null, Monitor arvutab).</summary>
    public static MonitorQuoteLine Line(string partNumber, string description, int quantity, double weightKg, double unitPrice, string source = "")
        => new()
        {
            PartNumber = (partNumber ?? "").Trim(),
            Description = (description ?? "").Trim(),
            Quantity = Math.Max(1, quantity),
            WeightPerUnit = weightKg > 0 && double.IsFinite(weightKg) ? Math.Round((decimal)weightKg, 2, MidpointRounding.AwayFromZero) : null,
            Price = unitPrice > 0 && double.IsFinite(unitPrice) ? Math.Round((decimal)unitPrice, 2, MidpointRounding.AwayFromZero) : null,
            Source = source?.Trim() ?? "",
        };

    /// <summary>Otsustab iga rea tegevuse: Monitoris leitud kood → olemasolev artikkel, muidu seadete järgi uus artikkel, lisarea või peatus.</summary>
    public static void Resolve(IReadOnlyList<MonitorQuoteLine> lines, IReadOnlyDictionary<string, long> found, MonitorErpSettings settings)
    {
        foreach (var line in lines)
        {
            line.Problem = "";
            line.PartId = null;
            if (line.PartNumber.Length == 0) { Block(line, "Artikli kood (detaili nimi) puudub."); continue; }
            if (found.TryGetValue(line.PartNumber, out long id))
            {
                line.PartId = id;
                line.Action = MonitorRowAction.ExistingPart;
                continue;
            }
            switch (settings.UnknownPartMode)
            {
                case MonitorUnknownPartMode.CreatePart:
                    if (line.PartNumber.Length > PartNumberMax) Block(line, $"Kood on pikem kui {PartNumberMax} märki – Monitori artiklit ei saa luua.");
                    else if (settings.StandardUnitId is not > 0) Block(line, "Uue artikli ühik (id) on Seadetes määramata.");
                    else line.Action = MonitorRowAction.CreatePart;
                    break;
                case MonitorUnknownPartMode.AdditionalRow:
                    if (line.PartNumber.Length > AdditionalCodeMax) Block(line, $"Kood on pikem kui {AdditionalCodeMax} märki – lisareale ei mahu.");
                    else line.Action = MonitorRowAction.AdditionalRow;
                    break;
                default:
                    Block(line, "Artiklit ei ole Monitoris (Seadetes: tundmatu artikli korral katkesta).");
                    break;
            }
        }
    }

    private static void Block(MonitorQuoteLine line, string problem)
    {
        line.Action = MonitorRowAction.Blocked;
        line.Problem = problem;
    }

    /// <summary>Esimesed peatavad probleemid ühe tekstina; null = saab saata.</summary>
    public static string? BlockingSummary(IEnumerable<MonitorQuoteLine> lines)
    {
        var blocked = lines.Where(l => l.Action is MonitorRowAction.Blocked or MonitorRowAction.Unresolved).ToList();
        if (blocked.Count == 0) return null;
        return $"{blocked.Count} rida ei saa saata: " + string.Join("; ", blocked.Take(5).Select(l =>
            $"{(l.PartNumber.Length > 0 ? l.PartNumber : "(nimeta)")} – {(l.Problem.Length > 0 ? l.Problem : "artikli otsing tegemata")}"))
            + (blocked.Count > 5 ? " …" : "");
    }

    /// <summary>Pakkumise rida Monitorile. Artikli real kirjeldus jääb Monitori artikli omaks (PartDescription null).</summary>
    public static MonitorAddRow ToAddRow(MonitorQuoteLine line, MonitorErpSettings settings)
    {
        switch (line.Action)
        {
            case MonitorRowAction.ExistingPart:
            case MonitorRowAction.CreatePart:
                if (line.PartId is not > 0) throw new InvalidOperationException($"Real {line.PartNumber} puudub Monitori artikli id.");
                return new MonitorAddRow
                {
                    PartId = line.PartId, OrderedQuantity = line.Quantity, Price = line.Price, WeightPerUnit = line.WeightPerUnit,
                    OrderRowType = MonitorOrderRowTypes.Part,
                };
            case MonitorRowAction.AdditionalRow:
                return new MonitorAddRow
                {
                    AdditionalPartCode = Truncate(line.PartNumber, AdditionalCodeMax),
                    PartDescription = NullIfEmpty(Truncate(line.Description, RowDescriptionMax)),
                    OrderedQuantity = line.Quantity, Price = line.Price, WeightPerUnit = line.WeightPerUnit,
                    OrderRowType = MonitorOrderRowTypes.Additional, UnitId = settings.StandardUnitId is > 0 ? settings.StandardUnitId : null,
                };
            default:
                throw new InvalidOperationException($"Rida {line.PartNumber} ei ole saatmiseks valmis: {line.Problem}");
        }
    }

    public static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];

    private static string? NullIfEmpty(string value) => value.Length == 0 ? null : value;
}

/// <summary>
/// Monitor ERP API klient. Seanss: POST /{keel}/{ettevõte}/login → päis X-Monitor-SessionId, mis saadetakse igal päringul;
/// 401 või „Session suspended” (403) korral logitakse üks kord uuesti sisse. Sertifikaat kinnitatakse SHA-256 sõrmejäljega
/// (<see cref="MonitorErpSettings.CertificateFingerprint"/>); valideerimist ei lülitata kunagi välja.
/// </summary>
public sealed partial class MonitorErpClient : IDisposable
{
    public const string SessionHeader = "X-Monitor-SessionId";

    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly MonitorErpSettings _settings;
    private readonly HttpClient _http;
    private string? _sessionId;
    private volatile string? _certificateProblem;

    /// <param name="handler">Testid annavad võlts-käsitleja; null = HttpClientHandler kinnitatud sertifikaadiga.</param>
    public MonitorErpClient(MonitorErpSettings settings, HttpMessageHandler? handler = null, TimeSpan? timeout = null)
    {
        MonitorErpUrls.Validate(settings);
        _settings = settings.Clone();
        _http = new HttpClient(handler ?? CreateHandler(), disposeHandler: true) { Timeout = timeout ?? TimeSpan.FromSeconds(60) };
        _http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        _http.DefaultRequestHeaders.CacheControl = new CacheControlHeaderValue { NoCache = true };
    }

    /// <summary>Praegune seansi tunnus (testid); null = sisse logimata.</summary>
    public string? SessionId => _sessionId;

    public void Dispose() => _http.Dispose();

    private HttpClientHandler CreateHandler() => new() { ServerCertificateCustomValidationCallback = ValidateCertificate };

    private bool ValidateCertificate(HttpRequestMessage request, X509Certificate2? cert, X509Chain? chain, SslPolicyErrors errors)
    {
        string expected = MonitorCertificatePinning.Normalize(_settings.CertificateFingerprint);
        if (expected.Length == 0)
        {
            if (errors == SslPolicyErrors.None) return true;
            _certificateProblem = "Monitori serveri sertifikaat ei ole Windowsi poolt usaldatud (Monitor kasutab isetehtud sertifikaati). "
                + "Vajuta Seadetes „Usalda sertifikaati”, kontrolli sõrmejälge ja salvesta.";
            return false;
        }
        var result = MonitorCertificatePinning.Check(cert, expected, DateTime.UtcNow);
        if (result == MonitorCertificatePinning.Result.Ok) return true;
        _certificateProblem = MonitorCertificatePinning.Describe(result);
        return false;
    }

    // ─── Sisselogimine ja päringud ───────────────────────────────────────

    /// <summary>Logib sisse ja jätab seansi meelde. MFA-kasutajat ei toetata (selge teade).</summary>
    public async Task LoginAsync(CancellationToken ct = default)
    {
        _sessionId = null;
        var body = new Dictionary<string, object> { ["Username"] = _settings.Username.Trim(), ["Password"] = _settings.Password, ["ForceRelogin"] = _settings.ForceRelogin };
        using var request = new HttpRequestMessage(HttpMethod.Post, MonitorErpUrls.Login(_settings)) { Content = Json(body) };
        using var response = await SendRawAsync(request, ct).ConfigureAwait(false);
        string text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw new MonitorErpException(LoginFailureMessage(response.StatusCode, text), response.StatusCode);

        if (MonitorErpJson.ReadString(text, "MfaToken") is { Length: > 0 })
            throw new MonitorErpException("Selle Monitori kasutaja sisselogimine nõuab mitmeastmelist autentimist (MFA) – seda Calculaator veel ei toeta. Kasuta MFA-ta API kasutajat.");

        string? session = response.Headers.TryGetValues(SessionHeader, out var values) ? values.FirstOrDefault() : null;
        // Dokumentatsiooni järgi tuleb seanss päisest; keha SessionId on ainult varuks.
        session ??= MonitorErpJson.ReadString(text, "SessionId");
        if (string.IsNullOrWhiteSpace(session))
            throw new MonitorErpException($"Monitor ei tagastanud seansi tunnust ({SessionHeader}).", response.StatusCode);
        _sessionId = session.Trim();
    }

    internal static string LoginFailureMessage(HttpStatusCode status, string body)
    {
        string text = MonitorErpJson.ErrorText(body);
        if (text.Contains("User login failed", StringComparison.OrdinalIgnoreCase))
            return "Monitori sisselogimine ebaõnnestus: vale kasutajanimi või parool.";
        if (text.Contains("MFA", StringComparison.OrdinalIgnoreCase))
            return "Monitori kasutajal on nõutud mitmeastmeline autentimine (MFA), mida Calculaator veel ei toeta. Kasuta MFA-ta API kasutajat.";
        if (text.Contains("not available", StringComparison.OrdinalIgnoreCase))
            return "Monitor.API ei ole selles Monitori süsteemis lubatud. Kirjutamiseks on vaja Monitor ERP API (Full Access) litsentsi – küsi Monitori müügist.";
        if (status == HttpStatusCode.NotFound)
            return "Monitori sisselogimise aadressi ei leitud (404): kontrolli keelt ja ettevõtte numbrit (nt 004.1).";
        return $"Monitori sisselogimine ebaõnnestus ({(int)status}){(text.Length > 0 ? ": " + text : ".")}";
    }

    /// <summary>Saadab päringu seansiga; seansi puudumisel/aegumisel logib üks kord uuesti sisse, 409 korral proovib üks kord uuesti.</summary>
    private async Task<string> SendAsync(HttpMethod method, Uri uri, object? body, string what, CancellationToken ct)
    {
        if (_sessionId == null) await LoginAsync(ct).ConfigureAwait(false);
        for (int attempt = 0; ; attempt++)
        {
            using var request = new HttpRequestMessage(method, uri);
            if (body != null) request.Content = Json(body);
            request.Headers.TryAddWithoutValidation(SessionHeader, _sessionId);
            using var response = await SendRawAsync(request, ct).ConfigureAwait(false);
            string text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (response.IsSuccessStatusCode) return text;
            if (attempt == 0 && IsSessionProblem(response, text))
            {
                await LoginAsync(ct).ConfigureAwait(false);
                continue;
            }
            if (attempt == 0 && response.StatusCode == HttpStatusCode.Conflict) continue;
            throw new MonitorErpException(ErrorMessage(what, response.StatusCode, response.ReasonPhrase, text), response.StatusCode);
        }
    }

    internal static bool IsSessionProblem(HttpResponseMessage response, string body)
        => response.StatusCode == HttpStatusCode.Unauthorized
           || (response.StatusCode == HttpStatusCode.Forbidden
               && ((response.ReasonPhrase ?? "").Contains("session", StringComparison.OrdinalIgnoreCase)
                   || MonitorErpJson.ErrorText(body).Contains("session", StringComparison.OrdinalIgnoreCase)));

    internal static string ErrorMessage(string what, HttpStatusCode status, string? reason, string body)
    {
        string text = MonitorErpJson.ErrorText(body);
        string detail = text.Length > 0 ? ": " + text : "";
        return status switch
        {
            HttpStatusCode.BadRequest => $"{what}: Monitor lükkas päringu tagasi{detail}",
            HttpStatusCode.Unauthorized => $"{what}: Monitori seanss puudub või aegus ja uus sisselogimine ei aidanud.",
            HttpStatusCode.Forbidden when text.Contains("not available", StringComparison.OrdinalIgnoreCase)
                => $"{what}: Monitor.API ei ole selles süsteemis lubatud (vajab Monitor ERP API litsentsi).",
            HttpStatusCode.Forbidden when (reason ?? "").Contains("session", StringComparison.OrdinalIgnoreCase) || text.Contains("session", StringComparison.OrdinalIgnoreCase)
                => $"{what}: Monitori seanss peatati – sama kasutaja logis mujal sisse. Kasuta Calculaatori jaoks eraldi API kasutajat.",
            HttpStatusCode.Forbidden => $"{what}: Monitori kasutajal puudub õigus{detail}",
            HttpStatusCode.NotFound => $"{what}: Monitoris ei leitud{detail}",
            HttpStatusCode.Conflict => $"{what}: andmed muutusid Monitoris samal ajal – proovi uuesti{detail}",
            _ when (int)status >= 500 => $"{what}: Monitori serveri viga ({(int)status}){detail}",
            _ => $"{what}: Monitor vastas {(int)status}{detail}",
        };
    }

    /// <summary>HTTP saatmine; võrgu-, sertifikaadi- ja ajapiiri vead eesti keeles.</summary>
    private async Task<HttpResponseMessage> SendRawAsync(HttpRequestMessage request, CancellationToken ct)
    {
        _certificateProblem = null;
        try
        {
            return await _http.SendAsync(request, ct).ConfigureAwait(false);
        }
        catch (HttpRequestException ex)
        {
            if (_certificateProblem is { } cert) throw new MonitorErpException(cert, null, ex);
            if (ex.InnerException is System.Security.Authentication.AuthenticationException)
                throw new MonitorErpException("Turvalist ühendust Monitori serveriga ei saanud luua (TLS): " + ex.InnerException.Message, null, ex);
            throw new MonitorErpException($"Monitori serveriga {MonitorErpUrls.NormalizeHost(_settings.Host)}:{_settings.Port} ei saanud ühendust: {ex.Message}", null, ex);
        }
        catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw new MonitorErpException($"Monitor ei vastanud {_http.Timeout.TotalSeconds:0} sekundi jooksul.", null, ex);
        }
    }

    private static StringContent Json(object body)
        => new(JsonSerializer.Serialize(body, body.GetType(), WriteOptions), Encoding.UTF8, "application/json");

    // ─── Toimingud ───────────────────────────────────────────────────────

    /// <summary>„Testi ühendust”: uus sisselogimine + Common/Commands/GetMonitorConfiguration; tagastab ettevõtte nime, kui leiti.</summary>
    public async Task<MonitorTestResult> TestAsync(CancellationToken ct = default)
    {
        await LoginAsync(ct).ConfigureAwait(false);
        string json = await SendAsync(HttpMethod.Post, MonitorErpUrls.Api(_settings, "Common/Commands/GetMonitorConfiguration"),
            new Dictionary<string, object> { ["IncludeLogoImageData"] = false }, "Ühenduse test", ct).ConfigureAwait(false);
        return MonitorErpJson.ParseConfiguration(json, _settings.CompanyNumber);
    }

    /// <summary>Kliendid nime või koodi järgi (strcontains); tühi tekst = esimesed nime järgi.</summary>
    public async Task<IReadOnlyList<MonitorCustomer>> FindCustomersAsync(string? text, int top = 30, CancellationToken ct = default)
    {
        string t = (text ?? "").Trim();
        string? filter = t.Length == 0 ? null
            : $"strcontains(Name,{MonitorErpUrls.ODataString(t)}) or strcontains(Code,{MonitorErpUrls.ODataString(t)})";
        string query = MonitorErpUrls.Query(("$filter", filter), ("$select", "Id,Code,Name"), ("$orderby", "Name"),
            ("$top", top.ToString(CultureInfo.InvariantCulture)));
        string json = await SendAsync(HttpMethod.Get, MonitorErpUrls.Api(_settings, "Sales/Customers?" + query), null, "Kliendi otsing", ct).ConfigureAwait(false);
        return MonitorErpJson.Items(json).Select(e => new MonitorCustomer(MonitorErpJson.Long(e, "Id") ?? 0,
            MonitorErpJson.Str(e, "Code"), MonitorErpJson.Str(e, "Name"))).Where(c => c.Id != 0).ToList();
    }

    /// <summary>Artikkel täpse koodi järgi (PartNumber eq '…'); null = puudub.</summary>
    public async Task<MonitorPart?> FindPartAsync(string partNumber, CancellationToken ct = default)
    {
        string query = MonitorErpUrls.Query(("$filter", "PartNumber eq " + MonitorErpUrls.ODataString(partNumber.Trim())),
            ("$select", "Id,PartNumber,Description"), ("$top", "2"));
        string json = await SendAsync(HttpMethod.Get, MonitorErpUrls.Api(_settings, "Inventory/Parts?" + query), null, "Artikli otsing", ct).ConfigureAwait(false);
        return MonitorErpJson.Items(json)
            .Select(e => new MonitorPart(MonitorErpJson.Long(e, "Id") ?? 0, MonitorErpJson.Str(e, "PartNumber"), MonitorErpJson.Str(e, "Description")))
            .FirstOrDefault(p => p.Id != 0 && string.Equals(p.PartNumber.Trim(), partNumber.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Artiklite id-d koodi järgi (üks päring koodi kohta; üle 20 märgi pikk kood ei saa Monitoris olla).</summary>
    public async Task<IReadOnlyDictionary<string, long>> FindPartsAsync(IEnumerable<string> partNumbers, CancellationToken ct = default)
    {
        var found = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var number in partNumbers.Select(n => (n ?? "").Trim()).Where(n => n.Length is > 0 and <= MonitorQuotePlanner.PartNumberMax)
                     .Distinct(StringComparer.OrdinalIgnoreCase))
        {
            ct.ThrowIfCancellationRequested();
            if (await FindPartAsync(number, ct).ConfigureAwait(false) is { } part) found[number] = part.Id;
        }
        return found;
    }

    /// <summary>Inventory/Parts/Create; tagastab uue artikli id (EntityId).</summary>
    public async Task<long> CreatePartAsync(string partNumber, string description, int type, long standardUnitId, CancellationToken ct = default)
    {
        string number = partNumber.Trim();
        if (number.Length is 0 or > MonitorQuotePlanner.PartNumberMax)
            throw new MonitorErpException($"Artikli kood „{number}” peab olema 1…{MonitorQuotePlanner.PartNumberMax} märki.");
        string desc = MonitorQuotePlanner.Truncate(string.IsNullOrWhiteSpace(description) ? number : description.Trim(), MonitorQuotePlanner.PartDescriptionMax);
        var body = new Dictionary<string, object?>
        {
            ["PartNumber"] = number, ["Description"] = desc, ["Type"] = type, ["StandardUnitId"] = standardUnitId,
            ["PartTemplateId"] = null, ["Update"] = null,
        };
        string json = await SendAsync(HttpMethod.Post, MonitorErpUrls.Api(_settings, "Inventory/Parts/Create"), body, $"Artikli {number} loomine", ct).ConfigureAwait(false);
        return MonitorErpJson.EntityId(json, preferRoot: false)
            ?? throw new MonitorErpException($"Artikli {number} loomine: Monitor ei tagastanud artikli id-d.");
    }

    /// <summary>Sales/Quotes/Create koos ridadega (üks tehing); number loetakse pakkumiselt (OrderNumber). Numbri lugemise viga ei
    /// muuda tulemust ebaõnnestunuks – pakkumine on siis juba loodud.</summary>
    public async Task<MonitorQuoteResult> CreateQuoteAsync(long customerId, IReadOnlyList<MonitorAddRow> rows, long? quoteTypeId = null,
        CancellationToken ct = default)
    {
        if (customerId <= 0) throw new MonitorErpException("Vali Monitori klient.");
        if (rows.Count == 0) throw new MonitorErpException("Pakkumisel ei ole ridu.");
        var body = new Dictionary<string, object?>
        {
            ["CustomerId"] = customerId, ["QuoteNumber"] = null, ["QuoteTypeId"] = quoteTypeId is > 0 ? quoteTypeId : null, ["Rows"] = rows,
        };
        string json = await SendAsync(HttpMethod.Post, MonitorErpUrls.Api(_settings, "Sales/Quotes/Create"), body, "Pakkumise loomine", ct).ConfigureAwait(false);
        long id = MonitorErpJson.EntityId(json, preferRoot: true)
            ?? throw new MonitorErpException("Pakkumise loomine: Monitor ei tagastanud pakkumise id-d (pakkumine võib siiski olla loodud – kontrolli Monitoris).");
        string? number = null;
        try { number = await GetQuoteNumberAsync(id, ct).ConfigureAwait(false); }
        catch (MonitorErpException) { }
        return new MonitorQuoteResult(id, number, Array.Empty<string>());
    }

    /// <summary>GET Sales/Quotes/{id}?$select=Id,OrderNumber – pakkumise number.</summary>
    public async Task<string?> GetQuoteNumberAsync(long quoteId, CancellationToken ct = default)
    {
        string query = MonitorErpUrls.Query(("$select", "Id,OrderNumber"));
        string json = await SendAsync(HttpMethod.Get, MonitorErpUrls.Api(_settings,
            $"Sales/Quotes/{quoteId.ToString(CultureInfo.InvariantCulture)}?{query}"), null, "Pakkumise numbri lugemine", ct).ConfigureAwait(false);
        var root = MonitorErpJson.Items(json).FirstOrDefault();
        return root.ValueKind == JsonValueKind.Object && MonitorErpJson.Str(root, "OrderNumber") is { Length: > 0 } n ? n.Trim() : null;
    }

    /// <summary>Common/Units – ühikute id-d Seadete jaoks.</summary>
    public async Task<IReadOnlyList<MonitorUnit>> ListUnitsAsync(CancellationToken ct = default)
    {
        string query = MonitorErpUrls.Query(("$select", "Id,Code,Description"), ("$orderby", "Code"), ("$top", "200"));
        string json = await SendAsync(HttpMethod.Get, MonitorErpUrls.Api(_settings, "Common/Units?" + query), null, "Ühikute lugemine", ct).ConfigureAwait(false);
        return MonitorErpJson.Items(json).Select(e => new MonitorUnit(MonitorErpJson.Long(e, "Id") ?? 0, MonitorErpJson.Str(e, "Code"),
            MonitorErpJson.Str(e, "Description"))).Where(u => u.Id != 0).ToList();
    }

    /// <summary>Saadab valmis read: loob puuduvad artiklid (iga kood üks kord, rida muutub olemasolevaks artikliks), siis pakkumise. Kui pakkumise loomine ebaõnnestub
    /// pärast artiklite loomist, öeldakse teates, et artiklid on juba Monitoris (uuel saatmisel leitakse need olemasolevatena).</summary>
    public async Task<MonitorQuoteResult> SendQuoteAsync(long customerId, IReadOnlyList<MonitorQuoteLine> lines, IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        if (MonitorQuotePlanner.BlockingSummary(lines) is { } blocked) throw new MonitorErpException(blocked);
        var created = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines.Where(l => l.Action == MonitorRowAction.CreatePart))
        {
            if (!created.TryGetValue(line.PartNumber, out long id))
            {
                progress?.Report($"Loon artikli {line.PartNumber}…");
                id = await CreatePartAsync(line.PartNumber, line.Description, _settings.NewPartType, _settings.StandardUnitId ?? 0, ct).ConfigureAwait(false);
                created[line.PartNumber] = id;
            }
            // Loodud artikkel on nüüd Monitoris: korduval saatmisel (nt pakkumise vea järel) seda uuesti ei looda.
            line.PartId = id;
            line.Action = MonitorRowAction.ExistingPart;
        }
        var rows = lines.Select(l => MonitorQuotePlanner.ToAddRow(l, _settings)).ToList();
        progress?.Report("Loon pakkumise…");
        try
        {
            var result = await CreateQuoteAsync(customerId, rows, _settings.DefaultQuoteTypeId, ct).ConfigureAwait(false);
            return result with { CreatedPartNumbers = created.Keys.ToList() };
        }
        catch (MonitorErpException ex) when (created.Count > 0)
        {
            throw new MonitorErpException(ex.Message + $" ({created.Count} uut artiklit loodi Monitori juba enne: {string.Join(", ", created.Keys.Take(10))}"
                + "; uuel saatmisel leitakse need olemasolevatena.)", ex.StatusCode, ex);
        }
    }

    // ─── Sertifikaat ─────────────────────────────────────────────────────

    /// <summary>Loeb serveri sertifikaadi TLS-kätlusest, et kasutaja saaks selle üle vaadata ja usaldada. Ühenduse kaudu ei saadeta
    /// midagi (ei kasutajat ega parooli) – kätlus lõpetatakse kohe pärast sertifikaadi lugemist.</summary>
    public static async Task<MonitorCertificateInfo> FetchCertificateAsync(string host, int port, CancellationToken ct = default)
    {
        string h = MonitorErpUrls.NormalizeHost(host);
        if (h.Length == 0) throw new MonitorErpException("Sisesta Monitori serveri nimi.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        X509Certificate2? captured = null;
        SslPolicyErrors policyErrors = SslPolicyErrors.None;
        try
        {
            using var tcp = new TcpClient();
            await tcp.ConnectAsync(h, port, timeout.Token).ConfigureAwait(false);
            using var ssl = new SslStream(tcp.GetStream(), false, (_, cert, _, errors) =>
            {
                // Ainult ülevaatamiseks: sertifikaat võetakse vastu, kuid ühendust kasutatakse ainult selle lugemiseks.
                if (cert != null) captured = new X509Certificate2(cert);
                policyErrors = errors;
                return true;
            });
            await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = h }, timeout.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (captured == null && ex is SocketException or IOException or OperationCanceledException or System.Security.Authentication.AuthenticationException)
        {
            if (ex is OperationCanceledException && ct.IsCancellationRequested) throw;
            throw new MonitorErpException($"Monitori serveri {h}:{port} sertifikaati ei saanud lugeda: {ex.Message}", null, ex);
        }
        catch (Exception ex) when (captured != null && ex is IOException or System.Security.Authentication.AuthenticationException)
        {
            // Sertifikaat on käes; hilisem kätluse viga ei sega ülevaatamist.
        }
        if (captured == null) throw new MonitorErpException($"Monitori server {h}:{port} ei saatnud sertifikaati.");
        using (captured)
        {
            return new MonitorCertificateInfo(MonitorCertificatePinning.Fingerprint(captured.RawData), captured.Subject, captured.Issuer,
                captured.NotBefore.ToUniversalTime(), captured.NotAfter.ToUniversalTime(), policyErrors == SslPolicyErrors.None, policyErrors.ToString());
        }
    }
}

/// <summary>Monitori JSON-vastuste lugemine (massiiv, "$values" või "value" ümbris; omaduste nimed tõstutundetult).</summary>
public static class MonitorErpJson
{
    /// <summary>Veakeha tekstiks: JSON-sõne → sisu, objekt → Message, muidu toortekst; lühendatud.</summary>
    public static string ErrorText(string body)
    {
        string text = (body ?? "").Trim();
        if (text.Length == 0) return "";
        try
        {
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.String) text = root.GetString() ?? "";
            else if (root.ValueKind == JsonValueKind.Object && Get(root, "Message") is { ValueKind: JsonValueKind.String } m)
                text = m.GetString() ?? text;
        }
        catch (JsonException) { }
        text = text.Replace("\r", " ").Replace("\n", " ").Trim();
        return text.Length > 400 ? text[..400] + "…" : text;
    }

    public static string? ReadString(string json, string property)
    {
        try
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json);
            return doc.RootElement.ValueKind == JsonValueKind.Object && Get(doc.RootElement, property) is { ValueKind: JsonValueKind.String } v
                ? v.GetString() : null;
        }
        catch (JsonException) { return null; }
    }

    /// <summary>Vastuse kirjed: massiiv, {"$values": [...]}, {"value": [...]} või üksik objekt.</summary>
    public static IReadOnlyList<JsonElement> Items(string json)
    {
        JsonElement root;
        try
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(json) ? "[]" : json);
            root = doc.RootElement.Clone();
        }
        catch (JsonException ex) { throw new MonitorErpException("Monitori vastus ei ole korrektne JSON: " + ex.Message, null, ex); }
        return Items(root);
    }

    public static IReadOnlyList<JsonElement> Items(JsonElement root)
    {
        if (root.ValueKind == JsonValueKind.Array) return root.EnumerateArray().ToList();
        if (root.ValueKind == JsonValueKind.Object)
        {
            if (Get(root, "$values") is { ValueKind: JsonValueKind.Array } values) return values.EnumerateArray().ToList();
            if (Get(root, "value") is { ValueKind: JsonValueKind.Array } value) return value.EnumerateArray().ToList();
            return new[] { root };
        }
        return Array.Empty<JsonElement>();
    }

    public static JsonElement? Get(JsonElement obj, string name)
    {
        if (obj.ValueKind != JsonValueKind.Object) return null;
        foreach (var p in obj.EnumerateObject())
            if (string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) return p.Value;
        return null;
    }

    public static string Str(JsonElement obj, string name)
        => Get(obj, name) is { } v ? v.ValueKind switch
        {
            JsonValueKind.String => v.GetString() ?? "",
            JsonValueKind.Number => v.GetRawText(),
            _ => "",
        } : "";

    public static long? Long(JsonElement obj, string name)
    {
        if (Get(obj, name) is not { } v) return null;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out long n)) return n;
        if (v.ValueKind == JsonValueKind.String && long.TryParse(v.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) return n;
        return null;
    }

    /// <summary>EntityCommandResponse: RootEntityId (pakkumine) või EntityId (artikkel); teine on varuks.</summary>
    public static long? EntityId(string json, bool preferRoot)
    {
        var root = Items(json).FirstOrDefault();
        if (root.ValueKind != JsonValueKind.Object) return null;
        long? first = Long(root, preferRoot ? "RootEntityId" : "EntityId");
        long? second = Long(root, preferRoot ? "EntityId" : "RootEntityId");
        return first is > 0 ? first : second is > 0 ? second : null;
    }

    /// <summary>MonitorConfigurationInfo: Databases[].Number + Companies[].Identifier/Name → ettevõtte nimi.</summary>
    public static MonitorTestResult ParseConfiguration(string json, string companyNumber)
    {
        var (database, companyId) = MonitorErpUrls.SplitCompany(companyNumber);
        var root = Items(json).FirstOrDefault();
        if (root.ValueKind != JsonValueKind.Object || Get(root, "Databases") is not { } dbs) return new MonitorTestResult(null, 0);
        var databases = Items(dbs);
        foreach (var db in databases)
        {
            string number = Str(db, "Number").Trim();
            bool sameDb = string.Equals(number, database, StringComparison.OrdinalIgnoreCase)
                || (int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out int a)
                    && int.TryParse(database, NumberStyles.None, CultureInfo.InvariantCulture, out int b) && a == b);
            if (!sameDb || Get(db, "Companies") is not { } companies) continue;
            foreach (var company in Items(companies))
                if (Long(company, "Identifier") == companyId && Str(company, "Name") is { Length: > 0 } name)
                    return new MonitorTestResult(name.Trim(), databases.Count);
        }
        return new MonitorTestResult(null, databases.Count);
    }
}
