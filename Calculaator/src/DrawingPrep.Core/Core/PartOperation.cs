namespace FinestSteelCalculator.Core.Models;

public class PartOperation
{
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Unit { get; set; } = string.Empty;
    public int Quantity { get; set; } = 1;
    public double UnitPrice { get; set; }
    public double SetupMin { get; set; }
    public double RunMin { get; set; }
    public double TotalPrice => UnitPrice * Quantity;
    public double TotalRunMin => RunMin * Quantity;
}
