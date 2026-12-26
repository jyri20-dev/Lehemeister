using System.Windows;
using System.Windows.Controls;

namespace FinestSteelCalculator.App.Wpf.Views;

/// <summary>2.7.33: „Eelmine töö jäi salvestamata”. Taasta avab töö; Ära taasta (ka Esc) jätab selle kausta alles.</summary>
internal static class RecoverWorkDialog
{
    internal const string RestoreButtonName = "BtnRecoverRestore", SkipButtonName = "BtnRecoverSkip";

    public static bool Ask(Window? owner, DateTime savedAt, int parts, string client, string keepFolder)
    {
        var win = Build(owner, savedAt, parts, client, keepFolder);
        return win.ShowDialog() == true;
    }

    internal static Window Build(Window? owner, DateTime savedAt, int parts, string client, string keepFolder)
    {
        string L(string et, string en) => DialogKit.L(et, en);
        var win = DialogKit.NewWindow(owner, L("Taasta töö", "Restore work"), 460);
        win.ResizeMode = ResizeMode.NoResize;
        var root = new StackPanel { Margin = new Thickness(18, 16, 18, 16) };
        root.Children.Add(new TextBlock { Text = L("Eelmine töö jäi salvestamata", "The previous work was not saved"), FontSize = 14, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        root.Children.Add(new TextBlock
        {
            Text = $"{savedAt:dd.MM.yyyy HH:mm} · " + L(parts == 1 ? "1 detail" : $"{parts} detaili", parts == 1 ? "1 part" : $"{parts} parts") + (string.IsNullOrWhiteSpace(client) ? "" : " · " + client),
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0),
        });
        var hint = new TextBlock
        {
            Text = L("Taastatud tööl kontrolli kogused, materjal ja paigutus üle ning salvesta see projektina. Kui sa ei taasta, jääb töö alles kausta:\n",
                "Check the quantities, material and layout of the restored work and save it as a project. If you do not restore it, the work is kept in the folder:\n") + keepFolder,
            TextWrapping = TextWrapping.Wrap, FontSize = 11.5, Margin = new Thickness(0, 6, 0, 0),
        };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "Theme.Named.MutedBrush");
        root.Children.Add(hint);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        Button Make(string name, string text, string style, bool isDefault, bool isCancel)
        {
            var b = new Button { Name = name, Content = text, MinWidth = 90, Height = 30, Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(8, 0, 0, 0), IsDefault = isDefault, IsCancel = isCancel };
            b.SetResourceReference(FrameworkElement.StyleProperty, style);
            buttons.Children.Add(b);
            return b;
        }
        var restore = Make(RestoreButtonName, L("Taasta", "Restore"), "PrimaryButtonStyle", true, false);
        var skip = Make(SkipButtonName, L("Ära taasta", "Do not restore"), "ToolButtonStyle", false, true);
        restore.Click += (_, _) => win.DialogResult = true;
        skip.Click += (_, _) => win.DialogResult = false;
        root.Children.Add(buttons);
        win.Content = root;
        win.Loaded += (_, _) => restore.Focus();
        return win;
    }
}
