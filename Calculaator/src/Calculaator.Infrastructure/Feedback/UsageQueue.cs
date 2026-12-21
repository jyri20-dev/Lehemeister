using System.Text.Json;
using FinestSteelCalculator.Infrastructure.Persistence;

namespace FinestSteelCalculator.Infrastructure.Feedback;

/// <summary>Saatmise tulemus: saadetud sündmused, serveri vahele jäetud (vigased), ootele jäänud, viga (null = kõik saadetud),
/// serveri püsivalt tagasi lükatud ja ära visatud üksiksündmused (400/413) ning <see cref="Busy"/> = teine saatmine käis ja ootamine aegus.</summary>
public sealed record UsageFlushResult(int Sent, int Rejected, int Remaining, string? Error, int Dropped = 0, bool Busy = false);

/// <summary>
/// Kasutusandmete järjekord (lõimekindel, WPF-ist sõltumatu). Sündmused kogutakse mällu; saatmine võtab järjekorra algusest paketi
/// (≤ 500 sündmust, keha ≤ 448 KB, kõik sama anonüümsusega) korraga ja eemaldab selle alles pärast serveri vastust. Iga sündmusel on
/// tunnus (server ei salvesta korduvat) ja salvestamise hetke anonüümsus (hiljem muudetud valik ei muuda neid). Server lükkab paki
/// püsivalt tagasi (400/413) → pakk poolitatakse; üksiksündmus, mida ikka ei võeta, visatakse ära (muidu jääks järjekord igaveseks kinni).
/// Võrguviga ja 5xx on ajutised: kõik jääb alles. Saatmata sündmused kirjutatakse faili (kuni 5000, vanimad
/// visatakse ära) ja loetakse järgmisel käivitusel tagasi. Ükski meetod ei viska kasutajaliidesesse (failivead neelatakse,
/// saatmise viga on tulemuses).
/// </summary>
public sealed class UsageQueue
{
    public const int MaxStored = 5000;
    /// <summary>Server lükkab tagasi üle 90 päeva vanad sündmused – neid ei hoita ega saadeta.</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromDays(89);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = false };
    private static readonly JsonSerializerOptions JsonIndented = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private readonly object _lock = new();
    private readonly object _fileLock = new();
    private readonly LinkedList<UsageEvent> _events = new();
    private readonly SemaphoreSlim _flushGate = new(1, 1);
    private int _dropped;

    /// <summary>Saatmata sündmuste fail (null = ainult mälus, nt test).</summary>
    public string? StorePath { get; }
    public DateTimeOffset? LastSentAt { get; private set; }
    public string? LastError { get; private set; }

    public UsageQueue(string? storePath) => StorePath = storePath;

    public int Count { get { lock (_lock) return _events.Count; } }

    /// <summary>Täis järjekorra tõttu ära visatud vanimate sündmuste arv selles seansis.</summary>
    public int Dropped { get { lock (_lock) return _dropped; } }

    public void Add(UsageEvent e)
    {
        if (string.IsNullOrEmpty(e.Id)) e.Id = UsageEvent.NewId();
        lock (_lock)
        {
            _events.AddLast(e);
            while (_events.Count > MaxStored) { _events.RemoveFirst(); _dropped++; }
        }
    }

    public List<UsageEvent> Snapshot() { lock (_lock) return _events.ToList(); }

    /// <summary>Järjekord loetaval kujul („Vaata ootel andmeid”).</summary>
    public string SnapshotJson() => JsonSerializer.Serialize(Snapshot(), JsonIndented);

    /// <summary>Tühjendab järjekorra ja kustutab faili.</summary>
    public void Clear()
    {
        lock (_lock) _events.Clear();
        DeleteStore();
    }

    /// <summary>Loeb faili sündmused järjekorra algusesse (enne selles seansis kogutuid). Vigane fail jäetakse vahele.</summary>
    public int LoadPersisted(DateTimeOffset now)
    {
        if (StorePath == null) return 0;
        List<UsageEvent>? stored;
        try
        {
            if (!File.Exists(StorePath)) return 0;
            stored = JsonSerializer.Deserialize<List<UsageEvent>>(File.ReadAllText(StorePath), Json);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            LastError = "Ootel kasutusandmete faili ei saanud lugeda: " + ex.Message;
            return 0;
        }
        if (stored == null) return 0;
        var cutoff = now - MaxAge;
        var keep = stored.Where(e => e != null && !string.IsNullOrEmpty(e.Kind) && !string.IsNullOrEmpty(e.Name)
                                     && (!DateTimeOffset.TryParse(e.At, System.Globalization.CultureInfo.InvariantCulture,
                                         System.Globalization.DateTimeStyles.AssumeUniversal, out var at) || at >= cutoff)).ToList();
        foreach (var e in keep)
        {
            // Vanem fail: tunnuseta sündmus saab tunnuse (edasi sama), teadmata anonüümsus loetakse anonüümseks (ohutum).
            if (string.IsNullOrEmpty(e.Id)) e.Id = UsageEvent.NewId();
            e.Anonymous ??= true;
        }
        lock (_lock)
        {
            for (int i = keep.Count - 1; i >= 0; i--) _events.AddFirst(keep[i]);
            while (_events.Count > MaxStored) { _events.RemoveFirst(); _dropped++; }
        }
        return keep.Count;
    }

