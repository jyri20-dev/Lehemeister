using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using FinestSteelCalculator.App.Wpf.Services;
using Color = System.Windows.Media.Color;

/// <summary>
/// Jüri 03.11: "kuidas sa loed musta teksti mustal või valget valgel". In both themes (switched with ThemeService as the ☀ button does)
/// the effective text colour of representative standard controls is measured against the surface really painted under it (the first
/// opaque Border/Panel background up the visual tree): ComboBox row (rest, selected, highlighted), DataGrid cell (rest, selected) and
/// column header (rest, hover), a ListBox made in code without a background (was white with near-white rows in the dark theme), a
/// ListView/GridView row (was black on the dark panel), a selected TreeViewItem, the submenu items on their popup (was #F0F0F0),
/// a disabled menu item, the tooltip, a disabled primary button and the window default text from SystemColors.
/// Static token pairs and App.xaml trigger pairs are checked without WPF by tests/Theme.Contrast.
/// </summary>
sealed class ThemeContrastSmoke : ISmokeSection
{
    public string Title => "theme contrast: standard controls (ComboBox row, DataGrid cell and header, ListBox, ListView, TreeViewItem, menu, tooltip, disabled button) in light and dark";

    static readonly DependencyPropertyKey MouseOverKey =
        (DependencyPropertyKey)typeof(UIElement).GetField("IsMouseOverPropertyKey", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;

    static double Contrast(Color a, Color b)
    {
        static double L(Color c)
        {
            static double Ch(byte v) { double s = v / 255.0; return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4); }
            return 0.2126 * Ch(c.R) + 0.7152 * Ch(c.G) + 0.0722 * Ch(c.B);
        }
        double la = L(a), lb = L(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    static Color Solid(Brush? brush) => brush is SolidColorBrush s ? s.Color : Colors.Transparent;

    static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var d in Descendants(child)) yield return d;
        }
    }

    static TextBlock? TextOf(DependencyObject root, string text) =>
        Descendants(root).OfType<TextBlock>().FirstOrDefault(t => t.Text == text);

    /// <summary>The first opaque background painted under <paramref name="start"/> (Border or Panel; controls paint through their templates).</summary>
    static Color Surface(DependencyObject start)
    {
        for (var d = VisualTreeHelper.GetParent(start); d != null; d = VisualTreeHelper.GetParent(d))
        {
            Brush? brush = d switch { Border b => b.Background, Panel p => p.Background, _ => null };
            if (brush is SolidColorBrush s && s.Color.A == 255 && s.Opacity >= 0.99) return s.Color;
        }
        return Colors.Transparent;
    }

    static Grid Host(UIElement child)
    {
        var host = new Grid { Width = 420, Height = 320 };
        host.SetResourceReference(Panel.BackgroundProperty, "Theme.Named.PanelBrush");
        host.Children.Add(child);
        Layout(host);
        return host;
    }

    static void Layout(FrameworkElement host)
    {
        host.Measure(new Size(420, 320));
        host.Arrange(new Rect(0, 0, 420, 320));
        host.UpdateLayout();
    }

    public void Run(SmokeContext ctx)
    {
        var check = ctx.Check;
        void Text(string theme, string what, TextBlock? text, double min = 4.5)
        {
            if (text == null) { check(false, $"{theme} theme, {what}: the text element was found"); return; }
            Color fg = Solid(text.Foreground), bg = Surface(text);
            double ratio = Contrast(fg, bg);
            check(bg.A == 255 && ratio >= min, $"{theme} theme, {what}: text {fg} on {bg}, contrast {ratio:0.0} (≥ {min})");
        }
        void Pair(string theme, string what, Brush? fgBrush, Brush? bgBrush, double min = 4.5)
        {
            Color fg = Solid(fgBrush), bg = Solid(bgBrush);
            double ratio = Contrast(fg, bg);
            check(fg.A == 255 && bg.A == 255 && ratio >= min, $"{theme} theme, {what}: text {fg} on {bg}, contrast {ratio:0.0} (≥ {min})");
        }

        try
        {
            foreach (string theme in new[] { "light", "dark" })
            {
                ThemeService.Apply(theme);
                var res = Application.Current.Resources;

                // ComboBox row: rest, selected, highlighted (keyboard/mouse)
                var comboItem = new ComboBoxItem { Content = "S235 teras" };
                Host(comboItem);
                Text(theme, "ComboBox row", TextOf(comboItem, "S235 teras"));
                comboItem.IsSelected = true; comboItem.UpdateLayout();
                Text(theme, "ComboBox row selected", TextOf(comboItem, "S235 teras"));
                var highlighted = typeof(ComboBoxItem).GetField("IsHighlightedPropertyKey", BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null) as DependencyPropertyKey;
                if (highlighted != null)
                {
                    comboItem.SetValue(highlighted, true); comboItem.UpdateLayout();
                    Text(theme, "ComboBox row highlighted", TextOf(comboItem, "S235 teras"));
                }

                // DataGrid: cell rest/selected, column header rest/hover
                var grid = new DataGrid { AutoGenerateColumns = false, ItemsSource = new[] { new { Name = "Detail A" }, new { Name = "Detail B" } } };
                grid.Columns.Add(new DataGridTextColumn { Header = "Nimetus", Binding = new Binding("Name"), Width = 200 });
                var gridHost = Host(grid);
                Text(theme, "DataGrid cell", TextOf(grid, "Detail A"));
                Text(theme, "DataGrid alternating cell", TextOf(grid, "Detail B"));
                grid.SelectedIndex = 0; Layout(gridHost);
                Text(theme, "DataGrid selected cell", TextOf(grid, "Detail A"));
                var header = Descendants(grid).OfType<DataGridColumnHeader>().FirstOrDefault(h => (h.Content as string) == "Nimetus");
                Text(theme, "DataGrid column header", header == null ? null : TextOf(header, "Nimetus"));
                if (header != null)
                {
                    header.SetValue(MouseOverKey, true); Layout(gridHost);
                    Text(theme, "DataGrid column header hover", TextOf(header, "Nimetus"));
                }

                // ListBox made in code without a background (WorkspaceDialogs, MonitorQuoteDialog)
                var list = new ListBox { Height = 120 };
                list.Items.Add("Teras S235"); list.Items.Add("Alumiinium");
                var listHost = Host(list);
                Text(theme, "code-made ListBox row", TextOf(list, "Teras S235"));
                list.SelectedIndex = 0; Layout(listHost);
                Text(theme, "code-made ListBox selected row", TextOf(list, "Teras S235"));

                // ListView with GridView (LttPage, NestPage sheet sizes): the row text came from SystemColors.ControlText
                var view = new GridView();
                view.Columns.Add(new GridViewColumn { Header = "Materjal", DisplayMemberBinding = new Binding("Name"), Width = 150 });
                var listView = new ListView { View = view, ItemsSource = new[] { new { Name = "S355" } }, Background = Brushes.Transparent, BorderThickness = new Thickness(0) };
                Host(listView);
                Text(theme, "ListView row on the panel", TextOf(listView, "S355"));
                Text(theme, "ListView column header", TextOf(listView, "Materjal"));

                // TreeViewItem selected (ConfigUpgradeDialog, SettingsPackageDialog)
                var tree = new TreeView();
                var node = new TreeViewItem { Header = "Masinad", IsExpanded = true };
                node.Items.Add(new TreeViewItem { Header = "TruLaser 3030" });
                tree.Items.Add(node);
                var treeHost = Host(tree);
                Text(theme, "TreeViewItem", TextOf(tree, "TruLaser 3030"));
                node.IsSelected = true; Layout(treeHost);
                Text(theme, "TreeViewItem selected", TextOf(tree, "Masinad"));

                // Menu: submenu items on the themed popup, highlighted and disabled
                var top = new MenuItem { Header = "Fail" };
                var sub = new MenuItem { Header = "Uus projekt", InputGestureText = "Ctrl+N" };
                var off = new MenuItem { Header = "Salvesta serverisse", IsEnabled = false };
                top.Items.Add(sub); top.Items.Add(off);
                var menu = new Menu(); menu.Items.Add(top);
                Host(menu);
                top.ApplyTemplate(); sub.ApplyTemplate(); off.ApplyTemplate();
                var popupBorder = top.Template.FindName("SubMenuBorder", top) as Border;
                check(popupBorder != null, $"{theme} theme: the menu item template has the themed submenu border");
                Pair(theme, "submenu item on the submenu popup", sub.Foreground, popupBorder?.Background);
                Pair(theme, "disabled submenu item on the submenu popup", off.Foreground, popupBorder?.Background, 3.0);
                Pair(theme, "highlighted submenu item", sub.Foreground, res["Theme.TableHoverBrush"] as Brush);

                // ToolTip (cannot have a parent: the application's implicit style is applied as the popup does)
                var tip = new ToolTip { Content = "Vihje", Style = (Style)Application.Current.FindResource(typeof(ToolTip)) };
                tip.ApplyTemplate();
                Pair(theme, "tooltip", tip.Foreground, (tip.Template.FindName("Bd", tip) as Border)?.Background);

                // Disabled primary button (was Opacity 0.5: white on a faded blue)
                var button = new Button { Content = "Salvesta", IsEnabled = false, Style = (Style)res["PrimaryButtonStyle"] };
                Host(button);
                Text(theme, "disabled primary button", TextOf(button, "Salvesta"), 3.0);

                // Disabled check box label
                var box = new CheckBox { Content = "Lisa jäägid", IsEnabled = false };
                Host(box);
                Text(theme, "disabled check box label", TextOf(box, "Lisa jäägid"), 3.0);

                // Default text of windows and controls that set no colour (dialogs built in code, WPF default templates)
                Pair(theme, "window default text (SystemColors.WindowText) on the dialog background",
                    Application.Current.FindResource(SystemColors.WindowTextBrushKey) as Brush, res["Theme.Named.BgBrush"] as Brush);
                Pair(theme, "control default text (SystemColors.ControlText) on a panel",
                    Application.Current.FindResource(SystemColors.ControlTextBrushKey) as Brush, res["Theme.Named.PanelBrush"] as Brush);
            }
        }
        finally { ThemeService.Apply("light"); }
    }
}
