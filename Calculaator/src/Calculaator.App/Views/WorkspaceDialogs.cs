using FinestSteelCalculator.App.Wpf.Common;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Services;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace FinestSteelCalculator.App.Wpf.Views;

/// <summary>Ühised vahendid koodis ehitatud akende jaoks (teemaga värvid).</summary>
internal static class DialogKit
{
    public static string L(string et, string en) => SharedState.Settings?.Language == "en" ? en : et;

    public static Window NewWindow(Window? owner, string title, double width = double.NaN)
    {
        var win = new Window
        {
            Title = title, Owner = owner, ShowInTaskbar = false, ResizeMode = ResizeMode.CanResizeWithGrip,
            WindowStartupLocation = owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
        };
        if (double.IsNaN(width)) win.SizeToContent = SizeToContent.WidthAndHeight;
        else { win.Width = width; win.SizeToContent = SizeToContent.Height; }
        win.SetResourceReference(Window.BackgroundProperty, "Theme.Named.BgBrush");
        win.SetResourceReference(TextElement.ForegroundProperty, "Theme.Named.TextBrush");
        return win;
    }

    public static TextBlock Label(string text, double top = 8)
    {
        var t = new TextBlock { Text = text, FontWeight = FontWeights.SemiBold, FontSize = 11, Margin = new Thickness(0, top, 0, 4) };
        t.SetResourceReference(TextBlock.ForegroundProperty, "Theme.Named.MutedBrush");
        return t;
    }

    public static StackPanel Buttons(out Button ok, out Button cancel, string okText = "OK")
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        ok = new Button { Content = okText, MinWidth = 90, Height = 28, IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        cancel = new Button { Content = L("Loobu", "Cancel"), MinWidth = 90, Height = 28, IsCancel = true };
        panel.Children.Add(ok); panel.Children.Add(cancel);
        return panel;
    }
}

/// <summary>
/// 2.7.31 impordiaken (Lehe kiri p 1.2, TruTopsi „Import production part” eeskujul): pärast failide lohistamist valitakse
/// <list type="bullet">
/// <item>töökava / pink (p 1.2.1) – „0. FIBER1”, „1.1. FIBER1_P1” (+ PAINDE1) jne;</item>
/// <item>materjal (p 1.2.2) – üks otsinguga nimekiri Monitori nimedega („8,0 EN1.4301 1D”): iga kirjutatud sõna filtreerib;</item>
/// <item>gaas (p 1.2.3) – vaikimisi automaatne.</item>
/// </list>
/// </summary>
internal static class ImportPartsDialog
{
    /// <param name="Sheets">Lehe mõõdud (pikkus × laius mm) selle partii jaoks (Jüri 27.10); null = jäävad senised.</param>
    /// <param name="QuantityFromFileName">Kiri v2 (Jüri 08.11): linnuke „Võta kogus failinimest” (salvestub arvuti seadesse,
    /// <see cref="ImportPreferences.QuantityFromFileName"/>); false = iga fail kogusega 1. Partii muutmisel (faile pole) alati false.</param>
    public sealed record Choice(WorkPlan Plan, MaterialConfig Material, string Gas, IReadOnlyList<(double Length, double Width)>? Sheets = null, bool QuantityFromFileName = false);

    /// <summary>Linnukese „Võta kogus failinimest” nimi (Ui.Smoke leiab selle akna sisust).</summary>
    internal const string QuantityFromFileNameBoxName = "ChkQuantityFromFileName";

    private sealed record MaterialItem(MaterialConfig Material, string Text, string Search)
    {
        /// <summary>Otsinguvälja sõnad (mark, seisund, rühm) eesliite järgi sobitamiseks.</summary>
        public string[] SearchWords { get; } = Search.Split(' ', StringSplitOptions.RemoveEmptyEntries);
    }
    private sealed record PlanItem(WorkPlan Plan, string Text);

