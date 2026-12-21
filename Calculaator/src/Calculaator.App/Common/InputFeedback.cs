using FinestSteelCalculator.Core.Common;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace FinestSteelCalculator.App.Wpf.Common;

/// <summary>
/// Makes a rejected typed value visible: red border, light red background and a tooltip that says why.
/// The field's own look (including a tooltip set in XAML) comes back when the value is valid again.
/// Numbers are read with <see cref="NumberInput"/>, so the result does not depend on the Windows locale.
/// </summary>
public static class InputFeedback
{
    private static readonly Brush ErrorBorder = Frozen(Color.FromRgb(0xDC, 0x26, 0x26));
    private static readonly Brush ErrorBackground = Frozen(Color.FromRgb(0xFE, 0xF2, 0xF2));
    // The error background is light in both themes, so the text must be dark in both: in the dark theme the field's own
    // text colour is nearly white and the rejected value could not be read.
    private static readonly Brush ErrorForeground = Frozen(Color.FromRgb(0x11, 0x18, 0x27));
    private static readonly ConditionalWeakTable<Control, Saved> Marked = new();

    private sealed record Saved(object BorderBrush, object Background, object ToolTip, object Foreground);

    /// <summary>Reads a decimal number; an unreadable value or one <paramref name="accept"/> refuses is marked with <paramref name="message"/>.</summary>
    public static bool Number(TextBox? box, out double value, string message, Func<double, bool>? accept = null, params string[] units)
    {
        bool ok = NumberInput.TryParse(box?.Text, out value, units) && (accept?.Invoke(value) ?? true);
        Show(box, ok, message);
        return ok;
    }

    /// <summary>Reads a whole number; see <see cref="Number"/>.</summary>
    public static bool Integer(TextBox? box, out int value, string message, Func<int, bool>? accept = null, params string[] units)
    {
        bool ok = NumberInput.TryParseInt(box?.Text, out value, units) && (accept?.Invoke(value) ?? true);
        Show(box, ok, message);
        return ok;
    }

    /// <summary>Marks <paramref name="control"/> invalid (with <paramref name="message"/> as tooltip) or restores its own look.</summary>
    public static bool Show(Control? control, bool valid, string message)
    {
        if (control == null)
            return valid;
        if (valid)
        {
            Clear(control);
            return true;
        }

        if (!Marked.TryGetValue(control, out _))
        {
            Marked.Add(control, new Saved(
                control.ReadLocalValue(Control.BorderBrushProperty),
                control.ReadLocalValue(Control.BackgroundProperty),
                control.ReadLocalValue(FrameworkElement.ToolTipProperty),
                control.ReadLocalValue(Control.ForegroundProperty)));
        }
        control.BorderBrush = ErrorBorder;
        control.Background = ErrorBackground;
        control.Foreground = ErrorForeground;
        control.ToolTip = message;
        return false;
    }

    /// <summary>Restores the look <paramref name="control"/> had before it was marked.</summary>
    public static void Clear(Control? control)
    {
        if (control == null || !Marked.TryGetValue(control, out var saved))
            return;
        Marked.Remove(control);
        Restore(control, Control.BorderBrushProperty, saved.BorderBrush);
        Restore(control, Control.BackgroundProperty, saved.Background);
        Restore(control, FrameworkElement.ToolTipProperty, saved.ToolTip);
        Restore(control, Control.ForegroundProperty, saved.Foreground);
    }

    public static bool IsMarked(Control? control) => control != null && Marked.TryGetValue(control, out _);

    private static void Restore(DependencyObject target, DependencyProperty property, object local)
    {
        if (local is BindingExpressionBase binding)
            BindingOperations.SetBinding(target, property, binding.ParentBindingBase);
        else if (local == DependencyProperty.UnsetValue || local is Expression)
            target.ClearValue(property);
        else
            target.SetValue(property, local);
    }

    private static Brush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
