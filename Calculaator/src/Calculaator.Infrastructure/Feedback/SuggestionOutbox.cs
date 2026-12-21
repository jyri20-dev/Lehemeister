using System.Text.Json;
using FinestSteelCalculator.Infrastructure.Persistence;

namespace FinestSteelCalculator.Infrastructure.Feedback;

/// <summary>Selles arvutis salvestatud, serverisse veel saatmata ettepanek („saatmata”). Id on kliendi antud GUID – sama id-ga
/// korduv saatmine on serveris idempotentne.</summary>
public sealed class PendingSuggestion
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Text { get; set; } = "";
    public string Category { get; set; } = SuggestionCodes.CategoryOther;
    public string? Page { get; set; }
    public string? AppVersion { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    /// <summary>Muudatuste loendur (<see cref="SuggestionOutbox.Save"/> suurendab): saatmise ajal tehtud muudatust ei kustutata koos saadetuga.</summary>
    public long Revision { get; set; }

    public SuggestionCreate ToCreate() => new(Id, Title, Text, Category, Page, AppVersion);

    /// <summary>Loendi rida (number 0, staatus „Uus”, autor = selle arvuti kasutaja).</summary>
    public SharedSuggestion ToSuggestion(string author) => new()
    {
        Id = Id, Title = Title, Text = Text, Category = Category, Status = SuggestionCodes.StatusNew, Author = author,
        CreatedAt = CreatedAt, ModifiedAt = CreatedAt, Page = Page, AppVersion = AppVersion, Votes = 1, VotedByMe = true,
    };
}

/// <summary>Saatmata ettepanekute saatmise tulemus.</summary>
public sealed record SuggestionOutboxResult(int Sent, int Remaining, IReadOnlyList<string> Dropped, string? Error);