    /// <param name="fileCount">0 = partii muutmine (faile ei impordita).</param>
    public static Choice? Ask(Window? owner, int fileCount, IReadOnlyList<WorkPlan> plans, IReadOnlyList<MaterialConfig> materials,
        IReadOnlyList<MachineConfig> machines, string? currentPlan, string? currentMachineId, string? currentMaterialKey, string? currentGas)
    {
        var win = Build(owner, fileCount, plans, materials, machines, currentPlan, currentMachineId, currentMaterialKey, currentGas, out var choice);
        if (win == null)
        {
            LocalizedMessageBox.Show(owner, DialogKit.L("Töökavasid pole (Seaded → Töökavad).", "No work plans (Settings → Work plans)."), DialogKit.L("Import", "Import"),
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return null;
        }
        return win.ShowDialog() == true ? choice() : null;
    }

    /// <summary>Ehitab impordiakna näitamata (Ui.Smoke kontrollib sisu); null = töökavasid pole. <paramref name="choice"/> annab pärast
    /// „Impordi” vajutust valiku.</summary>
    internal static Window? Build(Window? owner, int fileCount, IReadOnlyList<WorkPlan> plans, IReadOnlyList<MaterialConfig> materials,
        IReadOnlyList<MachineConfig> machines, string? currentPlan, string? currentMachineId, string? currentMaterialKey, string? currentGas, out Func<Choice?> choice)
    {
        string L(string et, string en) => DialogKit.L(et, en);
        var win = DialogKit.NewWindow(owner, fileCount > 0 ? L($"Impordi detailid ({fileCount} faili)", $"Import parts ({fileCount} files)")
            : L("Partii pink ja materjal", "Batch machine and material"), 520);
        var root = new StackPanel { Margin = new Thickness(16) };

        // ── Töökava / pink ──
        root.Children.Add(DialogKit.Label(L("Töökava / pink", "Work plan / machine"), 0));
        var planItems = plans.Select(p =>
        {
            var m = machines.FirstOrDefault(x => string.Equals(x.Id, p.MachineId, StringComparison.OrdinalIgnoreCase));
            string extras = p.Operations.Count == 0 ? "" : " + " + string.Join(", ", p.Operations);
            return new PlanItem(p, $"{p.Name}   ({m?.Name ?? p.MachineId}{extras})");
        }).Where(x => machines.Any(m => string.Equals(m.Id, x.Plan.MachineId, StringComparison.OrdinalIgnoreCase))).ToList();
        var planCombo = new ComboBox { ItemsSource = planItems, DisplayMemberPath = nameof(PlanItem.Text), Height = 28, IsTextSearchEnabled = true };
        planCombo.SelectedItem = planItems.FirstOrDefault(x => x.Plan.Name == currentPlan)
            ?? planItems.FirstOrDefault(x => string.Equals(x.Plan.MachineId, currentMachineId, StringComparison.OrdinalIgnoreCase) && x.Plan.Operations.Count == 0)
            ?? planItems.FirstOrDefault();
        root.Children.Add(planCombo);

        // ── Materjal ──
        root.Children.Add(DialogKit.Label(L("Materjal (kirjuta filtreerimiseks, nt „8 4301 2B” või „5754 3”)", "Material (type to filter, e.g. „8 4301 2B”)")));
        var filter = new TextBox { Height = 28, VerticalContentAlignment = VerticalAlignment.Center };
        root.Children.Add(filter);
        var all = materials.Where(m => m.ThicknessMm > 0)
            .Select(m => { string text = MonitorSheetWriter.MaterialSpec(m, m.ThicknessMm); return new MaterialItem(m, text, Normalize(text + " " + m.GroupLabel + " " + m.Mark)); })
            .OrderBy(x => x.Material.GroupLabel).ThenBy(x => x.Material.ThicknessMm).ThenBy(x => x.Text, StringComparer.CurrentCulture).ToList();
        var list = new ListBox { Height = 260, Margin = new Thickness(0, 4, 0, 0), DisplayMemberPath = nameof(MaterialItem.Text) };
        VirtualizingPanel.SetIsVirtualizing(list, true);
        root.Children.Add(list);
        var count = new TextBlock { FontSize = 10.5, Margin = new Thickness(0, 2, 0, 0) };
        count.SetResourceReference(TextBlock.ForegroundProperty, "Theme.Named.MutedBrush");
        root.Children.Add(count);
        var current = all.FirstOrDefault(x => x.Material.Key == currentMaterialKey);
        void ApplyFilter()
        {
            // Jüri 27.10: „3,0 s355” leidis kõik S355 (3 sobitus „s355” sees, 0 sobitus „2,0” sees). Arv („3”, „3,0”, „3.0”) on paksus ja peab
            // paksusega täpselt võrduma; muu sõna peab olema mõne otsinguvälja sõna algus (s355 → S355 J2+N, mitte „as355”).
            var raw = (filter.Text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var thicknesses = new List<double>();
            var words = new List<string>();
            foreach (var token in raw)
            {
                string number = token.Replace(',', '.');
                int decimals = number.Contains('.') ? number.Length - number.IndexOf('.') - 1 : 0;
                // Paksus: arv kuni 100 ja kuni 2 kohta pärast koma („3”, „3,0”, „1.25”); „4301”, „1.4301”, „355” on margi osad.
                if (decimals <= 2 && double.TryParse(number, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double t) && t > 0 && t <= 100) thicknesses.Add(t);
                else words.AddRange(Normalize(token).Split(' ', StringSplitOptions.RemoveEmptyEntries));
            }
            var keep = raw.Length == 0 ? all : all.Where(x =>
                thicknesses.All(t => Math.Abs(x.Material.ThicknessMm - t) < 0.001)
                && words.All(w => x.SearchWords.Any(sw => sw.StartsWith(w, StringComparison.Ordinal) || (w.All(char.IsDigit) && sw.Contains(w, StringComparison.Ordinal))))).ToList();
            var selected = list.SelectedItem as MaterialItem ?? current;
            list.ItemsSource = keep;
            list.SelectedItem = selected != null && keep.Contains(selected) ? selected : keep.FirstOrDefault();
            if (list.SelectedItem != null) list.ScrollIntoView(list.SelectedItem);
            count.Text = L($"{keep.Count} / {all.Count} materjali", $"{keep.Count} / {all.Count} materials");
        }
        filter.TextChanged += (_, _) => ApplyFilter();
        filter.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Down && list.Items.Count > 0) { list.SelectedIndex = Math.Min(list.Items.Count - 1, list.SelectedIndex + 1); list.ScrollIntoView(list.SelectedItem); e.Handled = true; }
            else if (e.Key == Key.Up && list.Items.Count > 0) { list.SelectedIndex = Math.Max(0, list.SelectedIndex - 1); list.ScrollIntoView(list.SelectedItem); e.Handled = true; }
        };
        ApplyFilter();

        // ── Lehed (Jüri 27.10): mõõdud kohe impordiaknas – pingi formaadid valikust või käsitsi „3000 × 1500; 6000 × 2000” ──
        root.Children.Add(DialogKit.Label(L("Lehe mõõdud (pikkus × laius mm; mitu lehte eralda semikooloniga)", "Sheet sizes (length × width mm; separate several with a semicolon)")));
        var sheetRow = new DockPanel();
        var formatCombo = new ComboBox { Width = 150, Height = 28, Margin = new Thickness(0, 0, 8, 0), ToolTip = L("Pingi lauale mahtuvad standardformaadid – valik lisab mõõdu väljale.", "Standard formats that fit the machine bed – selecting one adds it to the field.") };
        DockPanel.SetDock(formatCombo, Dock.Right);
        var sheetsBox = new TextBox { Height = 28, VerticalContentAlignment = VerticalAlignment.Center };
        var currentSheets = new List<string>();
        if (SharedState.TryParseSheetSize(SharedState.PrimarySheetSizeText, out double pw, out double ph)) currentSheets.Add($"{pw:0.##} × {ph:0.##}");
        foreach (string extra in SharedState.AdditionalSheetSizes)
            if (SharedState.TryParseSheetSize(extra, out double ew, out double eh)) currentSheets.Add($"{ew:0.##} × {eh:0.##}");
        sheetsBox.Text = string.Join("; ", currentSheets);
        void FillFormats()
        {
            var machine = planCombo.SelectedItem is PlanItem pi ? machines.FirstOrDefault(x => string.Equals(x.Id, pi.Plan.MachineId, StringComparison.OrdinalIgnoreCase)) : null;
            formatCombo.Items.Clear();
            formatCombo.Items.Add(new ComboBoxItem { Content = L("Lisa formaat…", "Add format…"), Tag = null, IsEnabled = false });
            foreach (var (length, width) in NestPage.SheetFormatsFor(machine))
                formatCombo.Items.Add(new ComboBoxItem { Content = $"{length:0} × {width:0}", Tag = (length, width) });
            formatCombo.SelectedIndex = 0;
        }
        formatCombo.SelectionChanged += (_, _) =>
        {
            if (formatCombo.SelectedItem is not ComboBoxItem { Tag: ValueTuple<double, double> f }) return;
            string text = $"{f.Item1:0.##} × {f.Item2:0.##}";
            var parts = sheetsBox.Text.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
            if (!parts.Contains(text)) parts.Add(text);
            sheetsBox.Text = string.Join("; ", parts);
            formatCombo.SelectedIndex = 0;
        };
        planCombo.SelectionChanged += (_, _) => FillFormats();
        sheetRow.Children.Add(formatCombo);
        sheetRow.Children.Add(sheetsBox);
        root.Children.Add(sheetRow);
        FillFormats();

        // ── Gaas ──
        root.Children.Add(DialogKit.Label(L("Gaas", "Gas")));
        var gas = new ComboBox { Height = 28 };
        foreach (var (tag, text) in new[] { ("", L("Automaatne (materjali järgi)", "Automatic (by material)")), ("N2", "N2"), ("O2", "O2") })
            gas.Items.Add(new ComboBoxItem { Tag = tag, Content = text });
        gas.SelectedItem = gas.Items.OfType<ComboBoxItem>().FirstOrDefault(i => string.Equals(i.Tag as string, currentGas ?? "", StringComparison.OrdinalIgnoreCase))
            ?? gas.Items[0];
        root.Children.Add(gas);

        // ── Kogused (kiri v2, Jüri 08.11): „Tabelist…” eemaldatud – koguste tabel (Excel) on kogu töö kohta (Fail → Impordi → Kogused tabelist,
        // detailide nimekirja nupp „Kogused tabelist…”). Vaikimisi iga fail kogusega 1; linnukesega kogus failinimest (kogu nimest otsides). ──
        CheckBox? quantityFromName = null;
        if (fileCount > 0)
        {
            root.Children.Add(DialogKit.Label(L("Kogused", "Quantities")));
            quantityFromName = new CheckBox
            {
                Name = QuantityFromFileNameBoxName,
                Content = L("Võta kogus failinimest", "Take the quantity from the file name"),
                IsChecked = ImportPreferences.QuantityFromFileName,
                ToolTip = L("Kogus otsitakse kogu failinimest: „detail_16TK.dxf” → 16, „plaat-4 pcs v2.dxf” → 4, „osa 3шт.dxf” → 3. Kogust nimes pole → 1. Valik jääb selle arvuti seadeks.",
                    "The quantity is searched in the whole file name: “detail_16TK.dxf” → 16, “plaat-4 pcs v2.dxf” → 4, “osa 3шт.dxf” → 3. No quantity in the name → 1. The choice is remembered on this computer."),
            };
            root.Children.Add(quantityFromName);
        }

        var info = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 11, Margin = new Thickness(0, 10, 0, 0) };
        info.SetResourceReference(TextBlock.ForegroundProperty, "Theme.Named.MutedBrush");
        info.Text = fileCount > 0
            ? L("Sama pingi ja materjaliga lisatakse detailid aktiivsesse partiisse, muidu luuakse uus partii (teised partiid jäävad alles).",
                "With the same machine and material the parts go to the active batch, otherwise a new batch is created (other batches are kept).")
            : L("Muudab aktiivse partii pinki, materjali, paksust ja gaasi; detailide paksus ja hind arvutatakse ümber.",
                "Changes the active batch's machine, material, thickness and gas; the parts' thickness and price are recalculated.");
        root.Children.Add(info);
        var error = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) }.Fg("Theme.Named.DangerBrush");   // Jüri 03.11: teema võti, mitte Crimson
        root.Children.Add(error);
        root.Children.Add(DialogKit.Buttons(out var ok, out _, fileCount > 0 ? L("Impordi", "Import") : "OK"));

        Choice? result = null;
        void Accept()
        {
            if (planCombo.SelectedItem is not PlanItem plan) { error.Text = L("Vali töökava (pink).", "Select a work plan (machine)."); return; }
            if (list.SelectedItem is not MaterialItem mat) { error.Text = L("Vali materjal.", "Select a material."); return; }
            // Lehed: iga „L × W”; tühi väli = senised; pingi lauale mittemahtuv mõõt on viga (nagu lehe dialoogis).
            var sheets = new List<(double Length, double Width)>();
            var machine = machines.FirstOrDefault(x => string.Equals(x.Id, plan.Plan.MachineId, StringComparison.OrdinalIgnoreCase));
            foreach (string item in sheetsBox.Text.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (!SharedState.TryParseSheetSize(item, out double l, out double w) || l <= 0 || w <= 0) { error.Text = L($"Lehe mõõt „{item}” ei sobi (nt 3000 × 1500).", $"Sheet size “{item}” is invalid (e.g. 3000 × 1500)."); return; }
                if (machine != null && !MachineSheetPolicy.Fits(machine, l, w)) { error.Text = L($"Leht {l:0} × {w:0} ei mahu pingi {machine.Name} lauale.", $"Sheet {l:0} × {w:0} does not fit the bed of {machine.Name}."); return; }
                if (!sheets.Contains((l, w))) sheets.Add((l, w));
            }
            if (sheets.Count > 5) { error.Text = L("Kuni 5 leheformaati.", "Up to 5 sheet formats."); return; }
            bool fromName = quantityFromName?.IsChecked == true;
            if (quantityFromName != null) ImportPreferences.QuantityFromFileName = fromName;   // arvuti seade (local.json); import loeb sama väärtust
            result = new Choice(plan.Plan, mat.Material, (gas.SelectedItem as ComboBoxItem)?.Tag as string ?? "", sheets.Count > 0 ? sheets : null, fromName);
            win.DialogResult = true;
        }
        ok.Click += (_, _) => Accept();
        list.MouseDoubleClick += (_, _) => Accept();
        win.Content = root;
        win.Loaded += (_, _) => { filter.Focus(); if (list.SelectedItem != null) list.ScrollIntoView(list.SelectedItem); };
        choice = () => result;
        return planItems.Count == 0 ? null : win;
    }

    /// <summary>Otsingutekst: väiketähed, koma → punkt eemaldatud vahet tegemata („8,0” ja „8.0” → „8 0”), sidekriipsud ja punktid tühikuks.</summary>
    private static string Normalize(string? text)
        => string.Join(' ', (text ?? "").ToLowerInvariant().Replace(',', ' ').Replace('.', ' ').Replace('-', ' ').Replace('/', ' ')
            .Split(' ', StringSplitOptions.RemoveEmptyEntries));
}

