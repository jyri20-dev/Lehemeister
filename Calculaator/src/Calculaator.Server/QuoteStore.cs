using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
namespace Calculaator.Server;

public sealed record QuoteItem(string Id, string QuoteNumber, string ClientName, string MachineId, string MaterialKey, string Status,
    double TotalEur, double TotalKg, double TotalMin, string Author, string CreatedAt, string ModifiedBy, string ModifiedAt, long Revision, string? ProjectId);
public sealed record QuoteDetail(string Id, string QuoteNumber, string ClientName, string MachineId, string MaterialKey, string Status,
    double TotalEur, double TotalKg, double TotalMin, string Author, string CreatedAt, string ModifiedBy, string ModifiedAt, long Revision, string? ProjectId,
    string RowsJson, string Notes, double? MachineMin, double? HumanMin, double? JobMin, string? TimeBreakdownJson, string? CutTimeModel);
public sealed record QuoteSave(string? QuoteNumber, string? ClientName, string? MachineId, string? MaterialKey, string? Status, string? RowsJson,
    double TotalEur, double TotalKg, double TotalMin, string? Notes, double? MachineMin, double? HumanMin, double? JobMin,
    string? TimeBreakdownJson, string? CutTimeModel, string? ProjectId, long Revision);

// Kõigi kasutajate pakkumised serveri andmebaasis (shared.sqlite, tabel quotes). Staatused ja numbrivorming nagu töölaual
// (QuoteRepository.StatusLabel, GenerateQuoteNumber: FSC-yyMMdd-HHmm).
public sealed class QuoteStore
{
    public static readonly string[] Statuses = { "draft", "sent", "accepted", "rejected" };
    public const int MaxRowsJsonChars = 16 * 1024 * 1024;
    public const long MaxRequestBytes = 48_000_000; // rowsJson JSON-stringina (paomärgid) + muud väljad
    const string ListColumns = "id,quote_number,client_name,machine_id,material_key,status,total_eur,total_kg,total_min,author,created_at,modified_by,modified_at,revision,project_id";
    readonly string _db;
    readonly TimeZoneInfo _zone;
    public sealed record Outcome(int Status, object? Body);

