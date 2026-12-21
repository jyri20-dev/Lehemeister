namespace FinestSteelCalculator.Core.Models;
public class MachineDefinition
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Vendor { get; set; } = string.Empty;
    public bool Visible { get; set; } = true;
    public Dictionary<string, object?> Data { get; set; } = new();
}