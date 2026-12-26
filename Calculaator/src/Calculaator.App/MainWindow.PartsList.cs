using FinestSteelCalculator.App.Wpf.Models;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.App.Wpf.Views;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

using MessageBox = FinestSteelCalculator.App.Wpf.Services.LocalizedMessageBox;

namespace FinestSteelCalculator.App.Wpf
{
    /// <summary>
    /// Jüri 08.11 (kiri v2): partiid (nestid) vasakus detailide nimekirjas, päise vahekaartide asemel. Seaded → Paigutused → „Detailide nimekirja
    /// vaade” (<see cref="AppSettings.PartsListView"/>):
    /// <list type="bullet">
    /// <item><b>Hübriid</b> (vaikimisi): iga partii on päis „Star 12 · 8,0 HARDOX450” (nool alguses peidab detailid, täpp = nestingu olek), detailid
    ///   selle all. Detaili valimine avab tema partii ja lehe, kus detail on (detail valitakse lõuendil). Päise topeltklõps = pingi/materjali muutmine
    ///   (impordiaken), parem klõps = partii menüü.</item>
    /// <item><b>Nagu TruTops</b>: üks nimekiri, igal real pink ja materjal.</item>
    /// </list>
    /// Mõlemas: Ctrl+Shift+klõps materjalil valib kõik sama materjaliga detailid, pingil kõik sama pingi JA sama materjaliga detailid; parem klõps
    /// valikul „Muuda materjali… / Muuda pinki…” viib detailid sobivasse partiisse (olemasolev või uus); Delete / „Kustuta detail” kustutab.
    /// Valiku ja liigutuste WPF-ist sõltumatu osa: <see cref="PartsListLogic"/>.
    /// </summary>
    public partial class MainWindow
    {
        /// <summary>Kokku pandud partiid (hübriidvaade); viide partiile, et number võib muutuda (partii eemaldamine).</summary>
        private readonly HashSet<ProductionBatch> _collapsedBatches = new(ReferenceEqualityComparer.Instance);
        /// <summary>Failist avatud, veel avamata partii read nimekirja jaoks (teisendatakse projektifaili realt korra).</summary>
        private readonly ConditionalWeakTable<ProjectFile, List<CalcRowItem>> _snapshotRows = new();
        /// <summary>Kõik nimekirja detailid (ka kokku pandud partiide omad) – Ctrl+Shift valik ja liigutused.</summary>
        private List<PartsListLogic.Entry> _allEntries = new();
        /// <summary>Kokku pandud partiide detailide arv ja mitteaktiivsete partiide kogus (kokkuvõte nimekirja kohal; aktiivse partii kogus loetakse
        /// alati ridadelt, sest see muutub ka ilma nimekirja ümberehituseta).</summary>
        private int _hiddenPartCount;
        private int _inactivePartsQuantity;
        /// <summary>„Nesti kõik partiid” käib: partiid vahetab ainult see tsükkel (endine JobBatchTabs.IsEnabled = false).</summary>
        private bool _batchListLocked;

        private const string MachineCellTag = "PartsCell.Machine";
        private const string MaterialCellTag = "PartsCell.Material";

        private static bool HybridView => PartsListViews.IsHybrid(SharedState.Settings?.PartsListView);

        /// <summary>Seadete salvestuse järel (vaate valik): nimekiri ehitatakse valitud vaates uuesti. Ka Ui.Smoke kutsub seda.</summary>
        public void ApplyPartsListView()
        {
            _batchListSignature = string.Empty;
            RefreshBatchList();
            RefreshPartsTree();
        }

        // ─── Partii andmed ───────────────────────────────────────────────────

        /// <summary>Partii pink ja materjal (aktiivse partii väärtused on SharedState'is, teistel hetktõmmises).</summary>
        private sealed record BatchInfo(int Index, string MachineId, string? MachineName, string MachineCode, string Group, string Mark, string Temper,
            double? Thickness, string MaterialKey, string WorkPlanName, string Gas, string ChosenKey, string RecordMark);

        private BatchInfo BatchInfoAt(int index)
        {
            bool active = index == SharedState.ActiveBatchIndex;
            var snap = SharedState.Batches[index].Snapshot;
            string machineId = (active ? SharedState.SelectedMachineId : snap.MachineId) ?? string.Empty;
            var machine = SharedState.Machines.FirstOrDefault(m => string.Equals(m.Id, machineId, StringComparison.OrdinalIgnoreCase));
            string group = (active ? SharedState.SelectedMaterialGroup : snap.SelectedMaterialGroup) ?? string.Empty;
            string mark = (active ? SharedState.SelectedMaterialMark : snap.SelectedMaterialMark) ?? string.Empty;
            string temper = (active ? SharedState.SelectedMaterialTemper : snap.SelectedMaterialTemper) ?? string.Empty;
            double? thickness = active ? SharedState.SelectedThicknessMm : snap.SelectedThicknessMm;
            if (thickness is not > 0)
            {
                // Rea oma paksus (STEP/BOX, korrastaja kaust), kui partii paksus on valimata ja kõigil ridadel on sama paksus (nagu BatchLabel).
                var own = BatchRows(index).Select(r => r.Thickness).Where(t => t > 0).Distinct().ToList();
                if (own.Count == 1) thickness = own[0];
            }
            string chosen = (active ? SharedState.SelectedMaterialKey : snap.SelectedMaterialKey) ?? string.Empty;
            var record = RecordOf(chosen, group, mark, temper, thickness);
            return new BatchInfo(index, machineId, machine?.Name, machine?.MonitorCodeOrDefault ?? "?", group, mark, temper, thickness,
                PartsListLogic.MaterialKey(group, mark, temper, thickness, record?.Key),
                (active ? SharedState.SelectedWorkPlanName : snap.WorkPlanName) ?? string.Empty,
                (active ? SharedState.SelectedCutGas : snap.CutGas) ?? string.Empty,
                chosen, record?.Mark ?? string.Empty);
        }

        /// <summary>Mark nimekirjas: tavaliselt kuvanimi („S355”); kui teisel partiil on sama nimi ja paksus, aga teine laokirje, siis täpne mark
        /// („S355 J2”), et partiid oleksid eristatavad.</summary>
        private static string ListMark(BatchInfo info, IReadOnlyList<BatchInfo> all)
            => info.RecordMark.Length > 0 && all.Any(o => o.Index != info.Index && o.MaterialKey != info.MaterialKey && o.RecordMark.Length > 0
                && PartsListLogic.MaterialKey(o.Group, o.Mark, o.Temper, o.Thickness) == PartsListLogic.MaterialKey(info.Group, info.Mark, info.Temper, info.Thickness))
                ? info.RecordMark : info.Mark;

