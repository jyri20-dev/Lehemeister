using Microsoft.Win32;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

using MessageBox = FinestSteelCalculator.App.Wpf.Services.LocalizedMessageBox;

namespace FinestSteelCalculator.App.Wpf.Views;

public partial class LogsPage : Page
{
    public LogsPage()
    {
        InitializeComponent();
        Loaded += (_, _) => Refresh();
    }

    private void Refresh()
    {
        var lines = AppLogger.ReloadFromFile();

        // Color-code log lines
        TxtLogs.Text = string.Join(Environment.NewLine, lines);
        TxtLogInfo.Text    = $"Viimati uuendatud {DateTime.Now:HH:mm:ss}";
        TxtLineCount.Text  = $"{lines.Count} rida";
        LogScroll.ScrollToEnd();
    }

    private void BtnRefresh_Click(object s, RoutedEventArgs e) => Refresh();

    private void BtnClear_Click(object s, RoutedEventArgs e)
    {
        AppLogger.Clear();
        Refresh();
    }

    private void BtnExport_Click(object s, RoutedEventArgs e)
    {
        try
        {
            var dlg = new SaveFileDialog
            {
                Title    = "Ekspordi logi",
                FileName = $"app_log_{DateTime.Now:yyyyMMdd_HHmmss}.txt",
                Filter   = "Tekstifailid (*.txt)|*.txt|Kõik failid (*.*)|*.*"
            };
            if (dlg.ShowDialog() == true)
            {
                var path = AppLogger.ExportSnapshot(dlg.FileName);
                if (!string.IsNullOrWhiteSpace(path))
                    TxtLogInfo.Text = $"Eksporditud: {System.IO.Path.GetFileName(path)}";
                Refresh();
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Eksport ebaõnnestus:\n{ex.Message}", "Logi",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void BtnOpenFolder_Click(object s, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo
                { FileName = AppLogger.LogDirectory, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Kausta avamine ebaõnnestus:\n{ex.Message}", "Logi",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
