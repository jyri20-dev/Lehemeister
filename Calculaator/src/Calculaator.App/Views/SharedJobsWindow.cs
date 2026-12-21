using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.Infrastructure.Persistence;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;

using MessageBox = FinestSteelCalculator.App.Wpf.Services.LocalizedMessageBox;

namespace FinestSteelCalculator.App.Wpf.Views;

/// <summary>„Ühised tööd serveris” aken (Fail → Ctrl+Shift+O): serveri tööde loend filtriga, avamine (lukustatud töö ainult vaatamiseks)
/// ning väikesed abiaknad salvestamiseks (nimi, valik konflikti korral).</summary>
internal static class SharedJobsWindow
{
    public sealed record Pick(SharedProjectInfo Item, bool ReadOnly);

    private sealed class Row
    {
        public SharedProjectInfo Info { get; init; } = new();
        public string Name => Info.Name;
        public string Client => Info.Client;
        public string Summary => Info.Summary;
        public string Author => Info.Author;
        public string Modified { get; init; } = "";
        public string LockText { get; init; } = "";
        public bool LockedByOther { get; init; }
        public string Search { get; init; } = "";
    }

    private static string L(string et, string en) => DialogKit.L(et, en);

    /// <summary>Kohalik aeg („27.10.2026 14:05”).</summary>
    public static string LocalTime(DateTimeOffset time) => time == default ? "" : time.ToLocalTime().ToString("dd.MM.yyyy HH:mm");

    /// <summary>„Töö on lukus: jaan (PC-1) kuni 14:05.”</summary>
    public static string LockedMessage(SharedProjectInfo? info)
        => info?.Lock is { } l
            ? L($"Töö on lukus: {l.User} ({l.Machine}) kuni {l.Until.ToLocalTime():HH:mm}.", $"The job is locked: {l.User} ({l.Machine}) until {l.Until.ToLocalTime():HH:mm}.")
            : L("Töö on teise kasutaja lukus.", "The job is locked by another user.");

