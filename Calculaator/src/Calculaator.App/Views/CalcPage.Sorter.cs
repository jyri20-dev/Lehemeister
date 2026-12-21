using System.Globalization;
using System.IO;
using System.Windows;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using Microsoft.Win32;
using MessageBox = FinestSteelCalculator.App.Wpf.Services.LocalizedMessageBox;

namespace FinestSteelCalculator.App.Wpf.Views
{
    /// <summary>
    /// Sorteerija S0: DXF korrastaja väljundkaust kalkulatsiooni ridadeks (<see cref="SorterOutputFolder"/>). Iga fail on üks rida: nimi ja kogus
    /// failinimest, paksus paksuse kaustast rea oma paksusena (allikas „folder”; paksuse üldvalik seda üle ei kirjuta). Kausta „Paksuseta” read
    /// jäävad paksuseta (punased), kuni operaator paksuse valib. Lugemine, ühikud, duplikaadid ja kokkuvõte käivad tavalise DXF-impordi kaudu.
    /// S1 („Lisa CAD” sorteerija dialoog) kasutab sama rea oma paksuse võtit allikaga „label”.
    /// </summary>
    public partial class CalcPage
    {
        private async void BtnImportSorterFolder_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFolderDialog { Title = "Vali DXF korrastaja väljundkaust", Multiselect = false };
            if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
            if (SorterFolderHandler is { } handler) await handler(dialog.FolderName);
            else await ImportSorterFolderAsync(dialog.FolderName);
        }

        /// <summary>Korrastaja väljundkausta (või ühe selle paksuse kausta) import. False: kaustas pole DXF-faile, kasutaja katkestas või tabel tühjendati.</summary>
        internal async Task<bool> ImportSorterFolderAsync(string folder)
        {
            var entries = ReadSorterFolder(folder);
            return entries != null && await ImportSorterEntriesAsync(entries);
        }

        /// <summary>Täidetakse töölaual (<see cref="MainWindow"/>): korrastaja kausta nupp läheb sealt läbi, et iga paksus saaks oma partii ja lehemõõdud.
        /// null = nupp impordib otse praegusse partiisse (testid).</summary>
        internal Func<string, Task>? SorterFolderHandler { get; set; }

        /// <summary>Korrastaja kausta failid ridadeks valmis (nimi, kogus failinimest, paksus kaustast); teade ja null, kui kausta ei saa lugeda või see on tühi.</summary>
        internal IReadOnlyList<SorterOutputEntry>? ReadSorterFolder(string folder)
        {
            IReadOnlyList<SorterOutputEntry> entries;
            try { entries = SorterOutputFolder.Read(folder); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                AppLogger.LogException("Import", ex, "Korrastaja kausta lugemine ebaõnnestus");
                SorterMessage("Kausta ei saanud lugeda: " + ex.Message, MessageBoxImage.Warning);
                return null;
            }
            if (entries.Count == 0)
            {
                SorterMessage("Kaustas ega selle paksuse kaustades ei ole DXF-faile.", MessageBoxImage.Information);
                return null;
            }
            return entries;
        }

        /// <summary>Korrastaja kausta (osa) ridu tabelisse. False: kasutaja katkestas.</summary>
        internal async Task<bool> ImportSorterEntriesAsync(IReadOnlyList<SorterOutputEntry> entries)
        {
            var byFile = entries.ToDictionary(x => x.FilePath, StringComparer.OrdinalIgnoreCase);
            AppLogger.Log("Import", $"Korrastaja kaust: {entries.Count} faili, paksusega {entries.Count(x => x.ThicknessMm != null)}, paksuseta {entries.Count(x => x.ThicknessMm == null)}");
            bool ok = await ImportDxfBoxFilesAsync(entries.Select(x => x.FilePath).ToArray(),
                (file, result) => { if (byFile.TryGetValue(file, out var entry)) ApplySorterEntry(entry, result); });
            SelectAutoThicknessForOwnThicknesses();
            return ok;
        }

