using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.Infrastructure.Integrations;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;

using MessageBox = FinestSteelCalculator.App.Wpf.Services.LocalizedMessageBox;

namespace FinestSteelCalculator.App.Wpf.Views;

/// <summary>
/// 2.7.36 (Jüri 26.12.2026: „Vaata E:\ pistik, ja lisa need või selle funksioon ka kohe sinna calculaatorisse, oleks eraldi see pistik"):
/// vaade „Pistik". Teeb ühes aknas selle, mis seni käis kolmes kohas (Monitori xlsx → pistiku programm → Monitor): arvutab
/// seadistusajad ja materjali koguse, kontrollib Monitorist töökeskused, materjali, ühiku ja joonised ning loob pakkumise ja iga
/// detaili artikli koos operatsioonide, materjalirea ja joonistega. Aken näitab alati, millisesse ettevõttesse saadetakse; kui see
/// ei ole andmebaasi koopia (test), küsitakse enne saatmist üle. Eelkontroll ainult loeb.
/// </summary>
public sealed class PistikDialog
{
    public sealed class Row
    {
        public string Article { get; init; } = "";
        public string Name { get; init; } = "";
        public string Material { get; init; } = "";
        public string Quantity { get; init; } = "";
        public string Net { get; init; } = "";
        public string MaterialKg { get; init; } = "";
        public string Scrap { get; init; } = "";
        public string Operations { get; init; } = "";
        public string Drawings { get; init; } = "";
        public string Note { get; init; } = "";
    }

    public sealed record Outcome(PistikResult Result, MonitorCustomer Customer, int PartCount);

    static string L(string et, string en) => DialogKit.L(et, en);

    readonly MonitorErpSettings monitor;
    readonly PistikInput input;
    readonly HttpMessageHandler? handler;
    readonly CancellationTokenSource cts = new();
    MonitorErpClient? client;
    PistikSettings settings;
    PistikPlan? plan;
    PistikCheck? check;
    bool busy, sending, closed;

    public Window Window { get; }
    public TextBlock Banner { get; }
    public TextBox Search { get; }
    public ListBox Customers { get; }
    public DataGrid Grid { get; }
    public TextBox Findings { get; }
    public TextBlock Status { get; }
    public Button BtnCheck { get; }
    public Button BtnSend { get; }
    public DataGrid WorkCenters { get; }
    public Outcome? Result { get; private set; }
    /// <summary>Selle akna katkenud saatmised (Monitoris võib igaühest olla pakkumine ja osa artikleid); tühi = katkemisi ei olnud.</summary>
    public List<PistikResult> Failures { get; } = new();
    /// <summary>Viimane katkenud saatmine; null = katkemist ei olnud.</summary>
    public PistikResult? Failed => Failures.Count > 0 ? Failures[^1] : null;

    /// <summary>Akna tulemus: õnnestunud saatmine ja katkenud saatmised, millest põhiaken peab teada andma.</summary>
    public sealed record Closed(Outcome? Sent, IReadOnlyList<PistikResult> Failures);
    /// <summary>Päris ettevõttesse saatmise küsimus; testid asendavad (vaikimisi küsib kasutajalt, vaikevastus Ei).</summary>
    public Func<string, bool> ConfirmLive { get; set; }
    public Func<DateTime> Today { get; set; } = () => DateTime.Today;

    readonly Button btnSearch, btnSaveSettings;
    readonly TextBox txtUnit, txtRevision, txtFiles, txtFilesDescription, txtLot, txtStation;

    public static Closed Show(Window? owner, MonitorErpSettings monitor, PistikSettings settings, PistikInput input, string clientName)
    {
        var view = new PistikDialog(owner, monitor, settings, input, clientName, null);
        view.Window.Loaded += async (_, _) => await view.LoadAsync();
        try { view.Window.ShowDialog(); }
        finally { view.Dispose(); }
        return new Closed(view.Result, view.Failures);
    }