/// <summary>
/// Saatmata ettepanekud failis (%LocalAppData%\FinestSteelCalculator\suggestions_outbox.json): server polnud seadistatud või kättesaadav.
/// Saadetakse ettepanekute akna avamisel ja kasutusandmete saatmise ajal. Ühenduse viga jätab kõik alles; serveri püsiv keeldumine
/// (400 vigane, 409 id teisel autoril) eemaldab selle ettepaneku ja nimetab selle tulemuses (muidu prooviks igavesti).
/// Saatmise ajal tehtud muudatus jääb alles (versioon erineb) ja saadetakse järgmisel korral muudatusena (PUT); saatmise ajal kustutatud
/// ettepanek kustutatakse ka serverist.
/// </summary>
public sealed class SuggestionOutbox
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private static readonly SemaphoreSlim FileGate = new(1, 1);
    private static readonly SemaphoreSlim SendGate = new(1, 1);
    public string Path { get; }

    public SuggestionOutbox(string path) => Path = path;

    public List<PendingSuggestion> Load()
    {
        try
        {
            if (!File.Exists(Path)) return new();
            return JsonSerializer.Deserialize<List<PendingSuggestion>>(File.ReadAllText(Path), Json)?.Where(p => p != null && p.Id.Length > 0).ToList() ?? new();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException) { return new(); }
    }

    /// <summary>Lisab või asendab (sama id) ettepaneku. false = faili ei saanud kirjutada (<paramref name="error"/>).</summary>
    public bool Save(PendingSuggestion item, out string? error)
    {
        FileGate.Wait();
        try
        {
            var list = Load();
            int index = list.FindIndex(p => string.Equals(p.Id, item.Id, StringComparison.OrdinalIgnoreCase));
            item.Revision = Math.Max(item.Revision, index >= 0 ? list[index].Revision : 0) + 1;
            if (index >= 0) list[index] = item; else list.Add(item);
            return Write(list, out error);
        }
        finally { FileGate.Release(); }
    }

    public bool Remove(string id, out string? error)
    {
        FileGate.Wait();
        try
        {
            var list = Load();
            if (list.RemoveAll(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase)) == 0) { error = null; return true; }
            return Write(list, out error);
        }
        finally { FileGate.Release(); }
    }

    /// <summary>Eemaldab ettepaneku ainult siis, kui see on endiselt versioonis <paramref name="revision"/>. Tagastab: true = eemaldati,
    /// false = muudeti vahepeal (jääb alles), null = seda enam pole (kasutaja kustutas).</summary>
    private bool? RemoveIfUnchanged(string id, long revision)
    {
        FileGate.Wait();
        try
        {
            var list = Load();
            var current = list.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));
            if (current == null) return null;
            if (current.Revision != revision) return false;
            list.Remove(current);
            Write(list, out _);
            return true;
        }
        finally { FileGate.Release(); }
    }

    /// <summary>Saadab kõik saatmata ettepanekud; peatub esimesel ajutisel veal. Korraga üks saatmine (teine kutse tagastab kohe).
    /// Ei viska kunagi (ka ootamatu viga on tulemuses).</summary>
    public async Task<SuggestionOutboxResult> SendPendingAsync(SharedProjectsClient client, CancellationToken ct = default)
    {
        bool entered;
        try { entered = await SendGate.WaitAsync(0, ct); }
        catch (OperationCanceledException) { return new SuggestionOutboxResult(0, Load().Count, Array.Empty<string>(), null); }
        if (!entered) return new SuggestionOutboxResult(0, Load().Count, Array.Empty<string>(), null);
        int sent = 0;
        var dropped = new List<string>();
        string? error = null;
        try
        {
            foreach (var item in Load())
            {
                if (ct.IsCancellationRequested) break;
                try
                {
                    var saved = await client.CreateSuggestionAsync(item.ToCreate(), ct);
                    // Sama id oli juba serveris (eelmine saatmine jõudis kohale) ja seda muudeti siin vahepeal: saada muudatus.
                    if (saved.Title != item.Title.Trim() || (saved.Text ?? "") != (item.Text ?? "").Trim() || saved.Category != item.Category)
                        await client.UpdateSuggestionAsync(item.Id, new SuggestionUpdate(item.Title, item.Text, item.Category), ct);
                    switch (RemoveIfUnchanged(item.Id, item.Revision))
                    {
                        case true: sent++; break;
                        case null: await client.DeleteSuggestionAsync(item.Id, ct); break;   // kustutati saatmise ajal
                        case false: break;                                                  // muudeti saatmise ajal: järgmisel korral PUT
                    }
                }
                catch (SharedProjectsException ex) when (ex.StatusCode is System.Net.HttpStatusCode.BadRequest or System.Net.HttpStatusCode.Conflict
                                                             or System.Net.HttpStatusCode.Forbidden)
                {
                    // 403: muudatust ei saa enam saata (administraator muutis staatust) – serveri versioon jääb.
                    dropped.Add($"„{item.Title}”: {ex.Message}");
                    Remove(item.Id, out _);
                }
                catch (SharedProjectsException ex) when (ex.StatusCode == null && ex.InnerException == null)
                {
                    // Kliendi enda kontroll (nt liiga lühike pealkiri vanast versioonist): seda ei saa kunagi saata.
                    dropped.Add($"„{item.Title}”: {ex.Message}");
                    Remove(item.Id, out _);
                }
                catch (SharedProjectsException ex) { error = ex.Message; break; }
                catch (OperationCanceledException) { break; }
            }
        }
        catch (Exception ex) { error = "Saatmata ettepanekute saatmine ebaõnnestus: " + ex.Message; }
        finally { SendGate.Release(); }
        return new SuggestionOutboxResult(sent, Load().Count, dropped, error);
    }

    private bool Write(List<PendingSuggestion> list, out string? error)
    {
        string temp = Path + ".tmp";
        try
        {
            if (list.Count == 0) { if (File.Exists(Path)) File.Delete(Path); error = null; return true; }
            string? dir = System.IO.Path.GetDirectoryName(Path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(temp, JsonSerializer.Serialize(list, Json));
            File.Move(temp, Path, overwrite: true);
            error = null;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            error = ex.Message;
            return false;
        }
    }
}
