using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Media;
using FinestSteelCalculator.App.Wpf.Common;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.Core.Common;

namespace FinestSteelCalculator.App.Wpf.Views;

/// <summary>One row of the STEP parts list: a flat part that can be added to the calculation (selected by default), a part that is
/// shown for information only (bent, tube, block) or a file the worker could not analyse.</summary>
public sealed class StepPartRow : INotifyPropertyChanged
{
    private bool _selected;
    private string _quantityText = "1";

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>The group behind a part row; null for a file that failed or holds nothing.</summary>
    public StepPartGroup? Group { get; init; }
    public string Name { get; init; } = "";
    public string FileName { get; init; } = "";
    public int Instances { get; init; } = 1;
    public string ThicknessText { get; init; } = "";
    public string SizeText { get; init; } = "";
    public string HolesText { get; init; } = "";
    public string CutText { get; init; } = "";
    public string FlagsText { get; init; } = "";
    public string StatusText { get; init; } = "";
    public string Tooltip { get; init; } = "";
    /// <summary>Only flat parts with contours can be added.</summary>
    public bool CanSelect { get; init; }
    /// <summary>"flat", "info" or "error": the colour of the status.</summary>
    public string Kind { get; init; } = "info";

    public bool IsSelected
    {
        get => _selected;
        set
        {
            if (!CanSelect && value) return;
            if (_selected == value) return;
            _selected = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
        }
    }

    public string QuantityText
    {
        get => _quantityText;
        set
        {
            _quantityText = value ?? "";
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(QuantityText)));
        }
    }

    public bool TryQuantity(out int quantity) => NumberInput.TryParseInt(_quantityText, out quantity) && quantity >= 1;
}

