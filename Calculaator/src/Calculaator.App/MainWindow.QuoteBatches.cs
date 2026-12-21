using FinestSteelCalculator.App.Wpf.Models;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.App.Wpf.Views;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using System.Windows;

using MessageBox = FinestSteelCalculator.App.Wpf.Services.LocalizedMessageBox;

namespace FinestSteelCalculator.App.Wpf
{
    /// <summary>
    /// Kiri p 1.1 (mitu materjali ühes pakkumises): mitme partiiga töö salvestub pakkumisena tervikuna – kõigi partiide read, igaühel oma
    /// partii masin, materjal, paksus, gaas ja töökava (<see cref="CollectBatchesForQuote"/>) – ja „Ava kalkulatsioonis” taastab partiid
    /// (<see cref="RestoreQuoteBatches"/>) ning nestib kõik (<see cref="NestAllAfterQuoteRestore"/>).
    /// </summary>
    public partial class MainWindow
    {
        /// <summary>Kõigi partiide pakkumise osad. Iga partii avatakse korra, et hind ja lõikeaeg oleksid praeguste seadetega arvutatud
        /// (nagu koondekspordil), siis naaseb aktiivne partii. null = nesting arvutab või mõnda partiid ei saanud avada (teade näidatud).</summary>
        internal IReadOnlyList<QuoteBatchPart>? CollectBatchesForQuote()
        {
            if (SharedState.Batches.Count == 0) return Array.Empty<QuoteBatchPart>();
            if (_nestPage.IsBusy || _nestAllRunning || _switchingBatch)
            {
                MessageBox.Show(Tr("Pakkumine: oota, kuni nesting lõpetab arvutamise.", "Quote: wait until nesting has finished."),
                    Tr("Partiid", "Batches"), MessageBoxButton.OK, MessageBoxImage.Information);
                return null;
            }
            int original = SharedState.ActiveBatchIndex;
            _switchingBatch = true;
            try { CaptureActiveBatch(); }
            finally { _switchingBatch = false; }
            var failed = new List<string>();
            for (int i = 0; i < SharedState.Batches.Count; i++)
            {
                if (i == original) continue;
                TxtStatus.Text = Tr($"Arvutan partii {i + 1} pakkumiseks …", $"Calculating batch {i + 1} for the quote …");
                if (!ActivateBatch(i)) failed.Add(BatchLabel(i, shortLabel: true));
            }
            if (!ActivateBatch(original)) failed.Add(BatchLabel(original, shortLabel: true));
            if (failed.Count > 0)
            {
                MessageBox.Show(Tr("Pakkumist ei salvestatud – neid partiisid ei saanud arvutada:\n", "The quote was not saved – these batches could not be calculated:\n")
                    + string.Join("\n", failed.Select(f => "• " + f)), Tr("Partiid", "Batches"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return null;
            }

            var parts = new List<QuoteBatchPart>();
            for (int i = 0; i < SharedState.Batches.Count; i++)
            {
                var b = SharedState.Batches[i];
                var snap = b.Snapshot;
                var rows = (IReadOnlyList<CalcRowItem>?)b.LiveRows ?? Array.Empty<CalcRowItem>();
                var sheets = b.LiveSheets ?? Array.Empty<NestSheet>();
                var machine = SharedState.Machines.FirstOrDefault(m => string.Equals(m.Id, snap.MachineId, StringComparison.OrdinalIgnoreCase));
                string materialKey = BatchMaterialKey(snap, rows);
                var records = rows.Select(r =>
                {
                    var rec = QuoteHistoryPage.RowRecord(r);
                    rec.Batch = i + 1;
                    rec.MachineId = (machine?.Id ?? snap.MachineId) is { Length: > 0 } id ? id : null;
                    rec.CutGas = string.IsNullOrEmpty(snap.CutGas) ? null : snap.CutGas;
                    rec.WorkPlanName = string.IsNullOrEmpty(snap.WorkPlanName) ? null : snap.WorkPlanName;
                    rec.BatchMaterialKey = materialKey.Length == 0 ? null : materialKey;
                    rec.BatchThicknessMm = snap.SelectedThicknessMm is > 0 ? snap.SelectedThicknessMm : null;
                    return rec;
                }).ToList();
                // Töö koguaeg nagu ühe partiiga pakkumisel (JobTimeService.Current): nest ainult siis, kui see klapib ridadega.
                var job = machine == null ? null : JobTimeService.For(JobTimeService.NestMatches(sheets, rows) ? sheets : null, rows, machine);
                parts.Add(new QuoteBatchPart(i + 1, BatchLabel(i, shortLabel: true), machine?.Id ?? snap.MachineId ?? "", materialKey, records,
                    job == null ? null : QuoteTimeBreakdown.From(job),
                    machine == null ? "" : CutTimeProfile.ProfileOf(machine, SharedState.Settings)));
            }
            TxtStatus.Text = Tr($"Pakkumisse {parts.Count(p => p.Rows.Count > 0)} partiid.", $"{parts.Count(p => p.Rows.Count > 0)} batches in the quote.");
            return parts;
        }

        /// <summary>Partii materjali võti valikute järgi (rühm, mark, seisund, paksus; paksuseta partiil sama margi esimene), muidu esimese rea materjal.</summary>
        private static string BatchMaterialKey(ProjectFile snap, IReadOnlyList<CalcRowItem> rows)
        {
            var candidates = SharedState.Materials.Where(m => (m.GroupLabel ?? string.Empty) == (snap.SelectedMaterialGroup ?? string.Empty)
                && MaterialSelection.MatchesDisplay(m, snap.SelectedMaterialMark, snap.SelectedMaterialTemper)).ToList();
            var material = snap.SelectedThicknessMm is double t
                ? candidates.FirstOrDefault(m => Math.Abs(m.ThicknessMm - t) < 0.001)
                : candidates.FirstOrDefault();
            return material?.Key ?? rows.FirstOrDefault(r => !string.IsNullOrEmpty(r.MaterialKey))?.MaterialKey ?? string.Empty;
        }

        /// <summary>Mitme partiiga pakkumise avamine: kogu töö asendatakse (kinnitus küsiti enne), iga rühm saab oma partii masina, gaasi, töökava,
        /// materjali ja paksusega; lehe mõõdud jätkavad praegustest. Automaatne nesting jääb seisma, kuni kutsuja käivitab
        /// <see cref="NestAllAfterQuoteRestore"/>. Tagastab hoiatused (puuduv masin/materjal; tühi = korras).</summary>
        internal string RestoreQuoteBatches(IReadOnlyList<QuoteRowGroup> groups)
        {
            var notes = new List<string>();
            _nestPage.AutoNestEnabled = false;   // partiide loomise ajal ei arvutata; lõpus nestitakse kõik
            using (_nestPage.SuppressAutoNest())
            {
                ResetBatchesToSingle();
                _nestPage.RestoreProjectNestingState(null);   // pakkumise read: vana nesting ei kehti
                for (int n = 0; n < groups.Count; n++)
                {
                    if (n > 0 && !CreateBatch())
                    {
                        // Uut partiid ei saanud luua: ülejäänud read jäävad viimasesse partiisse, ükski rida ei kao.
                        foreach (var row in groups.Skip(n).SelectMany(g => g.Rows)) SharedState.CalcRows.Add(QuoteHistoryPage.CalcRowFromQuote(row));
                        notes.Add(Tr($"partiisid ei saanud kõiki luua, ülejäänud read on partiis {SharedState.ActiveBatchIndex + 1}",
                            $"not all batches could be created, the remaining rows are in batch {SharedState.ActiveBatchIndex + 1}"));
                        _calcPage.ApplyImportSelection();
                        break;
                    }
                    SharedState.CalcRows.Clear();
                    foreach (var row in groups[n].Rows) SharedState.CalcRows.Add(QuoteHistoryPage.CalcRowFromQuote(row));
                    if (ApplyQuoteBatchSelection(groups[n]) is { } problem)
                        notes.Add(Tr($"Partii {SharedState.ActiveBatchIndex + 1}: ", $"Batch {SharedState.ActiveBatchIndex + 1}: ") + problem);
                }
                if (SharedState.ActiveBatchIndex != 0) ActivateBatch(0);
            }
            if (_sharedJob != null) { EndSharedJob(); Title = CurrentBrandName; }   // pakkumise read asendasid ühise töö
            SetActivePage(BtnNesting, "Calculaator", _nestPage);
            PopulateClientNav();
            _batchListSignature = string.Empty;
            RefreshBatchList();
            RefreshPartsTree();
            string summary = Tr($"Pakkumine avatud {SharedState.Batches.Count} partiina", $"Quote opened as {SharedState.Batches.Count} batches")
                + (notes.Count > 0 ? " · " + string.Join(" · ", notes) : "");
            TxtStatus.Text = summary;
            AppLogger.Log("Partiid", summary);
            return string.Join("\n", notes);
        }

        /// <summary>Pärast <see cref="RestoreQuoteBatches"/>: kõik partiid nestitakse (taastab automaatse nestingu ise); üks partii → tavaline automaatne nesting.</summary>
        internal void NestAllAfterQuoteRestore()
        {
            if (SharedState.Batches.Count > 1) { BtnBatchNestAll_Click(this, new RoutedEventArgs()); return; }
            _nestPage.AutoNestEnabled = true;
            _nestPage.MarkInputChanged();
        }

        /// <summary>Rühma (pakkumise partii) valikud aktiivsele partiile. Tagastab, mida ei leitud (masin, materjal), või null.</summary>
        private string? ApplyQuoteBatchSelection(QuoteRowGroup group)
        {
            var problems = new List<string>();
            var machine = SharedState.Machines.FirstOrDefault(m => string.Equals(m.Id, group.MachineId, StringComparison.OrdinalIgnoreCase));
            if (machine != null) SharedState.SelectedMachineId = machine.Id;
            else if (group.MachineId.Length > 0) problems.Add(Tr($"masinat „{group.MachineId}” pole", $"machine „{group.MachineId}” not found"));
            SharedState.SelectedCutGas = group.CutGas;
            var plan = SharedState.WorkPlans.FirstOrDefault(p => string.Equals(p.Name, group.WorkPlanName, StringComparison.OrdinalIgnoreCase));
            // Ülevaade 27.10: töökava puudub või ei leitud → tühjaks (muidu jääks eelmise partii töökava külge).
            SharedState.SelectedWorkPlanName = plan?.Name ?? string.Empty;
            if (plan == null && !string.IsNullOrWhiteSpace(group.WorkPlanName))
                problems.Add(Tr($"töökava „{group.WorkPlanName}” pole", $"work plan „{group.WorkPlanName}” not found"));
            var material = SharedState.Materials.FirstOrDefault(m => m.Key == group.MaterialKey);
            if (material != null)
            {
                SharedState.SelectedMaterialGroup = material.GroupLabel ?? string.Empty;
                SharedState.SelectedMaterialMark = MaterialSelection.DisplayGrade(material);
                SharedState.SelectedMaterialTemper = MaterialSelection.Temper(material.Mark);
                SharedState.SelectedMaterialFilm = MaterialSelection.HasFilm(material);
                SharedState.SelectedMaterialAnodized = MaterialSelection.IsAnodized(material);
            }
            else if (group.MaterialKey.Length > 0)
                problems.Add(Tr($"materjali „{group.MaterialKey}” pole materjalide tabelis", $"material „{group.MaterialKey}” is not in the materials table"));
            SharedState.SelectedThicknessMm = group.ThicknessMm is > 0 ? group.ThicknessMm : null;
            _calcPage.ApplyImportSelection();
            _nestPage.ReloadSheetSettings();
            _nestPage.MarkInputChanged();
            return problems.Count == 0 ? null : string.Join(", ", problems);
        }
    }
}
