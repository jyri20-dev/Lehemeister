using FinestSteelCalculator.App.Wpf.Common;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using System.Collections.ObjectModel;

namespace FinestSteelCalculator.App.Wpf.ViewModels;

public class NestPageViewModel : ObservableObject
{
    private readonly INestingService _nestingService;
    public ObservableCollection<NestSheet> Sheets { get; } = new();
    public RelayCommand BuildNestCommand { get; }
    public double SheetWidth { get; set; } = 1500;
    public double SheetHeight { get; set; } = 3000;
    public double Gap { get; set; } = 5;
    public double Margin { get; set; } = 5;

    public NestPageViewModel(INestingService nestingService)
    {
        _nestingService = nestingService;
        BuildNestCommand = new RelayCommand(async p => await BuildNestAsync(p as IEnumerable<Part> ?? Enumerable.Empty<Part>()));
    }

    public async Task BuildNestAsync(IEnumerable<Part> parts)
    {
        Sheets.Clear();
        var result = await _nestingService.BuildNestAsync(parts, SheetWidth, SheetHeight, Gap, Margin);
        foreach (var sheet in result) Sheets.Add(sheet);
    }
}
