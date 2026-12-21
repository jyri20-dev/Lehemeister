using System.Globalization;
using System.Net;
using System.Net.Http.Json;

namespace FinestSteelCalculator.Infrastructure.Persistence;

/// <summary>Ühise pakkumise kirje serveri loendis (api/v1/quotes).</summary>
public class SharedQuoteInfo
{
    public string Id { get; set; } = "";
    public string QuoteNumber { get; set; } = "";
    public string ClientName { get; set; } = "";
    public string MachineId { get; set; } = "";
    public string MaterialKey { get; set; } = "";
    public string Status { get; set; } = "draft";
    public double TotalEur { get; set; }
    public double TotalKg { get; set; }
    public double TotalMin { get; set; }
    public string Author { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public string ModifiedBy { get; set; } = "";
    public DateTimeOffset ModifiedAt { get; set; }
    public long Revision { get; set; }
    public string? ProjectId { get; set; }
}

/// <summary>Pakkumine koos ridade ja aegadega (GET api/v1/quotes/{id}).</summary>
public sealed class SharedQuoteDetail : SharedQuoteInfo
{
    public string RowsJson { get; set; } = "[]";
    public string Notes { get; set; } = "";
    public double? MachineMin { get; set; }
    public double? HumanMin { get; set; }
    public double? JobMin { get; set; }
    public string? TimeBreakdownJson { get; set; }
    public string? CutTimeModel { get; set; }
}

/// <summary>PUT api/v1/quotes/{id} keha; <see cref="Revision"/> = oodatav praegune versioon (0 = uus).</summary>
public sealed record SharedQuoteUpdate(string QuoteNumber, string ClientName, string MachineId, string MaterialKey, string Status,
    string RowsJson, double TotalEur, double TotalKg, double TotalMin, string Notes, double? MachineMin, double? HumanMin, double? JobMin,
    string? TimeBreakdownJson, string? CutTimeModel, string? ProjectId, long Revision);

/// <summary>Pakkumise salvestuse tulemus: Saved või Conflict (409, <see cref="Current"/> = serveri praegune kirje).</summary>
public sealed record SharedQuoteSaveResult(bool Saved, string Id, long Revision, SharedQuoteInfo? Current);

public sealed partial class SharedProjectsClient
{
    private const string QuotesBase = "api/v1/quotes";

    /// <summary>Kõigi kasutajate pakkumised (uuemad ees). Tühjad filtrid jäetakse päringust välja.</summary>
    public async Task<List<SharedQuoteInfo>> ListQuotesAsync(string? search = null, string? status = null, DateTime? from = null, DateTime? to = null,
        CancellationToken ct = default)
    {
        var query = new List<string>();
        if (!string.IsNullOrWhiteSpace(search)) query.Add("search=" + Uri.EscapeDataString(search.Trim()));
        if (!string.IsNullOrWhiteSpace(status)) query.Add("status=" + Uri.EscapeDataString(status));
        if (from is DateTime f) query.Add("from=" + Uri.EscapeDataString(f.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture)));
        if (to is DateTime t) query.Add("to=" + Uri.EscapeDataString(t.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture)));
        string path = query.Count == 0 ? QuotesBase : QuotesBase + "?" + string.Join("&", query);
        using var response = await SendAsync(HttpMethod.Get, path, null, ct, SmallCallTimeout);
        if (response.StatusCode == HttpStatusCode.NotFound)
            throw new SharedProjectsException("Server ei toeta ühiseid pakkumisi. Uuenda peaarvuti programm.", response.StatusCode);
        await EnsureOkAsync(response, ct);
        return await ReadJsonAsync<List<SharedQuoteInfo>>(response, ct) ?? new();
    }

    public async Task<SharedQuoteDetail> GetQuoteAsync(string id, CancellationToken ct = default)
    {
        using var response = await SendAsync(HttpMethod.Get, $"{QuotesBase}/{Escape(id)}", null, ct, QuoteCallTimeout);
        if (response.StatusCode == HttpStatusCode.NotFound)
            throw new SharedProjectsException("Seda pakkumist serveris enam pole (kustutatud?). Värskenda loendit.", response.StatusCode);
        await EnsureOkAsync(response, ct);
        return await ReadJsonAsync<SharedQuoteDetail>(response, ct) ?? throw new SharedProjectsException("Server tagastas tühja pakkumise.");
    }

    /// <summary>Loob või uuendab pakkumise. 409 tagastatakse tulemusena (keegi muutis vahepeal), muu viga visatakse.</summary>
    public async Task<SharedQuoteSaveResult> SaveQuoteAsync(string id, SharedQuoteUpdate quote, CancellationToken ct = default)
    {
        using var response = await SendAsync(HttpMethod.Put, $"{QuotesBase}/{Escape(id)}", JsonContent.Create(quote, options: Json), ct, QuoteCallTimeout);
        if (response.StatusCode == HttpStatusCode.Conflict)
        {
            SharedQuoteInfo? current = null;
            try { current = await response.Content.ReadFromJsonAsync<SharedQuoteInfo>(Json, ct); }
            catch (Exception ex) when (ex is System.Text.Json.JsonException or NotSupportedException or HttpRequestException or IOException) { }
            return new SharedQuoteSaveResult(false, id, quote.Revision, current);
        }
        await EnsureOkAsync(response, ct);
        var saved = await ReadJsonAsync<SaveResponse>(response, ct)
            ?? throw new SharedProjectsException("Server ei tagastanud pakkumise uut versiooni.");
        return new SharedQuoteSaveResult(true, string.IsNullOrEmpty(saved.Id) ? id : saved.Id, saved.Revision, null);
    }

    /// <summary>Serveri antud unikaalne pakkumisnumber (kõigi kasutajate peale).</summary>
    public async Task<string> NextQuoteNumberAsync(CancellationToken ct = default)
    {
        using var response = await SendAsync(HttpMethod.Post, $"{QuotesBase}/next-number", null, ct, SmallCallTimeout);
        await EnsureOkAsync(response, ct);
        var result = await ReadJsonAsync<NextNumberResponse>(response, ct);
        return string.IsNullOrWhiteSpace(result?.QuoteNumber)
            ? throw new SharedProjectsException("Server ei andnud pakkumisnumbrit.") : result.QuoteNumber;
    }

    /// <summary>Kustutab pakkumise serverist (ainult administraator; muidu 403).</summary>
    public async Task DeleteQuoteAsync(string id, CancellationToken ct = default)
    {
        using var response = await SendAsync(HttpMethod.Delete, $"{QuotesBase}/{Escape(id)}", null, ct, SmallCallTimeout);
        if (response.StatusCode == HttpStatusCode.NotFound) return;
        if (response.StatusCode == HttpStatusCode.Forbidden)
            throw new SharedProjectsException("Pakkumist saab serverist kustutada ainult administraator.", response.StatusCode);
        await EnsureOkAsync(response, ct);
    }

    private sealed record NextNumberResponse(string QuoteNumber);
}
