using FinestSteelCalculator.App.Wpf.Models;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.App.Wpf.Views;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Services;
using System.IO;
using System.Windows;

using MessageBox = FinestSteelCalculator.App.Wpf.Services.LocalizedMessageBox;

namespace FinestSteelCalculator.App.Wpf
{
    /// <summary>
    /// Korrastaja kausta import paksuste kaupa (Jüri 27.10): kaustas on mitu paksust (<c>5mm</c>, <c>8mm</c>, …), seega
    /// <list type="number">
    /// <item>iga paksus saab oma partii, paksus valitakse kausta nime järgi ise (materjali rühm, mark ja pink tulevad impordiaknast);
    ///   sama pingi, materjali ja paksusega partii on juba olemas → detailid lähevad sinna;</item>
    /// <item>paksus, mida materjalide tabelis selle margi juures ei ole, ja kaust <c>Paksuseta</c> jäävad paksuse valimata partiisse (read punased);</item>
    /// <item>pärast importi avaneb üks aken, kus iga paksuse partiile lisatakse lehe mõõdud;</item>
    /// <item>kõik partiid nestitakse (nagu „Nesti kõik partiid”).</item>
    /// </list>
    /// </summary>
    public partial class MainWindow
    {
        /// <summary>Kausta nupp (Tabel) ja kausta lohistamine: korrastaja väljundkaust paksuste kaupa partiideks.</summary>
        internal async Task ImportSorterFolderByThicknessAsync(string folder)
        {
            if (_nestPage.IsBusy || _nestAllRunning || _switchingBatch)
            {
                TxtStatus.Text = Tr("Oota, kuni nesting lõpetab arvutamise, siis impordi.", "Wait until nesting has finished, then import.");
                return;
            }
            var entries = _calcPage.ReadSorterFolder(folder);
            if (entries == null) return;
            await ImportSorterEntriesByThicknessAsync(entries);
        }

