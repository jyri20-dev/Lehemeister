using FinestSteelCalculator.Core.Common;
namespace FinestSteelCalculator.App.Wpf.ViewModels;
public class SettingsViewModel : ObservableObject
{
    private string _selectedMachine = "Laser 1";
    private double _sheetWidth = 3000;
    private double _sheetHeight = 1500;
    private double _partGap = 5;
    private double _margin = 5;
    public string SelectedMachine { get => _selectedMachine; set => SetProperty(ref _selectedMachine, value); }
    public double SheetWidth { get => _sheetWidth; set => SetProperty(ref _sheetWidth, value); }
    public double SheetHeight { get => _sheetHeight; set => SetProperty(ref _sheetHeight, value); }
    public double PartGap { get => _partGap; set => SetProperty(ref _partGap, value); }
    public double Margin { get => _margin; set => SetProperty(ref _margin, value); }
}