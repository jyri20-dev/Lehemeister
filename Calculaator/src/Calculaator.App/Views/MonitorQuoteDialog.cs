using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.Infrastructure.Integrations;
using System.Globalization;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;

namespace FinestSteelCalculator.App.Wpf.Views;

/// <summary>
/// „Saada Monitori (pakkumine)…” eelvaade: Monitori klient (otsing töö kliendi nimega), read (kood, kirjeldus, kogus, hind, kaal) ja
/// iga rea saatus Monitoris (olemas / luuakse uus artikkel / lisarida / ei saa saata). „Saada” loob artiklid ja pakkumise;
/// tulemus on loodud pakkumine või null (loobuti / ebaõnnestus – põhjus jäi aknasse).
/// </summary>
internal static class MonitorQuoteDialog
{
    private sealed class Row
    {
        public string PartNumber { get; init; } = "";
        public string Description { get; init; } = "";
        public string Quantity { get; init; } = "";
        public string Price { get; init; } = "";
        public string Weight { get; init; } = "";
        public string Source { get; init; } = "";
        public string InMonitor { get; init; } = "";
    }

    public sealed record Outcome(MonitorQuoteResult Quote, MonitorCustomer Customer, int RowCount);

    public static Outcome? Show(Window? owner, MonitorErpSettings settings, IReadOnlyList<MonitorQuoteLine> lines, string clientName, IReadOnlyList<string> warnings)
    {
        static string L(string et, string en) => DialogKit.L(et, en);
        var win = DialogKit.NewWindow(owner, L("Saada Monitori (pakkumine)", "Send to Monitor (quote)"), 900);
        win.MinHeight = 420;
        var root = new DockPanel { Margin = new Thickness(16) };

        // ── Päis ja hoiatused ────────────────────────────────────────────
        var top = new StackPanel();
        DockPanel.SetDock(top, Dock.Top);
        top.Children.Add(new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Text = L($"{lines.Count} rida läheb Monitori uue pakkumisena (server {MonitorErpUrls.NormalizeHost(settings.Host)}, ettevõte {settings.CompanyNumber}). "
                     + "Kood = detaili nimi, kirjeldus = materjal, kogus ja kaal nagu Monitori XLSX-is, hind = kalkulatsiooni tüki hind.",
                     $"{lines.Count} rows go to Monitor as a new quote (server {MonitorErpUrls.NormalizeHost(settings.Host)}, company {settings.CompanyNumber}). "
                     + "Code = part name, description = material, quantity and weight as in the Monitor XLSX, price = calculation unit price."),
        });
        if (warnings.Count > 0)
        {
            var w = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 11.5, Margin = new Thickness(0, 6, 0, 0), MaxHeight = 70,
                Text = "⚠ " + string.Join(" · ", warnings) };
            StatusBrush.Apply(w, StatusKind.Warn);
            top.Children.Add(w);
        }

        // Kliendi otsing
        top.Children.Add(DialogKit.Label(L("Klient Monitoris", "Customer in Monitor"), 12));
        var searchRow = new DockPanel { LastChildFill = true };
        var btnSearch = new Button { Content = L("Otsi", "Search"), MinWidth = 80, Height = 28, Margin = new Thickness(8, 0, 0, 0) };
        DockPanel.SetDock(btnSearch, Dock.Right);
        var txtSearch = new TextBox { Text = clientName, Height = 28, VerticalContentAlignment = VerticalAlignment.Center,
            ToolTip = L("Kliendi nimi või kood Monitoris", "Customer name or code in Monitor") };
        searchRow.Children.Add(btnSearch);
        searchRow.Children.Add(txtSearch);
        top.Children.Add(searchRow);
        var customers = new ListBox { Height = 96, Margin = new Thickness(0, 6, 0, 0), DisplayMemberPath = nameof(MonitorCustomer.Label) };
        top.Children.Add(customers);
        root.Children.Add(top);

        // ── Alumine osa: olek ja nupud ───────────────────────────────────
        var bottom = new StackPanel();
        DockPanel.SetDock(bottom, Dock.Bottom);
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), MaxHeight = 90 };
        bottom.Children.Add(status);
        bottom.Children.Add(DialogKit.Buttons(out var ok, out _, L("Saada", "Send")));
        ok.IsEnabled = false;
        root.Children.Add(bottom);

        // ── Read ─────────────────────────────────────────────────────────
        var grid = new DataGrid
        {
            AutoGenerateColumns = false, IsReadOnly = true, CanUserAddRows = false, HeadersVisibility = DataGridHeadersVisibility.Column,
            MinHeight = 160, MaxHeight = 420, Margin = new Thickness(0, 10, 0, 0), SelectionMode = DataGridSelectionMode.Single,
        };
        grid.Columns.Add(new DataGridTextColumn { Header = L("Artikkel", "Part number"), Binding = new Binding(nameof(Row.PartNumber)), Width = new DataGridLength(1.3, DataGridLengthUnitType.Star) });
        grid.Columns.Add(new DataGridTextColumn { Header = L("Kirjeldus", "Description"), Binding = new Binding(nameof(Row.Description)), Width = new DataGridLength(1.3, DataGridLengthUnitType.Star) });
        grid.Columns.Add(new DataGridTextColumn { Header = L("Kogus", "Qty"), Binding = new Binding(nameof(Row.Quantity)), Width = 60 });
        grid.Columns.Add(new DataGridTextColumn { Header = L("Hind tk", "Unit price"), Binding = new Binding(nameof(Row.Price)), Width = 80 });
        grid.Columns.Add(new DataGridTextColumn { Header = L("Kaal kg", "Weight kg"), Binding = new Binding(nameof(Row.Weight)), Width = 70 });
        if (lines.Any(l => l.Source.Length > 0))
            grid.Columns.Add(new DataGridTextColumn { Header = L("Partii", "Batch"), Binding = new Binding(nameof(Row.Source)), Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
        grid.Columns.Add(new DataGridTextColumn { Header = L("Monitoris", "In Monitor"), Binding = new Binding(nameof(Row.InMonitor)), Width = new DataGridLength(1.8, DataGridLengthUnitType.Star) });
        root.Children.Add(grid);

        string Money(decimal? v) => v is decimal d ? d.ToString("0.00", CultureInfo.CurrentCulture) : L("Monitor arvutab", "Monitor calculates");
        string MonitorState(MonitorQuoteLine l) => l.Action switch
        {
            MonitorRowAction.ExistingPart => L($"olemas (id {l.PartId})", $"exists (id {l.PartId})"),
            MonitorRowAction.CreatePart => L("luuakse uus artikkel", "new part will be created"),
            MonitorRowAction.AdditionalRow => L("lisarida (artiklit ei looda)", "additional row (no part created)"),
            MonitorRowAction.Blocked => "✖ " + l.Problem,
            _ => L("otsin…", "searching…"),
        };
        void ShowRows() => grid.ItemsSource = lines.Select(l => new Row
        {
            PartNumber = l.PartNumber, Description = l.Description, Quantity = l.Quantity.ToString("0.##", CultureInfo.CurrentCulture),
            Price = Money(l.Price), Weight = l.WeightPerUnit is decimal kg ? kg.ToString("0.00", CultureInfo.CurrentCulture) : "—",
            Source = l.Source, InMonitor = MonitorState(l),
        }).ToList();
        ShowRows();

        // ── Olek ja töö ──────────────────────────────────────────────────
        MonitorErpClient? client = null;
        var cts = new CancellationTokenSource();
        bool busy = false, resolved = false, sending = false, closed = false;
        Outcome? outcome = null;

        void SetStatus(string text, StatusKind kind) { status.Text = text; StatusBrush.Apply(status, kind); }
        void UpdateOk() => ok.IsEnabled = !busy && resolved && customers.SelectedItem is MonitorCustomer && MonitorQuotePlanner.BlockingSummary(lines) == null;
        void SetBusy(bool value)
        {
            busy = value;
            btnSearch.IsEnabled = txtSearch.IsEnabled = customers.IsEnabled = !value;
            win.Cursor = value ? Cursors.Wait : null;
            UpdateOk();
        }
        string ErrorText(Exception ex) => ex is MonitorErpException or ArgumentException or HttpRequestException ? ex.Message : L("Ootamatu viga: ", "Unexpected error: ") + ex.Message;

        async Task SearchAsync()
        {
            if (client == null) return;
            SetBusy(true);
            try
            {
                SetStatus(L("Otsin kliente Monitorist…", "Searching customers in Monitor…"), StatusKind.Info);
                var found = await client.FindCustomersAsync(txtSearch.Text, 30, cts.Token);
                customers.ItemsSource = found;
                string name = txtSearch.Text.Trim();
                customers.SelectedItem = found.FirstOrDefault(c => string.Equals(c.Name.Trim(), name, StringComparison.OrdinalIgnoreCase)
                                                                 || string.Equals(c.Code.Trim(), name, StringComparison.OrdinalIgnoreCase))
                                         ?? (found.Count == 1 ? found[0] : null);
                SetStatus(found.Count == 0
                        ? L("Klienti ei leitud – muuda otsingut (nimi või kood).", "No customer found – change the search (name or code).")
                        : customers.SelectedItem == null
                            ? L($"Leiti {found.Count} klienti – vali loendist.", $"{found.Count} customers found – pick one from the list.")
                            : L("Klient valitud.", "Customer selected."),
                    found.Count == 0 ? StatusKind.Warn : StatusKind.Info);
            }
            catch (Exception) when (closed || cts.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                SetStatus(ErrorText(ex), StatusKind.Error);
                AppLogger.Log("Monitor", "Kliendi otsing ebaõnnestus: " + ex.Message);
            }
            finally { SetBusy(false); ShowBlocking(); }
        }

        void ShowBlocking()
        {
            if (!resolved || busy) return;
            if (MonitorQuotePlanner.BlockingSummary(lines) is { } blocked) SetStatus(blocked, StatusKind.Error);
        }

        btnSearch.Click += async (_, _) => await SearchAsync();
        txtSearch.KeyDown += async (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; await SearchAsync(); } };
        customers.SelectionChanged += (_, _) => UpdateOk();

        win.Loaded += async (_, _) =>
        {
            SetBusy(true);
            try
            {
                client = new MonitorErpClient(settings);
                SetStatus(L("Logi Monitori sisse ja otsin artikleid…", "Logging in to Monitor and looking up parts…"), StatusKind.Info);
                var parts = await client.FindPartsAsync(lines.Select(l => l.PartNumber), cts.Token);
                MonitorQuotePlanner.Resolve(lines, parts, settings);
                resolved = true;
                ShowRows();
            }
            catch (Exception) when (closed || cts.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                SetStatus(ErrorText(ex), StatusKind.Error);
                AppLogger.Log("Monitor", "Artiklite otsing ebaõnnestus: " + ex.Message);
                SetBusy(false);
                return;
            }
            SetBusy(false);
            await SearchAsync();
        };

        ok.Click += async (_, _) =>
        {
            if (client == null || customers.SelectedItem is not MonitorCustomer customer) return;
            SetBusy(true);
            sending = true;
            try
            {
                var progress = new Progress<string>(text => SetStatus(text, StatusKind.Info));
                var quote = await client.SendQuoteAsync(customer.Id, lines, progress, cts.Token);
                outcome = new Outcome(quote, customer, lines.Count);
                win.DialogResult = true;
            }
            catch (Exception) when (closed) { }
            catch (Exception ex)
            {
                ShowRows();     // vahepeal loodud artiklid on nüüd „olemas”
                SetStatus(ErrorText(ex), StatusKind.Error);
                AppLogger.Log("Monitor", $"Pakkumise saatmine ebaõnnestus (klient {customer.Code}): {ex.Message}");
            }
            finally
            {
                sending = false;
                if (outcome == null && !closed) SetBusy(false);
            }
        };
        // Saatmise ajal aken ei sulgu (Monitoris võib pakkumine pooleli olla); otsingu ajal sulgemine katkestab päringu.
        win.Closing += (_, e) =>
        {
            if (sending && outcome == null)
            {
                e.Cancel = true;
                SetStatus(L("Oota – pakkumist saadetakse Monitori.", "Wait – the quote is being sent to Monitor."), StatusKind.Warn);
                return;
            }
            cts.Cancel();
        };

        win.Content = root;
        try { win.ShowDialog(); }
        finally
        {
            closed = true;
            client?.Dispose();
            cts.Dispose();
        }
        return outcome;
    }
}
