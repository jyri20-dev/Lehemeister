using System.Collections;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FinestSteelCalculator.App.Wpf.Services;
using System.Windows.Data;
using System.Windows.Threading;
using FinestSteelCalculator.App.Wpf.Common;
using FinestSteelCalculator.App.Wpf.Views.Settings;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Infrastructure.Persistence;

sealed class TimeAdjustmentSmoke : ISmokeSection
{
    public string Title => "material thickness time additions";
    public void Run(SmokeContext ctx)
    {
        var tab = new CutTimeHumanFactorTab();
        var grid = tab.FindName("GridTimeAdjustments") as DataGrid;
        ctx.Check(grid != null, "time additions: editable settings table exists");
        if (grid == null) return;
        string dir = Path.Combine(Path.GetTempPath(), "Calculaator-time-ui-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var previousContext = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        try
        {
            File.WriteAllText(Path.Combine(dir, "materials.json"), """
                {"steel":{"group":"must_teras","mark":"S235","thickness_mm":3},
                 "steel2":{"group":"must_teras","mark":"S355","thickness_mm":3},
                 "aluminium":{"group":"alumiinium","mark":"AW5754","thickness_mm":2}}
                """);
            File.WriteAllText(Path.Combine(dir, "machines.json"), "[]");
            File.WriteAllText(Path.Combine(dir, "settings.json"), """
                {"cut_time_adjustments":[{"material_group":"removed_group","thickness_mm":7,"percent":5,"minutes_per_part":0.2}]}
                """);
            var repo = new SettingsRepository(dir, false);
            var load = repo.LoadSettingsAsync();
            Pump(load);
            var settings = load.GetAwaiter().GetResult();
            Pump(tab.LoadAsync(repo, settings, dir));
            ((Expander)tab.FindName("ExpTimeAdjustments")).IsExpanded = true;
            ctx.Exercise(tab);
            var rows = ((IEnumerable)grid.ItemsSource).Cast<object>().ToList();
            ctx.Check(rows.Count == 3, "time additions: deduplicates material pairs and retains saved missing material");
            var steel = rows.Single(r => (string)r.GetType().GetProperty("MaterialGroup")!.GetValue(r)! == "must_teras");
            grid.SelectedItem = steel;
            grid.CurrentCell = new DataGridCellInfo(steel, grid.Columns[2]);
            grid.ScrollIntoView(steel, grid.Columns[2]);
            grid.UpdateLayout();
            grid.BeginEdit();
            var editor = grid.Columns[2].GetCellContent(steel) as TextBox;
            ctx.Check(editor != null, "time additions: percentage cell can be edited with the keyboard");
            if (editor != null)
            {
                editor.Text = "20,5";
                editor.GetBindingExpression(TextBox.TextProperty)!.UpdateSource();
            }
            steel.GetType().GetProperty("MinutesText")!.SetValue(steel, "0,5");
            ctx.Check(tab.TryReadSettings(settings), "time additions: accepts decimal comma and commits active edit");
            using (var json = JsonDocument.Parse(SettingsRepository.SerializeSettings(settings)))
            {
                var rule = json.RootElement.GetProperty("cut_time_adjustments").EnumerateArray()
                    .Single(r => r.GetProperty("material_group").GetString() == "must_teras");
                ctx.Check(rule.GetProperty("percent").GetDouble() == 20.5 && rule.GetProperty("minutes_per_part").GetDouble() == 0.5,
                    "time additions: comma values are persisted without factor-of-ten conversion");
            }
            var selector = (ComboBox)tab.FindName("CbTimeAdjustmentGroup");
            selector.SelectedValue = "alumiinium";
            ctx.Check(grid.Items.Count == 1, "time additions: material group filter");
            ctx.Check(tab.TryReadSettings(settings) && settings.CutTimeAdjustments.Count == 2,
                "time additions: filtering retains edits and removed catalog rows, zero defaults omitted");
            steel.GetType().GetProperty("PercentText")!.SetValue(steel, "-1");
            string beforeInvalid = SettingsRepository.SerializeSettings(settings);
            ctx.Check(!tab.TryReadSettings(settings) && InputFeedback.IsMarked(grid)
                && beforeInvalid == SettingsRepository.SerializeSettings(settings),
                "time additions: invalid hidden row blocks autosave and preserves last good settings");
            steel.GetType().GetProperty("PercentText")!.SetValue(steel, "0");
            ctx.Check(tab.TryReadSettings(settings) && !InputFeedback.IsMarked(grid),
                "time additions: valid correction clears error");
            settings.Language = "en";
            UiLanguage.Apply(tab, "en");
            var englishChoices = ((IEnumerable)selector.ItemsSource).Cast<KeyValuePair<string, string>>();
            ctx.Check(englishChoices.First(pair => pair.Key == "").Value == "All material groups"
                && (string)steel.GetType().GetProperty("MaterialLabel")!.GetValue(steel)! == "Mild steel"
                && (string)selector.SelectedValue == "alumiinium" && (string)steel.GetType().GetProperty("MinutesText")!.GetValue(steel)! == "0,5",
                "time additions: switching language refreshes bound filter labels without losing edits or filter");
            settings.Language = "et";
            UiLanguage.Apply(tab, "et");
            ctx.Check(((IEnumerable)selector.ItemsSource).Cast<KeyValuePair<string, string>>().First(pair => pair.Key == "").Value == "Kõik materjalirühmad",
                "time additions: switching back restores Estonian bound filter labels");
            if (Environment.GetEnvironmentVariable("CALCULAATOR_TIME_PREVIEW") is { Length: > 0 } output)
            {
                Directory.CreateDirectory(output);
                selector.SelectedValue = "";
                var surface = (FrameworkElement)tab.FindName("ExpTimeAdjustments");
                bool wasDark = ThemeService.IsDark;
                try
                {
                    foreach (var variant in new[] { (Theme: "light", Lang: "et"), (Theme: "dark", Lang: "et"), (Theme: "light", Lang: "en") })
                    {
                        ThemeService.Apply(variant.Theme);
                        UiLanguage.Apply(tab, variant.Lang);
                        surface.Measure(new Size(900, 470));
                        surface.Arrange(new Rect(0, 0, 900, 470));
                        surface.UpdateLayout();
                        var visual = new DrawingVisual();
                        using (var dc = visual.RenderOpen())
                        {
                            dc.DrawRectangle((Brush)Application.Current.FindResource("Theme.Named.BgBrush"), null, new Rect(0, 0, 900, 470));
                            dc.DrawRectangle(new VisualBrush(surface) { Stretch = Stretch.Uniform }, null, new Rect(0, 0, 900, 470));
                        }
                        var image = new RenderTargetBitmap(900, 470, 96, 96, PixelFormats.Pbgra32);
                        image.Render(visual);
                        var encoder = new PngBitmapEncoder();
                        encoder.Frames.Add(BitmapFrame.Create(image));
                        using var file = File.Create(Path.Combine(output, variant.Theme + "-" + variant.Lang + ".png"));
                        encoder.Save(file);
                    }
                }
                finally { ThemeService.Apply(wasDark ? "dark" : "light"); UiLanguage.Apply(tab, "et"); }
            }
        }
        finally { SynchronizationContext.SetSynchronizationContext(previousContext); Directory.Delete(dir, true); }
    }

    private static void Pump(Task task)
    {
        var until = DateTime.UtcNow.AddSeconds(30);
        while (!task.IsCompleted)
        {
            if (DateTime.UtcNow > until) throw new TimeoutException("time adjustment UI load");
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);
            Thread.Sleep(5);
        }
        task.GetAwaiter().GetResult();
    }
}
