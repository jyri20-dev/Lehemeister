using FinestSteelCalculator.Core.Common;
using System.Globalization;
using System.Windows.Data;

namespace FinestSteelCalculator.App.Wpf.Common;

/// <summary>Jüri 28.10: Masinad tabeli veerg „Aja kordaja / %”: 1,38 → „1,38 (+38 %)”, 1 → „1,00 (0 %)”, 0,9 → „0,90 (−10 %)”.</summary>
public sealed class TimeMultiplierLabelConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is double factor ? TimeMultiplierText.Label(factor, SharedState.Settings?.Language == "en") : string.Empty;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}
