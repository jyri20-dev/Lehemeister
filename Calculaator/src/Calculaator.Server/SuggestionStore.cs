using Microsoft.Data.Sqlite;
namespace Calculaator.Server;

public sealed record Suggestion(string Id, long Number, string Title, string Text, string Category, string Status, string Author, string CreatedAt,
    string ModifiedAt, string Page, string AppVersion, long Votes, bool VotedByMe, string AdminReply, string? RepliedBy, string? RepliedAt);
public sealed record SuggestionCreate(string? Id, string? Title, string? Text, string? Category, string? Page, string? AppVersion);
public sealed record SuggestionUpdate(string? Title, string? Text, string? Category, string? Status, string? AdminReply);
public sealed record SuggestionVote(bool? Vote);

// Ettepanekud ja veateated (Abi → Ettepanekud töölaual, „Ettepanekud” veebis): kõik näevad kõiki, igaüks saab hääletada (üks hääl
// kasutaja kohta), autor muudab/kustutab oma ettepanekut, kuni see on „Uus”; administraator muudab staatust ja vastab.
public sealed class SuggestionStore
{
    public static readonly string[] Categories = { "bug", "feature", "ui", "other" };
    public static readonly string[] Statuses = { "new", "planned", "in_progress", "done", "rejected" };
    public const long MaxRequestBytes = 64 * 1024;
    const string Columns = "s.id,s.number,s.title,s.text,s.category,s.status,s.author,s.created_at,s.modified_at,s.page,s.app_version,s.admin_reply,s.replied_by,s.replied_at," +
        "(SELECT COUNT(*) FROM suggestion_votes v WHERE v.suggestion_id=s.id) votes,EXISTS(SELECT 1 FROM suggestion_votes v WHERE v.suggestion_id=s.id AND v.user=$me) mine";
    readonly string _db;
    // Uute ettepanekute piir kasutaja kohta tunnis (FS_SUGGESTIONS_PER_HOUR, vaikimisi 20): üks konto ei saa tabelit täis kirjutada.
    // Mälus (libisev aken): loendab ka hiljem kustutatud ettepanekud; idempotentne korduv saatmine (sama id) ei loe.
    public const int DefaultPerHour = 20;
    readonly int _perHour;
    readonly Dictionary<string, Queue<DateTime>> _recent = new(StringComparer.OrdinalIgnoreCase);
    public sealed record Outcome(int Status, object? Body);