/// <summary>Alt+G: operatsiooni valik (TruTopsi „Load master operation”).</summary>
internal static class OperationPickerDialog
{
    public static string? Ask(Window? owner, IReadOnlyList<OperationCatalog.Entry> catalog)
    {
        string L(string et, string en) => DialogKit.L(et, en);
        var win = DialogKit.NewWindow(owner, L("Lisa operatsioon", "Add operation"), 360);
        var root = new StackPanel { Margin = new Thickness(16) };
        root.Children.Add(DialogKit.Label(L("Operatsioon (lisatakse valitud operatsiooni ette)", "Operation (inserted before the selected one)"), 0));
        var combo = new ComboBox { ItemsSource = catalog, DisplayMemberPath = nameof(OperationCatalog.Entry.Display), Height = 28, IsTextSearchEnabled = true };
        combo.SelectedItem = catalog.FirstOrDefault(c => c.Code == "PAINDE1") ?? catalog.FirstOrDefault();
        root.Children.Add(combo);
        root.Children.Add(DialogKit.Buttons(out var ok, out _, L("Lisa", "Add")));
        string? result = null;
        ok.Click += (_, _) => { if (combo.SelectedItem is OperationCatalog.Entry e) { result = e.Code; win.DialogResult = true; } };
        win.Content = root;
        win.Loaded += (_, _) => combo.Focus();
        return win.ShowDialog() == true ? result : null;
    }
}

