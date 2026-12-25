using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace DxfSorter.Web.Services;

/// <summary>
/// NAS-i sisselogimine (api.php + auth.php): kasutaja e-post ja parool, esimese administraatori loomine, kutse/parooli link,
/// administraatori kasutajate leht. Kui NAS-i andmebaasi ei ole (arendus, `dotnet run`), sisselogimist ei nõuta.
/// Kõik päringud kannavad päist X-Lehemeister: 1 (Program.cs), küpsis on HttpOnly ja SameSite=Strict.
/// </summary>
public static class Auth
{
    private const string Api = "api.php";
    private static HttpClient http;

    public sealed class UserInfo
    {
        public string email { get; set; }
        public string name { get; set; }
        public string role { get; set; }
        public bool active { get; set; }
        public long created { get; set; }
        public long last_login { get; set; }
        public int seat_limit { get; set; } = 1;
        public List<UserDevice> devices { get; set; } = new();
        /// <summary>Kontol on parool (administraator alati; tavakasutaja logib kohtvõrgust sisse ainult nimega).</summary>
        public bool password { get; set; }
        /// <summary>Ainult sellele kasutajale peidetud tööülesanded (lisaks kõigile peidetutele).</summary>
        public List<string> hidden { get; set; } = new();
        /// <summary>Taotlusest kinnitatud kasutaja e-post (konto võti on siis nimi).</summary>
        public string contact { get; set; } = "";
        /// <summary>Rühma võti (Auth.Teams; tühi = määramata).</summary>
        public string team { get; set; } = "";
        /// <summary>1.13.93: konto all olevad operaatorid (valivad sõnumi saatmisel oma nime).</summary>
        public List<string> operators { get; set; } = new();
        /// <summary>1.19.0: kasutajale näidatakse ainult vestlusi (Haldus → Kasutajad → „Näita ainult vestlusi“).</summary>
        public bool chat_only { get; set; }
        /// <summary>1.29.0: omanik (NAS-i sisse ehitatud aadress). Tema kontot muudab ainult ta ise; teisi administraatoreid ainult tema.</summary>
        public bool owner { get; set; }
        public bool IsAdmin => role == "admin";
        public bool HasEmail => email?.Contains('@') == true;
        public string Shown => string.IsNullOrWhiteSpace(name) ? email : name;
        public string LastLogin => last_login > 0 ? DateTimeOffset.FromUnixTimeSeconds(last_login).LocalDateTime.ToString("dd.MM.yyyy HH:mm") : "–";
    }

    public sealed class UserDevice
    {
        public string id { get; set; }
        public string name { get; set; }
        public long last { get; set; }
        public bool windows { get; set; }
        public long local_verified { get; set; }
        public bool Recent => DateTimeOffset.UtcNow.ToUnixTimeSeconds() - last <= 600;
        public string LocalVerified => local_verified > 0 ? DateTimeOffset.FromUnixTimeSeconds(local_verified).LocalDateTime.ToString("dd.MM.yyyy HH:mm") : "puudub";
        public string LicenseState
        {
            get
            {
                if (local_verified <= 0) return "kinnitamata";
                var age = (DateTimeOffset.UtcNow - DateTimeOffset.FromUnixTimeSeconds(local_verified)).TotalDays;
                return age >= 30 ? "aegunud" : age >= 15 ? "vajab kohtvõrgu kontrolli" : "kehtib";
            }
        }
        /// <summary>Windowsi litsents kehtib 30 päeva viimasest kohtvõrgu kinnitusest.</summary>
        public string ValidUntil => local_verified > 0 ? DateTimeOffset.FromUnixTimeSeconds(local_verified).AddDays(30).LocalDateTime.ToString("dd.MM.yyyy") : "–";
        public string LicenseTone => LicenseState == "kehtib" ? "good" : LicenseState == "vajab kohtvõrgu kontrolli" ? "warn" : "bad";
        public string LastSeen => DateTimeOffset.FromUnixTimeSeconds(last).LocalDateTime.ToString("dd.MM.yyyy HH:mm");
    }

    public sealed class InviteItem
    {
        public string email { get; set; }
        public string name { get; set; }
        public string role { get; set; }
        public string kind { get; set; }
        public long created { get; set; }
        public long expires { get; set; }
        public string Expires => DateTimeOffset.FromUnixTimeSeconds(expires).LocalDateTime.ToString("dd.MM.yyyy HH:mm");
    }

    public sealed class SmtpSettings
    {
        public string host { get; set; } = "";
        public int port { get; set; } = 587;
        public string security { get; set; } = "starttls";
        public string user { get; set; } = "";
        public string password { get; set; } = "";
        public bool password_set { get; set; }
        public string from_email { get; set; } = "";
        public string from_name { get; set; } = "Lehemeister";
    }

    public sealed class Settings
    {
        public SmtpSettings smtp { get; set; } = new();
        public bool allow_remote { get; set; }
        /// <summary>1.32.0: paroolita konto küsib uues arvutis e-postile saadetud koodi.</summary>
        public bool login_pin { get; set; }
        /// <summary>1.33.0: programmi saab alla laadida ilma sisselogimiseta ka väljastpoolt kohtvõrku.</summary>
        public bool public_download { get; set; } = true;
        public string public_url { get; set; } = "";
        /// <summary>1.29.0: sisselogitud administraator on omanik (kirjade, ligipääsu ja uuenduste seadeid muudab ainult tema).</summary>
        public bool owner { get; set; }
        /// <summary>1.29.0: NAS-i paketis on omaniku võti (ligipääsu saab taastada võtmega).</summary>
        public bool owner_key { get; set; }
        /// <summary>Windowsi programmi uuenduste võrgukaust (\\NAS\kaust).</summary>
        public string update_folder { get; set; } = "";
        public string detected_url { get; set; } = "";
        /// <summary>Tavakasutajate eest peidetud tööülesanded: sort, laser, clean, bend.</summary>
        public List<string> hidden { get; set; } = new();
    }

