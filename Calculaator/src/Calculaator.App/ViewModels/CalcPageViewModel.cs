using FinestSteelCalculator.App.Wpf.Common;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using Microsoft.Win32;
using System.Collections.ObjectModel;
using System.Windows;

using MessageBox = FinestSteelCalculator.App.Wpf.Services.LocalizedMessageBox;

namespace FinestSteelCalculator.App.Wpf.ViewModels;

public class CalcPageViewModel : ObservableObject
{
    private readonly IDxfImportService _dxfImportService;
    public ObservableCollection<Part> Parts { get; } = new();
    public RelayCommand ImportCommand { get; }

    public CalcPageViewModel(IDxfImportService dxfImportService)
    {
        _dxfImportService = dxfImportService;
        ImportCommand = new RelayCommand(async _ => await ImportAsync());
    }

    private async Task ImportAsync()
    {
        var ofd = new OpenFileDialog
        {
            Filter = "CAD files|*.dxf;*.step;*.stp;*.geo|All files|*.*",
            Multiselect = true
        };
        if (ofd.ShowDialog() != true) return;

        foreach (var file in ofd.FileNames)
        {
            try
            {
                var part = await _dxfImportService.ImportAsync(file);
                var existing = Parts.FirstOrDefault(p => p.Name.Equals(part.Name, StringComparison.OrdinalIgnoreCase)
                                                      && Math.Abs(p.WidthMm - part.WidthMm) < 0.1
                                                      && Math.Abs(p.HeightMm - part.HeightMm) < 0.1);
                if (existing is null) Parts.Add(part);
                else existing.Quantity += 1;
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "Import error");
            }
        }
    }
}