    public PistikDialog(Window? owner, MonitorErpSettings monitor, PistikSettings settings, PistikInput input, string clientName, HttpMessageHandler? handler)
    {
        this.monitor = monitor;
        this.settings = settings.Clone();
        this.input = input;
        this.handler = handler;
        ConfirmLive = text => MessageBox.Show(Window, text, L("Pistik: päris ettevõte", "Pistik: live company"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;

        Window = DialogKit.NewWindow(owner, L("Pistik – artiklid, operatsioonid ja materjal Monitori", "Pistik – parts, operations and material to Monitor"), 1080);
        Window.MinHeight = 560;
        Window.SizeToContent = SizeToContent.Manual;
        Window.Height = 760;
        var root = new DockPanel { Margin = new Thickness(16) };

        // ── Päis: kuhu saadetakse ────────────────────────────────────────
        var top = new StackPanel();
        DockPanel.SetDock(top, Dock.Top);
        Banner = new TextBlock { FontWeight = FontWeights.SemiBold, FontSize = 14, TextWrapping = TextWrapping.Wrap };
        top.Children.Add(Banner);
        ShowBanner(null);
        top.Children.Add(new TextBlock
        {
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0),
            Text = L("Iga detaili kohta luuakse Monitoris artikkel koos operatsioonide, aegade, materjalirea ja joonistega ning kõik lähevad ühele uuele pakkumisele. "
                     + "„Kontrolli” ainult loeb Monitorist; midagi ei looda enne, kui vajutad „Saada Monitori”.",
                     "For every part a Monitor part is created with its operations, times, material row and drawings, and all go onto one new quote. "
                     + "„Check” only reads from Monitor; nothing is created until you press „Send to Monitor”."),
        });

        top.Children.Add(DialogKit.Label(L("Klient Monitoris (artiklinumber algab kliendi nime 4 tähega, joonised otsitakse kliendi kaustast)",
            "Customer in Monitor (the part number starts with 4 letters of the customer name, drawings are searched in the customer's folder)"), 10));
        var searchRow = new DockPanel { LastChildFill = true };
        btnSearch = new Button { Content = L("Otsi", "Search"), MinWidth = 80, Height = 28, Margin = new Thickness(8, 0, 0, 0) };
        DockPanel.SetDock(btnSearch, Dock.Right);
        Search = new TextBox { Text = clientName, Height = 28, VerticalContentAlignment = VerticalAlignment.Center };
        searchRow.Children.Add(btnSearch);
        searchRow.Children.Add(Search);
        top.Children.Add(searchRow);
        Customers = new ListBox { Height = 72, Margin = new Thickness(0, 6, 0, 0), DisplayMemberPath = nameof(MonitorCustomer.Label) };
        top.Children.Add(Customers);
        root.Children.Add(top);

        // ── All: olek ja nupud ───────────────────────────────────────────
        var bottom = new StackPanel();
        DockPanel.SetDock(bottom, Dock.Bottom);
        Status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
        bottom.Children.Add(Status);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        BtnCheck = new Button { Content = L("Kontrolli", "Check"), MinWidth = 100, Height = 28, Margin = new Thickness(0, 0, 8, 0) };
        BtnSend = new Button { Content = L("Saada Monitori", "Send to Monitor"), MinWidth = 130, Height = 28, Margin = new Thickness(0, 0, 8, 0), IsEnabled = false };
        var close = new Button { Content = L("Sulge", "Close"), MinWidth = 90, Height = 28, IsCancel = true };
        buttons.Children.Add(BtnCheck);
        buttons.Children.Add(BtnSend);
        buttons.Children.Add(close);
        bottom.Children.Add(buttons);
        root.Children.Add(bottom);

        // ── Seaded (endise pistiku config.json ja config.ini) ────────────
        var settingsPanel = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
        WorkCenters = new DataGrid
        {
            AutoGenerateColumns = false, CanUserAddRows = true, CanUserDeleteRows = true, HeadersVisibility = DataGridHeadersVisibility.Column,
            // Tabel muudab koopiat: seaded muutuvad alles nupuga „Salvesta seaded ja arvuta uuesti”.
            MaxHeight = 190, ItemsSource = new System.Collections.ObjectModel.ObservableCollection<PistikWorkCenter>(this.settings.Clone().WorkCenters),
        };
        WorkCenters.Columns.Add(new DataGridTextColumn { Header = L("Töökeskus", "Work centre"), Binding = new Binding(nameof(PistikWorkCenter.Code)), Width = 140 });
        WorkCenters.Columns.Add(new DataGridTextColumn { Header = L("Käivitusaeg min", "Start-up min"), Binding = new Binding(nameof(PistikWorkCenter.StartupMin)) { ConverterCulture = CultureInfo.CurrentCulture }, Width = 120 });
        WorkCenters.Columns.Add(new DataGridTextColumn { Header = L("Tsükli (lehe) vahetus min", "Cycle (sheet) change min"), Binding = new Binding(nameof(PistikWorkCenter.CycleExchangeMin)) { ConverterCulture = CultureInfo.CurrentCulture }, Width = 170 });
        WorkCenters.Columns.Add(new DataGridCheckBoxColumn { Header = L("Seadistusaeg jagatakse detailide vahel", "Set-up time is divided between parts"), Binding = new Binding(nameof(PistikWorkCenter.SetupDivided)), Width = 260 });
        settingsPanel.Children.Add(WorkCenters);
        var fields = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        TextBox Field(string label, string value, double width, string? tip = null)
        {
            var panel = new StackPanel { Margin = new Thickness(0, 0, 12, 6) };
            panel.Children.Add(DialogKit.Label(label, 0));
            var box = new TextBox { Text = value, Width = width, Height = 26, VerticalContentAlignment = VerticalAlignment.Center, ToolTip = tip };
            panel.Children.Add(box);
            fields.Children.Add(panel);
            return box;
        }
        txtUnit = Field(L("Ühiku kood", "Unit code"), this.settings.UnitCode, 70);
        txtRevision = Field(L("Revisjon", "Revision"), this.settings.Revision, 80);
        txtLot = Field(L("Partii reegel", "Lot sizing rule"), this.settings.LotSizingRule.ToString(CultureInfo.InvariantCulture), 80);
        txtStation = Field(L("Tööjaama täht", "Workstation letter"), this.settings.Workstation, 90, L("Üks täht artiklinumbris; igal arvutil oma, et numbrid ei kattuks.", "One letter in the part number; each computer has its own so numbers do not collide."));
        txtFilesDescription = Field(L("Failitee kirjeldus Monitoris", "File path description in Monitor"), this.settings.FilesDescription, 180);
        txtFiles = Field(L("Jooniste kaust (selle all kliendi nimega kaust)", "Drawings folder (customer-named folder below it)"), this.settings.FilesPath, 360,
            L("Näiteks \\\\server\\Joonised\\ – tühi = jooniseid ei lingita.", "For example \\\\server\\Drawings\\ – empty = drawings are not linked."));
        settingsPanel.Children.Add(fields);
        btnSaveSettings = new Button { Content = L("Salvesta seaded ja arvuta uuesti", "Save settings and recalculate"), Height = 28, Padding = new Thickness(12, 0, 12, 0), HorizontalAlignment = HorizontalAlignment.Left };
        settingsPanel.Children.Add(btnSaveSettings);
        var expander = new Expander { Header = L("Pistiku seaded (töökeskuste ajad, ühik, joonised)", "Pistik settings (work centre times, unit, drawings)"), Content = settingsPanel, Margin = new Thickness(0, 8, 0, 0) };
        DockPanel.SetDock(expander, Dock.Bottom);
        root.Children.Add(expander);

        // ── Leiud ja logi ────────────────────────────────────────────────
        Findings = new TextBox { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Height = 110, Margin = new Thickness(0, 8, 0, 0) };
        DockPanel.SetDock(Findings, Dock.Bottom);
        root.Children.Add(Findings);

        // ── Detailid ─────────────────────────────────────────────────────
        Grid = new DataGrid
        {
            AutoGenerateColumns = false, IsReadOnly = true, CanUserAddRows = false, HeadersVisibility = DataGridHeadersVisibility.Column,
            MinHeight = 140, Margin = new Thickness(0, 10, 0, 0), SelectionMode = DataGridSelectionMode.Single,
        };
        void Column(string header, string path, double width, bool star = false)
            => Grid.Columns.Add(new DataGridTextColumn { Header = header, Binding = new Binding(path), Width = star ? new DataGridLength(width, DataGridLengthUnitType.Star) : width });
        Column(L("Artikkel", "Part number"), nameof(Row.Article), 150);
        Column(L("Detail", "Part"), nameof(Row.Name), 1.2, true);
        Column(L("Materjal", "Material"), nameof(Row.Material), 130);
        Column(L("Kogus", "Qty"), nameof(Row.Quantity), 55);
        Column(L("Neto kg", "Net kg"), nameof(Row.Net), 65);
        Column(L("Materjal kg", "Material kg"), nameof(Row.MaterialKg), 80);
        Column(L("Praak %", "Scrap %"), nameof(Row.Scrap), 65);
        Column(L("Operatsioonid: seadistus + tükiaeg min", "Operations: set-up + unit time min"), nameof(Row.Operations), 2.2, true);
        Column(L("Joonised", "Drawings"), nameof(Row.Drawings), 65);
        Column(L("Märkus", "Note"), nameof(Row.Note), 1.2, true);
        root.Children.Add(Grid);

        btnSearch.Click += async (_, _) => await SearchAsync();
        Search.KeyDown += async (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; await SearchAsync(); } };
        Customers.SelectionChanged += async (_, _) =>
        {
            if (busy) return;
            // Teine klient = teised artiklinumbrid ja teine jooniste kaust: vana kontroll ei kehti.
            check = null;
            UpdateSend();
            if (Customers.SelectedItem != null) await CheckAsync();
        };
        BtnCheck.Click += async (_, _) => await CheckAsync();
        BtnSend.Click += async (_, _) => await SendAsync();
        btnSaveSettings.Click += async (_, _) => { if (SaveSettings()) await CheckAsync(); };
        Window.Closing += (_, e) =>
        {
            if (sending)
            {
                e.Cancel = true;
                SetStatus(L("Oota – andmeid saadetakse Monitori.", "Wait – data is being sent to Monitor."), StatusKind.Warn);
                return;
            }
            if (!closed) cts.Cancel();
        };
        Window.Content = root;
    }

