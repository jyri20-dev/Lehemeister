using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using FinestSteelCalculator.App.Wpf;
using FinestSteelCalculator.App.Wpf.Common;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.App.Wpf.Views;
using FinestSteelCalculator.App.Wpf.Views.Settings;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Persistence;

/// <summary>
/// 2.7.17 Seaded → vahekaart „Jõudlus” (PerformanceTab): vahekaart on Seadete lehel, iga väli on nimega element, read „Praegu
/// lubatud: …” ja „Mootor kasutab kuni N tuuma” muutuvad kohe, vigane väli märgitakse ja leht ei salvesta, „Taasta
/// vaikeväärtused”, automaatsalvestus settings.json-i (ajutine ConfigData koopia), tõlked, SystemInfoProvider ja
/// PerformanceApplier. Arvuti andmed on testis kindlad arvud (32 GB, vaba 20 GB, 20 tuuma); ühtegi dialoogi ega akent ei avata.
/// </summary>
sealed class PerformanceTabSmoke : ISmokeSection
{
    private const long Gb = 1024L * 1024 * 1024;

    public string Title => "performance tab (Seaded → Jõudlus)";

    public void Run(SmokeContext ctx)
    {
        var check = ctx.Check;
        var repo = (ISettingsRepository)ctx.Services[typeof(ISettingsRepository)];
        int windowsBefore = Application.Current?.Windows.Count ?? 0;
        var fixedInfo = new SystemInfo(32 * Gb, 20 * Gb, 20, new[] { "NVIDIA RTX A2000", "Intel(R) UHD Graphics" }, 2, "Default");

        // ── Vahekaart on Seadete lehel (viies; Jüri lisas „Materjalifilter” teiseks), kolmas vahekaart on „Lõikeaeg ja inimfaktor” ──
        var page = new SettingsPage(repo);
        ctx.Exercise(page);
        var tabs = (TabControl)page.FindName("SettingsTabs");
        var headers = tabs.Items.OfType<TabItem>().Select(t => t.Header as string).ToList();
        var tabItem = tabs.Items.OfType<TabItem>().FirstOrDefault(t => (t.Header as string) == PerformanceTab.TabHeader);
        check(PerformanceTab.TabHeader == "Jõudlus" && tabItem?.Content is PerformanceTab && ReferenceEquals(page.FindName("PerfTab"), tabItem.Content)
              && headers.SequenceEqual(new[] { "Üldine ja hinnastamine", "Materjalifilter", CutTimeHumanFactorTab.TabHeader, "Nesting ja eksport", "Jõudlus", "Server ja failid", "Paigutused", "Monitor ERP", "Kasutusandmed" }),
            "settings page: „Jõudlus” is a Seaded tab with the PerformanceTab user control (tabs: " + string.Join(" | ", headers) + ")");

        // ── Iga väli on nimega element ──
        var tab = new PerformanceTab { SystemInfoSource = () => fixedInfo, GpuNamesSource = null };
        ctx.Exercise(tab);
        var named = new (string Name, Type Type)[]
        {
            ("TxtSysMemory", typeof(TextBlock)), ("TxtSysCores", typeof(TextBlock)), ("TxtSysGpu", typeof(TextBlock)), ("TxtSysRenderTier", typeof(TextBlock)),
            ("TxtSysRenderMode", typeof(TextBlock)), ("BtnRefreshSystemInfo", typeof(Button)),
            ("RbMemAuto", typeof(RadioButton)), ("RbMemPercent", typeof(RadioButton)), ("RbMemMb", typeof(RadioButton)), ("TxtMemPct", typeof(TextBox)),
            ("TxtMemMb", typeof(TextBox)), ("TxtMemNow", typeof(TextBlock)),
            ("RbCpuAuto", typeof(RadioButton)), ("RbCpuCount", typeof(RadioButton)), ("TxtCpuReserve", typeof(TextBox)), ("TxtCpuCount", typeof(TextBox)),
            ("CbPriority", typeof(ComboBox)), ("TxtCpuNow", typeof(TextBlock)),
            ("CbRenderMode", typeof(ComboBox)), ("LblGpuHonestNote", typeof(TextBlock)), ("LblRenderRestart", typeof(TextBlock)), ("TxtRenderNow", typeof(TextBlock)),
            ("TxtRedrawMs", typeof(TextBox)), ("TxtHeartbeat", typeof(TextBox)), ("TxtFailedRuns", typeof(TextBox)),
            ("BtnRestoreDefaults", typeof(Button)), ("TxtPerfStatus", typeof(TextBlock)),
            ("SystemCard", typeof(Border)), ("MemoryCard", typeof(Border)), ("CpuCard", typeof(Border)), ("GraphicsCard", typeof(Border)), ("RedrawCard", typeof(Border)),
        };
        var missing = named.Where(n => tab.FindName(n.Name) is not { } e || !n.Type.IsInstanceOfType(e)).Select(n => n.Name).ToList();
        check(missing.Count == 0, $"performance tab: every control has a named element of the expected type ({named.Length} names)" + (missing.Count == 0 ? "" : ": missing " + string.Join(", ", missing)));
        // perf_failed_runs_keep = 0 saves no new evidence and never deletes the existing folders: the label's tooltip says so, in both languages.
        var keepLabel = LogicalDescendants(tab).OfType<TextBlock>().FirstOrDefault(t => t.Text == "Ebaõnnestunud nestingu tõendikaustu hoitakse alles");
        string keepTip = keepLabel?.ToolTip as string ?? string.Empty;
        string keepTipEn = UiLanguage.Translate(keepTip, "en");
        check(keepTip.EndsWith("0 = uusi ei salvestata, olemasolevaid kaustu ei kustutata.", StringComparison.Ordinal)
              && keepTipEn.EndsWith("0 = new ones are not saved, existing folders are not deleted.", StringComparison.Ordinal) && !keepTipEn.Contains("Ebaõnnestunud"),
            $"performance tab: the tooltip of the evidence-folder count says that 0 saves no new folder and deletes none, in English too („{keepTip}” / „{keepTipEn}”)");
        T Find<T>(string name) where T : class => (T)tab.FindName(name);
        var rbMemAuto = Find<RadioButton>("RbMemAuto"); var rbMemPct = Find<RadioButton>("RbMemPercent"); var rbMemMb = Find<RadioButton>("RbMemMb");
        var txtMemPct = Find<TextBox>("TxtMemPct"); var txtMemMb = Find<TextBox>("TxtMemMb"); var memNow = Find<TextBlock>("TxtMemNow");
        var rbCpuAuto = Find<RadioButton>("RbCpuAuto"); var rbCpuCount = Find<RadioButton>("RbCpuCount");
        var txtReserve = Find<TextBox>("TxtCpuReserve"); var txtCount = Find<TextBox>("TxtCpuCount"); var cpuNow = Find<TextBlock>("TxtCpuNow");
        var cbPriority = Find<ComboBox>("CbPriority"); var cbRender = Find<ComboBox>("CbRenderMode"); var renderNow = Find<TextBlock>("TxtRenderNow");
        var txtRedraw = Find<TextBox>("TxtRedrawMs"); var txtHeartbeat = Find<TextBox>("TxtHeartbeat"); var txtKeep = Find<TextBox>("TxtFailedRuns");
        var status = Find<TextBlock>("TxtPerfStatus");

        // Enne ShowSettings kutset (väljad täitmata) ei muuda TryReadSettings midagi.
        var untouched = new AppSettings { PerfNestMemoryMb = 7777 };
        check(tab.TryReadSettings(untouched) && untouched.PerfNestMemoryMb == 7777, "performance tab: TryReadSettings before the fields are filled changes nothing and does not refuse the page's save");

        // ── Vaikeväärtused, arvuti andmed, selgitavad read ──
        int changes = 0;
        tab.SettingsFieldChanged += (_, _) => changes++;
        var settings = new AppSettings();
        tab.ShowSettings(settings);
        string Tag(ComboBox combo) => (string)((ComboBoxItem)combo.SelectedItem).Tag;
        check(rbMemAuto.IsChecked == true && txtMemPct.Text == "50" && txtMemMb.Text == "4096" && !txtMemPct.IsEnabled && !txtMemMb.IsEnabled
              && rbCpuAuto.IsChecked == true && txtReserve.Text == "1" && txtReserve.IsEnabled && txtCount.Text == "4" && !txtCount.IsEnabled
              && Tag(cbPriority) == "below_normal" && Tag(cbRender) == "auto" && txtRedraw.Text == "500" && txtHeartbeat.Text == "10" && txtKeep.Text == "5" && changes == 0,
            "performance tab: defaults shown (auto / 50 / 4096, auto / reserve 1 / 4, below_normal, auto, 500, 10, 5); fields of the other mode are disabled; filling raises no change");
        check(Find<TextBlock>("TxtSysMemory").Text == "32,0 GB kokku, 20,0 GB vaba" && Find<TextBlock>("TxtSysCores").Text == "20"
              && Find<TextBlock>("TxtSysGpu").Text == "NVIDIA RTX A2000; Intel(R) UHD Graphics" && Find<TextBlock>("TxtSysRenderTier").Text.StartsWith("2 – ")
              && Find<TextBlock>("TxtSysRenderMode").Text.StartsWith("Default – "),
            "performance tab „Arvuti”: RAM total / free, logical cores, graphics card names, WPF render tier and current render mode");
        check(memNow.Text == "Praegu lubatud: 16,0 GB (arvutis 32,0 GB, vaba 20,0 GB)"
              && cpuNow.Text == "Mootor kasutab kuni 19 loogilist tuuma (arvutis 20), prioriteet alla tavalise"
              && renderNow.Text.Contains("WPF otsustab") && renderNow.Text.EndsWith("kehtib praegu."),
            $"performance tab live lines with defaults: „{memNow.Text}” / „{cpuNow.Text}”");
        check(Find<TextBlock>("LblGpuHonestNote").Text == "Graafikakaarti kasutatakse ainult akna joonistamiseks. Nestingu ja lõikeaja arvutus käib protsessoril – graafikakaart seda ei kiirenda."
              && Find<TextBlock>("LblRenderRestart").Text == "Muudatus rakendub järgmisel käivitusel.",
            "performance tab „Graafika”: the honest note (the graphics card does not speed up nesting or the cut time) and „rakendub järgmisel käivitusel”");

        // ── Mälu: protsent ja MB – rida muutub kohe, väli lülitub sisse ──
        rbMemPct.IsChecked = true;
        txtMemPct.Text = "25";
        check(txtMemPct.IsEnabled && !txtMemMb.IsEnabled && memNow.Text == "Praegu lubatud: 8,0 GB (arvutis 32,0 GB, vaba 20,0 GB)" && changes >= 2,
            $"performance tab memory percent 25 → live line „{memNow.Text}”, the change event is raised");
        rbMemMb.IsChecked = true;
        txtMemMb.Text = "2048";
        check(!txtMemPct.IsEnabled && txtMemMb.IsEnabled && memNow.Text == "Praegu lubatud: 2,0 GB (arvutis 32,0 GB, vaba 20,0 GB)",
            $"performance tab memory 2048 MB → live line „{memNow.Text}”");

        // ── Vigane väli: märgitakse kohe, rida jääb viimase kehtiva juurde, TryReadSettings keeldub ja ei muuda midagi ──
        txtMemMb.Text = "100";
        var target = new AppSettings();
        bool refused = !tab.TryReadSettings(target);
        check(InputFeedback.IsMarked(txtMemMb) && refused && target.PerfNestMemoryMode == "auto" && target.PerfNestMemoryMb == 4096 && status.Text.Length > 0
              && memNow.Text.StartsWith("Praegu lubatud: "),
            "performance tab: 100 MB (below 512) is marked at once, the status says so, TryReadSettings refuses and writes nothing");
        txtMemMb.Text = "abc";
        check(InputFeedback.IsMarked(txtMemMb) && !tab.TryReadSettings(target), "performance tab: text in a number field is marked and refused");
        txtMemMb.Text = "8192";
        check(!InputFeedback.IsMarked(txtMemMb) && status.Text.Length == 0 && memNow.Text == "Praegu lubatud: 8,0 GB (arvutis 32,0 GB, vaba 20,0 GB)",
            "performance tab: a corrected field loses the mark and the live line follows (8192 MB → 8,0 GB)");

        // ── Ülevaatus (voor 1): vigane väärtus valimata režiimi väljal ei tohi salvestust blokeerida (halli välja ei saa parandada) ──
        int changesBeforeSwitch = changes;
        txtMemMb.Text = "abc";
        bool refusedWhileSelected = InputFeedback.IsMarked(txtMemMb) && !tab.TryReadSettings(new AppSettings()) && status.Text.Length > 0;
        rbMemAuto.IsChecked = true;
        var afterSwitch = new AppSettings { PerfNestMemoryMode = "mb", PerfNestMemoryMb = 7777 };
        bool readAfterSwitch = tab.TryReadSettings(afterSwitch);
        check(refusedWhileSelected && readAfterSwitch && !txtMemMb.IsEnabled && !InputFeedback.IsMarked(txtMemMb) && txtMemMb.Text == "8192" && status.Text.Length == 0
              && afterSwitch.PerfNestMemoryMode == "auto" && afterSwitch.PerfNestMemoryMb == 8192 && changes > changesBeforeSwitch
              && memNow.Text == "Praegu lubatud: 16,0 GB (arvutis 32,0 GB, vaba 20,0 GB)",
            $"performance tab: invalid MB (\"abc\"), then „Automaatne” → the greyed field gets its last valid value back (shown „{txtMemMb.Text}”), no mark, no status, TryReadSettings accepts and the MB value stays 8192");
        txtMemMb.Text = "";                              // hall väli muudetakse koodist vigaseks: taastub kohe, salvestus ei blokeeru
        rbMemPct.IsChecked = true;
        txtMemPct.Text = "5";
        bool pctMarked = InputFeedback.IsMarked(txtMemPct);
        rbMemMb.IsChecked = true;
        var afterPct = new AppSettings();
        check(txtMemMb.Text == "8192" && pctMarked && !InputFeedback.IsMarked(txtMemPct) && !txtMemPct.IsEnabled && txtMemPct.Text == "25"
              && tab.TryReadSettings(afterPct) && afterPct.PerfNestMemoryMode == "mb" && afterPct.PerfNestMemoryPct == 25 && afterPct.PerfNestMemoryMb == 8192 && status.Text.Length == 0,
            "performance tab: the same for the percent field (5 % marked while selected; after switching to „Kindel maht” it shows 25 again and the save is not blocked)");

        // ── Tume teema: märgitud välja tekst peab olema loetav (hele punakas taust → tume tekst; välja enda värvid tulevad teemast) ──
        static double Luminance(Brush? brush) => brush is SolidColorBrush b ? (0.2126 * b.Color.R + 0.7152 * b.Color.G + 0.0722 * b.Color.B) / 255.0 : -1;
        bool wasDark = ThemeService.IsDark;
        try
        {
            ThemeService.Apply("dark");
            var dark = new PerformanceTab { SystemInfoSource = () => fixedInfo, GpuNamesSource = null };
            ctx.Exercise(dark);
            dark.ShowSettings(new AppSettings());
            var darkBox = (TextBox)dark.FindName("TxtRedrawMs");
            ctx.Exercise(dark);
            double ownText = Luminance(darkBox.Foreground);
            darkBox.Text = "1";
            double markedBackground = Luminance(darkBox.Background), markedText = Luminance(darkBox.Foreground);
            darkBox.Text = "500";
            check(ownText > 0.6 && InputFeedback.IsMarked(darkBox) == false && markedBackground > 0.8 && markedText >= 0 && markedText < 0.3
                  && darkBox.ReadLocalValue(Control.ForegroundProperty) == DependencyProperty.UnsetValue && darkBox.ReadLocalValue(Control.BackgroundProperty) == DependencyProperty.UnsetValue
                  && Math.Abs(Luminance(darkBox.Foreground) - ownText) < 1e-9,
                $"InputFeedback in the dark theme: a marked field has dark text on its light red background (own text {ownText:0.00}; marked background {markedBackground:0.00}, text {markedText:0.00}) and the field's own colours return when corrected");

            // Ülevaatus (voor 2): Seadete lehe valitud vahekaardi päis oli tumedas teemas valge taustaga hele tekst (loetamatu).
            static double Relative(Brush? brush)
            {
                if (brush is not SolidColorBrush b) return -1;
                static double Lin(byte v) { double c = v / 255.0; return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4); }
                return 0.2126 * Lin(b.Color.R) + 0.7152 * Lin(b.Color.G) + 0.0722 * Lin(b.Color.B);
            }
            static double Ratio(Brush? a, Brush? b)
            {
                double x = Relative(a), y = Relative(b);
                if (x < 0 || y < 0) return 0;
                return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
            }
            (double Ratio, double BackgroundLuminance) SelectedTabHeader(string theme)
            {
                ThemeService.Apply(theme);
                var themed = new SettingsPage(repo);
                ctx.Exercise(themed);
                var themedTabs = (TabControl)themed.FindName("SettingsTabs");
                var item = themedTabs.Items.OfType<TabItem>().First(t => (t.Header as string) == PerformanceTab.TabHeader);
                themedTabs.SelectedItem = item;
                ctx.Exercise(themed);
                item.ApplyTemplate();
                // Päriselt joonistatav taust on malli äärise taust (Windowsi vaikemall tegi valitud vahekaardi alati valgeks).
                var drawn = item.Template?.FindName("Bd", item) as Border;
                return (Ratio(item.Foreground, drawn?.Background), Luminance(drawn?.Background));
            }
            var darkHeader = SelectedTabHeader("dark");
            var lightHeader = SelectedTabHeader("light");
            check(darkHeader.Ratio >= 4.5 && darkHeader.BackgroundLuminance < 0.3 && lightHeader.Ratio >= 4.5 && lightHeader.BackgroundLuminance > 0.99,
                $"settings page: the selected tab header is readable in both themes (contrast dark {darkHeader.Ratio:0.0}:1 on a dark tab, light {lightHeader.Ratio:0.0}:1 on the unchanged white tab)");

            // Hover on an unselected tab must show: the template's hover brush was almost the resting one (light EBF4FF vs EDF3FA) or the
            // very same (dark: both #213247). The real template trigger is driven through WPF's read-only IsMouseOver key.
            var mouseOverKey = (DependencyPropertyKey)typeof(UIElement).GetField("IsMouseOverPropertyKey", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
            static int Apart(Color a, Color b) => Math.Max(Math.Abs(a.R - b.R), Math.Max(Math.Abs(a.G - b.G), Math.Abs(a.B - b.B)));
            (Color Resting, Color Hover, Color Selected, double HoverRatio) TabStates(string theme)
            {
                ThemeService.Apply(theme);
                var themed = new SettingsPage(repo);
                ctx.Exercise(themed);
                var themedTabs = (TabControl)themed.FindName("SettingsTabs");
                var all = themedTabs.Items.OfType<TabItem>().ToList();
                var chosen = all.First(t => (t.Header as string) == PerformanceTab.TabHeader);
                themedTabs.SelectedItem = chosen;
                ctx.Exercise(themed);
                var unselected = all.First(t => !ReferenceEquals(t, chosen));
                unselected.ApplyTemplate();
                chosen.ApplyTemplate();
                var unselectedBd = (Border)unselected.Template.FindName("Bd", unselected);
                var selectedBd = (Border)chosen.Template.FindName("Bd", chosen);
                Color rest = ((SolidColorBrush)unselectedBd.Background).Color;
                unselected.SetValue(mouseOverKey, true);
                themed.UpdateLayout();
                Color hover = ((SolidColorBrush)unselectedBd.Background).Color;
                double ratio = Ratio(unselected.Foreground, unselectedBd.Background);
                unselected.SetValue(mouseOverKey, false);
                return (rest, hover, ((SolidColorBrush)selectedBd.Background).Color, ratio);
            }
            var darkTab = TabStates("dark");
            var lightTab = TabStates("light");
            check(Apart(darkTab.Resting, darkTab.Hover) >= 12 && Apart(darkTab.Hover, darkTab.Selected) >= 12 && darkTab.HoverRatio >= 4.5
                  && Apart(lightTab.Resting, lightTab.Hover) >= 12 && Apart(lightTab.Hover, lightTab.Selected) >= 12 && lightTab.HoverRatio >= 4.5,
                $"settings page: an unselected tab shows a visibly different background under the mouse in both themes "
                + $"(dark rest {darkTab.Resting} → hover {darkTab.Hover}, selected {darkTab.Selected}, contrast {darkTab.HoverRatio:0.0}:1; "
                + $"light rest {lightTab.Resting} → hover {lightTab.Hover}, selected {lightTab.Selected}, contrast {lightTab.HoverRatio:0.0}:1)");
        }
        finally { ThemeService.Apply(wasDark ? "dark" : "light"); }

        // ── Protsessor: reserv, kindel arv, prioriteet ──
        txtReserve.Text = "4";
        string reserve4 = cpuNow.Text;
        rbCpuCount.IsChecked = true;
        txtCount.Text = "6";
        cbPriority.SelectedIndex = 2;
        check(reserve4.StartsWith("Mootor kasutab kuni 16 loogilist tuuma") && txtCount.IsEnabled && !txtReserve.IsEnabled
              && cpuNow.Text.StartsWith("Mootor kasutab kuni 6 loogilist tuuma (arvutis 20), prioriteet madalaim")
              && (string)rbCpuCount.Content == "Kindel arv loogilisi tuumi",
            $"performance tab processor: reserve 4 → 16 logical cores; fixed 6 with priority idle → „{cpuNow.Text}”; the radio says logical cores");
        txtCount.Text = "0";
        check(InputFeedback.IsMarked(txtCount) && cpuNow.Text.StartsWith("Mootor kasutab kuni ")
              && ((string)txtCount.ToolTip).StartsWith("Loogiliste tuumade arv peab olema täisarv 1…256"), "performance tab: 0 cores is marked (1–256)");
        // Valimata režiimi väli (tuumade arv / reserv): vigane sisu ei jää halli välja ega blokeeri salvestust.
        rbCpuAuto.IsChecked = true;
        bool countRestored = txtCount.Text == "6" && !txtCount.IsEnabled && !InputFeedback.IsMarked(txtCount) && tab.TryReadSettings(new AppSettings());
        txtReserve.Text = "99";
        bool reserveMarked = InputFeedback.IsMarked(txtReserve) && !tab.TryReadSettings(new AppSettings());
        rbCpuCount.IsChecked = true;
        var afterCpu = new AppSettings();
        check(countRestored && reserveMarked && txtReserve.Text == "4" && !txtReserve.IsEnabled && !InputFeedback.IsMarked(txtReserve)
              && tab.TryReadSettings(afterCpu) && afterCpu.PerfNestCpuMode == "count" && afterCpu.PerfNestCpuCount == 6 && afterCpu.PerfNestCpuReserve == 4 && status.Text.Length == 0,
            "performance tab: an invalid core count / reserve left in the field of the unselected mode is replaced by the last valid value (6 / 4) and does not block the save");
        txtCount.Text = "6";

        // ── Graafika: tarkvaraline → rakendub järgmisel käivitusel ──
        cbRender.SelectedIndex = 2;
        check(renderNow.Text.Contains("tarkvaraline") && renderNow.Text.Contains("rakendub järgmisel käivitusel") && renderNow.Text.Contains("praegu: WPF otsustab"),
            $"performance tab render mode software → „{renderNow.Text}”");

        // ── Joonistamine ja logi: elumärk 0 = väljas, 3 on viga, 5 on lubatud ──
        txtHeartbeat.Text = "3";
        bool threeMarked = InputFeedback.IsMarked(txtHeartbeat);
        txtHeartbeat.Text = "0";
        bool zeroOk = !InputFeedback.IsMarked(txtHeartbeat);
        txtHeartbeat.Text = "5";
        txtRedraw.Text = "750";
        txtKeep.Text = "12";
        check(threeMarked && zeroOk && !InputFeedback.IsMarked(txtHeartbeat) && !InputFeedback.IsMarked(txtRedraw) && !InputFeedback.IsMarked(txtKeep),
            "performance tab: heartbeat 3 is marked, 0 (off) and 5 are accepted");

        // ── Kõik 11 välja loetakse seadetesse ──
        bool read = tab.TryReadSettings(target);
        check(read && target.PerfNestMemoryMode == "mb" && target.PerfNestMemoryPct == 25 && target.PerfNestMemoryMb == 8192 && target.PerfNestCpuMode == "count"
              && target.PerfNestCpuCount == 6 && target.PerfNestCpuReserve == 4 && target.PerfNestPriority == "idle" && target.PerfRenderMode == "software"
              && target.PerfRedrawMinIntervalMs == 750 && target.PerfLogHeartbeatS == 5 && target.PerfFailedRunsKeep == 12,
            "performance tab: TryReadSettings writes all 11 values (mb / 25 / 8192, count / 6 / 4, idle, software, 750, 5, 12)");

        // ── Värskenda: arvuti andmed loetakse uuesti ──
        tab.SystemInfoSource = () => fixedInfo with { FreeMemoryBytes = 6 * Gb };
        Find<Button>("BtnRefreshSystemInfo").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        check(Find<TextBlock>("TxtSysMemory").Text == "32,0 GB kokku, 6,0 GB vaba" && memNow.Text.Contains("vaba 6,0 GB") && memNow.Text.Contains("rohkem kui praegu vaba"),
            $"performance tab „Värskenda”: free memory re-read, the live line warns that 8 GB is more than is free („{memNow.Text}”)");
        tab.SystemInfoSource = () => fixedInfo;

        // ── Taasta vaikeväärtused (nupp, dialoogita) ──
        int before = changes;
        Find<Button>("BtnRestoreDefaults").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        var restored = new AppSettings { PerfNestMemoryMode = "mb", PerfNestCpuCount = 99, MarginPct = 33 };
        bool restoredRead = tab.TryReadSettings(restored);
        var d = new AppSettings();
        check(restoredRead && changes > before && rbMemAuto.IsChecked == true && rbCpuAuto.IsChecked == true && txtMemMb.Text == "4096" && txtHeartbeat.Text == "10"
              && restored.PerfNestMemoryMode == d.PerfNestMemoryMode && restored.PerfNestMemoryPct == d.PerfNestMemoryPct && restored.PerfNestMemoryMb == d.PerfNestMemoryMb
              && restored.PerfNestCpuMode == d.PerfNestCpuMode && restored.PerfNestCpuCount == d.PerfNestCpuCount && restored.PerfNestCpuReserve == d.PerfNestCpuReserve
              && restored.PerfNestPriority == d.PerfNestPriority && restored.PerfRenderMode == d.PerfRenderMode && restored.PerfRedrawMinIntervalMs == d.PerfRedrawMinIntervalMs
              && restored.PerfLogHeartbeatS == d.PerfLogHeartbeatS && restored.PerfFailedRunsKeep == d.PerfFailedRunsKeep && restored.MarginPct == 33
              && status.Text.StartsWith("Vaikeväärtused taastatud") && memNow.Text == "Praegu lubatud: 16,0 GB (arvutis 32,0 GB, vaba 20,0 GB)",
            "performance tab „Taasta vaikeväärtused”: all 11 fields back to defaults, the change event is raised (autosave), other settings untouched, no dialog");

        // ── Vahemikust väljas seaded näidatakse lähima lubatud väärtusena; tundmatu režiim = vaikeväärtus ──
        tab.ShowSettings(new AppSettings { PerfNestMemoryMode = "x", PerfNestMemoryPct = 500, PerfNestMemoryMb = 1, PerfNestCpuMode = "x", PerfNestCpuCount = 9999,
            PerfNestCpuReserve = 99, PerfNestPriority = "x", PerfRenderMode = "x", PerfRedrawMinIntervalMs = 1, PerfLogHeartbeatS = 2, PerfFailedRunsKeep = 999 });
        check(rbMemAuto.IsChecked == true && txtMemPct.Text == "90" && txtMemMb.Text == "512" && rbCpuAuto.IsChecked == true && txtCount.Text == "256" && txtReserve.Text == "8"
              && Tag(cbPriority) == "below_normal" && Tag(cbRender) == "auto" && txtRedraw.Text == "100" && txtHeartbeat.Text == "5" && txtKeep.Text == "50"
              && tab.TryReadSettings(new AppSettings()),
            "performance tab: out-of-range settings are shown as the nearest allowed value (what the calculation uses) and the page stays saveable");

        // ── Graafikakaardi nimed taustal; allikata „ei õnnestunud lugeda” ──
        var slow = new PerformanceTab { SystemInfoSource = () => fixedInfo with { GpuNames = Array.Empty<string>() }, GpuNamesSource = () => Task.FromResult<IReadOnlyList<string>>(new[] { "Testkaart 9000" }) };
        ctx.Exercise(slow);
        slow.ShowSettings(new AppSettings());
        PumpFor(0.1);
        var none = new PerformanceTab { SystemInfoSource = () => fixedInfo with { GpuNames = Array.Empty<string>(), PhysicalMemoryBytes = 0, FreeMemoryBytes = 0 }, GpuNamesSource = null };
        ctx.Exercise(none);
        none.ShowSettings(new AppSettings());
        check(((TextBlock)slow.FindName("TxtSysGpu")).Text == "Testkaart 9000" && ((TextBlock)none.FindName("TxtSysGpu")).Text == "ei õnnestunud lugeda"
              && ((TextBlock)none.FindName("TxtSysMemory")).Text == "ei õnnestunud lugeda"
              && ((TextBlock)none.FindName("TxtMemNow")).Text == "Praegu lubatud: 4,0 GB (arvuti mälu ei õnnestunud lugeda)",
            "performance tab: graphics card names arrive in the background; without them (and without memory data) the tab says so and uses 4096 MB");
        // WMI ja varuvariant ei andnud midagi (tühi loend, hiljem): „loen…” ei jää rippuma.
        var pendingNames = new TaskCompletionSource<IReadOnlyList<string>>();
        var empty = new PerformanceTab { SystemInfoSource = () => fixedInfo with { GpuNames = Array.Empty<string>() }, GpuNamesSource = () => pendingNames.Task };
        ctx.Exercise(empty);
        var savedContext = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        try
        {
            empty.ShowSettings(new AppSettings());
            string whileReading = ((TextBlock)empty.FindName("TxtSysGpu")).Text;
            pendingNames.SetResult(Array.Empty<string>());
            PumpFor(0.2);
            check(whileReading == "loen…" && ((TextBlock)empty.FindName("TxtSysGpu")).Text == "ei õnnestunud lugeda",
                "performance tab: while the graphics card names are being read the row says „loen…”; an empty answer turns it into „ei õnnestunud lugeda”");
        }
        finally { SynchronizationContext.SetSynchronizationContext(savedContext); }

        // ── Inglise keel: selgitavad read ja tõlked ──
        var english = new PerformanceTab { SystemInfoSource = () => fixedInfo, GpuNamesSource = null };
        ctx.Exercise(english);
        english.ShowSettings(new AppSettings { Language = "en" });
        UiLanguage.Apply(english, "en");
        var englishHeader = LogicalDescendants(english).OfType<TextBlock>().Select(t => t.Text).ToList();
        check(((TextBlock)english.FindName("TxtMemNow")).Text == "Allowed now: 16.0 GB (PC has 32.0 GB, 20.0 GB free)"
              && ((TextBlock)english.FindName("TxtCpuNow")).Text.StartsWith("The engine uses up to 19 logical cores")
              && ((TextBlock)english.FindName("TxtSysMemory")).Text == "32.0 GB in total, 20.0 GB free"
              && englishHeader.Contains("NESTING ENGINE MEMORY") && englishHeader.Contains("The change takes effect at the next start.")
              && (string)((Button)english.FindName("BtnRestoreDefaults")).Content == "Restore defaults",
            "performance tab in English: live lines, system info and labels are English");
        var untranslated = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var dictionary = (Dictionary<string, string>)typeof(UiLanguage).GetField("English2717Perf", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        void Text(string? value)
        {
            if (string.IsNullOrWhiteSpace(value) || !value.Any(char.IsLetter) || !seen.Add(value)) return;
            if (UiLanguage.Translate(value, "en") == value && !dictionary.ContainsKey(value)) untranslated.Add(value);
        }
        var estonian = new PerformanceTab();
        foreach (var element in LogicalDescendants(estonian).OfType<FrameworkElement>())
        {
            if (element.Name.StartsWith("Txt", StringComparison.Ordinal) && element is TextBlock) continue;   // väärtused ja olekutekstid täidab kood
            if (element is TextBlock tb) Text(tb.Text);
            if (element is ContentControl cc && cc.Content is string content) Text(content);
            if (element is HeaderedContentControl hc && hc.Header is string header) Text(header);
            if (element.ToolTip is string tip) Text(tip);
        }
        check(untranslated.Count == 0 && seen.Count >= 40, $"performance tab: every text has an English translation ({seen.Count} texts)"
            + (untranslated.Count == 0 ? "" : ": untranslated " + string.Join(" | ", untranslated.Take(40))));
        check(UiLanguage.Translate(PerformanceTab.TabHeader, "en") == "Performance"
              && UiLanguage.Translate("Mälu maht peab olema täisarv 512…262144 MB.", "en") == "The memory amount must be a whole number 512…262144 MB."
              && UiLanguage.Translate("Paranda punasega märgitud väljad – muudatusi ei salvestata enne.", "en").StartsWith("Correct the fields")
              && UiLanguage.Translate(BackupRestoreDialog.ReasonText("pre-2.7.17"), "en") == "before upgrade 2.7.17"
              && BackupRestoreDialog.ReasonText("pre-2.7.16") == "enne uuendust 2.7.16" && BackupRestoreDialog.ReasonText("pre-2.7.17_2") == "enne uuendust 2.7.17"
              && BackupRestoreDialog.ReasonText("pre-import") == "enne seadete importi"
              && UiLanguage.Translate("Lõikeaeg ja inimfaktor", "en") == "Cutting time and human factor",
            "UiLanguage.Perf2717: tab header, field messages and the pre-2.7.17 backup label are translated; the 2.7.16 part files still register");
        // Ülevaatus (voor 2): mootor ei „näe” tuumasid – oma lõimed töötavad ainult lubatud tuumadel (afiinsusmask).
        var coreHint = LogicalDescendants(estonian).OfType<TextBlock>().Select(t => t.Text).FirstOrDefault(t => t.StartsWith("Mootoril endal lõimede arvu seadet ei ole", StringComparison.Ordinal));
        string coreHintEn = coreHint == null ? "" : UiLanguage.Translate(coreHint, "en");
        check(coreHint != null && coreHint.Contains("(mootori lõimed töötavad ainult lubatud tuumadel)") && !coreHint.Contains("näeb ainult")
              && coreHintEn.Contains("(the engine's threads run only on the allowed cores)") && !coreHintEn.Contains("sees only"),
            "performance tab: the core limit hint says the engine's threads run only on the allowed cores (not that the engine sees only them), in Estonian and English");

        // ── Vahekaart SettingsPage-il: automaatsalvestus kirjutab perf_* võtmed ajutisse settings.json-i ──
        string temp = Path.Combine(Path.GetTempPath(), "ui-smoke-perf-" + Guid.NewGuid().ToString("N"));
        string configDir = Path.Combine(temp, "ConfigData");
        Directory.CreateDirectory(configDir);
        foreach (var f in Directory.GetFiles(ctx.ConfigDir, "*.json")) File.Copy(f, Path.Combine(configDir, Path.GetFileName(f)));
        var savedSettings = SharedState.Settings; var savedMachines = SharedState.Machines; var savedHf = SharedState.HumanFactor;
        var savedCal = SharedState.CutTimeCalibration; var savedLtt = SharedState.CuttingParameters;
        var previousContext = SynchronizationContext.Current;
        var renderModeBefore = RenderOptions.ProcessRenderMode;
        try
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            var tempRepo = new SettingsRepository(configDir);
            var hosted = new SettingsPage(tempRepo) { ConfigDir = configDir };
            var hostedTab = (PerformanceTab)hosted.FindName("PerfTab");
            hostedTab.SystemInfoSource = () => fixedInfo;
            hostedTab.GpuNamesSource = null;
            ctx.Exercise(hosted);
            Await(() => (Task)typeof(SettingsPage).GetMethod("LoadAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(hosted, null)!);
            ((TabControl)hosted.FindName("SettingsTabs")).SelectedItem = ((TabControl)hosted.FindName("SettingsTabs")).Items.OfType<TabItem>().First(t => (t.Header as string) == PerformanceTab.TabHeader);
            ctx.Exercise(hosted);
            var saveNow = typeof(SettingsPage).GetMethod("SaveNowAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var hostedMemNow = (TextBlock)hostedTab.FindName("TxtMemNow");
            check(((RadioButton)hostedTab.FindName("RbMemAuto")).IsChecked == true && hostedMemNow.Text == "Praegu lubatud: 16,0 GB (arvutis 32,0 GB, vaba 20,0 GB)"
                  && ((TextBlock)hosted.FindName("TxtSaved")).Text.Length == 0,
                "hosted performance tab: SettingsPage fills the tab from settings.json (auto → 16,0 GB) and nothing is marked unsaved by loading");

            ((RadioButton)hostedTab.FindName("RbMemPercent")).IsChecked = true;
            ((TextBox)hostedTab.FindName("TxtMemPct")).Text = "30";
            ((RadioButton)hostedTab.FindName("RbCpuCount")).IsChecked = true;
            ((TextBox)hostedTab.FindName("TxtCpuCount")).Text = "8";
            ((ComboBox)hostedTab.FindName("CbRenderMode")).SelectedIndex = 2;
            ((TextBox)hostedTab.FindName("TxtHeartbeat")).Text = "0";
            string unsaved = ((TextBlock)hosted.FindName("TxtSaved")).Text;
            bool saved = Await(() => (Task<bool>)saveNow.Invoke(hosted, null)!);
            var file = Await(() => tempRepo.LoadSettingsAsync());
            string json = File.ReadAllText(Path.Combine(configDir, "settings.json"));
            var shipped = Await(() => new SettingsRepository(ctx.ConfigDir).LoadSettingsAsync());
            check(unsaved.StartsWith("salvestamata") && saved && file.PerfNestMemoryMode == "percent" && file.PerfNestMemoryPct == 30 && file.PerfNestCpuMode == "count"
                  && file.PerfNestCpuCount == 8 && file.PerfRenderMode == "software" && file.PerfLogHeartbeatS == 0 && file.PerfNestPriority == "below_normal"
                  && json.Contains("\"perf_nest_memory_mode\": \"percent\"") && json.Contains("\"perf_log_heartbeat_s\": 0")
                  && file.MarginPct == shipped.MarginPct && file.LowAccuracyMdapePct == shipped.LowAccuracyMdapePct && file.NestPatienceSeconds == shipped.NestPatienceSeconds
                  && file.CutTimeSourceByMachine.Count == shipped.CutTimeSourceByMachine.Count,
                "hosted performance tab: a change marks the page unsaved and the page's save writes the perf_* keys to settings.json; other settings stay");
            check(RenderOptions.ProcessRenderMode == renderModeBefore && hostedMemNow.Text == "Praegu lubatud: 9,6 GB (arvutis 32,0 GB, vaba 20,0 GB)",
                $"hosted performance tab: saving „software” does not switch the running process (takes effect at the next start); live line „{hostedMemNow.Text}”");

            // Vigane väli → lehe salvestus keeldub, fail jääb muutmata; parandatud → salvestub.
            ((TextBox)hostedTab.FindName("TxtRedrawMs")).Text = "50";
            bool refusedSave = !Await(() => (Task<bool>)saveNow.Invoke(hosted, null)!);
            string jsonAfterRefusal = File.ReadAllText(Path.Combine(configDir, "settings.json"));
            ((TextBox)hostedTab.FindName("TxtRedrawMs")).Text = "1200";
            bool savedAgain = Await(() => (Task<bool>)saveNow.Invoke(hosted, null)!);
            check(refusedSave && jsonAfterRefusal == json && savedAgain && Await(() => tempRepo.LoadSettingsAsync()).PerfRedrawMinIntervalMs == 1200,
                "hosted performance tab: an invalid field (50 ms) stops the page's save and the file is unchanged; corrected (1200 ms) → saved");

            // „Taasta vaikeväärtused” lehel → salvestus → failis vaikeväärtused, teised seaded alles.
            ((Button)hostedTab.FindName("BtnRestoreDefaults")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            bool savedDefaults = Await(() => (Task<bool>)saveNow.Invoke(hosted, null)!);
            var afterDefaults = Await(() => tempRepo.LoadSettingsAsync());
            check(savedDefaults && afterDefaults.PerfNestMemoryMode == "auto" && afterDefaults.PerfNestMemoryPct == 50 && afterDefaults.PerfNestCpuMode == "auto"
                  && afterDefaults.PerfNestCpuCount == 4 && afterDefaults.PerfRenderMode == "auto" && afterDefaults.PerfRedrawMinIntervalMs == 500
                  && afterDefaults.PerfLogHeartbeatS == 10 && afterDefaults.MarginPct == shipped.MarginPct,
                "hosted performance tab „Taasta vaikeväärtused”: the defaults are saved to settings.json, other settings untouched");

            // Ülevaatus (voor 1): „Kindel maht” + vigane MB, siis tagasi „Automaatne” – varem ei salvestunud enam ükski Seadete muudatus.
            var hostedMb = (TextBox)hostedTab.FindName("TxtMemMb");
            ((RadioButton)hostedTab.FindName("RbMemMb")).IsChecked = true;
            hostedMb.Text = "abc";
            bool blockedWhileSelected = !Await(() => (Task<bool>)saveNow.Invoke(hosted, null)!);
            ((RadioButton)hostedTab.FindName("RbMemAuto")).IsChecked = true;
            bool savedAfterSwitch = Await(() => (Task<bool>)saveNow.Invoke(hosted, null)!);
            var afterSwitchFile = Await(() => tempRepo.LoadSettingsAsync());
            ((TextBox)hosted.FindName("TxtMarginPct")).Text = "27";
            bool savedOtherTab = Await(() => (Task<bool>)saveNow.Invoke(hosted, null)!);
            check(blockedWhileSelected && savedAfterSwitch && !hostedMb.IsEnabled && !InputFeedback.IsMarked(hostedMb) && hostedMb.Text == "4096"
                  && afterSwitchFile.PerfNestMemoryMode == "auto" && afterSwitchFile.PerfNestMemoryMb == 4096
                  && ((TextBlock)hostedTab.FindName("TxtPerfStatus")).Text.Length == 0 && ((TextBlock)hosted.FindName("TxtSaved")).Text.Contains("Salvestatud")
                  && savedOtherTab && Await(() => tempRepo.LoadSettingsAsync()).MarginPct == 27,
                "hosted performance tab: an invalid MB value typed under „Kindel maht” blocks the save only while that mode is selected; back on „Automaatne” the page saves (stored MB stays 4096) and a change on another tab is saved too");

            // Ülevaatus (voor 1): inglise keeles avatud vahekaart on üleni inglise keeles – leht rakendab keele vahekaardi valikul ise
            // (test UiLanguage.Apply-d pärast valikut ei kutsu; enne valikut tehakse see, mida MainWindow.RefreshLanguage navigeerimisel).
            string configEn = Path.Combine(temp, "ConfigDataEn");
            Directory.CreateDirectory(configEn);
            foreach (var f in Directory.GetFiles(ctx.ConfigDir, "*.json")) File.Copy(f, Path.Combine(configEn, Path.GetFileName(f)));
            var enRepo = new SettingsRepository(configEn);
            var enSettings = Await(() => enRepo.LoadSettingsAsync());
            enSettings.Language = "en";
            Await(() => enRepo.SaveSettingsAsync(enSettings));
            SharedState.Settings = enSettings;
            var hostedEn = new SettingsPage(enRepo) { ConfigDir = configEn };
            var enTab = (PerformanceTab)hostedEn.FindName("PerfTab");
            enTab.SystemInfoSource = () => fixedInfo;
            enTab.GpuNamesSource = null;
            ctx.Exercise(hostedEn);
            Await(() => (Task)typeof(SettingsPage).GetMethod("LoadAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(hostedEn, null)!);
            UiLanguage.Apply(hostedEn, "en");
            var enNote = (TextBlock)enTab.FindName("LblGpuHonestNote");
            string noteBeforeOpen = enNote.Text;
            var enTabs = (TabControl)hostedEn.FindName("SettingsTabs");
            enTabs.SelectedItem = enTabs.Items.OfType<TabItem>().First(t => ReferenceEquals(t.Content, enTab));
            ctx.Exercise(hostedEn);
            var enPriority = (ComboBox)enTab.FindName("CbPriority");
            check(noteBeforeOpen.StartsWith("Graafikakaarti kasutatakse") && enNote.Text.StartsWith("The graphics card is used only for drawing the window.")
                  && ((TextBlock)enTab.FindName("LblRenderRestart")).Text == "The change takes effect at the next start."
                  && (string)((RadioButton)enTab.FindName("RbCpuCount")).Content == "Fixed number of logical cores"
                  && (string)((RadioButton)enTab.FindName("RbMemMb")).Content == "Fixed amount"
                  && enPriority.Items.OfType<ComboBoxItem>().Select(i => (string)i.Content).SequenceEqual(new[] { "Normal", "Below normal (recommended)", "Lowest (only when the PC is idle)" })
                  && (string)((Button)enTab.FindName("BtnRestoreDefaults")).Content == "Restore defaults"
                  && LogicalDescendants(enTab).OfType<TextBlock>().Any(t => t.Text == "NESTING ENGINE MEMORY")
                  && ((TextBlock)enTab.FindName("TxtMemNow")).Text == "Allowed now: 16.0 GB (PC has 32.0 GB, 20.0 GB free)"
                  && ((TextBlock)enTab.FindName("TxtCpuNow")).Text.StartsWith("The engine uses up to 19 logical cores"),
                $"hosted performance tab in English: opening the tab translates its labels, radio buttons and combo items without an explicit Apply (before opening: „{noteBeforeOpen[..26]}…”, after: „{enNote.Text[..30]}…”)");

            // ── PerformanceApplier: renderdusrežiim käivitusel ──
            string software = PerformanceApplier.ApplyRenderMode(new AppSettings { PerfRenderMode = "software" });
            bool softwareOn = RenderOptions.ProcessRenderMode == RenderMode.SoftwareOnly && PerformanceApplier.AppliedRenderMode == "software";
            string softwareInfo = SystemInfoProvider.Read().ProcessRenderMode;
            string hardware = PerformanceApplier.ApplyRenderMode(new AppSettings { PerfRenderMode = "hardware" });
            bool hardwareDefault = RenderOptions.ProcessRenderMode == RenderMode.Default && PerformanceApplier.AppliedRenderMode == "hardware";
            PerformanceApplier.ApplyRenderMode(new AppSettings { PerfRenderMode = "software" });
            string auto = PerformanceApplier.ApplyRenderMode(null);
            check(softwareOn && softwareInfo == "SoftwareOnly" && hardwareDefault && RenderOptions.ProcessRenderMode == RenderMode.Default && PerformanceApplier.AppliedRenderMode == "auto"
                  && software.Contains("tarkvaraline") && hardware.Contains("riistvaraline") && auto.Contains("WPF otsustab"),
                "PerformanceApplier.ApplyRenderMode: software → SoftwareOnly, hardware and auto (also null settings) → Default; returns a log line");
            string applierDir = Path.Combine(temp, "applier");
            Directory.CreateDirectory(applierDir);
            File.WriteAllText(Path.Combine(applierDir, "settings.json"), "{ \"perf_render_mode\": \"Software\" }", new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            PerformanceApplier.ApplyRenderModeFromConfig(applierDir);
            bool fromFile = RenderOptions.ProcessRenderMode == RenderMode.SoftwareOnly;
            File.WriteAllText(Path.Combine(applierDir, "settings.json"), "{ \"perf_render_mode\": ");
            PerformanceApplier.ApplyRenderModeFromConfig(applierDir);
            bool brokenIsAuto = RenderOptions.ProcessRenderMode == RenderMode.Default;
            PerformanceApplier.ApplyRenderMode(new AppSettings { PerfRenderMode = "software" });
            PerformanceApplier.ApplyRenderModeFromConfig(Path.Combine(temp, "no-such-dir"));
            check(fromFile && brokenIsAuto && RenderOptions.ProcessRenderMode == RenderMode.Default && PerformanceApplier.ReadRenderMode(configDir) == "auto",
                "PerformanceApplier.ApplyRenderModeFromConfig: reads perf_render_mode from settings.json (BOM, any case); broken or missing file = auto, never throws");
        }
        finally
        {
            RenderOptions.ProcessRenderMode = renderModeBefore;
            SynchronizationContext.SetSynchronizationContext(previousContext);
            SharedState.Settings = savedSettings; SharedState.Machines = savedMachines; SharedState.HumanFactor = savedHf;
            SharedState.CutTimeCalibration = savedCal; SharedState.CuttingParameters = savedLtt;
            try { Directory.Delete(temp, recursive: true); } catch { /* ajutine kaust jääb */ }
        }

        // ── SystemInfoProvider päris arvutis: ei viska, annab mõistlikud arvud, WMI ei hoia kinni ──
        var sw = Stopwatch.StartNew();
        var real = SystemInfoProvider.Read();
        long fastMs = sw.ElapsedMilliseconds;
        sw.Restart();
        var gpu = SystemInfoProvider.ReadGpuNames();
        long gpuMs = sw.ElapsedMilliseconds;
        var (physical, free) = SystemInfoProvider.ReadMemory();
        check(real.PhysicalMemoryBytes > 512L * 1024 * 1024 && real.FreeMemoryBytes > 0 && real.FreeMemoryBytes <= real.PhysicalMemoryBytes && physical == real.PhysicalMemoryBytes
              && free > 0 && real.LogicalCores == Environment.ProcessorCount && real.RenderTier is >= 0 and <= 2
              && real.ProcessRenderMode == RenderOptions.ProcessRenderMode.ToString() && fastMs < 1000,
            $"SystemInfoProvider.Read: RAM {PerformanceSettings.FormatBytes(real.PhysicalMemoryBytes, "et")}, free {PerformanceSettings.FormatBytes(real.FreeMemoryBytes, "et")}, {real.LogicalCores} cores, tier {real.RenderTier}, {real.ProcessRenderMode} ({fastMs} ms)");
        check(gpu != null && gpuMs < SystemInfoProvider.GpuTimeoutMs + 2000 && gpu.All(n => n.Trim().Length > 0) && gpu.Distinct(StringComparer.OrdinalIgnoreCase).Count() == gpu.Count,
            $"SystemInfoProvider.ReadGpuNames: best effort within the time limit, never throws ({gpu?.Count} adapter name(s) from „{SystemInfoProvider.GpuSource}”, {gpuMs} ms)");
        var nestLimits = PerformanceApplier.NestLimits(new AppSettings { PerfNestMemoryMode = "mb", PerfNestMemoryMb = 1024, PerfNestCpuMode = "count", PerfNestCpuCount = 1 });
        var autoLimits = PerformanceApplier.NestLimits(null);
        check(nestLimits.SolverMemoryLimitMiB == 1024 && nestLimits.CpuCount == 1 && nestLimits.LogicalCores == Environment.ProcessorCount
              && (Environment.ProcessorCount < 2 || Environment.ProcessorCount > 64 || nestLimits.AffinityMask == 1) && nestLimits.Priority == "below_normal"
              && autoLimits.MemoryLimitBytes >= 512L * 1024 * 1024 && autoLimits.MemoryLimitBytes <= Math.Max(512L * 1024 * 1024, real.PhysicalMemoryBytes / 2)
              && autoLimits.CpuCount == Math.Max(1, Environment.ProcessorCount - 1),
            $"PerformanceApplier.NestLimits: this PC's limits for a run – fixed 1024 MB / 1 core, and the defaults ({autoLimits.ToLogLine()})");
        string describe = PerformanceSettings.Describe(new AppSettings(), real, "et");
        check(describe.StartsWith("Praegu lubatud: ") && describe.Contains("Mootor kasutab kuni ") && !describe.Contains('\n'),
            "PerformanceSettings.Describe with this PC's data gives one line for the log: " + describe);

        check((Application.Current?.Windows.Count ?? 0) == windowsBefore, "performance tab: no window or dialog was opened");
    }

    /// <summary>Käivitab async töö dispatcheri sünkroonimiskontekstis ja pumpab, kuni see lõpeb.</summary>
    private static T Await<T>(Func<Task<T>> action)
    {
        var task = action();
        Pump(task);
        return task.GetAwaiter().GetResult();
    }

    private static void Await(Func<Task> action)
    {
        var task = action();
        Pump(task);
        task.GetAwaiter().GetResult();
    }

    private static void Pump(Task task)
    {
        var sw = Stopwatch.StartNew();
        while (!task.IsCompleted)
        {
            PumpOnce();
            if (!task.IsCompleted) Thread.Sleep(5);
            if (sw.Elapsed.TotalSeconds > 120) throw new TimeoutException("async work did not complete in 120 s");
        }
    }

    private static void PumpFor(double seconds)
    {
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed.TotalSeconds < seconds)
        {
            PumpOnce();
            Thread.Sleep(5);
        }
    }

    private static void PumpOnce()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
    }

    private static IEnumerable<DependencyObject> LogicalDescendants(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            yield return child;
            foreach (var d in LogicalDescendants(child)) yield return d;
        }
    }
}
