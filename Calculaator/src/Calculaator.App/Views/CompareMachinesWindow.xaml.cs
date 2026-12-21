using FinestSteelCalculator.App.Wpf.Models;
using FinestSteelCalculator.Infrastructure.Services;
using System.Windows;

namespace FinestSteelCalculator.App.Wpf.Views;

public partial class CompareMachinesWindow : Window
{
    public CompareMachinesWindow(CalcRowItem row)
    {
        InitializeComponent();
        TxtPartTitle.Text = $"Detail: {row.Name}  ({row.Width:0.#}×{row.Height:0.#}×{row.Thickness:0.#} mm)";

        var matMap = SharedState.Materials.ToDictionary(m => m.Key, m => m);
        var rows = new List<CompareRow>();

        foreach (var machine in SharedState.Machines)
        {
            if (!matMap.TryGetValue(row.MaterialKey, out var mat)) continue;

            var res = PricingService.Calculate(
                row.Width, row.Height, row.Area, row.Perimeter, row.Thickness,
                row.PierceCount, row.Quantity, mat, machine, SharedState.Settings, SharedState.Technologies,
                SharedState.CutTimeCalibration, SharedState.SelectedCutGas, SharedState.CuttingParameters, CalcPage.ContoursFor(row), SharedState.TruTopsRules);

            rows.Add(new CompareRow
            {
                MachineName = machine.Name,
                HourlyRate = $"{machine.HourlyRate:0.00}",
                Speed = $"{res.CutSpeedMmMin:0}",
                // Kalibreerimata masinal on aeg reeglipõhine hinnang, mitte BySofti andmetel kalibreeritud.
                CutMin = res.CutTimeCalibrated ? $"{res.CutTimeMin:0.00}" : $"{res.CutTimeMin:0.00} (kalibreerimata)",
                MatCost = $"{res.MaterialCostEur:0.00}",
                CutCost = $"{res.CutCostEur:0.00}",
                UnitPrice = $"{res.TotalPriceEur:0.00}",
            });
        }

        // Sorteeri hinna järgi
        rows.Sort((a, b) =>
            double.Parse(a.UnitPrice).CompareTo(double.Parse(b.UnitPrice)));

        CompareGrid.ItemsSource = rows;
    }

    private void BtnClose_Click(object s, RoutedEventArgs e) => Close();
}

public class CompareRow
{
    public string MachineName { get; set; } = "";
    public string HourlyRate { get; set; } = "";
    public string Speed { get; set; } = "";
    public string CutMin { get; set; } = "";
    public string MatCost { get; set; } = "";
    public string CutCost { get; set; } = "";
    public string UnitPrice { get; set; } = "";
}
