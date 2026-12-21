using FinestSteelCalculator.App.Wpf.Models;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.App.Wpf.Views;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Services;
using Microsoft.Win32;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

using MessageBox = FinestSteelCalculator.App.Wpf.Services.LocalizedMessageBox;

namespace FinestSteelCalculator.App.Wpf
{
    /// <summary>
    /// 2.7.31 tööala (Lehe kiri 26.10):
    /// <list type="bullet">
    /// <item>detailide nimekiri külgmenüüs (p 2.1.4): nimi ja kogus, detaili all operatsioonid teostuse järjekorras (10 JOONEST, 20 pink, lisatööd, KOMPL);
    ///   mitme detaili valik (Ctrl/Shift); valik sünkroonis nestinguga ja vahekaardiga „Detaili info”;</item>
    /// <item>kogused (p 2.1.4.1): kogus valitud detailidele (valikuta kõigile), komplektid korrutavad kõik, iga detaili kogus oma lahtris;</item>
    /// <item>Alt+G (p 2.1.5.2): lisab operatsiooni valitud operatsiooni ette (kõigile valitud detailidele), numbrid nummerdatakse ümber; Delete eemaldab lisaoperatsiooni;</item>
    /// <item>lohistamise ala (p 1.2): failid → impordiaken (töökava, materjal, gaas) → partii;</item>
    /// <item>ekspordi menüü päises (p 2.1.2.1).</item>
    /// </list>
    /// </summary>
    public partial class MainWindow
    {
        /// <summary>Nimekirja read: <see cref="PartNode"/> (detail) ja hübriidvaates ka <see cref="PartGroupNode"/> (partii päis; Jüri 08.11, kiri v2).</summary>
        private readonly ObservableCollection<object> _partNodes = new();
        /// <summary>Nimekirja detailide read (päised välja jäetud).</summary>
        private IEnumerable<PartNode> PartNodes => _partNodes.OfType<PartNode>();
        /// <summary>Valitud detailid (päist ei valita; kui klaviatuur selle siiski valis, jäetakse see välja).</summary>
        private IEnumerable<PartNode> SelectedPartNodes() => LstParts.SelectedItems.OfType<PartNode>();
        private readonly Dictionary<string, (bool Expanded, int Step)> _nodeState = new(StringComparer.Ordinal);
        private readonly HashSet<string> _stateOverrides = new(StringComparer.Ordinal);
        /// <summary>Rida, mille peal tehti parem klõps: menüü ja lisamine käivad selle järgi ka siis, kui valikus on mitu rida (SelectedItem oleks esimene).</summary>
        private PartNode? _contextAnchor;
        private bool _syncingPartSelection;
        private bool _partsRefreshQueued;
        private IReadOnlyList<OperationCatalog.Entry>? _operationCatalog;
        /// <summary>27.10 disain: rida, millelt võib alata lohistamine lõuendile, ja vajutuse koht.</summary>
        private PartNode? _partDragNode;
        private Point _partDragStart;
        /// <summary>Rida hiire all – selle detaili eksemplarid on lõuendil valge kontuuriga (NestPage.HighlightPart).</summary>
        private string? _hoverPartId;

        private void InitPartsTree()
        {
            LstParts.ItemsSource = _partNodes;
            SharedState.CalcRows.CollectionChanged += (_, _) => QueuePartsRefresh();
            SharedState.SelectedMachineChanged += () => Dispatcher.BeginInvoke(new Action(QueuePartsRefresh));
            _nestPage.PartSelected += OnNestPartSelected;
            _nestPage.PlacedCountsChanged += UpdatePartNodesPlaced;   // 27.10 disain: paigutatud/kokku ridadel
            PreviewKeyDown += MainWindow_PreviewKeyDownAltG;
            RefreshPartsTree();
        }

        private void QueuePartsRefresh()
        {
            if (_partsRefreshQueued) return;
            _partsRefreshQueued = true;
            Dispatcher.BeginInvoke(new Action(() => { _partsRefreshQueued = false; RefreshPartsTree(); }), System.Windows.Threading.DispatcherPriority.Background);
        }

        private string CurrentMachineCode()
            => SharedState.Machines.FirstOrDefault(m => m.Id == SharedState.SelectedMachineId)?.MonitorCodeOrDefault ?? "?";

        /// <summary>Ehitab nimekirja ridadest uuesti; laiendus, valitud operatsioon ja valitud read jäävad. Jüri 08.11 (kiri v2): nimekirjas on kõigi
        /// partiide detailid – hübriidvaates partii päise all, TruTopsi vaates ühes loendis pingi ja materjaliga (<see cref="BuildPartsListItems"/>).</summary>
        private void RefreshPartsTree()
        {
            if (LstParts == null) return;
            var selectedIds = SelectedPartNodes().Select(n => n.Row.Id).ToHashSet(StringComparer.Ordinal);
            // Alt+G / menüü / Delete panevad soovitud oleku ette (_stateOverrides); neid ei kirjutata vana sõlme olekuga üle (ülevaatus 27.10).
            foreach (var n in PartNodes) { if (!_stateOverrides.Contains(n.Row.Id)) _nodeState[n.Row.Id] = (n.IsExpanded, n.SelectedStep); n.Detach(); }
            _stateOverrides.Clear();
            _partDragNode = null;
            _syncingPartSelection = true;
            try
            {
                _partNodes.Clear();
                BuildPartsListItems();   // MainWindow.PartsList.cs
                foreach (var n in PartNodes.Where(n => selectedIds.Contains(n.Row.Id))) LstParts.SelectedItems.Add(n);
            }
            finally { _syncingPartSelection = false; }
            UpdatePartsSummary();
            if (TxtWsSets != null && !TxtWsSets.IsKeyboardFocusWithin) TxtWsSets.Text = _calcPage.KitCount.ToString();
        }

        private void UpdatePartsSummary()
        {
            if (TxtPartsSummary == null) return;
            // Jüri 08.11: nimekirjas on kõigi partiide detailid – kokkuvõte samuti.
            int rows = PartNodes.Count() + _hiddenPartCount, qty = SharedState.CalcRows.Sum(r => r.Quantity) + _inactivePartsQuantity;
            int selected = SelectedPartNodes().Count();
            TxtPartsSummary.Text = rows == 0 ? "" : selected > 1 ? Tr($"{selected} valitud · {rows} det.", $"{selected} selected · {rows} parts")
                : Tr($"{rows} det. · {qty} tk", $"{rows} parts · {qty} pcs");
        }

        /// <summary>27.10 disain: nestingu paigutatud kogused ridadele (kutsub NestPage, kui arvud muutusid – mitte hiire liigutusel).</summary>
        private void UpdatePartNodesPlaced()
        {
            foreach (var node in PartNodes.Where(n => n.IsActiveBatch)) node.Placed = _nestPage.PlacedCountFor(node.Row);
        }

        private void LstParts_SelectionChanged(object sender, SelectionChangedEventArgs e) => OnPartsSelectionChanged(e);   // MainWindow.PartsList.cs

        private void OnNestPartSelected(string? id)
        {
            if (_syncingPartSelection || id == null) return;
            var node = PartNodes.FirstOrDefault(n => n.IsActiveBatch && n.Row.Id == id);
            if (node == null && ExpandActiveGroupFor(id)) node = PartNodes.FirstOrDefault(n => n.IsActiveBatch && n.Row.Id == id);   // kokku pandud partii avatakse
            if (node == null) return;
            _syncingPartSelection = true;
            try
            {
                LstParts.SelectedItems.Clear();
                LstParts.SelectedItem = node;
                LstParts.ScrollIntoView(node);
            }
            finally { _syncingPartSelection = false; }
            UpdatePartsSummary();
        }