    public void Dispose()
    {
        if (closed) return;
        closed = true;
        client?.Dispose();
        cts.Dispose();
    }

    void ShowBanner(string? companyName)
    {
        bool copy = MonitorErpUrls.IsCopyDatabase(monitor.CompanyNumber);
        string name = string.IsNullOrWhiteSpace(companyName) ? "" : " – " + companyName.Trim();
        string where = $"{MonitorErpUrls.NormalizeHost(monitor.Host)}:{monitor.Port}, {L("ettevõte", "company")} {monitor.CompanyNumber}{name}";
        Banner.Text = copy
            ? L($"TESTKESKKOND (andmebaasi koopia): {where}", $"TEST ENVIRONMENT (database copy): {where}")
            : L($"PÄRIS ETTEVÕTE: {where} – saatmine loob päris artiklid ja pakkumise", $"LIVE COMPANY: {where} – sending creates real parts and a real quote");
        StatusBrush.Apply(Banner, copy ? StatusKind.Ok : StatusKind.Warn);
    }

    void SetStatus(string text, StatusKind kind) { Status.Text = text; StatusBrush.Apply(Status, kind); }

    void SetBusy(bool value)
    {
        busy = value;
        btnSearch.IsEnabled = Search.IsEnabled = Customers.IsEnabled = BtnCheck.IsEnabled = btnSaveSettings.IsEnabled = !value;
        Window.Cursor = value ? Cursors.Wait : null;
        UpdateSend();
    }

