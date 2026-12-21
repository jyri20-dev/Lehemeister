using System.Windows;
using System.Windows.Controls;

namespace FinestSteelCalculator.App.Wpf.Common;

/// <summary>
/// Veerupäise kohtspikker. App.xaml päisestiil näitab hiire all vaikimisi päise enda teksti (kitsaks veetud veerus on
/// pealkiri ikkagi loetav); lühendatud päisele (LTT tabel: vGK, PCS red, Std) antakse siin täisnimi koos ühikuga.
/// </summary>
public static class GridHeader
{
    public static readonly DependencyProperty TipProperty = DependencyProperty.RegisterAttached(
        "Tip", typeof(string), typeof(GridHeader), new PropertyMetadata(null));

    public static string? GetTip(DataGridColumn column) => (string?)column.GetValue(TipProperty);
    public static void SetTip(DataGridColumn column, string? value) => column.SetValue(TipProperty, value);
}
