namespace FinestSteelCalculator.Core.Models;
public class MaterialDefinition
{
    public string Key { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public Dictionary<string, object?> Data { get; set; } = new();
}