        /// <summary>Korrastaja kaustast tulnud ridadel on oma paksus (kausta nimest): kui partii paksus on valimata, valitakse paksuse valikusse „Automaatne”,
        /// et ridade paksused ei jääks „— paksus —” taha ja hind, kaal ning lõikeaeg tuleksid iga rea enda paksusest (Jüri 27.10).</summary>
        internal void SelectAutoThicknessForOwnThicknesses()
        {
            if (SharedState.SelectedThicknessMm != null || _thicknessAuto) return;
            if (!_rows.Any(FinalCheckInputBuilder.HasOwnThickness)) return;
            _thicknessAuto = true;
            PopulateThicknessCombo();
            UpdateSharedSelections();
            RecalcAll();
        }

        /// <summary>Kogus failinimest tavalises CAD-impordis, kui impordiaknas on linnuke „Võta kogus failinimest” (kiri v2, Jüri 08.11;
        /// <see cref="ImportPreferences.QuantityFromFileName"/>). Kogust otsitakse kogu nimest (<see cref="FileNameQuantity"/>: „detail_16TK.dxf”,
        /// „plaat-4 pcs v2.dxf”, „osa 3шт.dxf”); linnukeseta või sobituseta jääb faili enda kogus (DXF: 1). Nime lõpus olev tähis (<c>_16TK</c>)
        /// võetakse rea nimest maha nagu varem; nime keskel olev tähis jääb nimesse. Korrastaja kaust ja sorteerija kirjutavad oma väärtused pärast seda.</summary>
        internal static void ApplyFileNameQuantity(string file, DxfParseResult result, bool fromFileName)
        {
            if (!fromFileName || result.Part == null) return;
            if (FileNameQuantity.Find(file) is not int q) return;
            var part = result.Part;
            part.Quantity = q;
            part.SourceMeta["quantity_from_filename"] = q;
            var (name, suffixQuantity) = SorterOutputFolder.ParseFileName(file);
            string stem = Path.GetFileNameWithoutExtension(file);
            if (suffixQuantity != null && name.Length > 0 && string.Equals(part.Name, stem, StringComparison.OrdinalIgnoreCase)) part.Name = name;
        }

        /// <summary>Teade (test asendab akna <see cref="StepImportHooks.Message"/> kaudu).</summary>
        private static void SorterMessage(string text, MessageBoxImage icon)
        {
            const string title = "Korrastaja kaust";
            if (StepImportHooks.Message is { } hook) hook(text, title, icon);
            else MessageBox.Show(text, title, MessageBoxButton.OK, icon);
        }

        /// <summary>Korrastaja materjal rea märkeks (projektifail, Import-veerg): materjalikaust, mark ja päritolu.</summary>
        internal static void WriteSorterMaterial(IDictionary<string, object> meta, string material, string grade, string origin)
        {
            meta["sorter_material"] = material;
            if (grade.Length > 0) meta["sorter_material_grade"] = grade; else meta.Remove("sorter_material_grade");
            if (origin.Length > 0) meta["sorter_material_origin"] = origin; else meta.Remove("sorter_material_origin");
        }

        /// <summary>Korrastaja faili andmed loetud detailile: nimi, kogus (failinime tähiseta jääb loetud kogus), paksus rea oma paksusena ja märked.</summary>
        internal static void ApplySorterEntry(SorterOutputEntry entry, DxfParseResult result)
        {
            var part = result.Part;
            part.Name = entry.Name;
            if (entry.Quantity is int quantity) part.Quantity = quantity;
            part.SourceMeta["sorter_folder"] = Path.GetFileName(Path.GetDirectoryName(entry.FilePath)) ?? string.Empty;
            if (!string.IsNullOrEmpty(entry.Material)) WriteSorterMaterial(part.SourceMeta, entry.Material, entry.MaterialGrade ?? "", "folder");
            if (entry.ThicknessMm is double thickness)
            {
                part.ThicknessMm = thickness;
                part.SourceMeta[FinalCheckInputBuilder.OwnThicknessKey] = thickness;
                part.SourceMeta[FinalCheckInputBuilder.OwnThicknessOriginKey] = FinalCheckInputBuilder.OwnThicknessFolder;
            }
            foreach (var note in entry.Notes)
                if (!result.Diagnostics.Any(d => d.Code == note.Code)) result.Diagnostics.Add(note);
            // Leiud liiguvad SourceMeta kaudu (Import-veerg, projektifail) – nagu DxfImportService.WriteMeta, mis on lugemisel juba kirjutatud.
            if (entry.Notes.Count > 0)
            {
                part.SourceMeta["import_status"] = result.IsBlocked ? "blocked" : result.NeedsAttention ? "warning" : "ok";
                part.SourceMeta["import_diagnostics"] = string.Join("\n", result.Diagnostics.OrderByDescending(d => d.Severity).Select(d => d.ToString()));
            }
        }

