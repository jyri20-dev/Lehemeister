using FinestSteelCalculator.App.Wpf.Services;
using System.Windows;

namespace FinestSteelCalculator.App.Wpf.Views;

public partial class PdfExportOptionsDialog : Window
{
    public NestingPdfExportOptions Options { get; private set; } = new();

    public PdfExportOptionsDialog()
    {
        InitializeComponent();
        Loaded += (_, _) => UiLanguage.Apply(this, SharedState.Settings.Language);
    }

    private void BtnShowAll_Click(object sender, RoutedEventArgs e)
    {
        ChkMachine.IsChecked = false;
        ChkTime.IsChecked = false;
        ChkRemnant.IsChecked = false;
        ChkArea.IsChecked = false;
        ChkUtilization.IsChecked = false;
        ChkSpacing.IsChecked = false;
    }

    private void BtnContinue_Click(object sender, RoutedEventArgs e)
    {
        Options = new(
            ChkMachine.IsChecked == true, ChkTime.IsChecked == true,
            ChkRemnant.IsChecked == true, ChkArea.IsChecked == true,
            ChkUtilization.IsChecked == true, ChkSpacing.IsChecked == true);
        DialogResult = true;
    }

    private void BtnCancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
