using FinestSteelCalculator.App.Wpf.Models;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Services;
using Microsoft.Win32;
using System.Windows;

using MessageBox = FinestSteelCalculator.App.Wpf.Services.LocalizedMessageBox;

namespace FinestSteelCalculator.App.Wpf.Views
{
    /// <summary>2.7.31 partiid (Jüri 26.10): Kalkulatsiooni „Ekspordi Excel” mitme partiiga töös – kõik partiid (igaüks oma masina,
    /// materjali ja paksusega) ühte Monitori faili (<see cref="ExcelExportService.ExportBatches"/>).</summary>
    public partial class CalcPage
    {
        private static bool BatchEnglish => SharedState.Settings?.Language == "en";
        private static string BT(string et, string en) => BatchEnglish ? en : et;

        /// <summary>Mitme partiiga töö Excel. Ekraanil oleval partiil käivad samad kontrollid mis varem (valikud, lõppkontroll); kõigil
        /// partiidel kontrollitakse masinat, paksust, materjali, hinnangulist mõõdumudelit, lehe mahtumist ja TwinLine'i
        /// (<see cref="ProductionBatches.ExportProblems"/>), LTT katvust küsitakse iga partii masina kohta.</summary>
        private void ExportExcelAllBatches()
        {
            // 2.7.32 (kiri p 2.1.3.2): ekraanil oleva partii nesting peab olema ajakohane (sama kontroll mis nestingu XLSX ekspordil).
            if (StopForStaleNest()) return;
            if (_rows.Count > 0)
            {
                if (!HasRequiredSelections()) return;
                if (!EnsureExcelExportChecked()) return;
            }
            if (SharedState.CollectBatchesForExport == null) return;
            var batches = SharedState.CollectBatchesForExport();
            if (batches == null) return;                         // põhjus on juba näidatud (nesting arvutab, partiid ei saanud avada)
            if (batches.All(b => b.Rows.Count == 0))
            {
                MessageBox.Show(BT("Pole midagi eksportida.", "Nothing to export."), BT("Tühi", "Empty"),
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var inputs = batches.Select(b => new ProductionBatches.ExportInput(b.Label, b.Machine, b.Rows.Select(r => r.ToPart()).ToList(),
                b.Sheets, b.TwinLineLayout)).ToList();
            var problems = ProductionBatches.ExportProblems(inputs, requireNest: false, BatchEnglish);
            if (problems.Count > 0)
            {
                MessageBox.Show(BT("Excel eksport peatatud – paranda partiid:\n", "Excel export stopped – fix the batches:\n")
                    + string.Join("\n", problems.Select(p => "• " + p)),
                    BT("Partiid", "Batches"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            // LTT katvus iga partii masina kohta (ekraanil oleva partii kinnitatud lõppkontroll kattis selle juba).
            foreach (var b in batches.Where(b => b.Rows.Count > 0 && !(b.IsActive && FinalCheckGate.ConfirmedForCurrentInput)))
                if (!ConfirmLttCoverage(b.Machine, b.Rows)) return;
            if (!MonitorDataGate.Confirm(Window.GetWindow(this) ?? HostWindow, batches.Where(b => b.Rows.Count > 0).SelectMany(b =>
                    MonitorSheetWriter.DataErrors(b.Rows.Select(r => MonitorPartLine.From(r.ToPart(), r.Quantity)), SharedState.Materials, b.Machine?.MonitorCodeOrDefault ?? string.Empty)
                        .Select(error => $"{b.Label}: {error}")).ToList())) return;

            var dlg = new SaveFileDialog
            {
                Title = BT("Salvesta Excel fail", "Save Excel file"),
                Filter = "Excel (*.xlsx)|*.xlsx",
                DefaultExt = ".xlsx",
                FileName = $"FinestSteel_{DateTime.Now:yyyyMMdd_HHmm}"
            };
            // 27.10: selle arvuti ekspordi kaust → küsimata.
            var target = MonitorExportSaver.Choose(dlg, CalcExcelAutoFileName());
            if (target == null) return;

            try
            {
                var saved = MonitorExportSaver.Write(target, path => ExcelExportService.ExportBatches(path, batches, SharedState.Settings));
                var monitor = saved.Result;
                var allWarnings = monitor.Warnings.Concat(monitor.ScrapNotes).ToList();   // 2.7.37: ka veeru B praagi märkused
                foreach (var b in batches.Where(b => b.Rows.Count > 0 && b.Machine != null))
                {
                    if (IsLttFirst(b.Machine, SharedState.Settings))
                        allWarnings.AddRange(LttCoverageWarnings(b.Machine, b.Rows.Select(r => r.CutTimeStatus), BatchEnglish,
                            includePierceMissing: !WriterWarnsPierceMissing(monitor.Warnings)).Select(w => $"{b.Label}: {w}"));
                    if (PricingService.TimeCorrectionWarning(b.Machine, SharedState.Settings) is { } corrected)
                        allWarnings.Add($"{b.Label}: {corrected}");
                }
                int used = batches.Count(b => b.Rows.Count > 0);
                string warnings = allWarnings.Count > 0
                    ? "\n\nTable p. 1 " + BT("hoiatused", "warnings") + ":\n" + string.Join("\n", allWarnings.Select(w => "• " + w))
                    : string.Empty;
                AppLogger.Log("Export", $"Excel salvestatud ({used} partiid): {saved.Path}" + (allWarnings.Count > 0 ? " · " + string.Join(" · ", allWarnings) : ""));
                var res = MessageBox.Show(BT($"Excel eksporditud ({used} partiid ühes failis):\n", $"Excel exported ({used} batches in one file):\n")
                    + saved.Path + CalcExcelSaveNote(saved) + warnings + BT("\n\nAva fail?", "\n\nOpen the file?"), BT("Valmis", "Done"),
                    MessageBoxButton.YesNo, allWarnings.Count > 0 || saved.MissingFolder != null ? MessageBoxImage.Warning : MessageBoxImage.Information);
                if (res == MessageBoxResult.Yes)
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo { FileName = saved.Path, UseShellExecute = true });
            }
            catch (Exception ex)
            {
                AppLogger.LogException("Export", ex, "Partiide Excel eksport ebaõnnestus");
                MessageBox.Show(BT($"Excel eksport ebaõnnestus:\n{ex.Message}", $"Excel export failed:\n{ex.Message}"),
                    BT("Viga", "Error"), MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>27.10: Kalkulatsiooni Exceli küsimata salvestuse nimi <c>&lt;Klient&gt;_&lt;yyyy-MM-dd_HHmm&gt;_kalkulatsioon.xlsx</c>
        /// (Nestingu XLSX-ist eristamiseks); kliendita senine vaikenimi.</summary>
        private static string CalcExcelAutoFileName()
        {
            var now = DateTime.Now;
            return ExportFileNames.AutoName(SharedState.SelectedClientName, now, "kalkulatsioon", "xlsx") ?? $"FinestSteel_{now:yyyyMMdd_HHmm}.xlsx";
        }

        /// <summary>Valmis-teate lisa: kättesaamatu ekspordi kaust või ühekordne Seadete vihje (eraldi lõiguna); tühi, kui pole.</summary>
        private static string CalcExcelSaveNote<T>(MonitorExportSaver.Saved<T> saved)
        {
            string note = MonitorExportSaver.Note(saved).TrimStart(' ', '·').Trim();
            return note.Length == 0 ? string.Empty : "\n\n" + note;
        }
    }
}
