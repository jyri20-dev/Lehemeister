using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Microsoft.Win32;
using FinestSteelCalculator.Core.Geometry;

namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>The cleaner's destination is chosen before analysis and reused until the window closes.</summary>
internal sealed class DrawingOutputFolder : DockPanel
{
    private readonly TextBox path = new() { IsReadOnly = true, MinWidth = 120, MinHeight = 0, Height = 28, VerticalContentAlignment = VerticalAlignment.Center };

    // Native dialog boundary; the analysis and export remain testable without opening a dialog.
    internal Func<Window, string, string?> FolderPicker { get; set; } = PickFolder;

    public string SelectedFolder
    {
        get => path.Text;
        set { path.Text = value ?? ""; path.ToolTip = path.Text; }
    }

    public DrawingOutputFolder()
    {
        Margin = new Thickness(0, 4, 0, 4);
        var choose = new Button { Content = T("Vali kaust…"), MinHeight = 0, Height = 28, Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(8, 0, 0, 0) };
        SetDock(choose, Dock.Right); Children.Add(choose);
        var label = new Label { Content = T("Salvestuskaust"), Target = path, VerticalAlignment = VerticalAlignment.Center, Padding = new Thickness(0, 0, 10, 0) };
        SetDock(label, Dock.Left); Children.Add(label);
        AutomationProperties.SetName(path, T("Salvestuskaust"));
        Children.Add(path);
        ToolTip = T("Puhastatud DXF-id salvestatakse valitud kausta uude Puhastatud_… alamkausta. Originaalid jäävad alles.");
        choose.Click += (_, _) => { if (Window.GetWindow(this) is { } owner) Choose(owner); };
    }

    public bool EnsureSelected(Window owner) => Directory.Exists(SelectedFolder) || Choose(owner);

    private bool Choose(Window owner)
    {
        string? selected = FolderPicker(owner, SelectedFolder);
        if (string.IsNullOrWhiteSpace(selected) || !Directory.Exists(selected)) return false;
        SelectedFolder = selected;
        return true;
    }

    public string CreateRunDirectory()
    {
        if (!Directory.Exists(SelectedFolder)) throw new DirectoryNotFoundException(T("Valitud salvestuskausta ei leitud. Vali kaust uuesti."));
        string folder = Path.Combine(SelectedFolder, $"Puhastatud_{DateTime.Now:yyyyMMdd_HHmmss}_{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
        return folder;
    }

    private static string? PickFolder(Window owner, string initial)
    {
        var dialog = new OpenFolderDialog { Title = T(DwgTexts.SaveFolderTitle), Multiselect = false };
        if (Directory.Exists(initial)) dialog.InitialDirectory = initial;
        return dialog.ShowDialog(owner) == true ? dialog.FolderName : null;
    }

    private static string T(string text) => DwgTexts.T(text, DwgTexts.Language);
}
