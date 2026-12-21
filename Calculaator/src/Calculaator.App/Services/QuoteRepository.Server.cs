using FinestSteelCalculator.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using System.Globalization;
using System.Text.Json;

namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>Serverirežiimi väljad: serveri id, versioon, autor, saatmata muudatus, seotud ühine töö. Kohalikus režiimis vaikeväärtused.</summary>
public partial class QuoteRecord
{
    /// <summary>Serveri id (guid); tühi = ainult kohalik pakkumine.</summary>
    public string ServerId { get; set; } = "";
    public long Revision { get; set; }
    public string Author { get; set; } = "";
    public string ModifiedBy { get; set; } = "";
    /// <summary>false = salvestatud selles arvutis, serverisse veel saatmata.</summary>
    public bool Synced { get; set; } = true;
    /// <summary>Seotud ühise töö id (api/v1/projects); null = pole.</summary>
    public string? ProjectId { get; set; }
    /// <summary>false = serveri loendi kirje, read alles laadimata (valimisel laaditakse).</summary>
    public bool RowsLoaded { get; set; } = true;
    /// <summary>Number anti selles arvutis (server polnud kättesaadav); esimesel saatmisel küsitakse serverist uus.</summary>
    internal bool LocalNumber { get; set; }
    /// <summary>Kohalike muudatuste loendur saatmise ajal tehtud muudatuse äratundmiseks (<see cref="QuoteRepository.CompletePush"/>).</summary>
    internal long EditSeq { get; set; }

    public string RowsCountText => RowsLoaded ? Rows.Count.ToString(CultureInfo.InvariantCulture) : "…";
    public string AuthorText => Synced ? Author : (Author.Length > 0 ? Author + " · " : "") + "saatmata";
}

/// <summary>Kohalik vahemälu serveri pakkumistele: tabel <c>quote_server_links</c> seob kohaliku quote_id serveri id ja versiooniga
/// (eraldi tabel – <c>quotes</c> skeem jääb samaks). Luuakse esimesel serverirežiimi kasutusel (CREATE TABLE IF NOT EXISTS).</summary>
public partial class QuoteRepository
{
    private const string LinkColumns = @"SELECT q.*, l.server_id AS link_server_id, l.revision AS link_revision, l.synced AS link_synced,
       l.author AS link_author, l.modified_by AS link_modified_by, l.project_id AS link_project_id,
       l.local_number AS link_local_number, l.edit_seq AS link_edit_seq";
    private const string LinkSelect = LinkColumns + " FROM quotes q JOIN quote_server_links l ON l.quote_id = q.quote_id";
    /// <summary>Kõik kohalikud pakkumised; serveriga seotutel on serveri id ja saatmata olek (<see cref="LoadAll"/>).</summary>
    private const string LinkLeftSelect = LinkColumns + " FROM quotes q LEFT JOIN quote_server_links l ON l.quote_id = q.quote_id";
    private bool _linkSchemaChecked;

    private SqliteConnection OpenWithLinks()
    {
        var conn = Open();
        EnsureLinks(conn, create: true);
        return conn;
    }

