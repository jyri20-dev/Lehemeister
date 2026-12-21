using System.Windows;

namespace FinestSteelCalculator.App.Wpf.Common;

/// <summary>
/// Akna algsuuruse kahandamine ekraani tööalasse. Dialoogide XAML-is on kindel Width/Height suure ekraani jaoks; 1366×768
/// sülearvutil (tööala ≈ 728 px) jääksid alumise rea nupud („Rakenda”, „Kinnita”) muidu ekraanilt välja.
/// </summary>
public static class WindowSizing
{
    public static void ClampToWorkArea(Window window, double margin = 24)
    {
        var area = SystemParameters.WorkArea;
        if (area.Height > 0 && window.Height > area.Height - margin)
            window.Height = Math.Max(window.MinHeight, area.Height - margin);
        if (area.Width > 0 && window.Width > area.Width - margin)
            window.Width = Math.Max(window.MinWidth, area.Width - margin);
    }
}
