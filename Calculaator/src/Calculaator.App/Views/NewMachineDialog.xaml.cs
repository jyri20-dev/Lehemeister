using FinestSteelCalculator.App.Wpf.Common;
using FinestSteelCalculator.Core.Models;
using System.Windows;
using System.Windows.Controls;

namespace FinestSteelCalculator.App.Wpf.Views;

/// <summary>
/// Dialoog uue masina lisamiseks (Masinad leht „Lisa masin”): nimi (kordumatu, mittetühi), mall, millelt seaded
/// kopeeritakse, ja nimest tuletatud id eelvaade. Reeglid on <see cref="MachineCatalog"/>-is.
/// Kasutamine:
///   var dlg = new NewMachineDialog(machines, template) { Owner = this };
///   if (dlg.ShowDialog() == true) machines.Add(dlg.Result!);
/// </summary>
public partial class NewMachineDialog : Window
{
    private readonly IReadOnlyList<MachineConfig> _existing;

    public MachineConfig? Result { get; private set; }
    /// <summary>Mall, mille seaded uus masin saab (valik dialoogis); null = mudeli vaikeväärtused.</summary>
    public MachineConfig? TemplateMachine => CbTemplate.SelectedItem as MachineConfig;

    public NewMachineDialog(IReadOnlyList<MachineConfig> existing, MachineConfig? template = null)
    {
        InitializeComponent();
        _existing = existing;
        CbTemplate.ItemsSource = existing.ToList();
        CbTemplate.SelectedItem = template != null && existing.Contains(template) ? template : existing.FirstOrDefault();
        CbTemplate.IsEnabled = existing.Count > 0;
        UpdatePreview();
        Loaded += (_, _) => TxtName.Focus();
    }

    private void TxtName_TextChanged(object sender, TextChangedEventArgs e)
    {
        UpdatePreview();
        if (InputFeedback.IsMarked(TxtName)) InputFeedback.Clear(TxtName);
    }

    private void UpdatePreview()
        => TxtIdPreview.Text = $"ID (nimest, kordumatu): {MachineCatalog.UniqueId(TxtName.Text, _existing.Select(m => m.Id))}";

    /// <summary>Kontrollib nime (tühi või olemasolev nimi märgitakse punaseks) ja ehitab masina mallist.</summary>
    internal bool TryRead(out MachineConfig? machine)
    {
        machine = null;
        string? error = MachineCatalog.ValidateNewName(TxtName.Text, _existing);
        if (!InputFeedback.Show(TxtName, error == null, error ?? string.Empty))
            return false;
        machine = MachineCatalog.CreateFromTemplate(TxtName.Text, TemplateMachine, _existing);
        return true;
    }

    private void BtnOk_Click(object sender, RoutedEventArgs e)
    {
        if (!TryRead(out var machine)) return;
        Result = machine;
        DialogResult = true;
    }

    private void BtnCancel_Click(object sender, RoutedEventArgs e)
        => DialogResult = false;
}
