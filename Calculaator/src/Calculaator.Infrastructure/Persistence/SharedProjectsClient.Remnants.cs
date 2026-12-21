using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.Infrastructure.Persistence;

/// <summary>Jüri 10.11 (jäägiladu): uue jäägi keha (POST api/v1/remnants). <see cref="Id"/> annab klient – võrguta salvestatud jääk
/// saadetakse hiljem sama tunnusega (server: sama id ja autor = juba olemas, korduv saatmine on ohutu).</summary>
public sealed record RemnantCreate(string Id, string MaterialKey, string MaterialName, double ThicknessMm, double WidthMm, double HeightMm,
    double WeightKg, string SourceProject, string SourceBatch, int SourceSheet, string SourceKey, string Location, string Status)
{
    public static RemnantCreate From(StockRemnant r) => new(r.Id, r.MaterialKey ?? "", r.MaterialName ?? "", r.ThicknessMm, r.WidthMm, r.HeightMm,
        r.WeightKg, r.SourceProject ?? "", r.SourceBatch ?? "", r.SourceSheet, r.SourceKey ?? "", r.Location ?? "",
        string.IsNullOrWhiteSpace(r.Status) ? StockRemnantStatus.InStock : r.Status);
}

public sealed partial class SharedProjectsClient
{
    private const string RemnantsBase = "api/v1/remnants";
    private const string TooOld = "Server ei toeta jäägiladu (vanem serveri versioon). Uuenda peaarvuti programm.";

    /// <summary>Kõik jäägid serveris (kõik kasutajad näevad sama ladu), uuemad ees.</summary>
    public async Task<List<StockRemnant>> ListRemnantsAsync(CancellationToken ct = default)
    {
        using var response = await SendAsync(HttpMethod.Get, RemnantsBase, null, ct, SmallCallTimeout);
        if (response.StatusCode == HttpStatusCode.NotFound)
            throw new SharedProjectsException(TooOld, response.StatusCode) { MissingApi = true };
        await EnsureRemnantOkAsync(response, ct, "Jääke ei saanud lugeda");
        return await ReadJsonAsync<List<StockRemnant>>(response, ct) ?? new();
    }

    /// <summary>Uus jääk; server annab numbri (J-0001 …), autori ja aja.</summary>
    public async Task<StockRemnant> CreateRemnantAsync(RemnantCreate remnant, CancellationToken ct = default)
    {
        using var response = await SendAsync(HttpMethod.Post, RemnantsBase, JsonContent.Create(remnant, options: Json), ct, SmallCallTimeout);
        await EnsureRemnantOkAsync(response, ct, "Jääki ei saanud lattu salvestada");
        return await ReadJsonAsync<StockRemnant>(response, ct) ?? throw new SharedProjectsException("Server tagastas tühja jäägi.");
    }

    /// <summary>Staatus, asukoht ja/või kasutanud töö (null = jääb samaks).</summary>
    public async Task<StockRemnant> UpdateRemnantAsync(string id, StockRemnantChange change, CancellationToken ct = default)
    {
        using var response = await SendAsync(HttpMethod.Put, $"{RemnantsBase}/{Escape(id)}", JsonContent.Create(change, options: RemnantSkipNulls), ct, SmallCallTimeout);
        await EnsureRemnantOkAsync(response, ct, "Jääki ei saanud muuta");
        return await ReadJsonAsync<StockRemnant>(response, ct) ?? throw new SharedProjectsException("Server tagastas tühja jäägi.");
    }

    /// <summary>Kustutab jäägi (ainult administraator). Juba kustutatud (404) ei ole viga.</summary>
    public async Task DeleteRemnantAsync(string id, CancellationToken ct = default)
    {
        using var response = await SendAsync(HttpMethod.Delete, $"{RemnantsBase}/{Escape(id)}", null, ct, SmallCallTimeout);
        if (response.StatusCode == HttpStatusCode.NotFound) return;
        await EnsureRemnantOkAsync(response, ct, "Jääki ei saanud kustutada");
    }

    private static async Task EnsureRemnantOkAsync(HttpResponseMessage response, CancellationToken ct, string what)
    {
        if (response.IsSuccessStatusCode) return;
        string detail = await ErrorTextAsync(response, ct);
        switch (response.StatusCode)
        {
            case HttpStatusCode.BadRequest:
                throw new SharedProjectsException($"{what} (400)" + (detail.Length > 0 ? ": " + detail : "."), response.StatusCode);
            case HttpStatusCode.Forbidden:
                throw new SharedProjectsException(detail.Length > 0 ? detail + " (403)" : "Jääke saab kustutada ainult administraator (403).", response.StatusCode);
            case HttpStatusCode.NotFound:
                // Serveri enda „ei leitud” on JSON-i veatekstiga; tühi 404 = marsruuti pole (vanem server).
                if (detail.Length == 0) throw new SharedProjectsException(TooOld, response.StatusCode) { MissingApi = true };
                throw new SharedProjectsException("Seda jääki serveris pole (kustutatud?). Värskenda ladu.", response.StatusCode);
            case HttpStatusCode.Conflict:
                throw new SharedProjectsException(detail.Length > 0 ? detail + " (409)" : "Jääki muudeti vahepeal või see on teise kasutaja nimel (409). Värskenda ladu.", response.StatusCode);
        }
        await EnsureOkAsync(response, ct);
    }

    private static readonly System.Text.Json.JsonSerializerOptions RemnantSkipNulls =
        new(System.Text.Json.JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
}