        /// <summary>Mitu lohistatud kausta korraga (Jüri 27.10: „3mm”, „5mm”, „S355 8mm” …): kõigi kaustade failid ühe impordina, iga paksus
        /// (ja materjal) oma partiisse. Kaust, kus DXF-e pole, jäetakse vahele teatega.</summary>
        internal async Task ImportSorterFoldersByThicknessAsync(IReadOnlyList<string> folders)
        {
            if (_nestPage.IsBusy || _nestAllRunning || _switchingBatch)
            {
                TxtStatus.Text = Tr("Oota, kuni nesting lõpetab arvutamise, siis impordi.", "Wait until nesting has finished, then import.");
                return;
            }
            var all = new List<SorterOutputEntry>();
            var empty = new List<string>();
            foreach (var folder in folders)
            {
                IReadOnlyList<SorterOutputEntry> entries;
                try { entries = SorterOutputFolder.Read(folder); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
                {
                    AppLogger.LogException("Import", ex, "Kausta lugemine ebaõnnestus: " + folder);
                    empty.Add(Path.GetFileName(folder) + " (" + ex.Message + ")");
                    continue;
                }
                if (entries.Count == 0) { empty.Add(Path.GetFileName(folder)); continue; }
                all.AddRange(entries);
            }
            if (all.Count == 0)
            {
                TxtStatus.Text = Tr("Lohistatud kaustades ei ole DXF-faile.", "The dropped folders contain no DXF files.");
                return;
            }
            if (empty.Count > 0) TxtStatus.Text = Tr("Ilma DXF-ideta kaustad jäeti vahele: ", "Folders without DXF files were skipped: ") + string.Join(", ", empty);
            await ImportSorterEntriesByThicknessAsync(all);
        }

        /// <summary>Korrastaja/paksuse kaustade failid partiideks: üks partii iga materjali ja paksuse kohta, lehe mõõdud ühes aknas, kõik nestitakse.</summary>
        internal async Task ImportSorterEntriesByThicknessAsync(IReadOnlyList<SorterOutputEntry> entries)
        {
            // Rühmad = tulevased partiid: materjal (korrastaja kaust) + paksus. Üks aken (Jüri 27.10): iga rida oma materjali ja lehtedega.
            var fallback = CurrentBatchMaterial() ?? SharedState.Materials.FirstOrDefault(m => m.ThicknessMm > 0);
            if (fallback == null) { TxtStatus.Text = Tr("Materjalide tabel on tühi.", "The materials table is empty."); return; }
            var grouped = entries.GroupBy(e => (Material: e.Material ?? "", Grade: e.MaterialGrade ?? "", e.ThicknessMm))
                .OrderBy(g => g.Key.Material, StringComparer.CurrentCultureIgnoreCase).ThenBy(g => g.Key.Grade, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(g => g.Key.ThicknessMm ?? double.MaxValue).ToList();
            var groups = grouped.Select(g =>
            {
                var suggested = ResolveBatchMaterial(g.Key.Material, g.Key.Grade, g.Key.ThicknessMm, fallback, out _, out _);
                return new ThicknessImportDialog.Group(g.Key.Material, g.Key.Grade, g.Key.ThicknessMm, g.Count(), suggested);
            }).ToList();
            var currentSheets = new List<string>();
            if (SharedState.TryParseSheetSize(SharedState.PrimarySheetSizeText, out double pw, out double ph)) currentSheets.Add($"{pw:0.##} × {ph:0.##}");
            foreach (string extra in SharedState.AdditionalSheetSizes)
                if (SharedState.TryParseSheetSize(extra, out double ew, out double eh)) currentSheets.Add($"{ew:0.##} × {eh:0.##}");
            if (currentSheets.Count == 0) currentSheets.Add("3000 × 1500");
            var choice = ThicknessImportDialog.Ask(this, groups, SharedState.WorkPlans, SharedState.Materials, SharedState.Machines,
                SharedState.SelectedWorkPlanName, SharedState.SelectedMachineId, SharedState.SelectedCutGas, currentSheets);
            if (choice == null) return;

            var touched = new List<int>();
            var unresolved = new List<string>();
            int imported = 0;
            bool cancelled = false;
            // Automaatne nesting jääb kogu impordi ajaks seisma: modaalakende (impordi kokkuvõte) ajal tiksuv taimer alustaks arvutust ja
            // partii vahetus katkeks („Oota, kuni nesting lõpetab”) – ülevaatus 27.10. Lõpus nestitakse kõik partiid või taastatakse taimer.
            _nestPage.AutoNestEnabled = false;
            bool nestAllStarted = false;
            try
            {
            for (int gi = 0; gi < grouped.Count; gi++)
            {
                var group = grouped[gi];
                var gc = choice.Groups[gi];
                double? thickness = group.Key.ThicknessMm;
                string family = group.Key.Material, label = (family.Length == 0 ? "" : family + (group.Key.Grade.Length > 0 ? " " + group.Key.Grade : "") + " ") + (thickness is double tt ? $"{tt:0.##} mm" : Tr("paksuseta", "no thickness"));
                var material = gc.Material;
                MaterialConfig like = fallback;
                if (material == null)
                {
                    // „Vali hiljem”: partii saab sama rühma lähima materjali, paksus jääb valimata ja rea oma paksus alles.
                    ResolveBatchMaterial(family, group.Key.Grade, thickness, fallback, out like, out _);
                    unresolved.Add(label);
                }
                bool keepUnset = material == null;
                var batchChoice = new ImportPartsDialog.Choice(choice.Plan, material ?? like, choice.Gas);

                int existing = material == null ? -1 : FindBatchFor(choice.Plan.MachineId, material);
                if (existing >= 0)
                {
                    if (existing != SharedState.ActiveBatchIndex && !ActivateBatch(existing)) { cancelled = true; break; }
                }
                else if (SharedState.CalcRows.Count > 0 && !CreateBatch()) { cancelled = true; break; }   // tühi aktiivne partii võetakse kasutusele

                ApplyBatchSelection(batchChoice, keepUnset);
                ApplySheetSizesToActiveBatch(gc.Sheets);                 // lehed aknast otse partiile (eraldi lehe mõõtude akent enam ei tule)
                var before = SharedState.CalcRows.ToHashSet();
                bool ok = await _calcPage.ImportSorterEntriesAsync(group.ToList());
                var added = SharedState.CalcRows.Where(r => !before.Contains(r)).ToList();
                if (added.Count > 0)
                {
                    ApplyPlanOperations(added, choice.Plan);
                    _calcPage.AfterOperationsChanged(added);
                    imported += added.Count;
                }
                if (SharedState.CalcRows.Count > 0 && !touched.Contains(SharedState.ActiveBatchIndex)) touched.Add(SharedState.ActiveBatchIndex);
                if (!ok) { cancelled = true; break; }
            }

            _batchListSignature = string.Empty;
            RefreshBatchList();
            RefreshPartsTree();
            SetActivePage(BtnNesting, "Calculaator", _nestPage);
            string summary = (cancelled ? Tr("Import katkestati", "Import cancelled") : Tr($"Imporditud {imported} detaili", $"Imported {imported} parts"))
                + (touched.Count > 0 ? Tr($" · {touched.Count} partiid (materjal + paksus)", $" · {touched.Count} batches (material + thickness)") : "")
                + (unresolved.Count > 0 ? Tr($" · materjal valimata: {string.Join(", ", unresolved)} (rea paksus jäi, vali materjal partiile)",
                    $" · material not chosen: {string.Join(", ", unresolved)} (the row keeps its thickness, pick the batch material)") : "");
            TxtStatus.Text = summary;
            AppLogger.Log("Import", "Kaust paksuste kaupa: " + summary);
            if (cancelled || touched.Count == 0) return;
            if (touched.Count > 1) { nestAllStarted = true; BtnBatchNestAll_Click(this, new RoutedEventArgs()); }   // taastab taimeri ise
            }
            finally
            {
                if (!nestAllStarted) { _nestPage.AutoNestEnabled = true; _nestPage.MarkInputChanged(); }
            }
        }

        /// <summary>
        /// Partii materjal korrastaja materjali (<paramref name="family"/>, nt „Corten”, „Must S355”, „Roostevaba”; tühi = teadmata), margi ja paksuse järgi.
        /// Tulemus null = laokirjet ei leitud või paksust pole: <paramref name="like"/> on siis materjal, mille rühma ja margi partii saab (paksus jääb valimata).
        /// <paramref name="notInTable"/>: materjal või paksus oli teada, aga materjalide tabelis seda kirjet pole.
        /// </summary>
        internal static MaterialConfig? ResolveBatchMaterial(string family, string grade, double? thickness, MaterialConfig fallback, out MaterialConfig like, out bool notInTable)
        {
            like = fallback;
            notInTable = false;
            if (string.IsNullOrWhiteSpace(family))
            {
                var byThickness = thickness is double t ? MaterialForThickness(fallback, t) : null;
                notInTable = thickness != null && byThickness == null;
                return byThickness;
            }
            var material = thickness is double want ? SorterMaterialMap.Resolve(family, grade, want, SharedState.Materials, fallback) : null;
            if (material != null) return material;
            notInTable = thickness != null;
            string? familyGroup = SorterMaterialMap.GroupOf(family);
            like = SorterMaterialMap.Resolve(family, grade, null, SharedState.Materials, fallback)
                ?? (familyGroup == null || familyGroup == fallback.Group ? fallback
                    : SharedState.Materials.FirstOrDefault(m => m.Group == familyGroup) ?? fallback);
            return null;
        }

        /// <summary>Selle margi (rühm, mark, seisund, kile) materjal soovitud paksusega; null = materjalide tabelis seda paksust pole.</summary>
        private static MaterialConfig? MaterialForThickness(MaterialConfig like, double thickness)
        {
            string grade = MaterialSelection.DisplayGrade(like), temper = MaterialSelection.Temper(like.Mark);
            return SharedState.ChosenFirst(like.Key).FirstOrDefault(m => m.GroupLabel == like.GroupLabel && MaterialSelection.MatchesDisplay(m, grade, temper)
                && Math.Abs(m.ThicknessMm - thickness) < 0.001);
        }

        /// <summary>Partii, millel on sama pink, materjal ja paksus (aktiivse partii väärtused on SharedState'is, teistel salvestatud valikus); -1 = pole.</summary>
        private int FindBatchFor(string machineId, MaterialConfig material)
        {
            string grade = MaterialSelection.DisplayGrade(material), temper = MaterialSelection.Temper(material.Mark);
            for (int i = 0; i < SharedState.Batches.Count; i++)
            {
                bool active = i == SharedState.ActiveBatchIndex;
                var snap = SharedState.Batches[i].Snapshot;
                string machine = active ? SharedState.SelectedMachineId : snap.MachineId ?? string.Empty;
                string group = active ? SharedState.SelectedMaterialGroup : snap.SelectedMaterialGroup ?? string.Empty;
                string mark = active ? SharedState.SelectedMaterialMark : snap.SelectedMaterialMark ?? string.Empty;
                string batchTemper = active ? SharedState.SelectedMaterialTemper : snap.SelectedMaterialTemper ?? string.Empty;
                double? thickness = active ? SharedState.SelectedThicknessMm : snap.SelectedThicknessMm;
                if (string.Equals(machine, machineId, StringComparison.OrdinalIgnoreCase) && group == (material.GroupLabel ?? string.Empty)
                    && string.Equals(mark, grade, StringComparison.OrdinalIgnoreCase) && string.Equals(batchTemper, temper, StringComparison.OrdinalIgnoreCase)
                    && thickness is double t && Math.Abs(t - material.ThicknessMm) < 0.001)
                    return i;
            }
            return -1;
        }

        /// <summary>Lehe mõõtude aken: üks rida iga imporditud paksuse partii kohta. true = mõõdud rakendati.</summary>
        private bool AskSheetSizesByThickness(IReadOnlyList<int> batches)
        {
            var items = new List<SheetSizesByThicknessDialog.Item>();
            foreach (int i in batches)
            {
                bool active = i == SharedState.ActiveBatchIndex;
                var snap = SharedState.Batches[i].Snapshot;
                string machineId = active ? SharedState.SelectedMachineId : snap.MachineId ?? string.Empty;
                var machine = SharedState.Machines.FirstOrDefault(m => string.Equals(m.Id, machineId, StringComparison.OrdinalIgnoreCase));
                var sizes = new List<string> { active ? SharedState.PrimarySheetSizeText : snap.PrimarySheetSizeText };
                if (active ? SharedState.UseSecondarySheet : snap.UseSecondarySheet) sizes.Add(active ? SharedState.SecondarySheetSizeText : snap.SecondarySheetSizeText);
                if (active ? SharedState.UseTertiarySheet : snap.UseTertiarySheet) sizes.Add(active ? SharedState.TertiarySheetSizeText : snap.TertiarySheetSizeText);
                int parts = active ? SharedState.CalcRows.Count : SharedState.Batches[i].LiveRows?.Count ?? snap.Rows?.Count ?? 0;
                items.Add(new SheetSizesByThicknessDialog.Item(BatchLabel(i, shortLabel: true), parts, machine,
                    sizes.Where(s => !string.IsNullOrWhiteSpace(s)).Take(3).ToList()));
            }
            var result = SheetSizesByThicknessDialog.Ask(this, items);
            if (result == null)
            {
                TxtStatus.Text += Tr(" · lehe mõõdud jäid samaks (muuda Nestingus alt „Lehed”)", " · sheet sizes unchanged (change them under „Sheets” in Nesting)");
                return false;
            }
            for (int n = 0; n < batches.Count; n++)
            {
                int i = batches[n];
                var sizes = result[n].Select(s => SharedState.FormatSheetSize(s.Length, s.Width)).ToList();
                string second = sizes.Count > 1 ? sizes[1] : string.Empty, third = sizes.Count > 2 ? sizes[2] : string.Empty;
                if (i == SharedState.ActiveBatchIndex)
                {
                    SharedState.PrimarySheetSizeText = sizes[0];
                    SharedState.SecondarySheetSizeText = second;
                    SharedState.TertiarySheetSizeText = third;
                    SharedState.UseSecondarySheet = second.Length > 0;
                    SharedState.UseTertiarySheet = third.Length > 0;
                    SharedState.AdditionalSheetSizes = new();
                    _nestPage.ReloadSheetSettings();
                }
                else
                {
                    var snap = SharedState.Batches[i].Snapshot;
                    snap.PrimarySheetSizeText = sizes[0];
                    snap.SecondarySheetSizeText = second;
                    snap.TertiarySheetSizeText = third;
                    snap.UseSecondarySheet = second.Length > 0;
                    snap.UseTertiarySheet = third.Length > 0;
                    snap.AdditionalSheetSizes = new();
                    if (snap.Nesting != null) snap.Nesting.NestStale = true;   // vana paigutus on teiste lehtede peale tehtud
                }
            }
            string text = string.Join("; ", batches.Select((i, n) => $"{BatchLabel(i, shortLabel: true)}: {string.Join(", ", result[n].Select(s => $"{s.Length:0}×{s.Width:0}"))}"));
            AppLogger.Log("Import", "Lehe mõõdud paksuste kaupa: " + text);
            TxtStatus.Text += Tr(" · lehe mõõdud lisatud", " · sheet sizes set");
            return true;
        }
    }
}
