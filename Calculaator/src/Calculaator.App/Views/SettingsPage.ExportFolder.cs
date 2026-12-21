using FinestSteelCalculator.App.Wpf.Services;
using Microsoft.Win32;
using System.IO;
using System.Windows;

namespace FinestSteelCalculator.App.Wpf.Views;

/// <summary>27.10 (Jüri): „Ekspordi kaust (see arvuti)” vahekaardil „Nesting ja eksport”. Kaust on arvuti- ja kasutajapõhine
/// (<see cref="LocalSettings"/>, local.json) ega lähe settings.json-i ega seadete paketti.</summary>
public partial class SettingsPage
{
    private static string ExportL(string et, string en) => SharedState.Settings?.Language == "en" ? en : et;

    private void ExportFolderPanel_Loaded(object sender, RoutedEventArgs e) => ShowExportFolder(LocalSettings.Load().ExportFolder);

    /// <summary>Näitab kausta ja selle olekut: määramata (küsitakse iga kord), olemas või kättesaamatu (eksport küsib siis salvestuskohta).</summary>
    private void ShowExportFolder(string folder, string? done = null)
    {
        folder = folder.Trim();
        TxtExportFolder.Text = folder;
        TxtExportFolder.ToolTip = folder.Length > 0 ? folder : null;
        bool exists = folder.Length > 0 && Directory.Exists(folder);
        BtnOpenExportFolder.IsEnabled = exists;
        BtnClearExportFolder.IsEnabled = folder.Length > 0;
        StatusKind kind;
        string text;
        if (folder.Length == 0)
        {
            kind = StatusKind.Info;
            text = ExportL("Kaust määramata – salvestuskohta küsitakse iga kord.", "No folder set – you are asked where to save every time.");
        }
        else if (exists)
        {
            kind = StatusKind.Ok;
            text = ExportL("Ekspordi nupp salvestab siia küsimata.", "Export saves here without asking.");
        }
        else
        {
            kind = StatusKind.Warn;
            text = ExportL("Kausta ei leitud (nt võrguketas lahti ühendatud) – eksport küsib salvestuskohta, kuni kaust on jälle kättesaadav.",
                "Folder not found (e.g. network drive disconnected) – export asks where to save until the folder is available again.");
        }
        TxtExportFolderStatus.Text = done == null ? text : $"✓ {done} {DateTime.Now:HH:mm:ss}. {text}";
        StatusBrush.Apply(TxtExportFolderStatus, kind);
    }

    private void BtnChooseExportFolder_Click(object sender, RoutedEventArgs e)
    {
        var local = LocalSettings.Load();
        var dialog = new OpenFolderDialog { Title = ExportL("Vali ekspordi kaust (see arvuti)", "Choose the export folder (this computer)"), Multiselect = false };
        string? start = ExportFileNames.NearestExistingFolder(local.ExportFolder, Directory.Exists)
                        ?? ExportFileNames.NearestExistingFolder(local.LastExportFolder, Directory.Exists);
        if (start != null) dialog.InitialDirectory = start;
        bool chosen = Window.GetWindow(this) is { } owner ? dialog.ShowDialog(owner) == true : dialog.ShowDialog() == true;
        if (!chosen || string.IsNullOrWhiteSpace(dialog.FolderName)) return;
        SaveExportFolder(local, dialog.FolderName, ExportL("Kaust salvestatud", "Folder saved"));
    }

    private void BtnOpenExportFolder_Click(object sender, RoutedEventArgs e)
    {
        string folder = TxtExportFolder.Text.Trim();
        if (MonitorExportSaver.OpenFolder(folder)) return;
        TxtExportFolderStatus.Text = ExportL($"Kausta ei saa avada: {folder}", $"Cannot open the folder: {folder}");
        StatusBrush.Apply(TxtExportFolderStatus, StatusKind.Error);
    }

    private void BtnClearExportFolder_Click(object sender, RoutedEventArgs e)
        => SaveExportFolder(LocalSettings.Load(), "", ExportL("Kaust eemaldatud", "Folder removed"));

    private void SaveExportFolder(LocalSettings local, string folder, string done)
    {
        local.ExportFolder = folder.Trim();
        if (!local.Save(out var error))
        {
            TxtExportFolderStatus.Text = ExportL("Salvestamine ebaõnnestus (local.json): ", "Saving failed (local.json): ") + error;
            StatusBrush.Apply(TxtExportFolderStatus, StatusKind.Error);
            AppLogger.Log("Seaded", "Ekspordi kausta salvestamine ebaõnnestus: " + error);
            return;
        }
        AppLogger.Log("Seaded", local.ExportFolder.Length > 0 ? $"Ekspordi kaust (see arvuti): {local.ExportFolder}" : "Ekspordi kaust eemaldatud");
        ShowExportFolder(local.ExportFolder, done);
    }
}
