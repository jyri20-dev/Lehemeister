using FinestSteelCalculator.App.Wpf.Services;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace FinestSteelCalculator.App.Wpf.Views;

/// <summary>
/// Jüri 28.10: ühekordne küsimus kasutusandmete kohta – mitteblokeeriv riba peaakna all vasakus nurgas (mitte dialoog: käivitus ei jää
/// ootama; all paremal on ootamatu sulgumise teade). Näidatakse ainult siis, kui serveriühendus on seadistatud ja vastust pole veel
/// antud (local.json usage_data_enabled = null). Ristiga sulgemine jätab küsimata – küsitakse järgmisel käivitusel uuesti.
/// Kui server seadistatakse programmi töö ajal (Seaded → Server ja failid → Salvesta), kutsub SettingsPage <see cref="Schedule"/> uuesti.
/// </summary>
internal static class UsageConsentStrip
{
    private static bool _pending, _shown;

    private static string L(string et, string en) => DialogKit.L(et, en);

    /// <summary>App: peaakna esimesel laadimisel. Riba tuleb mõne sekundi pärast (pärast muid käivitusteateid).</summary>
    public static void Schedule(Window main)
    {
        if (_pending || _shown || !UsageTelemetry.IsStarted) return;
        _pending = true;
        var timer = new DispatcherTimer(DispatcherPriority.ApplicationIdle, main.Dispatcher) { Interval = TimeSpan.FromSeconds(4) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            _pending = false;
            try
            {
                if (!main.IsLoaded || !UsageTelemetry.ServerConfigured || LocalSettings.Load().UsageDataEnabled != null) return;
                _shown = Show(main) != null;
            }
            catch (Exception ex) { AppLogger.LogException("Kasutusandmed", ex, "Nõusoleku küsimus"); }
        };
        timer.Start();
    }

    /// <summary>Lisab riba peaakna sisu paneelile; null = sisu ei ole paneel.</summary>
    public static FrameworkElement? Show(Window main)
    {
        if (main.Content is not Panel root) return null;
        var panel = new StackPanel { MaxWidth = 520 };
        var title = new TextBlock
        {
            Text = L("Kas lubad saata anonüümset/isikustatud kasutusstatistikat ettevõtte serverisse, et programmi parandada?",
                "Do you allow sending anonymous/personal usage statistics to the company server to improve the program?"),
            TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold, FontSize = 13,
        };
        title.SetResourceReference(TextBlock.ForegroundProperty, "Theme.Named.TextBrush");
        panel.Children.Add(title);
        var info = new TextBlock
        {
            Text = L("Kogutakse: avatud lehed ja nende aeg, vajutatud nupud ja menüüd, toimingute kestus (nt nesting ja import), vigade liik ja koht (ilma veateateta) ja programmi versioon.\n"
                     + "Ei koguta: jooniseid, failinimesid, kliente, hindu ega sisestatud teksti. „Luba anonüümselt” saadab ilma kasutajanimeta. Valikut saab muuta: Seaded → Kasutusandmed.",
                "Collected: opened pages and time spent, pressed buttons and menus, duration of operations (e.g. nesting and import), error type and place (without the message) and the program version.\n"
                     + "Not collected: drawings, file names, customers, prices or typed text. „Allow anonymously” sends without the user name. You can change this in Settings → Usage data."),
            TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 6, 0, 10),
        };
        info.SetResourceReference(TextBlock.ForegroundProperty, "Theme.Named.Text2Brush");
        panel.Children.Add(info);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        Button MakeButton(string name, string text, string style)
        {
            var b = new Button { Name = name, Content = text, MinWidth = 90, Height = 30, Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(12, 0, 12, 0) };
            b.SetResourceReference(FrameworkElement.StyleProperty, style);
            buttons.Children.Add(b);
            return b;
        }
        var allow = MakeButton("BtnUsageConsentAllow", L("Luba", "Allow"), "PrimaryButtonStyle");
        var anonymous = MakeButton("BtnUsageConsentAnonymous", L("Luba anonüümselt", "Allow anonymously"), "GhostButtonStyle");
        var deny = MakeButton("BtnUsageConsentDeny", L("Ei luba", "Do not allow"), "GhostButtonStyle");
        panel.Children.Add(buttons);

        var close = new Button
        {
            Content = "✕", Width = 26, Height = 26, Margin = new Thickness(12, 0, 0, 0), Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Top,
            BorderThickness = new Thickness(0), ToolTip = L("Sulge (küsitakse järgmisel käivitusel uuesti)", "Close (asked again at the next start)"),
            Cursor = System.Windows.Input.Cursors.Hand,
        };
        close.SetResourceReference(Control.BackgroundProperty, "Theme.Named.PanelBrush");
        close.SetResourceReference(Control.ForegroundProperty, "Theme.Named.MutedBrush");
        var content = new DockPanel();
        DockPanel.SetDock(close, Dock.Right);
        content.Children.Add(close);
        content.Children.Add(panel);

        var strip = new Border
        {
            Child = content, Padding = new Thickness(16, 12, 10, 12), Margin = new Thickness(18, 0, 0, 40), CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom,
            SnapsToDevicePixels = true,
        };
        strip.SetResourceReference(Border.BackgroundProperty, "Theme.Named.PanelBrush");
        strip.SetResourceReference(Border.BorderBrushProperty, "Theme.Named.AccentBrush");
        if (root is Grid grid)
        {
            Grid.SetRowSpan(strip, Math.Max(1, grid.RowDefinitions.Count));
            Grid.SetColumnSpan(strip, Math.Max(1, grid.ColumnDefinitions.Count));
        }
        Panel.SetZIndex(strip, 1000);

        void Answer(bool? enabled, bool anon)
        {
            root.Children.Remove(strip);
            if (enabled == null) return;
            string? error = UsageTelemetry.SetConsent(enabled, anon);
            if (error != null) AppLogger.Log("Kasutusandmed", "Valikut ei saanud salvestada: " + error);
        }
        allow.Click += (_, _) => Answer(true, false);
        anonymous.Click += (_, _) => Answer(true, true);
        deny.Click += (_, _) => Answer(false, false);
        close.Click += (_, _) => Answer(null, false);
        root.Children.Add(strip);
        return strip;
    }
}
