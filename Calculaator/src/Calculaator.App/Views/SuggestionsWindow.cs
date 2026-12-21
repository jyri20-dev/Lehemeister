using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.Infrastructure.Feedback;
using FinestSteelCalculator.Infrastructure.Persistence;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;

using MessageBox = FinestSteelCalculator.App.Wpf.Services.LocalizedMessageBox;

namespace FinestSteelCalculator.App.Wpf.Views;

/// <summary>
/// Jüri 28.10: „Ettepanekud ja soovid” (Abi → Ettepanekud ja soovid…, Seaded → Kasutusandmed). Kõigi kasutajate ettepanekud serverist
/// (GET api/v1/suggestions) filtrite, hääletuse ja administraatori vastusega; uus ettepanek (pealkiri, kategooria, kirjeldus – leht ja
/// programmi versioon lisatakse ise); oma ettepaneku muutmine ja kustutamine, kuni staatus on „Uus”. Ilma serverita või kui server pole
/// kättesaadav, salvestatakse uus ettepanek selles arvutis („saatmata”, <see cref="SuggestionOutbox"/>) ja saadetakse hiljem (akna avamisel
/// ja kasutusandmete saatmise ajal). Konstruktor võrku ega faile ei kasuta (Ui.Smoke) – loend laaditakse akna avamisel.
/// </summary>
public sealed class SuggestionsWindow : Window
{
    private static SuggestionsWindow? _open;

    /// <summary>Avab akna (mitte-modaalne, üks korraga – teine kutse toob olemasoleva ette).</summary>
    public static void ShowFor(Window? owner)
    {
        if (_open != null) { _open.Activate(); return; }
        var window = new SuggestionsWindow();
        if (owner != null && owner.IsLoaded) window.Owner = owner;
        _open = window;
        window.Closed += (_, _) => _open = null;
        window.Show();
    }

    /// <summary>Tabeli rida (serveri ettepanek või saatmata kohalik).</summary>
    public sealed class Row
    {
        public SharedSuggestion S { get; init; } = new();
        public bool Pending { get; init; }
        public bool Mine { get; init; }
        public string NumberText => Pending ? L("saatmata", "not sent") : $"#{S.Number}";
        public string Title => S.Title;
        public string CategoryText => SuggestionCodes.CategoryLabel(S.Category, English);
        public string StatusText => SuggestionCodes.StatusLabel(S.Status, English);
        public int Votes => S.Votes;
        public string Author => S.Author;
        public string Date => S.CreatedAt == default ? "" : S.CreatedAt.ToLocalTime().ToString("dd.MM.yyyy");
        public string Reply => string.IsNullOrWhiteSpace(S.AdminReply) ? "" : OneLine(S.AdminReply!, 80);
        public string VoteText => (S.VotedByMe ? "✓ " : "▲ ") + S.Votes;
        public string VoteTip => S.VotedByMe ? L("Võta hääl tagasi", "Withdraw the vote") : L("Hääleta selle poolt", "Vote for this");
        public bool CanVote => !Pending;
        public string Search => string.Join(" ", NumberText, S.Title, S.Text, S.Author, CategoryText, StatusText, S.AdminReply ?? "").ToLowerInvariant();
    }