        /// <summary>Materjalide tabeli täpne kirje partii valikute järgi (S355 JR ja S355 J2 on nimekirjas mõlemad „S355”).</summary>
        private static MaterialConfig? RecordOf(string chosenKey, string group, string mark, string temper, double? thickness)
            => thickness is not double t ? null : SharedState.ChosenFirst(chosenKey).FirstOrDefault(m => m.GroupLabel == group
                && MaterialSelection.MatchesDisplay(m, mark, temper) && Math.Abs(m.ThicknessMm - t) < 0.001);

        /// <summary>Partii read: aktiivsel <see cref="SharedState.CalcRows"/>, avatud partiil selle seansi read, failist avatud ja veel avamata partiil
        /// projektifaili read teisendatuna (id kirjutatakse faili reale, et partii avamisel tuleks sama id).</summary>
        private IReadOnlyList<CalcRowItem> BatchRows(int index)
        {
            if (index == SharedState.ActiveBatchIndex) return SharedState.CalcRows;
            var batch = SharedState.Batches[index];
            if (batch.LiveRows != null) return batch.LiveRows;
            var snap = batch.Snapshot;
            var source = snap.Rows ?? new List<ProjectRow>();
            if (_snapshotRows.TryGetValue(snap, out var cached) && cached.Count == source.Count
                && cached.Select(r => r.Id).SequenceEqual(source.Select(r => r.Id), StringComparer.Ordinal))
                return cached;
            foreach (var r in source.Where(r => string.IsNullOrWhiteSpace(r.Id))) r.Id = Guid.NewGuid().ToString("N");
            var rows = source.Select(RowFromProject).ToList();
            _snapshotRows.AddOrUpdate(snap, rows);
            return rows;
        }

        private static int BatchRowCount(ProductionBatch b) => b.LiveRows?.Count ?? b.Snapshot.Rows?.Count ?? 0;

        /// <summary>Teise partii detaili paigutatud kogus (selle partii lehtedelt); null = paigutust pole.</summary>
        private static int? InactivePlacedCount(ProductionBatch batch, string rowId)
            => batch.LiveSheets is { Count: > 0 } sheets ? PartsListLogic.PlacedCount(sheets, rowId)
                : batch.LiveSheets == null ? PartsListLogic.PlacedCount(batch.Snapshot.Nesting, rowId) : null;

        private static string MaterialKeyOf(MaterialConfig m)
            => PartsListLogic.MaterialKey(m.GroupLabel, MaterialSelection.DisplayGrade(m), MaterialSelection.Temper(m.Mark), m.ThicknessMm, m.Key);

        /// <summary>Partii materjal materjalide tabelist (rühm, mark, seisund, paksus); muidu esimese rea materjal; null = ei leitud.</summary>
        private MaterialConfig? MaterialOfBatch(BatchInfo info)
        {
            if (RecordOf(info.ChosenKey, info.Group, info.Mark, info.Temper, info.Thickness) is { } byChoice) return byChoice;
            var key = BatchRows(info.Index).FirstOrDefault(r => r.MaterialKey.Length > 0)?.MaterialKey;
            return key == null ? null : SharedState.Materials.FirstOrDefault(m => m.Key == key);
        }

