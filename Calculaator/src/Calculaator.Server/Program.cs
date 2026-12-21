using Calculaator.Server;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Data.Sqlite;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

// Hooldusrežiim: administraatori loomine/taastamine käsurealt (vt AdminTool, PAIGALDUS_NAS.md). Võtmeid ega veebiserverit ei käivitata.
if (args.Length > 0 && args[0] == "--create-admin") { Environment.ExitCode = AdminTool.Run(args); return; }
var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = AppContext.BaseDirectory,
    WebRootPath = Path.Combine(AppContext.BaseDirectory, "wwwroot")
});
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = 429;
    options.GlobalLimiter = System.Threading.RateLimiting.PartitionedRateLimiter.Create<HttpContext, string>(context =>
        System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "local", _ => new System.Threading.RateLimiting.FixedWindowRateLimiterOptions
            { PermitLimit = 120, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    options.AddPolicy("login", context => System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "local", _ => new System.Threading.RateLimiting.FixedWindowRateLimiterOptions
        { PermitLimit = 10, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
});
builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 32_000_000);
var app = builder.Build();
// NAS-i pöördproksi (Synology/QNAP/Traefik jne) taga: X-Forwarded-For/-Proto usaldatakse ainult FS_TRUSTED_PROXIES aadressidelt
// (IP või CIDR, komaga eraldatud). Siis on HTTPS-i ja kliendi IP järgi töötavad kontrollid (Basic, veebiseanss, päringupiir) õiged.
var trustedProxies = Environment.GetEnvironmentVariable("FS_TRUSTED_PROXIES");
if (!string.IsNullOrWhiteSpace(trustedProxies))
{
    var forwarded = new ForwardedHeadersOptions { ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto, ForwardLimit = 1 };
    forwarded.KnownNetworks.Clear(); forwarded.KnownProxies.Clear();
    foreach (var entry in trustedProxies.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
    {
        var parts = entry.Split('/');
        if (parts.Length > 2 || !System.Net.IPAddress.TryParse(parts[0], out var address) || (parts.Length == 2 && !int.TryParse(parts[1], out _)))
            throw new InvalidOperationException("FS_TRUSTED_PROXIES: vigane aadress " + entry + " (oodatud proksi IP või CIDR, nt 172.18.0.1).");
        if (parts.Length == 2) forwarded.KnownNetworks.Add(new Microsoft.AspNetCore.HttpOverrides.IPNetwork(address, int.Parse(parts[1])));
        else forwarded.KnownProxies.Add(address);
    }
    app.UseForwardedHeaders(forwarded);
}
app.UseRouting();
app.UseRateLimiter();
var dataDir = Environment.GetEnvironmentVariable("FS_SERVER_DATA")
    ?? Path.Combine(AppContext.BaseDirectory, "Data");
Directory.CreateDirectory(dataDir);
int configuredMemoryGb=FinestSteelCalculator.Infrastructure.Resources.ProcessMemoryBudget.ReadLimitGb(Path.Combine(dataDir,"ConfigStore"));
// Mälupiir kasutab Windowsi tööobjekti; Linuxi konteineris (NAS) piirab mälu Docker (mem_limit).
using var memoryBudget=configuredMemoryGb>0&&OperatingSystem.IsWindows()?FinestSteelCalculator.Infrastructure.Resources.ProcessMemoryBudget.AttachCurrent(configuredMemoryGb):null;
app.Logger.LogInformation("Programmi koondmälupiir: {Limit}",memoryBudget==null?"fikseeritud piirita":$"{memoryBudget.LimitBytes/1024/1024/1024} GB");
var dbPath = Path.Combine(dataDir, "shared.sqlite");
var lttPath = Path.Combine(dataDir, "cutting_parameters.json");
var apiKey = Secret("FS_SERVER_KEY");
var adminKey = Secret("FS_SERVER_ADMIN_KEY");
if (string.IsNullOrWhiteSpace(apiKey) || apiKey.Length < 32)
    throw new InvalidOperationException("FS_SERVER_KEY peab olema vähemalt 32 märki pikk. Serverit ei käivitata ilma võtmeta.");
if (string.IsNullOrWhiteSpace(adminKey) || adminKey.Length < 32 || adminKey == apiKey)
    throw new InvalidOperationException("FS_SERVER_ADMIN_KEY peab olema eraldi vähemalt 32 märki pikk võti.");
var authPath = Path.Combine(dataDir, "server.auth.json");
var account = File.Exists(authPath) ? JsonSerializer.Deserialize<ServerAccount>(File.ReadAllText(authPath)) : null;
var sharedNames = new HashSet<string>(new[] { "cut_time_settings.json", "machines.json", "materials.json", "technologies.json", "cut_time_calibration.json", "human_factor.json", "bysoft_par.json", "trutops_rules.json", "ltt_lst.json" }, StringComparer.Ordinal);
var configDir = Path.Combine(dataDir, "ConfigStore");
Directory.CreateDirectory(configDir);
using (var connection = Open())
{
    using var command = connection.CreateCommand();
    command.CommandText = "PRAGMA journal_mode=WAL; CREATE TABLE IF NOT EXISTS clients(id TEXT PRIMARY KEY, name TEXT NOT NULL COLLATE NOCASE UNIQUE); CREATE TABLE IF NOT EXISTS revisions(key TEXT PRIMARY KEY, number INTEGER NOT NULL); INSERT OR IGNORE INTO revisions(key, number) VALUES('clients', 0);";
    command.ExecuteNonQuery();
    command.CommandText = "CREATE TABLE IF NOT EXISTS configurations(name TEXT PRIMARY KEY, revision INTEGER NOT NULL, json TEXT NOT NULL)";
    command.ExecuteNonQuery();
    foreach (var name in sharedNames)
    {
        var source = Path.Combine(configDir, name);
        if (!File.Exists(source)) continue;
        var json = File.ReadAllText(source);
        using var document = JsonDocument.Parse(json);
        using var seed = connection.CreateCommand();
        seed.CommandText = "INSERT OR IGNORE INTO configurations(name,revision,json) VALUES($name,1,$json)";
        seed.Parameters.AddWithValue("$name", name); seed.Parameters.AddWithValue("$json", json); seed.ExecuteNonQuery();
    }
    var clientsFile = Path.Combine(configDir, "clients.json");
    if (Revision(connection) == 0 && File.Exists(clientsFile))
    {
        var seedClients = JsonSerializer.Deserialize<List<ClientDto>>(File.ReadAllText(clientsFile), new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new();
        using var tx = connection.BeginTransaction();
        foreach (var client in seedClients)
        {
            if (!Guid.TryParse(client.Id, out _) || string.IsNullOrWhiteSpace(client.Name)) continue;
            using var insert = connection.CreateCommand(); insert.Transaction = tx;
            insert.CommandText = "INSERT OR IGNORE INTO clients(id,name) VALUES($id,$name)";
            insert.Parameters.AddWithValue("$id", client.Id); insert.Parameters.AddWithValue("$name", client.Name.Trim()); insert.ExecuteNonQuery();
        }
        using var mark = connection.CreateCommand(); mark.Transaction = tx;
        mark.CommandText = "UPDATE revisions SET number=1 WHERE key='clients'"; mark.ExecuteNonQuery(); tx.Commit();
    }
}

var users = new UserStore(dbPath);
if (account != null) users.Bootstrap(account.Username, account.Salt, account.Hash, account.Iterations);
var webSessions = new WebSessions(users);
var serverLicense = new ServerLicense(dataDir);
app.Logger.LogInformation("Litsents: {Status}",serverLicense.Status().Message);
app.Use(async (context, next) =>
{
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["Referrer-Policy"] = "same-origin";
    context.Response.Headers["Content-Security-Policy"] = "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; connect-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'self'";
    if (context.Request.Path.StartsWithSegments("/api")) context.Response.Headers.CacheControl = "no-store";
    await next();
});
app.UseDefaultFiles();
app.UseStaticFiles();

app.Use(async (context, next) =>
{
    var path = context.Request.Path;
    if (path == "/health") { await next(); return; }
    if (path == "/api/web/login" && HttpMethods.IsPost(context.Request.Method)) { await next(); return; }
    if (path.StartsWithSegments("/api/web"))
    {
        if (!webSessions.Authorize(context))
        { context.Response.StatusCode = webSessions.Find(context) == null ? 401 : 403; return; }
        if(ServerLicense.IsProductionPath(path) && !LicenseAllowed()){context.Response.StatusCode=423;await context.Response.WriteAsJsonAsync(new{error=serverLicense.Status().Message});return;}
        await next(); return;
    }
    // Marsruutija sobitab MapPut lõpp-punkti ka lõpukaldkriipsuga teele ("/api/v1/cutting-parameters/") ja meetodile
    // tõstutundetult, täpne stringivõrdlus siin aga mitte: variant oleks läinud läbi tavalise võtmega. Sellepärast
    // lükatakse lõpukaldkriipsuga, topeltkaldkriipsuga ja tundmatud teed tagasi enne võtmekontrolli ning võtme valik
    // käib segmentide ja HttpMethods järgi; halduri lõpp-punkt kontrollib halduri võtit lisaks ise.
    if (!path.HasValue || path.Value!.EndsWith('/') || path.Value.Contains("//") || !path.StartsWithSegments("/api/v1"))
    { context.Response.StatusCode = 404; return; }
    var supplied = context.Request.Headers["X-FS-Key"].ToString();
    var adminOperation = path.StartsWithSegments("/api/v1/users") ||
        (HttpMethods.IsPut(context.Request.Method) && (path.StartsWithSegments("/api/v1/config") || IsCuttingParametersUpdate(context.Request)));
    var user = PasswordUser(context.Request);
    var keyAdmin = KeyMatches(supplied, adminKey);
    if (user == null && !keyAdmin && !KeyMatches(supplied, apiKey))
    { context.Response.StatusCode = 401; return; }
    context.Items["role"] = user?.Role ?? (keyAdmin ? "admin" : "user");
    if (user != null) context.Items["user"] = user.Username;
    if (adminOperation && context.Items["role"] as string != "admin") { context.Response.StatusCode = 403; return; }
    await next();
});

app.MapGet("/health", () => Results.Ok(new { status = "ok", api = 1, sharedConfiguration = true }));
app.MapGet("/api/v1/clients", () =>
{
    using var conn = Open();
    // Nimekiri ja versiooninumber ühes (lugemis)tehingus: kahe eraldi päringu vahel salvestatud teise kasutaja muudatus
    // annaks vana nimekirja uue numbriga ja järgmine PUT kirjutaks selle muudatuse vaikselt üle.
    using var tx = conn.BeginTransaction(deferred: true);
    using var cmd = conn.CreateCommand(); cmd.Transaction = tx;
    cmd.CommandText = "SELECT id, name FROM clients ORDER BY name";
    var list = new List<ClientDto>();
    using (var reader = cmd.ExecuteReader())
        while (reader.Read()) list.Add(new(reader.GetString(0), reader.GetString(1)));
    var revision = Revision(conn, tx);
    tx.Commit();
    return Results.Ok(new { revision, clients = list });
});
app.MapPut("/api/v1/clients", (ClientUpdate update) =>
{
    if (update.Clients == null || update.Clients.Count > 100000 || update.Clients.Any(c =>
        !Guid.TryParse(c.Id, out _) || string.IsNullOrWhiteSpace(c.Name) || c.Name.Length > 300))
        return Results.BadRequest("Vigased kliendiandmed.");
    if (update.Clients.Select(c => c.Name.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() != update.Clients.Count)
        return Results.BadRequest("Kliendinimed peavad olema unikaalsed.");
    using var conn = Open();
    using var tx = conn.BeginTransaction();
    if (Revision(conn, tx) != update.Revision) return Results.Conflict("Andmed on serveris muutunud. Laadi klientide nimekiri uuesti.");
    using var clear = conn.CreateCommand(); clear.Transaction = tx;
    clear.CommandText = "DELETE FROM clients"; clear.ExecuteNonQuery();
    foreach (var client in update.Clients)
    {
        using var insert = conn.CreateCommand(); insert.Transaction = tx;
        insert.CommandText = "INSERT INTO clients(id,name) VALUES($id,$name)";
        insert.Parameters.AddWithValue("$id", client.Id);
        insert.Parameters.AddWithValue("$name", client.Name.Trim());
        insert.ExecuteNonQuery();
    }
    using var revision = conn.CreateCommand(); revision.Transaction = tx;
    revision.CommandText = "UPDATE revisions SET number=number+1 WHERE key='clients'";
    revision.ExecuteNonQuery(); tx.Commit();
    return Results.Ok(new { revision = update.Revision + 1 });
});

app.MapGet("/api/v1/cutting-parameters", () =>
    File.Exists(lttPath) ? Results.File(lttPath, "application/json") : Results.NotFound());
app.MapPut("/api/v1/cutting-parameters", async (HttpRequest request) =>
{
    // Keskse LTT tabeli asendamine nõuab halduri võtit ka siis, kui päring jõudis siia vahevara jaoks tundmatul kujul.
    if (!PasswordMatches(request) && !KeyMatches(request.Headers["X-FS-Key"].ToString(), adminKey)) return Results.StatusCode(401);
    if (request.ContentLength is > 32_000_000) return Results.StatusCode(413);
    using var buffer = new MemoryStream();
    await request.Body.CopyToAsync(buffer);
    if (buffer.Length > 32_000_000) return Results.StatusCode(413);
    buffer.Position = 0;
    try
    {
        using var json = await JsonDocument.ParseAsync(buffer);
        var root = json.RootElement;
        if (!root.TryGetProperty("columns", out var columns) || columns.ValueKind != JsonValueKind.Array || columns.GetArrayLength() == 0 ||
            !root.TryGetProperty("rows", out var rows) || rows.ValueKind != JsonValueKind.Array || rows.GetArrayLength() == 0)
            return Results.BadRequest("Oodatud on cutting_parameters.json fail veergude ja ridadega.");
    }
    catch (JsonException) { return Results.BadRequest("Vigane JSON."); }
    var tmp = lttPath + ".tmp";
    await File.WriteAllBytesAsync(tmp, buffer.ToArray());
    if (File.Exists(lttPath))
        File.Copy(lttPath, Path.Combine(dataDir, $"cutting_parameters_{DateTime.UtcNow:yyyyMMdd_HHmmss_fff}.bak.json"));
    File.Move(tmp, lttPath, true);
    return Results.Ok(new { bytes = buffer.Length, updatedAt = DateTimeOffset.UtcNow });
});

app.MapGet("/api/v1/config/{name}", (string name) =>
{
    if (!sharedNames.Contains(name)) return Results.NotFound();
    using var conn = Open(); using var cmd = conn.CreateCommand();
    cmd.CommandText = "SELECT revision,json FROM configurations WHERE name=$name";
    cmd.Parameters.AddWithValue("$name", name);
    using var reader = cmd.ExecuteReader();
    return reader.Read() ? Results.Ok(new ConfigUpdate(reader.GetInt64(0), reader.GetString(1))) : Results.NotFound();
});
app.MapPut("/api/v1/config/{name}", (string name, ConfigUpdate update) =>
{
    if (!sharedNames.Contains(name)) return Results.NotFound();
    if (string.IsNullOrWhiteSpace(update.Json) || update.Json.Length > 24_000_000 || update.Revision < 0) return Results.BadRequest();
    try
    {
        using var document = JsonDocument.Parse(update.Json);
        var expected = name is "machines.json" or "technologies.json" ? JsonValueKind.Array : JsonValueKind.Object;
        if (document.RootElement.ValueKind != expected) return Results.BadRequest("Faili andmestruktuur ei vasta tüübile.");
    }
    catch (JsonException) { return Results.BadRequest("Vigane JSON."); }
    using var conn = Open(); using var tx = conn.BeginTransaction();
    using var read = conn.CreateCommand(); read.Transaction = tx;
    read.CommandText = "SELECT revision FROM configurations WHERE name=$name"; read.Parameters.AddWithValue("$name", name);
    var current = Convert.ToInt64(read.ExecuteScalar() ?? 0L);
    if (current != update.Revision) return Results.Conflict("Andmed on muutunud. Laadi serveri andmed uuesti.");
    using var write = conn.CreateCommand(); write.Transaction = tx;
    write.CommandText = "INSERT INTO configurations(name,revision,json) VALUES($name,$revision,$json) ON CONFLICT(name) DO UPDATE SET revision=$revision,json=$json";
    write.Parameters.AddWithValue("$name", name); write.Parameters.AddWithValue("$revision", current + 1); write.Parameters.AddWithValue("$json", update.Json);
    write.ExecuteNonQuery(); tx.Commit();
    return Results.Ok(new { revision = current + 1 });
});

UserStore.Map(app, users, webSessions);
ServerLicense.Map(app, serverLicense, webSessions);
WebEndpoints.Map(app, dataDir, webSessions, users.Authenticate);
// Ühised tööd (.fsp-failid jagatud kaustas) ja kõigi kasutajate pakkumised samas shared.sqlite andmebaasis.
// /api/v1/usage ja /api/v1/suggestions on vahevaras tavakasutaja teed; administraatori õigus kontrollitakse lõpp-punktis (RequestIdentity.IsAdmin).
var projectsDir = Environment.GetEnvironmentVariable("FS_PROJECTS_DIR");
var projects = new ProjectStore(dbPath, string.IsNullOrWhiteSpace(projectsDir) ? Path.Combine(dataDir, "projects") : projectsDir);
app.Logger.LogInformation("Ühiste tööde kaust: {Folder}", projects.Folder);
ProjectStore.Map(app, projects, webSessions);
QuoteStore.Map(app, new QuoteStore(dbPath, ServerTimeZone()), webSessions);
// Kasutusandmed (töölaud saadab, admin vaatab) ja ettepanekud (kõik näevad ja hääletavad) samas shared.sqlite andmebaasis.
var usage = new UsageStore(dbPath, ServerTimeZone());
app.Lifetime.ApplicationStopping.Register(usage.Dispose);
UsageStore.Map(app, usage, webSessions);
SuggestionStore.Map(app, new SuggestionStore(dbPath,
    int.TryParse(Environment.GetEnvironmentVariable("FS_SUGGESTIONS_PER_HOUR"), out var suggestionsPerHour) ? suggestionsPerHour : SuggestionStore.DefaultPerHour), webSessions);
// Jüri 10.11: jäägiladu (tabel remnants) – töölaud salvestab nestingu lehe jäägi lattu ja kasutab seda järgmises nestingus; veebis vaade „Jäägiladu”.
RemnantStore.Map(app, new RemnantStore(dbPath), webSessions);

app.Run();

// Võti keskkonnamuutujast või Dockeri saladusena failist (FS_SERVER_KEY_FILE=/run/secrets/...).
static string? Secret(string name)
{
    var file = Environment.GetEnvironmentVariable(name + "_FILE");
    return string.IsNullOrWhiteSpace(file) ? Environment.GetEnvironmentVariable(name) : File.ReadAllText(file).Trim();
}
// Pakkumisnumbri kuupäev ja kellaaeg: FS_TIMEZONE (vaikimisi Europe/Tallinn), et konteineri UTC-kell ei nihutaks numbreid.
static TimeZoneInfo ServerTimeZone()
{
    var id = Environment.GetEnvironmentVariable("FS_TIMEZONE");
    try { return TimeZoneInfo.FindSystemTimeZoneById(string.IsNullOrWhiteSpace(id) ? "Europe/Tallinn" : id.Trim()); }
    catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException) { return TimeZoneInfo.Local; }
}
bool LicenseAllowed() => !FinestSteelCalculator.Infrastructure.Licensing.LicenseStore.Enforced || serverLicense.Status().Valid;

bool PasswordMatches(HttpRequest request) => PasswordUser(request)?.Role == "admin";
UserView? PasswordUser(HttpRequest request)
{
    if (!WebSessions.IsSecureConnection(request.HttpContext)) return null;
    var header = request.Headers.Authorization.ToString();
    if (!header.StartsWith("Basic ", StringComparison.OrdinalIgnoreCase) || header.Length > 2048) return null;
    try { var credentials = Encoding.UTF8.GetString(Convert.FromBase64String(header[6..])); var split = credentials.IndexOf(':');
        return split < 0 ? null : users.Authenticate(credentials[..split], credentials[(split+1)..]); }
    catch (FormatException) { return null; }
}

// Võtmete võrdlus konstantse ajaga; pikkuste erinevus on samuti mittevaste.
bool KeyMatches(string supplied, string required)
{
    var a = Encoding.UTF8.GetBytes(supplied);
    var b = Encoding.UTF8.GetBytes(required);
    return a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a, b);
}
// PUT lõikeparameetrite teele samade reeglitega, millega marsruutija sobitab (segmendid, meetod tõstutundetult).
bool IsCuttingParametersUpdate(HttpRequest request) =>
    HttpMethods.IsPut(request.Method) && request.Path.StartsWithSegments("/api/v1/cutting-parameters");
SqliteConnection Open()
{
    var conn = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = dbPath }.ToString());
    conn.Open();
    return conn;
}
long Revision(SqliteConnection conn, SqliteTransaction? tx = null)
{
    using var cmd = conn.CreateCommand(); cmd.Transaction = tx;
    cmd.CommandText = "SELECT number FROM revisions WHERE key='clients'";
    return Convert.ToInt64(cmd.ExecuteScalar());
}
record ClientDto(string Id, string Name);
record ClientUpdate(long Revision, List<ClientDto> Clients);

record ConfigUpdate(long Revision, string Json);
record ServerAccount(string Username, string Salt, string Hash, int Iterations);