    public SuggestionStore(string db, int perHour = DefaultPerHour)
    {
        _db = db; _perHour = perHour > 0 ? perHour : DefaultPerHour;
        using var c = Open(); using var q = c.CreateCommand();
        q.CommandText = "CREATE TABLE IF NOT EXISTS suggestions(id TEXT PRIMARY KEY,number INTEGER NOT NULL UNIQUE,title TEXT NOT NULL,text TEXT NOT NULL DEFAULT ''," +
            "category TEXT NOT NULL,status TEXT NOT NULL DEFAULT 'new',author TEXT NOT NULL,created_at TEXT NOT NULL,modified_at TEXT NOT NULL,page TEXT NOT NULL DEFAULT ''," +
            "app_version TEXT NOT NULL DEFAULT '',admin_reply TEXT NOT NULL DEFAULT '',replied_by TEXT,replied_at TEXT);" +
            "CREATE TABLE IF NOT EXISTS suggestion_votes(suggestion_id TEXT NOT NULL,user TEXT NOT NULL COLLATE NOCASE,PRIMARY KEY(suggestion_id,user));" +
            "CREATE INDEX IF NOT EXISTS idx_suggestions_status ON suggestions(status); CREATE TABLE IF NOT EXISTS revisions(key TEXT PRIMARY KEY, number INTEGER NOT NULL);";
        q.ExecuteNonQuery();
    }
    SqliteConnection Open() { var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = _db }.ToString()); c.Open(); return c; }
    static Suggestion Read(SqliteDataReader r) => new(r.GetString(0), r.GetInt64(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetString(5), r.GetString(6),
        r.GetString(7), r.GetString(8), r.GetString(9), r.GetString(10), r.GetInt64(14), r.GetInt64(15) != 0, r.GetString(11),
        r.IsDBNull(12) ? null : r.GetString(12), r.IsDBNull(13) ? null : r.GetString(13));
    static Suggestion? Find(SqliteConnection c, SqliteTransaction? tx, string id, string me)
    {
        using var q = c.CreateCommand(); q.Transaction = tx;
        q.CommandText = $"SELECT {Columns} FROM suggestions s WHERE s.id=$id"; q.Parameters.AddWithValue("$id", id); q.Parameters.AddWithValue("$me", me);
        using var r = q.ExecuteReader(); return r.Read() ? Read(r) : null;
    }
    public static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    public static bool IsOpen(string status) => status is "new" or "planned" or "in_progress";
    // Puhas kontroll: pealkiri 3…120 (üks rida), tekst kuni 4000 (mitu rida), kategooria loendist (tühi = „other”).
    public static string? Validate(string? title, string? text, string? category, out string cleanTitle, out string cleanText, out string cleanCategory)
    {
        cleanText = ""; cleanCategory = string.IsNullOrWhiteSpace(category) ? "other" : category.Trim();
        if (!RequestIdentity.Text(title, 3, 120, false, out cleanTitle)) return "Pealkiri peab olema 3–120 märki ja ühel real.";
        if (!RequestIdentity.Text(text, 0, 4000, true, out cleanText)) return "Kirjeldus võib olla kuni 4000 märki.";
        if (!Categories.Contains(cleanCategory)) return "Tundmatu kategooria. Lubatud: " + string.Join(", ", Categories) + ".";
        return null;
    }

    public Outcome List(string me, string? status, bool mine)
    {
        status = (status ?? "").Trim();
        if (status.Length > 0 && !Statuses.Contains(status)) return Bad("Tundmatu staatus. Lubatud: " + string.Join(", ", Statuses) + ".");
        using var c = Open(); using var q = c.CreateCommand();
        var where = new List<string>();
        if (status.Length > 0) { where.Add("s.status=$status"); q.Parameters.AddWithValue("$status", status); }
        if (mine) where.Add("s.author=$me COLLATE NOCASE");
        q.Parameters.AddWithValue("$me", me);
        q.CommandText = $"SELECT {Columns} FROM suggestions s" + (where.Count > 0 ? " WHERE " + string.Join(" AND ", where) : "") +
            " ORDER BY CASE WHEN s.status IN ('new','planned','in_progress') THEN 0 ELSE 1 END, votes DESC, s.created_at DESC, s.number DESC";
        using var r = q.ExecuteReader(); var list = new List<Suggestion>();
        while (r.Read()) list.Add(Read(r));
        return new(200, list);
    }

    public Outcome Create(string user, SuggestionCreate input)
    {
        var id = Guid.NewGuid().ToString("D");
        if (!string.IsNullOrWhiteSpace(input.Id) && !RequestIdentity.TryId(input.Id, out id)) return Bad("Ettepaneku tunnus peab olema GUID.");
        var error = Validate(input.Title, input.Text, input.Category, out var title, out var text, out var category);
        if (error != null) return Bad(error);
        if (!RequestIdentity.Text(input.Page, 0, 60, false, out var page) || !RequestIdentity.Text(input.AppVersion, 0, 32, false, out var version))
            return Bad("Leht (kuni 60 märki) või versioon (kuni 32 märki) on vigane.");
        using var c = Open(); using var tx = c.BeginTransaction();
        // Võrguta salvestatud ettepanek saadetakse hiljem uuesti: sama id ja autor = juba olemas (idempotentne).
        if (Find(c, tx, id, user) is { } existing)
            return Same(existing.Author, user) ? new(200, existing) : new(409, new { error = "Sama tunnusega ettepanek on juba teisel kasutajal." });
        if (!TryReserve(user, DateTime.UtcNow))
            return new(429, new { error = $"Liiga palju uusi ettepanekuid (kuni {_perHour} tunnis). Proovi hiljem uuesti." });
        using var q = c.CreateCommand(); q.Transaction = tx;
        q.CommandText = "SELECT MAX(COALESCE((SELECT number FROM revisions WHERE key='suggestion-number'),0),COALESCE((SELECT MAX(number) FROM suggestions),0))+1";
        var number = Convert.ToInt64(q.ExecuteScalar());
        var now = RequestIdentity.UtcNow();
        q.CommandText = "INSERT INTO revisions(key,number) VALUES('suggestion-number',$number) ON CONFLICT(key) DO UPDATE SET number=$number;" +
            "INSERT INTO suggestions(id,number,title,text,category,status,author,created_at,modified_at,page,app_version) VALUES($id,$number,$title,$text,$category,'new',$user,$now,$now,$page,$version);" +
            "INSERT OR IGNORE INTO suggestion_votes(suggestion_id,user) VALUES($id,$user);";
        q.Parameters.AddWithValue("$number", number); q.Parameters.AddWithValue("$id", id); q.Parameters.AddWithValue("$title", title); q.Parameters.AddWithValue("$text", text);
        q.Parameters.AddWithValue("$category", category); q.Parameters.AddWithValue("$user", user); q.Parameters.AddWithValue("$now", now);
        q.Parameters.AddWithValue("$page", page); q.Parameters.AddWithValue("$version", version);
        q.ExecuteNonQuery();
        var created = Find(c, tx, id, user)!; tx.Commit();
        return new(200, created);
    }

    // Libisev tunniaken: vanemad ajad eemaldatakse; täis aken → false (midagi ei salvestata).
    bool TryReserve(string user, DateTime nowUtc)
    {
        lock (_recent)
        {
            if (!_recent.TryGetValue(user, out var times)) _recent[user] = times = new();
            while (times.Count > 0 && times.Peek() <= nowUtc.AddHours(-1)) times.Dequeue();
            if (times.Count >= _perHour) return false;
            times.Enqueue(nowUtc);
            return true;
        }
    }

    public Outcome Update(string id, string user, bool admin, SuggestionUpdate input)
    {
        using var c = Open(); using var tx = c.BeginTransaction();
        var current = Find(c, tx, id, user);
        if (current == null) return NotFound();
        var author = Same(current.Author, user);
        var title = current.Title; var text = current.Text; var category = current.Category; var status = current.Status; var reply = current.AdminReply;
        var contentChange = input.Title != null || input.Text != null || input.Category != null;
        if (contentChange)
        {
            var error = Validate(input.Title ?? current.Title, input.Text ?? current.Text, input.Category ?? current.Category, out title, out text, out category);
            if (error != null) return Bad(error);
        }
        if (input.Status != null)
        {
            status = input.Status.Trim();
            if (!Statuses.Contains(status)) return Bad("Tundmatu staatus. Lubatud: " + string.Join(", ", Statuses) + ".");
        }
        if (input.AdminReply != null && !RequestIdentity.Text(input.AdminReply, 0, 4000, true, out reply)) return Bad("Vastus võib olla kuni 4000 märki.");
        var contentChanged = title != current.Title || text != current.Text || category != current.Category;
        var replyChanged = reply != current.AdminReply;
        if (!admin)
        {
            // Staatust ja vastust muudab ainult administraator; sisu ainult autor ja ainult staatusega „Uus”.
            if (status != current.Status || replyChanged) return Forbidden("Staatust ja vastust saab muuta ainult administraator.");
            if (contentChanged && !author) return Forbidden("Teise kasutaja ettepanekut saab muuta ainult administraator.");
            if (contentChanged && current.Status != "new") return Forbidden("Ettepanekut saab muuta ainult siis, kui selle staatus on „Uus”.");
        }
        using var q = c.CreateCommand(); q.Transaction = tx;
        q.CommandText = "UPDATE suggestions SET title=$title,text=$text,category=$category,status=$status,admin_reply=$reply,modified_at=$now" +
            (replyChanged ? ",replied_by=$replier,replied_at=$repliedAt" : "") + " WHERE id=$id";
        q.Parameters.AddWithValue("$title", title); q.Parameters.AddWithValue("$text", text); q.Parameters.AddWithValue("$category", category);
        q.Parameters.AddWithValue("$status", status); q.Parameters.AddWithValue("$reply", reply); q.Parameters.AddWithValue("$now", RequestIdentity.UtcNow()); q.Parameters.AddWithValue("$id", id);
        if (replyChanged)
        {
            // Tühjaks tehtud vastusel pole vastajat ega aega.
            q.Parameters.AddWithValue("$replier", reply.Length == 0 ? DBNull.Value : user);
            q.Parameters.AddWithValue("$repliedAt", reply.Length == 0 ? DBNull.Value : RequestIdentity.UtcNow());
        }
        q.ExecuteNonQuery();
        var updated = Find(c, tx, id, user)!; tx.Commit();
        return new(200, updated);
    }

    public Outcome Vote(string id, string user, bool vote)
    {
        using var c = Open(); using var tx = c.BeginTransaction(); using var q = c.CreateCommand(); q.Transaction = tx;
        q.CommandText = "SELECT 1 FROM suggestions WHERE id=$id"; q.Parameters.AddWithValue("$id", id); q.Parameters.AddWithValue("$user", user);
        if (q.ExecuteScalar() == null) return NotFound();
        q.CommandText = vote ? "INSERT OR IGNORE INTO suggestion_votes(suggestion_id,user) VALUES($id,$user)" : "DELETE FROM suggestion_votes WHERE suggestion_id=$id AND user=$user";
        q.ExecuteNonQuery();
        q.CommandText = "SELECT COUNT(*) FROM suggestion_votes WHERE suggestion_id=$id";
        var votes = Convert.ToInt64(q.ExecuteScalar()); tx.Commit();
        return new(200, new { votes, votedByMe = vote });
    }

    public Outcome Delete(string id, string user, bool admin)
    {
        using var c = Open(); using var tx = c.BeginTransaction();
        var current = Find(c, tx, id, user);
        if (current == null) return NotFound();
        if (!admin && !(Same(current.Author, user) && current.Status == "new")) return Forbidden("Ettepanekut saab kustutada autor (kuni staatus on „Uus”) või administraator.");
        using var q = c.CreateCommand(); q.Transaction = tx;
        q.CommandText = "DELETE FROM suggestion_votes WHERE suggestion_id=$id; DELETE FROM suggestions WHERE id=$id;"; q.Parameters.AddWithValue("$id", id);
        q.ExecuteNonQuery(); tx.Commit();
        return new(200, new { });
    }
    static Outcome Bad(string message) => new(400, new { error = message });
    static Outcome NotFound() => new(404, new { error = "Ettepanekut ei leitud (võib-olla kustutati)." });
    static Outcome Forbidden(string message) => new(403, new { error = message });

    public static void Map(WebApplication app, SuggestionStore store, WebSessions sessions)
    {
        static IResult Send(Outcome o) => o.Status == 200 ? Results.Ok(o.Body) : Results.Json(o.Body, statusCode: o.Status);
        static IResult BadId() => RequestIdentity.Error(400, "Ettepaneku tunnus peab olema GUID.");
        foreach (var prefix in new[] { "/api/web", "/api/v1" })
        {
            var root = prefix + "/suggestions";
            app.MapGet(root, (HttpContext c, string? status, string? mine) =>
                Send(store.List(RequestIdentity.User(c, sessions), status, mine is "true" or "1")));
            app.MapPost(root, async (HttpContext c) =>
            {
                var (input, error) = await RequestIdentity.ReadJson<SuggestionCreate>(c, MaxRequestBytes);
                return error ?? Send(store.Create(RequestIdentity.User(c, sessions), input!));
            });
            app.MapPut(root + "/{id}", async (string id, HttpContext c) =>
            {
                if (!RequestIdentity.TryId(id, out id)) return BadId();
                var (input, error) = await RequestIdentity.ReadJson<SuggestionUpdate>(c, MaxRequestBytes);
                return error ?? Send(store.Update(id, RequestIdentity.User(c, sessions), RequestIdentity.IsAdmin(c, sessions), input!));
            });
            app.MapPost(root + "/{id}/vote", async (string id, HttpContext c) =>
            {
                if (!RequestIdentity.TryId(id, out id)) return BadId();
                var (input, error) = await RequestIdentity.ReadJson<SuggestionVote>(c, 1024);
                if (error != null) return error;
                return input!.Vote is bool vote ? Send(store.Vote(id, RequestIdentity.User(c, sessions), vote)) : RequestIdentity.Error(400, "Anna { \"vote\": true } või { \"vote\": false }.");
            });
            app.MapDelete(root + "/{id}", (string id, HttpContext c) =>
                !RequestIdentity.TryId(id, out id) ? BadId() : Send(store.Delete(id, RequestIdentity.User(c, sessions), RequestIdentity.IsAdmin(c, sessions))));
        }
    }
}