    /// <summary>Tööülesanded, mida administraator saab tavakasutajate eest peita (võti, nimi).</summary>
    public static readonly (string Key, string Name)[] Features =
    {
        ("sort", "Eralda detailid"), ("laser", "Laserile"), ("clean", "Puhasta joonis"), ("measure", "Mõõdumeister"), ("sketch", "Joonestus"), ("bend", "Painutus"),
        // 1.16.0 (kasutaja 22.12.2026: "postkast + chat"): vestluste ja postkasti leht.
        ("chat", "Vestlused"),
        // 1.13.33 (kasutaja 21.12.2026): kalkulaator on ainult Windowsi programmis, aga nähtavust juhitakse siit nagu teisi.
        ("calc", "Kalkulaator"),
    };

    /// <summary>Rühm (kasutaja 22.12.2026: "pean saama ka neid rühmasi koostada"): administraator teeb, muudab ja kustutab neid ise
    /// (NAS-i settings.json → groups). Rühm ei anna õigusi; Defaults = tööülesanded, mida rühma liige näeb.</summary>
    public sealed record Team(string Key, string Name, string One, string Color, string[] Defaults);

    public sealed class GroupItem
    {
        public string key { get; set; } = "";
        public string name { get; set; } = "";
        public string one { get; set; } = "";
        public string color { get; set; } = "";
        public List<string> features { get; set; } = new();
    }

    /// <summary>Rühmad NAS-ist (auth_state, users, group_save, group_delete vastusest).</summary>
    public static Team[] Teams { get; private set; } = Array.Empty<Team>();

    private static void ReadTeams(JsonElement reply)
    {
        if (reply.ValueKind != JsonValueKind.Object || !reply.TryGetProperty("groups", out var groups) || groups.ValueKind != JsonValueKind.Array) return;
        Teams = (groups.Deserialize<List<GroupItem>>() ?? new()).Select(g => new Team(g.key, g.name, g.one, g.color, g.features.ToArray())).ToArray();
    }

    /// <summary>Uus rühm (key tühi) või muutmine. members = kõik rühma liikmed; applyAll = tööülesanded ka neile, kellel on need eraldi valitud.
    /// Tagastab rühma võtme ja mitmel liikmel jäid tema enda valitud tööülesanded.</summary>
    /// <summary>Uus rühm või olemasoleva nimi ja värv. Olemasoleva rühma tööülesandeid ja liikmeid ei saadeta: teise administraatori
    /// samaaegne muudatus jääb alles (1.38.0).</summary>
    public static async Task<(string Key, int Kept)> SaveGroupAsync(GroupItem group, bool applyAll)
    {
        var reply = await PostAsync("group_save", new { group.key, group.name, group.one, group.color, features = group.key == "" ? group.features : null, apply = applyAll ? "all" : "follow", known = Features.Select(f => f.Key).ToList() });
        ReadTeams(reply);
        return (reply.GetProperty("key").GetString(), reply.GetProperty("kept").GetInt32());
    }

    /// <summary>Lülitab rühmal ühe tööülesande (1.38.0). Kept = liikmed, kellel on tööülesanded eraldi valitud; Locked = administraatorid,
    /// kelle kontot see administraator muuta ei saa.</summary>
    public static async Task<(int Kept, int Locked)> SetGroupFeatureAsync(string key, string feature, bool on)
    {
        var reply = await PostAsync("group_save", new { key, feature, on, known = Features.Select(f => f.Key).ToList() });
        ReadTeams(reply);
        return (reply.GetProperty("kept").GetInt32(), reply.GetProperty("locked").GetInt32());
    }

    /// <summary>Inimesel on samad tööülesanded mis tema rühmal (võrreldakse ainult neid, mida haldus tunneb).</summary>
    public static bool LikeTeam(UserInfo user) => TeamOf(user.team) is { } team && Features.All(f => user.hidden.Contains(f.Key) != team.Defaults.Contains(f.Key));

    public static async Task DeleteGroupAsync(string key) => ReadTeams(await PostAsync("group_delete", new { key }));

    public static Team TeamOf(string key) => Teams.FirstOrDefault(t => t.Key == key);

    /// <summary>Rühma vaikimisi tööülesannetest peidetavad (kõik muud). Tühi rühm = midagi ei peideta.</summary>
    public static List<string> TeamHidden(string key) =>
        TeamOf(key) is { } team ? Features.Select(f => f.Key).Where(k => !team.Defaults.Contains(k)).ToList() : new List<string>();

    /// <summary>Peidetud tööülesanded (auth_state). Kehtib kõigile, ka administraatorile (kasutaja 15.12.2026: linnukese
    /// eemaldamisel peab ülesanne päriselt kaduma); Haldus jääb adminile alati.</summary>
    public static List<string> Hidden { get; private set; } = new();

    public static bool Visible(string feature) => !Required || !Hidden.Contains(feature);

    /// <summary>1.19.0 (kasutaja 23.12.2026: "programmi saab panna kuvama ka ainult vestluseid"): sisselogitud kasutajale näidatakse
    /// ainult vestlusi. NAS peidab talle kõik muud tööülesanded (auth_state hidden); leht avaneb kohe vestlustega.</summary>
    public static bool ChatOnly => Required && User?.chat_only == true && !IsAdmin && Visible("chat");

    /// <summary>Kutse saatmise tulemus: link (näidatakse alati, et admin saaks ise saata) ja kas kiri läks.</summary>
    public sealed class InviteResult
    {
        public string link { get; set; }
        public string kind { get; set; }
        public bool mailed { get; set; }
        public string mail_error { get; set; }
    }