        /// <summary>Partii töökava (nime järgi, muidu esimene sama pingi töökava).</summary>
        private static WorkPlan? PlanOf(BatchInfo info)
            => SharedState.WorkPlans.FirstOrDefault(p => string.Equals(p.Name, info.WorkPlanName, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(p.MachineId, info.MachineId, StringComparison.OrdinalIgnoreCase))
                ?? SharedState.WorkPlans.FirstOrDefault(p => string.Equals(p.MachineId, info.MachineId, StringComparison.OrdinalIgnoreCase));

        // ─── Nimekirja ehitamine ─────────────────────────────────────────────

        /// <summary>Täidab <see cref="_partNodes"/>: hübriidvaates iga partii päis (+ detailid, kui pole kokku pandud), TruTopsi vaates kõigi partiide
        /// detailid pingi ja materjaliga. Kutsub <see cref="RefreshPartsTree"/> (valik ja laiendus taastatakse seal).</summary>
        private void BuildPartsListItems()
        {
            bool hybrid = HybridView;
            int count = SharedState.Batches.Count;
            if (count == 0) { _allEntries = new(); _hiddenPartCount = 0; _inactivePartsQuantity = 0; return; }
            int active = SharedState.ActiveBatchIndex;
            var rowsByBatch = Enumerable.Range(0, count).Select(BatchRows).ToList();
            var infos = Enumerable.Range(0, count).Select(BatchInfoAt).ToList();
            var tabs = BatchTabItems();
            NestPage.AssignPartColors(rowsByBatch.SelectMany(r => r).Select(r => r.Name));   // sama värv nimekirjas ja nestingus
            _hiddenPartCount = 0;
            _inactivePartsQuantity = rowsByBatch.Where((_, i) => i != active).Sum(rows => rows.Sum(r => r.Quantity));
            var entries = new List<PartsListLogic.Entry>();
            foreach (var key in _collapsedBatches.Where(b => !SharedState.Batches.Contains(b)).ToList()) _collapsedBatches.Remove(key);   // eemaldatud partiid
            for (int i = 0; i < count; i++)
            {
                var info = infos[i];
                var batch = SharedState.Batches[i];
                bool isActive = i == active;
                bool collapsed = hybrid && _collapsedBatches.Contains(batch);
                string machineText = info.MachineName ?? Tr("pink?", "machine?");
                string materialText = PartsListLogic.MaterialText(info.Thickness, ListMark(info, infos));
                if (hybrid)
                {
                    var group = new PartGroupNode(i, batch, !collapsed, OnGroupExpandedChanged);
                    UpdateGroupNode(group, tabs[i], info, materialText, rowsByBatch[i].Count);
                    _partNodes.Add(group);
                }
                foreach (var row in rowsByBatch[i]) entries.Add(new PartsListLogic.Entry(row.Id, i, info.MachineId, info.MaterialKey));
                if (collapsed) { _hiddenPartCount += rowsByBatch[i].Count; continue; }
                foreach (var row in rowsByBatch[i])
                {
                    PartNode node = null!;
                    node = new PartNode(row, info.MachineCode, (_, q) => SetNodeQuantity(node, q))
                    {
                        BatchIndex = i,
                        IsActiveBatch = isActive,
                        MachineId = info.MachineId,
                        MaterialKey = info.MaterialKey,
                        MachineText = machineText,
                        MaterialText = materialText,
                        BatchCellsVisibility = hybrid ? Visibility.Collapsed : Visibility.Visible,
                        RowMargin = hybrid ? new Thickness(8, 0, 0, 0) : new Thickness(0),
                    };
                    if (_nodeState.TryGetValue(row.Id, out var st)) { node.IsExpanded = st.Expanded; node.SelectedStep = st.Step; }
                    else node.IsExpanded = true;   // Jüri 27.10: operatsioonid on vaikimisi näha
                    node.Placed = isActive ? _nestPage.PlacedCountFor(row) : InactivePlacedCount(batch, row.Id);
                    _partNodes.Add(node);
                }
            }
            _allEntries = entries;
        }

        private void UpdateGroupNode(PartGroupNode group, JobBatchTab tab, BatchInfo info, string materialText, int rows)
        {
            string tip = Tr(
                "Topeltklõps: muuda pinki / materjali. Parem klõps: partii menüü. Nool: peida / näita detailid.\nCtrl+Shift+klõps pingil: vali sama pingi ja materjaliga detailid; materjalil: kõik sama materjaliga detailid.",
                "Double-click: change machine / material. Right-click: batch menu. Arrow: hide / show the parts.\nCtrl+Shift+click the machine: select the parts with the same machine and material; the material: all parts with the same material.");
            group.Update(tab.Number, info.MachineName ?? Tr("pink?", "machine?"), materialText,
                Tr($"{rows} det.", $"{rows} parts"), tab.ToolTip + "\n" + tip, tab.State, tab.IsActive);
        }

        /// <summary>Partiide olek muutus (kell, partii vahetus): päised värskendatakse kohe; kui partiide hulk või pink/materjal muutus, ehitatakse
        /// nimekiri uuesti (TruTopsi vaate lahtrid, Ctrl+Shift valiku võtmed).</summary>
        private void UpdateGroupHeaders(IReadOnlyList<JobBatchTab> tabs)
        {
            if (LstParts == null) return;
            var groups = _partNodes.OfType<PartGroupNode>().ToList();
            bool hybrid = HybridView;
            bool shapeChanged = hybrid
                ? groups.Count != tabs.Count || groups.Any(g => g.BatchIndex >= SharedState.Batches.Count || !ReferenceEquals(SharedState.Batches[g.BatchIndex], g.Batch))
                : groups.Count > 0;
            var infos = Enumerable.Range(0, SharedState.Batches.Count).Select(BatchInfoAt).ToList();
            bool keysChanged = _allEntries.Any(e => e.Batch >= infos.Count || e.MaterialKey != infos[e.Batch].MaterialKey
                || !string.Equals(e.MachineId, infos[e.Batch].MachineId, StringComparison.OrdinalIgnoreCase))
                || PartNodes.Any(n => n.IsActiveBatch != (n.BatchIndex == SharedState.ActiveBatchIndex));
            if (shapeChanged || keysChanged) { QueuePartsRefresh(); return; }
            foreach (var g in groups) UpdateGroupNode(g, tabs[g.BatchIndex], infos[g.BatchIndex],
                PartsListLogic.MaterialText(infos[g.BatchIndex].Thickness, ListMark(infos[g.BatchIndex], infos)), BatchRows(g.BatchIndex).Count);
        }

        private void OnGroupExpandedChanged(PartGroupNode group, bool expanded)
        {
            if (expanded) _collapsedBatches.Remove(group.Batch);
            else _collapsedBatches.Add(group.Batch);
            QueuePartsRefresh();
        }

        /// <summary>Nestingus valitud detail on kokku pandud aktiivses partiis: partii avatakse nimekirjas. true = nimekiri ehitati uuesti.</summary>
        private bool ExpandActiveGroupFor(string id)
        {
            if (!HybridView || SharedState.ActiveBatchIndex < 0 || SharedState.ActiveBatchIndex >= SharedState.Batches.Count) return false;
            var batch = SharedState.Batches[SharedState.ActiveBatchIndex];
            if (!_collapsedBatches.Contains(batch) || !SharedState.CalcRows.Any(r => r.Id == id)) return false;
            _collapsedBatches.Remove(batch);
            RefreshPartsTree();
            return true;
        }

        // ─── Valik ja partii avamine ─────────────────────────────────────────

        /// <summary>Valiku muutus: päist ei valita; üks valitud detail teises partiis → see partii avatakse (lõuendil tema leht ja detail); aktiivse
        /// partii detail valitakse nestingus nagu varem. Mitme detaili valik (Ctrl/Shift, Ctrl+Shift) partiid ei vaheta.</summary>
        private void OnPartsSelectionChanged(SelectionChangedEventArgs e)
        {
            if (!_syncingPartSelection && e.AddedItems.OfType<PartGroupNode>().Any())
            {
                _syncingPartSelection = true;
                try { foreach (var g in e.AddedItems.OfType<PartGroupNode>().ToList()) LstParts.SelectedItems.Remove(g); }
                finally { _syncingPartSelection = false; }
            }
            UpdatePartsSummary();
            if (_syncingPartSelection) return;
            var selected = SelectedPartNodes().ToList();
            if (PartsListLogic.BatchToOpen(selected.Select(n => n.Entry).ToList(), SharedState.ActiveBatchIndex) is int batch)
            {
                string id = selected[0].Row.Id;
                // Pärast sündmust: partii vahetus ehitab nimekirja uuesti (valiku sündmuse ajal ItemsSource'i ei muudeta).
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    var now = SelectedPartNodes().ToList();
                    if (now.Count == 1 && now[0].Row.Id == id && !now[0].IsActiveBatch) OpenPartInBatch(batch, id);
                }));
                return;
            }
            var focus = e.AddedItems.OfType<PartNode>().LastOrDefault(n => n.IsActiveBatch)
                ?? (selected.Count == 1 && selected[0].IsActiveBatch ? selected[0] : null);
            if (focus == null) return;
            _syncingPartSelection = true;
            try { _nestPage.SelectPartById(focus.Row.Id); }
            finally { _syncingPartSelection = false; }
        }

        /// <summary>Avab partii <paramref name="batch"/> (kui see pole aktiivne), valib nimekirjas detaili <paramref name="rowId"/> ning nestingus selle
        /// esimese eksemplari (vajadusel teisel lehel). false = partiid ei saanud praegu vahetada (nesting arvutab) või seda pole.</summary>
        private bool OpenPartInBatch(int batch, string rowId)
        {
            if (batch < 0 || batch >= SharedState.Batches.Count) return false;
            if (batch != SharedState.ActiveBatchIndex)
            {
                if (_batchListLocked) { CanSwitchBatchLockedHint(); return false; }
                if (!ReferenceEquals(MainFrame.Content, _nestPage)) SetActivePage(BtnNesting, "Calculaator", _nestPage);
                if (!CanSwitchBatch() || !ActivateBatch(batch)) return false;
                RefreshPartsTree();
            }
            if (!SelectSinglePart(rowId)) return false;
            _syncingPartSelection = true;
            try { _nestPage.SelectPartById(rowId); }
            finally { _syncingPartSelection = false; }
            return true;
        }

        private void CanSwitchBatchLockedHint()
            => TxtStatus.Text = Tr("„Nesti kõik partiid” käib – oota, kuni see lõpetab.", "“Nest all batches” is running – wait until it has finished.");

        /// <summary>Valib nimekirjas ainult selle detaili ja kerib selle nähtavale (kokku pandud partii avatakse).</summary>
        private bool SelectSinglePart(string rowId)
        {
            var node = PartNodes.FirstOrDefault(n => n.Row.Id == rowId);
            if (node == null && _allEntries.FirstOrDefault(e => e.RowId == rowId) is { } hidden && hidden.Batch < SharedState.Batches.Count
                && _collapsedBatches.Remove(SharedState.Batches[hidden.Batch]))
            {
                RefreshPartsTree();
                node = PartNodes.FirstOrDefault(n => n.Row.Id == rowId);
            }
            if (node == null) return false;
            _syncingPartSelection = true;
            try
            {
                LstParts.SelectedItems.Clear();
                LstParts.SelectedItem = node;
                LstParts.ScrollIntoView(node);
            }
            finally { _syncingPartSelection = false; }
            UpdatePartsSummary();
            return true;
        }

        /// <summary>Valib nimekirjas need detailid (kokku pandud partiid avatakse). Tagastab valitud ridade arvu. Partiid ei vahetata.</summary>
        private int SelectRowsById(IReadOnlyCollection<string> ids)
        {
            var set = ids.ToHashSet(StringComparer.Ordinal);
            var hidden = _allEntries.Where(e => set.Contains(e.RowId) && e.Batch < SharedState.Batches.Count).Select(e => SharedState.Batches[e.Batch])
                .Where(b => _collapsedBatches.Contains(b)).Distinct().ToList();
            if (hidden.Count > 0)
            {
                foreach (var b in hidden) _collapsedBatches.Remove(b);
                RefreshPartsTree();
            }
            var nodes = PartNodes.Where(n => set.Contains(n.Row.Id)).ToList();
            _syncingPartSelection = true;
            try
            {
                LstParts.SelectedItems.Clear();
                foreach (var n in nodes) LstParts.SelectedItems.Add(n);
                if (nodes.Count > 0) LstParts.ScrollIntoView(nodes[0]);
            }
            finally { _syncingPartSelection = false; }
            UpdatePartsSummary();
            return nodes.Count;
        }

        /// <summary>Ctrl+Shift+klõps (Jüri 08.11): <paramref name="sameMachine"/> = false → kõik sama materjaliga detailid; true → kõik sama pingi JA sama
        /// materjaliga detailid (TruTopsi viga – kõik sama pingi detailid materjalist sõltumata – ei korrata). Tagastab valitud detailide arvu.
        /// Ka Ui.Smoke kutsub seda.</summary>
        public int SelectSimilarParts(string rowId, bool sameMachine)
        {
            var anchor = _allEntries.FirstOrDefault(e => e.RowId == rowId);
            if (anchor == null) return 0;
            return SelectByAnchor(anchor, sameMachine);
        }

        private int SelectByAnchor(PartsListLogic.Entry anchor, bool sameMachine)
        {
            var ids = PartsListLogic.GroupSelect(_allEntries, anchor, sameMachine ? PartsListLogic.Cell.Machine : PartsListLogic.Cell.Material);
            int n = SelectRowsById(ids);
            var info = anchor.Batch < SharedState.Batches.Count ? BatchInfoAt(anchor.Batch) : null;
            string material = info == null ? "" : PartsListLogic.MaterialText(info.Thickness, info.Mark);
            string machine = info?.MachineName ?? "";
            TxtStatus.Text = sameMachine
                ? Tr($"Valitud {n} detaili: pink {machine} ja materjal {material}. Parem klõps: muuda materjali või pinki.",
                    $"Selected {n} parts: machine {machine} and material {material}. Right-click: change the material or machine.")
                : Tr($"Valitud {n} detaili: materjal {material}. Parem klõps: muuda materjali või pinki.",
                    $"Selected {n} parts: material {material}. Right-click: change the material or machine.");
            return n;
        }

        // ─── Hiir: partii päis ja lahtrid ────────────────────────────────────

        /// <summary>Partii päis hiire all (nimekirja rida, mille andmed on <see cref="PartGroupNode"/>).</summary>
        private static PartGroupNode? GroupNodeAt(DependencyObject? hit)
        {
            for (var d = hit; d != null; d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
                if (d is ListBoxItem item) return item.DataContext as PartGroupNode;
            return null;
        }

        /// <summary>Pingi/materjali lahter hiire all (Tag „PartsCell.Machine” / „PartsCell.Material”) kuni nimekirja reani.</summary>
        private static string? CellTagAt(DependencyObject? hit)
        {
            for (var d = hit; d != null && d is not ListBoxItem; d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
                if (d is FrameworkElement { Tag: string tag } && (tag == MachineCellTag || tag == MaterialCellTag)) return tag;
            return null;
        }

        private static bool CtrlShift => (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift)) == (ModifierKeys.Control | ModifierKeys.Shift);

        /// <summary>Vasak klõps partii päisel: nool käib ise (peida/näita); Ctrl+Shift pingil/materjalil valib detailid; topeltklõps avab pingi/materjali
        /// muutmise akna. Päist ennast ei valita. true = klõps oli päisel.</summary>
        private bool GroupHeaderLeftButton(MouseButtonEventArgs e)
        {
            var source = e.OriginalSource as DependencyObject;
            if (GroupNodeAt(source) is not { } group) return false;
            if (FindAncestor<ButtonBase>(source) != null) return true;   // nool: ToggleButton käsitleb klõpsu
            e.Handled = true;
            if (CtrlShift && CellTagAt(source) is { } tag && group.BatchIndex < SharedState.Batches.Count)
            {
                var info = BatchInfoAt(group.BatchIndex);
                SelectByAnchor(new PartsListLogic.Entry(string.Empty, group.BatchIndex, info.MachineId, info.MaterialKey), tag == MachineCellTag);
                return true;
            }
            if (e.ClickCount == 2) EditBatchMachineMaterial(group.BatchIndex);
            return true;
        }

        /// <summary>Parem vajutus partii päisel: rida ei valita, menüü (partii menüü) ehitatakse avamisel.</summary>
        private bool GroupHeaderRightButton(MouseButtonEventArgs e)
        {
            if (GroupNodeAt(e.OriginalSource as DependencyObject) == null) return false;
            _contextAnchor = null;
            e.Handled = true;
            return true;
        }

        /// <summary>TruTopsi vaade: Ctrl+Shift+klõps rea pingi või materjali lahtril.</summary>
        private bool CellGroupSelect(MouseButtonEventArgs e)
        {
            if (!CtrlShift) return false;
            var source = e.OriginalSource as DependencyObject;
            if (CellTagAt(source) is not { } tag || PartNodeAt(source, out _) is not { } node) return false;
            e.Handled = true;
            SelectByAnchor(node.Entry, tag == MachineCellTag);
            return true;
        }

        private static bool IsOnStepItem(DependencyObject? hit)
        {
            PartNodeAt(hit, out bool onStep);
            return onStep;
        }

        /// <summary>Sama rida uues nimekirjas (pärast ümberehitust on sõlmed uued; id järgi).</summary>
        private PartNode? CurrentNode(PartNode? node)
            => node == null ? null : PartNodes.Contains(node) ? node : PartNodes.FirstOrDefault(n => n.Row.Id == node.Row.Id);

        private bool InactiveBatchOperationHint()
        {
            TxtStatus.Text = Tr("Operatsioone muudetakse aktiivse partii detailidel – klõpsa detailil, et selle partii avada.",
                "Operations are changed on the parts of the active batch – click a part to open its batch.");
            return true;
        }

        private static string SkippedOtherBatchesText(int skipped) => skipped <= 0 ? string.Empty
            : Tr($" · {skipped} detaili teistes partiides jäi välja (klõpsa detailil, et partii avada)", $" · {skipped} parts in other batches were skipped (click a part to open its batch)");

        /// <summary>Kogus teise partii detailil: partii avatakse ja kogus rakendub (pärast sündmust – lahter on parajasti muutmisel).</summary>
        private void SetNodeQuantity(PartNode node, int quantity)
        {
            if (node.IsActiveBatch && SharedState.CalcRows.Contains(node.Row)) { _calcPage.SetQuantity(new[] { node.Row }, quantity); UpdatePartsSummary(); return; }
            string id = node.Row.Id;
            int batch = node.BatchIndex;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!OpenPartInBatch(batch, id)) { RefreshPartsTree(); return; }
                var row = SharedState.CalcRows.FirstOrDefault(r => r.Id == id);
                if (row != null) _calcPage.SetQuantity(new[] { row }, quantity);
            }));
        }

        // ─── Menüüd ──────────────────────────────────────────────────────────

        /// <summary>Detaili parem klõps: valitud detailide (ka mitmes partiis) materjali / pingi muutmine, kustutamine ja detaili partii menüü.</summary>
        private void AddSelectionMenuItems(ContextMenu menu, PartNode anchor)
        {
            var nodes = SelectedPartNodes().Contains(anchor) ? SelectedPartNodes().ToList() : new List<PartNode> { anchor };
            var ids = nodes.Select(n => n.Row.Id).ToList();
            string suffix = nodes.Count > 1 ? Tr($" – {nodes.Count} detaili", $" – {nodes.Count} parts") : string.Empty;
            var material = new MenuItem
            {
                Header = Tr("Muuda materjali…", "Change material…") + suffix,
                ToolTip = Tr("Vali uus materjal (ja soovi korral pink): valitud detailid lähevad selle pingi ja materjaliga partiisse (olemasolev või uus).",
                    "Choose the new material (and the machine if needed): the selected parts move to the batch with that machine and material (existing or new)."),
            };
            material.Click += (_, _) => ChangeSelectedPartsBatch(ids, anchor.BatchIndex, materialEntry: true);
            var machine = new MenuItem
            {
                Header = Tr("Muuda pinki…", "Change machine…") + suffix,
                ToolTip = Tr("Vali uus pink (töökava): valitud detailid lähevad selle pingi ja oma materjaliga partiisse (olemasolev või uus).",
                    "Choose the new machine (work plan): the selected parts move to the batch with that machine and their material (existing or new)."),
            };
            machine.Click += (_, _) => ChangeSelectedPartsBatch(ids, anchor.BatchIndex, materialEntry: false);
            var delete = new MenuItem
            {
                Header = nodes.Count > 1 ? Tr($"Kustuta {nodes.Count} detaili", $"Delete {nodes.Count} parts") : Tr("Kustuta detail", "Delete part"),
                InputGestureText = "Delete",
                ToolTip = Tr("Eemalda detail(id) tööst (ka nestingu lehtedelt).", "Remove the part(s) from the job (also from the nesting sheets)."),
            };
            delete.SetResourceReference(Control.ForegroundProperty, "Theme.Named.DangerBrush");
            delete.Click += (_, _) => DeletePartsById(ids);
            var batchMenu = new MenuItem { Header = Tr($"Partii {anchor.BatchIndex + 1}", $"Batch {anchor.BatchIndex + 1}") };
            BuildBatchMenu(batchMenu, anchor.BatchIndex, withNewBatch: true);
            menu.Items.Add(material);
            menu.Items.Add(machine);
            menu.Items.Add(delete);
            menu.Items.Add(batchMenu);
            menu.Items.Add(new Separator());
        }

        /// <summary>Partii menüü (päise parem klõps, detaili menüü alammenüü; endine päise vahekaardi menüü). Käsud käivad aktiivse partii kohta,
        /// seega avatakse partii <paramref name="index"/> enne käsku.</summary>
        private void BuildBatchMenu(ItemsControl menu, int index, bool withNewBatch)
        {
            if (index < 0 || index >= SharedState.Batches.Count) return;
            bool many = SharedState.Batches.Count > 1;
            void Add(string header, string tip, RoutedEventHandler click, bool enabled = true, bool danger = false, bool activate = true)
            {
                var item = BatchMenuItem(header, tip, (s, e) =>
                {
                    if (_batchListLocked) { CanSwitchBatchLockedHint(); return; }
                    if (activate && index != SharedState.ActiveBatchIndex && (index >= SharedState.Batches.Count || !CanSwitchBatch() || !ActivateBatch(index))) return;
                    click(s, e);
                });
                item.IsEnabled = enabled;
                if (danger) item.SetResourceReference(Control.ForegroundProperty, "Theme.Named.DangerBrush");
                menu.Items.Add(item);
            }
            menu.Items.Add(new MenuItem { Header = BatchLabel(index).Replace("_", "__"), IsEnabled = false, FontWeight = FontWeights.SemiBold });
            Add(Tr("Muuda pinki / materjali…", "Change machine / material…"),
                Tr("Ava impordiaken partii töökava (pink), materjali, gaasi ja lehtede muutmiseks (sama mis päise topeltklõps).",
                    "Open the import window to change the batch work plan (machine), material, gas and sheets (same as double-clicking the header)."),
                BtnBatchEdit_Click);
            Add(Tr("Jaga partiideks (materjal/paksus)", "Split into batches (material/thickness)"),
                Tr("Partii detailid erinevate materjalide või paksustega: iga materjal ja paksus saab oma partii (materjal, lehed, nesting), lehe mõõdud küsitakse ühes aknas ja kõik nestitakse.",
                    "Parts of the batch with different materials or thicknesses: each material and thickness gets its own batch (material, sheets, nesting); sheet sizes are asked in one window and all are nested."),
                BtnBatchSplit_Click);
            Add(Tr("Nesti kõik partiid", "Nest all batches"),
                Tr("Arvuta nesting järjest igale partiile oma paksuse, masina ja lehtedega.", "Calculate the nesting of every batch in turn with its own thickness, machine and sheets."),
                BtnBatchNestAll_Click, enabled: many, activate: false);
            menu.Items.Add(new Separator());
            if (withNewBatch)
                Add(Tr("Uus partii", "New batch"),
                    Tr("Uus partii samasse töösse (teine paksus, materjal või masin). Praegune partii jääb alles.", "New batch in the same job (another thickness, material or machine). The current batch is kept."),
                    BtnBatchAdd_Click, activate: false);
            Add(Tr("Eemalda partii", "Remove batch"),
                Tr("Eemalda partii koos selle detailide ja nestinguga (küsib kinnitust).", "Remove the batch with its parts and nesting (asks for confirmation)."),
                BtnBatchRemove_Click, enabled: many, danger: true);
        }

        /// <summary>Päise topeltklõps: partii avatakse ja pingi/materjali muutmise aken (impordiaken partii muutmiseks).</summary>
        private void EditBatchMachineMaterial(int index)
        {
            if (index < 0 || index >= SharedState.Batches.Count) return;
            if (_batchListLocked) { CanSwitchBatchLockedHint(); return; }
            if (index != SharedState.ActiveBatchIndex)
            {
                if (!ReferenceEquals(MainFrame.Content, _nestPage)) SetActivePage(BtnNesting, "Calculaator", _nestPage);
                if (!CanSwitchBatch() || !ActivateBatch(index)) return;
            }
            BtnBatchEdit_Click(this, new RoutedEventArgs());
        }

        // ─── Materjali / pingi muutmine valitud detailidel ───────────────────

        /// <summary>„Muuda materjali… / Muuda pinki…”: impordiaken partii muutmiseks ankru partii pingi ja materjaliga. Mida aknas muudeti, rakendub
        /// kõigile valitud detailidele (menüükirje oma väli – materjal või pink – alati, ka kui see jäi ankru omaks: nii saavad mitme materjaliga
        /// valiku detailid ühe materjali).</summary>
        private void ChangeSelectedPartsBatch(IReadOnlyList<string> ids, int anchorBatch, bool materialEntry)
        {
            if (anchorBatch < 0 || anchorBatch >= SharedState.Batches.Count) return;
            if (_batchListLocked) { CanSwitchBatchLockedHint(); return; }
            if (!CanSwitchBatch()) return;
            var info = BatchInfoAt(anchorBatch);
            var current = MaterialOfBatch(info);
            var choice = ImportPartsDialog.Ask(this, 0, SharedState.WorkPlans, SharedState.Materials, SharedState.Machines,
                info.WorkPlanName, info.MachineId, current?.Key, info.Gas);
            if (choice == null) return;
            bool machineChanged = !string.Equals(choice.Plan.MachineId, info.MachineId, StringComparison.OrdinalIgnoreCase);
            bool materialChanged = MaterialKeyOf(choice.Material) != info.MaterialKey;
            MovePartsTo(ids, materialEntry || materialChanged ? choice.Material : null, !materialEntry || machineChanged ? choice.Plan : null, choice.Gas);
        }

        /// <summary>Viib detailid <paramref name="ids"/> partiisse, mille pink on <paramref name="plan"/> pink (null = detaili praegune) ja materjal
        /// <paramref name="material"/> (null = detaili praegune): olemasolev sama pingi ja materjaliga partii, muidu uus (tühjaks jäänud aktiivne partii
        /// võetakse kasutusele). Lähtepartii nesting märgitakse vananenuks, tühjaks jäänud lähtepartii eemaldatakse; aktiivne (viimane siht)
        /// nestitakse automaatselt. Ükski detail ei kao: tõrke korral jäävad liigutamata detailid aktiivsesse partiisse. Tagastab liigutatud detailide
        /// arvu. Ka Ui.Smoke kutsub seda.</summary>
        public int MovePartsTo(IReadOnlyCollection<string> ids, MaterialConfig? material, WorkPlan? plan, string? gas = null)
        {
            var set = ids.ToHashSet(StringComparer.Ordinal);
            var selected = _allEntries.Where(e => set.Contains(e.RowId)).ToList();
            var moves = PartsListLogic.PlanChange(selected, plan?.MachineId, material == null ? null : MaterialKeyOf(material));
            if (moves.Count == 0)
            {
                TxtStatus.Text = selected.Count == 0 ? Tr("Detaile pole valitud.", "No parts selected.")
                    : Tr("Valitud detailid on juba selle pingi ja materjaliga partiis.", "The selected parts are already in the batch with this machine and material.");
                return 0;
            }
            if (_batchListLocked) { CanSwitchBatchLockedHint(); return 0; }
            if (!CanSwitchBatch()) return 0;

            var batchRefs = SharedState.Batches.ToList();
            var sources = moves.SelectMany(m => m.Entries).Select(e => e.Batch).Distinct().OrderBy(b => b).ToList();
            var sourceInfo = sources.ToDictionary(b => b, BatchInfoAt);
            var sourceMaterial = sources.ToDictionary(b => b, b => MaterialOfBatch(sourceInfo[b]));
            var pulled = new Dictionary<string, CalcRowItem>(StringComparer.Ordinal);
            var touched = new HashSet<ProductionBatch>(ReferenceEqualityComparer.Instance);
            var moved = new List<string>();
            bool failed = false;
            _nestPage.AutoNestEnabled = false;   // liigutuse ajal ei arvutata (partii vahetus); lõpus arvutatakse aktiivne partii
            try
            {
                using (_nestPage.SuppressAutoNest())
                {
                    // 1. Read välja lähtepartiidest (iga lähtepartii avatakse korra; paigutused lehtedelt ära).
                    foreach (int src in sources)
                    {
                        int index = SharedState.Batches.IndexOf(batchRefs[src]);
                        if (index < 0 || (index != SharedState.ActiveBatchIndex && !ActivateBatch(index))) { failed = true; break; }
                        var srcIds = moves.SelectMany(m => m.Entries).Where(e => e.Batch == src).Select(e => e.RowId).ToHashSet(StringComparer.Ordinal);
                        _nestPage.RemovePartsFromLayout(srcIds);
                        foreach (var row in SharedState.CalcRows.Where(r => srcIds.Contains(r.Id)).ToList())
                        {
                            SharedState.CalcRows.Remove(row);
                            pulled[row.Id] = row;
                        }
                        touched.Add(batchRefs[src]);
                    }
                    // 2. Read sihtpartiidesse (olemasolev sama pingi ja materjaliga partii või uus).
                    foreach (var move in failed ? new List<PartsListLogic.Move>() : moves)
                    {
                        var rows = move.Entries.Select(e => pulled.TryGetValue(e.RowId, out var r) ? r : null).OfType<CalcRowItem>().ToList();
                        if (rows.Count == 0) continue;
                        var srcInfo = sourceInfo[move.Entries[0].Batch];
                        var targetPlan = plan ?? PlanOf(srcInfo);
                        var targetMaterial = material ?? sourceMaterial[move.Entries[0].Batch];
                        bool keepThicknessUnset = targetMaterial == null;
                        targetMaterial ??= SharedState.ChosenFirst(srcInfo.ChosenKey).FirstOrDefault(m => m.GroupLabel == srcInfo.Group && MaterialSelection.MatchesDisplay(m, srcInfo.Mark, srcInfo.Temper))
                            ?? SharedState.Materials.FirstOrDefault();
                        if (targetPlan == null || targetMaterial == null) { failed = true; break; }
                        var targets = Enumerable.Range(0, SharedState.Batches.Count).Select(BatchInfoAt).Select(i => new PartsListLogic.Target(i.MachineId, i.MaterialKey)).ToList();
                        int target = PartsListLogic.FindBatch(targets, move.Target);
                        bool newBatch = target < 0;
                        if (!newBatch) { if (target != SharedState.ActiveBatchIndex && !ActivateBatch(target)) { failed = true; break; } }
                        else if (SharedState.CalcRows.Count > 0 && !CreateBatch()) { failed = true; break; }   // tühi aktiivne partii võetakse kasutusele
                        foreach (var row in rows) { SharedState.CalcRows.Add(row); pulled.Remove(row.Id); }
                        if (newBatch) ApplyBatchSelection(new ImportPartsDialog.Choice(targetPlan, targetMaterial, gas ?? srcInfo.Gas), keepThicknessUnset);
                        else _calcPage.ApplyImportSelection();   // partii valik jääb; read saavad selle paksuse ja hinnad arvutatakse
                        var previousPlan = PlanOf(srcInfo);
                        if (plan != null && !ReferenceEquals(previousPlan, plan)) ApplyPlanOperations(rows, plan, previousPlan);   // uue pingi töökava lisatööd
                        _calcPage.AfterOperationsChanged(rows);
                        touched.Add(SharedState.Batches[SharedState.ActiveBatchIndex]);
                        moved.AddRange(rows.Select(r => r.Id));
                    }
                }
            }
            finally
            {
                foreach (var row in pulled.Values) SharedState.CalcRows.Add(row);   // ükski detail ei kao
                var active = SharedState.Batches[SharedState.ActiveBatchIndex];
                // Lähtepartiide salvestatud nesting sisaldab liigutatud detaile: vananenuks (avamisel arvutatakse uuesti, eksport ootab).
                foreach (var b in touched.Where(b => !ReferenceEquals(b, active)))
                    if (b.Snapshot.Nesting != null) b.Snapshot.Nesting.NestStale = true;
                // Tühjaks jäänud lähtepartii kaob (nagu TruTopsis kaob materjali rühm, kui selle detailid viiakse mujale).
                foreach (var b in touched.Where(b => !ReferenceEquals(b, active) && BatchRowCount(b) == 0).ToList())
                    if (SharedState.Batches.Count > 1) SharedState.Batches.Remove(b);
                SharedState.ActiveBatchIndex = Math.Max(0, SharedState.Batches.IndexOf(active));
                _nestPage.AutoNestEnabled = true;
                _nestPage.MarkInputChanged();
                _batchListSignature = string.Empty;
                RefreshBatchList();
                RefreshPartsTree();
                UpdateStatBar();
            }
            SelectRowsById(moved);
            string where = BatchLabel(SharedState.ActiveBatchIndex, shortLabel: true);
            TxtStatus.Text = (failed ? Tr("Liigutamine katkes – liigutamata detailid jäid aktiivsesse partiisse. ", "Moving stopped – the remaining parts stayed in the active batch. ") : "")
                + Tr($"Liigutatud {moved.Count} detaili ({where}); teiste muudetud partiide nesting arvutatakse partii avamisel uuesti.",
                    $"Moved {moved.Count} parts ({where}); the nesting of the other changed batches is recalculated when the batch is opened.");
            AppLogger.Log("Partiid", TxtStatus.Text);
            return moved.Count;
        }

        // ─── Kustutamine ─────────────────────────────────────────────────────

        /// <summary>Kiri v2 (ülevaatus): klaviatuuri Delete küsib alati kinnitust (<paramref name="alwaysConfirm"/>) – tagasivõtmist pole.</summary>
        private void DeleteSelectedParts(bool alwaysConfirm = false)
            => DeletePartsById(SelectedPartNodes().Select(n => n.Row.Id).ToList(), alwaysConfirm: alwaysConfirm);

        /// <summary>Kustutab detailid tööst (Jüri 08.11, kiri v2): aktiivse partii read Kalkulatsioonist ja nende eksemplarid nestingu lehtedelt (nesting
        /// arvutatakse automaatselt uuesti); teise partii read selle hetktõmmisest koos paigutustega (nesting vananenuks). Kinnitus, kui mõni detail
        /// on paigutatud või kustutatakse mitu. Tagasivõtmist programmis pole – detaili saab uuesti importida. Tagastab kustutatud detailide arvu.
        /// Ka Ui.Smoke kutsub seda (<paramref name="confirm"/> = false).</summary>
        public int DeletePartsById(IReadOnlyCollection<string> ids, bool confirm = true, bool alwaysConfirm = false)
        {
            var set = ids.ToHashSet(StringComparer.Ordinal);
            var entries = _allEntries.Where(e => set.Contains(e.RowId)).ToList();
            if (entries.Count == 0) return 0;
            if (_nestPage.IsBusy || _nestAllRunning || _switchingBatch || _batchListLocked)
            {
                TxtStatus.Text = Tr("Oota, kuni nesting lõpetab arvutamise – siis saab detaili kustutada.", "Wait until nesting has finished – then the part can be deleted.");
                return 0;
            }
            var names = entries.Select(e => BatchRows(e.Batch).FirstOrDefault(r => r.Id == e.RowId)?.Name ?? "?").ToList();
            int placed = entries.Sum(e => e.Batch == SharedState.ActiveBatchIndex
                ? (SharedState.CalcRows.FirstOrDefault(r => r.Id == e.RowId) is { } row ? _nestPage.PlacedCountFor(row) ?? 0 : 0)
                : (InactivePlacedCount(SharedState.Batches[e.Batch], e.RowId) ?? 0));
            if (confirm && (alwaysConfirm || PartsListLogic.DeleteNeedsConfirmation(entries.Count, placed)))
            {
                string what = entries.Count == 1 ? Tr($"detail „{names[0]}”", $"the part “{names[0]}”") : Tr($"{entries.Count} detaili", $"{entries.Count} parts");
                string text = Tr($"Kustutada {what} tööst?", $"Delete {what} from the job?")
                    + (placed > 0 ? Tr($"\n\nNestingus on paigutatud {placed} tk – need eemaldatakse lehtedelt ja nesting arvutatakse uuesti.",
                        $"\n\n{placed} pcs are placed in the nesting – they are removed from the sheets and the nesting is recalculated.") : "")
                    + Tr("\n\nKustutamist ei saa tagasi võtta (detaili saab uuesti importida).", "\n\nDeleting cannot be undone (the part can be imported again).");
                if (MessageBox.Show(text, Tr("Kustuta detail", "Delete part"), MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
                    return 0;
            }
            foreach (var group in entries.GroupBy(e => e.Batch))
            {
                var batchIds = group.Select(e => e.RowId).ToHashSet(StringComparer.Ordinal);
                if (group.Key == SharedState.ActiveBatchIndex)
                {
                    _nestPage.RemovePartsFromLayout(batchIds);
                    foreach (var row in SharedState.CalcRows.Where(r => batchIds.Contains(r.Id)).ToList()) SharedState.CalcRows.Remove(row);   // nesting vananeb → automaatne nesting
                    continue;
                }
                var batch = SharedState.Batches[group.Key];
                batch.LiveRows?.RemoveAll(r => batchIds.Contains(r.Id));
                PartsListLogic.RemoveRows(batch.Snapshot, batchIds);
                if (batch.LiveSheets is { Count: > 0 } sheets) batch.LiveSheets = PartsListLogic.RemovePlacements(sheets, batchIds, out _);
            }
            foreach (var id in set) _nodeState.Remove(id);
            _batchListSignature = string.Empty;
            RefreshBatchList();
            RefreshPartsTree();
            UpdateStatBar();
            TxtStatus.Text = (entries.Count == 1 ? Tr($"Kustutatud: {names[0]}", $"Deleted: {names[0]}") : Tr($"Kustutatud {entries.Count} detaili", $"Deleted {entries.Count} parts"))
                + (placed > 0 ? Tr(" – nesting arvutatakse uuesti.", " – the nesting is recalculated.") : ".");
            AppLogger.Log("Detailid", TxtStatus.Text + " " + string.Join(", ", names.Take(20)));
            return entries.Count;
        }
    }

    /// <summary>Jüri 08.11 (kiri v2): hübriidvaate partii päis detailide nimekirjas – number, pink, materjal, detailide arv ja nestingu olek (täpp).</summary>
    public sealed class PartGroupNode : INotifyPropertyChanged
    {
        private readonly Action<PartGroupNode, bool>? _expandedChanged;
        private bool _expanded;
        private string _number = string.Empty, _machineText = string.Empty, _materialText = string.Empty, _countText = string.Empty,
            _toolTip = string.Empty, _state = "none";
        private bool _isActive;

        public PartGroupNode(int batchIndex, ProductionBatch batch, bool expanded, Action<PartGroupNode, bool>? expandedChanged)
        {
            BatchIndex = batchIndex;
            Batch = batch;
            _expanded = expanded;
            _expandedChanged = expandedChanged;
        }

        /// <summary>Partii koht (0…) <see cref="SharedState.Batches"/>-is nimekirja ehitamise hetkel.</summary>
        public int BatchIndex { get; }
        public ProductionBatch Batch { get; }
        public string Number => _number;
        public string MachineText => _machineText;
        public string MaterialText => _materialText;
        public string CountText => _countText;
        public string ToolTip => _toolTip;
        /// <summary>„nested”, „busy”, „stale”, „none” – nagu endisel päise vahekaardil (<see cref="MainWindow.JobBatchTab"/>).</summary>
        public string State => _state;
        public bool IsActive => _isActive;

        /// <summary>Kas partii detailid on nimekirjas näha (nool päise alguses).</summary>
        public bool IsExpanded
        {
            get => _expanded;
            set
            {
                if (_expanded == value) return;
                _expanded = value;
                OnChanged(nameof(IsExpanded)); OnChanged(nameof(ExpandGlyph));
                _expandedChanged?.Invoke(this, value);
            }
        }

        public string ExpandGlyph => _expanded ? "▾" : "▸";

        public void Update(string number, string machine, string material, string count, string toolTip, string state, bool isActive)
        {
            Set(ref _number, number, nameof(Number));
            Set(ref _machineText, machine, nameof(MachineText));
            Set(ref _materialText, material, nameof(MaterialText));
            Set(ref _countText, count, nameof(CountText));
            Set(ref _toolTip, toolTip, nameof(ToolTip));
            Set(ref _state, state, nameof(State));
            if (_isActive != isActive) { _isActive = isActive; OnChanged(nameof(IsActive)); }
        }

        private void Set(ref string field, string value, string name)
        {
            if (string.Equals(field, value, StringComparison.Ordinal)) return;
            field = value;
            OnChanged(name);
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        private void OnChanged(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
