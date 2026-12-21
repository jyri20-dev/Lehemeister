using System.Globalization;
using System.Windows.Data;

namespace FinestSteelCalculator.App.Wpf.Common;

public sealed class TechnologyLabelConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var id = value as string ?? "";
        if ((parameter as string) == "machine")
            return string.IsNullOrWhiteSpace(id) ? "Kõik masinad" : SharedState.Machines.FirstOrDefault(m => m.Id == id)?.Name ?? id;
        return id switch { "" => "Kõik materjalid", "must_teras" => "Must teras", "roostevaba" => "Roostevaba teras", "alumiinium" => "Alumiinium", _ => id.Replace('_', ' ') };
    }
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}
