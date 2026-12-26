using System.Windows;
using System.Windows.Controls;

namespace FinestSteelCalculator.App.Wpf.Views;

/// <summary>
/// Kiri v2 (Jüri 08.11): Fail → Uus projekt (2.7.33: ka Ava projekt, Taasta salvestamata töö ja Lehemeistri sulgemine), kui töös on detaile: „Projekt on salvestamata” ja kolm valikut (Windowsi Yes/No asemel):
/// <list type="bullet">
/// <item><b>Salvesta</b> – salvestab projekti (uuel tööl avab salvestamise dialoogi) ja täidab siis käsu, salvestusdialoogist
///   loobudes jääb praegune töö alles;</item>
/// <item><b>Jätka</b> – täidab käsu salvestamata;</item>
/// <item><b>Tühista</b> – tühistab käsu (ka Esc ja akna sulgemine).</item>
/// </list>
/// </summary>
internal static class UnsavedProjectDialog
{
    public enum Answer { Save, Continue, Cancel }

    /// <summary>Nuppude nimed (Ui.Smoke leiab need akna sisust).</summary>
    internal const string SaveButtonName = "BtnUnsavedSave", ContinueButtonName = "BtnUnsavedContinue", CancelButtonName = "BtnUnsavedCancel";

    /// <summary>Küsib; <paramref name="caption"/> = käsu nimi akna pealkirjas (nt „Uus projekt”).</summary>
    public static Answer Ask(Window? owner, string caption)
    {
        var win = Build(owner, caption, out var answer);
        win.ShowDialog();
        return answer();
    }

    /// <summary>Ehitab akna näitamata (Ui.Smoke); <paramref name="answer"/> annab pärast sulgemist valiku (vaikimisi Tühista).</summary>
    internal static Window Build(Window? owner, string caption, out Func<Answer> answer)
    {
        string L(string et, string en) => DialogKit.L(et, en);
        var win = DialogKit.NewWindow(owner, caption, 420);
        win.ResizeMode = ResizeMode.NoResize;
        var root = new StackPanel { Margin = new Thickness(18, 16, 18, 16) };
        root.Children.Add(new TextBlock { Text = L("Projekt on salvestamata", "The project is not saved"), FontSize = 14, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        var hint = new TextBlock
        {
            Text = L("Salvesta – salvesta projekt ja jätka siis. Jätka – jätka salvestamata, muudatused lähevad kaotsi. Tühista – jää praeguse projekti juurde.",
                "Save – save the project, then continue. Continue – go on without saving, the changes are lost. Cancel – stay in the current project."),
            TextWrapping = TextWrapping.Wrap, FontSize = 11.5, Margin = new Thickness(0, 6, 0, 0),
        };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "Theme.Named.MutedBrush");
        root.Children.Add(hint);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        Button Make(string name, string text, string style, bool isDefault = false, bool isCancel = false)
        {
            var b = new Button { Name = name, Content = text, MinWidth = 90, Height = 30, Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(8, 0, 0, 0), IsDefault = isDefault, IsCancel = isCancel };
            b.SetResourceReference(FrameworkElement.StyleProperty, style);
            buttons.Children.Add(b);
            return b;
        }
        var save = Make(SaveButtonName, L("Salvesta", "Save"), "PrimaryButtonStyle", isDefault: true);
        var cont = Make(ContinueButtonName, L("Jätka", "Continue"), "ToolButtonStyle");
        var cancel = Make(CancelButtonName, L("Tühista", "Cancel"), "ToolButtonStyle", isCancel: true);
        root.Children.Add(buttons);

        var result = Answer.Cancel;
        save.Click += (_, _) => { result = Answer.Save; win.DialogResult = true; };
        cont.Click += (_, _) => { result = Answer.Continue; win.DialogResult = true; };
        cancel.Click += (_, _) => { result = Answer.Cancel; win.DialogResult = false; };
        win.Content = root;
        win.Loaded += (_, _) => save.Focus();
        answer = () => result;
        return win;
    }
}
