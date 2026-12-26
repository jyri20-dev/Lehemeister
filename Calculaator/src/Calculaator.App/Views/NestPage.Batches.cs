using FinestSteelCalculator.App.Wpf.Models;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Services;
using Microsoft.Win32;
using System.IO;
using System.Windows;
using System.Windows.Media;

using MessageBox = FinestSteelCalculator.App.Wpf.Services.LocalizedMessageBox;

namespace FinestSteelCalculator.App.Wpf.Views;

/// <summary>2.7.31 partiid (Jüri 26.10): Nestingu lehe XML ja XLSX mitme partiiga töös – kõigi nestitud partiide lehed ühte faili,
/// igaüks oma masina, materjali ja paksusega. Nestimata partii jääb välja (küsitakse kinnitust).</summary>
public partial class NestPage
{
    /// <summary>Koondekspordi ettevalmistus: ekraanil oleva partii tavalised kontrollid (kui see on nestitud), kõigi partiide
    /// kontroll (<see cref="ProductionBatches.ExportProblems"/>) ja kinnitus nestimata partiide väljajätmiseks. null = katkestatud.</summary>
    private IReadOnlyList<BatchExportData>? PrepareBatchExport(FinalCheckTrigger trigger, string caption)
    {
        if (_isBusy)
        {
            TxtStatus.Text = L("Oota kuni nesting lõpetab arvutamise.", "Wait until nesting has finished.");
            SetStatusKind(StatusKind.Warn);
            return null;
        }
        // Ekraanil olev partii: samad kontrollid mis ühe partiiga töös (lõppkontroll, LTT katvus, paksus, laud, TwinLine).
        if (_sheets.Count > 0 && !TryEnsureExportReady(trigger)) return null;

        if (SharedState.CollectBatchesForExport == null) return null;
        var batches = SharedState.CollectBatchesForExport();
        if (batches == null) return null;                        // põhjus on juba näidatud
        var inputs = batches.Select(b => new ProductionBatches.ExportInput(b.Label, b.Machine, b.Rows.Select(r => r.ToPart()).ToList(),
            b.Sheets, b.TwinLineLayout)).ToList();
        bool english = SharedState.Settings?.Language == "en";
        var problems = ProductionBatches.ExportProblems(inputs, requireNest: true, english);
        // Nestitud detailide paksus (ka nestingusse otse imporditud detailid, mida Kalkulatsiooni ridades pole).
        foreach (var b in batches)
        {
            var noThickness = b.Sheets.SelectMany(s => s.PlacedParts).Where(p => !(p.Part.ThicknessMm > 0) || !double.IsFinite(p.Part.ThicknessMm))
                .Select(p => p.Part.Name).Distinct().ToList();
            if (noThickness.Count > 0)
                problems.Add(L($"{b.Label}: nestitud detailil puudub paksus: ", $"{b.Label}: nested part without thickness: ")
                    + string.Join(", ", noThickness.Take(8)));
        }
        if (problems.Count > 0)
        {
            string message = L($"{caption} peatatud – paranda partiid:\n", $"{caption} stopped – fix the batches:\n") + string.Join("\n", problems.Select(p => "• " + p));
            TxtStatus.Text = problems[0];
            SetStatusKind(StatusKind.Error);
            if (Window.GetWindow(this) is { } owner)
                MessageBox.Show(owner, message, caption, MessageBoxButton.OK, MessageBoxImage.Warning);
            return null;
        }
        // LTT katvus nende partiide masinatega, mida lõppkontroll ei katnud (ekraanil olevat kattis TryEnsureExportReady).
        foreach (var b in batches.Where(b => AsksLttCoverage(trigger) && b.Sheets.Count > 0 && !b.IsActive))
        {
            var ids = b.Sheets.SelectMany(s => s.PlacedParts).Select(p => p.Part.Id).ToHashSet();
            var rows = b.Rows.Where(r => ids.Contains(r.Id)).ToList();
            if (!CalcPage.ConfirmLttCoverage(b.Machine, rows.Count > 0 ? rows : b.Rows))
            {
                TxtStatus.Text = L("Eksport katkestatud: lõikeaeg ei ole LTT tabelist.", "Export cancelled: cutting time is not from the LTT table.");
                SetStatusKind(StatusKind.Warn);
                return null;
            }
        }
        var notNested = ProductionBatches.NotNested(inputs);
        if (notNested.Count > 0)
        {
            var answer = MessageBox.Show(
                L("Need partiid on nestimata ja jäävad failist välja:\n", "These batches are not nested and are left out of the file:\n")
                + string.Join("\n", notNested.Select(n => "• " + n))
                + L("\n\nVajuta „Nesti kõik partiid” (partii päisel nimekirjas parem klõps), et need kaasa võtta. Kas ekspordid ilma nendeta?",
                    "\n\nUse „Nest all batches” (right-click a batch header in the parts list) to include them. Export without them?"),
                caption, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            if (answer != MessageBoxResult.Yes) return null;
        }
        return batches;
    }

    private static string BatchesWarning(IEnumerable<BatchExportData> batches, IReadOnlyList<string>? writerWarnings, bool english)
    {
        var warnings = new List<string>();
        foreach (var b in batches.Where(b => b.Sheets.Count > 0 && b.Machine != null))
        {
            if (CalcPage.IsLttFirst(b.Machine, SharedState.Settings))
            {
                var statuses = b.Sheets.SelectMany(s => s.PlacedParts).Select(p => p.Part).GroupBy(p => p.Id)
                    .Select(g => b.Rows.FirstOrDefault(r => r.Id == g.Key)?.CutTimeStatus ?? g.First().CutTimeStatus);
                var w = CalcPage.LttCoverageWarning(b.Machine, statuses, english,
                    includePierceMissing: writerWarnings == null || !CalcPage.WriterWarnsPierceMissing(writerWarnings));
                if (w != null) warnings.Add($"{b.Label}: {w}");
            }
            if (PricingService.TimeCorrectionWarning(b.Machine, SharedState.Settings, english) is { } corrected)
                warnings.Add($"{b.Label}: {corrected}");
        }
        return warnings.Count == 0 ? string.Empty : " · " + string.Join(" · ", warnings);
    }

    private void ExportXmlAllBatches()
    {
        string caption = L("XML eksport", "XML export");
        var batches = PrepareBatchExport(FinalCheckTrigger.ExportXml, caption);
        if (batches == null) return;
        var dlg = new SaveFileDialog { Filter = "XML fail (*.xml)|*.xml|Kõik failid (*.*)|*.*", FileName = DefaultNestingFileName("xml") };
        if (dlg.ShowDialog() != true) return;
        try
        {
            var xmlBatches = batches.Select(b => new NestingXmlBatch(b.Label, b.Machine?.Name ?? string.Empty,
                b.Machine?.MonitorCodeOrDefault ?? string.Empty, b.Sheets)).ToList();
            var path = NestingXmlExportService.Export(dlg.FileName, xmlBatches);
            int nested = batches.Count(b => b.Sheets.Count > 0);
            string warning = BatchesWarning(batches, null, SharedState.Settings?.Language == "en");
            TxtStatus.Text = L($"XML eksporditud ({nested} partiid, {batches.Sum(b => b.Sheets.Count)} lehte): {Path.GetFileName(path)}",
                $"XML exported ({nested} batches, {batches.Sum(b => b.Sheets.Count)} sheets): {Path.GetFileName(path)}") + warning;
            SetStatusKind(warning.Length > 0 ? StatusKind.Warn : StatusKind.Ok);
            AppLogger.Log("Nesting", $"XML export ({nested} partiid): {path}{warning}");
        }
        catch (Exception ex)
        {
            TxtStatus.Text = L($"XML export ebaõnnestus: {ex.Message}", $"XML export failed: {ex.Message}");
            SetStatusKind(StatusKind.Error);
            AppLogger.LogException("Nesting", ex, "XML export (batches) failed");
        }
    }

    private void ExportXlsxAllBatches()
    {
        string caption = L("XLSX eksport", "XLSX export");
        var batches = PrepareBatchExport(FinalCheckTrigger.ExportXlsx, caption);
        if (batches == null) return;
        List<MonitorSheetJob> jobs;
        try
        {
            jobs = batches.Where(b => b.Sheets.Count > 0).Select(b =>
            {
                var job = NestingXlsxExportService.Prepare(b.Sheets, b.Rows, b.Machine);
                job.BatchLabel = b.Label;
                return job;
            }).ToList();
        }
        catch (Exception ex)
        {
            TxtStatus.Text = L($"XLSX ettevalmistus ebaõnnestus: {ex.Message}", $"XLSX preparation failed: {ex.Message}");
            SetStatusKind(StatusKind.Error);
            AppLogger.LogException("Nesting", ex, "XLSX prepare (batches) failed");
            return;
        }
        // Osaline nest (nesti kogused erinevad partii kalkulatsioonist): küsitakse nagu ühe partiiga töös.
        var partial = jobs.Where(j => j.IsPartial).ToList();
        if (partial.Count > 0 && !(partial.Count == 1 && batches.First(b => b.Label == partial[0].BatchLabel).IsActive && FinalCheckGate.ConfirmedInWindow))
        {
            var answer = MessageBox.Show(string.Join("\n\n", partial.Select(j => $"{j.BatchLabel}: {j.PartialMessage}"))
                    + L("\n\nKas ekspordid ikkagi nesti kogustega?", "\n\nExport with the nested quantities anyway?"),
                L("Osaline nesting", "Partial nesting"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            if (answer != MessageBoxResult.Yes)
            {
                TxtStatus.Text = L("XLSX eksport katkestatud: nesting on OSALINE.", "XLSX export cancelled: nesting is PARTIAL.");
                SetStatusKind(StatusKind.Warn);
                return;
            }
        }
        if (!MonitorDataAccepted(jobs)) return;
        var dlg = new SaveFileDialog { Filter = "Excel fail (*.xlsx)|*.xlsx|Kõik failid (*.*)|*.*", FileName = DefaultNestingFileName("xlsx") };
        // 27.10: selle arvuti ekspordi kaust → küsimata (NestPage.Export.cs MonitorAutoFileName).
        var target = MonitorExportSaver.Choose(dlg, MonitorAutoFileName());
        if (target == null) return;
        try
        {
            var saved = MonitorExportSaver.Write(target, path => NestingXlsxExportService.Export(path, jobs));
            var result = saved.Result;
            string warnings = (result.Warnings.Count + result.ScrapNotes.Count > 0 ? " · " + string.Join(" · ", result.Warnings.Concat(result.ScrapNotes)) : string.Empty)
                + BatchesWarning(batches, result.Warnings, SharedState.Settings?.Language == "en");
            TxtStatus.Text = (result.IsPartial ? "OSALINE · " : string.Empty)
                + L($"XLSX eksporditud ({jobs.Count} partiid): {saved.Path} ({result.SheetRowCount} lehte, {result.PartCount} detaili)",
                    $"XLSX exported ({jobs.Count} batches): {saved.Path} ({result.SheetRowCount} sheets, {result.PartCount} parts)") + warnings
                + MonitorExportSaver.Note(saved);
            ShowMonitorSaveStatus(warnings.Length > 0, saved);
            AppLogger.Log("Nesting", $"XLSX export ({jobs.Count} partiid): {saved.Path}{warnings}");
            OfferConsumeStockRemnants(jobs.SelectMany(j => j.Sheets));   // Jüri 10.11 (jäägiladu): kõigi partiide laojäägid kasutatuks
        }
        catch (Exception ex)
        {
            TxtStatus.Text = L($"XLSX export ebaõnnestus: {ex.Message}", $"XLSX export failed: {ex.Message}");
            SetStatusKind(StatusKind.Error);
            AppLogger.LogException("Nesting", ex, "XLSX export (batches) failed");
        }
    }
}
