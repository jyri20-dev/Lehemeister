using FinestSteelCalculator.App.Wpf.Models;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using Microsoft.Win32;
using System.IO;
using System.Windows;

using MessageBox = FinestSteelCalculator.App.Wpf.Services.LocalizedMessageBox;

namespace FinestSteelCalculator.App.Wpf.Views;

/// <summary>Kiri p 1.1 (mitu materjali ühes pakkumises): PDF ja DXF mitme partiiga töös nagu XML/XLSX (NestPage.Batches.cs) – samad
/// eelkontrollid iga partii kohta (<see cref="PrepareBatchExport"/>), PDF = üks dokument kõigi nestitud partiide lehtedega (partii päises,
/// kokkuvõttes masin, materjal ja paksus), DXF = üks fail partii kohta valitud kausta (partii failinimes).</summary>
public partial class NestPage
{
    private void ExportPdfAllBatches()
    {
        bool english = SharedState.Settings?.Language == "en";
        string caption = L("PDF eksport", "PDF export");
        var batches = PrepareBatchExport(FinalCheckTrigger.ExportPdf, caption);
        if (batches == null) return;
        var nested = batches.Where(b => b.Sheets.Count > 0).ToList();
        if (nested.Count == 0)
        {
            TxtStatus.Text = L("Arvuta enne PDF eksporti nesting.", "Calculate nesting before exporting a PDF.");
            SetStatusKind(StatusKind.Warn);
            return;
        }
        var optionsDialog = new PdfExportOptionsDialog { Owner = Window.GetWindow(this) };
        if (optionsDialog.ShowDialog() != true) return;
        var options = optionsDialog.Options;
        var dlg = new SaveFileDialog
        {
            Filter = english ? "PDF report (*.pdf)|*.pdf" : "PDF aruanne (*.pdf)|*.pdf",
            FileName = options.HasHiddenFields ? Path.ChangeExtension(DefaultNestingFileName("pdf"), null) + "_kliendile.pdf"
                                  : DefaultNestingFileName("pdf")
        };
        if (dlg.ShowDialog() != true) return;
        try
        {
            var pdfBatches = nested.Select(b =>
            {
                var rules = BatchLayoutRules(b);
                return new NestingPdfExportService.Batch(L($"PARTII {b.Number}", $"BATCH {b.Number}"), b.Sheets,
                    b.Machine?.Name ?? L("Määramata", "Not specified"), b.Machine, rules.Gap, rules.Margin, rules.TwinLine, rules.BeamMm,
                    b.Rows.Select(row => row.ToPart()).ToList(), BatchJobTime(b));
            }).ToList();
            NestingPdfExportService.ExportBatches(dlg.FileName, pdfBatches, SharedState.SelectedClientName, options.HideCutTime,
                SharedState.Settings, options);
            string warning = BatchesWarning(nested, null, english);
            int layouts = nested.Sum(b => b.Sheets.Count);
            TxtStatus.Text = L($"PDF eksporditud ({nested.Count} partiid, {layouts} paigutust): {Path.GetFileName(dlg.FileName)}",
                $"PDF exported ({nested.Count} batches, {layouts} layouts): {Path.GetFileName(dlg.FileName)}") + warning;
            SetStatusKind(warning.Length > 0 ? StatusKind.Warn : StatusKind.Ok);
            AppLogger.Log("Nesting", $"PDF export ({nested.Count} partiid): {dlg.FileName}{warning}");
        }
        catch (Exception ex)
        {
            TxtStatus.Text = L("PDF eksport ebaõnnestus: ", "PDF export failed: ") + ex.Message;
            SetStatusKind(StatusKind.Error);
            AppLogger.LogException("Nesting", ex, "PDF export (batches) failed");
        }
    }

