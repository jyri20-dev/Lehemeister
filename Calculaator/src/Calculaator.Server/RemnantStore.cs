using System.Globalization;
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
namespace Calculaator.Server;

public sealed record RemnantInput(string? Id, string? MaterialKey, string? MaterialName, double ThicknessMm, double WidthMm, double HeightMm, double WeightKg,
    string? SourceProject, string? SourceBatch, int SourceSheet, string? SourceKey, string? Location, string? Status);
public sealed record RemnantChangeInput(string? Status, string? Location, string? UsedProject, long? ExpectedRevision = null, string? Job = null);

// Jüri 10.11 (jäägiladu): kõigi töökohtade jäägid samas shared.sqlite andmebaasis (tabel remnants). Number J-0001 … tuleb serveri loendurist
// (revisions 'remnant-number'), autor ja aeg päringust. Kõik sisseloginud näevad ladu, lisavad jääke ning muudavad staatust ja asukohta;
// kustutab ainult administraator (tavaliselt jääk kantakse maha – staatus „maha kantud” –, ajalugu jääb alles).
public sealed class RemnantStore
{
    public const long MaxRequestBytes = 64 * 1024;
    const string Columns = "id,number,material_key,material_name,thickness_mm,width_mm,height_mm,weight_kg,source_project,source_batch,source_sheet,source_key," +
        "author,created_at,status,location,used_project,used_at,modified_by,modified_at,revision,reserved_for";
    readonly string _db;
    public sealed record Outcome(int Status, object? Body);

