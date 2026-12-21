using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace FinestSteelCalculator.App.Wpf.Common;

/// <summary>Keyboard shortcuts must never take the characters a user is typing into a field or a grid cell.</summary>
public static class InputKeys
{
    /// <summary>True when <paramref name="element"/> takes typed text: a text box (also the one inside an editable
    /// combo box), a password box, or anything inside a DataGrid cell that is in edit mode.</summary>
    public static bool IsTypingText(object? element)
    {
        for (var node = element as DependencyObject; node != null; node = Parent(node))
        {
            if (node is TextBoxBase or PasswordBox)
                return true;
            if (node is DataGridCell cell)
                return cell.IsEditing;
        }
        return false;
    }

    /// <summary>
    /// Quantity change for the parts grid shortcut: + / numpad + = +1, - / numpad - = -1, Shift ×10, Ctrl ×100.
    /// Returns 0 (not a shortcut, the key is left alone) while text is being typed, when the current cell is not
    /// the quantity cell, or with Alt (AltGr is Ctrl+Alt and types characters such as '\').
    /// On an Estonian keyboard Shift + '+' is '?' and Shift + '-' is '_'.
    /// </summary>
    public static int QuantityDelta(Key key, ModifierKeys modifiers, bool typingText, bool onQuantityColumn)
    {
        if (typingText || !onQuantityColumn || modifiers.HasFlag(ModifierKeys.Alt))
            return 0;

        int delta = key switch
        {
            Key.Add or Key.OemPlus => 1,
            Key.Subtract or Key.OemMinus => -1,
            _ => 0
        };
        if (modifiers.HasFlag(ModifierKeys.Shift)) delta *= 10;
        if (modifiers.HasFlag(ModifierKeys.Control)) delta *= 100;
        return delta;
    }

    private static DependencyObject? Parent(DependencyObject node)
        => node is Visual ? VisualTreeHelper.GetParent(node) ?? LogicalTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node);
}
