using System.Text.Json.Serialization;

namespace FinestSteelCalculator.Core.Models;

/// <summary>
/// Jüri 10.11 (jäägiladu): üks laos olev jäägileht – nestingu lehelt äralõigatud kasutatav ristkülik, mida saab hiljem uuesti nestida.
/// Ristkülik on alati <see cref="WidthMm"/> ≥ <see cref="HeightMm"/> (pikem külg ees, nagu Lehe formaatides). Ühine NAS-i server hoiab
/// kirjeid tabelis <c>remnants</c> (api/v1/remnants), ilma serverita on need selle arvuti failis <c>remnants.json</c>.
/// </summary>
public sealed class StockRemnant
{
    /// <summary>Kirje tunnus (GUID, väiketähed sidekriipsudega). Annab klient – võrguta salvestatud jääk saadetakse hiljem sama tunnusega.</summary>
    public string Id { get; set; } = string.Empty;
    /// <summary>Inimese number „J-0012” (annab server või kohalik ladu). Tühi = veel saatmata (võrguta salvestatud).</summary>
    public string Number { get; set; } = string.Empty;
    public string MaterialKey { get; set; } = string.Empty;
    /// <summary>Materjali nimi kasutajale (nt „5 mm S355”).</summary>
    public string MaterialName { get; set; } = string.Empty;
    public double ThicknessMm { get; set; }
    /// <summary>Pikem külg mm.</summary>
    public double WidthMm { get; set; }
    /// <summary>Lühem külg mm.</summary>
    public double HeightMm { get; set; }
    public double WeightKg { get; set; }
    /// <summary>Kust jääk tuli: projekt (töö nimi), partii, lehe number (1…) ja aeg/autor.</summary>
    public string SourceProject { get; set; } = string.Empty;
    public string SourceBatch { get; set; } = string.Empty;
    public int SourceSheet { get; set; }
    /// <summary>Lehe paigutuse sõrmejälg (<see cref="Geometry.StockRemnants.SourceKey"/>): sama paigutuse jääki teist korda salvestades hoiatatakse.</summary>
    public string SourceKey { get; set; } = string.Empty;
    public string Author { get; set; } = string.Empty;
    /// <summary>UTC ISO 8601 (yyyy-MM-ddTHH:mm:ss.fffZ).</summary>
    public string CreatedAt { get; set; } = string.Empty;
    /// <summary><see cref="StockRemnantStatus"/>: laos, reserveeritud, kasutatud, maha kantud.</summary>
    public string Status { get; set; } = StockRemnantStatus.InStock;
    /// <summary>Asukoha märkus („riiul 3”).</summary>
    public string Location { get; set; } = string.Empty;
    /// <summary>Töö, millele jääk kasutati (staatus „kasutatud”).</summary>
    public string UsedProject { get; set; } = string.Empty;
    public string UsedAt { get; set; } = string.Empty;
    /// <summary>Kelle jaoks jääk on reserveeritud (staatus „reserveeritud”): töö nimi ja selle valiku tunnus (<see cref="Geometry.StockRemnants.ReservationFor"/>);
    /// sama tekst on töö projektis jäägi koopias, nii teab töö, et reserveering on tema oma. Tühi = reserveerija pole teada (nt veebis märgitud).</summary>
    public string ReservedFor { get; set; } = string.Empty;
    public string ModifiedBy { get; set; } = string.Empty;
    public string ModifiedAt { get; set; } = string.Empty;
    public long Revision { get; set; }

    /// <summary>Selles arvutis salvestatud, serverisse veel saatmata (võrguta) – numbrit veel pole, nestingusse seda valida ei saa.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Pending { get; set; }

    [JsonIgnore] public double AreaM2 => Math.Max(0, WidthMm) * Math.Max(0, HeightMm) / 1e6;
    [JsonIgnore] public string SizeText => $"{WidthMm:0}×{HeightMm:0} mm";
    /// <summary>Number või „(saatmata)”.</summary>
    [JsonIgnore] public string DisplayNumber => Number.Length > 0 ? Number : "(saatmata)";

    public StockRemnant Clone() => (StockRemnant)MemberwiseClone();
}

/// <summary>Jäägi staatused (salvestatakse eestikeelsete koodidena, nagu omanik need nimetas).</summary>
public static class StockRemnantStatus
{
    public const string InStock = "laos", Reserved = "reserveeritud", Used = "kasutatud", WrittenOff = "maha kantud";
    public static readonly string[] All = { InStock, Reserved, Used, WrittenOff };

    public static bool IsKnown(string? status) => All.Contains(status ?? string.Empty, StringComparer.Ordinal);

    public static string Label(string? status, bool english = false) => status switch
    {
        InStock => english ? "In stock" : "Laos",
        Reserved => english ? "Reserved" : "Reserveeritud",
        Used => english ? "Used" : "Kasutatud",
        WrittenOff => english ? "Written off" : "Maha kantud",
        _ => status ?? string.Empty,
    };
}

/// <summary>Jäägi muudatus (null = väli jääb samaks).</summary>
/// <param name="ExpectedRevision">Kirje versioon, mida muutja nägi; teine versioon laos = konflikt (409), keegi muutis vahepeal.</param>
/// <param name="Job">Muutev töö (reserveeringu tunnus, <see cref="StockRemnant.ReservedFor"/>): „reserveeritud” paneb selle reserveerijaks; „kasutatud”
/// ja tagasi „laos” on lubatud ainult siis, kui jääk pole teise töö reserveeringus. null = käsitsi muutmine (veeb): reserveerijat ei kontrollita.</param>
public sealed record StockRemnantChange(string? Status = null, string? Location = null, string? UsedProject = null, long? ExpectedRevision = null, string? Job = null);