        // ─── S1: „Lisa CAD” sorteerija (Jüri DxfSorter.Core lapsprotsessis) ───────────────────────────────

        /// <summary>Kuni nii mitu DXF/DWG-faili valikus kontrollitakse automaatselt siltide suhtes; suurem partii läheb vana teed (aeg).</summary>
        internal const int SorterAutoProbeMaxFiles = 20;
        private const long SorterMemoryLimitBytes = 2048L * 1024 * 1024;
        private static readonly TimeSpan SorterTimeout = TimeSpan.FromSeconds(120);

        /// <summary>Sorteerija tulemus ühe „Lisa CAD” valiku kohta: failid, mis lähevad vana teed (siltideta, loetamatud, „kogu fail ühe detailina”),
        /// eksporditud detailifailid koos dialoogi andmetega ning kas pärast lisamist avatakse Nesting.</summary>
        internal sealed class SorterRouting
        {
            public List<string> Remaining { get; } = new();
            public Dictionary<string, SorterPartRow> Exported { get; } = new(StringComparer.OrdinalIgnoreCase);
            public List<string> Problems { get; } = new();
            public bool OpenNesting { get; set; }
        }

        private static bool IsSorterCandidate(string file)
            => Path.GetExtension(file).Equals(".dxf", StringComparison.OrdinalIgnoreCase) || Path.GetExtension(file).Equals(".dwg", StringComparison.OrdinalIgnoreCase);

        /// <summary>Sorteerija kaust: %LOCALAPPDATA%\FinestSteelCalculator\Sorter (test asendab <see cref="StepImportHooks.SorterRoot"/>). Eksporditud
        /// detailifailid jäävad alles (rea fail, Nesting-XML-i source_file); üle 30 päeva vanad kaustad kustutatakse järgmisel sorteerimisel.</summary>
        private static string SorterRoot()
            => StepImportHooks.SorterRoot ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FinestSteelCalculator", "Sorter");

        private static void SweepSorterRoot(string root)
        {
            try
            {
                if (!Directory.Exists(root)) return;
                foreach (var dir in Directory.EnumerateDirectories(root))
                    if (Directory.GetLastWriteTimeUtc(dir) < DateTime.UtcNow.AddDays(-30)) try { Directory.Delete(dir, true); } catch (Exception) { }
            }
            catch (Exception) { }
        }

