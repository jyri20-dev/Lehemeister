using System.Text.Json;
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;

namespace FinestSteelCalculator.Infrastructure.Persistence;

/// <summary>
/// Jüri 10.11 (jäägiladu): selle arvuti ladu ilma serverita – fail <c>remnants.json</c> rakenduse andmekaustas
/// ({ "counter": viimane number, "remnants": [...] }). Kirjutus on aatomiline (ajutine fail + asendus) ja ühe protsessi sees järjestatud.
/// </summary>
public sealed class LocalRemnantStore : IRemnantStore
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private readonly string _user;
    public string Path { get; }
    public bool IsShared => false;

    public LocalRemnantStore(string path, string? user = null)
    {
        Path = path;
        _user = string.IsNullOrWhiteSpace(user) ? Environment.UserName : user.Trim();
    }

    private sealed class FileData
    {
        public long Counter { get; set; }
        public List<StockRemnant> Remnants { get; set; } = new();
    }

    /// <summary>Lukk teiste programmide (teine Calculaatori aken, ühine kaust) vastu: lukufail (remnants.json.lock, jääb kausta) avatakse ainuõigusega;
    /// hõivatud lukk – uus katse kuni 10 s.</summary>
    private async Task<IDisposable> FileLockAsync(CancellationToken ct)
    {
        var dir = System.IO.Path.GetDirectoryName(Path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        for (int attempt = 0; ; attempt++)
        {
            try { return new FileStream(Path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException) when (attempt < 200) { await Task.Delay(50, ct); }
            catch (IOException ex) { throw new RemnantStoreException("Jäägilao fail on teise programmi kasutuses (lukus). Proovi uuesti.", null, ex); }
            catch (UnauthorizedAccessException ex) { throw new RemnantStoreException($"Jäägilao lukufaili ei saanud luua: {ex.Message}", null, ex); }
        }
    }

    private FileData Read()
    {
        try
        {
            if (!File.Exists(Path)) return new();
            var data = JsonSerializer.Deserialize<FileData>(File.ReadAllText(Path), Json) ?? new();
            data.Remnants = data.Remnants.Where(r => r != null && r.Id.Length > 0).ToList();
            return data;
        }
        catch (JsonException ex) { throw new RemnantStoreException($"Jääkide fail on vigane ({Path}): {ex.Message}", null, ex); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { throw new RemnantStoreException($"Jääkide faili ei saanud lugeda: {ex.Message}", null, ex); }
    }

    private void Write(FileData data)
    {
        try
        {
            var dir = System.IO.Path.GetDirectoryName(Path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var temp = Path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try { File.WriteAllText(temp, JsonSerializer.Serialize(data, Json)); File.Move(temp, Path, true); }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { throw new RemnantStoreException($"Jääkide faili ei saanud salvestada: {ex.Message}", null, ex); }
    }

    public async Task<IReadOnlyList<StockRemnant>> ListAsync(CancellationToken ct = default)
    {
        await Gate.WaitAsync(ct);
        try { using var _ = await FileLockAsync(ct); return Read().Remnants.OrderByDescending(r => r.CreatedAt, StringComparer.Ordinal).ThenByDescending(r => StockRemnants.ParseNumber(r.Number)).ToList(); }
        finally { Gate.Release(); }
    }

    public async Task<StockRemnant> AddAsync(StockRemnant remnant, CancellationToken ct = default)
    {
        var error = RemnantRules.Validate(remnant);
        if (error != null) throw new RemnantStoreException(error, 400);
        await Gate.WaitAsync(ct);
        try
        {
            using var fileLock = await FileLockAsync(ct);
            var data = Read();
            string id = RemnantRules.NormalizeId(remnant.Id) ?? Guid.NewGuid().ToString("D");
            if (data.Remnants.FirstOrDefault(r => string.Equals(r.Id, id, StringComparison.OrdinalIgnoreCase)) is { } existing) return existing.Clone();
            var item = remnant.Clone();
            item.Id = id;
            item.Number = StockRemnants.NextNumber(data.Remnants, data.Counter);
            data.Counter = StockRemnants.ParseNumber(item.Number);
            string now = StockRemnants.Iso(DateTime.UtcNow);
            item.Author = item.ModifiedBy = _user;
            item.CreatedAt = item.ModifiedAt = now;
            item.Status = string.IsNullOrWhiteSpace(item.Status) ? StockRemnantStatus.InStock : item.Status;
            item.Revision = 1;
            item.Pending = false;
            data.Remnants.Add(item);
            Write(data);
            return item.Clone();
        }
        finally { Gate.Release(); }
    }

    public async Task<StockRemnant> UpdateAsync(string id, StockRemnantChange change, CancellationToken ct = default)
    {
        var error = RemnantRules.Validate(change);
        if (error != null) throw new RemnantStoreException(error, 400);
        await Gate.WaitAsync(ct);
        try
        {
            using var fileLock = await FileLockAsync(ct);
            var data = Read();
            var item = data.Remnants.FirstOrDefault(r => string.Equals(r.Id, id, StringComparison.OrdinalIgnoreCase))
                ?? throw new RemnantStoreException("Seda jääki laos pole (kustutatud?).", 404);
            if (StockRemnants.TransitionError(item, change) is { } conflict) throw new RemnantStoreException(conflict, 409);
            RemnantRules.Apply(item, change, _user, DateTime.UtcNow);
            Write(data);
            return item.Clone();
        }
        finally { Gate.Release(); }
    }

    public async Task DeleteAsync(string id, CancellationToken ct = default)
    {
        await Gate.WaitAsync(ct);
        try
        {
            using var fileLock = await FileLockAsync(ct);
            var data = Read();
            if (data.Remnants.RemoveAll(r => string.Equals(r.Id, id, StringComparison.OrdinalIgnoreCase)) > 0) Write(data);
        }
        finally { Gate.Release(); }
    }
}

/// <summary>Jäägi kirje reeglid (sama mis serveris, RemnantStore.cs): mõõdud, tekstide pikkus, staatus.</summary>
public static class RemnantRules
{
    public const double MaxSideMm = 20000;

    public static string? NormalizeId(string? raw) => Guid.TryParse(raw, out var g) && g != Guid.Empty ? g.ToString("D") : null;

    public static string? Validate(StockRemnant r)
    {
        if (!(r.WidthMm > 0) || !(r.HeightMm > 0) || r.WidthMm > MaxSideMm || r.HeightMm > MaxSideMm || !double.IsFinite(r.WidthMm) || !double.IsFinite(r.HeightMm))
            return "Jäägi mõõdud peavad olema 1…20 000 mm.";
        if (!double.IsFinite(r.ThicknessMm) || r.ThicknessMm < 0 || r.ThicknessMm > 1000 || !double.IsFinite(r.WeightKg) || r.WeightKg < 0)
            return "Jäägi paksus või kaal on vigane.";
        if (!string.IsNullOrWhiteSpace(r.Status) && !StockRemnantStatus.IsKnown(r.Status)) return "Tundmatu staatus.";
        if ((r.MaterialKey?.Length ?? 0) > 200 || (r.MaterialName?.Length ?? 0) > 200 || (r.SourceProject?.Length ?? 0) > 300 || (r.SourceBatch?.Length ?? 0) > 200
            || (r.Location?.Length ?? 0) > 200 || (r.SourceKey?.Length ?? 0) > 64)
            return "Jäägi tekst on liiga pikk.";
        return null;
    }

    public static string? Validate(StockRemnantChange change)
    {
        if (change.Status != null && !StockRemnantStatus.IsKnown(change.Status)) return "Tundmatu staatus. Lubatud: " + string.Join(", ", StockRemnantStatus.All) + ".";
        if ((change.Location?.Length ?? 0) > 200 || (change.UsedProject?.Length ?? 0) > 300 || (change.Job?.Length ?? 0) > 300) return "Asukoht või töö nimi on liiga pikk.";
        if (change.ExpectedRevision is < 0) return "Vigane versiooninumber.";
        return null;
    }

    /// <summary>Muudatus kirjele (pärast <see cref="StockRemnants.TransitionError"/> kontrolli): „reserveeritud” paneb reserveerijaks töö
    /// (<see cref="StockRemnantChange.Job"/>), „kasutatud” paneb kasutamise aja ja töö, tagasi „laos” tühjendab reserveeringu ja kasutamise.</summary>
    public static void Apply(StockRemnant item, StockRemnantChange change, string user, DateTime utcNow)
    {
        if (change.Location != null) item.Location = change.Location.Trim();
        if (change.UsedProject != null) item.UsedProject = change.UsedProject.Trim();
        if (change.Status != null)
        {
            bool changed = change.Status != item.Status;
            item.Status = change.Status;
            switch (change.Status)
            {
                case StockRemnantStatus.Reserved:
                    if (change.Job != null) item.ReservedFor = change.Job.Trim();
                    else if (changed) item.ReservedFor = string.Empty;
                    if (changed) { item.UsedAt = string.Empty; if (change.UsedProject == null) item.UsedProject = string.Empty; }
                    break;
                case StockRemnantStatus.Used:
                    if (changed) item.UsedAt = StockRemnants.Iso(utcNow);
                    item.ReservedFor = string.Empty;
                    break;
                case StockRemnantStatus.InStock:
                    item.ReservedFor = string.Empty;
                    if (changed) { item.UsedAt = string.Empty; if (change.UsedProject == null) item.UsedProject = string.Empty; }
                    break;
                default:
                    item.ReservedFor = string.Empty;
                    break;
            }
        }
        item.ModifiedBy = user;
        item.ModifiedAt = StockRemnants.Iso(utcNow);
        item.Revision++;
    }
}

/// <summary>Võrguta tehtud jäägi muudatus, mis saadetakse serverisse hiljem (järjekorras).</summary>
public sealed class RemnantOutboxEntry
{
    public const string KindAdd = "add", KindUpdate = "update";
    public string Kind { get; set; } = KindAdd;
    public string Id { get; set; } = string.Empty;
    public StockRemnant? Remnant { get; set; }
    public StockRemnantChange? Change { get; set; }
    public string At { get; set; } = string.Empty;
}

/// <summary>
/// Jüri 10.11 (jäägiladu): töölaua ladu – serveri seadistuse korral ühine server (<see cref="SharedProjectsClient"/>, api/v1/remnants),
/// muidu <see cref="LocalRemnantStore"/>. Server kättesaamatu: uus jääk ja staatuse muudatus jäävad faili <c>remnants_outbox.json</c>
/// ja saadetakse järgmisel lao lugemisel (sama id – idempotentne); nimekiri tuleb siis viimati laetud koopiast (<c>remnants_cache.json</c>)
/// koos saatmata muudatustega. Serveri püsiv keeldumine (400/403/404/409) eemaldab selle muudatuse järjekorrast ja ütleb seda
/// <see cref="LastNotice"/>-is (muidu prooviks igavesti).
/// </summary>
public sealed class RemnantStock : IRemnantStore
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private static readonly SemaphoreSlim OutboxGate = new(1, 1);
    private readonly Func<SharedProjectsClient?> _client;
    private readonly string _user;
    public LocalRemnantStore Local { get; }
    public string OutboxPath { get; }
    public string CachePath { get; }

    /// <summary>Viimase toimingu märkus kasutajale (võrguta töö, väljajäetud saatmata muudatus); tühi = kõik korras.</summary>
    public string LastNotice { get; private set; } = string.Empty;

    public RemnantStock(string dataDir, Func<SharedProjectsClient?> client, string? user = null)
    {
        _client = client;
        _user = string.IsNullOrWhiteSpace(user) ? Environment.UserName : user.Trim();
        Local = new LocalRemnantStore(System.IO.Path.Combine(dataDir, "remnants.json"), _user);
        OutboxPath = System.IO.Path.Combine(dataDir, "remnants_outbox.json");
        CachePath = System.IO.Path.Combine(dataDir, "remnants_cache.json");
    }

    /// <summary>Kasutaja server.json järgi (null = kohalik režiim).</summary>
    public static RemnantStock ForUser(string dataDir) => new(dataDir, () => SharedProjectsClient.FromUserConfig(out _));

    public bool IsShared { get { using var c = _client(); return c != null; } }

    private static bool IsConnectionError(SharedProjectsException ex) => ex.StatusCode == null;

    private static RemnantStoreException Wrap(SharedProjectsException ex) => new(ex.Message, ex.StatusCode is { } s ? (int)s : null, ex);

    public async Task<IReadOnlyList<StockRemnant>> ListAsync(CancellationToken ct = default)
    {
        LastNotice = string.Empty;
        using var client = _client();
        if (client == null) return await Local.ListAsync(ct);
        try
        {
            try { await FlushAsync(client, ct); }
            catch (SharedProjectsException ex) when (!IsConnectionError(ex))
            {
                // 401 / 5xx: saatmata muudatused jäävad järjekorda; ladu näidatakse ikkagi.
                LastNotice = "Saatmata jäägi muudatusi ei saanud saata (jäävad järjekorda): " + ex.Message;
            }
            var list = await client.ListRemnantsAsync(ct);
            WriteJson(CachePath, list);
            return Merge(list, LoadOutbox());
        }
        catch (SharedProjectsException ex) when (IsConnectionError(ex))
        {
            LastNotice = "Server pole kättesaadav – näitan viimati laetud jäägiladu (saatmata muudatused saadetakse hiljem). " + ex.Message.Split('\n')[0];
            return Merge(ReadJson<List<StockRemnant>>(CachePath) ?? new(), LoadOutbox());
        }
        catch (SharedProjectsException ex) { throw Wrap(ex); }
    }

    public async Task<StockRemnant> AddAsync(StockRemnant remnant, CancellationToken ct = default)
    {
        LastNotice = string.Empty;
        using var client = _client();
        if (client == null) return await Local.AddAsync(remnant, ct);
        var error = RemnantRules.Validate(remnant);
        if (error != null) throw new RemnantStoreException(error, 400);
        var item = remnant.Clone();
        item.Id = RemnantRules.NormalizeId(item.Id) ?? Guid.NewGuid().ToString("D");
        try { return await client.CreateRemnantAsync(RemnantCreate.From(item), ct); }
        catch (SharedProjectsException ex) when (IsConnectionError(ex))
        {
            item.Pending = true; item.Number = string.Empty; item.Author = item.ModifiedBy = _user;
            item.CreatedAt = item.ModifiedAt = StockRemnants.Iso(DateTime.UtcNow);
            if (string.IsNullOrWhiteSpace(item.Status)) item.Status = StockRemnantStatus.InStock;
            await EnqueueAsync(new RemnantOutboxEntry { Kind = RemnantOutboxEntry.KindAdd, Id = item.Id, Remnant = item, At = item.CreatedAt }, ct);
            LastNotice = "Server pole kättesaadav – jääk salvestati selles arvutis ja saadetakse serverisse hiljem (number tuleb siis).";
            return item.Clone();
        }
        catch (SharedProjectsException ex) { throw Wrap(ex); }
    }

    public async Task<StockRemnant> UpdateAsync(string id, StockRemnantChange change, CancellationToken ct = default)
    {
        LastNotice = string.Empty;
        using var client = _client();
        if (client == null) return await Local.UpdateAsync(id, change, ct);
        var error = RemnantRules.Validate(change);
        if (error != null) throw new RemnantStoreException(error, 400);
        try { return await client.UpdateRemnantAsync(id, change, ct); }
        catch (SharedProjectsException ex) when (IsConnectionError(ex))
        {
            // Järjekorras saadetakse muudatus oodatud versiooniga: viimati nähtud versioon + selle jäägi varasemad saatmata muudatused. Kui keegi
            // muutis jääki vahepeal serveris, annab server 409 ja muudatus jäetakse välja (teise muudatust üle ei kirjutata).
            var cached = (ReadJson<List<StockRemnant>>(CachePath) ?? new()).FirstOrDefault(r => string.Equals(r.Id, id, StringComparison.OrdinalIgnoreCase));
            int queued = LoadOutbox().Count(e => e.Kind == RemnantOutboxEntry.KindUpdate && string.Equals(e.Id, id, StringComparison.OrdinalIgnoreCase));
            long? baseRevision = change.ExpectedRevision ?? cached?.Revision;
            var queuedChange = baseRevision is long rev ? change with { ExpectedRevision = rev + queued } : change;
            await EnqueueAsync(new RemnantOutboxEntry { Kind = RemnantOutboxEntry.KindUpdate, Id = id, Change = queuedChange, At = StockRemnants.Iso(DateTime.UtcNow) }, ct);
            LastNotice = "Server pole kättesaadav – muudatus saadetakse serverisse hiljem.";
            var known = Merge(ReadJson<List<StockRemnant>>(CachePath) ?? new(), LoadOutbox()).FirstOrDefault(r => string.Equals(r.Id, id, StringComparison.OrdinalIgnoreCase));
            return known ?? new StockRemnant { Id = id, Status = change.Status ?? StockRemnantStatus.InStock, Location = change.Location ?? "", UsedProject = change.UsedProject ?? "", Pending = true };
        }
        catch (SharedProjectsException ex) { throw Wrap(ex); }
    }

    public async Task DeleteAsync(string id, CancellationToken ct = default)
    {
        LastNotice = string.Empty;
        using var client = _client();
        if (client == null) { await Local.DeleteAsync(id, ct); return; }
        try { await client.DeleteRemnantAsync(id, ct); }
        catch (SharedProjectsException ex) { throw Wrap(ex); }
    }

    /// <summary>Saatmata muudatused serverisse järjekorras. Ühenduse viga peatab (kõik jääb alles); püsiv keeldumine eemaldab selle kirje.
    /// Tagastab saadetud kirjete arvu.</summary>
    public async Task<int> FlushAsync(SharedProjectsClient client, CancellationToken ct = default)
    {
        await OutboxGate.WaitAsync(ct);
        try
        {
            var list = LoadOutbox();
            if (list.Count == 0) return 0;
            int sent = 0;
            var dropped = new List<string>();
            while (list.Count > 0)
            {
                var entry = list[0];
                try
                {
                    if (entry.Kind == RemnantOutboxEntry.KindAdd && entry.Remnant != null) await client.CreateRemnantAsync(RemnantCreate.From(entry.Remnant), ct);
                    else if (entry.Kind == RemnantOutboxEntry.KindUpdate && entry.Change != null) await client.UpdateRemnantAsync(entry.Id, entry.Change, ct);
                    sent++;
                }
                catch (SharedProjectsException ex) when (ex.MissingApi)
                {
                    // Vanem server (jäägilao API puudub): midagi ei kaota – järjekord jääb alles, kuni server on uuendatud.
                    WriteJson(OutboxPath, list);
                    LastNotice = $"Saatmata jäägi andmed ({list.Count}) jäävad selle arvuti järjekorda: {ex.Message}";
                    return sent;
                }
                catch (SharedProjectsException ex) when (IsPermanent(ex))
                {
                    // 409 = jääki muudeti vahepeal (oodatud versioon erineb) või see on teise töö reserveeringus: teise muudatust üle ei kirjutata.
                    dropped.Add($"{(entry.Kind == RemnantOutboxEntry.KindAdd ? "jääk" : "muudatus")} {entry.Remnant?.SizeText ?? entry.Change?.Status ?? entry.Id}: {ex.Message}");
                }
                catch (SharedProjectsException) { WriteJson(OutboxPath, list); throw; }
                list.RemoveAt(0);
                WriteJson(OutboxPath, list);
            }
            if (dropped.Count > 0) LastNotice = "Server ei võtnud saatmata jäägi muudatusi vastu (jäeti välja): " + string.Join("; ", dropped);
            return sent;
        }
        finally { OutboxGate.Release(); }
    }

    /// <summary>Server keeldus sisu pärast (vigane, õiguseta, jääk kustutatud, konflikt): sama kirje ei lähe kunagi läbi. 401, 5xx ja vanem server
    /// (<see cref="SharedProjectsException.MissingApi"/>) jäävad järjekorda.</summary>
    private static bool IsPermanent(SharedProjectsException ex) => ex.StatusCode is System.Net.HttpStatusCode.BadRequest or System.Net.HttpStatusCode.Forbidden
        or System.Net.HttpStatusCode.NotFound or System.Net.HttpStatusCode.Conflict;

    public List<RemnantOutboxEntry> LoadOutbox() => ReadJson<List<RemnantOutboxEntry>>(OutboxPath)?.Where(e => e != null && e.Id.Length > 0).ToList() ?? new();

    private async Task EnqueueAsync(RemnantOutboxEntry entry, CancellationToken ct)
    {
        await OutboxGate.WaitAsync(ct);
        try
        {
            var list = LoadOutbox();
            list.Add(entry);
            WriteJson(OutboxPath, list);
        }
        finally { OutboxGate.Release(); }
    }

    /// <summary>Serveri nimekiri + saatmata uued jäägid (Pending) + saatmata muudatused (rakendatud koopiatele).</summary>
    public static List<StockRemnant> Merge(IEnumerable<StockRemnant> server, IEnumerable<RemnantOutboxEntry> outbox)
    {
        var result = server.Select(r => r.Clone()).ToList();
        foreach (var entry in outbox)
        {
            var known = result.FirstOrDefault(r => string.Equals(r.Id, entry.Id, StringComparison.OrdinalIgnoreCase));
            if (entry.Kind == RemnantOutboxEntry.KindAdd && entry.Remnant != null && known == null)
            {
                var pending = entry.Remnant.Clone(); pending.Pending = true; pending.Number = string.Empty;
                result.Insert(0, pending);
            }
            else if (entry.Kind == RemnantOutboxEntry.KindUpdate && entry.Change != null && known != null)
            {
                if (entry.Change.Location != null) known.Location = entry.Change.Location;
                if (entry.Change.UsedProject != null) known.UsedProject = entry.Change.UsedProject;
                if (entry.Change.Status != null)
                {
                    known.Status = entry.Change.Status;
                    known.ReservedFor = entry.Change.Status == StockRemnantStatus.Reserved ? entry.Change.Job ?? known.ReservedFor : string.Empty;
                }
                known.Pending = true;
            }
        }
        return result;
    }

    private static T? ReadJson<T>(string path) where T : class
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path), Json) : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException) { return null; }
    }

    private static void WriteJson<T>(string path, T value)
    {
        try
        {
            var dir = System.IO.Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try { File.WriteAllText(temp, JsonSerializer.Serialize(value, Json)); File.Move(temp, path, true); }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new RemnantStoreException($"Jäägilao faili ei saanud salvestada ({path}): {ex.Message}", null, ex);
        }
    }
}
