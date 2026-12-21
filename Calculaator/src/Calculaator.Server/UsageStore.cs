using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
namespace Calculaator.Server;

public sealed record UsageEventIn(string? Id, string? At, string? Session, string? Kind, string? Name, string? Page, double? Value, string? Detail);
public sealed record UsageBatch(string? ClientId, string? AppVersion, bool Anonymous, List<UsageEventIn>? Events);
public sealed record UsageRow(string? EventId, string At, string Session, string Kind, string Name, string Page, double? Value, string Detail);

// Programmi kasutusandmed (lehed, nupud, ajamõõdud, vead, käivitused) tabelis usage_events (shared.sqlite), et näha, mida kasutatakse
// ja kus programm on aeglane või vigane. Failinimesid, kliente ega joonise sisu ei koguta: detail on kuni 200 märki ja server
// asendab sealt ka failiteed ja -nimed. Anonüümne kasutaja = "anonüümne", arvuti tunnus jääb tühjaks. Üle 365 päeva vanad kustutatakse.
public sealed class UsageStore : IDisposable
{
    public const string AnonymousUser = "anonüümne";
    public static readonly string[] Kinds = { "page", "action", "timing", "error", "session" };
    public const long MaxRequestBytes = 512 * 1024;
    public const int MaxEvents = 500, RetentionDays = 365, MaxAgeDays = 90;
    readonly string _db;
    readonly TimeZoneInfo _zone;
    readonly Timer _cleanup;
    public sealed record Outcome(int Status, object? Body);

