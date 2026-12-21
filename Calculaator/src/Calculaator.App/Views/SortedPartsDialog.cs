using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Media;
using FinestSteelCalculator.App.Wpf.Common;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.Core.Common;

namespace FinestSteelCalculator.App.Wpf.Views;

/// <summary>Mida operaator dialoogis „Joonise detailid” valis.</summary>
public enum SorterDialogChoice { Cancel, Add, AddAndNest, WholeFile }

/// <summary>Sorteerija S1: „Lisa CAD” sildiga joonise (PART_NAME või positsioonitabel, DXF või DWG) detailid. Iga märgitud detail lisatakse eraldi
/// kalkulatsiooni reaks. Valmis detailid on märgitud (ka paksuseta – punane „valimata”), vigased on punased Core'i põhjusega ja märkimata.
/// Nimi, kogus ja paksus on muudetavad; nime kontroll (12 märki, kordumatus) on reaalajas. Kood-ainult WPF nagu <see cref="StepPartsDialog"/>:
/// <c>new SortedPartsDialog()</c> on tühi, <see cref="Load"/> täidab.</summary>
public sealed class SortedPartsDialog : Window
{
    private readonly DataGrid _grid = new();
    private readonly TextBox _multiplier = new() { Text = "1", Width = 56, Height = 26, VerticalContentAlignment = VerticalAlignment.Center };
    private readonly TextBlock _summary = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _thicknesses = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
    // Jüri 03.11: hoiatus- ja veatekstid teema võtmest (IndianRed/Crimson olid tumedas teemas tumedal taustal halvasti loetavad).
    private readonly TextBlock _warnings = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) }.Fg("Theme.Named.WarningBrush");
    private readonly TextBlock _blocker = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0), FontWeight = FontWeights.SemiBold }.Fg("Theme.Named.DangerBrush");
    private readonly Button _add = new(), _addNest = new(), _cancel = new(), _selectReady = new(), _selectNone = new(), _wholeFile = new(), _pick = new(), _quantityTable = new();
    private readonly ObservableCollection<SorterPartRow> _rows = new();
    private readonly string? _language = SharedState.Settings?.Language;
    private readonly ShapeCanvas _preview = new() { Name = "SorterPreview" };
    private readonly TextBlock _previewState = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) }.Fg("Theme.Named.WarningBrush");
    private readonly Dictionary<string, List<SorterContourChoice>> _choices = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<int, List<SorterShape>> _partShapes = new();
    private readonly TextBlock _heading = new() { FontSize = 18, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6), TextTrimming = TextTrimming.CharacterEllipsis };
    private DataGridTextColumn? _fileColumn;
    private SorterSession? _session;
    private string? _sessionFile;
    private SorterSessionResponse? _drawing;
    private int _previewVersion;
    private bool _loading;

    public SortedPartsDialog()
    {
        Title = T(SorterTexts.DialogTitle);
        Width = Math.Max(960, Math.Min(1360, SystemParameters.WorkArea.Width - 16));
        Height = Math.Max(440, Math.Min(760, SystemParameters.WorkArea.Height - 16));
        MinWidth = 960;
        MinHeight = 440;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.CanResizeWithGrip;
        SetResourceReference(BackgroundProperty, "Theme.Background.F4F6FA");
        SetResourceReference(TextElement.ForegroundProperty, "Theme.Named.TextBrush");

        var root = new DockPanel { Margin = new Thickness(16) };
        Content = root;

        var top = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);
        _heading.Text = T(SorterTexts.DialogTitle);
        top.Children.Add(_heading);
        top.Children.Add(new TextBlock { Text = T(SorterTexts.DialogIntro), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) });
        var options = new WrapPanel();
        options.Children.Add(new TextBlock { Text = T(SorterTexts.MultiplierLabel), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        options.Children.Add(_multiplier);
        top.Children.Add(options);
        top.Children.Add(_warnings);

        var bottom = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(bottom);
        bottom.Children.Add(_thicknesses);
        bottom.Children.Add(_blocker);
        var bar = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        bottom.Children.Add(bar);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        DockPanel.SetDock(buttons, Dock.Right);
        StyleButton(_cancel, "ToolButtonStyle", T(SorterTexts.Cancel), 100);
        StyleButton(_add, "PrimaryButtonStyle", T(SorterTexts.AddToCalculation), 170);
        StyleButton(_addNest, "PrimaryButtonStyle", T(SorterTexts.AddAndNest), 190);
        _add.Margin = new Thickness(10, 0, 0, 0);
        _addNest.Margin = new Thickness(10, 0, 0, 0);
        buttons.Children.Add(_cancel);
        buttons.Children.Add(_add);
        buttons.Children.Add(_addNest);
        bar.Children.Add(buttons);
        var selection = new WrapPanel { Margin = new Thickness(0, 0, 16, 0) };
        DockPanel.SetDock(selection, Dock.Left);
        StyleButton(_selectReady, "ToolButtonStyle", T(SorterTexts.SelectReady), 150);
        StyleButton(_selectNone, "ToolButtonStyle", T(SorterTexts.SelectNone), 130);
        StyleButton(_wholeFile, "ToolButtonStyle", T(SorterTexts.WholeFile), 230);
        _selectNone.Margin = new Thickness(8, 0, 0, 0);
        _wholeFile.Margin = new Thickness(8, 0, 0, 0);
        selection.Children.Add(_selectReady);
        selection.Children.Add(_selectNone);
        selection.Children.Add(_wholeFile);
        // Kogused tabelist (Jüri 27.10): Excel/CSV nimede ja kogustega sobitatakse joonise detailide nimedega (silt või nimi).
        StyleButton(_quantityTable, "ToolButtonStyle", T("Kogused tabelist…"), 150);
        _quantityTable.Margin = new Thickness(8, 0, 0, 0);
        _quantityTable.ToolTip = T("Lae Excel või CSV, kus on detailide nimed ja kogused; kogus täidetakse sobiva nimega ridadele (eelvaade enne rakendamist).");
        _quantityTable.Click += (_, _) => LoadQuantityTable();
        selection.Children.Add(_quantityTable);
        bar.Children.Add(selection);
        bar.Children.Add(_summary);

        BuildGrid();
        var center = new Grid();
        center.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3, GridUnitType.Star), MinWidth = 560 });
        center.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        center.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.1, GridUnitType.Star), MinWidth = 260 });
        center.Children.Add(_grid);
        var splitter = new GridSplitter { Width = 6, HorizontalAlignment = HorizontalAlignment.Stretch, Background = Brushes.Transparent };
        Grid.SetColumn(splitter, 1);
        center.Children.Add(splitter);
        var preview = new DockPanel();
        Grid.SetColumn(preview, 2);
        center.Children.Add(preview);
        var caption = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
        DockPanel.SetDock(caption, Dock.Bottom);
        preview.Children.Add(caption);
        caption.Children.Add(new TextBlock { Text = T(SorterTexts.PreviewLegend), TextWrapping = TextWrapping.Wrap, FontSize = 11 });
        caption.Children.Add(_previewState);
        StyleButton(_pick, "ToolButtonStyle", T(SorterTexts.PickButton), 150);
        _pick.Margin = new Thickness(0, 6, 0, 0);
        _pick.HorizontalAlignment = HorizontalAlignment.Left;
        _pick.IsEnabled = false;
        _pick.Click += async (_, _) => { if (_grid.SelectedItem is SorterPartRow row) await PickAsync(row); };
        caption.Children.Add(_pick);
        _preview.SetResourceReference(ShapeCanvas.BackgroundProperty, "Theme.Background.FFFFFF");
        preview.Children.Add(new Border { BorderThickness = new Thickness(1), BorderBrush = Brushes.LightSlateGray, Child = _preview });
        root.Children.Add(center);
        _grid.SelectionChanged += (_, _) => PreviewTask = ShowPreviewAsync(_grid.SelectedItem as SorterPartRow);
        Closed += (_, _) => CloseSession();

        _multiplier.TextChanged += (_, _) => MultiplierChanged();
        _selectReady.Click += (_, _) => { foreach (var row in _rows) row.IsSelected = row.Ready; UpdateSummary(); };
        _selectNone.Click += (_, _) => { foreach (var row in _rows) row.IsSelected = false; UpdateSummary(); };
        _cancel.Click += (_, _) => { Choice = SorterDialogChoice.Cancel; DialogResult = false; };
        _wholeFile.Click += (_, _) => { Choice = SorterDialogChoice.WholeFile; DialogResult = true; };
        _add.Click += (_, _) => Accept(SorterDialogChoice.Add);
        _addNest.Click += (_, _) => Accept(SorterDialogChoice.AddAndNest);
        UpdateSummary();
        Loaded += (_, _) => UiLanguage.Apply(this, _language);
    }

    public IReadOnlyList<SorterPartRow> Rows => _rows;

    public SorterDialogChoice Choice { get; private set; } = SorterDialogChoice.Cancel;

    /// <summary>Komplektide arv (korrutab sildi kogused).</summary>
    public int Multiplier => NumberInput.TryParseInt(_multiplier.Text, out int n) && n >= 1 ? n : 1;

    public string MultiplierText
    {
        get => _multiplier.Text;
        set => _multiplier.Text = value;
    }

    /// <summary>Täidab tabeli analüüsitud joonistest (fail → Core'i vastus). Sama nimega detailid saavad nimed POS1 … ; valmis detailid on märgitud.</summary>
    public void Load(IReadOnlyList<(string File, SorterResponse Response)> drawings)
    {
        _loading = true;
        try
        {
            _rows.Clear();
            var warnings = new List<string>();
            foreach (var (file, response) in drawings)
            {
                foreach (var part in response.Parts)
                {
                    var row = SorterPartRow.From(file, part, Multiplier);
                    row.IsSelected = row.Ready;
                    row.PropertyChanged += (_, e) =>
                    {
                        if (_loading) return;
                        if (e.PropertyName is nameof(SorterPartRow.IsSelected) or nameof(SorterPartRow.Name) or nameof(SorterPartRow.QuantityText) or nameof(SorterPartRow.ThicknessText)) UpdateSummary();
                    };
                    _rows.Add(row);
                }
                if (!string.IsNullOrWhiteSpace(response.DwgSkipped)) warnings.Add(System.IO.Path.GetFileName(file) + ": " + SorterTexts.Fmt(SorterTexts.DwgSkipped, response.DwgSkipped));
            }
            SorterNaming.AssignAutomaticNames(_rows);
            if (_fileColumn != null) _fileColumn.Visibility = drawings.Count > 1 ? Visibility.Visible : Visibility.Collapsed;   // üks joonis: failinimi on pealkirjas
            _heading.Text = T(SorterTexts.DialogTitle) + (drawings.Count == 1 ? " – " + System.IO.Path.GetFileName(drawings[0].File) : "");
            _warnings.Text = string.Join("\n", warnings);
            _warnings.Visibility = warnings.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        finally { _loading = false; }
        UpdateSummary();
    }

    // ── S2: eelvaade ja kontuuri valik ─────────────────────────────────────────────────────────────────────────────────

    /// <summary>Loob sorteerija sessiooni (eelvaade, kontuuri valik); null = eelvaadet pole (S1 testid). Üks sessioon korraga: teise joonise rida
    /// sulgeb eelmise ja avab uue, varasemad valikud korratakse.</summary>
    public Func<SorterSession>? SessionFactory { get; set; }

    /// <summary>Töökaust (DWG ajutine DXF sessioonis).</summary>
    public string Workspace { get; set; } = System.IO.Path.GetTempPath();

    /// <summary>Viimase eelvaate töö (testid ootavad selle lõppu).</summary>
    public Task PreviewTask { get; private set; } = Task.CompletedTask;

    public ShapeCanvas Preview => _preview;

    public string PreviewStateText => _previewState.Text;

    /// <summary>Joonise õnnestunud kontuurivalikud tegemise järjekorras; eksport kordab need (<see cref="SorterRequest.Choices"/>).</summary>
    public IReadOnlyList<SorterContourChoice> ChoicesFor(string file) => _choices.TryGetValue(file, out var list) ? list : Array.Empty<SorterContourChoice>();

    /// <summary>Sessioon rea joonise jaoks (avab joonise ja kordab valikud, kui joonis vahetus). Null = eelvaadet ei saa näidata (põhjus eelvaate all).</summary>
    private async Task<SorterSession?> SessionForAsync(string file)
    {
        if (SessionFactory == null) return null;
        if (_session != null && _sessionFile == file && _session.IsAlive) return _session;
        CloseSession();
        var session = SessionFactory();
        _session = session;
        _sessionFile = file;
        var opened = await session.SendAsync(new SorterSessionRequest
        {
            Op = SorterSessionRequest.OpenOp, Source = file, Workspace = Workspace, Choices = ChoicesFor(file).ToList()
        });
        var shapes = opened.Ok ? await session.SendAsync(new SorterSessionRequest { Op = SorterSessionRequest.ShapesOp }) : opened;
        if (_session != session) return null;
        if (!shapes.Ok)
        {
            _previewState.Text = SorterTexts.Fmt(SorterTexts.PreviewFailed, shapes.Error ?? opened.Analysis?.Error);
            CloseSession();
            return null;
        }
        _drawing = shapes;
        _preview.SetDrawing(shapes.Shapes, shapes.Extent, shapes.Labels);
        return session;
    }

    private async Task ShowPreviewAsync(SorterPartRow? row)
    {
        int version = ++_previewVersion;
        _pick.IsEnabled = row is { CanPick: true } && SessionFactory != null;
        if (row == null) { _previewState.Text = T(SorterTexts.PreviewChooseRow); _preview.SetHighlight(null, null); return; }
        _previewState.Text = T(SorterTexts.PreviewLoading);
        var session = await SessionForAsync(row.SourceFile);
        if (version != _previewVersion || session == null) return;
        if (!_partShapes.TryGetValue(row.Index, out var shapes))
        {
            var answer = await session.SendAsync(new SorterSessionRequest { Op = SorterSessionRequest.PartShapesOp, Index = row.Index });
            if (version != _previewVersion) return;
            if (!answer.Ok) { _previewState.Text = SorterTexts.Fmt(SorterTexts.PreviewFailed, answer.Error); return; }
            shapes = answer.Shapes;
            _partShapes[row.Index] = shapes;
        }
        _preview.SetHighlight(shapes, row.LabelPoint);
        _previewState.Text = shapes.Count == 0 && row.CanPick ? T(SorterTexts.PreviewNoContour) : "";
    }

    /// <summary>Avab kontuuri valiku akna (test asendab <see cref="StepImportHooks.ShowContourPick"/> kaudu). Õnnestunud valik: rida saab Core'i uue oleku,
    /// muutub märgituks ja valik jäetakse eksportimiseks meelde. True = valiti.</summary>
    public async Task<bool> PickAsync(SorterPartRow row)
    {
        if (!row.CanPick) return false;
        var session = await SessionForAsync(row.SourceFile);
        if (session == null || _drawing == null) return false;
        var window = new ContourPickWindow(session, row, _drawing);
        if (IsVisible) window.Owner = this;
        bool? shown = StepImportHooks.ShowContourPick is { } show ? show(window) : window.ShowDialog();
        if (shown != true || window.ChosenAt is not Point at || window.Answer?.Part is not { } part) return false;
        if (!_choices.TryGetValue(row.SourceFile, out var list)) _choices[row.SourceFile] = list = new List<SorterContourChoice>();
        list.Add(new SorterContourChoice { Index = row.Index, X = at.X, Y = at.Y, Name = row.Name.Trim() });
        _partShapes.Remove(row.Index);
        row.ApplyChoice(part);
        UpdateSummary();
        PreviewTask = ShowPreviewAsync(row);
        await PreviewTask;
        return true;
    }

    /// <summary>Sulgeb eelvaate sessiooni (lapsprotsessi); kutsutakse ka akna sulgemisel.</summary>
    public void CloseSession()
    {
        _session?.Dispose();
        _session = null;
        _sessionFile = null;
        _drawing = null;
        _partShapes.Clear();
    }

    private string T(string text) => UiLanguage.Translate(text, _language);

    private void LoadQuantityTable()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = T("Vali koguste tabel (nimi, kogus)"), Filter = QuantityTable.FileFilter };
        if (dlg.ShowDialog(this) != true) return;
        List<QuantityTable.Row> rows;
        try { rows = QuantityTable.Read(dlg.FileName); }
        catch (Exception ex) when (ex is System.IO.IOException or System.IO.InvalidDataException or UnauthorizedAccessException or InvalidOperationException)
        {
            _warnings.Text = ex.Message;
            return;
        }
        // Sobitus nime järgi; kui nimi ei sobi, proovitakse sildi algset nime (operaator võis nime dialoogis muuta).
        var result = QuantityTable.Match(_rows, r => r.Name, rows, System.IO.Path.GetFileName(dlg.FileName));
        if (result.UnmatchedTargets.Count > 0 && result.UnmatchedRows.Count > 0)
        {
            var byLabel = QuantityTable.Match(result.UnmatchedTargets, r => r.LabelName, result.UnmatchedRows, result.Source);
            if (byLabel.Matches.Count > 0)
                result = new QuantityTable.Result<SorterPartRow>(result.Source, result.Rows, result.Matches.Concat(byLabel.Matches).ToList(), byLabel.UnmatchedRows, byLabel.UnmatchedTargets);
        }
        if (!QuantityTableDialog.Show(this, result, r => r.TryQuantity(out int q) ? q : null, r => r.Name)) return;
        foreach (var m in result.Matches)
        {
            m.Target.QuantityText = m.Row.Quantity.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (m.Target.CanSelect) m.Target.IsSelected = true;
        }
        UpdateSummary();
    }

    private void StyleButton(Button button, string key, string text, double width)
    {
        button.Content = text;
        button.MinWidth = width;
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
        _grid.Name = "SortedPartsGrid";

        var check = new FrameworkElementFactory(typeof(CheckBox));
        check.SetBinding(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, new Binding(nameof(SorterPartRow.IsSelected)) { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
        check.SetBinding(IsEnabledProperty, new Binding(nameof(SorterPartRow.CanSelect)));
        check.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        check.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        _grid.Columns.Add(new DataGridTemplateColumn { Header = "✓", Width = 40, MinWidth = 40, CellTemplate = new DataTemplate { VisualTree = check }, SortMemberPath = nameof(SorterPartRow.IsSelected) });

        _fileColumn = Text(SorterTexts.ColFile, nameof(SorterPartRow.FileName), 80, star: 1);
        _grid.Columns.Add(_fileColumn);
        _grid.Columns.Add(Edit(SorterTexts.ColName, nameof(SorterPartRow.Name), 120, TextAlignment.Left, nameof(SorterPartRow.NameError), enabledPath: nameof(SorterPartRow.CanEdit)));
        _grid.Columns.Add(Text(SorterTexts.ColLabel, nameof(SorterPartRow.LabelName), 80, star: 1));
        _grid.Columns.Add(Edit(SorterTexts.ColQuantity, nameof(SorterPartRow.QuantityText), 64, TextAlignment.Right, null,
            missingPath: nameof(SorterPartRow.QuantityMissing), missingTip: SorterTexts.QuantityMissingTip));
        _grid.Columns.Add(Edit(SorterTexts.ColThickness, nameof(SorterPartRow.ThicknessText), 92, TextAlignment.Right, null,
            missingPath: nameof(SorterPartRow.ThicknessMissing), missingTip: SorterTexts.ThicknessMissing));
        _grid.Columns.Add(Text(SorterTexts.ColMaterial, nameof(SorterPartRow.MaterialText), 110));
        _grid.Columns.Add(Text(SorterTexts.ColSize, nameof(SorterPartRow.SizeText), 96, right: true));
        _grid.Columns.Add(Text(SorterTexts.ColEntities, nameof(SorterPartRow.Entities), 60, right: true));
        var pick = new FrameworkElementFactory(typeof(Button));
        pick.SetValue(ContentControl.ContentProperty, T(SorterTexts.PickButton));
        pick.SetValue(PaddingProperty, new Thickness(6, 1, 6, 1));
        pick.SetValue(MarginProperty, new Thickness(2));
        pick.SetBinding(VisibilityProperty, new Binding(nameof(SorterPartRow.CanPick)) { Converter = new BooleanToVisibilityConverter() });
        pick.AddHandler(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, new RoutedEventHandler(async (s, _) =>
        {
            if ((s as FrameworkElement)?.DataContext is SorterPartRow row) { _grid.SelectedItem = row; await PickAsync(row); }
        }));
        _grid.Columns.Add(new DataGridTemplateColumn { Header = T(SorterTexts.ColContour), Width = 118, MinWidth = 118, CellTemplate = new DataTemplate { VisualTree = pick } });
        var status = Text(SorterTexts.ColStatus, nameof(SorterPartRow.StatusText), 200, star: 3, wrap: true);
        var statusStyle = new System.Windows.Style(typeof(TextBlock), status.ElementStyle);
        statusStyle.Setters.Add(new Setter(TextBlock.ForegroundProperty, new DynamicResourceExtension("Theme.Foreground.16A34A")));
        var error = new DataTrigger { Binding = new Binding(nameof(SorterPartRow.Kind)), Value = "error" };
        error.Setters.Add(ThemeInk.Setter(TextBlock.ForegroundProperty, "Theme.Named.DangerBrush"));
        statusStyle.Triggers.Add(error);
        status.ElementStyle = statusStyle;
        _grid.Columns.Add(status);

        var rowStyle = new System.Windows.Style(typeof(DataGridRow), TryFindResource(typeof(DataGridRow)) as System.Windows.Style);   // teema rea stiil alles
        var inactive = new DataTrigger { Binding = new Binding(nameof(SorterPartRow.CanSelect)), Value = false };
        inactive.Setters.Add(new Setter(Control.ForegroundProperty, new DynamicResourceExtension("Theme.Foreground.64748B")));
        rowStyle.Triggers.Add(inactive);
        _grid.RowStyle = rowStyle;
    }

    /// <summary>Muudetav lahter (TextBox). <paramref name="errorPath"/>: punane raam ja vihje, kui rea omadus pole null. <paramref name="missingPath"/>:
    /// puuduv väärtus (kogus, paksus) – punane taust ja raam ning vihje <paramref name="missingTip"/>, kui rea omadus on true (Jüri vastus 11: puuduv on punane).</summary>
    private DataGridTemplateColumn Edit(string header, string path, double width, TextAlignment alignment, string? errorPath, string? missingPath = null, string? missingTip = null,
        string enabledPath = nameof(SorterPartRow.CanSelect))
    {
        var box = new FrameworkElementFactory(typeof(TextBox));
        box.SetBinding(TextBox.TextProperty, new Binding(path) { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
        box.SetBinding(IsEnabledProperty, new Binding(enabledPath));
        box.SetValue(HeightProperty, 24.0);
        box.SetValue(TextBox.VerticalContentAlignmentProperty, VerticalAlignment.Center);
        box.SetValue(TextBox.TextAlignmentProperty, alignment);
        var style = new System.Windows.Style(typeof(TextBox), TryFindResource(typeof(TextBox)) as System.Windows.Style);   // teema tekstivälja stiil alles (tume režiim)
        if (errorPath != null)
        {
            var bad = new DataTrigger { Binding = new Binding(errorPath) { Converter = NotNull.Instance }, Value = true };
            bad.Setters.Add(ThemeInk.Setter(Control.BorderBrushProperty, "Theme.Named.DangerBrush"));
            bad.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(2)));
            bad.Setters.Add(new Setter(ToolTipProperty, new Binding(errorPath)));
            style.Triggers.Add(bad);
        }
        if (missingPath != null)
        {
            var none = new DataTrigger { Binding = new Binding(missingPath), Value = true };
            // Jüri 03.11: punane taust teema võtmest koos oma tekstivärviga – enne hele roosa taust tumeda teema heleda tekstiga (valge roosal).
            none.Setters.Add(ThemeInk.Setter(Control.BackgroundProperty, "Theme.Named.DangerBgBrush"));
            none.Setters.Add(ThemeInk.Setter(Control.ForegroundProperty, "Theme.Named.TextBrush"));
            none.Setters.Add(ThemeInk.Setter(Control.BorderBrushProperty, "Theme.Named.DangerBrush"));
            none.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(2)));
            if (missingTip != null) none.Setters.Add(new Setter(ToolTipProperty, T(missingTip)));
            style.Triggers.Add(none);
        }
        box.SetValue(StyleProperty, style);
        return new DataGridTemplateColumn { Header = T(header), Width = new DataGridLength(width), MinWidth = width, CellTemplate = new DataTemplate { VisualTree = box } };
    }

    private DataGridTextColumn Text(string header, string path, double minWidth, double star = 0, bool right = false, bool wrap = false)
    {
        var element = new System.Windows.Style(typeof(TextBlock));
        element.Setters.Add(new Setter(VerticalAlignmentProperty, VerticalAlignment.Center));
        element.Setters.Add(new Setter(TextBlock.TextTrimmingProperty, wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis));
        if (wrap) element.Setters.Add(new Setter(TextBlock.TextWrappingProperty, TextWrapping.Wrap));
        if (right) element.Setters.Add(new Setter(TextBlock.TextAlignmentProperty, TextAlignment.Right));
        element.Setters.Add(new Setter(ToolTipProperty, new Binding(path)));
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
        if (!InputFeedback.Integer(_multiplier, out int n, T(SorterTexts.MultiplierLabel), v => v >= 1)) { UpdateSummary(); return; }
        foreach (var row in _rows) row.ApplyMultiplier(n);   // operaatori sisestatud kogused jäävad alles
        UpdateSummary();
    }

    private void UpdateSummary()
    {
        SorterNaming.Validate(_rows);
        var selected = _rows.Where(r => r.IsSelected).ToList();
        int ready = _rows.Count(r => r.Ready), bad = _rows.Count(r => !r.Ready);
        _summary.Text = SorterTexts.Fmt(SorterTexts.SummaryLine, _rows.Count, ready, bad, selected.Count);
        _thicknesses.Text = ThicknessSummary(selected);
        string? blocker = Blocker();
        _blocker.Text = blocker ?? "";
        _blocker.Visibility = blocker == null ? Visibility.Collapsed : Visibility.Visible;
        _add.IsEnabled = _addNest.IsEnabled = blocker == null;
    }

    /// <summary>Miks lisada ei saa (punane rida nuppude kohal ja teade); null = märgitud read on korras. Nimed peavad olema kontrollitud
    /// (<see cref="SorterNaming.Validate"/>).</summary>
    private string? Blocker()
    {
        var selected = _rows.Where(r => r.IsSelected).ToList();
        if (selected.Count == 0) return T(SorterTexts.NothingSelected);
        if (selected.Any(r => r.NameError != null)) return T(SorterTexts.FixNames);
        var quantity = selected.Where(r => r.QuantityMissing).ToList();
        if (quantity.Count > 0) return SorterTexts.Fmt(SorterTexts.QuantityMissingReason, quantity.Count, quantity[0].Name);
        var thickness = selected.Where(r => !r.TryThickness(out _)).ToList();
        if (thickness.Count > 0) return SorterTexts.Fmt(SorterTexts.ThicknessInvalidReason, thickness.Count, thickness[0].Name);
        return null;
    }

    /// <summary>„5 mm × 37, 8 mm × 43, paksuseta 2” märgitud ridadest.</summary>
    public static string ThicknessSummary(IEnumerable<SorterPartRow> selected)
    {
        var list = selected.ToList();
        var groups = list.Where(r => r.TryThickness(out var t) && t != null).GroupBy(r => { r.TryThickness(out var t); return t!.Value; }).OrderBy(g => g.Key)
            .Select(g => $"{g.Key.ToString("0.##", CultureInfo.InvariantCulture)} mm × {g.Count()}").ToList();
        int none = list.Count(r => r.ThicknessMissing);
        if (none > 0) groups.Add(SorterTexts.Fmt(SorterTexts.NoThicknessCount, none));
        return SorterTexts.Fmt(SorterTexts.ThicknessSummary, groups.Count == 0 ? "–" : string.Join(", ", groups));
    }

    /// <summary>Kontrollib märgitud read; null = korras (dialoog võib sulguda), muidu teade.</summary>
    public string? Confirm()
    {
        SorterNaming.Validate(_rows);
        return Blocker();
    }

    /// <summary>Testid ja leht: valik ilma aknata (<see cref="Confirm"/> peab olema null).</summary>
    public bool Choose(SorterDialogChoice choice)
    {
        if (choice is SorterDialogChoice.Add or SorterDialogChoice.AddAndNest && Confirm() != null) return false;
        Choice = choice;
        return true;
    }

    private void Accept(SorterDialogChoice choice)
    {
        string? problem = Confirm();
        if (problem != null)
        {
            MessageBox.Show(this, problem, T(SorterTexts.DialogTitle), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        Choice = choice;
        DialogResult = true;
    }

    private sealed class NotNull : IValueConverter
    {
        public static readonly NotNull Instance = new();
        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value != null;
        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
    }
}
