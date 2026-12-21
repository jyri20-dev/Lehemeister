using FinestSteelCalculator.App.Wpf.Services;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace FinestSteelCalculator.App.Wpf.Views.Settings;

/// <summary>
/// Seadete vahekaart „Kasutusandmed” (Jüri 28.10): nõusolek (kogumine, anonüümsus), mida kogutakse ja mida mitte, saatmise olek ning
/// nupud „Saada kohe”, „Kustuta ootel andmed”, „Vaata ootel andmeid” ja „Ettepanekud ja soovid…”. Valik salvestub kohe local.json-i
/// (<see cref="UsageTelemetry.SetConsent"/>). Konstruktor faile ei loe (Ui.Smoke): väljad täidetakse esimesel kuvamisel.
/// </summary>
public partial class UsageDataTab : UserControl
{
    /// <summary>Vahekaardi päis SettingsPage TabControl-is ja lehe pealkiri.</summary>
    public const string TabHeader = "Kasutusandmed";

    private bool _loading;
    private bool _busy;

    public UsageDataTab()
    {
        InitializeComponent();
        IsVisibleChanged += (_, e) => { if (e.NewValue is true) LoadState(); };
    }

    private static string L(string et, string en) => SharedState.Settings?.Language == "en" ? en : et;

    /// <summary>Märkeruudud local.json-ist ja olekurida.</summary>
    public void LoadState()
    {
        _loading = true;
        try
        {
            var local = LocalSettings.Load();
            ChkUsageEnabled.IsChecked = local.UsageDataEnabled == true;
            ChkUsageAnonymous.IsChecked = local.UsageDataAnonymous;
            ChkUsageAnonymous.IsEnabled = local.UsageDataEnabled == true;
        }
        finally { _loading = false; }
        ShowStatus();
    }

    private void ShowStatus(string? message = null, StatusKind kind = StatusKind.Info)
    {
        bool server = UsageTelemetry.ServerConfigured;
        TxtUsageServerWarning.Text = L("Serveriühendus pole seadistatud (Seaded → Server ja failid) – kasutusandmeid ei koguta ega saadeta.",
            "The server connection is not set up (Settings → Server and files) – usage data is not collected or sent.");
        TxtUsageServerWarning.Visibility = UsageTelemetry.IsStarted && !server ? Visibility.Visible : Visibility.Collapsed;
        if (TxtUsageServerWarning.Visibility == Visibility.Visible)
            TxtUsageServerWarning.SetResourceReference(TextBlock.ForegroundProperty, StatusBrush.Key(StatusKind.Warn));

        if (message == null)
        {
            var parts = new List<string>();
            if (!UsageTelemetry.IsStarted) parts.Add(L("Kogumine pole selles programmis käivitunud.", "Collection has not started in this program."));
            else if (!server) parts.Add(UsageTelemetry.ServerProblem);
            else parts.Add(UsageTelemetry.IsEnabled ? L("Kogumine on sees.", "Collection is on.") : L("Kogumine on väljas.", "Collection is off."));
            parts.Add(UsageTelemetry.LastSentAt is { } sent
                ? L($"Viimati saadetud {sent.ToLocalTime():dd.MM.yyyy HH:mm}.", $"Last sent {sent.ToLocalTime():dd.MM.yyyy HH:mm}.")
                : L("Selles seansis pole veel saadetud.", "Nothing sent in this session yet."));
            parts.Add(L($"Ootel {UsageTelemetry.PendingCount} sündmust.", $"{UsageTelemetry.PendingCount} events waiting."));
            int outbox = UsageTelemetry.Outbox.Load().Count;
            if (outbox > 0) parts.Add(L($"Saatmata ettepanekuid: {outbox}.", $"Unsent suggestions: {outbox}."));
            if (UsageTelemetry.LastError is { Length: > 0 } error) { parts.Add(L("Viimane viga: ", "Last error: ") + error); kind = StatusKind.Warn; }
            else if (!server && UsageTelemetry.IsStarted) kind = StatusKind.Warn;
            message = string.Join(" ", parts.Where(p => p.Length > 0));
        }
        TxtUsageStatus.Text = message;
        StatusBrush.Apply(TxtUsageStatus, kind);
        BtnUsageSendNow.IsEnabled = !_busy && server;
        BtnUsageClear.IsEnabled = !_busy && UsageTelemetry.PendingCount > 0;
    }

