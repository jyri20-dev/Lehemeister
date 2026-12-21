using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Persistence;
using FinestSteelCalculator.Infrastructure.Services;
using FinestSteelCalculator.Infrastructure.Services.Lst;
using System.Globalization;
using System.IO;
using System.Text;

namespace FinestSteelCalculator.App.Wpf.Views.Settings;

/// <summary>
/// Kohalike proprietaarsete tabelite import Seadetest (2.7.16 ptk 8; nupud „Impordi LTT LST-failidest…” ja „Loe PAR-id”):
/// allikaid (LST- ja PAR-kaustad, sh NAS) ainult loetakse, lugemine käib taustalõimes (<see cref="Task.Run(Action)"/>) ja
/// katkestus jätab tulemuse kasutamata (importija ise ei toeta katkestust; tausta lugemine lõpeb omas tempos, midagi ei
/// salvestata). Kokkuvõte (tabelid, programmid, kuupäevad) näidatakse enne kinnitust; salvestus on kohalik fail
/// (ltt_lst.json, bysoft_par.json – .gitignore-is). Serverirežiimis on LST-import keelatud.
/// </summary>
public static class CutTimeImports
{
    /// <summary>Ühise serveri režiim (LTT tabelid tulevad serverist → kohalikku LST-importi ei tehta).</summary>
    public static bool ServerMode(ISettingsRepository? repo) => repo is SettingsRepository { UsesSharedServer: true };

    /// <summary>LST-tabeli (ltt_lst.json) info: ridade arv, grupid, viimase programmi kuupäev; puudumisel mis siis juhtub.</summary>
    public static string LstInfo(CuttingParameterTable? lst)
    {
        if (lst == null || lst.RowCount == 0)
            return "LST-tabel (ltt_lst.json) puudub: LST-allikaga masin kasutab rpt-ridu ja aeg on märgitud „LTT kontrollimata”.";
        var dates = lst.Rows.Select(r => r.LastDate).Where(d => !string.IsNullOrWhiteSpace(d)).OrderBy(d => d, StringComparer.Ordinal).ToList();
        var groups = lst.Rows.Select(r => $"{r.Group} {r.PowerW} W").Distinct().OrderBy(g => g, StringComparer.Ordinal).ToList();
        string date = dates.Count > 0 ? $"; programmid {dates[0]} … {dates[^1]}" : string.Empty;
        string imported = string.IsNullOrWhiteSpace(lst.ImportedAt) ? string.Empty : $"; imporditud {lst.ImportedAt}";
        return $"LST-tabel (ltt_lst.json): {lst.RowCount} rida ({string.Join(", ", groups)}){date}{imported}";
    }

    /// <summary>Loeb LST-failid taustalõimes; <paramref name="ct"/> katkestus → null (tulemus jäetakse kasutamata).</summary>
    public static async Task<(CuttingParameterTable Table, LstImportReport Report)?> ImportLstAsync(IReadOnlyList<string> folders,
        IReadOnlyList<(string Group, int PowerW)>? machines, string[]? templateColumns, CancellationToken ct)
    {
        var options = new LstImportOptions
        {
            Machines = (machines ?? Array.Empty<(string, int)>()).ToList(),
            TemplateColumns = templateColumns is { Length: > 0 } ? templateColumns : null,
        };
        var work = Task.Run(() => LstLttImporter.Import(folders, options));
        try { return await work.WaitAsync(ct); }
        catch (OperationCanceledException) { return null; }
    }

    /// <summary>LST-impordi kokkuvõte kinnituseks: tabelite ja programmide arv grupi kaupa ning kuupäevavahemik.</summary>
    public static string LstSummary(CuttingParameterTable table, LstImportReport report)
    {
        var ci = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        sb.AppendLine($"Tabeleid: {table.RowCount}, programme: {report.ProgramsRead}, faile: {report.FilesScanned}.");
        foreach (var g in report.Groups)
            sb.AppendLine($"  {g.Group} {g.PowerW} W{(g.MachineId.Length > 0 ? " (" + g.MachineId + ")" : "")}: {g.Tables} tabelit, {g.Programs} programmi, "
                          + $"{(g.FirstDate is { } a ? a.ToString("yyyy-MM-dd", ci) : "?")} … {(g.LastDate is { } b ? b.ToString("yyyy-MM-dd", ci) : "?")}");
        if (report.SkippedFiles.Count > 0)
            sb.AppendLine($"Vahele jäetud faile: {report.SkippedFiles.Count} (esimene: {report.SkippedFiles[0].File} – {report.SkippedFiles[0].Reason}).");
        return sb.ToString().TrimEnd();
    }

    /// <summary>Kirjutab LST-tabeli kohalikku ConfigData\ltt_lst.json-i (asendab ainult samade gruppide ja võimsuste read).</summary>
    public static CuttingParameterTable SaveLst(CuttingParameterTable table, string configDir)
        => LstLttImporter.Save(table, Path.Combine(configDir, SettingsRepository.LstCuttingParametersFileName));

    /// <summary>Loeb masina PAR-failid ja reeglistikud taustalõimes; katkestus → null.</summary>
    public static async Task<(BySoftParTable Table, BySoftParImportReport Report)?> ImportParAsync(string machineId, string parFolder,
        string ruleFolder, CancellationToken ct)
    {
        var work = Task.Run(() => BySoftParImporter.Import(machineId, parFolder, ruleFolder));
        try { return await work.WaitAsync(ct); }
        catch (OperationCanceledException) { return null; }
    }

    /// <summary>PAR-impordi kokkuvõte kinnituseks.</summary>
    public static string ParSummary(BySoftParImportReport report)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"PAR-faile leitud: {report.ParFilesFound}, kasutatud: {report.FilesUsed}, ridu: {report.RowCount}, reeglistiku ridu: {report.RuleCount}.");
        if (report.RuleSets.Count > 0) sb.AppendLine($"Reeglistikud: {string.Join(", ", report.RuleSets)}.");
        if (report.Skipped.Count > 0) sb.AppendLine($"Vahele jäetud: {report.Skipped.Count} (esimene: {report.Skipped[0].File} – {report.Skipped[0].Reason}).");
        foreach (var w in report.Warnings.Take(5)) sb.AppendLine("Hoiatus: " + w);
        return sb.ToString().TrimEnd();
    }
}
