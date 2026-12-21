using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.Infrastructure.Persistence;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace FinestSteelCalculator.App.Wpf.Views;

/// <summary>
/// 2.7.16 „Taasta varukoopiast…”: <see cref="ConfigBackups"/> loend (uuem enne; kuupäev, põhjus, suurus) ja valik.
/// Taastamise teeb kutsuja (<see cref="ConfigBackups.Restore"/>). Faile ei loe.
/// Kasutamine:
///   var dlg = new BackupRestoreDialog(new ConfigBackups().List(), folder) { Owner = this };
///   if (dlg.ShowDialog() == true) backups.Restore(dlg.SelectedBackup!.Path, App.ConfigDir);
/// </summary>
public partial class BackupRestoreDialog : Window
{
    /// <summary>Valitud varukoopia („Taasta valitud”).</summary>
    public ConfigBackupInfo? SelectedBackup { get; private set; }

    public BackupRestoreDialog() : this(Array.Empty<ConfigBackupInfo>(), string.Empty) { }

    public BackupRestoreDialog(IReadOnlyList<ConfigBackupInfo> backups, string folder)
    {
        InitializeComponent();
        TxtFolder.Text = folder.Length > 0 ? $"{T("Kaust:")} {folder}" : string.Empty;
        foreach (var b in backups)
            BackupList.Items.Add(new ListBoxItem
            {
                Content = $"{b.CreatedAt:dd.MM.yyyy HH:mm:ss}   {T(ReasonText(b.Reason))}   ({(b.Bytes / 1024.0).ToString("0", CultureInfo.CurrentCulture)} kB)",
                Tag = b,
                ToolTip = b.Path,
                Padding = new Thickness(6, 4, 6, 4),
            });
        if (backups.Count == 0)
            BackupList.Items.Add(new ListBoxItem { Content = "Varukoopiaid ei ole veel tehtud.", IsEnabled = false });
    }

    private static string T(string text) => UiLanguage.Translate(text, SharedState.Settings?.Language);

    /// <summary>Põhjus loetavalt (pre-import → enne importi …).</summary>
    public static string ReasonText(string reason) => reason switch
    {
        var r when r.StartsWith("pre-import", StringComparison.OrdinalIgnoreCase) => "enne seadete importi",
        var r when r.StartsWith("pre-restore", StringComparison.OrdinalIgnoreCase) => "enne taastamist",
        // pre-<versioon>: 2.7.16 uuendus tegi pre-2.7.16, 2.7.17 teeb pre-2.7.17 (sama sekundi teine koopia lõpeb „_2”).
        var r when ConfigUpgrade.IsPreUpgradeReason(r) => "enne uuendust " + r.Trim()[4..].Split('_')[0],
        var r => r,
    };

    private void BackupList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        => BtnRestore.IsEnabled = (BackupList.SelectedItem as ListBoxItem)?.Tag is ConfigBackupInfo;

    private void BackupList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (BtnRestore.IsEnabled) BtnRestore_Click(sender, e);
    }

    private void BtnRestore_Click(object sender, RoutedEventArgs e)
    {
        if ((BackupList.SelectedItem as ListBoxItem)?.Tag is not ConfigBackupInfo info) return;
        SelectedBackup = info;
        DialogResult = true;
    }

    private void BtnCancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