    private void ExportDxfAllBatches()
    {
        string caption = L("DXF eksport", "DXF export");
        string client = SharedState.SelectedClientName.Trim();
        if (client.Length == 0)
        {
            MessageBox.Show(L("Vali enne DXF eksporti klient.", "Select a customer before DXF export."), caption,
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var batches = PrepareBatchExport(FinalCheckTrigger.ExportDxf, caption);
        if (batches == null) return;
        var nested = batches.Where(b => b.Sheets.Count > 0).ToList();
        if (nested.Count == 0)
        {
            TxtStatus.Text = L("Arvuta enne nesting.", "Calculate nesting first.");
            SetStatusKind(StatusKind.Warn);
            return;
        }
        // Valitud nimi on failide algus: iga partii oma failiks <algus>_P<N>_<materjal>.dxf samasse kausta.
        var dlg = new SaveFileDialog
        {
            Title = L("DXF: vali kaust ja failinime algus (iga partii eraldi failiks)", "DXF: choose the folder and file name start (one file per batch)"),
            Filter = L("DXF fail (*.dxf)|*.dxf", "DXF file (*.dxf)|*.dxf"),
            FileName = DefaultNestingFileName("dxf"),
            OverwritePrompt = false,
        };
        if (dlg.ShowDialog() != true) return;
        string folder = Path.GetDirectoryName(dlg.FileName) ?? string.Empty;
        string stem = Path.GetFileNameWithoutExtension(dlg.FileName);
        var files = nested.Select(b => (Batch: b, Path: Path.Combine(folder, ExportFileNames.BatchFileName(stem, b.Number, b.Label, "dxf")))).ToList();
        var existing = files.Where(f => File.Exists(f.Path)).Select(f => Path.GetFileName(f.Path)).ToList();
        if (existing.Count > 0 && MessageBox.Show(L("Need failid on juba olemas ja kirjutatakse üle:\n", "These files already exist and will be overwritten:\n")
                + string.Join("\n", existing.Select(f => "• " + f)) + L("\n\nJätka?", "\n\nContinue?"),
                caption, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;
        var written = new List<string>();
        try
        {
            foreach (var (batch, path) in files)
            {
                NestingDxfExportService.Export(path, batch.Sheets, client, DxfMaterialText(batch.Sheets), DateTime.Today);
                written.Add(Path.GetFileName(path));
            }
            TxtStatus.Text = L($"DXF eksporditud ({written.Count} partiid, {nested.Sum(b => b.Sheets.Count)} paigutust): ",
                $"DXF exported ({written.Count} batches, {nested.Sum(b => b.Sheets.Count)} layouts): ") + string.Join(", ", written);
            SetStatusKind(StatusKind.Ok);
            AppLogger.Log("Nesting", $"DXF export ({written.Count} partiid): {folder} · {string.Join(", ", written)}");
        }
        catch (Exception ex)
        {
            TxtStatus.Text = L("DXF eksport ebaõnnestus: ", "DXF export failed: ") + ex.Message
                + (written.Count > 0 ? L($" (valmis enne viga: {string.Join(", ", written)})", $" (written before the error: {string.Join(", ", written)})") : "");
            SetStatusKind(StatusKind.Error);
            AppLogger.LogException("Nesting", ex, "DXF export (batches) failed");
            MessageBox.Show(TxtStatus.Text, caption, MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    /// <summary>DXF-i materjali tekst nagu ühe partiiga ekspordil: „materjal paksus mm” paigutatud detailide järgi.</summary>
    private static string DxfMaterialText(IEnumerable<NestSheet> sheets)
    {
        var materials = sheets.SelectMany(s => s.PlacedParts)
            .Select(p => $"{p.Part.MaterialKey.Trim()} {p.Part.ThicknessMm:0.##} mm".Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        return materials.Length == 0 ? "Materjal määramata" : string.Join(", ", materials);
    }

    /// <summary>Partii paigutuse reeglid PDF-i jaoks: ekraanil olev partii elavatest reeglitest (nagu ühe partiiga), teised partii salvestatud
    /// nestingust (reeglid, millega paigutus arvutati; vanemas olekus lehe väljad).</summary>
    private (double Gap, double Margin, bool TwinLine, double? BeamMm) BatchLayoutRules(BatchExportData b)
    {
        if (b.IsActive)
            return (_layoutRules?.EffectiveGap ?? CurrentGap(), _layoutRules?.Margin ?? TryParseNumber(TxtMargin.Text, 10),
                _layoutRules?.IsTwinLine ?? TwinLineOn, _layoutRules?.TwinLineBeamMm ?? TwinLineBeamFromSettings());
        int index = b.Number - 1;
        var nesting = index >= 0 && index < SharedState.Batches.Count ? SharedState.Batches[index].Snapshot.Nesting : null;
        var rules = nesting?.LayoutRules;
        return (rules?.Gap ?? nesting?.Gap ?? CurrentGap(), rules?.Margin ?? nesting?.Margin ?? 10,
            rules?.TwinLine ?? b.TwinLineLayout, rules?.TwinLineBeamMm ?? TwinLineBeamFromSettings());
    }

    /// <summary>Partii töö koguaeg PDF-i jaoks (sama reegel mis ühe partiiga: kaalupõhine masin, partii enda read ja lehed); null = 2.7.15 read.</summary>
    private static JobTimeBreakdown? BatchJobTime(BatchExportData b)
    {
        if (b.Machine == null || !JobTimeText.IsWeighted(SharedState.HumanFactor, b.Machine)) return null;
        try { return JobTimeService.For(b.Sheets, b.Rows, b.Machine); }
        catch (Exception ex) { AppLogger.Log("Nesting", $"PDF: partii {b.Number} töö koguaega ei arvutatud: {ex.Message}"); return null; }
    }
}