/// <summary>"STEP-i detailid": after the worker has analysed the STEP files the user sees every part (a file of an assembly has many) with
/// name, quantity, thickness, size, holes, cut length, partial-depth flags and status, and ticks the ones to add to the calculation. Flat
/// sheet-metal parts are ticked by default; bent parts and tubes / profiles are grey rows with the reason. Built in code (no files, no
/// network): <c>new StepPartsDialog()</c> is an empty list, <see cref="Load"/> fills it.</summary>
public sealed class StepPartsDialog : Window
{
    private readonly DataGrid _grid = new();
    private readonly TextBox _multiplier = new() { Text = "1", Width = 56, Height = 26, VerticalContentAlignment = VerticalAlignment.Center };
    private readonly CheckBox _merge = new() { IsChecked = true, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _summary = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _add = new(), _cancel = new(), _selectFlat = new(), _selectNone = new();
    private readonly ObservableCollection<StepPartRow> _rows = new();
    private IReadOnlyList<StepFileOutcome> _outcomes = Array.Empty<StepFileOutcome>();
    private StepEngineInfo? _engine;
    private readonly string? _language = SharedState.Settings?.Language;
    private bool _loading;

    public StepPartsDialog()
    {
        Title = T(StepTexts.DialogTitle);
        Width = 1240;
        Height = 700;
        MinWidth = 900;
        MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.CanResizeWithGrip;
        SetResourceReference(BackgroundProperty, "Theme.Background.F4F6FA");
        SetResourceReference(TextElement.ForegroundProperty, "Theme.Named.TextBrush");

        var root = new DockPanel { Margin = new Thickness(16) };
        Content = root;

        var top = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);
        top.Children.Add(new TextBlock { Text = T(StepTexts.DialogTitle), FontSize = 18, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) });
        top.Children.Add(new TextBlock { Text = T(StepTexts.DialogIntro), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4) });
        var markingHint = new TextBlock { Text = T(StepTexts.DialogMarkingHint), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) };
        markingHint.SetResourceReference(TextBlock.ForegroundProperty, "Theme.Foreground.64748B");
        top.Children.Add(markingHint);
        var options = new WrapPanel();
        options.Children.Add(new TextBlock { Text = T(StepTexts.MultiplierLabel), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        options.Children.Add(_multiplier);
        _merge.Content = T(StepTexts.MergeCheck);
        _merge.ToolTip = T(StepTexts.MergeHint);
        _merge.Margin = new Thickness(24, 0, 0, 0);
        options.Children.Add(_merge);
        top.Children.Add(options);

        var bottom = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(bottom);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        DockPanel.SetDock(buttons, Dock.Right);
        StyleButton(_cancel, "ToolButtonStyle", T(StepTexts.Cancel), 100);
        StyleButton(_add, "PrimaryButtonStyle", T(StepTexts.AddToCalculation), 170);
        _add.Margin = new Thickness(10, 0, 0, 0);
        buttons.Children.Add(_cancel);
        buttons.Children.Add(_add);
        bottom.Children.Add(buttons);
        var selection = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 16, 0) };
        DockPanel.SetDock(selection, Dock.Left);
        StyleButton(_selectFlat, "ToolButtonStyle", T(StepTexts.SelectFlat), 150);
        StyleButton(_selectNone, "ToolButtonStyle", T(StepTexts.SelectNone), 130);
        _selectNone.Margin = new Thickness(8, 0, 0, 0);
        selection.Children.Add(_selectFlat);
        selection.Children.Add(_selectNone);
        bottom.Children.Add(selection);
        bottom.Children.Add(_summary);

        BuildGrid();
        root.Children.Add(_grid);

        _multiplier.TextChanged += (_, _) => MultiplierChanged();
        _merge.Checked += (_, _) => Rebuild();
        _merge.Unchecked += (_, _) => Rebuild();
        _selectFlat.Click += (_, _) => { foreach (var row in _rows) row.IsSelected = row.CanSelect; UpdateSummary(); };
        _selectNone.Click += (_, _) => { foreach (var row in _rows) row.IsSelected = false; UpdateSummary(); };
        _cancel.Click += (_, _) => DialogResult = false;
        _add.Click += (_, _) => Accept();
        _rows.CollectionChanged += (_, _) => UpdateSummary();
        UpdateSummary();
        Loaded += (_, _) => UiLanguage.Apply(this, _language);
    }

    /// <summary>The rows of the list (for tests and the page).</summary>
    public IReadOnlyList<StepPartRow> Rows => _rows;

    /// <summary>The selected parts with their quantities after OK (<see cref="Confirm"/> has validated them).</summary>
    public IReadOnlyList<(StepPartGroup Group, int Quantity)> Selected { get; private set; } = Array.Empty<(StepPartGroup, int)>();

    public bool MergeByGeometry
    {
        get => _merge.IsChecked == true;
        set => _merge.IsChecked = value;
    }

    /// <summary>Quantity multiplier of all rows (the number of assemblies).</summary>
    public int Multiplier => NumberInput.TryParseInt(_multiplier.Text, out int n) && n >= 1 ? n : 1;

    public string MultiplierText
    {
        get => _multiplier.Text;
        set => _multiplier.Text = value;
    }

    public StepEngineInfo? Engine => _engine;

    /// <summary>Fills the list from the analysed files. Rows of flat parts are ticked, except a flat 2D face (no thickness): it is only
    /// ticked by the user.</summary>
    public void Load(IReadOnlyList<StepFileOutcome> outcomes, StepEngineInfo? engine = null)
    {
        _outcomes = outcomes;
        _engine = engine;
        Rebuild();
    }

    private string T(string text) => UiLanguage.Translate(text, _language);

    private void StyleButton(Button button, string key, string text, double width)
    {
        button.Content = text;
        button.Width = width;
        button.Padding = new Thickness(10, 6, 10, 6);
        if (TryFindResource(key) is System.Windows.Style style) button.Style = style;
        else if (Application.Current?.TryFindResource(key) is System.Windows.Style appStyle) button.Style = appStyle;
    }

    private void BuildGrid()
    {
        _grid.AutoGenerateColumns = false;
        _grid.CanUserAddRows = false;
        _grid.CanUserDeleteRows = false;
        _grid.SelectionMode = DataGridSelectionMode.Single;
        _grid.SelectionUnit = DataGridSelectionUnit.FullRow;
        _grid.HeadersVisibility = DataGridHeadersVisibility.Column;
        _grid.EnableRowVirtualization = true;
        _grid.EnableColumnVirtualization = false;
        _grid.ItemsSource = _rows;
        _grid.Name = "PartsGrid";

        var check = new FrameworkElementFactory(typeof(CheckBox));
        check.SetBinding(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, new Binding(nameof(StepPartRow.IsSelected)) { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
        check.SetBinding(IsEnabledProperty, new Binding(nameof(StepPartRow.CanSelect)));
        check.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        check.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        check.AddHandler(System.Windows.Controls.Primitives.ToggleButton.CheckedEvent, new RoutedEventHandler((_, _) => UpdateSummary()));
        check.AddHandler(System.Windows.Controls.Primitives.ToggleButton.UncheckedEvent, new RoutedEventHandler((_, _) => UpdateSummary()));
        _grid.Columns.Add(new DataGridTemplateColumn { Header = "✓", Width = 40, MinWidth = 40, CellTemplate = new DataTemplate { VisualTree = check }, SortMemberPath = nameof(StepPartRow.IsSelected) });

        _grid.Columns.Add(Text(StepTexts.ColName, nameof(StepPartRow.Name), 200, star: 2, tooltip: nameof(StepPartRow.Tooltip)));
        _grid.Columns.Add(Text(StepTexts.ColFile, nameof(StepPartRow.FileName), 140, star: 1));

        var quantity = new FrameworkElementFactory(typeof(TextBox));
        quantity.SetBinding(TextBox.TextProperty, new Binding(nameof(StepPartRow.QuantityText)) { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
        quantity.SetBinding(IsEnabledProperty, new Binding(nameof(StepPartRow.CanSelect)));
        quantity.SetValue(WidthProperty, 54.0);
        quantity.SetValue(HeightProperty, 24.0);
        quantity.SetValue(TextBox.VerticalContentAlignmentProperty, VerticalAlignment.Center);
        quantity.SetValue(TextBox.TextAlignmentProperty, TextAlignment.Right);
        quantity.AddHandler(TextBox.TextChangedEvent, new TextChangedEventHandler((s, _e) =>
        {
            if (s is TextBox box && !_loading) { InputFeedback.Integer(box, out _, T(StepTexts.QuantityInvalidTitle), n => n >= 1); UpdateSummary(); }
        }));
        _grid.Columns.Add(new DataGridTemplateColumn { Header = T(StepTexts.ColQuantity), Width = 80, MinWidth = 80, CellTemplate = new DataTemplate { VisualTree = quantity } });

        _grid.Columns.Add(Text(StepTexts.ColThickness, nameof(StepPartRow.ThicknessText), 96, right: true));
        _grid.Columns.Add(Text(StepTexts.ColSize, nameof(StepPartRow.SizeText), 130, right: true));
        _grid.Columns.Add(Text(StepTexts.ColHoles, nameof(StepPartRow.HolesText), 70, right: true));
        _grid.Columns.Add(Text(StepTexts.ColCutLength, nameof(StepPartRow.CutText), 90, right: true));
        _grid.Columns.Add(Text(StepTexts.ColFlags, nameof(StepPartRow.FlagsText), 150, star: 1, tooltip: nameof(StepPartRow.FlagsText)));
        var status = Text(StepTexts.ColStatus, nameof(StepPartRow.StatusText), 260, star: 3, tooltip: nameof(StepPartRow.Tooltip), wrap: true);
        var statusStyle = new System.Windows.Style(typeof(TextBlock), status.ElementStyle);
        statusStyle.Setters.Add(new Setter(TextBlock.ForegroundProperty, new DynamicResourceExtension("Theme.Foreground.16A34A")));
        var info = new DataTrigger { Binding = new Binding(nameof(StepPartRow.Kind)), Value = "info" };
        info.Setters.Add(new Setter(TextBlock.ForegroundProperty, new DynamicResourceExtension("Theme.Foreground.64748B")));
        var error = new DataTrigger { Binding = new Binding(nameof(StepPartRow.Kind)), Value = "error" };
        error.Setters.Add(ThemeInk.Setter(TextBlock.ForegroundProperty, "Theme.Named.DangerBrush"));   // Jüri 03.11: teema võti, mitte IndianRed
        statusStyle.Triggers.Add(info);
        statusStyle.Triggers.Add(error);
        status.ElementStyle = statusStyle;
        _grid.Columns.Add(status);

        var rowStyle = new System.Windows.Style(typeof(DataGridRow), TryFindResource(typeof(DataGridRow)) as System.Windows.Style);   // Jüri 03.11: teema rea stiil (valik, hõljutus) alles
        var inactive = new DataTrigger { Binding = new Binding(nameof(StepPartRow.CanSelect)), Value = false };
        inactive.Setters.Add(new Setter(Control.ForegroundProperty, new DynamicResourceExtension("Theme.Foreground.64748B")));
        rowStyle.Triggers.Add(inactive);
        _grid.RowStyle = rowStyle;
    }

    private DataGridTextColumn Text(string header, string path, double minWidth, double star = 0, bool right = false, string? tooltip = null, bool wrap = false)
    {
        var element = new System.Windows.Style(typeof(TextBlock));
        element.Setters.Add(new Setter(VerticalAlignmentProperty, VerticalAlignment.Center));
        element.Setters.Add(new Setter(TextBlock.TextTrimmingProperty, wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis));
        if (wrap) element.Setters.Add(new Setter(TextBlock.TextWrappingProperty, TextWrapping.Wrap));
        if (right) element.Setters.Add(new Setter(TextBlock.TextAlignmentProperty, TextAlignment.Right));
        if (tooltip != null) element.Setters.Add(new Setter(ToolTipProperty, new Binding(tooltip)));
        return new DataGridTextColumn
        {
            Header = T(header),
            Binding = new Binding(path) { Mode = BindingMode.OneWay },
            IsReadOnly = true,
            MinWidth = minWidth,
            Width = star > 0 ? new DataGridLength(star, DataGridLengthUnitType.Star) : new DataGridLength(minWidth),
            ElementStyle = element,
        };
    }

    private void MultiplierChanged()
    {
        if (_loading) return;
        bool valid = InputFeedback.Integer(_multiplier, out int n, T(StepTexts.QuantityInvalidTitle), v => v >= 1);
        if (!valid) { UpdateSummary(); return; }
        foreach (var row in _rows.Where(r => r.Group != null))
            row.QuantityText = (row.Instances * (long)n).ToString(CultureInfo.InvariantCulture);
        UpdateSummary();
    }

    private void Rebuild()
    {
        _loading = true;
        try
        {
            _rows.Clear();
            int multiplier = Multiplier;
            var groups = StepPartGrouping.Group(_outcomes, MergeByGeometry);
            var byOutcome = groups.ToLookup(g => g.Outcome);
            foreach (var outcome in _outcomes)
            {
                if (!outcome.IsOk)
                {
                    _rows.Add(new StepPartRow { Name = Path.GetFileNameWithoutExtension(outcome.Path), FileName = Path.GetFileName(outcome.Path),
                        StatusText = StepTexts.FileStatus(outcome, _language), Tooltip = outcome.Message, Kind = "error", Instances = 0 });
                    continue;
                }
                var list = byOutcome[outcome].ToList();
                if (list.Count == 0)
                {
                    _rows.Add(new StepPartRow { Name = Path.GetFileNameWithoutExtension(outcome.Path), FileName = Path.GetFileName(outcome.Path),
                        StatusText = StepTexts.Fmt(StepTexts.StatusEmptyFile, _language), Kind = "info", Instances = 0 });
                    continue;
                }
                foreach (var group in list) _rows.Add(RowOf(group, multiplier));
            }
        }
        finally { _loading = false; }
        UpdateSummary();
    }

    private StepPartRow RowOf(StepPartGroup group, int multiplier)
    {
        var part = group.Part;
        bool importable = group.CanImport;
        string flags = part.IsFlat ? StepTexts.FlagsText(part, _language) : "";
        string detail = StepTexts.Detail(part, _language);
        // The marking note is the same on every row: it is said once, under the intro of the dialog (and stays in the Import column of the calculation row).
        var notes = part.IsFlat ? StepPartMapper.Notes(group, _language).Where(n => n.Code != "STEP_NO_MARKING").Select(n => n.ToString()) : Enumerable.Empty<string>();
        string tooltip = string.Join("\n", new[] { detail }.Concat(notes).Where(s => s.Length > 0));
        string thickness = part.ThicknessMm is double t && t > 0 ? StepTexts.Number(t, 2) : "";
        string size = part.IsFlat && part.LengthMm > 0 ? $"{StepTexts.Number(part.LengthMm, 1)} × {StepTexts.Number(part.WidthMm, 1)}"
            : part.Class == StepPartClasses.Bent && part.BboxMm is { Length: >= 3 } bb ? $"{StepTexts.Number(bb[0] ?? 0, 0)} × {StepTexts.Number(bb[1] ?? 0, 0)} × {StepTexts.Number(bb[2] ?? 0, 0)}"
            : part.ExtentsMm is { Length: >= 3 } ex ? $"{StepTexts.Number(ex[0] ?? 0, 0)} × {StepTexts.Number(ex[1] ?? 0, 0)} × {StepTexts.Number(ex[2] ?? 0, 0)}" : "";
        var row = new StepPartRow
        {
            Group = group,
            Name = group.RowName,
            FileName = group.FileName,
            Instances = group.Instances,
            ThicknessText = thickness,
            SizeText = size,
            HolesText = part.IsFlat && part.Stats != null ? part.Stats.HoleCount.ToString(CultureInfo.InvariantCulture) : "",
            CutText = part.IsFlat && part.Stats != null ? StepTexts.Number(part.Stats.CutLengthMm / 1000.0, 3) : "",
            FlagsText = flags,
            StatusText = StepTexts.Status(part, _language),
            Tooltip = tooltip,
            CanSelect = importable,
            Kind = importable ? "flat" : part.Class == StepPartClasses.Error ? "error" : "info",
            QuantityText = (group.Instances * (long)multiplier).ToString(CultureInfo.InvariantCulture),
        };
        row.IsSelected = importable && !part.IsSurfaceFace;
        row.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(StepPartRow.IsSelected) && !_loading) UpdateSummary(); };
        return row;
    }

    private void UpdateSummary()
    {
        int files = _outcomes.Count;
        var selected = _rows.Where(r => r.IsSelected && r.Group != null).ToList();
        long pieces = selected.Sum(r => r.TryQuantity(out int q) ? q : 0);
        _summary.Text = StepTexts.Fmt(StepTexts.DialogSummary, _language, files, _rows.Count, selected.Count, pieces);
        _add.IsEnabled = selected.Count > 0;
    }

    /// <summary>Reads the ticked rows. Returns the name of the first one whose quantity is not a positive whole number, or null when all are fine
    /// (<see cref="Selected"/> is then filled).</summary>
    public string? Confirm()
    {
        var chosen = new List<(StepPartGroup, int)>();
        foreach (var row in _rows.Where(r => r.IsSelected && r.Group != null))
        {
            if (!row.TryQuantity(out int quantity)) return row.Name;
            chosen.Add((row.Group!, quantity));
        }
        Selected = chosen;
        return null;
    }

    private void Accept()
    {
        string? invalid = Confirm();
        if (invalid != null)
        {
            MessageBox.Show(this, StepTexts.Fmt(StepTexts.QuantityInvalid, _language, invalid), T(StepTexts.QuantityInvalidTitle), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        DialogResult = true;
    }
}
