using FinestSteelCalculator.Core.Common;
using FinestSteelCalculator.Core.Models;
using System.Collections.ObjectModel;
namespace FinestSteelCalculator.App.Wpf.ViewModels;
public class HomeViewModel : ObservableObject
{
    public ObservableCollection<Part> Parts { get; } = new();
    public HomeViewModel()
    {
        Parts.Add(new Part { Name = "Detail A", WidthMm = 250, HeightMm = 100, ThicknessMm = 3, Quantity = 4, MaterialKey = "S235" });
        Parts.Add(new Part { Name = "Detail B", WidthMm = 180, HeightMm = 160, ThicknessMm = 4, Quantity = 2, MaterialKey = "S355" });
        Parts.Add(new Part { Name = "Detail C", WidthMm = 90, HeightMm = 90, ThicknessMm = 2, Quantity = 12, MaterialKey = "AL" });
    }
}