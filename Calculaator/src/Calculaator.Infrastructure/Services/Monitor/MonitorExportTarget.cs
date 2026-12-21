namespace FinestSteelCalculator.Infrastructure.Services.Monitor;

/// <summary>Ekspordi sihtkoht: faili teostusel xlsx faili tee (kohustuslik); tulevasel API teostusel null (sihtkoht tuleb seadetest).</summary>
public sealed record MonitorExportTarget(string? FilePath);
