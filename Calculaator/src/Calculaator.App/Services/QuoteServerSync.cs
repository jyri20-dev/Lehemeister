using FinestSteelCalculator.Infrastructure.Persistence;

namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>
/// Pakkumised serveris (serverirežiim): kõigi kasutajate loend, salvestus versiooni kontrolliga ja kohalik vahemälu.
/// Salvestus kirjutab alati kõigepealt kohalikku SQLite-sse; kättesaamatu server jätab pakkumise „saatmata”, mis saadetakse
/// järgmisel salvestusel või värskendusel (<see cref="PushPendingAsync"/>).
/// </summary>
public sealed class QuoteServerSync
{
    public enum Outcome { Saved, Offline, Conflict, Failed }

    /// <summary>Salvestuse tulemus; Conflict korral <see cref="Current"/> = serveri kirje (kes ja millal muutis), Offline/Failed korral <see cref="Message"/>.
    /// <see cref="RenumberedFrom"/> = võrguühenduseta antud number, mis asendati serveri numbriga (muidu null).</summary>
    public sealed record SaveResult(Outcome Outcome, QuoteRecord Quote, SharedQuoteInfo? Current = null, string Message = "", string? RenumberedFrom = null);

    private readonly QuoteRepository _repo;
    private readonly SharedProjectsClient _client;
    // Üks saatmine korraga (muudatus, uus pakkumine, saatmata pakkumiste kordus): sama pakkumine ei lähe kaks korda sama versiooniga.
    private readonly SemaphoreSlim _gate = new(1, 1);

    public QuoteServerSync(QuoteRepository repo, SharedProjectsClient client) { _repo = repo; _client = client; }

    public string User => _client.User;

    /// <summary>Serveri loend + kohalik vahemälu: sama versiooniga vahemälu annab read kohe, saatmata kohalikud pakkumised on loendis eespool.</summary>
    public async Task<List<QuoteRecord>> ListAsync(string? status, bool onlyMine, CancellationToken ct = default)
    {
        var server = await _client.ListQuotesAsync(status: status, ct: ct);
        var cache = _repo.LoadServerCache().GroupBy(q => q.ServerId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var list = new List<QuoteRecord>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in server)
        {
            seen.Add(item.Id);
            if (cache.TryGetValue(item.Id, out var cached) && (!cached.Synced || cached.Revision == item.Revision))
            {
                if (cached.Synced) { cached.Author = item.Author; cached.ModifiedBy = item.ModifiedBy; }
                list.Add(cached);
            }
            else
            {
                var record = QuoteRepository.FromServer(item);
                if (cached != null) record.QuoteId = cached.QuoteId;   // vananenud vahemälu: valimisel laaditakse uuesti
                list.Add(record);
            }
        }
        // Saatmata uued pakkumised (server polnud kättesaadav) – serveri loendis neid veel pole.
        list.InsertRange(0, cache.Values.Where(q => !q.Synced && !seen.Contains(q.ServerId)
            && (string.IsNullOrEmpty(status) || q.Status == status)).OrderByDescending(q => q.CreatedAt));
        if (onlyMine) list = list.Where(q => string.Equals(q.Author, _client.User, StringComparison.OrdinalIgnoreCase)).ToList();
        return list;
    }

    /// <summary>Laadib serverist read ja ajad, kirjutab vahemällu ja täidab <paramref name="quote"/> väljad.</summary>
    public async Task LoadDetailAsync(QuoteRecord quote, CancellationToken ct = default)
    {
        var detail = await _client.GetQuoteAsync(quote.ServerId, ct);
        int id = _repo.CacheFromServer(detail);
        var cached = _repo.LoadCached(id) ?? throw new SharedProjectsException("Pakkumist ei saanud selle arvuti vahemällu kirjutada. Värskenda loendit.");
        CopyInto(cached, quote);
    }

    /// <summary>Uus või muudetud pakkumine: kohalikku tabelisse, siis serverisse. Uus pakkumine saab numbri serverist (kättesaamatu → kohalik number,
    /// mis asendatakse serveri numbriga esimesel saatmisel).</summary>
    public async Task<SaveResult> SaveAsync(QuoteRecord quote, CancellationToken ct = default)
    {
        bool isNew = string.IsNullOrEmpty(quote.ServerId);
        bool localNumber = false;
        if (isNew)
        {
            quote.ServerId = Guid.NewGuid().ToString();
            quote.Revision = 0;
            quote.Author = _client.User;
            try { quote.QuoteNumber = await _client.NextQuoteNumberAsync(ct); }
            catch (SharedProjectsException ex)
            {
                localNumber = true;
                AppLogger.Log("Pakkumine", $"Serveri pakkumisnumbrit ei saanud, kasutan kohalikku ({quote.QuoteNumber}): {ex.Message}");
            }
        }
        quote.QuoteId = _repo.Save(quote);
        quote.Synced = false;
        _repo.SetServerLink(quote.QuoteId, quote.ServerId, quote.Revision, false, quote.Author, quote.ModifiedBy, quote.ProjectId, isNew ? localNumber : null);
        return await PushAsync(quote, ct);
    }