    /// <summary>NAS-is: sisselogimine on nõutud.</summary>
    public static bool Required { get; private set; }
    public static bool SetupNeeded { get; private set; }
    public static bool SetupAllowed { get; private set; }
    public static bool MailConfigured { get; private set; }
    /// <summary>Konto taotlemine (nimi + e-post) on lubatud (kohtvõrk).</summary>
    public static bool RegisterAllowed { get; private set; }
    /// <summary>Administraatorile: kinnitust ootavaid konto taotlusi.</summary>
    public static int Pending { get; private set; }
    /// <summary>Avati link "Lehemeistri haldus" (?haldus): pärast sisselogimist Haldus.</summary>
    public static bool OpenAdmin { get; set; }

    // ---- 1.29.0 omanik (kasutaja 24.12.2026: "litsentsi saan ainult mina taastada … sisse ehitatud peab olema") ----
    // DSM-i taastelink (taasta.cgi) ja taasteaadressid on ära võetud. Omanik taastab ligipääsu lingiga, mis läheb ainult tema
    // aadressile („Unustasid parooli?“), või omaniku võtmega (väljakutse + allkiri, Lehemeister.exe --omanik).

    /// <summary>NAS-is on omaniku konto olemas.</summary>
    public static bool OwnerExists { get; private set; }
    /// <summary>NAS-i paketis on omaniku võti: ligipääsu saab taastada võtmega; esimene käivitus nõuab allkirja.</summary>
    public static bool OwnerKey { get; private set; }
    /// <summary>Omaniku aadress (näeb administraator; sisselogimata ainult tühjas paigalduses).</summary>
    public static string OwnerEmail { get; private set; } = "";
    /// <summary>Omaniku kontot veel ei ole ja sisselogitud administraator on ainus: ta võib oma aadressi omaniku omaks muuta.</summary>
    public static bool OwnerClaim { get; private set; }
    public static bool IsOwner => User?.owner == true;

    /// <summary>Uus väljakutse omaniku võtmele (40 märki, kehtib veerand tundi, ühekordne). purpose: "recover" või "setup".</summary>
    public static async Task<(string Challenge, int Minutes)> OwnerChallengeAsync(string purpose)
    {
        var reply = await PostAsync("owner_challenge", new { purpose });
        return (reply.GetProperty("challenge").GetString() ?? "", reply.TryGetProperty("minutes", out var m) && m.ValueKind == JsonValueKind.Number ? m.GetInt32() : 15);
    }

    /// <summary>Omanik taastab ligipääsu oma võtmega: uus parool, teised seansid lõpevad.</summary>
    public static async Task OwnerRecoverAsync(string challenge, string signature, string password, string name) =>
        await AfterLoginAsync(await PostAsync("owner_recover", new { challenge, signature, password, name, device_name = "Brauser" }));

    /// <summary>Ainus administraator võtab omaniku aadressi oma konto aadressiks (vana paigaldus; NAS kontrollib tingimusi).</summary>
    public static async Task ClaimOwnerAsync()
    {
        await PostAsync("user_update", new { email = User?.email ?? "", new_email = OwnerEmail });
        await RefreshAsync();
    }

    public sealed class AuditRow
    {
        public long t { get; set; }
        public string who { get; set; } = "";
        public string name { get; set; } = "";
        public string text { get; set; } = "";
        public string ip { get; set; } = "";
        /// <summary>1.39.0: peaserveris kummas serveris see juhtus; mujal tühi.</summary>
        public string place { get; set; } = "";
        public string When => DateTimeOffset.FromUnixTimeSeconds(t).LocalDateTime.ToString("dd.MM.yyyy HH:mm:ss");
        public string Who => name != "" ? name : who != "" ? who : "sisselogimata";
        public bool Denied => text.StartsWith("Keelatud", StringComparison.Ordinal) || text.StartsWith("Vale parool", StringComparison.Ordinal) || text.Contains("valet parooli", StringComparison.Ordinal) || text.Contains("ei sobinud", StringComparison.Ordinal);
    }

    /// <summary>Turvalogi, uuemad eespool (ainult omanik).</summary>
    public static async Task<List<AuditRow>> AuditAsync(int limit = 500) =>
        (await GetAsync("audit&limit=" + limit)).GetProperty("rows").Deserialize<List<AuditRow>>() ?? new();

    public static UserInfo User { get; private set; }
    /// <summary>Kutse või parooli lingi tunnus aadressist (?kutse=…).</summary>
    public static string InviteToken { get; set; }
    public static string Problem { get; private set; } = "";
    public static event Action Changed;

    public static bool LoggedIn => !Required || User != null;
    public static bool DeviceRevoked { get; private set; }
    public static bool IsAdmin => User?.IsAdmin == true;

