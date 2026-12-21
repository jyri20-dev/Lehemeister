using System.Text;
using Microsoft.Data.Sqlite;
namespace Calculaator.Server;

public sealed record ProjectLock(string User, string Machine, string Until);
public sealed record ProjectItem(string Id, string Name, string Client, string Summary, string Author, string CreatedAt,
    string ModifiedBy, string ModifiedAt, long Revision, long SizeBytes, ProjectLock? Lock);
public sealed record ProjectSave(string? Name, string? Client, string? Summary, long Revision, string? ContentBase64);
public sealed record ProjectLockRequest(string? Machine);

// Ühised tööd: metaandmed tabelis projects (shared.sqlite), .fsp-failid tavalises kaustas (FS_PROJECTS_DIR), et NAS-i
// administraator saaks kausta jagada ja failid oleks File Stationis/Exploreris näha. Server faili sisu ei tõlgenda.
public sealed class ProjectStore
{
    public const long MaxContentBytes = 64L * 1024 * 1024;
    public const int LockSeconds = 120;
    // base64 + JSON-väljad; Kestreli üldpiiri (32 MB) tõstetakse ainult selle päringu jaoks.
    public const long MaxRequestBytes = (MaxContentBytes + 2) / 3 * 4 + 1_000_000;
    const string Columns = "id,name,client,summary,author,created_at,modified_by,modified_at,revision,size_bytes,lock_user,lock_machine,lock_until,file_name";
    readonly string _db;
    // Faili vahetus + andmebaasi kinnitus (kirjutaja) ja versioon + faili lugemine (lugeja) ei kattu: allalaadimine saab alati
    // faili koos selle versiooniga, mitte poolelioleva salvestuse segu. Ainult see protsess kirjutab kausta.
    readonly ReaderWriterLockSlim _files = new();
    public string Folder { get; }
    public sealed record Outcome(int Status, object? Body);
    sealed record Row(string Id, string Name, string Client, string Summary, string Author, string CreatedAt, string ModifiedBy, string ModifiedAt,
        long Revision, long SizeBytes, string? LockUser, string? LockMachine, string? LockUntil, string FileName)
    {
        public bool LockActive(string now) => LockUser != null && LockUntil != null && string.CompareOrdinal(LockUntil, now) > 0;
        public bool LockedByOther(string user, string now) => LockActive(now) && !string.Equals(LockUser, user, StringComparison.OrdinalIgnoreCase);
        public ProjectItem Item(string now) => new(Id, Name, Client, Summary, Author, CreatedAt, ModifiedBy, ModifiedAt, Revision, SizeBytes,
            LockActive(now) ? new ProjectLock(LockUser!, LockMachine ?? "", LockUntil!) : null);
    }

