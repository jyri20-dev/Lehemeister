using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace FinestSteelCalculator.App.Wpf.Common;

/// <summary>
/// Grid column for a typed number: the cell shows the value with the binding's StringFormat, the edit box holds the
/// exact value. <see cref="DataGridTextColumn"/> uses one binding for both, so the display format was also the edit
/// text and an edited cell wrote the rounded number back: with F1 a 1.25 mm thickness re-typed as shown became 1.2
/// and the material lookup by thickness failed; a 123.456789 mm width with one digit changed lost its decimals.
/// The rest of the binding (path, <see cref="NumberInputConverter"/> and its rule) is kept, so "2,5" and "2.5" still
/// read the same.
/// </summary>
public sealed class NumberColumn : DataGridTextColumn
{
    protected override FrameworkElement GenerateEditingElement(DataGridCell cell, object dataItem)
    {
        var element = base.GenerateEditingElement(cell, dataItem);
        if (element is TextBox box && Binding is Binding shown && !string.IsNullOrEmpty(shown.StringFormat))
            BindingOperations.SetBinding(box, TextBox.TextProperty, WithoutFormat(shown));
        return element;
    }

    /// <summary>A copy of <paramref name="shown"/> without StringFormat: WPF then writes the value's round-trip text.</summary>
    private static Binding WithoutFormat(Binding shown)
    {
        var edit = new Binding
        {
            Path = shown.Path,
            Mode = shown.Mode,
            UpdateSourceTrigger = shown.UpdateSourceTrigger,
            Converter = shown.Converter,
            ConverterParameter = shown.ConverterParameter,
            ConverterCulture = shown.ConverterCulture,
            TargetNullValue = shown.TargetNullValue,
            FallbackValue = shown.FallbackValue,
            ValidatesOnExceptions = shown.ValidatesOnExceptions,
            ValidatesOnDataErrors = shown.ValidatesOnDataErrors,
            ValidatesOnNotifyDataErrors = shown.ValidatesOnNotifyDataErrors,
            NotifyOnValidationError = shown.NotifyOnValidationError,
            BindingGroupName = shown.BindingGroupName,
        };
        if (shown.ElementName != null) edit.ElementName = shown.ElementName;
        else if (shown.RelativeSource != null) edit.RelativeSource = shown.RelativeSource;
        else if (shown.Source != null) edit.Source = shown.Source;
        foreach (var rule in shown.ValidationRules)
            edit.ValidationRules.Add(rule);
        return edit;
    }
}