    public RemnantStore(string db)
    {
        _db = db;
        using var c = Open(); using var q = c.CreateCommand();
        q.CommandText = "CREATE TABLE IF NOT EXISTS remnants(id TEXT PRIMARY KEY,number INTEGER NOT NULL UNIQUE,material_key TEXT NOT NULL DEFAULT ''," +
            "material_name TEXT NOT NULL DEFAULT '',thickness_mm REAL NOT NULL DEFAULT 0,width_mm REAL NOT NULL,height_mm REAL NOT NULL,weight_kg REAL NOT NULL DEFAULT 0," +
            "source_project TEXT NOT NULL DEFAULT '',source_batch TEXT NOT NULL DEFAULT '',source_sheet INTEGER NOT NULL DEFAULT 0,source_key TEXT NOT NULL DEFAULT ''," +
            "author TEXT NOT NULL,created_at TEXT NOT NULL,status TEXT NOT NULL DEFAULT 'laos',location TEXT NOT NULL DEFAULT '',used_project TEXT NOT NULL DEFAULT ''," +
            "used_at TEXT NOT NULL DEFAULT '',modified_by TEXT NOT NULL,modified_at TEXT NOT NULL,revision INTEGER NOT NULL,reserved_for TEXT NOT NULL DEFAULT '');" +
            "CREATE INDEX IF NOT EXISTS idx_remnants_status ON remnants(status); CREATE INDEX IF NOT EXISTS idx_remnants_material ON remnants(material_key,thickness_mm);" +
            "CREATE INDEX IF NOT EXISTS idx_remnants_source ON remnants(source_key); CREATE TABLE IF NOT EXISTS revisions(key TEXT PRIMARY KEY, number INTEGER NOT NULL);";
        q.ExecuteNonQuery();
        // Tabel, mis loodi enne reserveerija veergu (sama haru varasem ehitus): veerg juurde.
        q.CommandText = "SELECT COUNT(*) FROM pragma_table_info('remnants') WHERE name='reserved_for'";
        if (Convert.ToInt64(q.ExecuteScalar()) == 0) { q.CommandText = "ALTER TABLE remnants ADD COLUMN reserved_for TEXT NOT NULL DEFAULT ''"; q.ExecuteNonQuery(); }
    }
    SqliteConnection Open() { var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = _db }.ToString()); c.Open(); return c; }
    static StockRemnant Read(SqliteDataReader r) => new()
    {
        Id = r.GetString(0), Number = StockRemnants.FormatNumber(r.GetInt64(1)), MaterialKey = r.GetString(2), MaterialName = r.GetString(3),
        ThicknessMm = r.GetDouble(4), WidthMm = r.GetDouble(5), HeightMm = r.GetDouble(6), WeightKg = r.GetDouble(7), SourceProject = r.GetString(8),
        SourceBatch = r.GetString(9), SourceSheet = r.GetInt32(10), SourceKey = r.GetString(11), Author = r.GetString(12), CreatedAt = r.GetString(13),
        Status = r.GetString(14), Location = r.GetString(15), UsedProject = r.GetString(16), UsedAt = r.GetString(17), ModifiedBy = r.GetString(18),
        ModifiedAt = r.GetString(19), Revision = r.GetInt64(20), ReservedFor = r.GetString(21),
    };
    static StockRemnant? Find(SqliteConnection c, SqliteTransaction? tx, string id)
    {
        using var q = c.CreateCommand(); q.Transaction = tx;
        q.CommandText = $"SELECT {Columns} FROM remnants WHERE id=$id"; q.Parameters.AddWithValue("$id", id);
        using var r = q.ExecuteReader(); return r.Read() ? Read(r) : null;
    }

    // Filtrid: staatus, materjali võti (tõstutundetult), paksus mm, otsing (number, materjal, asukoht, töö).
    public Outcome List(string? status, string? material, string? thickness, string? search)
    {
        status = (status ?? "").Trim();
        if (status.Length > 0 && !StockRemnantStatus.IsKnown(status)) return Bad("Tundmatu staatus. Lubatud: " + string.Join(", ", StockRemnantStatus.All) + ".");
        double? t = null;
        if (!string.IsNullOrWhiteSpace(thickness))
        {
            if (!double.TryParse(thickness.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) || !double.IsFinite(parsed)) return Bad("Paksus peab olema arv (mm).");
            t = parsed;
        }
        var text = (search ?? "").Trim(); if (text.Length > 200 || (material?.Length ?? 0) > 200) return Bad("Otsing on liiga pikk.");
        using var c = Open(); using var q = c.CreateCommand();
        var where = new List<string>();
        if (status.Length > 0) { where.Add("status=$status"); q.Parameters.AddWithValue("$status", status); }
        if (t != null) { where.Add("abs(thickness_mm-$t)<0.001"); q.Parameters.AddWithValue("$t", t.Value); }
        q.CommandText = $"SELECT {Columns} FROM remnants" + (where.Count > 0 ? " WHERE " + string.Join(" AND ", where) : "") + " ORDER BY number DESC";
        var list = new List<StockRemnant>();
        using var r = q.ExecuteReader();
        while (r.Read())
        {
            var item = Read(r);
            if (!string.IsNullOrWhiteSpace(material) && !string.Equals(item.MaterialKey, material.Trim(), StringComparison.OrdinalIgnoreCase)) continue;
            // Tõstutundetu otsing ka täpitähtedega (SQLite LIKE tunneb ainult ASCII-d), seega C#-is.
            if (text.Length > 0 && !new[] { item.Number, item.MaterialName, item.MaterialKey, item.Location, item.SourceProject, item.UsedProject, item.Author, item.ReservedFor }
                    .Any(v => v.Contains(text, StringComparison.OrdinalIgnoreCase))) continue;
            list.Add(item);
        }
        return new(200, list);
    }

    public Outcome Create(string user, RemnantInput input)
    {
        var id = Guid.NewGuid().ToString("D");
        if (!string.IsNullOrWhiteSpace(input.Id) && !RequestIdentity.TryId(input.Id, out id)) return Bad("Jäägi tunnus peab olema GUID.");
        if (!Clean(input.MaterialKey, 200, out var key) || !Clean(input.MaterialName, 200, out var name) || !Clean(input.SourceProject, 300, out var project)
            || !Clean(input.SourceBatch, 200, out var batch) || !Clean(input.SourceKey, 64, out var source) || !Clean(input.Location, 200, out var location))
            return Bad("Jäägi tekst on liiga pikk või sisaldab juhtmärke.");
        var status = string.IsNullOrWhiteSpace(input.Status) ? StockRemnantStatus.InStock : input.Status.Trim();
        var candidate = new StockRemnant { Id = id, MaterialKey = key, MaterialName = name, ThicknessMm = input.ThicknessMm, WidthMm = input.WidthMm,
            HeightMm = input.HeightMm, WeightKg = input.WeightKg, SourceProject = project, SourceBatch = batch, SourceSheet = Math.Max(0, input.SourceSheet),
            SourceKey = source, Location = location, Status = status };
        if (RemnantRules.Validate(candidate) is { } error) return Bad(error);
        // Pikem külg ees (nagu töölaua Lehe formaatides).
        (candidate.WidthMm, candidate.HeightMm) = (Math.Max(candidate.WidthMm, candidate.HeightMm), Math.Min(candidate.WidthMm, candidate.HeightMm));
        using var c = Open(); using var tx = c.BeginTransaction();
        // Võrguta salvestatud jääk saadetakse hiljem uuesti: sama id ja autor = juba olemas (idempotentne).
        if (Find(c, tx, id) is { } existing)
            return string.Equals(existing.Author, user, StringComparison.OrdinalIgnoreCase) ? new(200, existing) : new(409, new { error = "Sama tunnusega jääk on juba teisel kasutajal." });
        using var q = c.CreateCommand(); q.Transaction = tx;
        q.CommandText = "SELECT MAX(COALESCE((SELECT number FROM revisions WHERE key='remnant-number'),0),COALESCE((SELECT MAX(number) FROM remnants),0))+1";
        var number = Convert.ToInt64(q.ExecuteScalar());
        var now = RequestIdentity.UtcNow();
        q.CommandText = "INSERT INTO revisions(key,number) VALUES('remnant-number',$number) ON CONFLICT(key) DO UPDATE SET number=$number;" +
            "INSERT INTO remnants(id,number,material_key,material_name,thickness_mm,width_mm,height_mm,weight_kg,source_project,source_batch,source_sheet,source_key,author,created_at,status,location,modified_by,modified_at,revision) " +
            "VALUES($id,$number,$key,$name,$t,$w,$h,$kg,$project,$batch,$sheet,$source,$user,$now,$status,$location,$user,$now,1)";
        q.Parameters.AddWithValue("$number", number); q.Parameters.AddWithValue("$id", id); q.Parameters.AddWithValue("$key", key); q.Parameters.AddWithValue("$name", name);
        q.Parameters.AddWithValue("$t", candidate.ThicknessMm); q.Parameters.AddWithValue("$w", candidate.WidthMm); q.Parameters.AddWithValue("$h", candidate.HeightMm);
        q.Parameters.AddWithValue("$kg", candidate.WeightKg); q.Parameters.AddWithValue("$project", project); q.Parameters.AddWithValue("$batch", batch);
        q.Parameters.AddWithValue("$sheet", candidate.SourceSheet); q.Parameters.AddWithValue("$source", source); q.Parameters.AddWithValue("$user", user);
        q.Parameters.AddWithValue("$now", now); q.Parameters.AddWithValue("$status", status); q.Parameters.AddWithValue("$location", location);
        q.ExecuteNonQuery();
        var created = Find(c, tx, id)!; tx.Commit();
        return new(200, created);
    }

    public Outcome Update(string id, string user, RemnantChangeInput input)
    {
        string? location = null, usedProject = null, job = null;
        if (input.Location != null && !Clean(input.Location, 200, out location!)) return Bad("Asukoht võib olla kuni 200 märki ja ühel real.");
        if (input.UsedProject != null && !Clean(input.UsedProject, 300, out usedProject!)) return Bad("Töö nimi võib olla kuni 300 märki ja ühel real.");
        if (input.Job != null && !Clean(input.Job, 300, out job!)) return Bad("Töö tunnus võib olla kuni 300 märki ja ühel real.");
        var change = new StockRemnantChange(input.Status?.Trim(), location, usedProject, input.ExpectedRevision, job);
        if (RemnantRules.Validate(change) is { } error) return Bad(error);
        using var c = Open(); using var tx = c.BeginTransaction();
        var current = Find(c, tx, id);
        if (current == null) return NotFound();
        // Jüri 10.11 (ülevaatus): mitte „viimane kirjutaja võidab” – vana versioon, juba kasutatud jääk või teise töö reserveering = 409 koos kirjega.
        if (StockRemnants.TransitionError(current, change) is { } conflict) return new(409, new { error = conflict, remnant = current });
        RemnantRules.Apply(current, change, user, DateTime.UtcNow);
        using var q = c.CreateCommand(); q.Transaction = tx;
        q.CommandText = "UPDATE remnants SET status=$status,location=$location,used_project=$used,used_at=$usedAt,reserved_for=$reserved,modified_by=$user,modified_at=$now,revision=$revision WHERE id=$id";
        q.Parameters.AddWithValue("$status", current.Status); q.Parameters.AddWithValue("$location", current.Location); q.Parameters.AddWithValue("$used", current.UsedProject);
        q.Parameters.AddWithValue("$usedAt", current.UsedAt); q.Parameters.AddWithValue("$reserved", current.ReservedFor); q.Parameters.AddWithValue("$user", user);
        q.Parameters.AddWithValue("$now", current.ModifiedAt); q.Parameters.AddWithValue("$revision", current.Revision); q.Parameters.AddWithValue("$id", id);
        q.ExecuteNonQuery();
        var updated = Find(c, tx, id)!; tx.Commit();
        return new(200, updated);
    }

    public Outcome Delete(string id)
    {
        using var c = Open(); using var q = c.CreateCommand();
        q.CommandText = "DELETE FROM remnants WHERE id=$id"; q.Parameters.AddWithValue("$id", id);
        return q.ExecuteNonQuery() == 0 ? NotFound() : new(200, new { });
    }

    static bool Clean(string? value, int max, out string clean) => RequestIdentity.Text(value, 0, max, false, out clean);
    static Outcome Bad(string message) => new(400, new { error = message });
    static Outcome NotFound() => new(404, new { error = "Jääki ei leitud (võib-olla kustutati)." });

    public static void Map(WebApplication app, RemnantStore store, WebSessions sessions)
    {
        static IResult Send(Outcome o) => o.Status == 200 ? Results.Ok(o.Body) : Results.Json(o.Body, statusCode: o.Status);
        static IResult BadId() => RequestIdentity.Error(400, "Jäägi tunnus peab olema GUID.");
        foreach (var prefix in new[] { "/api/web", "/api/v1" })
        {
            var root = prefix + "/remnants";
            app.MapGet(root, (string? status, string? material, string? thickness, string? search) => Send(store.List(status, material, thickness, search)));
            app.MapPost(root, async (HttpContext c) =>
            {
                var (input, error) = await RequestIdentity.ReadJson<RemnantInput>(c, MaxRequestBytes);
                return error ?? Send(store.Create(RequestIdentity.User(c, sessions), input!));
            });
            app.MapPut(root + "/{id}", async (string id, HttpContext c) =>
            {
                if (!RequestIdentity.TryId(id, out id)) return BadId();
                var (input, error) = await RequestIdentity.ReadJson<RemnantChangeInput>(c, MaxRequestBytes);
                return error ?? Send(store.Update(id, RequestIdentity.User(c, sessions), input!));
            });
            app.MapDelete(root + "/{id}", (string id, HttpContext c) =>
            {
                if (!RequestIdentity.IsAdmin(c, sessions)) return RequestIdentity.Error(403, "Jääke saab kustutada ainult administraator. Laost läinud jäägi saab maha kanda (staatus „maha kantud”).");
                return !RequestIdentity.TryId(id, out id) ? BadId() : Send(store.Delete(id));
            });
        }
    }
}