    public QuoteStore(string db, TimeZoneInfo zone)
    {
        _db = db; _zone = zone;
        using var c = Open(); using var q = c.CreateCommand();
        q.CommandText = "CREATE TABLE IF NOT EXISTS quotes(id TEXT PRIMARY KEY,quote_number TEXT NOT NULL,client_name TEXT NOT NULL DEFAULT '',machine_id TEXT NOT NULL DEFAULT ''," +
            "material_key TEXT NOT NULL DEFAULT '',status TEXT NOT NULL DEFAULT 'draft',rows_json TEXT NOT NULL DEFAULT '[]',total_eur REAL NOT NULL DEFAULT 0,total_kg REAL NOT NULL DEFAULT 0," +
            "total_min REAL NOT NULL DEFAULT 0,notes TEXT NOT NULL DEFAULT '',machine_min REAL,human_min REAL,job_min REAL,time_breakdown_json TEXT,cut_time_model TEXT,project_id TEXT," +
            "author TEXT NOT NULL,created_at TEXT NOT NULL,modified_by TEXT NOT NULL,modified_at TEXT NOT NULL,revision INTEGER NOT NULL);" +
            "CREATE INDEX IF NOT EXISTS idx_quotes_modified ON quotes(modified_at DESC); CREATE INDEX IF NOT EXISTS idx_quotes_number ON quotes(quote_number);" +
            "CREATE INDEX IF NOT EXISTS idx_quotes_status ON quotes(status); CREATE TABLE IF NOT EXISTS revisions(key TEXT PRIMARY KEY, number INTEGER NOT NULL);";
        q.ExecuteNonQuery();
    }
    SqliteConnection Open() { var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = _db }.ToString()); c.Open(); return c; }
    static QuoteItem ReadItem(SqliteDataReader r) => new(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetString(5),
        r.GetDouble(6), r.GetDouble(7), r.GetDouble(8), r.GetString(9), r.GetString(10), r.GetString(11), r.GetString(12), r.GetInt64(13), r.IsDBNull(14) ? null : r.GetString(14));
    static QuoteItem? FindItem(SqliteConnection c, SqliteTransaction? tx, string id)
    {
        using var q = c.CreateCommand(); q.Transaction = tx;
        q.CommandText = $"SELECT {ListColumns} FROM quotes WHERE id=$id"; q.Parameters.AddWithValue("$id", id);
        using var r = q.ExecuteReader(); return r.Read() ? ReadItem(r) : null;
    }

    public Outcome List(string? search, string? status, string? from, string? to)
    {
        status = (status ?? "").Trim();
        if (status.Length > 0 && !Statuses.Contains(status)) return Bad("Tundmatu staatus. Lubatud: " + string.Join(", ", Statuses) + ".");
        if (!Bound(from, false, out var fromIso) || !Bound(to, true, out var toIso)) return Bad("Kuupäev peab olema kujul AAAA-KK-PP või ISO 8601.");
        var text = (search ?? "").Trim(); if (text.Length > 200) return Bad("Otsing on liiga pikk.");
        using var c = Open(); using var q = c.CreateCommand();
        var where = new List<string>();
        if (status.Length > 0) { where.Add("status=$status"); q.Parameters.AddWithValue("$status", status); }
        if (fromIso != null) { where.Add("created_at>=$from"); q.Parameters.AddWithValue("$from", fromIso); }
        if (toIso != null) { where.Add("created_at<$to"); q.Parameters.AddWithValue("$to", toIso); }
        q.CommandText = $"SELECT {ListColumns},notes FROM quotes" + (where.Count > 0 ? " WHERE " + string.Join(" AND ", where) : "") + " ORDER BY modified_at DESC, quote_number DESC";
        var list = new List<QuoteItem>();
        using var r = q.ExecuteReader();
        while (r.Read())
        {
            var item = ReadItem(r);
            // Tõstutundetu otsing ka täpitähtedega (SQLite LIKE/lower tunneb ainult ASCII-d), seega C#-is.
            if (text.Length == 0 || item.QuoteNumber.Contains(text, StringComparison.OrdinalIgnoreCase) ||
                item.ClientName.Contains(text, StringComparison.OrdinalIgnoreCase) || r.GetString(15).Contains(text, StringComparison.OrdinalIgnoreCase))
                list.Add(item);
        }
        return new(200, list);
    }

    public QuoteDetail? Get(string id)
    {
        using var c = Open(); using var q = c.CreateCommand();
        q.CommandText = $"SELECT {ListColumns},rows_json,notes,machine_min,human_min,job_min,time_breakdown_json,cut_time_model FROM quotes WHERE id=$id";
        q.Parameters.AddWithValue("$id", id);
        using var r = q.ExecuteReader(); if (!r.Read()) return null;
        var i = ReadItem(r);
        double? N(int o) => r.IsDBNull(o) ? null : r.GetDouble(o);
        return new(i.Id, i.QuoteNumber, i.ClientName, i.MachineId, i.MaterialKey, i.Status, i.TotalEur, i.TotalKg, i.TotalMin, i.Author, i.CreatedAt,
            i.ModifiedBy, i.ModifiedAt, i.Revision, i.ProjectId, r.GetString(15), r.GetString(16), N(17), N(18), N(19),
            r.IsDBNull(20) ? null : r.GetString(20), r.IsDBNull(21) ? null : r.GetString(21));
    }

    public Outcome Save(string id, string user, QuoteSave s)
    {
        if (!RequestIdentity.Text(s.QuoteNumber, 1, 100, false, out var number)) return Bad("Pakkumise number peab olema 1–100 märki ja ilma juhtmärkideta.");
        if (!RequestIdentity.Text(s.ClientName, 0, 300, false, out var client)) return Bad("Kliendi nimi on liiga pikk või sisaldab juhtmärke.");
        if (!RequestIdentity.Text(s.MachineId, 0, 200, false, out var machine) || !RequestIdentity.Text(s.MaterialKey, 0, 200, false, out var material))
            return Bad("Masina või materjali tunnus on liiga pikk või sisaldab juhtmärke.");
        var status = string.IsNullOrWhiteSpace(s.Status) ? "draft" : s.Status.Trim();
        if (!Statuses.Contains(status)) return Bad("Tundmatu staatus. Lubatud: " + string.Join(", ", Statuses) + ".");
        if (!RequestIdentity.Text(s.Notes, 0, 20000, true, out var notes)) return Bad("Märkused on liiga pikad (kuni 20 000 märki).");
        if (!RequestIdentity.Text(s.CutTimeModel, 0, 50, false, out var model)) return Bad("Vigane lõikeaja mudel.");
        var rows = s.RowsJson ?? "";
        if (rows.Length == 0 || rows.Length > MaxRowsJsonChars || !IsJson(rows)) return Bad("rowsJson peab olema korrektne JSON (kuni 16 MB).");
        var breakdown = string.IsNullOrWhiteSpace(s.TimeBreakdownJson) ? null : s.TimeBreakdownJson;
        if (breakdown != null && (breakdown.Length > 1_000_000 || !IsJson(breakdown))) return Bad("timeBreakdownJson peab olema korrektne JSON (kuni 1 MB).");
        if (!Finite(s.TotalEur) || !Finite(s.TotalKg) || !Finite(s.TotalMin) || !Finite(s.MachineMin) || !Finite(s.HumanMin) || !Finite(s.JobMin))
            return Bad("Summad ja ajad peavad olema lõplikud arvud.");
        string? project = null;
        if (!string.IsNullOrWhiteSpace(s.ProjectId)) { if (!RequestIdentity.TryId(s.ProjectId, out var p)) return Bad("projectId peab olema GUID."); project = p; }
        if (s.Revision < 0) return Bad("Vigane versiooninumber.");

        using var c = Open(); using var tx = c.BeginTransaction();
        var current = FindItem(c, tx, id);
        if (current == null && s.Revision != 0) return new(404, new { error = "Seda pakkumist serveris enam ei ole (võib-olla kustutati). Salvesta uuena." });
        if (current != null && current.Revision != s.Revision) return new(409, current);
        var now = RequestIdentity.UtcNow(); var revision = (current?.Revision ?? 0) + 1;
        using var q = c.CreateCommand(); q.Transaction = tx;
        q.CommandText = current == null
            ? "INSERT INTO quotes(id,quote_number,client_name,machine_id,material_key,status,rows_json,total_eur,total_kg,total_min,notes,machine_min,human_min,job_min,time_breakdown_json,cut_time_model,project_id,author,created_at,modified_by,modified_at,revision) " +
              "VALUES($id,$number,$client,$machine,$material,$status,$rows,$eur,$kg,$min,$notes,$mmin,$hmin,$jmin,$breakdown,$model,$project,$user,$now,$user,$now,$revision)"
            : "UPDATE quotes SET quote_number=$number,client_name=$client,machine_id=$machine,material_key=$material,status=$status,rows_json=$rows,total_eur=$eur,total_kg=$kg,total_min=$min," +
              "notes=$notes,machine_min=$mmin,human_min=$hmin,job_min=$jmin,time_breakdown_json=$breakdown,cut_time_model=$model,project_id=$project,modified_by=$user,modified_at=$now,revision=$revision WHERE id=$id";
        q.Parameters.AddWithValue("$id", id); q.Parameters.AddWithValue("$number", number); q.Parameters.AddWithValue("$client", client);
        q.Parameters.AddWithValue("$machine", machine); q.Parameters.AddWithValue("$material", material); q.Parameters.AddWithValue("$status", status);
        q.Parameters.AddWithValue("$rows", rows); q.Parameters.AddWithValue("$eur", s.TotalEur); q.Parameters.AddWithValue("$kg", s.TotalKg);
        q.Parameters.AddWithValue("$min", s.TotalMin); q.Parameters.AddWithValue("$notes", notes);
        q.Parameters.AddWithValue("$mmin", (object?)s.MachineMin ?? DBNull.Value); q.Parameters.AddWithValue("$hmin", (object?)s.HumanMin ?? DBNull.Value);
        q.Parameters.AddWithValue("$jmin", (object?)s.JobMin ?? DBNull.Value); q.Parameters.AddWithValue("$breakdown", (object?)breakdown ?? DBNull.Value);
        q.Parameters.AddWithValue("$model", model.Length == 0 ? (object)DBNull.Value : model); q.Parameters.AddWithValue("$project", (object?)project ?? DBNull.Value);
        q.Parameters.AddWithValue("$user", user); q.Parameters.AddWithValue("$now", now); q.Parameters.AddWithValue("$revision", revision);
        q.ExecuteNonQuery(); tx.Commit();
        return new(200, new { id, revision });
    }

    // Järgmine number: töölaua vorming FSC-yyMMdd-HHmm (kohalik aeg), kuid serveri päevaloendur hoiab numbrid unikaalsena:
    // kui sama minuti või hilisem number on juba antud/olemas, võetakse järgmine vaba (…-1431 → …-1432).
    public string NextNumber()
    {
        var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, _zone);
        var day = local.ToString("yyMMdd", CultureInfo.InvariantCulture); var prefix = "FSC-" + day + "-";
        using var c = Open(); using var tx = c.BeginTransaction();
        using var q = c.CreateCommand(); q.Transaction = tx;
        q.CommandText = "SELECT number FROM revisions WHERE key=$key"; q.Parameters.AddWithValue("$key", "quote-number:" + day);
        var last = q.ExecuteScalar() is { } value ? Convert.ToInt64(value) : -1;
        q.CommandText = "SELECT quote_number FROM quotes WHERE substr(quote_number,1,11)=$prefix"; q.Parameters.AddWithValue("$prefix", prefix);
        using (var r = q.ExecuteReader())
            while (r.Read()) if (long.TryParse(r.GetString(0)[prefix.Length..], NumberStyles.None, CultureInfo.InvariantCulture, out var used)) last = Math.Max(last, used);
        var next = Math.Max(local.Hour * 100 + local.Minute, last + 1);
        q.CommandText = "INSERT INTO revisions(key,number) VALUES($key,$next) ON CONFLICT(key) DO UPDATE SET number=$next"; q.Parameters.AddWithValue("$next", next);
        q.ExecuteNonQuery(); tx.Commit();
        return prefix + next.ToString("D4", CultureInfo.InvariantCulture);
    }

    public Outcome Delete(string id)
    {
        using var c = Open(); using var q = c.CreateCommand();
        q.CommandText = "DELETE FROM quotes WHERE id=$id"; q.Parameters.AddWithValue("$id", id);
        return q.ExecuteNonQuery() == 0 ? new(404, new { error = "Pakkumist ei leitud." }) : new(200, new { });
    }

    // Kuupäev (AAAA-KK-PP, serveri ajavööndi päev) või täielik ISO aeg. Lõpp on kuupäeva puhul kaasav (järgmise päeva alguseni).
    bool Bound(string? text, bool end, out string? iso)
    {
        iso = null; text = text?.Trim(); if (string.IsNullOrEmpty(text)) return true;
        if (DateTime.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            var start = DateTime.SpecifyKind(end ? date.AddDays(1) : date, DateTimeKind.Unspecified);
            iso = RequestIdentity.Iso(TimeZoneInfo.ConvertTimeToUtc(start, _zone)); return true;
        }
        if (DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var moment))
        { iso = RequestIdentity.Iso(moment.UtcDateTime.AddMilliseconds(end ? 1 : 0)); return true; }
        return false;
    }
    static bool IsJson(string text) { try { using var _ = JsonDocument.Parse(text); return true; } catch (JsonException) { return false; } }
    static bool Finite(double? value) => value is not double v || double.IsFinite(v);
    static Outcome Bad(string message) => new(400, new { error = message });

    public static void Map(WebApplication app, QuoteStore store, WebSessions sessions)
    {
        static IResult Send(Outcome o) => o.Status == 200 ? Results.Ok(o.Body) : Results.Json(o.Body, statusCode: o.Status);
        static IResult BadId() => RequestIdentity.Error(400, "Pakkumise tunnus peab olema GUID.");
        foreach (var prefix in new[] { "/api/web", "/api/v1" })
        {
            var root = prefix + "/quotes";
            app.MapGet(root, (string? search, string? status, string? from, string? to) => Send(store.List(search, status, from, to)));
            app.MapPost(root + "/next-number", () => Results.Ok(new { quoteNumber = store.NextNumber() }));
            app.MapGet(root + "/{id}", (string id) =>
            {
                if (!RequestIdentity.TryId(id, out id)) return BadId();
                return store.Get(id) is { } quote ? Results.Ok(quote) : RequestIdentity.Error(404, "Pakkumist ei leitud.");
            });
            app.MapPut(root + "/{id}", async (string id, HttpContext c) =>
            {
                if (!RequestIdentity.TryId(id, out id)) return BadId();
                var (input, error) = await RequestIdentity.ReadJson<QuoteSave>(c, MaxRequestBytes);
                return error ?? Send(store.Save(id, RequestIdentity.User(c, sessions), input!));
            });
            app.MapDelete(root + "/{id}", (string id, HttpContext c) =>
            {
                if (!RequestIdentity.IsAdmin(c, sessions)) return RequestIdentity.Error(403, "Pakkumisi saab kustutada ainult administraator.");
                return !RequestIdentity.TryId(id, out id) ? BadId() : Send(store.Delete(id));
            });
        }
    }
}