    /// <summary>Saatmata pakkumise saatmine (versiooniga). Võrguviga → Offline (jääb saatmata), 409 → Conflict.</summary>
    public async Task<SaveResult> PushAsync(QuoteRecord quote, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try { return await PushCoreAsync(quote, ct); }
        finally { _gate.Release(); }
    }

    /// <summary>Kõik saatmata pakkumised serverisse; peatub esimesel võrguveal. Tagastab (saadetud, konfliktis, uue numbri saanud „vana → uus”).</summary>
    public async Task<(int Sent, int Conflicts, List<string> Renumbered)> PushPendingAsync(CancellationToken ct = default)
    {
        int sent = 0, conflicts = 0;
        var renumbered = new List<string>();
        await _gate.WaitAsync(ct);
        try
        {
            foreach (var quote in _repo.LoadServerCache().Where(q => !q.Synced))
            {
                var result = await PushCoreAsync(quote, ct);
                if (result.RenumberedFrom != null) renumbered.Add($"{result.RenumberedFrom} → {quote.QuoteNumber}");
                if (result.Outcome == Outcome.Saved) sent++;
                else if (result.Outcome == Outcome.Conflict) conflicts++;
                else if (result.Outcome == Outcome.Offline) break;
            }
        }
        finally { _gate.Release(); }
        return (sent, conflicts, renumbered);
    }

    /// <summary>Saatmine (kutsuja hoiab <c>_gate</c>-i). Versioon ja sisu tulevad andmebaasist (mälus olev koopia võib olla vananenud või juba saadetud).</summary>
    private async Task<SaveResult> PushCoreAsync(QuoteRecord quote, CancellationToken ct)
    {
        var stored = quote.QuoteId > 0 ? _repo.LoadCached(quote.QuoteId) : null;
        if (stored == null) return new SaveResult(Outcome.Saved, quote);   // kustutatud või seoseta: pole midagi saata
        CopyLink(stored, quote);
        if (stored.Synced) return new SaveResult(Outcome.Saved, quote);    // teine saatmine jõudis ette

        string? renumbered = null;
        try
        {
            // Võrguühenduseta antud number võib kokku langeda teise arvuti numbriga: esimesel saatmisel küsitakse serverist uus.
            if (stored.Revision == 0 && stored.LocalNumber)
            {
                string number = await _client.NextQuoteNumberAsync(ct);
                if (!string.Equals(number, stored.QuoteNumber, StringComparison.Ordinal)) renumbered = stored.QuoteNumber;
                _repo.SetQuoteNumber(stored.QuoteId, number);
                stored.QuoteNumber = quote.QuoteNumber = number;
                stored.LocalNumber = quote.LocalNumber = false;
                if (renumbered != null) AppLogger.Log("Pakkumine", $"Pakkumise number muudeti serveri järgi: {renumbered} → {number}");
            }

            var result = await _client.SaveQuoteAsync(stored.ServerId, QuoteRepository.ToServer(stored, stored.Revision), ct);
            string id = result.Id;
            long revision = result.Revision;
            if (!result.Saved)
            {
                if (!await IsOwnEarlierPushAsync(stored, result.Current, ct))
                    return new SaveResult(Outcome.Conflict, quote, result.Current, "", renumbered);
                // Meie eelmine saatmine jõudis serverisse, aga vastus kadus (aegumine, katkenud ühendus): see on salvestatud.
                AppLogger.Log("Pakkumine", $"Server oli juba saanud selle muudatuse ({stored.QuoteNumber}, versioon {result.Current!.Revision}).");
                id = stored.ServerId;
                revision = result.Current.Revision;
            }
            string author = stored.Author.Length > 0 ? stored.Author : _client.User;
            bool synced = _repo.CompletePush(stored.QuoteId, id, revision, author, _client.User, stored.ProjectId, stored.EditSeq);
            quote.ServerId = id;
            quote.Revision = revision;
            quote.Synced = synced;   // false = saatmise ajal tuli uus muudatus, see saadetakse järgmisena
            quote.ModifiedBy = _client.User;
            quote.Author = author;
            quote.LocalNumber = false;
            return new SaveResult(Outcome.Saved, quote, null, "", renumbered);
        }
        catch (SharedProjectsException ex)
        {
            AppLogger.Log("Pakkumine", $"Serverisse saatmine ebaõnnestus ({quote.QuoteNumber}): {ex.Message}");
            return new SaveResult(ex.StatusCode == null ? Outcome.Offline : Outcome.Failed, quote, null, ex.Message, renumbered);
        }
    }