    public static async Task InitAsync(HttpClient client)
    {
        http = client;
        Problem = "";
        try
        {
            using var response = await http.GetAsync(Api + "?a=ping");
            var text = await response.Content.ReadAsStringAsync();
            if ((int)response.StatusCode >= 500)
            {
                // NAS-is on leht olemas, aga PHP (Web Stationi profiil) ei vasta: sisselogimine, kasutajad ja ühised andmed ei tööta.
                // 502 = Web Station ei leia profiili PHP-d (PHP-programm ise annaks vea 500). 15.12.2026: NAS-is oli PHP 8.4, profiil ootas 8.2.
                Problem = "NAS-i andmebaasi teenus ei vasta (viga " + (int)response.StatusCode + "), seetõttu ei saa sisse logida ega kasutajaid luua. " +
                    ((int)response.StatusCode == 502
                        ? "NAS-is ei käivitu PHP Lehemeistri jaoks. Kontrolli, et Paketikeskuses on PHP 8.2 paigaldatud ja käib, ning paigalda uusim Lehemeistri .spk vana peale (Paketikeskus → Käsitsi paigaldus). Ära eemalda paketti: eemaldamine kustutab NAS-i andmed (kasutajad, ühine andmebaas)."
                        : "Vaata NAS-i Web Stationi logi (Log Center).");
                Required = false;
                return;
            }
            if (!response.IsSuccessStatusCode || text.TrimStart().StartsWith("<?php", StringComparison.Ordinal))
            {
                // NAS-i ei ole (arendus: api.php serveeritakse tekstina või puudub): sisselogimist ei küsita.
                Required = false;
                return;
            }
            var ping = JsonSerializer.Deserialize<JsonElement>(text);
            Required = ping.ValueKind == JsonValueKind.Object && ping.TryGetProperty("auth", out var auth) && auth.ValueKind == JsonValueKind.True;
        }
        catch (Exception ex) when (ex is HttpRequestException || ex is JsonException || ex is NotSupportedException || ex is TaskCanceledException)
        {
            // NAS-i ei ole (arendus) või vana pakett ilma kasutajateta: sisselogimist ei küsita.
            Required = false;
            return;
        }
        if (!Required) return;
        try { await RefreshAsync(); }
        catch (AuthException) { DownloadOnly = true; }
    }

    /// <summary>1.33.0: väljast avatud leht, kus saab ainult programmi alla laadida (varu-NAS või ainult allalaadimiseks avatud NAS).</summary>
    public static bool DownloadOnly { get; private set; }
    /// <summary>1.35.0: see on varuserver; siin saab muuta tavakasutajaid ja rühmi.</summary>
    public static bool Mirror { get; private set; }
    public static int MirrorWaiting { get; private set; }
    /// <summary>1.39.0: see on peaserver (kodune server täisõigustega): siin saab muuta kõike peale andmebaasi failide ja vestluste.</summary>
    public static bool HomeMain { get; private set; }
    /// <summary>1.39.0: see on töö NAS, mille peaserver on mujal.</summary>
    public static bool WorkSide { get; private set; }
    /// <summary>1.36.0: varuserver ei ole põhi-NAS-ilt veel kontosid saanud; kontot siin ei looda.</summary>
    public static bool MirrorEmpty { get; private set; }

    public static async Task RefreshAsync()
    {
        var state = await GetAsync("auth_state");
        DeviceRevoked = Bool(state, "device_revoked");
        SetupNeeded = Bool(state, "setup_needed");
        SetupAllowed = Bool(state, "setup_allowed");
        MailConfigured = Bool(state, "mail");
        RegisterAllowed = Bool(state, "register_allowed");
        Pending = state.TryGetProperty("pending", out var pending) && pending.ValueKind == JsonValueKind.Number ? pending.GetInt32() : 0;
        Hidden = state.TryGetProperty("hidden", out var hidden) && hidden.ValueKind == JsonValueKind.Array
            ? hidden.EnumerateArray().Select(h => h.GetString() ?? "").ToList() : new List<string>();
        Mirror = Bool(state, "mirror");
        MirrorEmpty = Bool(state, "mirror_empty");
        MirrorWaiting = state.TryGetProperty("mirror_waiting", out var waiting) && waiting.ValueKind == JsonValueKind.Number ? waiting.GetInt32() : 0;
        HomeMain = Bool(state, "home_main");
        WorkSide = Bool(state, "work_side");
        DownloadOnly = Mirror && !Bool(state, "manage");
        ReadTeams(state);
        var owner = state.TryGetProperty("owner", out var ownerState) && ownerState.ValueKind == JsonValueKind.Object ? ownerState : default;
        OwnerExists = Bool(owner, "exists");
        OwnerKey = Bool(owner, "key");
        OwnerClaim = Bool(owner, "claim");
        OwnerEmail = owner.ValueKind == JsonValueKind.Object && owner.TryGetProperty("email", out var ownerEmail) ? ownerEmail.GetString() ?? "" : "";
        User = state.TryGetProperty("user", out var user) && user.ValueKind == JsonValueKind.Object ? user.Deserialize<UserInfo>() : null;
        Changed?.Invoke();
    }

    private static bool Bool(JsonElement element, string name) => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

    /// <summary>Kasutajad, kutsed ja seaded varukoopiaks (1.29.0: ainult omanik; SMTP parool jääb välja). Null, kui NAS-i pole
    /// või sisselogitu ei ole omanik.</summary>
    public static async Task<string> ExportAccountsAsync()
    {
        if (!Required || !IsOwner) return null;
        var reply = await GetAsync("auth_export");
        // 1.13.32: ka ootel taotlused (vanem NAS-i pakett neid ei saada).
        var data = new System.Collections.Generic.Dictionary<string, JsonElement>
        {
            ["users"] = reply.GetProperty("users"),
            ["invites"] = reply.GetProperty("invites"),
            ["settings"] = reply.GetProperty("settings")
        };
        if (reply.TryGetProperty("requests", out var requests)) data["requests"] = requests;
        return JsonSerializer.Serialize(data);
    }

    /// <summary>Varukoopia kasutajad tagasi NAS-i (pärast paketi uuesti paigaldamist). Tagastab kasutajate arvu.</summary>
    public static async Task<int> ImportAccountsAsync(string json)
    {
        using var document = JsonDocument.Parse(json);
        var reply = await PostAsync("auth_import", document.RootElement.Clone());
        return reply.TryGetProperty("count", out var count) ? count.GetInt32() : 0;
    }