/// <summary>2.7.31 (Lehe kiri p 1.2.1): töökavade redaktor (Seaded → Töökavad): mall = nimi, pink ja lisaoperatsioonid järjekorras.</summary>
internal static class WorkPlansWindow
{
    private sealed class PlanEdit
    {
        public string Name { get; set; } = "";
        public string MachineId { get; set; } = "";
        public List<string> Operations { get; set; } = new();
        public override string ToString() => Name;
    }

    /// <summary>Tagastab muudetud mallid (null = loobuti).</summary>
    public static List<WorkPlan>? Edit(Window? owner, IReadOnlyList<WorkPlan> plans, IReadOnlyList<MachineConfig> machines, IReadOnlyList<OperationCatalog.Entry> catalog)
    {
        string L(string et, string en) => DialogKit.L(et, en);
        var items = new System.Collections.ObjectModel.ObservableCollection<PlanEdit>(
            plans.Select(p => new PlanEdit { Name = p.Name, MachineId = p.MachineId, Operations = p.Operations.ToList() }));
        var win = DialogKit.NewWindow(owner, L("Töökavad", "Work plans"), 720);
        win.Height = 520; win.SizeToContent = SizeToContent.Manual;
        var grid = new Grid { Margin = new Thickness(16) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(250) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // Vasak: mallid
        var left = new DockPanel();
        var leftButtons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        DockPanel.SetDock(leftButtons, Dock.Bottom);
        var btnNew = new Button { Content = L("+ Uus", "+ New"), Height = 26, Padding = new Thickness(10, 0, 10, 0), Margin = new Thickness(0, 0, 6, 0) };
        var btnDel = new Button { Content = L("Kustuta", "Delete"), Height = 26, Padding = new Thickness(10, 0, 10, 0) };
        leftButtons.Children.Add(btnNew); leftButtons.Children.Add(btnDel);
        left.Children.Add(leftButtons);
        var planList = new ListBox { ItemsSource = items };
        left.Children.Add(planList);
        grid.Children.Add(left);

        // Parem: valitud mall
        var right = new StackPanel();
        Grid.SetColumn(right, 2);
        right.Children.Add(DialogKit.Label(L("Nimi (nt „1.1. FIBER1_P1”)", "Name (e.g. „1.1. FIBER1_P1”)"), 0));
        var name = new TextBox { Height = 26 };
        right.Children.Add(name);
        right.Children.Add(DialogKit.Label(L("Pink", "Machine")));
        var machine = new ComboBox { ItemsSource = machines, DisplayMemberPath = nameof(MachineConfig.Name), Height = 26 };
        right.Children.Add(machine);
        right.Children.Add(DialogKit.Label(L("Operatsioonid (10 JOONEST ja 20 pink on alati esimesed, KOMPL viimane)", "Operations (10 JOONEST and 20 machine come first, KOMPL last)")));
        var ops = new ListBox { Height = 170 };
        right.Children.Add(ops);
        var opButtons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        var opCombo = new ComboBox { ItemsSource = catalog, DisplayMemberPath = nameof(OperationCatalog.Entry.Display), Width = 200, Height = 26, Margin = new Thickness(0, 0, 6, 0) };
        opCombo.SelectedIndex = catalog.Count > 0 ? 0 : -1;
        var btnAdd = new Button { Content = L("Lisa", "Add"), Height = 26, Padding = new Thickness(8, 0, 8, 0), Margin = new Thickness(0, 0, 6, 0) };
        var btnRemove = new Button { Content = L("Eemalda", "Remove"), Height = 26, Padding = new Thickness(8, 0, 8, 0), Margin = new Thickness(0, 0, 6, 0) };
        var btnUp = new Button { Content = "▲", Width = 28, Height = 26, Margin = new Thickness(0, 0, 4, 0) };
        var btnDown = new Button { Content = "▼", Width = 28, Height = 26 };
        foreach (var b in new UIElement[] { opCombo, btnAdd, btnRemove, btnUp, btnDown }) opButtons.Children.Add(b);
        right.Children.Add(opButtons);
        var preview = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 11, Margin = new Thickness(0, 10, 0, 0) };
        preview.SetResourceReference(TextBlock.ForegroundProperty, "Theme.Named.MutedBrush");
        right.Children.Add(preview);
        grid.Children.Add(right);

        var buttons = DialogKit.Buttons(out var ok, out _, L("Salvesta", "Save"));
        Grid.SetRow(buttons, 1); Grid.SetColumnSpan(buttons, 3);
        grid.Children.Add(buttons);

        bool loading = false;
        PlanEdit? Current() => planList.SelectedItem as PlanEdit;
        void ShowCurrent()
        {
            loading = true;
            var p = Current();
            right.IsEnabled = p != null;
            name.Text = p?.Name ?? "";
            machine.SelectedItem = p == null ? null : machines.FirstOrDefault(m => string.Equals(m.Id, p.MachineId, StringComparison.OrdinalIgnoreCase));
            ops.ItemsSource = null;
            ops.ItemsSource = p?.Operations;
            loading = false;
            UpdatePreview();
        }
        void UpdatePreview()
        {
            var p = Current();
            if (p == null) { preview.Text = ""; return; }
            string code = machines.FirstOrDefault(m => string.Equals(m.Id, p.MachineId, StringComparison.OrdinalIgnoreCase))?.MonitorCodeOrDefault ?? "?";
            preview.Text = L("Marsruut: ", "Route: ") + string.Join("  →  ", WorkPlans.Route(code, p.Operations).Select(s => s.Label));
        }
        planList.SelectionChanged += (_, _) => ShowCurrent();
        name.TextChanged += (_, _) => { if (!loading && Current() is { } p) { p.Name = name.Text; planList.Items.Refresh(); } };
        machine.SelectionChanged += (_, _) => { if (!loading && Current() is { } p && machine.SelectedItem is MachineConfig m) { p.MachineId = m.Id; UpdatePreview(); } };
        void RefreshOps(int select) { var p = Current(); ops.ItemsSource = null; ops.ItemsSource = p?.Operations; ops.SelectedIndex = select; UpdatePreview(); }
        btnAdd.Click += (_, _) =>
        {
            if (Current() is not { } p || opCombo.SelectedItem is not OperationCatalog.Entry e) return;
            int at = ops.SelectedIndex >= 0 ? ops.SelectedIndex + 1 : p.Operations.Count;
            p.Operations.Insert(at, e.Code);
            RefreshOps(at);
        };
        btnRemove.Click += (_, _) => { if (Current() is { } p && ops.SelectedIndex >= 0) { int i = ops.SelectedIndex; p.Operations.RemoveAt(i); RefreshOps(Math.Min(i, p.Operations.Count - 1)); } };
        btnUp.Click += (_, _) => { if (Current() is { } p && ops.SelectedIndex > 0) { int i = ops.SelectedIndex; (p.Operations[i - 1], p.Operations[i]) = (p.Operations[i], p.Operations[i - 1]); RefreshOps(i - 1); } };
        btnDown.Click += (_, _) => { if (Current() is { } p && ops.SelectedIndex >= 0 && ops.SelectedIndex < p.Operations.Count - 1) { int i = ops.SelectedIndex; (p.Operations[i + 1], p.Operations[i]) = (p.Operations[i], p.Operations[i + 1]); RefreshOps(i + 1); } };
        btnNew.Click += (_, _) =>
        {
            var m = machine.SelectedItem as MachineConfig ?? machines.FirstOrDefault();
            var p = new PlanEdit { Name = $"2. {m?.MonitorCodeOrDefault ?? "PINK"}_{items.Count + 1}", MachineId = m?.Id ?? "" };
            items.Add(p);
            planList.SelectedItem = p;
            name.Focus(); name.SelectAll();
        };
        btnDel.Click += (_, _) => { if (Current() is { } p) { int i = planList.SelectedIndex; items.Remove(p); planList.SelectedIndex = Math.Min(i, items.Count - 1); } };

        List<WorkPlan>? result = null;
        ok.Click += (_, _) =>
        {
            var named = items.Where(p => !string.IsNullOrWhiteSpace(p.Name)).ToList();
            var dup = named.GroupBy(p => p.Name.Trim(), StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1);
            if (dup != null)
            {
                LocalizedMessageBox.Show(win, L($"Nimi „{dup.Key}” on kahel töökaval.", $"The name „{dup.Key}” is used twice."), L("Töökavad", "Work plans"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            result = named.Select(p => new WorkPlan { Name = p.Name.Trim(), MachineId = p.MachineId, Operations = p.Operations.ToList() }).ToList();
            win.DialogResult = true;
        };
        win.Content = grid;
        planList.SelectedIndex = items.Count > 0 ? 0 : -1;
        ShowCurrent();
        return win.ShowDialog() == true ? result : null;
    }
}

/// <summary>
/// Kausta import paksuste kaupa (Jüri 27.10): üks aken, kus on iga leitud paksus (ja kaustast tulnud materjal) oma real – failide arv, materjali
/// valik (eeltäidetud korrastaja materjali ja paksuse järgi) ja lehe mõõdud; ühised on töökava (pink) ja gaas. Iga rida saab oma partii.
/// </summary>
internal static class ThicknessImportDialog
{
    /// <summary>Üks rida = üks tulevane partii. <see cref="Thickness"/> null = „Paksuseta” kaust.</summary>
    public sealed record Group(string Family, string Grade, double? Thickness, int Files, MaterialConfig? Suggested);

    public sealed record GroupChoice(Group Group, MaterialConfig? Material, IReadOnlyList<(double Length, double Width)> Sheets);

    public sealed record Choice(WorkPlan Plan, string Gas, IReadOnlyList<GroupChoice> Groups);

    private sealed record PlanItem(WorkPlan Plan, string Text);
    private sealed record MaterialItem(MaterialConfig? Material, string Text);

    private sealed class RowControls
    {
        public Group Group { get; init; } = null!;
        public ComboBox Material { get; init; } = null!;
        public TextBox Sheets { get; init; } = null!;
    }

    public static Choice? Ask(Window? owner, IReadOnlyList<Group> groups, IReadOnlyList<WorkPlan> plans, IReadOnlyList<MaterialConfig> materials,
        IReadOnlyList<MachineConfig> machines, string? currentPlan, string? currentMachineId, string? currentGas, IReadOnlyList<string> currentSheets)
    {
        string L(string et, string en) => DialogKit.L(et, en);
        var win = DialogKit.NewWindow(owner, L($"Impordi kaustast paksuste kaupa ({groups.Sum(g => g.Files)} faili, {groups.Count} partiid)",
            $"Import from folders by thickness ({groups.Sum(g => g.Files)} files, {groups.Count} batches)"), 900);
        win.MinHeight = 360;
        var root = new DockPanel { Margin = new Thickness(16) };

        // ── Ühine: töökava / pink, gaas ──
        var top = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3, GridUnitType.Star) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var planPanel = new StackPanel();
        planPanel.Children.Add(DialogKit.Label(L("Töökava / pink (kõigile partiidele)", "Work plan / machine (all batches)"), 0));
        var planItems = plans.Select(p =>
        {
            var m = machines.FirstOrDefault(x => string.Equals(x.Id, p.MachineId, StringComparison.OrdinalIgnoreCase));
            string extras = p.Operations.Count == 0 ? "" : " + " + string.Join(", ", p.Operations);
            return new PlanItem(p, $"{p.Name}   ({m?.Name ?? p.MachineId}{extras})");
        }).Where(x => machines.Any(m => string.Equals(m.Id, x.Plan.MachineId, StringComparison.OrdinalIgnoreCase))).ToList();
        if (planItems.Count == 0)
        {
            LocalizedMessageBox.Show(owner, L("Töökavasid pole (Seaded → Töökavad).", "No work plans (Settings → Work plans)."), L("Import", "Import"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return null;
        }
        var planCombo = new ComboBox { ItemsSource = planItems, DisplayMemberPath = nameof(PlanItem.Text), Height = 28, IsTextSearchEnabled = true };
        planCombo.SelectedItem = planItems.FirstOrDefault(x => string.Equals(x.Plan.Name, currentPlan, StringComparison.OrdinalIgnoreCase))
            ?? planItems.FirstOrDefault(x => string.Equals(x.Plan.MachineId, currentMachineId, StringComparison.OrdinalIgnoreCase) && x.Plan.Operations.Count == 0)
            ?? planItems.FirstOrDefault(x => x.Plan.Operations.Count == 0) ?? planItems[0];
        planPanel.Children.Add(planCombo);
        top.Children.Add(planPanel);
        var gasPanel = new StackPanel();
        Grid.SetColumn(gasPanel, 2);
        gasPanel.Children.Add(DialogKit.Label(L("Gaas", "Gas"), 0));
        var gas = new ComboBox { Height = 28 };
        foreach (var (tag, text) in new[] { ("", L("Automaatne", "Automatic")), ("N2", "N2"), ("O2", "O2") }) gas.Items.Add(new ComboBoxItem { Tag = tag, Content = text });
        gas.SelectedItem = gas.Items.OfType<ComboBoxItem>().FirstOrDefault(i => string.Equals(i.Tag as string, currentGas ?? "", StringComparison.OrdinalIgnoreCase)) ?? gas.Items[0];
        gasPanel.Children.Add(gas);
        top.Children.Add(gasPanel);
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);

        // ── Alumine: viga, nupud ──
        var bottom = new StackPanel();
        DockPanel.SetDock(bottom, Dock.Bottom);
        var hint = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 11, Margin = new Thickness(0, 8, 0, 0) };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "Theme.Named.MutedBrush");
        hint.Text = L("Iga rida saab oma partii (materjal + paksus) ja lehed; sama pingi ja materjaliga olemasolev partii võetakse kasutusele. Materjal „— vali hiljem —” jätab paksuse valimata (read punased, kuni valid). Lehed: pikkus × laius mm, mitu eralda semikooloniga; pingi formaadi saab valida rea nupust.",
            "Each row becomes its own batch (material + thickness) with its sheets; an existing batch with the same machine and material is reused. “— choose later —” leaves the thickness unset. Sheets: length × width mm, several separated by semicolons; the row button offers the machine's formats.");
        bottom.Children.Add(hint);
        var error = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) }.Fg("Theme.Named.DangerBrush");   // Jüri 03.11: teema võti, mitte Crimson
        bottom.Children.Add(error);
        bottom.Children.Add(DialogKit.Buttons(out var ok, out _, L("Impordi ja nesti", "Import and nest")));
        root.Children.Add(bottom);

