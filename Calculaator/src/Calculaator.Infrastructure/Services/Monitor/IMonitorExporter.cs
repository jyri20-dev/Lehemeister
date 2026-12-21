using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.Infrastructure.Services.Monitor;

/// <summary>
/// Monitori ekspordi viis (2.7.16 spetsifikatsioon ptk 6.4, otsus D9). Ainus teostus on <see cref="MonitorXlsxFileExporter"/>:
/// „Table p. 1” xlsx fail (<see cref="MonitorSheetWriter.Write"/> + salvestus), vorm muutumatu (kuldfailitest
/// <c>tests\Monitor.Export\Golden</c>). <b>Midagi ei saadeta kuhugi.</b>
/// <para>Tulevane Monitori API teostus (nt <c>MonitorApiExporter</c>) tehakse hiljem ja ainult Jüri otsusel (K12):</para>
/// <list type="bullet">
/// <item>see aktiveerub AINULT siis, kui <c>settings.json</c> <c>monitor_api_enabled</c> on sees JA Seadetes tehtud ühenduse test on
///   läbitud (<see cref="IsAvailable"/> tagastab muidu false ja kutsuja kasutab xlsx faili);</item>
/// <item>parool hoitakse Windowsi DPAPI-ga (<c>ProtectedData</c>, CurrentUser) kaustas <c>%LOCALAPPDATA%</c>, mitte settings.json-is
///   ega seadete paketis;</item>
/// <item>live-Monitori ei testita ega puututa: vaja on Monitori testkeskkonda, dokumentatsiooni ja testkasutajat (K12); automaattestid
///   kasutavad ainult faili teostust.</item>
/// </list>
/// </summary>
public interface IMonitorExporter
{
    /// <summary>Püsiv id, nt <c>"xlsx-file"</c>.</summary>
    string Id { get; }

    /// <summary>Kasutajale näidatav nimi, nt „Monitori xlsx fail (Table p. 1)”.</summary>
    string DisplayName { get; }

    /// <summary>Kas see viis on praeguste seadetega kasutatav (fail: alati; API: <c>monitor_api_enabled</c> + läbitud ühenduse test).</summary>
    bool IsAvailable(AppSettings settings);

    /// <summary>Ekspordib valmis töö (<see cref="MonitorSheetWriter.FromNest"/> / <see cref="MonitorSheetWriter.FromParts"/>, vajadusel
    /// <see cref="MonitorSheetWriter.ApplyHumanFactor(MonitorSheetJob, MachineConfig?, HumanFactorConfig?)"/>) sihtkohta.</summary>
    Task<MonitorExportResult> ExportAsync(MonitorSheetJob job, MonitorExportTarget target, CancellationToken ct = default);
}