    private void ChkUsage_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading || !IsLoaded) return;
        bool enabled = ChkUsageEnabled.IsChecked == true;
        ChkUsageAnonymous.IsEnabled = enabled;
        string? error = UsageTelemetry.SetConsent(enabled, ChkUsageAnonymous.IsChecked == true);
        if (error != null) ShowStatus(L("Valikut ei saanud salvestada: ", "Could not save the choice: ") + error, StatusKind.Error);
        else ShowStatus();
    }

    private async void BtnUsageSendNow_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        _busy = true;
        ShowStatus(L("Saadan…", "Sending…"));
        try
        {
            // Perioodiline saatmine võib parasjagu käia: oota see ära (kuni 15 s), mitte ära näita „Saadetud 0”.
            var result = await Task.Run(() => UsageTelemetry.FlushAsync(CancellationToken.None, includeSuggestions: true, waitForRunning: TimeSpan.FromSeconds(15)));
            _busy = false;
            if (result == null) ShowStatus();
            else if (result.Busy) ShowStatus(L("Saatmine juba käib – proovi hetke pärast uuesti.", "Sending is already in progress – try again in a moment."), StatusKind.Warn);
            else if (result.Error != null) ShowStatus(L($"Saatmine ebaõnnestus ({result.Remaining} jäi ootele): ", $"Sending failed ({result.Remaining} still waiting): ") + result.Error, StatusKind.Error);
            else if (result.Sent == 0 && result.Dropped == 0) ShowStatus(L("Ootel kasutusandmeid polnud – kõik on juba saadetud.", "There was no waiting usage data – everything has been sent."), StatusKind.Ok);
            else ShowStatus(L($"Saadetud {result.Sent} sündmust.", $"{result.Sent} events sent.") + (result.Rejected > 0
                ? L($" Server jättis vahele {result.Rejected}.", $" The server skipped {result.Rejected}.") : "")
                + (result.Dropped > 0 ? L($" Server lükkas tagasi ja ära visati {result.Dropped}.", $" {result.Dropped} refused by the server were discarded.") : ""),
                result.Dropped > 0 ? StatusKind.Warn : StatusKind.Ok);
        }
        finally { _busy = false; BtnUsageSendNow.IsEnabled = UsageTelemetry.ServerConfigured; }
    }

    private void BtnUsageClear_Click(object sender, RoutedEventArgs e)
    {
        int count = UsageTelemetry.PendingCount;
        UsageTelemetry.ClearPending();
        ShowStatus(L($"Kustutatud {count} ootel sündmust.", $"{count} waiting events deleted."), StatusKind.Ok);
    }

    private void BtnUsageView_Click(object sender, RoutedEventArgs e)
    {
        var win = DialogKit.NewWindow(Window.GetWindow(this), L("Ootel kasutusandmed", "Waiting usage data"), 760);
        win.SizeToContent = SizeToContent.Manual;
        win.Height = 520;
        var root = new DockPanel { Margin = new Thickness(16) };
        var hint = new TextBlock
        {
            Text = L($"{UsageTelemetry.PendingCount} sündmust – täpselt see läheb serverisse (lisaks arvuti tunnus ja versioon {UsageTelemetry.AppVersion}). "
                     + "„anonymous” = sündmus kogutakse ja saadetakse ilma kasutajanimeta (valik kogumise hetkel).",
                $"{UsageTelemetry.PendingCount} events – exactly this goes to the server (plus the computer id and version {UsageTelemetry.AppVersion}). "
                     + "„anonymous” = the event was collected and is sent without the user name (the choice at the time of collection)."),
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8),
        };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "Theme.Named.MutedBrush");
        DockPanel.SetDock(hint, Dock.Top);
        root.Children.Add(hint);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        var close = new Button { Content = L("Sulge", "Close"), MinWidth = 90, Height = 28, IsCancel = true, IsDefault = true };
        close.SetResourceReference(FrameworkElement.StyleProperty, "GhostButtonStyle");
        close.Click += (_, _) => win.Close();
        buttons.Children.Add(close);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);
        var text = new TextBox
        {
            Text = UsageTelemetry.PendingJson, IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            FontFamily = new FontFamily("Consolas"), FontSize = 11.5,
        };
        root.Children.Add(text);
        win.Content = root;
        win.ShowDialog();
    }

    private void BtnUsageSuggestions_Click(object sender, RoutedEventArgs e) => SuggestionsWindow.ShowFor(Window.GetWindow(this));
}
