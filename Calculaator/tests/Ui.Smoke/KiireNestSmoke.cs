using System.Windows;
using System.Windows.Controls;
using FinestSteelCalculator.App.Wpf;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.App.Wpf.Views;
using FinestSteelCalculator.Core.Models;

/// <summary>
/// Jüri 02.11: kiire nesting ja „Täpsem nesting”. Nupp BtnPreciseNest on parempoolses paneelis („Nestingu loogika” all), peidus kuni paigutuse
/// olemasoluni; Reeglid → Täpsem → „Esimene nesting” (CbFirstNestMode: Kiire (soovitatud) / Täpne) näitab seadet nest_first_mode;
/// „Arvutusaeg” ütleb, et see kehtib täpsemale nestingule ja kiire võtab ~10 s; inglise tõlked; RUN START rea mode=.
/// </summary>
sealed class KiireNestSmoke : ISmokeSection
{
    public string Title => "quick first nesting, „Täpsem nesting” button and the first-nesting setting (Jüri 02.11)";

    public void Run(SmokeContext ctx)
    {
        var check = ctx.Check;
        var settings = SharedState.Settings;
        string savedMode = settings.NestFirstMode;
        try
        {
            settings.NestFirstMode = NestFirstModes.Quick;
            var page = (NestPage)ctx.Make(typeof(NestPage))!;
            ctx.Exercise(page);
            var button = page.FindName("BtnPreciseNest") as Button;
            check(button != null && button.Visibility == Visibility.Collapsed && button.ToolTip is string tip && tip.Contains("Arvutusaja") && tip.Contains("vähemalt sama hea"),
                "„Täpsem nesting” button exists in the right pane, hidden while there is no layout, its tooltip names the time setting and the replace rule");
            var mode = page.FindName("CbFirstNestMode") as ComboBox;
            var tags = mode?.Items.OfType<ComboBoxItem>().Select(i => i.Tag as string).ToList() ?? new();
            check(mode != null && tags.SequenceEqual(new[] { "quick", "full" }) && (mode.SelectedItem as ComboBoxItem)?.Tag as string == "quick"
                  && (mode.Items[0] as ComboBoxItem)?.Content as string == "Kiire (soovitatud)",
                "Reeglid → „Esimene nesting”: Kiire (soovitatud) / Täpne, Kiire selected by default");
            settings.NestFirstMode = NestFirstModes.Full;
            var full = (NestPage)ctx.Make(typeof(NestPage))!;
            ctx.Exercise(full);
            check(((full.FindName("CbFirstNestMode") as ComboBox)?.SelectedItem as ComboBoxItem)?.Tag as string == "full", "the setting „Täpne” is shown on a new page");
            var time = page.FindName("CbTimeLimit") as ComboBox;
            check(time?.ToolTip is string timeTip && timeTip.Contains("Täpsema nestingu") && timeTip.Contains("umbes 10 s"),
                "„Arvutusaeg” says it applies to precise nesting and that quick nesting takes about 10 s");
            check(UiLanguage.Translate("Täpsem nesting", "en") == "Precise nesting" && UiLanguage.Translate("Kiire (soovitatud)", "en") == "Quick (recommended)"
                  && UiLanguage.Translate("Esimene nesting", "en") == "First nesting",
                "English: Precise nesting, Quick (recommended), First nesting");
            check(NestFirstModes.Normalize(null) == "quick" && NestFirstModes.Normalize("FULL") == "full" && NestFirstModes.Normalize("x") == "quick"
                  && NestRunReport.RunStartDetails(1, 1, new[] { "3000×1500 mm" }, 5, 10, 90, true, false, 0, "E", "l", 0, null, "quick").Contains(" mode=quick time=auto "),
                "nest_first_mode normalises to quick; RUN START names the mode");
        }
        finally { settings.NestFirstMode = savedMode; }
    }
}