        /// <summary>Analüüsib valiku DXF/DWG-failid sorteerijaga. Sildiga joonised: dialoog „Joonise detailid”, valitud detailid eksporditakse
        /// eraldi failideks (Core) ja tulevad tagasi tavalise DXF-impordi kaudu. Siltideta ja sorteerijale loetamatud failid lähevad vana teed
        /// (DXF-import, DWG puhastaja), mis annab oma selge teate, kui ka see faili lugeda ei saa. Null = kasutaja katkestas.</summary>
        internal async Task<SorterRouting?> RouteThroughSorterAsync(string[] cadFiles)
        {
            var routing = new SorterRouting();
            var candidates = cadFiles.Where(IsSorterCandidate).ToList();
            routing.Remaining.AddRange(cadFiles.Where(f => !IsSorterCandidate(f)));
            if (candidates.Count == 0 || candidates.Count > SorterAutoProbeMaxFiles)
            {
                routing.Remaining.AddRange(candidates);
                return routing;
            }
            string root = SorterRoot();
            SweepSorterRoot(root);
            string workspace = Path.Combine(root, "work-" + Guid.NewGuid().ToString("N")[..8]);
            try
            {
                var labelled = new List<(string File, SorterResponse Response)>();
                using (var progress = new DxfImportProgress(Window.GetWindow(this), candidates.Count))
                {
                    for (int n = 0; n < candidates.Count; n++)
                    {
                        string file = candidates[n];
                        progress.Report(n + 1, file);
                        SorterResponse response;
                        try
                        {
                            response = await SorterHostChild.RunAsync(DwgConversionService.ChildExecutable,
                                new SorterRequest { Op = SorterRequest.AnalyzeOp, Source = file, Workspace = workspace }, SorterMemoryLimitBytes, SorterTimeout, progress.Token);
                        }
                        catch (OperationCanceledException)
                        {
                            AppLogger.Log("Import", "Sorteerija analüüs katkestati.");
                            return null;
                        }
                        if (response.Status == SorterFileStatus.Labelled && response.Parts.Count > 0)
                        {
                            labelled.Add((file, response));
                            AppLogger.Log("Import", $"Sorteerija: {Path.GetFileName(file)} – {response.Parts.Count} detaili, valmis {response.Parts.Count(p => p.Ready)} ({response.Engine})");
                            continue;
                        }
                        routing.Remaining.Add(file);
                        if (response.Status is SorterFileStatus.Unreadable or SorterFileStatus.Failed)
                            AppLogger.Log("Import", $"Sorteerija ei lugenud {Path.GetFileName(file)} ({response.Status}): {response.Error}" + (response.Details is { Length: > 0 } d ? Environment.NewLine + d : ""));
                    }
                }
                if (labelled.Count == 0) return routing;

                var dialog = new SortedPartsDialog
                {
                    Owner = Window.GetWindow(this), Workspace = workspace,
                    SessionFactory = () => SorterSession.Start(DwgConversionService.ChildExecutable, SorterMemoryLimitBytes, SorterTimeout)
                };
                dialog.Load(labelled);
                bool? shown;
                try { shown = StepImportHooks.ShowSorterParts is { } show ? show(dialog) : dialog.ShowDialog(); }
                finally { dialog.CloseSession(); }
                if (shown != true || dialog.Choice == SorterDialogChoice.Cancel)
                {
                    AppLogger.Log("Import", "Sorteerija dialoog katkestati.");
                    return null;
                }
                if (dialog.Choice == SorterDialogChoice.WholeFile)
                {
                    routing.Remaining.AddRange(labelled.Select(x => x.File));
                    return routing;
                }
                routing.OpenNesting = dialog.Choice == SorterDialogChoice.AddAndNest;
                foreach (var group in dialog.Rows.Where(r => r.IsSelected).GroupBy(r => r.SourceFile, StringComparer.OrdinalIgnoreCase))
                {
                    string output = Path.Combine(root, DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "_" + Guid.NewGuid().ToString("N")[..6]);
                    var rows = group.ToDictionary(r => r.Index);
                    var request = new SorterRequest
                    {
                        Op = SorterRequest.ExportOp, Source = group.Key, Workspace = workspace, OutputFolder = output,
                        Parts = group.Select(r => new SorterExportChoice { Index = r.Index, Name = r.Name.Trim() }).ToList(),
                        Choices = dialog.ChoicesFor(group.Key).ToList()
                    };
                    var exported = await SorterHostChild.RunAsync(DwgConversionService.ChildExecutable, request, SorterMemoryLimitBytes, SorterTimeout, CancellationToken.None);
                    if (exported.Status != SorterFileStatus.Labelled)
                    {
                        routing.Problems.Add(SorterTexts.Fmt(SorterTexts.ExportFailed, Path.GetFileName(group.Key), exported.Error));
                        continue;
                    }
                    foreach (var file in exported.Files)
                        if (rows.TryGetValue(file.Index, out var row)) routing.Exported[file.Path] = row;
                    foreach (var failure in exported.Failed.GroupBy(f => f.Index).Select(g => g.First()))
                        if (rows.TryGetValue(failure.Index, out var row)) routing.Problems.Add($"{Path.GetFileName(group.Key)} / {row.Name}: {failure.Reason}");
                    AppLogger.Log("Import", $"Sorteerija eksport: {Path.GetFileName(group.Key)} – {exported.Files.Count} faili, {exported.Failed.Count} ebaõnnestus");
                }
                return routing;
            }
            finally
            {
                try { if (Directory.Exists(workspace)) Directory.Delete(workspace, true); } catch (Exception) { }
            }
        }