        // ── Read: paksus | kaustast | failid | materjal | lehed ──
        var grid = new Grid();
        foreach (var w in new[] { GridLength.Auto, GridLength.Auto, GridLength.Auto, new GridLength(3, GridUnitType.Star), new GridLength(2, GridUnitType.Star), GridLength.Auto })
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        int col = 0;
        foreach (string header in new[] { L("Paksus", "Thickness"), L("Kaustast", "From folder"), L("Faile", "Files"), L("Materjal (laokiri)", "Material (stock)"), L("Lehed mm", "Sheets mm"), "" })
        {
            var h = DialogKit.Label(header, 0); h.Margin = new Thickness(col == 0 ? 0 : 10, 0, 0, 4);
            Grid.SetColumn(h, col++); Grid.SetRow(h, 0); grid.Children.Add(h);
        }
        string defaultSheets = string.Join("; ", currentSheets);
        var rows = new List<RowControls>();
        int r = 1;
        foreach (var g in groups)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var thicknessText = new TextBlock { Text = g.Thickness is double t ? $"{t:0.##} mm" : L("paksuseta", "no thickness"), FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 0, 4) };
            var fromText = new TextBlock { Text = g.Family.Length == 0 ? "—" : g.Family + (g.Grade.Length > 0 ? " " + g.Grade : ""), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 4, 0, 4) };
            fromText.SetResourceReference(TextBlock.ForegroundProperty, "Theme.Named.MutedBrush");
            var filesText = new TextBlock { Text = g.Files.ToString(), VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Right, Margin = new Thickness(10, 4, 0, 4) };
            // Materjalid selle paksusega (paksuseta rida: kõik); eelvalik = korrastaja materjali järgi leitud laokiri.
            string? familyGroup = SorterMaterialMap.GroupOf(g.Family);
            var candidates = materials.Where(m => m.ThicknessMm > 0 && (g.Thickness == null || Math.Abs(m.ThicknessMm - g.Thickness.Value) < 0.001))
                .OrderBy(m => familyGroup != null && m.Group == familyGroup ? 0 : 1).ThenBy(m => m.GroupLabel).ThenBy(m => m.ThicknessMm).ThenBy(m => m.Mark, StringComparer.CurrentCulture)
                .Select(m => new MaterialItem(m, MonitorSheetWriter.MaterialSpec(m, m.ThicknessMm) + "   · " + m.GroupLabel)).ToList();
            candidates.Insert(0, new MaterialItem(null, L("— vali hiljem —", "— choose later —")));
            var materialCombo = new ComboBox { ItemsSource = candidates, DisplayMemberPath = nameof(MaterialItem.Text), Height = 28, Margin = new Thickness(10, 2, 0, 2), IsTextSearchEnabled = true, MaxDropDownHeight = 320 };
            materialCombo.SelectedItem = candidates.FirstOrDefault(c => c.Material != null && g.Suggested != null && c.Material.Key == g.Suggested.Key) ?? candidates[0];
            var sheetsBox = new TextBox { Text = defaultSheets, Height = 28, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 2, 0, 2) };
            var formatButton = new Button { Content = "▾", Width = 26, Height = 28, Margin = new Thickness(4, 2, 0, 2), ToolTip = L("Pingi standardformaadid", "Machine's standard formats") };
            formatButton.Click += (_, _) =>
            {
                var machine = planCombo.SelectedItem is PlanItem pi ? machines.FirstOrDefault(x => string.Equals(x.Id, pi.Plan.MachineId, StringComparison.OrdinalIgnoreCase)) : null;
                var menu = new ContextMenu { PlacementTarget = formatButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
                foreach (var (length, width) in NestPage.SheetFormatsFor(machine))
                {
                    string text = $"{length:0} × {width:0}";
                    var add = new MenuItem { Header = L($"Lisa {text}", $"Add {text}") };
                    add.Click += (_, _) => { var parts = sheetsBox.Text.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList(); if (!parts.Contains(text)) parts.Add(text); sheetsBox.Text = string.Join("; ", parts); };
                    var only = new MenuItem { Header = L($"Ainult {text}", $"Only {text}") };
                    only.Click += (_, _) => sheetsBox.Text = text;
                    menu.Items.Add(add); menu.Items.Add(only); menu.Items.Add(new Separator());
                }
                menu.IsOpen = true;
            };
            foreach (var (el, c) in new (UIElement, int)[] { (thicknessText, 0), (fromText, 1), (filesText, 2), (materialCombo, 3), (sheetsBox, 4), (formatButton, 5) })
            { Grid.SetColumn(el, c); Grid.SetRow(el, r); grid.Children.Add(el); }
            rows.Add(new RowControls { Group = g, Material = materialCombo, Sheets = sheetsBox });
            r++;
        }
        root.Children.Add(new ScrollViewer { Content = grid, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 460 });

        Choice? result = null;
        ok.Click += (_, _) =>
        {
            if (planCombo.SelectedItem is not PlanItem plan) { error.Text = L("Vali töökava (pink).", "Select a work plan (machine)."); return; }
            var machine = machines.FirstOrDefault(x => string.Equals(x.Id, plan.Plan.MachineId, StringComparison.OrdinalIgnoreCase));
            var choices = new List<GroupChoice>();
            foreach (var row in rows)
            {
                var sheets = new List<(double Length, double Width)>();
                foreach (string item in row.Sheets.Text.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    if (!SharedState.TryParseSheetSize(item, out double l, out double w) || l <= 0 || w <= 0) { error.Text = L($"Lehe mõõt „{item}” ei sobi (nt 3000 × 1500).", $"Sheet size “{item}” is invalid (e.g. 3000 × 1500)."); return; }
                    if (machine != null && !MachineSheetPolicy.Fits(machine, l, w)) { error.Text = L($"Leht {l:0} × {w:0} ei mahu pingi {machine.Name} lauale.", $"Sheet {l:0} × {w:0} does not fit the bed of {machine.Name}."); return; }
                    if (!sheets.Contains((l, w))) sheets.Add((l, w));
                }
                if (sheets.Count == 0) { error.Text = L("Igale reale vähemalt üks leht.", "Every row needs at least one sheet."); return; }
                if (sheets.Count > 5) { error.Text = L("Kuni 5 leheformaati rea kohta.", "Up to 5 sheet formats per row."); return; }
                choices.Add(new GroupChoice(row.Group, (row.Material.SelectedItem as MaterialItem)?.Material, sheets));
            }
            result = new Choice(plan.Plan, (gas.SelectedItem as ComboBoxItem)?.Tag as string ?? "", choices);
            win.DialogResult = true;
        };
        win.Content = root;
        return win.ShowDialog() == true ? result : null;
    }
}
