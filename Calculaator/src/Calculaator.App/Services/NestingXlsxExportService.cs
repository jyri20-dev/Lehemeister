using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Infrastructure.Services;
using FinestSteelCalculator.Infrastructure.Services.Monitor;
using System.IO;

namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>
/// Nesting lehe "Ekspordi XLSX" nupu väljund. Toodab ÜHE lehega faili, mis vastab kliendi näidisfailile
/// (TruTops Calculate'i "Table p. 1") — Monitor ERP loeb seda importfailina ja ei tunnista lisalehti ega
/// päiserea vormindust, seega siin ei ole midagi peale "Table p. 1" lehe. Lehe sisu ja vormingu kirjutab
/// <see cref="MonitorSheetWriter"/> (sama kirjutaja on Kalkulatsiooni Excelis); siin on ainult nestist tulenev:
/// detaili kogus = nestis toodetud eksemplarid (PlacedParts × RepeatCount), mida võrreldakse Kalkulatsiooni
/// ridade kogustega — erinevus tähendab OSALIST nesti, mille kohta Nesting leht küsib enne kirjutamist kinnitust.
/// Faili kirjutab <see cref="MonitorXlsxFileExporter"/> (2.7.16 <see cref="IMonitorExporter"/>, ptk 6.4; fail sama mis 2.7.15-s,
/// midagi ei saadeta).
/// </summary>
public static class NestingXlsxExportService
{
    private static readonly MonitorXlsxFileExporter FileExporter = new();

    /// <summary>Koostab ekspordi praegusest nestist ja Kalkulatsiooni ridadest (oodatavad kogused ning valitud masina
    /// lõikeaeg/olek/kaal — nestis olev koopia võib olla vana või projektifailist ilma kaaluta); ei kirjuta midagi.</summary>
    public static MonitorSheetJob Prepare(IReadOnlyList<NestSheet> sheets)
        => Prepare(sheets, SharedState.CalcRows.ToList(), SharedState.Machines.FirstOrDefault(m => m.Id == SharedState.SelectedMachineId));

    /// <summary>2.7.31 (partiid): ühe partii töö – selle partii lehed, read ja masin (mitte ekraanil olev valik).</summary>
    public static MonitorSheetJob Prepare(IReadOnlyList<NestSheet> sheets, IReadOnlyList<Models.CalcRowItem> rows, MachineConfig? machine)
    {
        if (sheets.SelectMany(s => s.PlacedParts).Any(p => p.Part.IsEstimateOnly))
            throw new InvalidDataException("Hinnangulist PDF-i mõõdumudelit ei saa saata Monitori tootmisandmetena.");
        var calcRows = rows.Select(r => r.ToPart()).ToList();
        string company = string.IsNullOrWhiteSpace(SharedState.SelectedClientName)
            ? SharedState.Settings.MonitorCompanyName : SharedState.SelectedClientName;
        var job = MonitorSheetWriter.FromNest(sheets, calcRows, SharedState.Materials, machine, company);
        // 2.7.37: praak % (xlsx veerg B ja Pistik) arvutatakse sama jäägireegliga, mida näitab Nestingu leht (partiil oma salvestatud reegel).
        job.Trim = NestTrimState.For(sheets);
        // Inimfaktor läheb xlsx aegadesse AINULT Seadete lülitiga; vaikimisi ajad = TruTops. 2.7.16 (ptk 6.3): human_factor.json
        // laadimata või masin legacy-režiimis → 2.7.15 (handling_*); kaalupõhine → ainult kinnitatud ajad (muidu hoiatus).
        if (SharedState.Settings.HumanFactorInMonitor)
            MonitorSheetWriter.ApplyHumanFactor(job, machine, SharedState.HumanFactor);
        return job;
    }

    /// <summary>Kirjutab "Table p. 1" faili (<see cref="MonitorXlsxFileExporter"/>) ja tagastab kirjutamise tulemuse.</summary>
    public static MonitorSheetResult Export(string filePath, MonitorSheetJob job)
        => FileExporter.WriteFile(job, filePath);

    /// <summary>2.7.31 (partiid): kõik partiid ühte faili, ühele "Table p. 1" lehele.</summary>
    public static MonitorSheetResult Export(string filePath, IReadOnlyList<MonitorSheetJob> jobs)
        => FileExporter.WriteFile(jobs, filePath);
}