    private static bool English => SharedState.Settings?.Language == "en";
    private static string L(string et, string en) => English ? en : et;
    private static string OneLine(string text, int max)
    {
        string line = string.Join(" ", text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)).Trim();
        return line.Length > max ? line[..max] + "…" : line;
    }

    private readonly ComboBox _statusFilter = new() { Width = 150, Height = 28, Name = "CbSuggestionStatus" };
    private readonly CheckBox _mineOnly = new() { Name = "ChkSuggestionMine", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 12, 0) };
    private readonly TextBox _search = new() { Height = 28, VerticalContentAlignment = VerticalAlignment.Center, Name = "TxtSuggestionSearch" };
    private readonly DataGrid _grid = new()
    {
        Name = "SuggestionsGrid", AutoGenerateColumns = false, IsReadOnly = true, CanUserAddRows = false, HeadersVisibility = DataGridHeadersVisibility.Column,
        SelectionMode = DataGridSelectionMode.Single, SelectionUnit = DataGridSelectionUnit.FullRow,
    };
    private readonly TextBlock _detailTitle = new() { FontSize = 14, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _detailMeta = new() { FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 6) };
    private readonly TextBox _detailText = new()
    {
        IsReadOnly = true, TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MinHeight = 70,
        BorderThickness = new Thickness(1), Padding = new Thickness(6, 4, 6, 4),
    };
    private readonly Border _replyBox = new() { CornerRadius = new CornerRadius(5), Padding = new Thickness(10, 6, 10, 6), Margin = new Thickness(0, 6, 0, 0), BorderThickness = new Thickness(1) };
    private readonly TextBlock _replyHeader = new() { FontSize = 11, FontWeight = FontWeights.Bold };
    private readonly TextBlock _replyText = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12.5, Margin = new Thickness(0, 2, 0, 0) };
    private readonly Button _vote, _edit, _delete, _new, _refresh, _close;
    private readonly TextBlock _status = new() { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, FontSize = 11.5 };

    private SharedProjectsClient? _client;
    private string _clientError = "";
    private bool _clientTried;
    private string _user = Environment.UserName;
    private List<SharedSuggestion> _server = new();
    private List<Row> _rows = new();
    private bool _busy;

    public SuggestionsWindow()
    {
        Title = L("Ettepanekud ja soovid", "Suggestions and wishes");
        Width = 1040;
        Height = 680;
        MinWidth = 720;
        MinHeight = 440;
        ShowInTaskbar = true;
        ResizeMode = ResizeMode.CanResizeWithGrip;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "Theme.Named.BgBrush");
        SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "Theme.Named.TextBrush");

        var root = new DockPanel { Margin = new Thickness(16) };

        // ── sissejuhatus ja filtrid ──
        var intro = new TextBlock
        {
            Text = L("Kirjuta siia, mida programmis muuta või lisada või millise vea leidsid. Kõik kasutajad näevad ettepanekuid ja saavad hääletada; administraator vastab ja märgib staatuse.",
                "Write here what should be changed or added in the program, or which bug you found. All users see the suggestions and can vote; the administrator replies and sets the status."),
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10),
        };
        intro.SetResourceReference(TextBlock.ForegroundProperty, "Theme.Named.Text2Brush");
        DockPanel.SetDock(intro, Dock.Top);
        root.Children.Add(intro);

        var filters = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        _new = MakeButton("BtnSuggestionNew", L("Uus ettepanek…", "New suggestion…"), "PrimaryButtonStyle");
        _refresh = MakeButton("BtnSuggestionRefresh", L("Värskenda", "Refresh"), "GhostButtonStyle");
        var right = new StackPanel { Orientation = Orientation.Horizontal };
        right.Children.Add(_refresh);
        right.Children.Add(_new);
        DockPanel.SetDock(right, Dock.Right);
        filters.Children.Add(right);
        var statusLabel = Muted(L("Staatus:", "Status:"));
        statusLabel.Margin = new Thickness(0, 0, 8, 0);
        DockPanel.SetDock(statusLabel, Dock.Left);
        filters.Children.Add(statusLabel);
        _statusFilter.Items.Add(new ComboBoxItem { Content = L("Kõik", "All"), Tag = "" });
        _statusFilter.Items.Add(new ComboBoxItem { Content = L("Lahtised", "Open"), Tag = "open" });
        foreach (var code in SuggestionCodes.Statuses)
            _statusFilter.Items.Add(new ComboBoxItem { Content = SuggestionCodes.StatusLabel(code, English), Tag = code });
        _statusFilter.SelectedIndex = 0;
        DockPanel.SetDock(_statusFilter, Dock.Left);
        filters.Children.Add(_statusFilter);
        _mineOnly.Content = L("Ainult minu", "Only mine");
        DockPanel.SetDock(_mineOnly, Dock.Left);
        filters.Children.Add(_mineOnly);
        var searchLabel = Muted(L("Otsi:", "Search:"));
        searchLabel.Margin = new Thickness(0, 0, 8, 0);
        DockPanel.SetDock(searchLabel, Dock.Left);
        filters.Children.Add(searchLabel);
        _search.Margin = new Thickness(0, 0, 12, 0);
        _search.ToolTip = L("Pealkiri, kirjeldus, autor või vastus; mitu sõna = kõik peavad sobima", "Title, description, author or reply; several words = all must match");
        filters.Children.Add(_search);
        DockPanel.SetDock(filters, Dock.Top);
        root.Children.Add(filters);

        // ── olek ja sulgemine ──
        var bottom = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        _close = MakeButton("BtnSuggestionClose", L("Sulge", "Close"), "GhostButtonStyle");
        _close.IsCancel = true;
        DockPanel.SetDock(_close, Dock.Right);
        bottom.Children.Add(_close);
        _status.SetResourceReference(TextBlock.ForegroundProperty, "Theme.Named.MutedBrush");
        bottom.Children.Add(_status);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(bottom);

        // ── tabel ja üksikasjad ──
        var center = new Grid();
        center.RowDefinitions.Add(new RowDefinition { Height = new GridLength(3, GridUnitType.Star), MinHeight = 120 });
        center.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        center.RowDefinitions.Add(new RowDefinition { Height = new GridLength(2, GridUnitType.Star), MinHeight = 150 });
        BuildGrid();
        Grid.SetRow(_grid, 0);
        center.Children.Add(_grid);
        var splitter = new GridSplitter { Height = 6, HorizontalAlignment = HorizontalAlignment.Stretch, Background = System.Windows.Media.Brushes.Transparent, ResizeDirection = GridResizeDirection.Rows };
        Grid.SetRow(splitter, 1);
        center.Children.Add(splitter);
        var detail = BuildDetail(out _vote, out _edit, out _delete);
        Grid.SetRow(detail, 2);
        center.Children.Add(detail);
        root.Children.Add(center);

        Content = root;

        _statusFilter.SelectionChanged += (_, _) => ApplyFilter();
        _mineOnly.Checked += (_, _) => ApplyFilter();
        _mineOnly.Unchecked += (_, _) => ApplyFilter();
        _search.TextChanged += (_, _) => ApplyFilter();
        _grid.SelectionChanged += (_, _) => ShowDetail();
        _new.Click += async (_, _) => await NewAsync();
        _refresh.Click += async (_, _) => await LoadAsync();
        _close.Click += (_, _) => Close();
        _vote.Click += async (_, _) => { if (_grid.SelectedItem is Row row) await VoteAsync(row); };
        _edit.Click += async (_, _) => { if (_grid.SelectedItem is Row row) await EditAsync(row); };
        _delete.Click += async (_, _) => { if (_grid.SelectedItem is Row row) await DeleteAsync(row); };
        Loaded += async (_, _) => { _search.Focus(); await LoadAsync(); };
        Closed += (_, _) => { _client?.Dispose(); _client = null; };
        ShowDetail();
    }

    private Button MakeButton(string name, string text, string style)
    {
        var b = new Button { Name = name, Content = text, MinWidth = 90, Height = 30, Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(12, 0, 12, 0) };
        b.SetResourceReference(StyleProperty, style);
        return b;
    }

    private static TextBlock Muted(string text)
    {
        var t = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center };
        t.SetResourceReference(TextBlock.ForegroundProperty, "Theme.Named.MutedBrush");
        return t;
    }

    private void BuildGrid()
    {
        DataGridTextColumn Text(string header, string path, DataGridLength width)
            => new() { Header = header, Binding = new Binding(path), Width = width };
        _grid.Columns.Add(Text("#", nameof(Row.NumberText), 70));
        _grid.Columns.Add(Text(L("Pealkiri", "Title"), nameof(Row.Title), new DataGridLength(2.4, DataGridLengthUnitType.Star)));
        _grid.Columns.Add(Text(L("Kategooria", "Category"), nameof(Row.CategoryText), 120));
        _grid.Columns.Add(Text(L("Staatus", "Status"), nameof(Row.StatusText), 90));
        // Hääletamise nupp igal real (saatmata ettepanekul ei saa veel hääletada).
        var voteFactory = new FrameworkElementFactory(typeof(Button));
        voteFactory.SetBinding(ContentControl.ContentProperty, new Binding(nameof(Row.VoteText)));
        voteFactory.SetBinding(FrameworkElement.ToolTipProperty, new Binding(nameof(Row.VoteTip)));
        voteFactory.SetBinding(UIElement.IsEnabledProperty, new Binding(nameof(Row.CanVote)));
        voteFactory.SetValue(FrameworkElement.MinWidthProperty, 54.0);
        voteFactory.SetValue(FrameworkElement.HeightProperty, 22.0);
        voteFactory.SetValue(Control.PaddingProperty, new Thickness(6, 0, 6, 0));
        voteFactory.SetResourceReference(FrameworkElement.StyleProperty, "GhostButtonStyle");
        voteFactory.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(async (sender, e) =>
        {
            e.Handled = true;
            if ((sender as FrameworkElement)?.DataContext is not Row row) return;
            // Andmemalli nupul pole x:Name-i (klõpsu käsitleja jätab malli sisemuse vahele): toiming nimetatakse siin.
            UsageTelemetry.Action("BtnSuggestionVoteRow");
            _grid.SelectedItem = row;
            await VoteAsync(row);
        }));
        _grid.Columns.Add(new DataGridTemplateColumn
        {
            Header = L("Hääled", "Votes"), Width = 80, SortMemberPath = nameof(Row.Votes),
            CellTemplate = new DataTemplate { VisualTree = voteFactory },
        });
        _grid.Columns.Add(Text(L("Autor", "Author"), nameof(Row.Author), 100));
        _grid.Columns.Add(Text(L("Kuupäev", "Date"), nameof(Row.Date), 90));
        _grid.Columns.Add(Text(L("Vastus", "Reply"), nameof(Row.Reply), new DataGridLength(1.6, DataGridLengthUnitType.Star)));
        // Saatmata read kaldkirjas ja hoiatusvärviga (teema võti).
        var rowStyle = new Style(typeof(DataGridRow), Application.Current?.TryFindResource(typeof(DataGridRow)) as Style);
        var pendingTrigger = new DataTrigger { Binding = new Binding(nameof(Row.Pending)), Value = true };
        pendingTrigger.Setters.Add(new Setter(Control.FontStyleProperty, FontStyles.Italic));
        pendingTrigger.Setters.Add(new Setter(Control.ForegroundProperty, new DynamicResourceExtension("Theme.Named.WarningBrush")));
        rowStyle.Triggers.Add(pendingTrigger);
        _grid.RowStyle = rowStyle;
        _grid.MouseDoubleClick += async (_, e) =>
        {
            if (e.OriginalSource is DependencyObject source && ItemsControl.ContainerFromElement(_grid, source) is DataGridRow
                && _grid.SelectedItem is Row row && CanEdit(row)) await EditAsync(row);
        };
    }

    private Border BuildDetail(out Button vote, out Button edit, out Button delete)
    {
        var panel = new DockPanel();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        vote = MakeButton("BtnSuggestionVote", L("Hääleta", "Vote"), "GhostButtonStyle");
        vote.Margin = new Thickness(0, 0, 8, 0);
        edit = MakeButton("BtnSuggestionEdit", L("Muuda…", "Edit…"), "GhostButtonStyle");
        edit.Margin = new Thickness(0, 0, 8, 0);
        delete = MakeButton("BtnSuggestionDelete", L("Kustuta", "Delete"), "GhostButtonStyle");
        delete.Margin = new Thickness(0, 0, 8, 0);
        buttons.Children.Add(vote);
        buttons.Children.Add(edit);
        buttons.Children.Add(delete);
        DockPanel.SetDock(buttons, Dock.Bottom);
        panel.Children.Add(buttons);

        var head = new StackPanel();
        head.Children.Add(_detailTitle);
        _detailMeta.SetResourceReference(TextBlock.ForegroundProperty, "Theme.Named.MutedBrush");
        head.Children.Add(_detailMeta);
        DockPanel.SetDock(head, Dock.Top);
        panel.Children.Add(head);

        var replyPanel = new StackPanel();
        _replyHeader.SetResourceReference(TextBlock.ForegroundProperty, "Theme.Named.AccentBrush");
        replyPanel.Children.Add(_replyHeader);
        replyPanel.Children.Add(_replyText);
        _replyBox.Child = replyPanel;
        _replyBox.SetResourceReference(Border.BackgroundProperty, "Theme.Named.AccentLightBrush");
        _replyBox.SetResourceReference(Border.BorderBrushProperty, "Theme.Named.BorderBrush");
        DockPanel.SetDock(_replyBox, Dock.Bottom);
        panel.Children.Add(_replyBox);

        _detailText.SetResourceReference(Control.BackgroundProperty, "Theme.Named.PanelBrush");
        _detailText.SetResourceReference(Control.ForegroundProperty, "Theme.Named.TextBrush");
        _detailText.SetResourceReference(Control.BorderBrushProperty, "Theme.Named.BorderBrush");
        panel.Children.Add(_detailText);

        var card = new Border { Child = panel, Padding = new Thickness(12, 10, 12, 10), CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1) };
        card.SetResourceReference(Border.BackgroundProperty, "Theme.Named.Panel2Brush");
        card.SetResourceReference(Border.BorderBrushProperty, "Theme.Named.BorderBrush");
        return card;
    }

    // ── Andmed ───────────────────────────────────────────────────────────────

    private void SetStatus(string text, StatusKind kind = StatusKind.Info)
    {
        _status.Text = text;
        StatusBrush.Apply(_status, kind);
    }

    private bool CanEdit(Row row) => row.Pending || row.S.CanAuthorEdit(_user);

    /// <summary>Saatmata ettepanekud serverisse, siis serveri loend; ilma serverita ainult saatmata (kohalikud) ettepanekud.</summary>
    private async Task LoadAsync()
    {
        if (_busy) return;
        _busy = true;
        _refresh.IsEnabled = false;
        SetStatus(L("Laen ettepanekuid…", "Loading suggestions…"));
        string message = "";
        var kind = StatusKind.Info;
        try
        {
            if (!_clientTried)
            {
                _clientTried = true;
                try { _client = SharedProjectsClient.FromUserConfig(out _clientError); }
                catch (Exception ex) { _client = null; _clientError = ex.Message; }
                if (_client != null) _user = _client.User;
            }
            if (_client == null)
            {
                _server = new();
                message = L("Serveriühendus pole seadistatud – uued ettepanekud salvestatakse selles arvutis („saatmata”) ja saadetakse, kui server on seadistatud. ",
                    "The server connection is not set up – new suggestions are saved on this computer („not sent”) and sent once the server is set up. ") + _clientError;
                kind = StatusKind.Warn;
            }
            else
            {
                try
                {
                    var outbox = await UsageTelemetry.Outbox.SendPendingAsync(_client);
                    if (outbox.Sent > 0) message += L($"Saatmata ettepanekud saadetud: {outbox.Sent}. ", $"Unsent suggestions sent: {outbox.Sent}. ");
                    if (outbox.Dropped.Count > 0)
                    {
                        message += L("Server ei võtnud vastu: ", "The server refused: ") + string.Join("; ", outbox.Dropped) + " ";
                        kind = StatusKind.Warn;
                    }
                    _server = await _client.ListSuggestionsAsync();
                    message += L($"{_server.Count} ettepanekut serveris.", $"{_server.Count} suggestions on the server.");
                }
                catch (SharedProjectsException ex)
                {
                    message += ex.Message + " " + L("Saatmata ettepanekud on näha ja saadetakse hiljem.", "Unsent suggestions are shown and sent later.");
                    kind = StatusKind.Error;
                    AppLogger.Log("Ettepanekud", "Loendi laadimine ebaõnnestus: " + ex.Message);
                }
            }
        }
        finally
        {
            _busy = false;
            _refresh.IsEnabled = true;
        }
        Rebuild();
        int pending = _rows.Count(r => r.Pending);
        if (pending > 0) message += " " + L($"Saatmata: {pending}.", $"Not sent: {pending}.");
        SetStatus(message.Trim(), kind);
    }

    /// <summary>Read: saatmata (kohalikud) ees, siis serveri järjekord (lahtised, hääled, uuemad).</summary>
    private void Rebuild(string? selectId = null)
    {
        selectId ??= (_grid.SelectedItem as Row)?.S.Id;
        var serverIds = new HashSet<string>(_server.Select(s => s.Id), StringComparer.OrdinalIgnoreCase);
        var pending = UsageTelemetry.Outbox.Load().Where(p => !serverIds.Contains(p.Id)).OrderByDescending(p => p.CreatedAt)
            .Select(p => new Row { S = p.ToSuggestion(_user), Pending = true, Mine = true });
        _rows = pending.Concat(_server.Select(s => new Row { S = s, Mine = string.Equals(s.Author, _user, StringComparison.OrdinalIgnoreCase) })).ToList();
        ApplyFilter(selectId);
    }

    private void ApplyFilter(string? selectId = null)
    {
        selectId ??= (_grid.SelectedItem as Row)?.S.Id;
        string status = (_statusFilter.SelectedItem as ComboBoxItem)?.Tag as string ?? "";
        bool mine = _mineOnly.IsChecked == true;
        var words = (_search.Text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(w => w.ToLowerInvariant()).ToArray();
        var keep = _rows.Where(r =>
            (status.Length == 0 || (status == "open" ? r.S.IsOpen : r.S.Status == status))
            && (!mine || r.Mine)
            && words.All(w => r.Search.Contains(w, StringComparison.Ordinal))).ToList();
        _grid.ItemsSource = keep;
        _grid.SelectedItem = keep.FirstOrDefault(r => string.Equals(r.S.Id, selectId, StringComparison.OrdinalIgnoreCase)) ?? keep.FirstOrDefault();
        if (_grid.SelectedItem != null) _grid.ScrollIntoView(_grid.SelectedItem);
        ShowDetail();
    }

    private void ShowDetail()
    {
        if (_grid.SelectedItem is not Row row)
        {
            _detailTitle.Text = L("Vali ettepanek loendist või kirjuta uus.", "Select a suggestion from the list or write a new one.");
            _detailMeta.Text = "";
            _detailText.Text = "";
            _replyBox.Visibility = Visibility.Collapsed;
            _vote.IsEnabled = _edit.IsEnabled = _delete.IsEnabled = false;
            return;
        }
        var s = row.S;
        _detailTitle.Text = (row.Pending ? "" : $"#{s.Number}  ") + s.Title;
        var meta = new List<string> { row.CategoryText, row.StatusText, s.Author, row.Date };
        if (!string.IsNullOrWhiteSpace(s.Page)) meta.Add(L("leht ", "page ") + s.Page);
        if (!string.IsNullOrWhiteSpace(s.AppVersion)) meta.Add("v" + s.AppVersion);
        meta.Add(L($"hääli {s.Votes}", $"{s.Votes} votes"));
        if (row.Pending) meta.Add(L("saatmata – saadetakse, kui server on kättesaadav", "not sent – sent when the server is available"));
        _detailMeta.Text = string.Join(" · ", meta.Where(m => !string.IsNullOrWhiteSpace(m)));
        _detailText.Text = s.Text;
        bool hasReply = !string.IsNullOrWhiteSpace(s.AdminReply);
        _replyBox.Visibility = hasReply ? Visibility.Visible : Visibility.Collapsed;
        _replyHeader.Text = L("VASTUS", "REPLY") + (string.IsNullOrWhiteSpace(s.RepliedBy) ? "" : " – " + s.RepliedBy)
            + (s.RepliedAt is { } at ? " · " + at.ToLocalTime().ToString("dd.MM.yyyy HH:mm") : "");
        _replyText.Text = s.AdminReply ?? "";
        _vote.Content = s.VotedByMe ? L("Võta hääl tagasi", "Withdraw vote") : L("Hääleta", "Vote");
        _vote.IsEnabled = !row.Pending && _client != null && !_busy;
        _edit.IsEnabled = _delete.IsEnabled = CanEdit(row) && !_busy;
        _edit.ToolTip = _delete.ToolTip = CanEdit(row) ? null
            : L("Muuta ja kustutada saab ainult oma ettepanekut, kuni staatus on „Uus”.", "Only your own suggestion can be edited or deleted while its status is „New”.");
    }

    // ── Toimingud ────────────────────────────────────────────────────────────

    private async Task NewAsync()
    {
        var form = SuggestionForm.Ask(this, L("Uus ettepanek", "New suggestion"), "", SuggestionCodes.CategoryFeature, "");
        if (form == null) return;
        string id = Guid.NewGuid().ToString();
        string? page = UsageTelemetry.CurrentPage;
        var create = new SuggestionCreate(id, form.Title, form.Text, form.Category, page, UsageTelemetry.AppVersion);
        if (_client != null)
        {
            try
            {
                SetStatus(L("Salvestan…", "Saving…"));
                var saved = await _client.CreateSuggestionAsync(create);
                _server.Insert(0, saved);
                Rebuild(saved.Id);
                SetStatus(L($"Ettepanek #{saved.Number} on salvestatud. Aitäh!", $"Suggestion #{saved.Number} was saved. Thank you!"), StatusKind.Ok);
                return;
            }
            catch (SharedProjectsException ex) when (ex.StatusCode == null && ex.InnerException != null)
            {
                AppLogger.Log("Ettepanekud", "Server pole kättesaadav, ettepanek jääb saatmata: " + ex.Message);
            }
            catch (SharedProjectsException ex)
            {
                SetStatus(ex.Message, StatusKind.Error);
                MessageBox.Show(this, ex.Message, Title, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
        }
        var pending = new PendingSuggestion
        {
            Id = id, Title = form.Title, Text = form.Text, Category = form.Category, Page = page, AppVersion = UsageTelemetry.AppVersion,
            CreatedAt = DateTimeOffset.UtcNow,
        };
        if (!UsageTelemetry.Outbox.Save(pending, out string? error))
        {
            SetStatus(L("Ettepanekut ei saanud selles arvutis salvestada: ", "Could not save the suggestion on this computer: ") + error, StatusKind.Error);
            return;
        }
        Rebuild(id);
        SetStatus(L("Server pole kättesaadav – ettepanek salvestati selles arvutis ja saadetakse automaatselt hiljem.",
            "The server is not available – the suggestion was saved on this computer and is sent automatically later."), StatusKind.Warn);
    }

    private async Task EditAsync(Row row)
    {
        if (!CanEdit(row)) return;
        var form = SuggestionForm.Ask(this, L("Muuda ettepanekut", "Edit suggestion"), row.S.Title, row.S.Category, row.S.Text);
        if (form == null) return;
        if (row.Pending)
        {
            var item = UsageTelemetry.Outbox.Load().FirstOrDefault(p => string.Equals(p.Id, row.S.Id, StringComparison.OrdinalIgnoreCase));
            if (item == null) { Rebuild(); return; }
            item.Title = form.Title; item.Text = form.Text; item.Category = form.Category;
            if (!UsageTelemetry.Outbox.Save(item, out string? error)) { SetStatus(error ?? "", StatusKind.Error); return; }
            Rebuild(item.Id);
            SetStatus(L("Saatmata ettepanek muudetud.", "Unsent suggestion changed."), StatusKind.Ok);
            return;
        }
        if (_client == null) return;
        try
        {
            var updated = await _client.UpdateSuggestionAsync(row.S.Id, new SuggestionUpdate(form.Title, form.Text, form.Category));
            Replace(updated);
            SetStatus(L($"Ettepanek #{updated.Number} muudetud.", $"Suggestion #{updated.Number} changed."), StatusKind.Ok);
        }
        catch (SharedProjectsException ex) { SetStatus(ex.Message, StatusKind.Error); }
    }

    private async Task DeleteAsync(Row row)
    {
        if (!CanEdit(row)) return;
        if (MessageBox.Show(this, L($"Kas kustutad ettepaneku „{row.S.Title}”?", $"Delete the suggestion „{row.S.Title}”?"), Title,
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        if (row.Pending)
        {
            UsageTelemetry.Outbox.Remove(row.S.Id, out _);
            Rebuild();
            SetStatus(L("Saatmata ettepanek kustutatud.", "Unsent suggestion deleted."), StatusKind.Ok);
            return;
        }
        if (_client == null) return;
        try
        {
            await _client.DeleteSuggestionAsync(row.S.Id);
            _server.RemoveAll(s => s.Id == row.S.Id);
            Rebuild();
            SetStatus(L("Ettepanek kustutatud.", "Suggestion deleted."), StatusKind.Ok);
        }
        catch (SharedProjectsException ex) { SetStatus(ex.Message, StatusKind.Error); }
    }

    private async Task VoteAsync(Row row)
    {
        if (row.Pending || _client == null || _busy) return;
        try
        {
            var result = await _client.VoteSuggestionAsync(row.S.Id, !row.S.VotedByMe);
            row.S.Votes = result.Votes;
            row.S.VotedByMe = result.VotedByMe;
            Rebuild(row.S.Id);
            SetStatus(result.VotedByMe ? L("Hääl antud.", "Vote given.") : L("Hääl tagasi võetud.", "Vote withdrawn."), StatusKind.Ok);
        }
        catch (SharedProjectsException ex) { SetStatus(ex.Message, StatusKind.Error); }
    }

    private void Replace(SharedSuggestion updated)
    {
        int index = _server.FindIndex(s => s.Id == updated.Id);
        if (index >= 0) _server[index] = updated; else _server.Insert(0, updated);
        Rebuild(updated.Id);
    }
}

/// <summary>Ettepaneku vorm (uus ja muutmine): pealkiri 3–120 märki, kategooria, kirjeldus kuni 4000 märki.</summary>
internal static class SuggestionForm
{
    public sealed record Result(string Title, string Category, string Text);

    public static Result? Ask(Window owner, string caption, string title, string category, string text)
    {
        bool english = SharedState.Settings?.Language == "en";
        string L(string et, string en) => english ? en : et;
        var win = DialogKit.NewWindow(owner, caption, 560);
        var root = new StackPanel { Margin = new Thickness(16) };
        root.Children.Add(DialogKit.Label(L("Pealkiri", "Title"), 0));
        var titleBox = new TextBox { Name = "TxtSuggestionTitle", Text = title, MaxLength = SuggestionCodes.TitleMax, Height = 28, VerticalContentAlignment = VerticalAlignment.Center };
        root.Children.Add(titleBox);
        root.Children.Add(DialogKit.Label(L("Kategooria", "Category")));
        var categoryBox = new ComboBox { Name = "CbSuggestionCategory", Height = 28 };
        foreach (var code in SuggestionCodes.Categories)
            categoryBox.Items.Add(new ComboBoxItem { Content = SuggestionCodes.CategoryLabel(code, english), Tag = code });
        categoryBox.SelectedItem = categoryBox.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == category) ?? categoryBox.Items[^1];
        root.Children.Add(categoryBox);
        root.Children.Add(DialogKit.Label(L("Kirjeldus (mida, kus ja miks – mida täpsem, seda parem)", "Description (what, where and why – the more precise, the better)")));
        var textBox = new TextBox
        {
            Name = "TxtSuggestionText", Text = text, MaxLength = SuggestionCodes.TextMax, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap,
            Height = 200, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        root.Children.Add(textBox);
        var hint = new TextBlock
        {
            Text = L($"Lisatakse automaatselt: leht ({UsageTelemetry.CurrentPage ?? "–"}) ja programmi versioon ({UsageTelemetry.AppVersion}). Ära kirjuta siia kliendi andmeid ega hindu.",
                $"Added automatically: the page ({UsageTelemetry.CurrentPage ?? "–"}) and the program version ({UsageTelemetry.AppVersion}). Do not write customer data or prices here."),
            TextWrapping = TextWrapping.Wrap, FontSize = 11, Margin = new Thickness(0, 6, 0, 0),
        };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "Theme.Named.MutedBrush");
        root.Children.Add(hint);
        var error = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0), Visibility = Visibility.Collapsed };
        error.SetResourceReference(TextBlock.ForegroundProperty, "Theme.Named.DangerBrush");
        root.Children.Add(error);
        root.Children.Add(DialogKit.Buttons(out var ok, out _, L("Salvesta", "Save")));
        ok.Name = "BtnSuggestionSave";
        ok.SetResourceReference(FrameworkElement.StyleProperty, "PrimaryButtonStyle");
        Result? result = null;
        ok.Click += (_, _) =>
        {
            if (SuggestionCodes.ValidateTitle(titleBox.Text, english) is { } problem)
            {
                error.Text = problem;
                error.Visibility = Visibility.Visible;
                titleBox.Focus();
                return;
            }
            result = new Result(titleBox.Text.Trim(), (categoryBox.SelectedItem as ComboBoxItem)?.Tag as string ?? SuggestionCodes.CategoryOther, textBox.Text.Trim());
            win.DialogResult = true;
        };
        win.Content = root;
        win.Loaded += (_, _) => { titleBox.Focus(); titleBox.SelectAll(); };
        return win.ShowDialog() == true ? result : null;
    }
}