    /// <summary>Kirjutab kogu järjekorra faili (tühi järjekord kustutab faili). false = ei õnnestunud.</summary>
    public bool Persist()
    {
        if (StorePath == null) return true;
        var snapshot = Snapshot();
        if (snapshot.Count == 0) { DeleteStore(); return true; }
        string temp = StorePath + ".tmp";
        try
        {
            lock (_fileLock)   // saatmine ja sulgemine võivad kirjutada korraga
            {
                string? dir = Path.GetDirectoryName(StorePath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(temp, JsonSerializer.Serialize(snapshot, Json));
                File.Move(temp, StorePath, overwrite: true);
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            LastError = "Ootel kasutusandmeid ei saanud faili kirjutada: " + ex.Message;
            return false;
        }
    }

    /// <summary>
    /// Saadab järjekorra pakkidena funktsiooniga <paramref name="send"/> (sündmused, anonüümne, katkestus); pakk eemaldatakse alles pärast
    /// õnnestunud saatmist. Pakk = järjekorra algusest sama anonüümsusega sündmused, kuni <paramref name="batchSize"/> tükki ja
    /// <see cref="SharedProjectsClient.MaxUsageBodyBytes"/> baiti. Ajutine viga (võrk, 5xx, aegumine) peatab saatmise ja ülejäänu kirjutatakse
    /// faili; 400/413 poolitab paki, üksik tagasi lükatud sündmus visatakse ära. Korraga käib üks saatmine: teine kutse ootab kuni
    /// <paramref name="waitForRunning"/> (vaikimisi ei oota) ja tagastab muidu <see cref="UsageFlushResult.Busy"/>. Ei viska.
    /// </summary>
    public async Task<UsageFlushResult> FlushAsync(Func<IReadOnlyList<UsageEvent>, bool, CancellationToken, Task<UsagePostResult>> send,
        CancellationToken ct = default, int batchSize = SharedProjectsClient.MaxUsageBatch, TimeSpan? waitForRunning = null)
    {
        batchSize = Math.Clamp(batchSize, 1, SharedProjectsClient.MaxUsageBatch);
        bool entered;
        try { entered = await _flushGate.WaitAsync(waitForRunning ?? TimeSpan.Zero, ct); }
        catch (OperationCanceledException) { entered = false; }
        if (!entered) return new UsageFlushResult(0, 0, Count, null, 0, Busy: true);
        int sent = 0, rejected = 0, dropped = 0, limit = batchSize;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var batch = TakeBatch(limit, out bool anonymous);
                if (batch.Count == 0) break;
                UsagePostResult result;
                try { result = await send(batch, anonymous, ct); }
                catch (SharedProjectsException ex) when (ex.StatusCode is System.Net.HttpStatusCode.BadRequest or System.Net.HttpStatusCode.RequestEntityTooLarge)
                {
                    if (batch.Count > 1) { limit = Math.Max(1, batch.Count / 2); continue; }   // poolita ja proovi uuesti
                    Remove(batch);                                                              // üks sündmus, mida server ei võta
                    dropped++;
                    LastError = $"Server lükkas sündmuse tagasi ja see visati ära ({batch[0].Kind} {batch[0].Name}): {ex.Message}";
                    limit = batchSize;
                    continue;
                }
                catch (Exception ex)
                {
                    LastError = ex is OperationCanceledException ? "Saatmine katkestati (aeg sai läbi)." : ex.Message;
                    Persist();
                    return new UsageFlushResult(sent, rejected, Count, LastError, dropped);
                }
                Remove(batch);
                sent += batch.Count;
                rejected += result.Rejected;
                LastSentAt = DateTimeOffset.UtcNow;
                if (dropped == 0) LastError = null;
                limit = batchSize;
            }
            Persist();
            return new UsageFlushResult(sent, rejected, Count, ct.IsCancellationRequested && Count > 0 ? "Saatmine katkestati (aeg sai läbi)." : null, dropped);
        }
        finally { _flushGate.Release(); }
    }

    /// <summary>Järjekorra algusest sama anonüümsusega sündmused (kuni <paramref name="limit"/> ja keha piirini; vähemalt üks).</summary>
    private List<UsageEvent> TakeBatch(int limit, out bool anonymous)
    {
        var batch = new List<UsageEvent>();
        anonymous = true;
        lock (_lock)
        {
            if (_events.Count == 0) return batch;
            anonymous = _events.First!.Value.Anonymous ?? true;
            long bytes = SharedProjectsClient.UsageEnvelopeBytes;
            foreach (var e in _events)
            {
                if (batch.Count >= limit || (e.Anonymous ?? true) != anonymous) break;
                int size = SharedProjectsClient.UsageEventWireBytes(e);
                if (batch.Count > 0 && bytes + size > SharedProjectsClient.MaxUsageBodyBytes) break;
                batch.Add(e);
                bytes += size;
            }
        }
        return batch;
    }

    /// <summary>Eemaldab täpselt need sündmused (vahepeal lisatud jäävad; täis järjekord võis algusest juba ära visata).</summary>
    private void Remove(List<UsageEvent> batch)
    {
        lock (_lock)
        {
            var sentSet = new HashSet<UsageEvent>(batch, ReferenceEqualityComparer.Instance);
            var node = _events.First;
            int removed = 0;
            while (node != null && removed < batch.Count)
            {
                var next = node.Next;
                if (sentSet.Contains(node.Value)) { _events.Remove(node); removed++; }
                node = next;
            }
        }
    }

    private void DeleteStore()
    {
        if (StorePath == null) return;
        try { if (File.Exists(StorePath)) File.Delete(StorePath); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