    public static Pick? Show(Window owner, SharedProjectsClient client, string? currentId)
    {
        var win = DialogKit.NewWindow(owner, L("Ühised tööd serveris", "Shared jobs on the server"), 940);
        win.SizeToContent = SizeToContent.Manual;
        win.Height = 560;
        win.MinWidth = 640;
        win.MinHeight = 360;
        var root = new DockPanel { Margin = new Thickness(16) };

        // ── filter ──
        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        var filterLabel = new TextBlock { Text = L("Otsi:", "Search:"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        filterLabel.SetResourceReference(TextBlock.ForegroundProperty, "Theme.Named.MutedBrush");
        DockPanel.SetDock(filterLabel, Dock.Left);
        top.Children.Add(filterLabel);
        var filter = new TextBox { Height = 28, VerticalContentAlignment = VerticalAlignment.Center,
            ToolTip = L("Nimi, klient, autor või sisu; mitu sõna = kõik peavad sobima", "Name, customer, author or content; several words = all must match") };
        top.Children.Add(filter);
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);

        // ── nupud ja olek ──
        var bottom = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        Button MakeButton(string text, string style)
        {
            var b = new Button { Content = text, MinWidth = 90, Height = 30, Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(12, 0, 12, 0) };
            b.SetResourceReference(FrameworkElement.StyleProperty, style);
            buttons.Children.Add(b);
            return b;
        }
        var open = MakeButton(L("Ava", "Open"), "PrimaryButtonStyle");
        open.IsDefault = true;
        var openReadOnly = MakeButton(L("Ava ainult vaatamiseks", "Open read-only"), "GhostButtonStyle");
        openReadOnly.ToolTip = L("Lukku ei võeta; serverisse saab salvestada ainult koopiana.", "No lock is taken; saving to the server only as a copy.");
        var refresh = MakeButton(L("Värskenda", "Refresh"), "GhostButtonStyle");
        var close = MakeButton(L("Sulge", "Close"), "GhostButtonStyle");
        close.IsCancel = true;
        DockPanel.SetDock(buttons, Dock.Right);
        bottom.Children.Add(buttons);
        var status = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, FontSize = 11.5 };
        status.SetResourceReference(TextBlock.ForegroundProperty, "Theme.Named.MutedBrush");
        bottom.Children.Add(status);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(bottom);

        // ── tabel ──
        var grid = new DataGrid
        {
            AutoGenerateColumns = false, IsReadOnly = true, CanUserAddRows = false, HeadersVisibility = DataGridHeadersVisibility.Column,
            SelectionMode = DataGridSelectionMode.Single, SelectionUnit = DataGridSelectionUnit.FullRow,
        };
        grid.Columns.Add(new DataGridTextColumn { Header = L("Nimi", "Name"), Binding = new Binding(nameof(Row.Name)), Width = new DataGridLength(2, DataGridLengthUnitType.Star) });
        grid.Columns.Add(new DataGridTextColumn { Header = L("Klient", "Customer"), Binding = new Binding(nameof(Row.Client)), Width = new DataGridLength(1.2, DataGridLengthUnitType.Star) });
        grid.Columns.Add(new DataGridTextColumn { Header = L("Sisu", "Content"), Binding = new Binding(nameof(Row.Summary)), Width = new DataGridLength(1.5, DataGridLengthUnitType.Star) });
        grid.Columns.Add(new DataGridTextColumn { Header = L("Autor", "Author"), Binding = new Binding(nameof(Row.Author)), Width = 90 });
        grid.Columns.Add(new DataGridTextColumn { Header = L("Muudetud", "Modified"), Binding = new Binding(nameof(Row.Modified)), Width = 170 });
        grid.Columns.Add(new DataGridTextColumn { Header = L("Lukus", "Locked"), Binding = new Binding(nameof(Row.LockText)), Width = 160 });
        // Teise kasutaja lukus read hoiatusvärviga (teema võti).
        var rowStyle = new Style(typeof(DataGridRow), Application.Current?.TryFindResource(typeof(DataGridRow)) as Style);
        var lockedTrigger = new DataTrigger { Binding = new Binding(nameof(Row.LockedByOther)), Value = true };
        lockedTrigger.Setters.Add(new Setter(Control.ForegroundProperty, new DynamicResourceExtension("Theme.Named.WarningBrush")));
        rowStyle.Triggers.Add(lockedTrigger);
        grid.RowStyle = rowStyle;
        root.Children.Add(grid);

        List<Row> all = new();
        Pick? result = null;

        void UpdateButtons()
        {
            bool selected = grid.SelectedItem is Row;
            open.IsEnabled = openReadOnly.IsEnabled = selected;
        }

        void ApplyFilter()
        {
            var words = (filter.Text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(w => w.ToLowerInvariant()).ToArray();
            var keep = words.Length == 0 ? all : all.Where(r => words.All(w => r.Search.Contains(w, StringComparison.Ordinal))).ToList();
            var selected = grid.SelectedItem as Row;
            grid.ItemsSource = keep;
            grid.SelectedItem = selected != null && keep.Contains(selected) ? selected
                : keep.FirstOrDefault(r => r.Info.Id == currentId) ?? keep.FirstOrDefault();
            if (grid.SelectedItem != null) grid.ScrollIntoView(grid.SelectedItem);
            status.Text = keep.Count == all.Count
                ? L($"{all.Count} tööd serveris", $"{all.Count} jobs on the server")
                : L($"{keep.Count} / {all.Count} tööd", $"{keep.Count} / {all.Count} jobs");
            UpdateButtons();
        }

        async Task LoadAsync()
        {
            refresh.IsEnabled = false;
            status.SetResourceReference(TextBlock.ForegroundProperty, "Theme.Named.MutedBrush");
            status.Text = L("Laen tööde loendit…", "Loading the job list…");
            try
            {
                var now = DateTimeOffset.UtcNow;
                var list = await client.ListAsync();
                all = list.Select(p => new Row
                {
                    Info = p,
                    Modified = $"{(p.ModifiedBy.Length > 0 ? p.ModifiedBy : p.Author)} · {LocalTime(p.ModifiedAt == default ? p.CreatedAt : p.ModifiedAt)}",
                    LockText = p.Lock is { } l && l.Until > now ? $"{l.User}, {l.Machine}, {L("kuni", "until")} {l.Until.ToLocalTime():HH:mm}" : "",
                    LockedByOther = p.IsLockedByOther(client.User, now),
                    Search = string.Join(" ", p.Name, p.Client, p.Author, p.ModifiedBy, p.Summary).ToLowerInvariant(),
                }).ToList();
                ApplyFilter();
            }
            catch (SharedProjectsException ex)
            {
                status.SetResourceReference(TextBlock.ForegroundProperty, "Theme.Named.DangerBrush");
                status.Text = ex.Message;
                AppLogger.Log("Ühised tööd", "Loendi laadimine ebaõnnestus: " + ex.Message);
            }
            finally { refresh.IsEnabled = true; }
        }

        void OpenSelected(bool readOnly)
        {
            if (grid.SelectedItem is not Row row) return;
            if (!readOnly && row.LockedByOther)
            {
                if (MessageBox.Show(win, LockedMessage(row.Info) + "\n\n" + L("Kas avad töö ainult vaatamiseks? Serverisse saab siis salvestada ainult koopiana.",
                        "Open the job read-only? It can then only be saved to the server as a copy."),
                        L("Ühised tööd", "Shared jobs"), MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes) != MessageBoxResult.Yes)
                    return;
                readOnly = true;
            }
            result = new Pick(row.Info, readOnly);
            win.DialogResult = true;
        }

        filter.TextChanged += (_, _) => ApplyFilter();
        filter.PreviewKeyDown += (_, e) =>
        {
            if (grid.Items.Count == 0) return;
            if (e.Key == Key.Down) { grid.SelectedIndex = Math.Min(grid.Items.Count - 1, grid.SelectedIndex + 1); grid.ScrollIntoView(grid.SelectedItem); e.Handled = true; }
            else if (e.Key == Key.Up) { grid.SelectedIndex = Math.Max(0, grid.SelectedIndex - 1); grid.ScrollIntoView(grid.SelectedItem); e.Handled = true; }
        };
        grid.SelectionChanged += (_, _) => UpdateButtons();
        grid.MouseDoubleClick += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject source && ItemsControl.ContainerFromElement(grid, source) is DataGridRow) OpenSelected(false);
        };
        grid.PreviewKeyDown += (_, e) => { if (e.Key == Key.Enter) { OpenSelected(false); e.Handled = true; } };
        open.Click += (_, _) => OpenSelected(false);
        openReadOnly.Click += (_, _) => OpenSelected(true);
        refresh.Click += async (_, _) => await LoadAsync();
        win.Loaded += async (_, _) => { filter.Focus(); await LoadAsync(); };

