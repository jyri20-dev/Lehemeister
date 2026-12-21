using System.IO;
using System.Windows;
using FinestSteelCalculator.App.Wpf.Models;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.App.Wpf.Views
{
    /// <summary>What an STEP import ended with (for the log, the summary and tests).</summary>
    internal enum StepImportOutcome
    {
        /// <summary>Rows were added (or the user chose nothing that could be added).</summary>
        Done,
        /// <summary>The STEP component or the Python runtime is not installed: a message points to Setup-Import.cmd step.</summary>
        RuntimeMissing,
        /// <summary>The analysis could not be done (the worker could not start, an unexpected error): a message says why.</summary>
        Failed,
        /// <summary>The user cancelled the analysis or the parts dialog.</summary>
        Cancelled,
        /// <summary>The table was cleared while the rows were being added (new or opened project).</summary>
        Interrupted,
    }

    internal sealed record StepImportResult(StepImportOutcome Outcome, int Added = 0, int Duplicates = 0, int SkippedBent = 0, int SkippedOther = 0,
        int FailedFiles = 0, int FailedParts = 0, StepBatchResult? Batch = null);

    /// <summary>STEP import of sheet-metal parts (coming in 2.7.27): the files go to the Python worker (StepImportService, a separate hidden process),
    /// the user ticks the parts in "STEP-i detailid", and the chosen flat parts become rows through the same loop as the DXF import
    /// (<see cref="AddImportedPartsAsync"/>: duplicate merge, final-check source data, Import column). Bent parts and tubes are listed, not added.</summary>
    public partial class CalcPage
    {
        /// <summary>Largest memory (commit) one worker process may use (Windows job object); the worker normally needs 150–300 MB.</summary>
        private const long StepWorkerMemoryCapBytes = 4L * 1024 * 1024 * 1024;

        internal static bool IsStepFile(string path)
            => Path.GetExtension(path).Equals(".step", StringComparison.OrdinalIgnoreCase) || Path.GetExtension(path).Equals(".stp", StringComparison.OrdinalIgnoreCase);

        private static DxfImportProgressTexts StepProgressTexts(string? language) => new(
            UiLanguage.Translate(StepTexts.ImportTitle, language), UiLanguage.Translate(StepTexts.ProgressHeader, language),
            UiLanguage.Translate(StepTexts.Cancel, language), UiLanguage.Translate(StepTexts.ProgressCancelling, language),
            UiLanguage.Translate(StepTexts.ProgressReading, language));

        /// <summary>Analyses the STEP files with the worker, shows the parts dialog and adds the chosen flat parts to the calculation. Never
        /// throws for an expected problem (missing component, unreadable file, cancel): it tells the user and returns the outcome.</summary>
        internal async Task<StepImportResult> ImportStepFilesAsync(IReadOnlyList<string> files, Window? owner)
        {
            string? language = SharedState.Settings?.Language;
            string title = UiLanguage.Translate(StepTexts.ImportTitle, language);
            void Tell(string text, MessageBoxImage icon)
            {
                if (StepImportHooks.Message is { } hook) hook(text, title, icon);
                else if (owner == null) System.Windows.MessageBox.Show(text, title, MessageBoxButton.OK, icon);
                else System.Windows.MessageBox.Show(owner, text, title, MessageBoxButton.OK, icon);
            }

            var settings = new StepImportSettings { MemoryCapBytes = StepWorkerMemoryCapBytes, Log = message => AppLogger.Log("STEP", message) };
            StepImportService? service;
            StepRuntimeStatus status;
            if (StepImportHooks.ServiceFactory is { } factory) (service, status) = factory(settings);
            else service = StepImportService.TryCreate(out status, settings);
            if (service == null)
            {
                AppLogger.Log("STEP", $"STEP import: töötajat ei saa käivitada ({status.State}).");
                Tell(StepTexts.RuntimeProblem(status.State, language), MessageBoxImage.Warning);
                return new StepImportResult(StepImportOutcome.RuntimeMissing);
            }

            StepBatchResult batch;
            using (var cts = new CancellationTokenSource())
            {
                DxfImportProgress? progress = StepImportHooks.NoProgressWindow ? null : new DxfImportProgress(owner, files.Count, StepProgressTexts(language));
                var reporter = new Progress<StepImportProgress>(p => progress?.Report(Math.Min(p.Done + 1, Math.Max(1, p.Total)), p.CurrentFile ?? ""));
                try
                {
                    using var linked = CancellationTokenSource.CreateLinkedTokenSource(cts.Token, progress?.Token ?? CancellationToken.None);
                    var stepWatch = System.Diagnostics.Stopwatch.StartNew();
                    batch = await service.AnalyzeAsync(files, reporter, linked.Token);
                    UsageTelemetry.Timing("import_step", stepWatch.Elapsed.TotalMilliseconds, $"{files.Count} faili");   // Jüri 28.10 kasutusandmed
                }
                catch (OperationCanceledException)
                {
                    AppLogger.Log("STEP", "STEP import katkestati kasutaja poolt (analüüs).");
                    return new StepImportResult(StepImportOutcome.Cancelled);
                }
                catch (StepRuntimeException ex)
                {
                    AppLogger.Log("STEP", $"STEP import: {ex.Problem}: {ex.Message}");
                    Tell(ex.Problem switch
                    {
                        StepRuntimeProblem.ComponentMissing => StepTexts.Fmt(StepTexts.RuntimeComponentMissing, language),
                        // installed but does not start: the worker's own reason, not the install hint
                        StepRuntimeProblem.ComponentBroken => StepTexts.ComponentBroken(ex.Message, language),
                        _ => StepTexts.Fmt(StepTexts.RuntimeFailed, language, ex.Message),
                    }, MessageBoxImage.Warning);
                    return new StepImportResult(ex.Problem == StepRuntimeProblem.ComponentMissing ? StepImportOutcome.RuntimeMissing : StepImportOutcome.Failed);
                }
                catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException or System.Text.Json.JsonException)
                {
                    AppLogger.LogException("STEP", ex, "STEP import ebaõnnestus");
                    Tell(StepTexts.Fmt(StepTexts.RuntimeFailed, language, ex.Message), MessageBoxImage.Warning);
                    return new StepImportResult(StepImportOutcome.Failed);
                }
                finally { progress?.Dispose(); }
            }

            var dialog = new StepPartsDialog { Owner = owner };
            dialog.Load(batch.Files, batch.Engine);
            bool? accepted = StepImportHooks.ShowParts is { } show ? show(dialog) : dialog.ShowDialog();
            if (accepted != true || dialog.Confirm() != null)
            {
                AppLogger.Log("STEP", "STEP import katkestati detailide dialoogis.");
                return new StepImportResult(StepImportOutcome.Cancelled, Batch: batch);
            }

            double? selectedThickness = TryGetSelectedThickness(out var chosenThickness) ? chosenThickness : null;
            string? materialGroup = CbMaterialGroup.SelectedItem as string, materialMark = CbMaterialMark.SelectedItem as string;
            var parsed = new List<(string File, DxfParseResult Result)>();
            var failed = new List<(string File, string Error)>();
            foreach (var (group, quantity) in dialog.Selected)
            {
                // The row is priced from the entry of the selected material with the STEP's own thickness (GetMaterialForRow): when there is
                // none, the row gets no price (the page never uses the entry of another thickness) and the Import column says so.
                double own = StepPartMapper.OwnThickness(group.Part);
                bool entryMissing = own > 0 && MaterialChosen(materialGroup, materialMark) && FinalCheckInputBuilder.SelectedMaterial(materialGroup, materialMark, own) == null;
                try { parsed.Add((group.FilePath, StepPartMapper.ToParseResult(group, quantity, batch.Engine, language, selectedThickness, entryMissing))); }
                catch (Exception ex) when (ex is InvalidOperationException or InvalidDataException or ArgumentException)
                {
                    failed.Add((group.FilePath, ex.Message));
                    AppLogger.LogException("STEP", ex, $"STEP-detaili ({group.RowName}) kaardistus ebaõnnestus");
                }
            }

            var added = await AddImportedPartsAsync(parsed, failed);
            var groups = StepPartGrouping.Group(batch.Files, dialog.MergeByGeometry);
            int bent = groups.Count(g => g.Part.Class == StepPartClasses.Bent);
            int other = groups.Count(g => !g.Part.IsFlat && g.Part.Class != StepPartClasses.Bent);
            int failedFiles = batch.Files.Count(f => !f.IsOk);
            var result = new StepImportResult(added.Interrupted ? StepImportOutcome.Interrupted : StepImportOutcome.Done, added.Added, added.Duplicates,
                bent, other, failedFiles, failed.Count, batch);
            AppLogger.Log("STEP", $"STEP import: {parsed.Count} detaili valitud, {added.Added} rida lisatud, {added.Duplicates} liidetud; vahele jäetud {bent} painutatud, {other} muud; "
                + $"{failedFiles} faili ei õnnestunud lugeda; {failed.Count} detaili kaardistus ebaõnnestus; mootor {batch.Engine}; {batch.Restarts} taaskäivitust, {batch.Elapsed.TotalSeconds:0.0} s.");
            if (added.Interrupted) return result;

            bool flagged = parsed.Any(p => p.Result.NeedsAttention);
            if (failedFiles > 0 || failed.Count > 0 || bent + other > 0 || flagged)
                Tell(StepSummary(batch, result, failed, flagged, language), failedFiles > 0 || failed.Count > 0 ? MessageBoxImage.Warning : MessageBoxImage.Information);
            return result;
        }

        /// <summary>A material is chosen when both the group and the mark are real choices (not the "— mark —" placeholder).</summary>
        private static bool MaterialChosen(string? group, string? mark)
            => !string.IsNullOrWhiteSpace(group) && !group.StartsWith('—') && !string.IsNullOrWhiteSpace(mark) && !mark.StartsWith('—');

        /// <summary>The Import column of a STEP row says when the selected material has no entry of the row's own thickness (the row gets no price:
        /// the page never uses the entry of another thickness) and when the selected thickness differs: judged against the CURRENT choice every time the
        /// row is calculated (a change of the material, the mark or the thickness, a recalculation after opening a project), not once at import - a
        /// note written at import would go stale.</summary>
        private void UpdateStepLiveNotes(CalcRowItem row, MaterialConfig? material)
        {
            if (!FinalCheckInputBuilder.HasOwnThickness(row))
            {
                row.SetLiveImport("", false);
                return;
            }
            // S0: sildi, korrastaja kausta või käsitsi paksusega DXF-rida saab ainult „kirje puudub” hoiatuse (STEP-i paksuse info on STEP-i oma).
            double? selected = row.SourceType == "STEP" && TryGetSelectedThickness(out var chosen) ? chosen : null;
            bool entryMissing = material == null && MaterialChosen(CbMaterialGroup.SelectedItem as string, CbMaterialMark.SelectedItem as string);
            var notes = StepPartMapper.LiveNotes(row.Thickness, selected, entryMissing, SharedState.Settings?.Language);
            row.SetLiveImport(string.Join("\n", notes.OrderByDescending(n => n.Severity).Select(n => n.ToString())), notes.Any(n => n.Severity >= ImportSeverity.Warning));
        }

        /// <summary>The live notes of every STEP row against the current choice (a project that has just been opened brings only the stored notes).</summary>
        private void RefreshStepLiveNotes()
        {
            foreach (var row in _rows) UpdateStepLiveNotes(row, GetMaterialForRow(row));
        }

        private static string StepSummary(StepBatchResult batch, StepImportResult result, List<(string File, string Error)> failed, bool flagged, string? language)
        {
            const int maxListed = 8;
            var text = new System.Text.StringBuilder();
            text.AppendLine(StepTexts.Fmt(StepTexts.SummaryAdded, language, result.Added, result.Duplicates));
            if (result.SkippedBent + result.SkippedOther + result.FailedFiles > 0)
                text.AppendLine(StepTexts.Fmt(StepTexts.SummarySkipped, language, result.SkippedBent, result.SkippedOther, result.FailedFiles));
            if (flagged) text.AppendLine(StepTexts.Fmt(StepTexts.SummaryPending, language));
            var bad = batch.Files.Where(f => !f.IsOk).Select(f => $"• {Path.GetFileName(f.Path)}: {StepTexts.FileStatus(f, language)}")
                .Concat(failed.Select(f => $"• {Path.GetFileName(f.File)}: {f.Error}")).ToList();
            if (bad.Count > 0)
            {
                text.AppendLine();
                text.AppendLine(StepTexts.Fmt(StepTexts.SummaryFailedFiles, language));
                foreach (string line in bad.Take(maxListed)) text.AppendLine(line);
                if (bad.Count > maxListed) text.AppendLine("…");
            }
            return text.ToString().TrimEnd();
        }
    }
}
