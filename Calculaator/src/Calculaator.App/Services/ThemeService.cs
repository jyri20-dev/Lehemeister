using System.Windows;

namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>Switches the shared, live WPF palette without rebuilding pages or losing edited fields.</summary>
/// <remarks>
/// Jüri 03.11: the palette (Themes/Theme.Palette.Light|Dark.xaml) holds every Theme.* brush and the SystemColors overrides
/// that WPF's default templates read, so XAML must reference them with DynamicResource; App.xaml and the views do, and
/// tests/Theme.Contrast checks it. The old palette is replaced in place (one change notification instead of a remove,
/// which briefly left every DynamicResource without a value, followed by an insert). Code that paints with brushes it
/// looked up itself (canvases, PDF previews) listens to <see cref="ThemeChanged"/> and repaints.
/// </remarks>
public static class ThemeService
{
    public static bool IsDark { get; private set; }

    /// <summary>Raised after the palette has been swapped (also when the same theme is applied again).</summary>
    public static event EventHandler? ThemeChanged;

    public static void Apply(string? theme)
    {
        bool dark = string.Equals(theme, "dark", StringComparison.OrdinalIgnoreCase);
        var resources = Application.Current.Resources.MergedDictionaries;
        var palette = new ResourceDictionary
        {
            Source = new Uri($"pack://application:,,,/Calculaator;component/Themes/Theme.Palette.{(dark ? "Dark" : "Light")}.xaml", UriKind.Absolute)
        };

        var old = resources.Where(d =>
                d.Source?.OriginalString.Contains("Theme.Palette.", StringComparison.OrdinalIgnoreCase) == true).ToList();
        if (old.Count == 0)
            resources.Insert(0, palette);
        else
        {
            resources[resources.IndexOf(old[0])] = palette;
            foreach (var extra in old.Skip(1))
                resources.Remove(extra);
        }
        IsDark = dark;
        ThemeChanged?.Invoke(null, EventArgs.Empty);
    }
}