    /// <summary>409, aga server on täpselt ühe versiooni võrra ees, viimane muutja oleme meie ja sisu on sama, mis meil – see on meie
    /// enda varasem saatmine (ka uus pakkumine, versioon 0), mitte teise kasutaja muudatus.</summary>
    private async Task<bool> IsOwnEarlierPushAsync(QuoteRecord stored, SharedQuoteInfo? current, CancellationToken ct)
    {
        if (current == null || current.Revision != stored.Revision + 1
            || !string.Equals(current.ModifiedBy, _client.User, StringComparison.OrdinalIgnoreCase)) return false;
        try
        {
            var server = await _client.GetQuoteAsync(stored.ServerId, ct);
            return server.Revision == current.Revision && SameContent(QuoteRepository.ToServer(stored, stored.Revision), server);
        }
        catch (SharedProjectsException) { return false; }
    }

    /// <summary>Kas serveri kirje sisu on sama, mis meie saadetu (server kärbib tekstide otsad).</summary>
    private static bool SameContent(SharedQuoteUpdate mine, SharedQuoteDetail server)
    {
        static bool Same(string? a, string? b) => string.Equals((a ?? "").Trim(), (b ?? "").Trim(), StringComparison.Ordinal);
        return Same(mine.QuoteNumber, server.QuoteNumber) && Same(mine.ClientName, server.ClientName) && Same(mine.MachineId, server.MachineId)
            && Same(mine.MaterialKey, server.MaterialKey) && Same(mine.Status, server.Status) && Same(mine.Notes, server.Notes)
            && Same(mine.RowsJson, server.RowsJson) && mine.TotalEur == server.TotalEur && mine.TotalKg == server.TotalKg
            && mine.TotalMin == server.TotalMin && string.Equals(mine.ProjectId ?? "", server.ProjectId ?? "", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Konflikt → „Salvesta uuena”: uus serveri id ja number, uus kohalik rida; vana jääb serveri versiooniks.</summary>
    public async Task<SaveResult> SaveAsNewAsync(QuoteRecord quote, CancellationToken ct = default)
    {
        int oldId = quote.QuoteId;
        var copy = Clone(quote);
        copy.QuoteId = 0;
        copy.ServerId = "";
        copy.ModifiedBy = "";
        var result = await SaveAsync(copy, ct);
        if (oldId > 0) { _repo.DeleteServerLink(oldId); _repo.Delete(oldId); }   // vana kohalik koopia asendub serveri omaga järgmisel laadimisel
        return result;
    }

    /// <summary>Konflikt → „Laadi serverist”: kohalik muudatus asendub serveri versiooniga.</summary>
    public Task ReloadAsync(QuoteRecord quote, CancellationToken ct = default) => LoadDetailAsync(quote, ct);

    /// <summary>Kustutab serverist (administraator) ja kohalikust vahemälust.</summary>
    public async Task DeleteAsync(QuoteRecord quote, CancellationToken ct = default)
    {
        if (!string.IsNullOrEmpty(quote.ServerId) && (quote.Synced || quote.Revision > 0))
            await _client.DeleteQuoteAsync(quote.ServerId, ct);
        if (quote.QuoteId > 0) { _repo.DeleteServerLink(quote.QuoteId); _repo.Delete(quote.QuoteId); }
    }

    private static QuoteRecord Clone(QuoteRecord q)
    {
        var c = new QuoteRecord();
        CopyInto(q, c);
        return c;
    }

    private static void CopyInto(QuoteRecord from, QuoteRecord to)
    {
        to.QuoteId = from.QuoteId; to.QuoteNumber = from.QuoteNumber; to.ClientName = from.ClientName; to.MachineId = from.MachineId;
        to.MaterialKey = from.MaterialKey; to.Status = from.Status; to.TotalEur = from.TotalEur; to.TotalKg = from.TotalKg; to.TotalMin = from.TotalMin;
        to.Notes = from.Notes; to.CreatedAt = from.CreatedAt; to.UpdatedAt = from.UpdatedAt; to.Rows = from.Rows.ToList();
        to.MachineMin = from.MachineMin; to.HumanMin = from.HumanMin; to.JobMin = from.JobMin; to.TimeBreakdownJson = from.TimeBreakdownJson;
        to.CutTimeModel = from.CutTimeModel; to.ServerId = from.ServerId; to.Revision = from.Revision; to.Author = from.Author;
        to.ModifiedBy = from.ModifiedBy; to.Synced = from.Synced; to.ProjectId = from.ProjectId; to.RowsLoaded = true;
        to.LocalNumber = from.LocalNumber; to.EditSeq = from.EditSeq;
    }

    /// <summary>Seose väljad andmebaasist mälus olevasse koopiasse (sisu jääb).</summary>
    private static void CopyLink(QuoteRecord from, QuoteRecord to)
    {
        to.ServerId = from.ServerId; to.Revision = from.Revision; to.Synced = from.Synced; to.Author = from.Author; to.ModifiedBy = from.ModifiedBy;
        to.ProjectId = from.ProjectId; to.LocalNumber = from.LocalNumber; to.EditSeq = from.EditSeq; to.QuoteNumber = from.QuoteNumber;
    }
}