    /// <summary>Seosetabel olemas (create = loob puudumisel) ja uued veerud lisatud. false = tabelit pole (kohalik režiim, create = false).
    /// local_number = number anti selles arvutis (server polnud kättesaadav); edit_seq kasvab igal kohalikul muudatusel.</summary>
    private bool EnsureLinks(SqliteConnection conn, bool create)
    {
        using var cmd = conn.CreateCommand();
        if (create)
        {
            cmd.CommandText = @"CREATE TABLE IF NOT EXISTS quote_server_links (
    quote_id     INTEGER PRIMARY KEY,
    server_id    TEXT NOT NULL UNIQUE,
    revision     INTEGER NOT NULL DEFAULT 0,
    synced       INTEGER NOT NULL DEFAULT 0,
    author       TEXT NOT NULL DEFAULT '',
    modified_by  TEXT NOT NULL DEFAULT '',
    project_id   TEXT,
    local_number INTEGER NOT NULL DEFAULT 0,
    edit_seq     INTEGER NOT NULL DEFAULT 0
);";
            cmd.ExecuteNonQuery();
        }
        else
        {
            cmd.CommandText = "SELECT 1 FROM sqlite_master WHERE type='table' AND name='quote_server_links';";
            if (cmd.ExecuteScalar() == null) return false;
        }
        if (_linkSchemaChecked) return true;
        // Varasem versioon lõi tabeli ilma local_number / edit_seq veergudeta.
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        cmd.CommandText = "PRAGMA table_info(quote_server_links);";
        using (var reader = cmd.ExecuteReader())
            while (reader.Read()) existing.Add(reader.GetString(1));
        foreach (var column in new[] { "local_number", "edit_seq" })
        {
            if (existing.Contains(column)) continue;
            cmd.CommandText = $"ALTER TABLE quote_server_links ADD COLUMN {column} INTEGER NOT NULL DEFAULT 0;";
            cmd.ExecuteNonQuery();
        }
        _linkSchemaChecked = true;
        return true;
    }

    /// <summary>Kohalik muudatus (staatus, märkused) serveriga seotud pakkumisel: seos „saatmata”, et see saadetaks ja serveri koopia
    /// ei kirjutaks seda üle. Kehtib igas vaates (ka „Selle arvuti andmebaas” ja server maas).</summary>
    private void TouchLink(SqliteConnection conn, int quoteId)
    {
        if (!EnsureLinks(conn, create: false)) return;
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE quote_server_links SET synced = 0, edit_seq = edit_seq + 1 WHERE quote_id = $qid;";
        cmd.Parameters.AddWithValue("$qid", quoteId);
        cmd.ExecuteNonQuery();
    }

    /// <summary>Kustutatud pakkumise seos (ilma selleta jääks orb, mis vahemällu kirjutades ei leiaks rida).</summary>
    private void RemoveLink(SqliteConnection conn, int quoteId)
    {
        if (!EnsureLinks(conn, create: false)) return;
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM quote_server_links WHERE quote_id = $qid;";
        cmd.Parameters.AddWithValue("$qid", quoteId);
        cmd.ExecuteNonQuery();
    }

    /// <summary>Kõik serveriga seotud kohalikud pakkumised (vahemälu ja saatmata).</summary>
    public List<QuoteRecord> LoadServerCache()
    {
        using var conn = OpenWithLinks();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = LinkSelect + " ORDER BY q.created_at DESC;";
        return ReadLinked(cmd);
    }

    public QuoteRecord? LoadCached(int quoteId)
    {
        using var conn = OpenWithLinks();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = LinkSelect + " WHERE q.quote_id = $qid;";
        cmd.Parameters.AddWithValue("$qid", quoteId);
        return ReadLinked(cmd).FirstOrDefault();
    }

    /// <summary>Seos serveriga. <paramref name="localNumber"/> null = jääb endiseks; edit_seq jääb alati endiseks.</summary>
    public void SetServerLink(int quoteId, string serverId, long revision, bool synced, string author, string modifiedBy, string? projectId, bool? localNumber = null)
    {
        using var conn = OpenWithLinks();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = @"INSERT OR REPLACE INTO quote_server_links (quote_id, server_id, revision, synced, author, modified_by, project_id, local_number, edit_seq)
VALUES ($qid, $sid, $rev, $syn, $au, $mb, $pid,
    COALESCE($ln, (SELECT local_number FROM quote_server_links WHERE quote_id = $qid), 0),
    COALESCE((SELECT edit_seq FROM quote_server_links WHERE quote_id = $qid), 0));";
        cmd.Parameters.AddWithValue("$qid", quoteId);
        cmd.Parameters.AddWithValue("$sid", serverId);
        cmd.Parameters.AddWithValue("$rev", revision);
        cmd.Parameters.AddWithValue("$syn", synced ? 1 : 0);
        cmd.Parameters.AddWithValue("$au", author ?? "");
        cmd.Parameters.AddWithValue("$mb", modifiedBy ?? "");
        cmd.Parameters.AddWithValue("$pid", string.IsNullOrEmpty(projectId) ? DBNull.Value : projectId);
        cmd.Parameters.AddWithValue("$ln", localNumber is bool ln ? (ln ? 1 : 0) : DBNull.Value);
        cmd.ExecuteNonQuery();
    }

    /// <summary>Saatmine õnnestus: uus versioon; „sünkroonis” ainult siis, kui saatmise ajal kohalikku muudatust ei tulnud
    /// (edit_seq sama). Tagastab, kas pakkumine on nüüd sünkroonis.</summary>
    public bool CompletePush(int quoteId, string serverId, long revision, string author, string modifiedBy, string? projectId, long editSeq)
    {
        using var conn = OpenWithLinks();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = @"UPDATE quote_server_links SET server_id = $sid, revision = $rev, author = $au, modified_by = $mb, project_id = $pid,
    local_number = 0, synced = CASE WHEN edit_seq = $seq THEN 1 ELSE 0 END WHERE quote_id = $qid;
SELECT synced FROM quote_server_links WHERE quote_id = $qid;";
        cmd.Parameters.AddWithValue("$qid", quoteId);
        cmd.Parameters.AddWithValue("$sid", serverId);
        cmd.Parameters.AddWithValue("$rev", revision);
        cmd.Parameters.AddWithValue("$au", author ?? "");
        cmd.Parameters.AddWithValue("$mb", modifiedBy ?? "");
        cmd.Parameters.AddWithValue("$pid", string.IsNullOrEmpty(projectId) ? DBNull.Value : projectId);
        cmd.Parameters.AddWithValue("$seq", editSeq);
        return cmd.ExecuteScalar() is long synced && synced != 0;
    }

    /// <summary>Serveri antud number kohaliku (võrguühenduseta antud) numbri asemele.</summary>
    public void SetQuoteNumber(int quoteId, string quoteNumber)
    {
        using var conn = OpenWithLinks();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = @"UPDATE quotes SET quote_number = $qn WHERE quote_id = $qid;
UPDATE quote_server_links SET local_number = 0 WHERE quote_id = $qid;";
        cmd.Parameters.AddWithValue("$qid", quoteId);
        cmd.Parameters.AddWithValue("$qn", quoteNumber);
        cmd.ExecuteNonQuery();
    }

    public void MarkUnsynced(int quoteId)
    {
        using var conn = OpenWithLinks();
        TouchLink(conn, quoteId);
    }

    public void DeleteServerLink(int quoteId)
    {
        using var conn = OpenWithLinks();
        RemoveLink(conn, quoteId);
    }

    /// <summary>Serveri pakkumine kohalikku vahemällu (uus rida või olemasoleva ülekirjutus) ja seos „sünkroonis”. Tagastab quote_id.
    /// Seos ilma kohaliku reata (orb) → uus rida; INSERT OR REPLACE asendab orvu seose.</summary>
    public int CacheFromServer(SharedQuoteDetail d)
    {
        int quoteId;
        using (var conn = OpenWithLinks())
        {
            using var find = conn.CreateCommand();
            find.CommandText = "SELECT quote_id FROM quote_server_links WHERE server_id = $sid;";
            find.Parameters.AddWithValue("$sid", d.Id);
            quoteId = find.ExecuteScalar() is long existing ? (int)existing : 0;

            void AddValues(SqliteCommand cmd)
            {
                cmd.Parameters.AddWithValue("$qn", d.QuoteNumber ?? "");
                cmd.Parameters.AddWithValue("$cn", d.ClientName ?? "");
                cmd.Parameters.AddWithValue("$mi", d.MachineId ?? "");
                cmd.Parameters.AddWithValue("$mk", d.MaterialKey ?? "");
                cmd.Parameters.AddWithValue("$st", string.IsNullOrEmpty(d.Status) ? "draft" : d.Status);
                cmd.Parameters.AddWithValue("$rj", string.IsNullOrWhiteSpace(d.RowsJson) ? "[]" : d.RowsJson);
                cmd.Parameters.AddWithValue("$te", d.TotalEur);
                cmd.Parameters.AddWithValue("$tk", d.TotalKg);
                cmd.Parameters.AddWithValue("$tm", d.TotalMin);
                cmd.Parameters.AddWithValue("$no", d.Notes ?? "");
                cmd.Parameters.AddWithValue("$ca", SqliteTime(d.CreatedAt));
                cmd.Parameters.AddWithValue("$ua", SqliteTime(d.ModifiedAt == default ? d.CreatedAt : d.ModifiedAt));
                cmd.Parameters.AddWithValue("$mmin", (object?)d.MachineMin ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$hmin", (object?)d.HumanMin ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$jmin", (object?)d.JobMin ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$tbj", string.IsNullOrEmpty(d.TimeBreakdownJson) ? DBNull.Value : d.TimeBreakdownJson);
                cmd.Parameters.AddWithValue("$ctm", string.IsNullOrEmpty(d.CutTimeModel) ? DBNull.Value : d.CutTimeModel);
            }

            if (quoteId > 0)
            {
                using var update = conn.CreateCommand();
                update.CommandText = @"UPDATE quotes SET quote_number=$qn, client_name=$cn, machine_id=$mi, material_key=$mk, status=$st, rows_json=$rj,
    total_eur=$te, total_kg=$tk, total_min=$tm, notes=$no, created_at=$ca, updated_at=$ua,
    machine_min=$mmin, human_min=$hmin, job_min=$jmin, time_breakdown_json=$tbj, cut_time_model=$ctm
WHERE quote_id=$qid;";
                update.Parameters.AddWithValue("$qid", quoteId);
                AddValues(update);
                if (update.ExecuteNonQuery() == 0) quoteId = 0;   // kohalik rida kustutatud, seos jäi alles
            }
            if (quoteId == 0)
            {
                using var insert = conn.CreateCommand();
                insert.CommandText = @"INSERT INTO quotes (quote_number, client_name, machine_id, material_key, status, rows_json, total_eur, total_kg, total_min,
    notes, created_at, updated_at, machine_min, human_min, job_min, time_breakdown_json, cut_time_model)
VALUES ($qn, $cn, $mi, $mk, $st, $rj, $te, $tk, $tm, $no, $ca, $ua, $mmin, $hmin, $jmin, $tbj, $ctm) RETURNING quote_id;";
                AddValues(insert);
                quoteId = insert.ExecuteScalar() is long id ? (int)id
                    : throw new InvalidOperationException("Pakkumist ei saanud vahemällu kirjutada.");
            }
        }
        SetServerLink(quoteId, d.Id, d.Revision, true, d.Author, d.ModifiedBy, d.ProjectId, localNumber: false);
        return quoteId;
    }

    /// <summary>Pakkumine serveri PUT-keha kujul (read JSON-ina nagu kohalikus tabelis).</summary>
    public static SharedQuoteUpdate ToServer(QuoteRecord q, long revision) => new(
        q.QuoteNumber, q.ClientName ?? "", q.MachineId ?? "", q.MaterialKey ?? "", string.IsNullOrEmpty(q.Status) ? "draft" : q.Status,
        JsonSerializer.Serialize(q.Rows, _jo), q.TotalEur, q.TotalKg, q.TotalMin, q.Notes ?? "", q.MachineMin, q.HumanMin, q.JobMin,
        string.IsNullOrEmpty(q.TimeBreakdownJson) ? null : q.TimeBreakdownJson, string.IsNullOrEmpty(q.CutTimeModel) ? null : q.CutTimeModel,
        string.IsNullOrEmpty(q.ProjectId) ? null : q.ProjectId, revision);

    /// <summary>Serveri loendi kirje (ridadeta: <see cref="QuoteRecord.RowsLoaded"/> = false).</summary>
    public static QuoteRecord FromServer(SharedQuoteInfo s) => new()
    {
        ServerId = s.Id,
        QuoteNumber = s.QuoteNumber ?? "",
        ClientName = s.ClientName ?? "",
        MachineId = s.MachineId ?? "",
        MaterialKey = s.MaterialKey ?? "",
        Status = string.IsNullOrEmpty(s.Status) ? "draft" : s.Status,
        TotalEur = s.TotalEur,
        TotalKg = s.TotalKg,
        TotalMin = s.TotalMin,
        CreatedAt = SqliteTime(s.CreatedAt),
        UpdatedAt = SqliteTime(s.ModifiedAt),
        Revision = s.Revision,
        Author = s.Author ?? "",
        ModifiedBy = s.ModifiedBy ?? "",
        ProjectId = s.ProjectId,
        RowsLoaded = false,
    };

    /// <summary>Aeg kohaliku tabeli kujul (nagu datetime('now'): UTC „yyyy-MM-dd HH:mm:ss”).</summary>
    private static string SqliteTime(DateTimeOffset time)
        => (time == default ? DateTimeOffset.UtcNow : time).UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    private static List<QuoteRecord> ReadLinked(SqliteCommand cmd)
    {
        using var reader = cmd.ExecuteReader();
        var columns = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < reader.FieldCount; i++) columns.TryAdd(reader.GetName(i), i);
        double? OptionalDouble(string name) => columns.TryGetValue(name, out int i) && !reader.IsDBNull(i) ? reader.GetDouble(i) : null;
        string Text(string name) => columns.TryGetValue(name, out int i) && !reader.IsDBNull(i) ? reader.GetString(i) : "";
        double Number(string name) => columns.TryGetValue(name, out int i) && !reader.IsDBNull(i) ? reader.GetDouble(i) : 0;
        var list = new List<QuoteRecord>();
        while (reader.Read())
        {
            var q = new QuoteRecord
            {
                QuoteId = reader.GetInt32(columns["quote_id"]),
                QuoteNumber = Text("quote_number"),
                ClientName = Text("client_name"),
                MachineId = Text("machine_id"),
                MaterialKey = Text("material_key"),
                Status = Text("status"),
                TotalEur = Number("total_eur"),
                TotalKg = Number("total_kg"),
                TotalMin = Number("total_min"),
                Notes = Text("notes"),
                CreatedAt = Text("created_at"),
                UpdatedAt = Text("updated_at"),
                MachineMin = OptionalDouble("machine_min"),
                HumanMin = OptionalDouble("human_min"),
                JobMin = OptionalDouble("job_min"),
                TimeBreakdownJson = Text("time_breakdown_json"),
                CutTimeModel = Text("cut_time_model"),
                ServerId = Text("link_server_id"),
                Revision = columns.TryGetValue("link_revision", out int r) && !reader.IsDBNull(r) ? reader.GetInt64(r) : 0,
                // Seoseta rida (LEFT JOIN, ainult kohalik pakkumine): pole midagi saata.
                Synced = !columns.TryGetValue("link_synced", out int sy) || reader.IsDBNull(sy) || reader.GetInt64(sy) != 0,
                Author = Text("link_author"),
                ModifiedBy = Text("link_modified_by"),
                ProjectId = Text("link_project_id") is { Length: > 0 } pid ? pid : null,
                LocalNumber = columns.TryGetValue("link_local_number", out int ln) && !reader.IsDBNull(ln) && reader.GetInt64(ln) != 0,
                EditSeq = columns.TryGetValue("link_edit_seq", out int es) && !reader.IsDBNull(es) ? reader.GetInt64(es) : 0,
            };
            string rowsJson = Text("rows_json");
            if (!string.IsNullOrEmpty(rowsJson))
            {
                try { q.Rows = JsonSerializer.Deserialize<List<QuoteRowRecord>>(rowsJson) ?? new(); }
                catch (JsonException) { q.Rows = new(); }
            }
            list.Add(q);
        }
        return list;
    }
}