        win.Content = root;
        UpdateButtons();
        win.ShowDialog();
        return result;
    }

    /// <summary>Uue ühise töö nimi (1–200 märki); null = loobuti.</summary>
    public static string? AskName(Window owner, string suggested)
    {
        var win = DialogKit.NewWindow(owner, L("Salvesta serverisse", "Save to server"), 460);
        var root = new StackPanel { Margin = new Thickness(16) };
        root.Children.Add(DialogKit.Label(L("Töö nimi serveris (näevad kõik kasutajad)", "Job name on the server (visible to all users)"), 0));
        var box = new TextBox { Text = suggested, Height = 28, VerticalContentAlignment = VerticalAlignment.Center, MaxLength = 200 };
        root.Children.Add(box);
        root.Children.Add(DialogKit.Buttons(out var ok, out _, L("Salvesta", "Save")));
        ok.SetResourceReference(FrameworkElement.StyleProperty, "PrimaryButtonStyle");
        void Validate() => ok.IsEnabled = (box.Text ?? "").Trim().Length is >= 1 and <= 200;
        box.TextChanged += (_, _) => Validate();
        Validate();
        string? name = null;
        ok.Click += (_, _) => { name = box.Text.Trim(); win.DialogResult = true; };
        win.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
        win.Content = root;
        win.ShowDialog();
        return name;
    }

    /// <summary>Teade ja valikunupud; esimene nupp on põhitegevus, viimane loobumine. Tagastab nupu indeksi, akna sulgemisel -1.</summary>
    public static int Choose(Window owner, string title, string message, params string[] buttons)
    {
        var win = DialogKit.NewWindow(owner, title, 480);
        win.ResizeMode = ResizeMode.NoResize;
        var root = new StackPanel { Margin = new Thickness(18) };
        root.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, FontSize = 13 });
        var panel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        int chosen = -1;
        for (int i = 0; i < buttons.Length; i++)
        {
            int index = i;
            var b = new Button { Content = buttons[i], MinWidth = 100, Height = 30, Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(12, 0, 12, 0),
                IsDefault = i == 0, IsCancel = i == buttons.Length - 1 && buttons.Length > 1 };
            b.SetResourceReference(FrameworkElement.StyleProperty, i == 0 ? "PrimaryButtonStyle" : "GhostButtonStyle");
            b.Click += (_, _) => { chosen = index; win.DialogResult = true; };
            panel.Children.Add(b);
        }
        root.Children.Add(panel);
        win.Content = root;
        win.ShowDialog();
        return chosen;
    }
}
