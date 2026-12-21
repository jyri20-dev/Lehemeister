using ClosedXML.Excel;
using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.Infrastructure.Services.Monitor;

/// <summary>
/// Monitori „Table p. 1” xlsx fail – <see cref="IMonitorExporter"/> ainus teostus (2.7.16 ptk 6.4). Ümbritseb täpselt 2.7.15
/// <c>NestingXlsxExportService.Export</c> sammud: <see cref="MonitorSheetWriter.Write"/> uude töövihikusse → kausta loomine →
/// <c>XLWorkbook.SaveAs</c>. Fail on seega baidi- ja rakutasemel sama mis 2.7.15-s (kontroll <c>tests\Monitor.Export</c>).
/// Võrku ei saadeta midagi.
/// </summary>
public sealed class MonitorXlsxFileExporter : IMonitorExporter
{
    public const string ExporterId = "xlsx-file";

    public string Id => ExporterId;

    public string DisplayName => "Monitori xlsx fail (Table p. 1)";

    /// <summary>Fail on alati kasutatav.</summary>
    public bool IsAvailable(AppSettings settings) => true;

    /// <summary>Kirjutab faili ja tagastab 2.7.15 kirjutamise tulemuse (ridade arv, lehtede read, detailid, OSALINE, hoiatused).
    /// Kirjutamise viga (tee, õigused, avatud fail) visatakse edasi nagu 2.7.15-s.</summary>
    public MonitorSheetResult WriteFile(MonitorSheetJob job, string filePath)
    {
        ArgumentNullException.ThrowIfNull(job);
        return WriteFile(new[] { job }, filePath);
    }

    /// <summary>2.7.31 (partiid): kõik partiid ühte faili ühele "Table p. 1" lehele (<see cref="MonitorSheetWriter.Write(IXLWorkbook, IReadOnlyList{MonitorSheetJob})"/>).</summary>
    public MonitorSheetResult WriteFile(IReadOnlyList<MonitorSheetJob> jobs, string filePath)
    {
        ArgumentNullException.ThrowIfNull(jobs);
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        using var wb = new XLWorkbook();
        var result = MonitorSheetWriter.Write(wb, jobs);

        var dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrWhiteSpace(dir))
            Directory.CreateDirectory(dir);
        wb.SaveAs(filePath);
        return result;
    }

    /// <summary>Kirjutab faili <see cref="MonitorExportTarget.FilePath"/>. Tee puudumine või kirjutamise viga → <c>Success = false</c> ja
    /// põhjus hoiatuste lõpus (töö hoiatused jäävad ette).</summary>
    public Task<MonitorExportResult> ExportAsync(MonitorSheetJob job, MonitorExportTarget target, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(target);
        ct.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(target.FilePath))
            return Task.FromResult(new MonitorExportResult(false, 0, job.Warnings.Append("Monitori xlsx faili tee puudub").ToList(), null));
        try
        {
            var result = WriteFile(job, target.FilePath);
            return Task.FromResult(new MonitorExportResult(true, result.RowCount, result.Warnings, target.FilePath));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return Task.FromResult(new MonitorExportResult(false, 0,
                job.Warnings.Append($"Monitori xlsx faili ei saanud kirjutada: {ex.Message}").ToList(), null));
        }
    }
}
