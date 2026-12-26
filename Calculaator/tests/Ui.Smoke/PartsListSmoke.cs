using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using FinestSteelCalculator.App.Wpf;
using FinestSteelCalculator.App.Wpf.Models;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.App.Wpf.Views;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Persistence;

/// <summary>
/// Jüri 08.11 (kiri v2): partiid vasakus detailide nimekirjas (päise vahekaartide asemel), kaks vaadet seadetes (hübriid – vaikimisi – ja
/// nagu TruTops), detaili valik avab tema partii, Ctrl+Shift valik (materjal / pink + materjal), valitud detailide pingi muutmine, detaili
/// kustutamine (Delete, menüü) ja nestingu suum kursori kohale. Valiku ja liigutuste puhas loogika on testitud ka tests/Workspace-is.
/// Sünteetilised partiid; SharedState taastatakse; faile ei kirjutata peale ajutise kausta.
/// </summary>
sealed class PartsListSmoke : ISmokeSection
{
    public string Title => "parts list: hybrid / TruTops views, batch navigation, Ctrl+Shift select, move, delete, zoom to cursor (kiri v2)";

    public void Run(SmokeContext ctx)
    {
        var check = ctx.Check;
        string savedView = SharedState.Settings.PartsListView;

        // ── Seade: vaikimisi hübriid, salvestub settings.json-isse ──
        string dir = Path.Combine(Path.GetTempPath(), "calc-partslist-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var loaded = Wait(new SettingsRepository(dir, useSharedServer: false).LoadSettingsAsync());
            check(loaded.PartsListView == PartsListViews.Hybrid, "parts list view: the default is the hybrid view");
            loaded.PartsListView = PartsListViews.TruTops;
            Wait(new SettingsRepository(dir, useSharedServer: false).SaveSettingsAsync(loaded));
            check(Wait(new SettingsRepository(dir, useSharedServer: false).LoadSettingsAsync()).PartsListView == PartsListViews.TruTops
                  && File.ReadAllText(Path.Combine(dir, "settings.json")).Contains("\"parts_list_view\""),
                "parts list view: the choice is saved in settings.json (parts_list_view) and read back");
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }

        var page = new SettingsPage((ISettingsRepository)ctx.Services[typeof(ISettingsRepository)]);
        ctx.Exercise(page);
        // Jüri 18.11: valik on vahekaardil „Paigutused” (indeks 6, navigatsiooninupp Tag="6") kahe kaardina koos eelvaatega.
        var hybridCard = page.FindName("RbPartsHybrid") as RadioButton;
        var truTopsCard = page.FindName("RbPartsTruTops") as RadioButton;
        var layoutsTab = page.FindName("TabLayouts") as TabItem;
        var settingsTabs = (TabControl)page.FindName("SettingsTabs");
        PumpUntil(() => hybridCard?.IsChecked != null && (hybridCard.IsChecked == true || truTopsCard?.IsChecked == true));
        check(hybridCard != null && truTopsCard != null && hybridCard.GroupName == truTopsCard.GroupName
              && (hybridCard.IsChecked == true) == PartsListViews.IsHybrid(Wait(((ISettingsRepository)ctx.Services[typeof(ISettingsRepository)]).LoadSettingsAsync()).PartsListView) && (truTopsCard.IsChecked == true) != (hybridCard.IsChecked == true)
              && layoutsTab != null && (layoutsTab.Header as string) == "Paigutused" && settingsTabs.Items.IndexOf(layoutsTab) == 6
              && LogicalAncestorTab(hybridCard) == layoutsTab && page.FindName("CbPartsListView") == null,
            "settings page: tab „Paigutused” (index 6) has the Hübriid / Nagu TruTops cards, exactly one is checked and it matches the setting");
        check(new[] { ("Paigutused", "Layouts"), ("Detailide nimekirja vaade", "Parts list view"), ("Hübriid (vaikimisi)", "Hybrid (default)"), ("Nagu TruTops", "Like TruTops") }
                .All(t => UiLanguage.Translate(t.Item1, "en") == t.Item2),
            "parts list view: the „Paigutused” tab texts have English translations");

        // ── Peaaken: päise vahekaarte pole, „+ Partii” on nimekirja kohal ──
        var main = new MainWindow();
        ctx.Exercise(main);
        var add = main.FindName("BtnJobBatchAdd") as Button;
        check(main.FindName("JobBatchTabs") == null && add != null && (add.Content as string) == "+" && IsInside(add, (FrameworkElement)main.FindName("JobBar"))
              && main.FindName("TxtJobBarBatch") is TextBlock,
            "main window: the batch tabs are gone from the header; the job bar keeps „+” (new batch) and shows the active batch");

        if (SharedState.Machines.Count < 2 || SharedState.Materials.Count == 0) Wait(Dispatcher.CurrentDispatcher.InvokeAsync(() => main.ReloadConfigAsync()).Task.Unwrap());   // --only: eelmised jaotised ei ole seadeid laadinud
        var machines = SharedState.Machines.Take(2).ToList();
        check(machines.Count == 2, $"parts list: at least two machines in the test configuration ({SharedState.Machines.Count})");
        if (machines.Count < 2) { SharedState.Settings.PartsListView = savedView; return; }
        var savedRows = SharedState.CalcRows.ToList();
        try
        {
            // Partii 1 (aktiivne): a1, a2. Partii 2: b1 (pink 2, 8 mm HARDOX450). Partii 3: c1 (pink 1, sama materjal).
            SharedState.Settings.PartsListView = PartsListViews.Hybrid;
            SharedState.Batches.Clear();
            SharedState.Batches.Add(new ProductionBatch());
            SharedState.ActiveBatchIndex = 0;
            SharedState.CalcRows.Clear();
            SharedState.CalcRows.Add(Row("a1", 120, 60));
            SharedState.CalcRows.Add(Row("a2", 200, 80));
            SharedState.Batches.Add(new ProductionBatch { Snapshot = Snapshot(machines[1].Id, ProjectRowOf("b1", 100, 50)) });
            SharedState.Batches.Add(new ProductionBatch { Snapshot = Snapshot(machines[0].Id, ProjectRowOf("c1", 90, 40)) });
            main.ApplyPartsListView();
            Pump();
            var list = (ListBox)main.FindName("LstParts");
            var groups = list.Items.OfType<PartGroupNode>().ToList();
            var parts = list.Items.OfType<PartNode>().ToList();
            check(groups.Count == 3 && groups[0].IsActive && !groups[1].IsActive && groups[1].MaterialText == "8,0 HARDOX450" && groups[1].MachineText == machines[1].Name
                  && list.Items.IndexOf(groups[1]) < list.Items.IndexOf(parts.Single(p => p.Row.Id == "b1")) && list.Items.IndexOf(parts.Single(p => p.Row.Id == "b1")) < list.Items.IndexOf(groups[2]),
                $"hybrid view: one header per batch (machine · material, e.g. „{groups.ElementAtOrDefault(1)?.MachineText} · {groups.ElementAtOrDefault(1)?.MaterialText}”), its parts below it");
            check(parts.Select(p => p.Row.Id).SequenceEqual(new[] { "a1", "a2", "b1", "c1" }) && parts.Single(p => p.Row.Id == "b1").IsActiveBatch == false
                  && parts.All(p => p.BatchCellsVisibility == Visibility.Collapsed),
                "hybrid view: the parts of every batch are listed (other batches marked inactive), no machine/material cells on the rows");

            // Kokku panemine: nool peidab partii detailid.
            groups[2].IsExpanded = false;
            Pump();
            check(!list.Items.OfType<PartNode>().Any(p => p.Row.Id == "c1") && list.Items.OfType<PartGroupNode>().Count() == 3,
                "hybrid view: the header arrow collapses the batch (its parts are hidden, the header stays)");
            list.Items.OfType<PartGroupNode>().Last().IsExpanded = true;
            Pump();

            // Ctrl+Shift: materjal → sama materjaliga detailid (mõlemad HARDOX partiid); pink → ainult sama pingi JA materjaliga.
            int byMaterial = main.SelectSimilarParts("b1", sameMachine: false);
            var selectedIds = list.SelectedItems.OfType<PartNode>().Select(p => p.Row.Id).OrderBy(x => x).ToList();
            check(byMaterial == 2 && selectedIds.SequenceEqual(new[] { "b1", "c1" }) && SharedState.ActiveBatchIndex == 0,
                $"Ctrl+Shift on the material: all parts with the same material across batches are selected, the batch does not change ({string.Join(", ", selectedIds)})");
            int byMachine = main.SelectSimilarParts("b1", sameMachine: true);
            check(byMachine == 1 && list.SelectedItems.OfType<PartNode>().Single().Row.Id == "b1",
                "Ctrl+Shift on the machine: only the parts with the same machine AND the same material (not every part of the machine)");

            // Detaili valimine teises partiis avab selle partii.
            list.SelectedItems.Clear();
            list.SelectedItem = list.Items.OfType<PartNode>().Single(p => p.Row.Id == "b1");
            PumpUntil(() => SharedState.ActiveBatchIndex == 1);
            check(SharedState.ActiveBatchIndex == 1 && SharedState.CalcRows.Any(r => r.Id == "b1")
                  && list.SelectedItems.OfType<PartNode>().SingleOrDefault() is { IsActiveBatch: true } sel && sel.Row.Id == "b1"
                  && list.Items.OfType<PartGroupNode>().ElementAt(1).IsActive,
                $"selecting a part of another batch opens that batch (active batch {SharedState.ActiveBatchIndex + 1}) and keeps the part selected");

            // Pingi muutmine valikul: c1 (pink 1) → pink 2 sama materjaliga; tühjaks jäänud partii 3 kaob, ükski detail ei kao.
            var plan = SharedState.WorkPlans.FirstOrDefault(p => string.Equals(p.MachineId, machines[1].Id, StringComparison.OrdinalIgnoreCase))
                ?? new WorkPlan { Name = "test", MachineId = machines[1].Id };
            int moved = main.MovePartsTo(new[] { "c1" }, material: null, plan: plan);
            Pump();
            var all = Enumerable.Range(0, SharedState.Batches.Count).SelectMany(i => i == SharedState.ActiveBatchIndex
                ? SharedState.CalcRows.Select(r => (Batch: i, r.Id)) : (SharedState.Batches[i].LiveRows?.Select(r => r.Id) ?? SharedState.Batches[i].Snapshot.Rows.Select(r => r.Id)).Select(id => (Batch: i, Id: id))).ToList();
            var c1Batch = all.Where(x => x.Id == "c1").Select(x => x.Batch).DefaultIfEmpty(-1).Single();
            string c1Machine = c1Batch == SharedState.ActiveBatchIndex ? SharedState.SelectedMachineId : c1Batch >= 0 ? SharedState.Batches[c1Batch].Snapshot.MachineId : "";
            check(moved == 1 && all.Select(x => x.Id).OrderBy(x => x).SequenceEqual(new[] { "a1", "a2", "b1", "c1" })
                  && string.Equals(c1Machine, machines[1].Id, StringComparison.OrdinalIgnoreCase) && SharedState.Batches.Count <= 3
                  && all.Select(x => x.Batch).Distinct().Count() == SharedState.Batches.Count,
                $"„Muuda pinki…” on the selection moves the part to the batch with the new machine and its material; the emptied batch is removed, no part is lost (batches {SharedState.Batches.Count})");

            // Kustutamine: teise partii detail (hetktõmmisest) ja aktiivse partii detail.
            int deletedOther = main.DeletePartsById(new[] { "a2" }, confirm: false);
            int deletedActive = main.DeletePartsById(new[] { "b1" }, confirm: false);
            Pump();
            check(deletedOther == 1 && deletedActive == 1 && !SharedState.CalcRows.Any(r => r.Id == "b1")
                  && !list.Items.OfType<PartNode>().Any(p => p.Row.Id is "a2" or "b1") && list.Items.OfType<PartNode>().Any(p => p.Row.Id == "a1"),
                "delete part: removed from its batch (active or not) and from the list, the other parts stay");
            string tree = File.ReadAllText(Path.Combine(SourceRoot(), "src", "Calculaator.App", "MainWindow.PartsTree.cs"));
            string partsList = File.ReadAllText(Path.Combine(SourceRoot(), "src", "Calculaator.App", "MainWindow.PartsList.cs"));
            // Kiri v2 ülevaatus: Delete eemaldab kõigepealt valitud lisaoperatsiooni (fookusega rea detail, siis valitud detail), alles siis
            // kustutab detaili(d) alati kinnitusega.
            int stepFirst = tree.IndexOf("if (focused != null && focused.SelectedStep >= 0) { e.Handled = RemoveSelectedOperation(focused); return; }", StringComparison.Ordinal);
            int withStep = tree.IndexOf("SelectedPartNodes().FirstOrDefault(HasRemovableStep)", StringComparison.Ordinal);
            int partsDelete = tree.IndexOf("DeleteSelectedParts(alwaysConfirm: true)", StringComparison.Ordinal);
            check(stepFirst > 0 && withStep > stepFirst && partsDelete > withStep
                  && partsList.Contains("if (confirm && (alwaysConfirm || PartsListLogic.DeleteNeedsConfirmation(entries.Count, placed)))", StringComparison.Ordinal)
                  && partsList.Contains("Tr(\"Kustuta detail\", \"Delete part\")", StringComparison.Ordinal),
                "delete key: a selected extra operation is removed first (focused step row's part), otherwise the part(s) are deleted, always with confirmation; „Kustuta detail” menu item wired");

            // 2.7.33: S355 JR ja S355 J2 on nimekirjas mõlemad „S355”, aga eri materjal: detail ei tohi minna teise margi partiisse.
            var jr = SharedState.Materials.FirstOrDefault(m => m.Mark == "S355 JR" && SharedState.Materials.Any(o => o.Mark == "S355 J2" && Math.Abs(o.ThicknessMm - m.ThicknessMm) < 0.001));
            var j2 = jr == null ? null : SharedState.Materials.First(o => o.Mark == "S355 J2" && Math.Abs(o.ThicknessMm - jr.ThicknessMm) < 0.001);
            check(jr != null, "test materials: S355 JR and S355 J2 in the same thickness");
            if (jr != null && j2 != null)
            {
                ProjectFile Grade(string machineId, string key, string id)
                {
                    var snap = Snapshot(machineId, ProjectRowOf(id, 100, 50));
                    snap.SelectedMaterialGroup = jr.GroupLabel; snap.SelectedMaterialMark = "S355"; snap.SelectedMaterialKey = key; snap.SelectedThicknessMm = jr.ThicknessMm;
                    foreach (var r in snap.Rows!) { r.Thickness = jr.ThicknessMm; r.MaterialKey = key; }
                    return snap;
                }
                string KeyOf(string id)
                {
                    for (int i = 0; i < SharedState.Batches.Count; i++)
                    {
                        bool isActive = i == SharedState.ActiveBatchIndex;
                        bool here = isActive ? SharedState.CalcRows.Any(r => r.Id == id)
                            : SharedState.Batches[i].LiveRows?.Any(r => r.Id == id) ?? SharedState.Batches[i].Snapshot.Rows!.Any(r => r.Id == id);
                        if (here) return isActive ? SharedState.SelectedMaterialKey : SharedState.Batches[i].Snapshot.SelectedMaterialKey ?? "";
                    }
                    return "?";
                }
                SharedState.CalcRows.Clear();
                SharedState.NestSheets = Array.Empty<NestSheet>();
                SharedState.Batches.Clear();
                SharedState.Batches.Add(new ProductionBatch());
                SharedState.ActiveBatchIndex = 0;
                SharedState.CalcRows.Add(Row("tyhi", 50, 50));
                SharedState.Batches.Add(new ProductionBatch { Snapshot = Grade(machines[0].Id, jr.Key, "jr1") });
                SharedState.Batches.Add(new ProductionBatch { Snapshot = Grade(machines[1].Id, j2.Key, "j21") });
                SharedState.Batches.Add(new ProductionBatch { Snapshot = Grade(machines[0].Id, jr.Key, "jr2") });
                main.ApplyPartsListView();
                Pump();
                var shown = list.Items.OfType<PartGroupNode>().Select(g => g.MaterialText).ToList();
                check(shown[1].EndsWith("S355 JR", StringComparison.Ordinal) && shown[2].EndsWith("S355 J2", StringComparison.Ordinal),
                    $"two batches that both show „S355” but are different stock records are listed with their exact grade ({string.Join(" | ", shown)})");
                // Partii avamine ei ole muudatus (B3).
                main.MarkWorkSaved();
                list.SelectedItems.Clear();
                list.SelectedItem = list.Items.OfType<PartNode>().Single(p => p.Row.Id == "jr1");
                PumpUntil(() => SharedState.ActiveBatchIndex == 1);
                bool afterOpen = main.HasUnsavedWork;
                list.SelectedItems.Clear();
                list.SelectedItem = list.Items.OfType<PartNode>().Single(p => p.Row.Id == "tyhi");
                PumpUntil(() => SharedState.ActiveBatchIndex == 0);
                check(!afterOpen && !main.HasUnsavedWork, "opening another batch and coming back is not an unsaved change");
                // Nestingu reegel on muudatus ka siis, kui paigutus jääb samaks (B9).
                var gapBox = (TextBox)((FrameworkElement)typeof(MainWindow).GetField("_nestPage", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(main)!).FindName("TxtGap");
                string gapWas = gapBox.Text;
                gapBox.Text = "17";
                bool gapChanged = main.HasUnsavedWork;
                gapBox.Text = gapWas;
                check(gapChanged && !main.HasUnsavedWork, "a changed nesting rule (part spacing) is an unsaved change, setting it back is not");
                // Nestimata partii reeglid on partii omad: teise partii avamine ei tohi neid üle kirjutada.
                gapBox.Text = "12";
                main.MarkWorkSaved();
                SharedState.Batches[1].Snapshot.Nesting = new ProjectNestingState { Gap = 8, Margin = 10, PrimarySheetSizeText = SharedState.PrimarySheetSizeText };
                SharedState.Batches[1].LiveSheets = null;
                list.SelectedItems.Clear();
                list.SelectedItem = list.Items.OfType<PartNode>().Single(p => p.Row.Id == "jr1");
                PumpUntil(() => SharedState.ActiveBatchIndex == 1);
                string gapOther = gapBox.Text;
                list.SelectedItems.Clear();
                list.SelectedItem = list.Items.OfType<PartNode>().Single(p => p.Row.Id == "tyhi");
                PumpUntil(() => SharedState.ActiveBatchIndex == 0);
                check(gapOther == "8" && gapBox.Text == "12", $"a batch without a layout keeps its own part spacing when batches are switched ({gapOther}, {gapBox.Text})");
                gapBox.Text = gapWas;
                main.MarkWorkSaved();
                SharedState.CalcRows[0].Quantity = 7;
                check(main.HasUnsavedWork, "a changed quantity is an unsaved change");
                // Pingi vahetus: J2 detail jääb J2-ks, kuigi uuel pingil on JR partii.
                var plan0 = SharedState.WorkPlans.FirstOrDefault(p => string.Equals(p.MachineId, machines[0].Id, StringComparison.OrdinalIgnoreCase)) ?? new WorkPlan { Name = "test", MachineId = machines[0].Id };
                int byPlan = main.MovePartsTo(new[] { "j21" }, material: null, plan: plan0);
                Pump();
                check(byPlan == 1 && KeyOf("j21") == j2.Key && KeyOf("jr1") == jr.Key, $"„Muuda pinki…”: a S355 J2 part stays S355 J2 although the new machine has a S355 JR batch ({KeyOf("j21")})");
                // Materjali vahetus JR → J2 samal pingil läheb J2 partiisse, mitte „juba selle materjaliga partiis”.
                WaitForNest(main);
                int byGrade = main.MovePartsTo(new[] { "jr1" }, material: j2, plan: null);
                Pump();
                WaitForNest(main);
                check(byGrade == 1 && KeyOf("jr1") == j2.Key && KeyOf("jr2") == jr.Key, $"„Muuda materjali…” S355 JR → S355 J2 changes the stock record ({byGrade}, {KeyOf("jr1")}, {(main.FindName("TxtStatus") as TextBlock)?.Text}; {string.Join(" | ", list.Items.OfType<PartGroupNode>().Select(g => g.MachineText + " " + g.MaterialText))}), the other JR part stays JR");
                int same = main.MovePartsTo(new[] { "jr1" }, material: j2, plan: null);
                check(same == 0, "the part is already in the J2 batch: nothing moves");
                WaitForNest(main);
                SharedState.CalcRows.Clear();
                SharedState.NestSheets = Array.Empty<NestSheet>();
                SharedState.Batches.Clear();
                SharedState.Batches.Add(new ProductionBatch());
                SharedState.ActiveBatchIndex = 0;
                SharedState.CalcRows.Add(Row("a1", 120, 60));
                SharedState.CalcRows.Add(Row("c1", 90, 40));
                main.ApplyPartsListView();
                Pump();
            }

            // TruTopsi vaade: üks nimekiri, igal real pink ja materjal.
            SharedState.Settings.PartsListView = PartsListViews.TruTops;
            main.ApplyPartsListView();
            Pump();
            var flat = list.Items.OfType<PartNode>().ToList();
            check(!list.Items.OfType<PartGroupNode>().Any() && flat.Count >= 2 && flat.All(p => p.BatchCellsVisibility == Visibility.Visible && p.MachineText.Length > 0 && p.MaterialText.Length > 0),
                "TruTops view: one flat list without headers, every row shows its machine and material");
        }
        finally
        {
            SharedState.Settings.PartsListView = savedView;
            SharedState.Batches.Clear();
            SharedState.Batches.Add(new ProductionBatch());
            SharedState.ActiveBatchIndex = 0;
            SharedState.CalcRows.Clear();
            foreach (var row in savedRows) SharedState.CalcRows.Add(row);
            SharedState.NestSheets = Array.Empty<NestSheet>();
        }

        // ── Suum kursori kohale ──
        string nest = File.ReadAllText(Path.Combine(SourceRoot(), "src", "Calculaator.App", "Views", "NestPage.xaml.cs"));
        check(nest.Contains("ZoomAt(e.GetPosition(NestCanvas), e.GetPosition(NestScroll), e.Delta > 0 ? 1.2 : 1 / 1.2);", StringComparison.Ordinal),
            "nesting zoom: Ctrl + wheel zooms about the cursor (NestPage.ZoomAt)");
        double offset = CanvasZoom.OffsetToKeepPoint(400, 300, 36, 0.2, 0.24);
        check(Math.Abs((offset + 300 - 36) / 0.24 - (400 - 36) / 0.2) < 1e-9, "nesting zoom: the sheet point under the cursor stays under the cursor");
    }

    /// <summary>Pärast detailide viimist arvutab nesting ise: selle ajal partiid ei vahetata.</summary>
    private static void WaitForNest(MainWindow main)
    {
        var page = (NestPage)typeof(MainWindow).GetField("_nestPage", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(main)!;
        Pump();
        PumpUntil(() => !page.IsBusy);
        Pump();
    }

    private static CalcRowItem Row(string id, double w, double h) => new()
    {
        Id = id, Name = id, Width = w, Height = h, Thickness = 8, Quantity = 1, Area = w * h, Perimeter = 2 * (w + h),
        Outlines = new() { new() { new(0, 0), new(w, 0), new(w, h), new(0, h) } },
    };

    private static ProjectRow ProjectRowOf(string id, double w, double h) => new()
    {
        Id = id, Name = id, Width = w, Height = h, Thickness = 8, Quantity = 2, Area = w * h, Perimeter = 2 * (w + h),
        Outlines = new() { new() { new(0, 0), new(w, 0), new(w, h), new(0, h) } },
    };

    private static ProjectFile Snapshot(string machineId, params ProjectRow[] rows) => new()
    {
        MachineId = machineId, SelectedMaterialGroup = "Must teras", SelectedMaterialMark = "HARDOX450", SelectedThicknessMm = 8,
        PrimarySheetSizeText = "3000 × 1500", Rows = rows.ToList(),
    };

    private static bool IsInside(DependencyObject element, DependencyObject container)
    {
        for (var d = element; d != null; d = LogicalTreeHelper.GetParent(d) ?? (d is System.Windows.Media.Visual ? System.Windows.Media.VisualTreeHelper.GetParent(d) : null))
            if (ReferenceEquals(d, container)) return true;
        return false;
    }

    /// <summary>Lähim TabItem loogilises puus (valimata vahekaardi sisu pole visuaalpuus).</summary>
    private static TabItem? LogicalAncestorTab(DependencyObject? node)
    {
        for (node = node == null ? null : LogicalTreeHelper.GetParent(node); node != null; node = LogicalTreeHelper.GetParent(node))
            if (node is TabItem tab) return tab;
        return null;
    }

    private static T Wait<T>(Task<T> task) { PumpUntil(() => task.IsCompleted); return task.GetAwaiter().GetResult(); }
    private static void Wait(Task task) { PumpUntil(() => task.IsCompleted); task.GetAwaiter().GetResult(); }

    private static void Pump()
    {
        for (int i = 0; i < 3; i++) Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
    }

    private static void PumpUntil(Func<bool> done)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (!done() && sw.Elapsed.TotalSeconds < 30)
        {
            Pump();
            if (!done()) Thread.Sleep(5);
        }
    }

    private static string SourceRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "Calculaator.sln"))) return dir.FullName;
        throw new DirectoryNotFoundException("Calculaator.sln not found above " + AppContext.BaseDirectory);
    }
}