    /// <summary>NAS-i päring (vestlus: ChatApi). Viga tuleb <see cref="AuthException"/>-ina, aegunud seanss viib sisselogimisse.</summary>
    internal static async Task<JsonElement> GetAsync(string query)
    {
        using var response = await http.GetAsync(Api + "?a=" + query);
        return await ReadAsync(response);
    }

    internal static async Task<JsonElement> PostAsync(string action, object body)
    {
        using var response = await http.PostAsJsonAsync(Api + "?a=" + action, body ?? new { });
        return await ReadAsync(response);
    }

    /// <summary>Faili baidid NAS-ist (nt vestluse manus joonise eelvaateks).</summary>
    internal static Task<byte[]> BytesAsync(string url) => http.GetByteArrayAsync(url);

    /// <summary>Vastus JSON-ina; viga visatakse <see cref="AuthException"/>-ina serveri tekstiga (eesti keeles).</summary>
    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response)
    {
        JsonElement body;
        try
        {
            body = await response.Content.ReadFromJsonAsync<JsonElement>();
        }
        catch (JsonException)
        {
            throw new AuthException("NAS vastas ootamatult (" + (int)response.StatusCode + ").");
        }
        if (body.ValueKind == JsonValueKind.Object && body.TryGetProperty("ok", out var ok) && ok.ValueKind == JsonValueKind.True) return body;
        var message = body.ValueKind == JsonValueKind.Object && body.TryGetProperty("error", out var error) ? error.GetString() : "NAS-i viga (" + (int)response.StatusCode + ").";
        if (response.StatusCode == HttpStatusCode.Unauthorized && User != null)
        {
            // Seanss aegus või konto lülitati välja: tagasi sisselogimisse.
            User = null;
            Changed?.Invoke();
        }
        throw new AuthException(message) { PinNeeded = (int)response.StatusCode == 428 };
    }

    private static async Task AfterLoginAsync(JsonElement reply)
    {
        User = reply.GetProperty("user").Deserialize<UserInfo>();
        SetupNeeded = false;
        InviteToken = null;
        await RefreshAsync();
    }

    /// <summary>Esimene käivitus: omaniku konto. Kui paketis on omaniku võti, siis väljakutse ja allkirjaga.</summary>
    public static async Task SetupAsync(string email, string name, string password, string challenge = "", string signature = "") =>
        await AfterLoginAsync(await PostAsync("setup", new { email, name, password, challenge, signature }));

    public static async Task LoginAsync(string email, string password, string name = "", string pin = "") =>
        await AfterLoginAsync(await PostAsync("login", new { email, password, name, pin, device_name = "Brauser" }));

    /// <summary>Administraator annab paroolita kontole ühekordse koodi (24 h).</summary>
    public static async Task<string> UserPinAsync(string email) => (await PostAsync("user_pin", new { email })).GetProperty("pin").GetString();

    public static async Task LogoutAsync()
    {
        try
        {
            await PostAsync("logout", null);
        }
        finally
        {
            User = null;
            Changed?.Invoke();
        }
    }

    /// <summary>Kutse/parooli lingi andmed: e-post, nimi, "invite" või "reset".</summary>
    public static async Task<(string Email, string Name, string Kind)> InviteInfoAsync(string token)
    {
        var reply = await GetAsync("invite_info&t=" + Uri.EscapeDataString(token ?? ""));
        return (reply.GetProperty("email").GetString(), reply.GetProperty("name").GetString(), reply.GetProperty("kind").GetString());
    }

    public static async Task AcceptAsync(string token, string name, string password, string email = "") =>
        await AfterLoginAsync(await PostAsync("accept", new { token, name, password, email, device_name = "Brauser" }));

    public static async Task ForgotAsync(string email) => await PostAsync("forgot", new { email });

    public static async Task ChangePasswordAsync(string oldPassword, string newPassword) =>
        await PostAsync("change_password", new { old = oldPassword, @new = newPassword });

    public static async Task<(List<UserInfo> Users, List<InviteItem> Invites)> UsersAsync()
    {
        var reply = await GetAsync("users");
        ReadTeams(reply);
        return (reply.GetProperty("users").Deserialize<List<UserInfo>>() ?? new(), reply.GetProperty("invites").Deserialize<List<InviteItem>>() ?? new());
    }

    public sealed class ShareTopic
    {
        public string id { get; set; } = "";
        public string name { get; set; } = "";
        public string parent { get; set; } = "";
        public bool everyone { get; set; }
        public List<string> members { get; set; } = new();
        public bool closed { get; set; }
    }

    public static async Task<List<ShareTopic>> ShareTopicsAdminAsync() =>
        (await GetAsync("share_topics_admin")).GetProperty("topics").Deserialize<List<ShareTopic>>() ?? new();

    public static async Task<ShareTopic> SaveShareTopicAsync(ShareTopic topic) =>
        (await PostAsync("share_topic_save", topic)).GetProperty("topic").Deserialize<ShareTopic>() ?? new();

    public static async Task<InviteResult> InviteAsync(string email, string name, string role, bool send) =>
        (await PostAsync("invite", new { email, name, role, send })).Deserialize<InviteResult>();

    /// <summary>Tavakasutaja ainult nimega (parooli pole vaja).</summary>
    public static async Task AddUserAsync(string name, string email = "", string role = "user", string password = "", string team = "") =>
        await PostAsync("user_add", new { name, email, role, password, team, follow_team = true });

    /// <summary>Inimene rühma; rühma praegused tööülesanded paneb NAS samas päringus (1.38.0).</summary>
    public static async Task SetTeamAsync(string email, string team) => await PostAsync("user_update", new { email, team, follow_team = true });

    public static async Task SetOperatorsAsync(string email, string[] operators) => await PostAsync("user_operators", new { email, operators });

    /// <summary>1.19.0: „Näita ainult vestlusi“ sisse või välja (administraator).</summary>
    public static async Task SetChatOnlyAsync(string email, bool on) => await PostAsync("user_chat_only", new { email, on });

    public static async Task DeleteInviteAsync(string email) => await PostAsync("invite_delete", new { email });

    public static async Task SetRoleAsync(string email, string role) => await PostAsync("user_update", new { email, role });

    public static async Task SetActiveAsync(string email, bool active) => await PostAsync("user_update", new { email, active });

    /// <summary>1.13.65: nime ja e-posti muutmine (e-post on konto võti või taotlusest tulnud kasutajal kontakt).</summary>
    public static async Task UpdateUserAsync(string email, string name, string newEmail, int? seats = null, string team = null)
    {
        var body = new Dictionary<string, object> { ["email"] = email, ["name"] = name, ["new_email"] = newEmail };
        if (seats.HasValue) body["seat_limit"] = seats.Value;
        if (team != null) body["team"] = team;
        await PostAsync("user_update", body);
    }

    /// <summary>1.13.82: ainult litsentsi seadmekohtade arv (NAS ei luba vähem kui kasutusel seadmeid).</summary>
    public static async Task SetSeatsAsync(string email, int seats) => await PostAsync("user_update", new { email, seat_limit = seats });

    public static async Task RevokeDeviceAsync(string email, string device) =>
        await PostAsync("device_revoke", new { email, device });

    public static async Task DeleteUserAsync(string email) => await PostAsync("user_delete", new { email });

    /// <summary>Kasutaja kaupa peidetud tööülesanded (kehtib ka Windowsi programmis).</summary>
    public static async Task SetUserHiddenAsync(string email, IEnumerable<string> hidden) => await PostAsync("user_features", new { email, hidden = hidden.ToList(), known = Features.Select(f => f.Key).ToList() });

    // ---- Konto taotlused (kasutaja soov 15.12.2026): kasutaja sisestab nime ja e-posti, admin kinnitab ----

    public sealed class AccountRequest
    {
        public string id { get; set; }
        public string name { get; set; }
        public string email { get; set; }
        public long created { get; set; }
        public string source { get; set; }
        public string computer { get; set; }
        public string When => DateTimeOffset.FromUnixTimeSeconds(created).LocalDateTime.ToString("dd.MM.yyyy HH:mm");
    }

    /// <summary>Taotlus saadetud; true = sama nime/e-postiga taotlus juba ootas.</summary>
    public static async Task<bool> RegisterAsync(string name, string email)
    {
        var reply = await PostAsync("register", new { name, email, source = "veeb" });
        return Bool(reply, "already");
    }

    public static async Task<List<AccountRequest>> RequestsAsync() =>
        (await GetAsync("requests")).GetProperty("requests").Deserialize<List<AccountRequest>>() ?? new();

    public static async Task ApproveAsync(string id, string team = "")
    {
        await PostAsync("request_approve", new { id, team, follow_team = true, hidden = TeamHidden(team) });
        await RefreshAsync();
    }

    public static async Task RejectAsync(string id)
    {
        await PostAsync("request_reject", new { id });
        await RefreshAsync();
    }

    // ---- Vigade logi (kasutaja soov 15.12.2026): veeb ja Windowsi programm saadavad vea kirjelduse NAS-i, admin näeb kasutaja kaupa ----

    public sealed class ErrorItem
    {
        public string id { get; set; }
        public long time { get; set; }
        public string user { get; set; }
        public string login { get; set; }
        public string source { get; set; }
        public string computer { get; set; }
        public string ip { get; set; }
        public string version { get; set; }
        public string task { get; set; }
        public string context { get; set; }
        public string file { get; set; }
        public string message { get; set; }
        public string details { get; set; }
        public string log { get; set; }
        public string When => DateTimeOffset.FromUnixTimeSeconds(time).LocalDateTime.ToString("dd.MM.yyyy HH:mm");
        public string Where => source == "veeb" ? "veeb" : source == "nas" ? "NAS" : "Windows " + computer;
        /// <summary>viga / logi (kasutaja saatis või päevalogi) / info.</summary>
        public string kind { get; set; }
        public string Kind => kind == "logi" ? "logi" : kind == "info" ? "info" : "viga";
    }

    /// <summary>Haldus → Arvutid: Windowsi programmi arvutid (client_hello).</summary>
    public sealed class ClientItem
    {
        public string id { get; set; }
        public string computer { get; set; }
        public string user { get; set; }
        public string login { get; set; }
        public string version { get; set; }
        public string windows { get; set; }
        public string ip { get; set; }
        public string sync { get; set; }
        public long first { get; set; }
        public long last { get; set; }
        public string device_id { get; set; }
        public long local_verified { get; set; }
        public string LocalVerified => local_verified > 0 ? DateTimeOffset.FromUnixTimeSeconds(local_verified).LocalDateTime.ToString("dd.MM.yyyy HH:mm") : "–";
        public int starts { get; set; }
        public string Last => DateTimeOffset.FromUnixTimeSeconds(last).LocalDateTime.ToString("dd.MM.yyyy HH:mm");
        public double DaysAgo => (DateTimeOffset.UtcNow - DateTimeOffset.FromUnixTimeSeconds(last)).TotalDays;
    }

    public static async Task<(List<ClientItem> Clients, int LicenseDays)> ClientsAsync()
    {
        var reply = await GetAsync("clients");
        var days = reply.TryGetProperty("license_days", out var d) && d.ValueKind == JsonValueKind.Number ? d.GetInt32() : 30;
        return (reply.GetProperty("clients").Deserialize<List<ClientItem>>() ?? new(), days);
    }

    public static async Task DeleteClientAsync(string id) => await PostAsync("client_delete", new { id });

    /// <summary>Saadab vea NAS-i; ei viska kunagi (vigade logi ei tohi ise tööd segada).</summary>
    public static async Task ReportErrorAsync(object record)
    {
        try
        {
            if (http == null || !Required || User == null) return;
            using var response = await http.PostAsJsonAsync(Api + "?a=error_report", record);
        }
        catch (Exception)
        {
        }
    }

    public static async Task<(List<ErrorItem> Items, List<string> Users)> ErrorsAsync(int days, string user, string query)
    {
        var reply = await GetAsync("errors&days=" + days + "&user=" + Uri.EscapeDataString(user ?? "") + "&q=" + Uri.EscapeDataString(query ?? ""));
        var items = reply.GetProperty("errors").Deserialize<List<ErrorItem>>() ?? new();
        var users = reply.GetProperty("users").Deserialize<List<string>>() ?? new();
        return (items, users);
    }

    /// <summary>Vigade eksport (1.13.65): sama filter mis tabelis, kirjed koos üksikasjade ja logiga (kuni 300), loetav JSON.</summary>
    public static async Task<string> ExportErrorsAsync(int days, string user, string query)
    {
        var reply = await GetAsync("errors&full=1&days=" + days + "&user=" + Uri.EscapeDataString(user ?? "") + "&q=" + Uri.EscapeDataString(query ?? ""));
        var export = new
        {
            exported = DateTime.Now.ToString("yyyy-MM-dd HH:mm"),
            days,
            user = user ?? "",
            query = query ?? "",
            errors = reply.GetProperty("errors")
        };
        return JsonSerializer.Serialize(export, new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        });
    }

    public static async Task<ErrorItem> ErrorAsync(string id) =>
        (await GetAsync("error_get&id=" + Uri.EscapeDataString(id))).GetProperty("error").Deserialize<ErrorItem>();

    /// <summary>1.39.0: valitud kirjed korraga. Tagastab, mitu kustutati.</summary>
    public static async Task<int> DeleteErrorsAsync(IEnumerable<string> ids) => (await PostAsync("errors_delete", new { ids = ids.ToList() })).GetProperty("count").GetInt32();

    /// <summary>Haldus → Ettepanekud (1.13.54): Painutuse "Edasta…" sõnumid, mis on märgitud parandusettepanekuks.</summary>
    public static async Task<List<ShareItem>> SuggestionsAsync() =>
        (await GetAsync("suggestions")).GetProperty("suggestions").Deserialize<List<ShareItem>>() ?? new();

    public static async Task SuggestionDoneAsync(string id, bool done, string note) =>
        await PostAsync("suggestion_done", new { id, done, note = note ?? "" });

    /// <summary>1.39.0: ettepanekud halduse loendist ära (vestlusse jääb sõnum alles).</summary>
    public static async Task<int> DeleteSuggestionsAsync(IEnumerable<string> ids) => (await PostAsync("suggestion_delete", new { ids = ids.ToList() })).GetProperty("count").GetInt32();

    public sealed class ShareItem
    {
        public string id { get; set; }
        public long time { get; set; }
        public SharePerson from { get; set; }
        public SharePerson to { get; set; }
        public string title { get; set; }
        public string question { get; set; }
        public string version { get; set; }
        public string computer { get; set; }
        public bool done { get; set; }
        public string done_note { get; set; }
        public List<ShareFile> files { get; set; }
        public string When => DateTimeOffset.FromUnixTimeSeconds(time).ToLocalTime().ToString("dd.MM.yyyy HH:mm");
    }

    public sealed class SharePerson
    {
        public string email { get; set; }
        public string name { get; set; }
    }

    public sealed class ShareFile
    {
        public int n { get; set; }
        public string name { get; set; }
        public long size { get; set; }
    }

    /// <summary>NAS-i üles laaditud Windowsi programm (kasutaja soov 19.12.2026); null, kui programmi NAS-is ei ole.</summary>
    public sealed class ReleaseInfo
    {
        public string version { get; set; } = "";
        public long size { get; set; }
        public string sha { get; set; } = "";
        public long time { get; set; }
        public string SizeText => (size / 1048576.0).ToString("0", System.Globalization.CultureInfo.InvariantCulture) + " MB";
        public string TimeText => time <= 0 ? "" : DateTimeOffset.FromUnixTimeSeconds(time).ToLocalTime().ToString("dd.MM.yyyy HH:mm");
    }

    /// <summary>Loeb pingist (sisselogimist ei ole vaja); NAS-i vea korral null.</summary>
    /// <param name="calculator">true = kalkulaatori pakk (Calculaator.zip), false = Lehemeister.exe.</param>
    public static async Task<ReleaseInfo> ReleaseAsync(bool calculator = false)
    {
        if (http == null) return null;
        try
        {
            var reply = await GetAsync("ping");
            return reply.TryGetProperty(calculator ? "calculator" : "release", out var release) && release.ValueKind == JsonValueKind.Object ? release.Deserialize<ReleaseInfo>() : null;
        }
        catch (Exception ex) when (ex is AuthException || ex is HttpRequestException || ex is JsonException || ex is NotSupportedException || ex is TaskCanceledException)
        {
            return null;
        }
    }

    /// <summary>1.13.33: programmifailide kaust NAS-i jagatud kaustas Lehemeister (tühi = paketi andmekaust). usable = false: NAS ei luba sinna kirjutada.</summary>
    public sealed class ReleaseFolder
    {
        public string folder { get; set; } = "";
        public string active { get; set; } = "";
        public bool usable { get; set; } = true;
        /// <summary>1.33.0: kausta kopeeritud, veel kasutusele võtmata Lehemeister.exe versioon.</summary>
        public string found { get; set; } = "";
        /// <summary>Leitud versioon läheb NAS-is ise kasutusse (false: ootab omaniku nuppu).</summary>
        public bool coming { get; set; }
        public string found_folder { get; set; } = "";
        /// <summary>1.39.0: kausta pandud uuem programm läheb ise kasutusse.</summary>
        public bool auto { get; set; } = true;
        public string problem { get; set; } = "";
        /// <summary>1.39.0: kõik kaustad, kust NAS uut programmi otsib.</summary>
        public List<WatchedFolder> folders { get; set; } = new();
    }

    public sealed class WatchedFolder
    {
        public string folder { get; set; } = "";
        /// <summary>Paketi enda andmekaust.</summary>
        public bool own { get; set; }
        public bool ok { get; set; }
        /// <summary>Miks kaustas olevat faili ei saa kasutada (poolik, lugemisõigus puudub).</summary>
        public string note { get; set; } = "";
        public string version { get; set; } = "";
    }

    public static async Task<ReleaseFolder> SetReleaseAutoAsync(bool on) => (await PostAsync("release_auto_set", new { on })).Deserialize<ReleaseFolder>() ?? new ReleaseFolder();

    public static async Task<ReleaseFolder> ReleaseFolderAsync() => (await GetAsync("release_folder")).Deserialize<ReleaseFolder>() ?? new ReleaseFolder();

    public static async Task<ReleaseFolder> SetReleaseFolderAsync(string folder) =>
        (await PostAsync("release_folder_set", new { folder = folder ?? "" })).Deserialize<ReleaseFolder>() ?? new ReleaseFolder();

    /// <summary>1.33.0: kausta kopeeritud Lehemeister.exe võetakse kasutusele.</summary>
    public static async Task AdoptReleaseAsync() => await PostAsync("release_adopt", null);

    public static async Task DeleteReleaseAsync(bool calculator = false) => await PostAsync(calculator ? "calc_delete" : "release_delete", null);

    public static async Task<Settings> SettingsAsync()
    {
        var reply = await GetAsync("settings");
        return new Settings
        {
            smtp = reply.GetProperty("smtp").Deserialize<SmtpSettings>() ?? new(),
            allow_remote = reply.GetProperty("allow_remote").ValueKind == JsonValueKind.True,
            login_pin = Bool(reply, "login_pin"),
            public_download = Bool(reply, "public_download"),
            public_url = reply.GetProperty("public_url").GetString() ?? "",
            detected_url = reply.GetProperty("detected_url").GetString() ?? "",
            hidden = reply.TryGetProperty("hidden", out var hidden) ? hidden.Deserialize<List<string>>() ?? new() : new(),
            update_folder = reply.TryGetProperty("update_folder", out var folder) ? folder.GetString() ?? "" : "",
            owner = Bool(reply, "owner"),
            owner_key = Bool(reply, "owner_key"),
        };
    }

    /// <summary>Tühi parool = jääb endine.</summary>
    public static async Task SaveSettingsAsync(Settings settings)
    {
        await PostAsync("settings_save", new
        {
            smtp = new
            {
                settings.smtp.host, settings.smtp.port, settings.smtp.security, settings.smtp.user, settings.smtp.password,
                settings.smtp.from_email, settings.smtp.from_name,
            },
            settings.allow_remote,
            settings.login_pin,
            settings.public_download,
            settings.public_url,
            settings.hidden,
            known = Features.Select(f => f.Key).ToList(),
            settings.update_folder,
        });
        await RefreshAsync();
    }

    /// <summary>1.31.0: varu-NAS (varu.php). role: "" = ei ole, "main" = see NAS saadab, "mirror" = see NAS on varu.</summary>
    public sealed class BackupInfo
    {
        public string role { get; set; } = "";
        public string url { get; set; } = "";
        public string key { get; set; } = "";
        public long last_ok { get; set; }
        public string last_error { get; set; } = "";
        public int skipped { get; set; }
        public string release_note { get; set; } = "";
        /// <summary>1.34.0: varu-NAS-i võtmega tõendatud sertifikaat, kui see ei vasta aadressile (IP).</summary>
        public string cert { get; set; } = "";
        /// <summary>1.35.0: mitu varuserveris tehtud muudatust viimati üle tuli ja millal.</summary>
        public int got { get; set; }
        /// <summary>1.39.0: kodune server on peaserver (täisõigused).</summary>
        public bool home_main { get; set; }
        public long got_time { get; set; }
        public string GotWhen => DateTimeOffset.FromUnixTimeSeconds(got_time).LocalDateTime.ToString("dd.MM.yyyy HH:mm");
        public string When => last_ok == 0 ? "veel mitte" : DateTimeOffset.FromUnixTimeSeconds(last_ok).LocalDateTime.ToString("dd.MM.yyyy HH:mm");
    }

    public static async Task<BackupInfo> BackupAsync() => (await GetAsync("backup_state")).Deserialize<BackupInfo>();
    public static async Task<BackupInfo> BackupSetupAsync(string role, string url = "", string key = "") => (await PostAsync("backup_setup", new { role, url, key })).Deserialize<BackupInfo>();
    public static async Task<BackupInfo> BackupHomeMainAsync(bool on) => (await PostAsync("backup_home_main", new { on })).Deserialize<BackupInfo>();
    public static async Task<BackupInfo> BackupPushAsync() => (await PostAsync("backup_push", new { })).Deserialize<BackupInfo>();

    public static async Task<string> TestMailAsync() => (await PostAsync("mail_test", null)).GetProperty("to").GetString();
}

public sealed class AuthException : Exception
{
    public AuthException(string message) : base(message) { }
    /// <summary>1.32.0: NAS küsib e-postile saadetud koodi.</summary>
    public bool PinNeeded { get; init; }
}