        /// <summary>Sorteerija detail loetud failile: nimi, kogus, sildi (või dialoogis sisestatud) paksus rea oma paksusena; paksuseta jääb 0 (punane).</summary>
        internal static void ApplySorterPart(SorterPartRow row, DxfParseResult result)
        {
            var part = result.Part;
            part.Name = SorterHostChild.CleanName(row.Name.Trim());
            if (row.TryQuantity(out int quantity)) part.Quantity = quantity;
            part.SourceMeta["sorter_source"] = row.FileName;
            part.SourceMeta["sorter_label"] = row.LabelName;
            part.SourceMeta["sorter_engine"] = SorterHostChild.EngineVersion;
            if (row.Material.Length > 0) WriteSorterMaterial(part.SourceMeta, row.Material, row.MaterialGrade, row.MaterialOrigin);
            row.TryThickness(out var thickness);
            if (thickness is double t)
            {
                part.ThicknessMm = t;
                part.SourceMeta[FinalCheckInputBuilder.OwnThicknessKey] = t;
                part.SourceMeta[FinalCheckInputBuilder.OwnThicknessOriginKey] = row.ThicknessEdited ? FinalCheckInputBuilder.OwnThicknessManual : FinalCheckInputBuilder.OwnThicknessLabel;
            }
            else
            {
                part.ThicknessMm = 0;
                part.SourceMeta.Remove(FinalCheckInputBuilder.OwnThicknessKey);
                part.SourceMeta.Remove(FinalCheckInputBuilder.OwnThicknessOriginKey);
            }
            var notes = new List<ImportDiagnostic>();
            if (!string.IsNullOrWhiteSpace(row.Note)) notes.Add(new ImportDiagnostic(ImportSeverity.Warning, "SORTER_NOTE", row.Note!));
            if (thickness == null) notes.Add(new ImportDiagnostic(ImportSeverity.Info, "SORTER_NO_THICKNESS", SorterTexts.NoteNoThickness, UiLanguage.Translate(SorterTexts.NoteNoThickness, "en")));
            foreach (var note in notes)
                if (!result.Diagnostics.Any(d => d.Code == note.Code)) result.Diagnostics.Add(note);
            if (notes.Count > 0)
            {
                part.SourceMeta["import_status"] = result.IsBlocked ? "blocked" : result.NeedsAttention ? "warning" : "ok";
                part.SourceMeta["import_diagnostics"] = string.Join("\n", result.Diagnostics.OrderByDescending(d => d.Severity).Select(d => d.ToString()));
            }
        }

        /// <summary>Detailid, mida Core ei saanud eraldada (salvestamise viga, nimi) – selge teade (Jüri vastus 8).</summary>
        private static void ReportSorterProblems(SorterRouting routing)
        {
            if (routing.Problems.Count == 0) return;
            string text = SorterTexts.Fmt(SorterTexts.PartsFailed, routing.Problems.Count) + "\n" + string.Join("\n", routing.Problems.Take(15).Select(p => "• " + p))
                + (routing.Problems.Count > 15 ? $"\n…  +{routing.Problems.Count - 15}" : "");
            if (StepImportHooks.Message is { } hook) hook(text, SorterTexts.T(SorterTexts.MessageTitle), MessageBoxImage.Warning);
            else MessageBox.Show(text, SorterTexts.T(SorterTexts.MessageTitle), MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        /// <summary>„Lisa ja ava Nesting”: Nesting avaneb ka siis, kui masin, materjal või mark on veel valimata (Jüri vastus 9); lõplik
        /// kalkulatsioon ja eksport nõuavad neid edasi (<see cref="HasRequiredSelections"/>).</summary>
        private void OpenNestingAfterSorter()
        {
            if (_rows.Count == 0) return;
            UpdateSharedSelections();
            NavigateToNestingRequested?.Invoke();
        }
    }
}
