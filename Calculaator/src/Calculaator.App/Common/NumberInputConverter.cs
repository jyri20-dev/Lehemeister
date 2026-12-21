using FinestSteelCalculator.Core.Common;
using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace FinestSteelCalculator.App.Wpf.Common;

/// <summary>
/// Two-way binding of a typed number (double or int, also nullable) through <see cref="NumberInput"/>, so a grid cell
/// accepts "2,5", "2.5" and "2,5 mm" alike on every Windows locale. Without it WPF converts with its own en-US
/// culture and silently turns "2,5" into 25. ConverterParameter "positive" (&gt; 0) or "nonnegative" (&gt;= 0)
/// limits the value; an empty cell of a nullable property is null. A refused value is returned as
/// <see cref="DependencyProperty.UnsetValue"/>: WPF then keeps the old value and shows its conversion error
/// (red cell border) instead of writing anything.
/// Display is unchanged: the value passes through and the binding's StringFormat formats it.
/// </summary>
public sealed class NumberInputConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var text = value as string ?? System.Convert.ToString(value, CultureInfo.InvariantCulture);
        var nullable = Nullable.GetUnderlyingType(targetType);
        var type = nullable ?? targetType;
        string rule = parameter as string ?? string.Empty;
        if (nullable != null && string.IsNullOrWhiteSpace(text))
            return null!; // tühi = väärtus puudub (nt tehnoloogia reeglis: masina vaikeväärtus)

        if (type == typeof(int))
        {
            if (!NumberInput.TryParseInt(text, out int whole) || !Accept(whole, rule))
                return DependencyProperty.UnsetValue;
            return whole;
        }

        if (!NumberInput.TryParse(text, out double number, "mm") || !Accept(number, rule))
            return DependencyProperty.UnsetValue;
        return number;
    }

    private static bool Accept(double value, string rule) => rule switch
    {
        "positive" => value > 0,
        "nonnegative" => value >= 0,
        _ => true
    };
}
