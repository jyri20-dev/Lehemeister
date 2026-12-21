namespace FinestSteelCalculator.Infrastructure.Services.Monitor;

/// <summary>Ekspordi tulemus: õnnestus, kirjutatud ridu, hoiatused (töö hoiatused + ekspordi viga) ja asukoht (faili tee; API: dokumendi viide).</summary>
public sealed record MonitorExportResult(bool Success, int Rows, IReadOnlyList<string> Warnings, string? Location);