        private void PartQuantity_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter || sender is not TextBox box) return;
            box.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
            e.Handled = true;
        }

        /// <summary>Valitud detailid aktiivses partiis; valikuta kõik aktiivse partii detailid. Teiste partiide valitud detailid (Ctrl+Shift valik) jäävad
        /// välja – kogust muudetakse partii avamisel (<paramref name="skipped"/> = mitu jäi välja).</summary>
        private List<CalcRowItem> SelectedOrAllRows(out int skipped)
        {
            var nodes = SelectedPartNodes().ToList();
            skipped = nodes.Count(n => !n.IsActiveBatch);
            var selected = nodes.Where(n => n.IsActiveBatch).Select(n => n.Row).ToList();
            return selected.Count > 0 || skipped > 0 ? selected : SharedState.CalcRows.ToList();
        }

        private void TxtWsQuantity_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            if (!int.TryParse(TxtWsQuantity.Text.Trim(), out int qty) || qty < 1)
            {
                TxtStatus.Text = Tr("Kogus peab olema positiivne täisarv (nt 10).", "Quantity must be a positive whole number (e.g. 10).");
                return;
            }
            var rows = SelectedOrAllRows(out int skipped);
            if (rows.Count > 0) _calcPage.SetQuantity(rows, qty);
            TxtStatus.Text = Tr($"Kogus {qty} – {rows.Count} detaili.", $"Quantity {qty} – {rows.Count} parts.") + SkippedOtherBatchesText(skipped);
            UpdatePartsSummary();
        }

        private void TxtWsSets_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            CommitWorkspaceSets();
        }

        private void TxtWsSets_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e) => CommitWorkspaceSets();

        private void CommitWorkspaceSets()
        {
            if (!int.TryParse(TxtWsSets.Text.Trim(), out int kit) || kit < 1)
            {
                TxtWsSets.Text = _calcPage.KitCount.ToString();
                return;
            }
            if (kit == _calcPage.KitCount) return;
            _calcPage.ApplyKitFromWorkspace(kit);
            UpdatePartsSummary();
        }

        // ─── Alt+G ja Delete: operatsioonid ──────────────────────────────────

        private void MainWindow_PreviewKeyDownAltG(object sender, KeyEventArgs e)
        {
            bool altG = e.Key == Key.System && e.SystemKey == Key.G && (Keyboard.Modifiers & ModifierKeys.Alt) != 0;
            if (!altG || _settingsMode) return;
            e.Handled = true;
            AddOperationToSelection();
        }

        private void LstParts_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.OriginalSource is TextBox) return;   // koguse lahtris kustutab Delete märgi, mitte operatsiooni
            // Kiri v2 (Jüri 08.11, ülevaatus): Delete eemaldab kõigepealt valitud lisaoperatsiooni (nagu enne) – fookusega operatsiooni rea detail
            // (operatsioonide nimekirja Tag), muidu valitud detail, millel on eemaldatav operatsioon valitud. Alles siis kustutab valitud detaili(d),
            // alati kinnitusega (tagasivõtmist pole).
            if (e.Key == Key.Delete)
            {
                var source = e.OriginalSource as DependencyObject;
                var focused = FindAncestor<ListBox>(source) is { Tag: PartNode tagged } ? tagged : IsOnStepItem(source) ? PartNodeAt(source, out _) : null;
                if (focused != null && focused.SelectedStep >= 0) { e.Handled = RemoveSelectedOperation(focused); return; }
                var withStep = (LstParts.SelectedItem is PartNode primary && HasRemovableStep(primary) ? primary : null)
                    ?? SelectedPartNodes().FirstOrDefault(HasRemovableStep);
                if (withStep != null) { e.Handled = RemoveSelectedOperation(withStep); return; }
                if (SelectedPartNodes().Any()) { e.Handled = true; DeleteSelectedParts(alwaysConfirm: true); }
                return;
            }
            if (LstParts.SelectedItem is not PartNode node || node.SelectedStep < 0) return;
            if (e.Key == Key.System && (Keyboard.Modifiers & ModifierKeys.Alt) != 0 && e.SystemKey is Key.Up or Key.Down)
                e.Handled = MoveSelectedOperation(node, e.SystemKey == Key.Up ? -1 : 1);   // Alt+↑/↓: lisatöö üles/alla
        }

        private void StepList_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (sender is not FrameworkElement { Tag: PartNode node }) return;
            if (e.Key == Key.Delete) e.Handled = RemoveSelectedOperation(node);
            else if (e.Key == Key.System && (Keyboard.Modifiers & ModifierKeys.Alt) != 0 && e.SystemKey is Key.Up or Key.Down)
                e.Handled = MoveSelectedOperation(node, e.SystemKey == Key.Up ? -1 : 1);
        }

        /// <summary>Lisab operatsiooni valitud detailidele valitud operatsiooni ette. <paramref name="code"/> null = küsitakse dialoogis (Alt+G);
        /// parema hiire menüü annab koodi otse.</summary>
        private void AddOperationToSelection(string? code = null, PartNode? anchor = null)
        {
            // Jüri 08.11: operatsioone muudetakse aktiivse partii detailidel (pink = aktiivse partii pink); teiste partiide valitud detailid jäävad välja.
            var all = SelectedPartNodes().ToList();
            var targets = all.Where(n => n.IsActiveBatch).ToList();
            anchor = anchor != null && targets.Contains(anchor) ? anchor : LstParts.SelectedItem is PartNode { IsActiveBatch: true } first ? first : targets.FirstOrDefault();
            if (targets.Count == 0 && all.Count > 0)
            {
                TxtStatus.Text = Tr("Operatsioone muudetakse aktiivse partii detailidel – klõpsa detailil, et selle partii avada.",
                    "Operations are changed on the parts of the active batch – click a part to open its batch.");
                return;
            }
            if (targets.Count == 0)
            {
                TxtStatus.Text = Tr("Alt+G: vali esmalt vasakult detail (või mitu, Ctrl/Shift) ja selle operatsioon, mille ette uus lisatakse.",
                    "Alt+G: first select a part on the left (or several with Ctrl/Shift) and the operation to insert before.");
                return;
            }
            _operationCatalog ??= OperationCatalog.Load();
            code ??= OperationPickerDialog.Ask(this, _operationCatalog);
            if (code == null) return;
            string machine = CurrentMachineCode();
            int anchorStep = anchor?.SelectedStep ?? -1;
            foreach (var node in targets)
            {
                // Kiri v2 (Jüri 08.11): iga detail oma valitud operatsiooni ette (Ctrl+klõps valib igas detailis oma); valikuta detail ankru järgi.
                int step = node.SelectedStep >= 0 ? node.SelectedStep : anchorStep;
                var before = ExtraCodes(node.Row, machine);
                // Uue operatsiooni rida marsruudis (2 = esimene lisaoperatsioon pärast JOONEST-i ja pinki).
                int newStep = 2 + WorkPlans.InsertIndex(WorkPlans.Route(machine, before), step);
                SetExtras(node.Row, WorkPlans.Insert(before, machine, step, code), machine);
                // Uus operatsioon jääb igas detailis valituks (järgmine Alt+G lisab selle ette, nagu TruTopsis).
                _nodeState[node.Row.Id] = (true, newStep);
                _stateOverrides.Add(node.Row.Id);
            }
            _calcPage.AfterOperationsChanged(targets.Select(n => n.Row));
            RefreshPartsTree();
            TxtStatus.Text = Tr($"Lisatud {code} – {targets.Count} detaili.", $"Added {code} – {targets.Count} parts.") + SkippedOtherBatchesText(all.Count - targets.Count);
            AppLogger.Log("Operatsioonid", $"Alt+G: {code} lisatud {targets.Count} detailile");
        }

        // ─── Parema hiire menüü (Jüri 27.10): operatsioonid otse nimekirjast ─────

        /// <summary>Parem klõps valib rea (ja operatsiooni), mille peal klõpsati, nagu vasak klõps – menüü käib siis selle kohta.</summary>
        private void LstParts_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (GroupHeaderRightButton(e)) return;   // partii päis: menüü käib partii kohta (MainWindow.PartsList.cs)
            SelectUnderMouse(e, rightButton: true);
        }

        /// <summary>Vasak klõps operatsioonil: sisemine nimekiri neelab klõpsu, nii et detail ise jääks valimata – valitakse ka detail.</summary>
        private void LstParts_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            // Jüri 08.11 (kiri v2): partii päis (nool, topeltklõps, Ctrl+Shift) ja Ctrl+Shift+klõps pingi/materjali lahtril (MainWindow.PartsList.cs).
            if (GroupHeaderLeftButton(e) || CellGroupSelect(e)) { _partDragNode = null; return; }
            // 27.10 disain: vajutus detaili real (mitte kogusel, laiendusnupul ega operatsioonil) võib alata lohistamise lõuendile.
            // Jüri 08.11: ainult aktiivse partii detail (teise partii detail avab klõpsuga oma partii).
            var source = e.OriginalSource as DependencyObject;
            _partDragNode = FindAncestor<System.Windows.Controls.Primitives.TextBoxBase>(source) != null || FindAncestor<System.Windows.Controls.Primitives.ButtonBase>(source) != null
                ? null : PartNodeAt(source, out bool onStep) is { IsActiveBatch: true } n && !onStep ? n : null;
            _partDragStart = e.GetPosition(LstParts);
            SelectUnderMouse(e, rightButton: false);
        }

        /// <summary>27.10 disain: hõljutud rea detail tõstetakse lõuendil esile; vajutatud rida lohistatakse lõuendile (lisatakse kukkumise kohta).</summary>
        private void LstParts_PreviewMouseMove(object sender, MouseEventArgs e)
        {
            string? id = PartNodeAt(e.OriginalSource as DependencyObject, out _)?.Row.Id;
            if (!string.Equals(id, _hoverPartId, StringComparison.Ordinal)) { _hoverPartId = id; _nestPage.HighlightPart(id); }
            if (_partDragNode == null) return;
            if (e.LeftButton != MouseButtonState.Pressed) { _partDragNode = null; return; }
            var pos = e.GetPosition(LstParts);
            if (Math.Abs(pos.X - _partDragStart.X) < SystemParameters.MinimumHorizontalDragDistance
                && Math.Abs(pos.Y - _partDragStart.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            var drag = _partDragNode;
            _partDragNode = null;
            _hoverPartId = null;
            _nestPage.HighlightPart(null);
            DragDrop.DoDragDrop(LstParts, new DataObject(NestPage.PartDragFormat, drag.Row), DragDropEffects.Copy);
        }

        private void LstParts_MouseLeave(object sender, MouseEventArgs e)
        {
            if (_hoverPartId == null) return;
            _hoverPartId = null;
            _nestPage.HighlightPart(null);
        }

        /// <summary>Detaili rida hiire all; <paramref name="onStep"/> = klõps oli rea operatsioonil (sisemine nimekiri).</summary>
        private static PartNode? PartNodeAt(DependencyObject? hit, out bool onStep)
        {
            onStep = false;
            for (var d = hit; d != null; d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            {
                if (d is not ListBoxItem item) continue;
                if (item.DataContext is StepItem) onStep = true;
                else if (item.DataContext is PartNode node) return node;
            }
            return null;
        }

        private static T? FindAncestor<T>(DependencyObject? d) where T : DependencyObject
        {
            for (var cur = d; cur != null; cur = cur is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(cur) : LogicalTreeHelper.GetParent(cur))
                if (cur is T found) return found;
            return null;
        }

        private void SelectUnderMouse(MouseButtonEventArgs e, bool rightButton)
        {
            if (rightButton) _contextAnchor = null;
            if (e.OriginalSource is TextBox) return;
            var hit = e.OriginalSource as DependencyObject;
            ListBoxItem? inner = null, outer = null;
            for (var d = hit; d != null; d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            {
                if (d is not ListBoxItem item) continue;
                if (item.DataContext is StepItem) inner ??= item;
                else if (item.DataContext is PartNode) { outer = item; break; }
            }
            if (outer == null) return;
            if (!rightButton && inner == null) return;              // tavaline klõps detaili real: ListBox valib ise (Ctrl/Shift kaasa arvatud)
            if (inner != null) inner.IsSelected = true;            // operatsioon (SelectedStep kahepoolse seose kaudu)
            bool ctrl = (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift)) != 0;
            if (!outer.IsSelected)
            {
                if (!ctrl) LstParts.SelectedItems.Clear();
                outer.IsSelected = true;
            }
            LstParts.SelectedItem ??= outer.DataContext;
            if (rightButton) _contextAnchor = outer.DataContext as PartNode;
            // Kiri v2 (Jüri 08.11): Ctrl/Shift + klõps teise detaili operatsioonil – sisemine nimekiri (SelectionMode Single) tühistas
            // Ctrl-klõpsuga just tehtud valiku, nii et valituks jäi ainult esimene operatsioon. Klõps on siin käsitletud; fookus operatsioonile.
            if (!rightButton && inner != null && ctrl)
            {
                inner.Focus();
                e.Handled = true;
            }
        }

        /// <summary>Menüü sisu ehitatakse avamisel: kataloogi operatsioonid (lisatakse valitud operatsiooni ette), eemaldamine ja dialoog.</summary>
        private void LstParts_ContextMenuOpening(object sender, ContextMenuEventArgs e)
        {
            if (LstParts.ContextMenu is not { } menu) return;
            menu.Items.Clear();
            if (e.OriginalSource is TextBox) { e.Handled = true; return; }   // koguse lahtri oma menüü (lõika/kopeeri) jääb WPF-ile; tee seal ei näidata meie menüüd
            // Jüri 08.11 (kiri v2): partii päisel partii menüü (endise päise vahekaardi menüü).
            if (GroupNodeAt(e.OriginalSource as DependencyObject) is { } group) { BuildBatchMenu(menu, group.BatchIndex, withNewBatch: true); return; }
            var anchor = CurrentNode(_contextAnchor) ?? LstParts.SelectedItem as PartNode;
            if (anchor == null) { e.Handled = true; return; }
            // Valitud detailide pink/materjal ja kustutamine (mõlemas vaates, ka mitmes partiis korraga).
            AddSelectionMenuItems(menu, anchor);
            if (!anchor.IsActiveBatch)
            {
                // Teise partii detail: operatsioone ja lehele lisamist saab teha pärast partii avamist.
                var open = new MenuItem { Header = Tr("Ava detaili partii", "Open the part's batch") };
                open.Click += (_, _) => OpenPartInBatch(anchor.BatchIndex, anchor.Row.Id);
                menu.Items.Add(open);
                return;
            }
            // 27.10 disain: endise detailisalve „Lisa valitud lehele” – valitud detail(id) aktiivsele lehele vabasse kohta.
            var addRows = SelectedPartNodes().Contains(anchor)
                ? SelectedPartNodes().Where(n => n.IsActiveBatch).Select(n => n.Row).ToList() : new List<CalcRowItem> { anchor.Row };
            var addToSheet = new MenuItem
            {
                Header = addRows.Count > 1 ? Tr($"Lisa aktiivsele lehele – {addRows.Count} detaili", $"Add to active sheet – {addRows.Count} parts") : Tr("Lisa aktiivsele lehele", "Add to active sheet"),
                IsEnabled = !_nestPage.IsBusy && addRows.Any(r => !(_nestPage.PlacedCountFor(r) is int placed && placed >= Math.Max(1, r.Quantity)))
            };
            addToSheet.Click += (_, _) => { foreach (var row in addRows) _nestPage.AddRowToActiveSheet(row); };
            menu.Items.Add(addToSheet);
            menu.Items.Add(new Separator());
            _operationCatalog ??= OperationCatalog.Load();
            string machine = CurrentMachineCode();
            var route = WorkPlans.Route(machine, ExtraCodes(anchor.Row, machine));
            string where = anchor.SelectedStep >= 0 && anchor.SelectedStep < route.Count
                ? Tr($"Lisa operatsioon „{route[anchor.SelectedStep].Label.Replace("_", "__")}” ette", $"Insert operation before “{route[anchor.SelectedStep].Label.Replace("_", "__")}”")
                : Tr("Lisa operatsioon (KOMPL-i ette)", "Insert operation (before KOMPL)");
            int selected = SelectedPartNodes().Count(n => n.IsActiveBatch);
            menu.Items.Add(new MenuItem { Header = selected > 1 ? where + Tr($" – {selected} detaili", $" – {selected} parts") : where, IsEnabled = false, FontWeight = FontWeights.SemiBold });
            foreach (var entry in _operationCatalog)
            {
                var item = new MenuItem { Header = entry.Display.Replace("_", "__"), Tag = entry.Code };
                item.Click += (_, _) => AddOperationToSelection((string)item.Tag, anchor);
                menu.Items.Add(item);
            }
            menu.Items.Add(new Separator());
            var dialog = new MenuItem { Header = Tr("Lisa operatsioon valikuga…", "Insert operation with picker…"), InputGestureText = "Alt+G" };
            dialog.Click += (_, _) => AddOperationToSelection(null, anchor);
            menu.Items.Add(dialog);
            bool canRemove = anchor.SelectedStep >= 0 && anchor.SelectedStep < route.Count && !route[anchor.SelectedStep].Fixed;
            int extrasCount = route.Count(r => !r.Fixed);
            var up = new MenuItem { Header = Tr("Liiguta üles", "Move up"), InputGestureText = "Alt+↑", IsEnabled = canRemove && route[anchor.SelectedStep].ExtraIndex > 0 };
            up.Click += (_, _) => MoveSelectedOperation(anchor, -1);
            var down = new MenuItem { Header = Tr("Liiguta alla", "Move down"), InputGestureText = "Alt+↓", IsEnabled = canRemove && route[anchor.SelectedStep].ExtraIndex < extrasCount - 1 };
            down.Click += (_, _) => MoveSelectedOperation(anchor, 1);
            menu.Items.Add(up);
            menu.Items.Add(down);
            var remove = new MenuItem { Header = Tr("Eemalda valitud operatsioon", "Remove selected operation"), InputGestureText = "Delete", IsEnabled = canRemove };
            remove.Click += (_, _) => RemoveSelectedOperation(anchor);
            menu.Items.Add(remove);
        }

        /// <summary>Detailil on valitud lisaoperatsioon, mida saab eemaldada (mitte JOONEST, pink ega KOMPL).</summary>
        private bool HasRemovableStep(PartNode node)
        {
            if (node.SelectedStep < 0) return false;
            string machine = CurrentMachineCode();
            var route = WorkPlans.Route(machine, ExtraCodes(node.Row, machine));
            return node.SelectedStep < route.Count && !route[node.SelectedStep].Fixed;
        }

        private bool RemoveSelectedOperation(PartNode node)
        {
            if (!node.IsActiveBatch) return InactiveBatchOperationHint();
            string machine = CurrentMachineCode();
            var route = WorkPlans.Route(machine, ExtraCodes(node.Row, machine));
            if (node.SelectedStep < 0 || node.SelectedStep >= route.Count) return false;
            var step = route[node.SelectedStep];
            if (step.Fixed)
            {
                TxtStatus.Text = Tr("JOONEST, pink ja KOMPL on igal detailil – neid ei eemaldata.", "JOONEST, the machine and KOMPL belong to every part – they are not removed.");
                return true;
            }
            var extras = ExtraCodes(node.Row, machine);
            extras.RemoveAt(step.ExtraIndex);
            SetExtras(node.Row, extras, machine);
            _calcPage.AfterOperationsChanged(new[] { node.Row });
            _nodeState[node.Row.Id] = (true, Math.Min(node.SelectedStep, route.Count - 2));
            _stateOverrides.Add(node.Row.Id);
            RefreshPartsTree();
            TxtStatus.Text = Tr($"Eemaldatud {step.Code} – {node.Row.Name}.", $"Removed {step.Code} – {node.Row.Name}.");
            return true;
        }

        /// <summary>Topeltklõps lisatud operatsioonil (Jüri 27.10): väike menüü „Liiguta üles / alla / Eemalda” hiire juures. JOONEST, pingil ja
        /// KOMPL-il topeltklõps ei tee midagi (neid ei liigutata).</summary>
        private void StepList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (sender is not ListBox list || list.Tag is not PartNode node || node.SelectedStep < 0 || !node.IsActiveBatch) return;
            string machine = CurrentMachineCode();
            var route = WorkPlans.Route(machine, ExtraCodes(node.Row, machine));
            if (node.SelectedStep >= route.Count || route[node.SelectedStep].Fixed) return;
            e.Handled = true;
            if (!LstParts.SelectedItems.Contains(node)) { LstParts.SelectedItems.Clear(); LstParts.SelectedItem = node; }
            var step = route[node.SelectedStep];
            int extrasCount = route.Count(r => !r.Fixed);
            var menu = new ContextMenu { PlacementTarget = list, Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint };
            menu.Items.Add(new MenuItem { Header = step.Label.Replace("_", "__"), IsEnabled = false, FontWeight = FontWeights.SemiBold });
            var up = new MenuItem { Header = Tr("Liiguta üles", "Move up"), InputGestureText = "Alt+↑", IsEnabled = step.ExtraIndex > 0 };
            up.Click += (_, _) => MoveSelectedOperation(node, -1);
            var down = new MenuItem { Header = Tr("Liiguta alla", "Move down"), InputGestureText = "Alt+↓", IsEnabled = step.ExtraIndex < extrasCount - 1 };
            down.Click += (_, _) => MoveSelectedOperation(node, 1);
            var remove = new MenuItem { Header = Tr("Eemalda", "Remove"), InputGestureText = "Delete" };
            remove.Click += (_, _) => RemoveSelectedOperation(node);
            menu.Items.Add(up); menu.Items.Add(down); menu.Items.Add(new Separator()); menu.Items.Add(remove);
            menu.IsOpen = true;
        }

        /// <summary>Liigutab valitud lisatöö üles (-1) või alla (+1) teiste lisatööde seas (Jüri 27.10); JOONEST, pink ja KOMPL jäävad paika.
        /// Kehtib kõigile valitud detailidele, millel on sama kood samas kohas; numbrid nummerdatakse ümber.</summary>
        private bool MoveSelectedOperation(PartNode node, int delta)
        {
            if (!node.IsActiveBatch) return InactiveBatchOperationHint();
            string machine = CurrentMachineCode();
            var route = WorkPlans.Route(machine, ExtraCodes(node.Row, machine));
            if (node.SelectedStep < 0 || node.SelectedStep >= route.Count) return false;
            var step = route[node.SelectedStep];
            if (step.Fixed)
            {
                TxtStatus.Text = Tr("Liigutada saab ainult lisatöid (JOONEST, pink ja KOMPL jäävad paika).", "Only extra operations can be moved (JOONEST, the machine and KOMPL stay).");
                return true;
            }
            var extras = ExtraCodes(node.Row, machine);
            int target = step.ExtraIndex + delta;
            if (target < 0 || target >= extras.Count) return true;   // juba esimene/viimane lisatöö
            var targets = SelectedPartNodes().Where(n => n.IsActiveBatch).ToList();
            if (!targets.Contains(node)) targets = new List<PartNode> { node };
            int moved = 0;
            foreach (var n in targets)
            {
                var codes = ExtraCodes(n.Row, machine);
                int from = n == node ? step.ExtraIndex : codes.FindIndex(c => string.Equals(c, step.Code, StringComparison.OrdinalIgnoreCase));
                int to = from + delta;
                if (from < 0 || to < 0 || to >= codes.Count) continue;
                (codes[from], codes[to]) = (codes[to], codes[from]);
                SetExtras(n.Row, codes, machine);
                _nodeState[n.Row.Id] = (true, n == node ? node.SelectedStep + delta : 2 + to);   // kiri v2: liigutatud operatsioon jääb igas detailis valituks
                _stateOverrides.Add(n.Row.Id);
                moved++;
            }
            if (moved == 0) return true;
            _calcPage.AfterOperationsChanged(targets.Select(n => n.Row));
            RefreshPartsTree();
            TxtStatus.Text = Tr($"{step.Code} liigutatud {(delta < 0 ? "üles" : "alla")} – {moved} detaili.", $"{step.Code} moved {(delta < 0 ? "up" : "down")} – {moved} parts.");
            return true;
        }

        private static List<string> ExtraCodes(CalcRowItem row, string machineCode)
            => WorkPlans.CleanExtras(row.Operations.Select(o => o.Code), machineCode);

        /// <summary>Uued lisaoperatsioonid järjekorras: olemasolevad lisatöö kirjed (kogus, hind) jäävad, uued tulevad kataloogist;
        /// muud kirjed (KOMPL, JOONEST hinnana) jäävad loendi lõppu muutmata.</summary>
        private void SetExtras(CalcRowItem row, IReadOnlyList<string> extras, string machineCode)
        {
            var pool = row.Operations.ToList();
            var others = pool.Where(o => !WorkPlans.CleanExtras(new[] { o.Code }, machineCode).Any()).ToList();
            var result = new List<PartOperation>();
            foreach (var code in extras)
            {
                var existing = pool.FirstOrDefault(o => string.Equals(o.Code?.Trim(), code, StringComparison.OrdinalIgnoreCase) && !result.Contains(o));
                result.Add(existing ?? OperationCatalog.NewOperation(code, _operationCatalog ??= OperationCatalog.Load()));
            }
            result.AddRange(others);
            row.Operations = result;
        }

        /// <summary>Töökava lisaoperatsioonid ridadele: puuduvad lisatakse lõppu (olemasolevad jäävad).</summary>
        private void ApplyPlanOperations(IEnumerable<CalcRowItem> rows, WorkPlan plan, WorkPlan? previousPlan = null)
        {
            string machine = SharedState.Machines.FirstOrDefault(m => m.Id == plan.MachineId)?.MonitorCodeOrDefault ?? CurrentMachineCode();
            foreach (var row in rows)
            {
                var extras = ExtraCodes(row, machine);
                if (previousPlan != null)
                    foreach (var old in previousPlan.Operations) extras.Remove(old.ToUpperInvariant());   // vana töökava omad ära
                foreach (var code in WorkPlans.CleanExtras(plan.Operations, machine))
                    if (!extras.Contains(code, StringComparer.OrdinalIgnoreCase)) extras.Add(code);
                SetExtras(row, extras, machine);
            }
        }

        // ─── Lohistamise ala ja impordiaken ──────────────────────────────────

        private static readonly string[] ImportExtensions = { ".dxf", ".dwg", ".box", ".step", ".stp" };

        private void DropZone_DragOver(object sender, DragEventArgs e)
        {
            bool files = e.Data.GetDataPresent(DataFormats.FileDrop);
            e.Effects = files ? DragDropEffects.Copy : DragDropEffects.None;
            if (files) DropZone.SetResourceReference(Border.BorderBrushProperty, "Theme.Named.AccentBrush");
            e.Handled = true;
        }

        private void DropZone_DragLeave(object sender, DragEventArgs e)
            => DropZone.SetResourceReference(Border.BorderBrushProperty, "Theme.BorderBrush.88B8E8");

        private async void DropZone_Drop(object sender, DragEventArgs e)
        {
            DropZone_DragLeave(sender, e);
            if (e.Data.GetData(DataFormats.FileDrop) is not string[] dropped) return;
            string[] files;
            try
            {
                // Korrastaja väljundkaust või oma paksuse kaustad („3mm”, „S355 5mm” …; ka mitu korraga): iga paksus ja materjal oma partiisse,
                // lehe mõõdud ühes aknas, kõik nestitakse (Jüri 27.10).
                var folders = dropped.Where(Directory.Exists).ToList();
                if (folders.Count > 0 && folders.Count == dropped.Length && folders.All(SorterOutputFolder.LooksLikeOutput))
                {
                    if (folders.Count == 1) await ImportSorterFolderByThicknessAsync(folders[0]);
                    else await ImportSorterFoldersByThicknessAsync(folders);
                    return;
                }
                // Koguste tabel (Excel/CSV) lohistatud: kogused nimede järgi juba laaditud detailidele (Jüri 27.10).
                var tables = dropped.Where(p => File.Exists(p) && QuantityTable.IsTableFile(p)).ToList();
                if (tables.Count > 0)
                {
                    foreach (var table in tables) ApplyQuantityTableToJob(table);   // kiri v2: koguste tabel on kogu töö kohta (kõik partiid)
                    if (dropped.Length == tables.Count) return;
                }
                files = dropped.SelectMany(p => Directory.Exists(p) ? Directory.EnumerateFiles(p) : new[] { p })
                    .Where(f => ImportExtensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase)).ToArray();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                TxtStatus.Text = Tr("Lohistatud kausta ei saa lugeda: ", "The dropped folder cannot be read: ") + ex.Message;
                return;
            }
            if (files.Length == 0)
            {
                TxtStatus.Text = Tr("Lohistatud failide hulgas pole DXF/DWG/STEP/BOX faile.", "No DXF/DWG/STEP/BOX files among the dropped files.");
                return;
            }
            await ImportFilesAsync(files);
        }

        private async void DropZone_Click(object sender, MouseButtonEventArgs e)
        {
            if (e.OriginalSource is DependencyObject d && FindAncestorButton(d) != null) return;   // nuppude klõps käib nende käitlejast
            await ImportFilesAsync(null);
        }

        private static Button? FindAncestorButton(DependencyObject d)
        {
            for (var cur = d; cur != null; cur = cur is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(cur) : LogicalTreeHelper.GetParent(cur))
                if (cur is Button b) return b;
            return null;
        }

        private async void BtnPickFiles_Click(object sender, RoutedEventArgs e) => await ImportFilesAsync(null);

        /// <summary>Kausta import (Jüri 27.10): paksuse kaustad või korrastaja väljund → partiid paksuste/materjalide kaupa; tavaline kaust → kõik
        /// selle (ja alamkaustade) CAD-failid tavalise impordina.</summary>
        private async void BtnPickFolder_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFolderDialog { Title = Tr("Vali detailide kaust", "Select the parts folder"), Multiselect = true };
            if (dlg.ShowDialog(this) != true) return;
            var folders = dlg.FolderNames.Where(Directory.Exists).ToList();
            if (folders.Count == 0) return;
            try
            {
                if (folders.All(SorterOutputFolder.LooksLikeOutput))
                {
                    if (folders.Count == 1) await ImportSorterFolderByThicknessAsync(folders[0]);
                    else await ImportSorterFoldersByThicknessAsync(folders);
                    return;
                }
                var files = folders.SelectMany(f => Directory.EnumerateFiles(f, "*", SearchOption.AllDirectories))
                    .Where(f => ImportExtensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase)).ToArray();
                if (files.Length == 0) { TxtStatus.Text = Tr("Kaustas pole DXF/DWG/STEP/BOX faile.", "The folder has no DXF/DWG/STEP/BOX files."); return; }
                await ImportFilesAsync(files);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                TxtStatus.Text = Tr("Kausta ei saa lugeda: ", "The folder cannot be read: ") + ex.Message;
            }
        }

        /// <summary>Lehe mõõdud aktiivsele partiile: esimene = peamine leht, ülejäänud lisalehed (nimekirjas näha); vanad väljad 2/3 tühjaks.</summary>
        internal void ApplySheetSizesToActiveBatch(IReadOnlyList<(double Length, double Width)> sheets)
        {
            if (sheets.Count == 0) return;
            SharedState.PrimarySheetSizeText = SharedState.FormatSheetSize(sheets[0].Length, sheets[0].Width);
            SharedState.SecondarySheetSizeText = string.Empty;
            SharedState.TertiarySheetSizeText = string.Empty;
            SharedState.UseSecondarySheet = false;
            SharedState.UseTertiarySheet = false;
            SharedState.AdditionalSheetSizes = sheets.Skip(1).Select(s => SharedState.FormatSheetSize(s.Length, s.Width)).ToList();
            _nestPage.ReloadSheetSettings();
            _nestPage.MarkInputChanged();
        }

        // ─── Kogused tabelist (Jüri 27.10) ─────────────────────────────────────

        /// <summary>„Kogused tabelist…” (detailide nimekirja nupp ja Fail → Impordi): kiri v2 (Jüri 08.11) – impordiaknas enam tabelit ei ole,
        /// tabel kehtib kogu töö kohta (kõigi partiide detailid).</summary>
        private void BtnQuantityTable_Click(object sender, RoutedEventArgs e)
        {
            if (AllBatchRowCount() == 0) { TxtStatus.Text = Tr("Lae enne joonised, siis koguste tabel.", "Load the drawings first, then the quantity table."); return; }
            var dlg = new OpenFileDialog { Title = Tr("Vali koguste tabel (nimi, kogus)", "Select the quantity table (name, quantity)"), Filter = QuantityTable.FileFilter };
            if (dlg.ShowDialog(this) != true) return;
            ApplyQuantityTableToJob(dlg.FileName);
        }

        /// <summary>Kiri v2 (Jüri 08.11): koguste tabel kogu tööle. Ühe partiiga töö nagu varem (<see cref="ApplyQuantityTable"/>). Mitme partii korral
        /// avatakse iga partii korra (nagu koondekspordil), tabel sobitatakse kõigi partiide detailidega ühe eelvaatega ja kogused kirjutatakse
        /// partii kaupa; lõpuks naaseb aktiivne partii. Nesting ei tohi arvutada.</summary>
        internal void ApplyQuantityTableToJob(string file)
        {
            if (!SharedState.HasMultipleBatches) { ApplyQuantityTable(file, SharedState.CalcRows.ToList()); return; }
            if (_nestPage.IsBusy || _nestAllRunning || _switchingBatch)
            {
                TxtStatus.Text = Tr("Koguste tabel: oota, kuni nesting lõpetab arvutamise.", "Quantity table: wait until nesting has finished.");
                return;
            }
            List<QuantityTable.Row> rows;
            try { rows = QuantityTable.Read(file); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException)
            {
                TxtStatus.Text = Tr("Koguste tabelit ei saanud lugeda: ", "The quantity table could not be read: ") + ex.Message;
                AppLogger.LogException("Import", ex, "Koguste tabel");
                return;
            }
            // Iga partii elavad read (avamata partii avatakse korra, et read oleksid arvutatud praeguste seadetega).
            int original = SharedState.ActiveBatchIndex;
            for (int i = 0; i < SharedState.Batches.Count; i++)
                if (i != original && SharedState.Batches[i].LiveRows == null && !ActivateBatch(i)) { ActivateBatch(original); return; }
            if (SharedState.ActiveBatchIndex != original && !ActivateBatch(original)) return;
            _switchingBatch = true;
            try { CaptureActiveBatch(); }
            finally { _switchingBatch = false; }
            var batchOf = new Dictionary<CalcRowItem, int>(ReferenceEqualityComparer.Instance);
            for (int i = 0; i < SharedState.Batches.Count; i++)
                foreach (var row in (i == original ? SharedState.CalcRows.ToList() : SharedState.Batches[i].LiveRows ?? new List<CalcRowItem>()))
                    batchOf.TryAdd(row, i);
            var targets = batchOf.Keys.ToList();
            var result = QuantityTable.Match(targets, r => r.Name, rows, Path.GetFileName(file));
            // Kiri v2 (ülevaatus): eelvaates partii veerg; sama nimi mitmes partiis saab igas sama tabelikoguse – hoiatus enne rakendamist.
            var duplicates = QuantityTable.NamesInSeveralGroups(result, r => batchOf[r]);
            string? warning = duplicates.Count == 0 ? null
                : Tr($"⚠ {duplicates.Count} detailinimi on mitmes partiis – tabeli kogus läheb IGASSE (kokku rohkem kui tabelis): ",
                     $"⚠ {duplicates.Count} part names are in several batches – the table quantity goes to EACH of them (more than in the table in total): ")
                  + string.Join(", ", duplicates.Take(12).Select(d => $"{d.Name} ({d.Batches})")) + (duplicates.Count > 12 ? " …" : "")
                  + Tr(". Kontrolli või sisesta kogus käsitsi.", ". Check, or enter the quantity by hand.");
            if (!QuantityTableDialog.Show(this, result, r => r.Quantity, r => r.Name, r => BatchLabel(batchOf[r], shortLabel: true), warning))
            {
                TxtStatus.Text = Tr($"Koguste tabel {Path.GetFileName(file)}: sobitus {result.Matches.Count}/{targets.Count}, kogused jäid samaks.",
                    $"Quantity table {Path.GetFileName(file)}: matched {result.Matches.Count}/{targets.Count}, quantities unchanged.");
                return;
            }
            int filled = 0, conflicts = 0, batches = 0;
            var touched = new HashSet<ProductionBatch>(ReferenceEqualityComparer.Instance);
            // Partiide vahetamise ajal nesting ei arvuta (nagu detailide liigutamisel); lõpus arvutatakse aktiivne partii, teiste nesting vananeb.
            _nestPage.AutoNestEnabled = false;
            try
            {
                using (_nestPage.SuppressAutoNest())
                {
                    foreach (var group in result.Matches.GroupBy(m => batchOf[m.Target]).OrderBy(g => g.Key == original ? 1 : 0).ThenBy(g => g.Key))
                    {
                        if (SharedState.ActiveBatchIndex != group.Key && !ActivateBatch(group.Key)) continue;
                        // Partii avamine võib read uuesti luua (failist avatud partii): sobitatud rida leitakse siis Id järgi.
                        var current = SharedState.CalcRows.ToHashSet(ReferenceEqualityComparer.Instance);
                        var byId = SharedState.CalcRows.GroupBy(r => r.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
                        int sets = Math.Max(1, _calcPage.KitCount);
                        foreach (var m in group)
                        {
                            var row = current.Contains(m.Target) ? m.Target : byId.TryGetValue(m.Target.Id, out var same) ? same : null;
                            if (row == null) continue;
                            _calcPage.SetQuantity(new[] { row }, m.Row.Quantity * sets);
                            filled++;
                            if (m.Row.ThicknessMm is double t && _calcPage.SetOwnThicknessFromTable(row, t) == CalcPage.TableThicknessResult.Conflict) conflicts++;
                        }
                        touched.Add(SharedState.Batches[SharedState.ActiveBatchIndex]);
                        batches++;
                    }
                    if (SharedState.ActiveBatchIndex != original) ActivateBatch(original);
                }
            }
            finally
            {
                var active = SharedState.Batches[SharedState.ActiveBatchIndex];
                foreach (var b in touched.Where(b => !ReferenceEquals(b, active)))
                    if (b.Snapshot.Nesting != null) b.Snapshot.Nesting.NestStale = true;   // kogused muutusid: avamisel arvutatakse uuesti
                _nestPage.AutoNestEnabled = true;
                _nestPage.MarkInputChanged();
            }
            RefreshPartsTree();
            TxtStatus.Text = Tr($"Kogused tabelist {Path.GetFileName(file)}: {filled} detaili täidetud {batches} partiis", $"Quantities from {Path.GetFileName(file)}: {filled} parts filled in {batches} batches")
                + (conflicts > 0 ? Tr($" · ⚠ {conflicts} detailil ei klapi tabeli paksus kausta/sildi omaga (punased read – kontrolli)", $" · ⚠ {conflicts} parts: table thickness differs from the folder/label (red rows – check)") : "")
                + (result.UnmatchedRows.Count > 0 ? Tr($" · tabelis {result.UnmatchedRows.Count} rida ilma detailita", $" · {result.UnmatchedRows.Count} table rows without a part") : "")
                + (result.UnmatchedTargets.Count > 0 ? Tr($" · {result.UnmatchedTargets.Count} detaili tabelis puudub", $" · {result.UnmatchedTargets.Count} parts not in the table") : "")
                + (duplicates.Count > 0 ? Tr($" · ⚠ {duplicates.Count} nimi mitmes partiis (kogus igas)", $" · ⚠ {duplicates.Count} names in several batches (quantity in each)") : "");
            AppLogger.Log("Import", TxtStatus.Text);
        }

        /// <summary>Loeb Exceli/CSV tabeli (nimi, kogus), sobitab nimed <paramref name="targets"/> detailidega, näitab eelvaate ja täidab kogused.
        /// Komplektide korrutis arvutatakse tabeli kogusest (tabel = ühe komplekti kogus).</summary>
        internal void ApplyQuantityTable(string file, IReadOnlyList<CalcRowItem> targets)
        {
            List<QuantityTable.Row> rows;
            try { rows = QuantityTable.Read(file); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException)
            {
                TxtStatus.Text = Tr("Koguste tabelit ei saanud lugeda: ", "The quantity table could not be read: ") + ex.Message;
                AppLogger.LogException("Import", ex, "Koguste tabel");
                return;
            }
            var result = QuantityTable.Match(targets, r => r.Name, rows, Path.GetFileName(file));
            if (!QuantityTableDialog.Show(this, result, r => r.Quantity, r => r.Name))
            {
                TxtStatus.Text = Tr($"Koguste tabel {Path.GetFileName(file)}: sobitus {result.Matches.Count}/{targets.Count}, kogused jäid samaks.",
                    $"Quantity table {Path.GetFileName(file)}: matched {result.Matches.Count}/{targets.Count}, quantities unchanged.");
                return;
            }
            int sets = Math.Max(1, _calcPage.KitCount);
            int thicknessesSet = 0, conflicts = 0;
            foreach (var m in result.Matches)
            {
                _calcPage.SetQuantity(new[] { m.Target }, m.Row.Quantity * sets);
                if (m.Row.ThicknessMm is double t)
                {
                    switch (_calcPage.SetOwnThicknessFromTable(m.Target, t))
                    {
                        case CalcPage.TableThicknessResult.Applied: thicknessesSet++; break;
                        case CalcPage.TableThicknessResult.Conflict: conflicts++; break;
                    }
                }
            }
            RefreshPartsTree();
            TxtStatus.Text = Tr($"Kogused tabelist {Path.GetFileName(file)}: {result.Matches.Count} detaili täidetud", $"Quantities from {Path.GetFileName(file)}: {result.Matches.Count} parts filled")
                + (sets > 1 ? Tr($" (× {sets} komplekti)", $" (× {sets} sets)") : "")
                + (thicknessesSet > 0 ? Tr($" · paksus tabelist {thicknessesSet} detailil", $" · thickness from the table for {thicknessesSet} parts") : "")
                + (conflicts > 0 ? Tr($" · ⚠ {conflicts} detailil ei klapi tabeli paksus kausta/sildi omaga (punased read – kontrolli)", $" · ⚠ {conflicts} parts: table thickness differs from the folder/label (red rows – check)") : "")
                + (result.UnmatchedRows.Count > 0 ? Tr($" · tabelis {result.UnmatchedRows.Count} rida ilma detailita", $" · {result.UnmatchedRows.Count} table rows without a part") : "")
                + (result.UnmatchedTargets.Count > 0 ? Tr($" · {result.UnmatchedTargets.Count} detaili tabelis puudub", $" · {result.UnmatchedTargets.Count} parts not in the table") : "");
            AppLogger.Log("Import", TxtStatus.Text);
            // Tabel tõi mitu paksust: iga paksus oma partiisse (lehe mõõdud ühes aknas, kõik nestitakse) – küsitakse enne.
            if (thicknessesSet > 0 && SharedState.CalcRows.Select(r => Math.Round(r.Thickness, 3)).Distinct().Count() > 1)
                Dispatcher.BeginInvoke(new Action(() => SplitBatchByThickness(ask: true)), System.Windows.Threading.DispatcherPriority.Background);
        }

        /// <summary>Import: failid (null = failivalik) → impordiaken (töökava, materjal, gaas) → sobiv partii (sama pink ja materjal → aktiivne,
        /// muidu uus partii) → read tabelisse, töökava lisaoperatsioonid ridadele → tööala. Nesting arvutatakse ise.</summary>
        internal async Task ImportFilesAsync(string[]? files)
        {
            if (_nestPage.IsBusy || _nestAllRunning || _switchingBatch)
            {
                TxtStatus.Text = Tr("Oota, kuni nesting lõpetab arvutamise, siis impordi.", "Wait until nesting has finished, then import.");
                return;
            }
            if (files == null)
            {
                var dlg = new OpenFileDialog { Title = Tr("Vali detailide failid", "Select part files"), Filter = CalcPage.ImportFileFilter, Multiselect = true };
                if (dlg.ShowDialog(this) != true) return;
                files = dlg.FileNames;
            }
            var currentMaterial = CurrentBatchMaterial();
            var choice = ImportPartsDialog.Ask(this, files.Length, SharedState.WorkPlans, SharedState.Materials, SharedState.Machines,
                SharedState.SelectedWorkPlanName, SharedState.SelectedMachineId, currentMaterial?.Key, SharedState.SelectedCutGas);
            if (choice == null) return;

            // Sama pink ja materjal → aktiivne partii; muidu (ja kui partiis on juba detaile) uus partii, et paksused ei seguneks.
            bool newBatch = SharedState.CalcRows.Count > 0
                && (!string.Equals(choice.Plan.MachineId, SharedState.SelectedMachineId, StringComparison.OrdinalIgnoreCase)
                    || !string.Equals(choice.Material.Key, currentMaterial?.Key, StringComparison.Ordinal));
            if (newBatch && !CreateBatch()) return;
            ApplyBatchSelection(choice);
            if (choice.Sheets != null) ApplySheetSizesToActiveBatch(choice.Sheets);   // lehe mõõdud impordiaknast (Jüri 27.10)

            var before = SharedState.CalcRows.ToHashSet();
            bool ok = await _calcPage.ImportCadFilesAsync(files);
            var added = SharedState.CalcRows.Where(r => !before.Contains(r)).ToList();
            if (added.Count > 0)
            {
                ApplyPlanOperations(added, choice.Plan);
                _calcPage.AfterOperationsChanged(added);
            }
            SetActivePage(BtnNesting, "Calculaator", _nestPage);
            RefreshPartsTree();
            var wrongMaterial = added.Where(r => !string.Equals(r.MaterialKey, choice.Material.Key, StringComparison.Ordinal) && r.SourceType != "BOX").ToList();
            TxtStatus.Text = (ok ? Tr($"Imporditud {added.Count} detaili", $"Imported {added.Count} parts") : Tr("Import katkestati", "Import cancelled"))
                + $" · {choice.Plan.Name} · {MonitorSheetWriter.MaterialSpec(choice.Material, choice.Material.ThicknessMm)}"
                + (newBatch ? Tr($" · uus partii {SharedState.ActiveBatchIndex + 1}", $" · new batch {SharedState.ActiveBatchIndex + 1}") : "")
                + (choice.QuantityFromFileName ? Tr(" · kogus failinimest", " · quantity from the file name") : "")
                + (wrongMaterial.Count > 0 ? Tr($" · {wrongMaterial.Count} detailil on teine materjal (kontrolli partii materjali / detaili infot)", $" · {wrongMaterial.Count} parts have another material (check the batch material / part info)") : "");
            AppLogger.Log("Import", TxtStatus.Text);
        }

        private void BtnBatchEdit_Click(object sender, RoutedEventArgs e)
        {
            if (!CanSwitchBatch()) return;
            var currentMaterial = CurrentBatchMaterial();
            var previousPlan = SharedState.WorkPlans.FirstOrDefault(p => p.Name == SharedState.SelectedWorkPlanName);
            var choice = ImportPartsDialog.Ask(this, 0, SharedState.WorkPlans, SharedState.Materials, SharedState.Machines,
                SharedState.SelectedWorkPlanName, SharedState.SelectedMachineId, currentMaterial?.Key, SharedState.SelectedCutGas);
            if (choice == null) return;
            ApplyBatchSelection(choice);
            if (choice.Sheets != null) ApplySheetSizesToActiveBatch(choice.Sheets);
            if (!ReferenceEquals(previousPlan, choice.Plan))
            {
                ApplyPlanOperations(SharedState.CalcRows, choice.Plan, previousPlan);
                _calcPage.AfterOperationsChanged(SharedState.CalcRows);
            }
            RefreshPartsTree();
            _batchListSignature = string.Empty;
            RefreshBatchList();
            TxtStatus.Text = Tr($"Partii {SharedState.ActiveBatchIndex + 1}: {choice.Plan.Name} · {MonitorSheetWriter.MaterialSpec(choice.Material, choice.Material.ThicknessMm)}",
                $"Batch {SharedState.ActiveBatchIndex + 1}: {choice.Plan.Name} · {MonitorSheetWriter.MaterialSpec(choice.Material, choice.Material.ThicknessMm)}");
        }

        /// <summary>Impordiakna valik aktiivsele partiile: pink, materjal (rühm, mark, seisund, kile, paksus), gaas, töökava → tabeli valikud ja read.</summary>
        /// <param name="keepThicknessUnset">Partii paksus jääb valimata (korrastaja kaust „Paksuseta” või paksus, mida materjalide tabelis pole): read hoiavad oma paksust.</param>
        private void ApplyBatchSelection(ImportPartsDialog.Choice choice, bool keepThicknessUnset = false)
        {
            var m = choice.Material;
            SharedState.SelectedMachineId = choice.Plan.MachineId;
            SharedState.SelectedCutGas = choice.Gas;
            SharedState.SelectedMaterialGroup = m.GroupLabel ?? string.Empty;
            SharedState.SelectedMaterialMark = MaterialSelection.DisplayGrade(m);
            SharedState.SelectedMaterialTemper = MaterialSelection.Temper(m.Mark);
            SharedState.SelectedMaterialFilm = MaterialSelection.HasFilm(m);
            SharedState.SelectedMaterialAnodized = MaterialSelection.IsAnodized(m);
            SharedState.SelectedThicknessMm = !keepThicknessUnset && m.ThicknessMm > 0 ? m.ThicknessMm : null;
            SharedState.SelectedWorkPlanName = choice.Plan.Name;
            _calcPage.ApplyImportSelection();
            _nestPage.ReloadSheetSettings();
            _nestPage.MarkInputChanged();
        }

        /// <summary>Aktiivse partii materjal: valikute järgi (rühm, mark, seisund, paksus), muidu esimese rea materjal.</summary>
        private static MaterialConfig? CurrentBatchMaterial()
        {
            var t = SharedState.SelectedThicknessMm;
            var byChoice = SharedState.Materials.FirstOrDefault(m => m.GroupLabel == SharedState.SelectedMaterialGroup
                && MaterialSelection.MatchesDisplay(m, SharedState.SelectedMaterialMark, SharedState.SelectedMaterialTemper)
                && t is double th && Math.Abs(m.ThicknessMm - th) < 0.001);
            if (byChoice != null) return byChoice;
            var key = SharedState.CalcRows.FirstOrDefault(r => r.MaterialKey.Length > 0)?.MaterialKey;
            return key == null ? null : SharedState.Materials.FirstOrDefault(m => m.Key == key);
        }

        // ─── Ekspordi menüü ──────────────────────────────────────────────────

        private void BtnExportMenu_Click(object sender, RoutedEventArgs e)
        {
            if (BtnExportMenu.ContextMenu is not { } menu) return;
            menu.PlacementTarget = BtnExportMenu;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            menu.IsOpen = true;
        }

        private void MenuExportXlsx_Click(object sender, RoutedEventArgs e) => _nestPage.ExportXlsx();
        private void MenuExportExcel_Click(object sender, RoutedEventArgs e) => _calcPage.ExportExcelFromWorkspace();
        private void MenuExportPdf_Click(object sender, RoutedEventArgs e) => _nestPage.ExportPdf();
        private void MenuExportDxf_Click(object sender, RoutedEventArgs e) => _nestPage.ExportDxf();
        private void MenuExportXml_Click(object sender, RoutedEventArgs e) => _nestPage.ExportXml();

        // ─── Töökavad (Seaded) ───────────────────────────────────────────────

        private void WorkPlansSettings_Click(object sender, RoutedEventArgs e)
        {
            var edited = WorkPlansWindow.Edit(this, SharedState.WorkPlans, SharedState.Machines, _operationCatalog ??= OperationCatalog.Load());
            if (edited == null) return;
            try
            {
                WorkPlans.Save(Path.Combine(App.ConfigDir, WorkPlans.FileName), edited);
                SharedState.WorkPlans = WorkPlans.Normalize(edited);
                TxtStatus.Text = Tr($"Töökavad salvestatud ({SharedState.WorkPlans.Count}).", $"Work plans saved ({SharedState.WorkPlans.Count}).");
                AppLogger.Log("Töökavad", TxtStatus.Text);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                MessageBox.Show(this, Tr($"Töökavasid ei salvestatud: {ex.Message}", $"Work plans were not saved: {ex.Message}"),
                    Tr("Töökavad", "Work plans"), MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }

    /// <summary>Detailide nimekirja rida: detail, kogus ja marsruut.</summary>
    public sealed class PartNode : INotifyPropertyChanged
    {
        private readonly Action<CalcRowItem, int> _setQuantity;
        private bool _expanded;
        private int _selectedStep = -1;
        private int? _placed;

        public PartNode(CalcRowItem row, string machineCode, Action<CalcRowItem, int> setQuantity)
        {
            Row = row;
            _setQuantity = setQuantity;
            var route = WorkPlans.Route(machineCode, WorkPlans.CleanExtras(row.Operations.Select(o => o.Code), machineCode));
            Steps = route.Select(s => new StepItem(s.Label, s)).ToList();
            Row.PropertyChanged += Row_PropertyChanged;
        }


        public CalcRowItem Row { get; }

        // ── Jüri 08.11 (kiri v2): partii, kus detail on (nimekirjas on kõigi partiide detailid) ──
        /// <summary>Partii number (0…) <see cref="SharedState.Batches"/>-is.</summary>
        public int BatchIndex { get; init; }
        /// <summary>Detail on aktiivses partiis (Kalkulatsiooni read, nesting); muul juhul avab klõps enne selle partii.</summary>
        public bool IsActiveBatch { get; init; } = true;
        /// <summary>Partii pink (masina id) ja materjali võti (<see cref="PartsListLogic.MaterialKey"/>) – Ctrl+Shift valik ja muutmine.</summary>
        public string MachineId { get; init; } = string.Empty;
        public string MaterialKey { get; init; } = string.Empty;
        /// <summary>TruTopsi vaate lahtrid: pink (nt „Star 12”) ja materjal (nt „8,0 HARDOX450”).</summary>
        public string MachineText { get; init; } = string.Empty;
        public string MaterialText { get; init; } = string.Empty;
        /// <summary>Pingi ja materjali lahtrid on real ainult TruTopsi vaates (hübriidvaates on need partii päises).</summary>
        public Visibility BatchCellsVisibility { get; init; } = Visibility.Collapsed;
        /// <summary>Hübriidvaates on detail partii päise all taandega.</summary>
        public Thickness RowMargin { get; init; }
        public PartsListLogic.Entry Entry => new(Row.Id, BatchIndex, MachineId, MaterialKey);

        public string Name => Row.Name;
        /// <summary>Detaili värv nestingus (sama toon nimekirja täpil); alati pintsel, mitte null.</summary>
        public Brush ColorBrush => NestPage.GetPartBrush(Row.Name);
        /// <summary>Koguste tabeli paksus erineb kausta/sildi omast (Jüri 27.10) – nimi punane, kuni operaator paksuse üle kontrollib.</summary>
        public bool ThicknessConflict => Row.SourceMeta.ContainsKey(CalcPage.ThicknessConflictKey);
        public bool NameWarning => Row.ThicknessMissing || ThicknessConflict;
        public string ToolTip => $"{Row.Name}\n{Row.Width:0.#} × {Row.Height:0.#} mm" + (Row.Thickness > 0 ? $" · {Row.Thickness:0.##} mm" : " · paksus puudub")
            + (Row.SourceMeta.TryGetValue(CalcPage.ThicknessConflictKey, out var conflict) ? $"\n⚠ Paksus ei klapi: {conflict}. Kontrolli ja paranda paksus (Tabel või Detaili info)." : "");

        /// <summary>Kogus tekstina (kahepoolne seos): kehtiv positiivne täisarv rakendub reale (hind arvutatakse ümber).</summary>
        public string Quantity
        {
            get => Row.Quantity.ToString();
            set
            {
                if (int.TryParse((value ?? "").Trim(), out int q) && q >= 1 && q != Row.Quantity) _setQuantity(Row, q);
                OnChanged(nameof(Quantity));
            }
        }

        public List<StepItem> Steps { get; }

        /// <summary>27.10 disain: paigutatud kogus nestingus (NestPage.PlacedCountFor); null = paigutust pole, loendurit ei näidata.</summary>
        public int? Placed
        {
            get => _placed;
            set { if (_placed == value) return; _placed = value; OnPlacedChanged(); }
        }

        /// <summary>„8/8” rea koguse kõrval; punane (<see cref="PlacedShort"/>), kui kõiki pole paigutatud.</summary>
        public string PlacedText => _placed is int p ? $"{p}/{Math.Max(1, Row.Quantity)}" : string.Empty;
        public bool PlacedShort => _placed is int p && p < Math.Max(1, Row.Quantity);
        public Visibility PlacedVisibility => _placed.HasValue ? Visibility.Visible : Visibility.Collapsed;

        private void OnPlacedChanged()
        {
            OnChanged(nameof(Placed)); OnChanged(nameof(PlacedText)); OnChanged(nameof(PlacedShort)); OnChanged(nameof(PlacedVisibility));
        }

        public bool IsExpanded
        {
            get => _expanded;
            set { if (_expanded == value) return; _expanded = value; OnChanged(nameof(IsExpanded)); OnChanged(nameof(StepsVisibility)); OnChanged(nameof(ExpandGlyph)); }
        }

        public string ExpandGlyph => _expanded ? "▾" : "▸";
        public Visibility StepsVisibility => _expanded ? Visibility.Visible : Visibility.Collapsed;

        public int SelectedStep
        {
            get => _selectedStep;
            set { if (_selectedStep == value) return; _selectedStep = value; OnChanged(nameof(SelectedStep)); }
        }

        public void Detach() => Row.PropertyChanged -= Row_PropertyChanged;

        private void Row_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            switch (e.PropertyName)
            {
                case nameof(CalcRowItem.Quantity): OnChanged(nameof(Quantity)); OnPlacedChanged(); break;
                case nameof(CalcRowItem.Name): OnChanged(nameof(Name)); OnChanged(nameof(ToolTip)); OnChanged(nameof(ColorBrush)); break;
                case nameof(CalcRowItem.Thickness): OnChanged(nameof(ToolTip)); OnChanged(nameof(NameWarning)); OnChanged(nameof(ThicknessConflict)); break;
                case nameof(CalcRowItem.SourceMeta): OnChanged(nameof(ToolTip)); OnChanged(nameof(NameWarning)); OnChanged(nameof(ThicknessConflict)); break;
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        private void OnChanged(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    /// <summary>Operatsiooni rida detailipuus. Värv tuleb MainWindow.xaml stiilist teema võtmetest (Step.Fixed); Jüri 03.11 eemaldati
    /// kasutamata koodis loodud pintsel (heledad toonid, mis heledas teemas olnuks valgel loetamatud).</summary>
    public sealed record StepItem(string Text, RouteStep Step);
}