    public ProjectStore(string db, string folder)
    {
        _db = db; Folder = Path.GetFullPath(folder);
        Directory.CreateDirectory(Folder);
        using var c = Open(); using var q = c.CreateCommand();
        q.CommandText = "CREATE TABLE IF NOT EXISTS projects(id TEXT PRIMARY KEY,name TEXT NOT NULL,client TEXT NOT NULL DEFAULT '',summary TEXT NOT NULL DEFAULT ''," +
            "author TEXT NOT NULL,created_at TEXT NOT NULL,modified_by TEXT NOT NULL,modified_at TEXT NOT NULL,revision INTEGER NOT NULL,size_bytes INTEGER NOT NULL," +
            "file_name TEXT NOT NULL,lock_user TEXT,lock_machine TEXT,lock_until TEXT); CREATE INDEX IF NOT EXISTS idx_projects_modified ON projects(modified_at DESC);";
        q.ExecuteNonQuery();
        // Katkenud salvestuste ajutised failid (nimi algab punktiga) koristatakse käivitusel.
        foreach (var temp in Directory.EnumerateFiles(Folder, ".*.tmp"))
            try { if (File.GetLastWriteTimeUtc(temp) < DateTime.UtcNow.AddHours(-1)) File.Delete(temp); } catch (IOException) { }
    }
    SqliteConnection Open() { var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = _db }.ToString()); c.Open(); return c; }
    static Row? Find(SqliteConnection c, SqliteTransaction? tx, string id)
    {
        using var q = c.CreateCommand(); q.Transaction = tx;
        q.CommandText = $"SELECT {Columns} FROM projects WHERE id=$id"; q.Parameters.AddWithValue("$id", id);
        using var r = q.ExecuteReader(); return r.Read() ? Read(r) : null;
    }
    static Row Read(SqliteDataReader r) => new(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetString(5), r.GetString(6),
        r.GetString(7), r.GetInt64(8), r.GetInt64(9), r.IsDBNull(10) ? null : r.GetString(10), r.IsDBNull(11) ? null : r.GetString(11),
        r.IsDBNull(12) ? null : r.GetString(12), r.GetString(13));

    public List<ProjectItem> List()
    {
        var now = RequestIdentity.UtcNow();
        using var c = Open(); using var q = c.CreateCommand();
        q.CommandText = $"SELECT {Columns} FROM projects ORDER BY modified_at DESC, name";
        using var r = q.ExecuteReader(); var list = new List<ProjectItem>();
        while (r.Read()) list.Add(Read(r).Item(now));
        return list;
    }
    public ProjectItem? Get(string id) { using var c = Open(); return Find(c, null, id)?.Item(RequestIdentity.UtcNow()); }

    // Fail ja selle versiooninumber kokku sobivana (lugemislukk + versiooni kordluskontroll). Puuduv fail, mille rida on alles, loetakse
    // mõne korra uuesti; alles siis 404 (fail kustutati kaustast käsitsi).
    public (byte[] Content, long Revision, string FileName)? ReadFile(string id)
    {
        using var c = Open();
        var missing = 0;
        for (var attempt = 0; attempt < 10; attempt++)
        {
            if (attempt > 0) Thread.Sleep(50);
            _files.EnterReadLock();
            try
            {
                var before = Find(c, null, id); if (before == null) return null;
                var path = Path.Combine(Folder, before.FileName);
                byte[] content;
                try
                {
                    using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    content = new byte[stream.Length]; stream.ReadExactly(content);
                }
                catch (FileNotFoundException) { missing++; continue; }
                catch (DirectoryNotFoundException) { missing++; continue; }
                catch (IOException) { continue; }   // Windowsis võib teine protsess faili hetkeks hoida
                if (Find(c, null, id)?.Revision == before.Revision) return (content, before.Revision, before.FileName);
            }
            finally { _files.ExitReadLock(); }
        }
        if (missing >= 10) return null;
        throw new IOException("Faili ei saanud lugeda, sest seda salvestatakse parasjagu. Proovi uuesti.");
    }

    public Outcome Save(string id, string user, ProjectSave input)
    {
        if (!RequestIdentity.Text(input.Name, 1, 200, false, out var name)) return Bad("Nimi peab olema 1–200 märki ja ilma juhtmärkideta.");
        if (!RequestIdentity.Text(input.Client, 0, 300, false, out var client)) return Bad("Kliendi nimi on liiga pikk või sisaldab juhtmärke.");
        if (!RequestIdentity.Text(input.Summary, 0, 2000, true, out var summary)) return Bad("Kokkuvõte on liiga pikk (kuni 2000 märki).");
        if (input.Revision < 0) return Bad("Vigane versiooninumber.");
        var encoded = input.ContentBase64 ?? "";
        if (encoded.Length == 0 || encoded.Length > (MaxContentBytes + 2) / 3 * 4) return Bad("Projektifail on tühi või suurem kui 64 MB.");
        byte[] content;
        try { content = Convert.FromBase64String(encoded); } catch (FormatException) { return Bad("Projektifaili sisu ei ole korrektne base64."); }
        if (content.Length == 0 || content.Length > MaxContentBytes) return Bad("Projektifail on tühi või suurem kui 64 MB.");

        // Sisu kirjutatakse enne andmebaasi kirjutuslukku ajutisse faili; tehingus tehakse ainult kontrollid ja ümbernimetamised.
        var temp = Path.Combine(Folder, "." + id + "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { stream.Write(content); stream.Flush(true); }
            using var c = Open(); using var tx = c.BeginTransaction(); // BEGIN IMMEDIATE: üks kirjutaja korraga
            var now = RequestIdentity.UtcNow();
            var row = Find(c, tx, id);
            if (row != null && row.LockedByOther(user, now)) return new(423, row.Item(now));
            if (row == null && input.Revision != 0) return new(404, new { error = "Seda tööd serveris enam ei ole (võib-olla kustutati). Salvesta uue tööna." });
            if (row != null && row.Revision != input.Revision) return new(409, row.Item(now));
            var fileName = FileNameFor(c, tx, id, name, row?.FileName);
            var target = Path.Combine(Folder, fileName);
            var oldPath = row == null ? null : Path.Combine(Folder, row.FileName);
            var renamed = oldPath != null && !string.Equals(oldPath, target, StringComparison.Ordinal);
            var revision = (row?.Revision ?? 0) + 1;
            using var write = c.CreateCommand(); write.Transaction = tx;
            write.CommandText = row == null
                ? "INSERT INTO projects(id,name,client,summary,author,created_at,modified_by,modified_at,revision,size_bytes,file_name) VALUES($id,$name,$client,$summary,$user,$now,$user,$now,$revision,$size,$file)"
                : "UPDATE projects SET name=$name,client=$client,summary=$summary,modified_by=$user,modified_at=$now,revision=$revision,size_bytes=$size,file_name=$file WHERE id=$id";
            write.Parameters.AddWithValue("$id", id); write.Parameters.AddWithValue("$name", name); write.Parameters.AddWithValue("$client", client);
            write.Parameters.AddWithValue("$summary", summary); write.Parameters.AddWithValue("$user", user); write.Parameters.AddWithValue("$now", now);
            write.Parameters.AddWithValue("$revision", revision); write.Parameters.AddWithValue("$size", content.LongLength); write.Parameters.AddWithValue("$file", fileName);
            // Eelmine versioon jääb alles ühe .bak-failina (uue nime juurde, kui töö nimi muutus) – koopiana, nii et vana fail on kogu aeg olemas.
            var hadOld = oldPath != null && File.Exists(oldPath);
            if (hadOld) CopyOver(oldPath!, target + ".bak");
            _files.EnterWriteLock();
            var moved = false;
            try
            {
                Move(temp, target);   // üks ümbernimetamine samas kaustas: lugeja näeb kas vana või uut faili, mitte puuduvat
                moved = true;
                write.ExecuteNonQuery(); tx.Commit();
            }
            catch
            {
                // Andmebaas jääb vana faili juurde: sama nime korral taastatakse vana sisu, uue nime korral eemaldatakse uus fail
                // (vana fail on alles). Andmebaas ei viita kunagi puuduvale failile.
                if (moved)
                    try
                    {
                        if (hadOld && !renamed) CopyOver(target + ".bak", target);
                        else { File.Delete(target); if (renamed) File.Delete(target + ".bak"); }
                    }
                    catch (Exception restore) when (restore is IOException or UnauthorizedAccessException) { }
                throw;
            }
            finally { _files.ExitWriteLock(); }
            if (renamed)
            {
                try { File.Delete(oldPath!); } catch (IOException) { }
                try { if (File.Exists(oldPath + ".bak")) File.Delete(oldPath + ".bak"); } catch (IOException) { }
            }
            return new(200, new { id, revision });
        }
        finally { try { if (File.Exists(temp)) File.Delete(temp); } catch (IOException) { } }
    }

    public Outcome Lock(string id, string user, string machine)
    {
        using var c = Open(); using var tx = c.BeginTransaction();
        var now = DateTime.UtcNow; var nowText = RequestIdentity.Iso(now);
        var row = Find(c, tx, id);
        if (row == null) return new(404, new { error = "Tööd ei leitud." });
        if (row.LockedByOther(user, nowText)) return new(423, row.Item(nowText));
        using var q = c.CreateCommand(); q.Transaction = tx;
        q.CommandText = "UPDATE projects SET lock_user=$user,lock_machine=$machine,lock_until=$until WHERE id=$id";
        q.Parameters.AddWithValue("$user", user); q.Parameters.AddWithValue("$machine", machine);
        q.Parameters.AddWithValue("$until", RequestIdentity.Iso(now.AddSeconds(LockSeconds))); q.Parameters.AddWithValue("$id", id);
        q.ExecuteNonQuery();
        var item = Find(c, tx, id)!.Item(nowText); tx.Commit();
        return new(200, item);
    }

    public Outcome Unlock(string id, string user, bool admin)
    {
        using var c = Open(); using var tx = c.BeginTransaction();
        var now = RequestIdentity.UtcNow();
        var row = Find(c, tx, id);
        if (row == null || row.LockUser == null) return new(200, new { });
        // Aegunud lukku võib igaüks koristada; kehtivat ainult hoidja ise või administraator.
        if (row.LockedByOther(user, now) && !admin) return new(403, new { error = "Lukku saab vabastada ainult selle hoidja (" + row.LockUser + ") või administraator." });
        using var q = c.CreateCommand(); q.Transaction = tx;
        q.CommandText = "UPDATE projects SET lock_user=NULL,lock_machine=NULL,lock_until=NULL WHERE id=$id"; q.Parameters.AddWithValue("$id", id);
        q.ExecuteNonQuery(); tx.Commit();
        return new(200, new { });
    }

    // Kustutamine ei hävita faili: see liigub koos .bak-iga alamkausta _kustutatud ajatempliga.
    public Outcome Delete(string id)
    {
        using var c = Open(); using var tx = c.BeginTransaction();
        var row = Find(c, tx, id);
        if (row == null) return new(404, new { error = "Tööd ei leitud." });
        _files.EnterWriteLock();
        try { return DeleteLocked(c, tx, id, row); }
        finally { _files.ExitWriteLock(); }
    }

    Outcome DeleteLocked(SqliteConnection c, SqliteTransaction tx, string id, Row row)
    {
        var trash = Path.Combine(Folder, "_kustutatud"); Directory.CreateDirectory(trash);
        var stamp = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss", System.Globalization.CultureInfo.InvariantCulture);
        var source = Path.Combine(Folder, row.FileName);
        var baseName = Path.GetFileNameWithoutExtension(row.FileName) + "__" + stamp;
        if (File.Exists(source)) Move(source, Unique(Path.Combine(trash, baseName + ".fsp")));
        if (File.Exists(source + ".bak")) Move(source + ".bak", Unique(Path.Combine(trash, baseName + ".fsp.bak")));
        using var q = c.CreateCommand(); q.Transaction = tx;
        q.CommandText = "DELETE FROM projects WHERE id=$id"; q.Parameters.AddWithValue("$id", id); q.ExecuteNonQuery();
        tx.Commit();
        return new(200, new { });
    }

    // Failinimi: puhastatud töö nimi + "__" + id 8 esimest märki + ".fsp". Kokkupõrkel (teine töö või võõras fail) pikem id.
    string FileNameFor(SqliteConnection c, SqliteTransaction tx, string id, string name, string? current)
    {
        var compact = id.Replace("-", "");
        foreach (var candidate in new[] { SafeName(name) + "__" + compact[..8] + ".fsp", SafeName(name) + "__" + compact + ".fsp" })
        {
            if (string.Equals(candidate, current, StringComparison.Ordinal)) return candidate;
            using var q = c.CreateCommand(); q.Transaction = tx;
            q.CommandText = "SELECT COUNT(*) FROM projects WHERE file_name=$file COLLATE NOCASE AND id<>$id";
            q.Parameters.AddWithValue("$file", candidate); q.Parameters.AddWithValue("$id", id);
            var path = Path.Combine(Folder, candidate);
            if (Convert.ToInt64(q.ExecuteScalar()) == 0 && !File.Exists(path) && !File.Exists(path + ".bak")) return candidate;
        }
        return SafeName(name) + "__" + compact + "_" + DateTime.UtcNow.ToString("yyyyMMddHHmmssfff", System.Globalization.CultureInfo.InvariantCulture) + ".fsp";
    }

    public static string SafeName(string name)
    {
        var invalid = new HashSet<char>("<>:\"/\\|?*".ToCharArray().Concat(Path.GetInvalidFileNameChars()));
        var builder = new StringBuilder();
        foreach (var ch in name.Normalize(NormalizationForm.FormC))
            builder.Append(char.IsControl(ch) || invalid.Contains(ch) ? '_' : ch);
        var clean = builder.ToString().Trim().Trim('.', ' ');
        while (clean.Contains("__")) clean = clean.Replace("__", "_");
        if (clean.Length > 80) clean = clean[..80].TrimEnd('.', ' ');
        if (clean.Length == 0) clean = "projekt";
        var stem = clean.Split('.')[0].ToUpperInvariant();
        if (stem is "CON" or "PRN" or "AUX" or "NUL" || (stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) && char.IsDigit(stem[3]))) clean = "_" + clean;
        return clean;
    }
    static string Unique(string path)
    {
        if (!File.Exists(path)) return path;
        var dir = Path.GetDirectoryName(path)!; var file = Path.GetFileName(path); var dot = file.IndexOf('.');
        return Path.Combine(dir, file[..dot] + "_" + Guid.NewGuid().ToString("N")[..6] + file[dot..]);
    }
    // Windowsis võib lugeja hetkeks faili hoida; proovime mõne korra uuesti.
    static void Move(string from, string to)
    {
        for (var attempt = 0; ; attempt++)
            try { File.Move(from, to, true); return; }
            catch (IOException) when (attempt < 10) { Thread.Sleep(100); }
    }
    static void CopyOver(string from, string to)
    {
        for (var attempt = 0; ; attempt++)
            try { File.Copy(from, to, true); return; }
            catch (IOException) when (attempt < 10) { Thread.Sleep(100); }
    }
    static Outcome Bad(string message) => new(400, new { error = message });

    public static void Map(WebApplication app, ProjectStore store, WebSessions sessions)
    {
        static IResult Send(Outcome o) => o.Status == 200 ? Results.Ok(o.Body) : Results.Json(o.Body, statusCode: o.Status);
        static IResult BadId() => RequestIdentity.Error(400, "Töö tunnus peab olema GUID.");
        var log = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Projects");
        // Kausta vead (õigused, täis ketas, Windowsi faililukk) selge veateatena; faili sisu ega paroole ei logita.
        IResult Guard(Func<IResult> action)
        {
            try { return action(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { log.LogError(ex, "Ühiste tööde kausta toiming ebaõnnestus"); return RequestIdentity.Error(500, "Ühiste tööde kausta ei saanud lugeda või kirjutada. Kontrolli NAS-i kausta õigusi ja vaba ruumi."); }
        }
        foreach (var prefix in new[] { "/api/web", "/api/v1" })
        {
            // Autentimine ja CSRF on juba Program.cs vahevaras (mõlemal eesliitel); siin ainult rollid ja sisu.
            var root = prefix + "/projects";
            app.MapGet(root, () => Results.Ok(store.List()));
            app.MapGet(root + "/{id}/file", (string id, HttpContext c) =>
            {
                if (!RequestIdentity.TryId(id, out id)) return BadId();
                return Guard(() =>
                {
                    var file = store.ReadFile(id);
                    if (file == null) return RequestIdentity.Error(404, "Tööd ei leitud.");
                    c.Response.Headers["X-Revision"] = file.Value.Revision.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    return Results.File(file.Value.Content, "application/octet-stream", file.Value.FileName);
                });
            });
            app.MapPut(root + "/{id}", async (string id, HttpContext c) =>
            {
                if (!RequestIdentity.TryId(id, out id)) return BadId();
                var (input, error) = await RequestIdentity.ReadJson<ProjectSave>(c, MaxRequestBytes);
                if (error != null) return error;
                return Guard(() => Send(store.Save(id, RequestIdentity.User(c, sessions), input!)));
            });
            app.MapPost(root + "/{id}/lock", async (string id, HttpContext c) =>
            {
                if (!RequestIdentity.TryId(id, out id)) return BadId();
                var (input, error) = await RequestIdentity.ReadJson<ProjectLockRequest>(c, 64 * 1024, allowEmpty: true);
                if (error != null) return error;
                if (!RequestIdentity.Text(input?.Machine, 0, 100, false, out var machine)) machine = "";
                return Send(store.Lock(id, RequestIdentity.User(c, sessions), machine));
            });
            app.MapPost(root + "/{id}/unlock", (string id, HttpContext c) =>
                !RequestIdentity.TryId(id, out id) ? BadId() : Send(store.Unlock(id, RequestIdentity.User(c, sessions), RequestIdentity.IsAdmin(c, sessions))));
            app.MapDelete(root + "/{id}", (string id, HttpContext c) =>
            {
                if (!RequestIdentity.IsAdmin(c, sessions)) return RequestIdentity.Error(403, "Töid saab kustutada ainult administraator.");
                if (!RequestIdentity.TryId(id, out id)) return BadId();
                return Guard(() =>
                {
                    var outcome = store.Delete(id);
                    if (outcome.Status == 200) log.LogInformation("Töö {Id} kustutati (kasutaja {User})", id, RequestIdentity.User(c, sessions));
                    return Send(outcome);
                });
            });
        }
    }
}