    public UsageStore(string db, TimeZoneInfo zone)
    {
        _db = db; _zone = zone;
        using var c = Open(); using var q = c.CreateCommand();
        // day = serveri ajavööndi kuupäev (FS_TIMEZONE), et päevad ja perioodi piirid vastaksid Eesti kalendrile.
        q.CommandText = "CREATE TABLE IF NOT EXISTS usage_events(id INTEGER PRIMARY KEY,at TEXT NOT NULL,day TEXT NOT NULL,user TEXT NOT NULL,client_id TEXT NOT NULL DEFAULT ''," +
            "app_version TEXT NOT NULL DEFAULT '',session TEXT NOT NULL DEFAULT '',kind TEXT NOT NULL,name TEXT NOT NULL,page TEXT NOT NULL DEFAULT '',value REAL,detail TEXT NOT NULL DEFAULT '');" +
            "CREATE INDEX IF NOT EXISTS idx_usage_at ON usage_events(at); CREATE INDEX IF NOT EXISTS idx_usage_day ON usage_events(day);" +
            "CREATE INDEX IF NOT EXISTS idx_usage_kind ON usage_events(kind,name,day); CREATE INDEX IF NOT EXISTS idx_usage_user ON usage_events(user,day);";
        q.ExecuteNonQuery();
        // event_id = töölaua antud sündmuse tunnus: uuesti saadetud pakk (vastus kadus, sulgemisel katkestatud saatmine) ei loe sama
        // sündmust kaks korda. Vanemas tabelis veergu pole – lisatakse; vanadel ridadel ja tunnuseta sündmustel jääb NULL (UNIQUE lubab mitu NULL-i).
        q.CommandText = "SELECT COUNT(*) FROM pragma_table_info('usage_events') WHERE name='event_id'";
        if (Convert.ToInt64(q.ExecuteScalar()) == 0) { q.CommandText = "ALTER TABLE usage_events ADD COLUMN event_id TEXT"; q.ExecuteNonQuery(); }
        q.CommandText = "CREATE UNIQUE INDEX IF NOT EXISTS idx_usage_event_id ON usage_events(event_id)";
        q.ExecuteNonQuery();
        // Vanade sündmuste kustutamine käivitusel ja seejärel kord ööpäevas. Taimeri lõimes ei tohi erind protsessi peatada:
        // ebaõnnestunud koristus (nt andmebaas hõivatud) proovitakse järgmisel päeval uuesti.
        _cleanup = new Timer(_ => { try { Purge(DateTime.UtcNow); } catch (Exception) { } }, null, TimeSpan.Zero, TimeSpan.FromDays(1));
    }
    public void Dispose() => _cleanup.Dispose();
    SqliteConnection Open() { var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = _db }.ToString()); c.Open(); return c; }
    public string Day(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(utc, _zone).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public int Purge(DateTime nowUtc)
    {
        using var c = Open(); using var q = c.CreateCommand();
        q.CommandText = "DELETE FROM usage_events WHERE at<$cut"; q.Parameters.AddWithValue("$cut", RequestIdentity.Iso(nowUtc.AddDays(-RetentionDays)));
        return q.ExecuteNonQuery();
    }

    // ── Puhas kontroll (ilma andmebaasita, testitav eraldi) ────────────────────
    static readonly Regex FilePath = new(@"(?:[A-Za-z]:[\\/]|\\\\|/(?:home|Users|mnt|volume\d*|data)/)[^\s""'<>|]*", RegexOptions.CultureInvariant);
    static readonly Regex FileName = new(@"[^\s\\/""'<>|:]+\.(?:dxf|dwg|dwf|step|stp|igs|iges|fsp|calculaator|xlsx|xlsm|xls|csv|pdf|json|xml|txt|zip)\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    // Detail: juhtmärgid tühikuks, failiteed ja failinimed asendatakse, kuni 200 märki (pikem kärbitakse, mitte ei salvestata).
    public static string Scrub(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var chars = text.Length > 2000 ? text[..2000] : text;
        var clean = new string(chars.Select(ch => char.IsControl(ch) ? ' ' : ch).ToArray());
        clean = FileName.Replace(FilePath.Replace(clean, "<fail>"), "<fail>").Trim();
        return clean.Length > 200 ? clean[..200].TrimEnd() : clean;
    }
    // Üks sündmus: vigane jäetakse vahele (rejected), mitte kogu päring.
    public static bool TryEvent(UsageEventIn? e, DateTime nowUtc, out UsageRow row)
    {
        row = null!;
        if (e == null || !DateTimeOffset.TryParse(e.At, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at)) return false;
        var utc = at.UtcDateTime;
        if (utc > nowUtc.AddDays(1) || utc < nowUtc.AddDays(-MaxAgeDays)) return false;
        var kind = (e.Kind ?? "").Trim();
        if (!Kinds.Contains(kind)) return false;
        if (!RequestIdentity.Text(e.Name, 1, 120, false, out var name) || !RequestIdentity.Text(e.Page, 0, 60, false, out var page) ||
            !RequestIdentity.Text(e.Session, 0, 64, false, out var session) || !RequestIdentity.Text(e.Id, 0, 64, false, out var eventId)) return false;
        if (kind == "session" && name is not ("start" or "end")) return false;
        double? value = null;
        if (kind is "page" or "timing" or "session" && e.Value is double v)
        {
            if (!double.IsFinite(v) || v < 0 || v > 1e10) return false;
            value = v;
        }
        row = new UsageRow(eventId.Length == 0 ? null : eventId, RequestIdentity.Iso(utc), session, kind, name, page, value, Scrub(e.Detail));
        return true;
    }
    // Lähim järk (nearest-rank): p90 on sorteeritud väärtuste seas kohal ceil(0,9·n), 0-põhine nihe.
    public static long PercentileOffset(long count, double percentile) =>
        count <= 0 ? 0 : Math.Clamp((long)Math.Ceiling(percentile * count) - 1, 0, count - 1);
    // Periood: AAAA-KK-PP, vaikimisi viimased 30 päeva (täna kaasa arvatud); lõpp on kaasav.
    public static bool TryPeriod(string? from, string? to, string today, out string fromDay, out string toDay, out string? error)
    {
        error = null; fromDay = toDay = "";
        static bool Parse(string? text, out DateTime day) => DateTime.TryParseExact(text?.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out day);
        var end = DateTime.ParseExact(today, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (!string.IsNullOrWhiteSpace(to) && !Parse(to, out end)) { error = "Kuupäev peab olema kujul AAAA-KK-PP."; return false; }
        var start = end.AddDays(-29);
        if (!string.IsNullOrWhiteSpace(from) && !Parse(from, out start)) { error = "Kuupäev peab olema kujul AAAA-KK-PP."; return false; }
        if (start > end) { error = "Perioodi algus on pärast lõppu."; return false; }
        if ((end - start).TotalDays > 3660) { error = "Periood võib olla kuni 10 aastat."; return false; }
        fromDay = start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture); toDay = end.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return true;
    }

    // ── Vastuvõtt: kõik sündmused ühes tehingus ──────────────────────────────────
    public Outcome Ingest(string user, UsageBatch batch)
    {
        if (!RequestIdentity.Text(batch.ClientId, 1, 64, false, out var clientId)) return Bad("clientId on kohustuslik (kuni 64 märki, ilma juhtmärkideta).");
        if (!RequestIdentity.Text(batch.AppVersion, 0, 32, false, out var version)) return Bad("appVersion võib olla kuni 32 märki.");
        var events = batch.Events ?? new();
        if (events.Count > MaxEvents) return Bad("Ühes päringus võib olla kuni " + MaxEvents + " sündmust.");
        if (batch.Anonymous) { user = AnonymousUser; clientId = ""; }
        var now = DateTime.UtcNow; var rows = new List<UsageRow>(events.Count);
        foreach (var e in events) if (TryEvent(e, now, out var row)) rows.Add(row);
        if (rows.Count > 0)
        {
            using var c = Open(); using var tx = c.BeginTransaction(); using var q = c.CreateCommand(); q.Transaction = tx;
            // Sama event_id juba olemas (korduv saatmine) → jäetakse vahele, aga loetakse vastuvõetuks: töölaud eemaldab selle järjekorrast.
            q.CommandText = "INSERT OR IGNORE INTO usage_events(event_id,at,day,user,client_id,app_version,session,kind,name,page,value,detail) VALUES($event,$at,$day,$user,$client,$version,$session,$kind,$name,$page,$value,$detail)";
            var at = q.Parameters.Add("$at", SqliteType.Text); var day = q.Parameters.Add("$day", SqliteType.Text); var session = q.Parameters.Add("$session", SqliteType.Text);
            var kind = q.Parameters.Add("$kind", SqliteType.Text); var name = q.Parameters.Add("$name", SqliteType.Text); var page = q.Parameters.Add("$page", SqliteType.Text);
            var value = q.Parameters.Add("$value", SqliteType.Real); var detail = q.Parameters.Add("$detail", SqliteType.Text); var eventId = q.Parameters.Add("$event", SqliteType.Text);
            q.Parameters.AddWithValue("$user", user); q.Parameters.AddWithValue("$client", clientId); q.Parameters.AddWithValue("$version", version);
            foreach (var r in rows)
            {
                at.Value = r.At; day.Value = Day(DateTime.Parse(r.At, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal));
                eventId.Value = (object?)r.EventId ?? DBNull.Value; session.Value = r.Session; kind.Value = r.Kind; name.Value = r.Name; page.Value = r.Page; value.Value = (object?)r.Value ?? DBNull.Value; detail.Value = r.Detail;
                q.ExecuteNonQuery();
            }
            tx.Commit();
        }
        return new(200, new { accepted = rows.Count, rejected = events.Count - rows.Count });
    }

    // ── Kokkuvõte adminile: üks järjestikune läbimine (UsageAggregate), iga loend kuni 50 rida ──
    // Mõõdetud 1 milj. reaga: eraldi GROUP BY päringud (COUNT DISTINCT, indeksi kaudu reale) ~17 s, üks läbimine ~1–2 s.
    public Outcome Summary(string? from, string? to, string? user, string? version)
    {
        if (!TryPeriod(from, to, Day(DateTime.UtcNow), out var fromDay, out var toDay, out var error)) return Bad(error!);
        if (!RequestIdentity.Text(user, 0, 80, false, out var userFilter) || !RequestIdentity.Text(version, 0, 32, false, out var versionFilter)) return Bad("Vigane kasutaja või versiooni filter.");
        using var c = Open(); using var q = c.CreateCommand();
        q.Parameters.AddWithValue("$from", fromDay); q.Parameters.AddWithValue("$to", toDay);
        // Kui periood hõlmab suure osa andmetest, on tabeli järjestikune läbimine kiirem kui päeva-indeksi kaudu ("+day" keelab indeksi).
        q.CommandText = "SELECT (SELECT COUNT(*) FROM usage_events WHERE day>=$from AND day<=$to)*3>(SELECT COUNT(*) FROM usage_events)";
        var day = userFilter.Length == 0 && Convert.ToInt64(q.ExecuteScalar()) != 0 ? "+day" : "day";
        var filter = $"{day}>=$from AND {day}<=$to";
        if (userFilter.Length > 0) { filter += " AND user=$user"; q.Parameters.AddWithValue("$user", userFilter); }
        if (versionFilter.Length > 0) { filter += " AND app_version=$version"; q.Parameters.AddWithValue("$version", versionFilter); }
        var aggregate = new UsageAggregate();
        q.CommandText = "SELECT day,user,session,client_id,app_version,kind,name,page,value,at,CASE WHEN kind='error' THEN detail END FROM usage_events WHERE " + filter;
        using (var r = q.ExecuteReader())
            while (r.Read())
                aggregate.Add(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetString(5), r.GetString(6), r.GetString(7),
                    r.IsDBNull(8) ? null : r.GetDouble(8), r.GetString(9), r.IsDBNull(10) ? "" : r.GetString(10));
        // Kogu ajaloo nupud viimase kasutuspäevaga (kattev indeks kind,name,day).
        q.CommandText = "SELECT name,MAX(day) FROM usage_events WHERE kind='action' GROUP BY name";
        var history = new List<(string Name, string LastDay)>();
        using (var r = q.ExecuteReader()) while (r.Read()) history.Add((r.GetString(0), r.GetString(1)));
        return new(200, aggregate.Result(fromDay, toDay, history));
    }

    public Outcome DeleteBefore(string? before)
    {
        if (!DateTime.TryParseExact(before?.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)) return Bad("Anna kuupäev kujul AAAA-KK-PP (before=…).");
        using var c = Open(); using var q = c.CreateCommand();
        q.CommandText = "DELETE FROM usage_events WHERE day<$before"; q.Parameters.AddWithValue("$before", day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        return new(200, new { deleted = q.ExecuteNonQuery() });
    }
    static Outcome Bad(string message) => new(400, new { error = message });

    public static void Map(WebApplication app, UsageStore store, WebSessions sessions)
    {
        static IResult Send(Outcome o) => o.Status == 200 ? Results.Ok(o.Body) : Results.Json(o.Body, statusCode: o.Status);
        static IResult Forbidden() => RequestIdentity.Error(403, "Kasutusandmeid näeb ainult administraator.");
        // Vastuvõtt ainult töölaualt (/api/v1); veebivaade kasutusandmeid ei saada.
        app.MapPost("/api/v1/usage", async (HttpContext c) =>
        {
            var (batch, error) = await RequestIdentity.ReadJson<UsageBatch>(c, MaxRequestBytes);
            return error ?? Send(store.Ingest(RequestIdentity.User(c, sessions), batch!));
        });
        foreach (var prefix in new[] { "/api/web", "/api/v1" })
        {
            app.MapGet(prefix + "/usage/summary", (HttpContext c, string? from, string? to, string? user, string? version) =>
                RequestIdentity.IsAdmin(c, sessions) ? Send(store.Summary(from, to, user, version)) : Forbidden());
            app.MapDelete(prefix + "/usage", (HttpContext c, string? before) =>
                RequestIdentity.IsAdmin(c, sessions) ? Send(store.DeleteBefore(before)) : Forbidden());
        }
    }
}

// Kokkuvõtte arvutus ridade voost, ilma andmebaasita (testitav eraldi). Võrdlused on tõstutundlikud nagu SQLite'i vaikimisi.
public sealed class UsageAggregate
{
    public const int Limit = 50;
    sealed class Bucket { public long Count; public double Sum; public readonly HashSet<string> Users = new(StringComparer.Ordinal), Sessions = new(StringComparer.Ordinal), Clients = new(StringComparer.Ordinal); public string LastAt = "", Last = ""; }
    long _events;
    readonly Bucket _total = new();
    readonly SortedDictionary<string, Bucket> _days = new(StringComparer.Ordinal);
    readonly Dictionary<string, Bucket> _pages = new(StringComparer.Ordinal), _errors = new(StringComparer.Ordinal), _versions = new(StringComparer.Ordinal), _users = new(StringComparer.Ordinal);
    readonly Dictionary<(string Name, string Page), Bucket> _actions = new();
    readonly Dictionary<string, List<double>> _timings = new(StringComparer.Ordinal);
    static Bucket Get<TKey>(Dictionary<TKey, Bucket> map, TKey key) where TKey : notnull { if (!map.TryGetValue(key, out var b)) map[key] = b = new(); return b; }

    public void Add(string day, string user, string session, string clientId, string version, string kind, string name, string page, double? value, string at, string detail)
    {
        _events++;
        _total.Users.Add(user); if (session.Length > 0) _total.Sessions.Add(session); if (clientId.Length > 0) _total.Clients.Add(clientId);
        if (!_days.TryGetValue(day, out var d)) _days[day] = d = new();
        d.Count++; d.Users.Add(user); if (session.Length > 0) d.Sessions.Add(session);
        var v = Get(_versions, version); v.Users.Add(user); if (clientId.Length > 0) v.Clients.Add(clientId); if (string.CompareOrdinal(at, v.LastAt) > 0) v.LastAt = at;
        var u = Get(_users, user); u.Count++; if (session.Length > 0) u.Sessions.Add(session); if (string.CompareOrdinal(at, u.LastAt) > 0) { u.LastAt = at; u.Last = version; }
        switch (kind)
        {
            case "page": { var p = Get(_pages, name); p.Count++; p.Users.Add(user); p.Sum += value ?? 0; break; }
            case "action": { var a = Get(_actions, (name, page)); a.Count++; a.Users.Add(user); break; }
            case "timing": if (value is double t) { if (!_timings.TryGetValue(name, out var list)) _timings[name] = list = new(); list.Add(t); } break;
            case "error": { var e = Get(_errors, name); e.Count++; e.Users.Add(user); if (string.CompareOrdinal(at, e.LastAt) >= 0) { e.LastAt = at; e.Last = detail; } break; }
        }
    }

    public object Result(string from, string to, IEnumerable<(string Name, string LastDay)> actionHistory)
    {
        static IEnumerable<KeyValuePair<TKey, Bucket>> Top<TKey>(IEnumerable<KeyValuePair<TKey, Bucket>> items, Func<TKey, string> name) where TKey : notnull =>
            items.OrderByDescending(x => x.Value.Count).ThenBy(x => name(x.Key), StringComparer.Ordinal).Take(Limit);
        var used = new HashSet<string>(_actions.Keys.Select(k => k.Name), StringComparer.Ordinal);
        return new
        {
            from, to,
            totals = new { events = _events, users = (long)_total.Users.Count, sessions = (long)_total.Sessions.Count, clients = (long)_total.Clients.Count },
            perDay = _days.Select(x => new { day = x.Key, users = (long)x.Value.Users.Count, sessions = (long)x.Value.Sessions.Count, events = x.Value.Count }).ToList(),
            pages = Top(_pages, k => k).Select(x => new { name = x.Key, count = x.Value.Count, users = (long)x.Value.Users.Count, totalMs = x.Value.Sum }).ToList(),
            actions = Top(_actions, k => k.Name + "\u0000" + k.Page).Select(x => new { name = x.Key.Name, page = x.Key.Page, count = x.Value.Count, users = (long)x.Value.Users.Count }).ToList(),
            timings = _timings.OrderByDescending(x => x.Value.Count).ThenBy(x => x.Key, StringComparer.Ordinal).Take(Limit).Select(x =>
            {
                x.Value.Sort();
                return new { name = x.Key, count = (long)x.Value.Count, avgMs = Math.Round(x.Value.Average(), 1), p90Ms = x.Value[(int)UsageStore.PercentileOffset(x.Value.Count, 0.9)], maxMs = x.Value[^1] };
            }).ToList(),
            errors = Top(_errors, k => k).Select(x => new { name = x.Key, count = x.Value.Count, users = (long)x.Value.Users.Count, lastAt = x.Value.LastAt, lastDetail = x.Value.Last }).ToList(),
            versions = _versions.OrderByDescending(x => x.Value.Clients.Count).ThenByDescending(x => x.Value.Users.Count).ThenByDescending(x => x.Key, StringComparer.Ordinal).Take(Limit)
                .Select(x => new { version = x.Key, clients = (long)x.Value.Clients.Count, users = (long)x.Value.Users.Count, lastAt = x.Value.LastAt }).ToList(),
            users = Top(_users, k => k).Select(x => new { user = x.Key, events = x.Value.Count, sessions = (long)x.Value.Sessions.Count, lastAt = x.Value.LastAt, version = x.Value.Last }).ToList(),
            // Nupud, mida on kogu ajaloos vajutatud, aga valitud perioodil (ja filtritega) mitte kordagi: kõige kauem kasutamata enne.
            unused = actionHistory.Where(h => !used.Contains(h.Name)).OrderBy(h => h.LastDay, StringComparer.Ordinal).ThenBy(h => h.Name, StringComparer.Ordinal).Take(Limit).Select(h => h.Name).ToList()
        };
    }
}
