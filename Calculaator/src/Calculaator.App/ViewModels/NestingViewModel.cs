using FinestSteelCalculator.Core.Common;
using FinestSteelCalculator.Core.Models;
using System.Collections.ObjectModel;
namespace FinestSteelCalculator.App.Wpf.ViewModels;
public class NestingViewModel : ObservableObject
{
    public ObservableCollection<PlacedPart> Placements { get; } = new();
    public NestingViewModel()
    {
        Placements.Add(new PlacedPart { Part = new Part { Name = "Detail A" }, SheetIndex = 1, X = 30, Y = 30, Width = 250, Height = 100, AngleDegrees = 0 });
        Placements.Add(new PlacedPart { Part = new Part { Name = "Detail B" }, SheetIndex = 1, X = 300, Y = 30, Width = 180, Height = 160, AngleDegrees = 0 });
    }
}