    void UpdateSend() => BtnSend.IsEnabled = !busy && Result == null && plan is { CanSend: true } && check is { CanSend: true } && Customers.SelectedItem is MonitorCustomer;

    static string ErrorText(Exception ex) => ex is MonitorErpException or ArgumentException or HttpRequestException ? ex.Message : L("Ootamatu viga: ", "Unexpected error: ") + ex.Message;

    static string Num(double value, string format = "0.##") => value.ToString(format, CultureInfo.CurrentCulture);

    void ShowRows()
    {
        Grid.ItemsSource = (plan?.Parts ?? new List<PistikPart>()).Select(p => new Row
        {
            Article = p.ArticleNumber, Name = p.PartName, Material = p.Material, Quantity = Num(p.Quantity), Net = Num(p.NetWeightKg, "0.00"),
            MaterialKg = Num(p.MaterialQuantityKg, "0.00"), Scrap = Num(p.ScrapPercent, "0.#"),
            Operations = string.Join("  ·  ", p.Operations.Select(o => $"{o.Number} {o.WorkCenter} {Num(o.SetupMin, "0.0#")} + {Num(o.UnitMin, "0.00")}")),
            Drawings = p.DrawingFiles.Count == 0 ? "—" : p.DrawingFiles.Count.ToString(CultureInfo.CurrentCulture), Note = p.Note,
        }).ToList();
    }

    void ShowFindings(IEnumerable<string> errors, IEnumerable<string> warnings, IEnumerable<string>? log = null)
    {
        // Katkenud saatmiste logi jääb leidude ette alles: see ütleb, mis on Monitoris juba olemas.
        var earlier = Failures.Count > 0 && log == null ? Failures.SelectMany(f => f.Log).Append("────────") : Enumerable.Empty<string>();
        var lines = earlier.Concat(errors.Select(e => "✖ " + e)).Concat(warnings.Select(w => "⚠ " + w)).Concat(log ?? Array.Empty<string>()).ToList();
        Findings.Text = lines.Count == 0 ? L("Leide ei ole.", "No findings.") : string.Join(Environment.NewLine, lines);
        Findings.ScrollToEnd();
    }

    /// <summary>Loeb seadete väljad; vigase arvu korral ütleb ja ei salvesta.</summary>
    bool SaveSettings()
    {
        if (!WorkCenters.CommitEdit(DataGridEditingUnit.Cell, true) || !WorkCenters.CommitEdit(DataGridEditingUnit.Row, true))
        {
            SetStatus(L("Seaded jäid salvestamata: töökeskuste tabelis on vigane arv (punase raamiga lahter).", "Settings not saved: the work centre table has an invalid number (the cell with a red frame)."), StatusKind.Error);
            return false;
        }
        var rows = WorkCenters.ItemsSource.Cast<PistikWorkCenter>().Where(w => !string.IsNullOrWhiteSpace(w.Code)).ToList();
        foreach (var w in rows) w.Code = w.Code.Trim();
        if (rows.GroupBy(w => w.Code, StringComparer.Ordinal).Any(g => g.Count() > 1) || rows.Any(w => w.StartupMin < 0 || w.CycleExchangeMin < 0))
        {
            SetStatus(L("Seaded jäid salvestamata: töökeskuse kood kordub või aeg on negatiivne.", "Settings not saved: a work centre code repeats or a time is negative."), StatusKind.Error);
            return false;
        }
        if (!int.TryParse(txtLot.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int lot) || txtStation.Text.Trim().Length != 1
            || txtUnit.Text.Trim().Length == 0)
        {
            SetStatus(L("Seaded jäid salvestamata: partii reegel peab olema täisarv, tööjaama täht üks märk ja ühiku kood täidetud.",
                "Settings not saved: the lot sizing rule must be a whole number, the workstation one character and the unit code filled in."), StatusKind.Error);
            return false;
        }
        settings.WorkCenters = rows.Select(w => new PistikWorkCenter { Code = w.Code, StartupMin = w.StartupMin, CycleExchangeMin = w.CycleExchangeMin, SetupDivided = w.SetupDivided }).ToList();
        settings.UnitCode = txtUnit.Text.Trim();
        settings.Revision = txtRevision.Text.Trim();
        settings.LotSizingRule = lot;
        settings.Workstation = txtStation.Text.Trim();
        settings.FilesDescription = txtFilesDescription.Text.Trim();
        settings.FilesPath = txtFiles.Text.Trim();
        return Persist();
    }

    bool Persist()
    {
        try { PistikSettingsStore.Save(settings); return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SetStatus(L("Pistiku seadeid ei saanud salvestada: ", "Could not save the Pistik settings: ") + ex.Message, StatusKind.Error);
            return false;
        }
    }

    /// <summary>Akna avamisel: sisselogimine, ettevõtte nimi ja kliendi otsing.</summary>
    public async Task LoadAsync()
    {
        SetBusy(true);
        try
        {
            client = new MonitorErpClient(monitor, handler);
            SetStatus(L("Logi Monitori sisse…", "Logging in to Monitor…"), StatusKind.Info);
            var info = await client.TestAsync(cts.Token);
            ShowBanner(info.CompanyName);
        }
        catch (Exception) when (closed || cts.IsCancellationRequested) { return; }
        catch (Exception ex)
        {
            SetStatus(ErrorText(ex), StatusKind.Error);
            AppLogger.Log("Pistik", "Sisselogimine ebaõnnestus: " + ex.Message);
            SetBusy(false);
            return;
        }
        SetBusy(false);
        await SearchAsync();
    }

    public async Task SearchAsync()
    {
        if (client == null || busy) return;
        SetBusy(true);
        try
        {
            SetStatus(L("Otsin kliente Monitorist…", "Searching customers in Monitor…"), StatusKind.Info);
            var found = await client.FindCustomersAsync(Search.Text, 30, cts.Token);
            Customers.ItemsSource = found;
            string name = Search.Text.Trim();
            Customers.SelectedItem = found.FirstOrDefault(c => string.Equals(c.Name.Trim(), name, StringComparison.OrdinalIgnoreCase) || string.Equals(c.Code.Trim(), name, StringComparison.OrdinalIgnoreCase))
                                     ?? (found.Count == 1 ? found[0] : null);
            SetStatus(found.Count == 0 ? L("Klienti ei leitud – muuda otsingut (nimi või kood).", "No customer found – change the search (name or code).")
                : Customers.SelectedItem == null ? L($"Leiti {found.Count} klienti – vali loendist.", $"{found.Count} customers found – pick one from the list.") : "",
                found.Count == 0 ? StatusKind.Warn : StatusKind.Info);
        }
        catch (Exception) when (closed || cts.IsCancellationRequested) { return; }
        catch (Exception ex)
        {
            SetStatus(ErrorText(ex), StatusKind.Error);
            AppLogger.Log("Pistik", "Kliendi otsing ebaõnnestus: " + ex.Message);
        }
        finally { if (!closed) SetBusy(false); }
        if (Customers.SelectedItem != null) await CheckAsync();
    }

    /// <summary>Arvutab plaani valitud kliendi nimega ja kontrollib Monitorist. Ainult loeb.</summary>
    public async Task CheckAsync()
    {
        if (client == null || busy || Result != null) return;
        if (Customers.SelectedItem is not MonitorCustomer customer)
        {
            SetStatus(L("Vali enne klient.", "Select the customer first."), StatusKind.Warn);
            return;
        }
        SetBusy(true);
        var watch = Stopwatch.StartNew();
        try
        {
            plan = PistikCalculator.Calculate(input, settings, customer.Name, Today());
            check = null;
            ShowRows();
            if (plan.Errors.Count > 0)
            {
                ShowFindings(plan.Errors, plan.Warnings);
                SetStatus(L("Arvutuses on vigu – vaata leide.", "The calculation has errors – see the findings."), StatusKind.Error);
                return;
            }
            var progress = new Progress<string>(text => SetStatus(text, StatusKind.Info));
            check = await PistikSender.CheckAsync(client, plan, settings, customer.Name, progress, cts.Token);
            ShowRows();
            ShowFindings(check.Errors, plan.Warnings.Concat(check.Warnings));
            string took = Num(watch.Elapsed.TotalSeconds, "0.0");
            SetStatus(check.CanSend
                    ? L($"Kontroll läbitud {took} s: {plan.Parts.Count} artiklit valmis saatmiseks.", $"Check passed in {took} s: {plan.Parts.Count} parts ready to send.")
                    : L($"Kontroll leidis {check.Errors.Count} viga – saata ei saa.", $"The check found {check.Errors.Count} errors – cannot send."),
                check.CanSend ? StatusKind.Ok : StatusKind.Error);
        }
        catch (Exception) when (closed || cts.IsCancellationRequested) { return; }
        catch (Exception ex)
        {
            check = null;
            SetStatus(ErrorText(ex), StatusKind.Error);
            AppLogger.Log("Pistik", "Eelkontroll ebaõnnestus: " + ex.Message);
        }
        finally { if (!closed) SetBusy(false); }
    }

    public async Task SendAsync()
    {
        if (client == null || busy || plan is not { CanSend: true } || check is not { CanSend: true } || Customers.SelectedItem is not MonitorCustomer customer) return;
        if (!MonitorErpUrls.IsCopyDatabase(monitor.CompanyNumber)
            && !ConfirmLive(L($"See EI OLE testkeskkond: ettevõte {monitor.CompanyNumber}. Saatmine loob Monitoris {plan.Parts.Count} päris artiklit ja pakkumise kliendile {customer.Label}; tagasi võtta saab ainult Monitoris käsitsi. Kas saadan?",
                $"This is NOT the test environment: company {monitor.CompanyNumber}. Sending creates {plan.Parts.Count} real parts and a quote for {customer.Label} in Monitor; they can only be removed by hand in Monitor. Send?")))
        {
            SetStatus(L("Saatmine katkestatud.", "Sending cancelled."), StatusKind.Warn);
            return;
        }
        // Numbrid loetakse kasutatuks enne saatmist: kui saatmine katkeb, on osa neist Monitoris juba olemas ja uus katse peab võtma uued.
        settings.CounterDate = plan.CounterDate;
        settings.Counter = plan.Counter;
        if (!Persist()) return;

        SetBusy(true);
        sending = true;
        var watch = Stopwatch.StartNew();
        try
        {
            var progress = new Progress<string>(text => SetStatus(text, StatusKind.Info));
            var result = await PistikSender.SendAsync(client, plan, check, settings, customer.Id, progress, CancellationToken.None);
            string took = Num(watch.Elapsed.TotalSeconds, "0.0");
            AppLogger.Log("Pistik", $"Saatmine {(result.Failure == null ? "valmis" : "KATKES")}: ettevõte {monitor.CompanyNumber}, klient {customer.Code} ({customer.Id}), pakkumine {result.QuoteNumber ?? "id " + result.QuoteId}, "
                + $"artiklid: {(result.CreatedArticles.Count > 0 ? string.Join(", ", result.CreatedArticles) : "-")}, {took} s" + (result.Failure == null ? "" : "; " + result.Failure));
            ShowFindings(Array.Empty<string>(), Array.Empty<string>(), result.Log);
            if (result.Failure == null)
            {
                Result = new Outcome(result, customer, plan.Parts.Count);
                SetStatus(L($"Saadetud {took} s: pakkumine {result.QuoteNumber ?? "id " + result.QuoteId}, {plan.Parts.Count} artiklit.",
                    $"Sent in {took} s: quote {result.QuoteNumber ?? "id " + result.QuoteId}, {plan.Parts.Count} parts."), StatusKind.Ok);
            }
            else
            {
                // Uus katse vajab uusi numbreid ja uut kontrolli.
                Failures.Add(result);
                check = null;
                SetStatus(result.Failure + L(" Vaata logi: mis on Monitoris juba loodud.", " See the log: what has already been created in Monitor."), StatusKind.Error);
            }
        }
        catch (Exception ex)
        {
            check = null;
            SetStatus(ErrorText(ex), StatusKind.Error);
            AppLogger.Log("Pistik", "Saatmine ebaõnnestus: " + ex.Message);
        }
        finally
        {
            sending = false;
            if (!closed) SetBusy(false);
        }
    }
}
