using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.Core.Services;

/// <summary>
/// Jüri 10.11 (jäägiladu): jääkide ladu. Sama liides kahele hoidlale: ühine NAS-i server (tabel <c>remnants</c>, api/v1/remnants –
/// kõik töökohad näevad sama ladu) või ilma serverita selle arvuti fail <c>remnants.json</c>. Vead on <see cref="RemnantStoreException"/>
/// (kasutajale loetav tekst).
/// </summary>
public interface IRemnantStore
{
    /// <summary>true = ühine server; false = selle arvuti ladu.</summary>
    bool IsShared { get; }

    /// <summary>Kõik jäägid (ka kasutatud ja maha kantud), uuemad ees.</summary>
    Task<IReadOnlyList<StockRemnant>> ListAsync(CancellationToken ct = default);

    /// <summary>Uus jääk; ladu annab numbri („J-0012”), autori ja aja. Tühi <see cref="StockRemnant.Id"/> saab uue GUID-i. Võrguta (server
    /// kättesaamatu) jääb kirje saatmata järjekorda ja tuleb tagasi <see cref="StockRemnant.Pending"/>-iga (numbrita).</summary>
    Task<StockRemnant> AddAsync(StockRemnant remnant, CancellationToken ct = default);

    /// <summary>Staatus, asukoht või kasutanud töö (null = jääb samaks).</summary>
    Task<StockRemnant> UpdateAsync(string id, StockRemnantChange change, CancellationToken ct = default);

    /// <summary>Kirje kustutamine (serveris ainult administraator).</summary>
    Task DeleteAsync(string id, CancellationToken ct = default);
}

public sealed class RemnantStoreException : Exception
{
    /// <summary>HTTP staatus (403, 404, 400 …); null = ühenduse viga või kohalik viga.</summary>
    public int? StatusCode { get; }
    public RemnantStoreException(string message, int? statusCode = null, Exception? inner = null) : base(message, inner) => StatusCode = statusCode;
}
