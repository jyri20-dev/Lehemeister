namespace FinestSteelCalculator.Core.Models;

public class TechnologyRule
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public bool Enabled { get; set; } = true;
    public int Priority { get; set; }

    public string MachineId { get; set; } = string.Empty;
    public string MaterialKey { get; set; } = string.Empty;
    public string MaterialGroup { get; set; } = string.Empty;
    public string MaterialMark { get; set; } = string.Empty;
    public string Gas { get; set; } = string.Empty;

    public double ThicknessMinMm { get; set; }
    public double ThicknessMaxMm { get; set; } = double.MaxValue;

    public double? CutSpeedMmMin { get; set; }
    public double? PierceTimeSec { get; set; }
    public double? KerfMm { get; set; }
    public double? LeadInMm { get; set; }
    public double? RapidSpeedMmMin { get; set; }
    public double? RapidFactor { get; set; }

    public string Notes { get; set; } = string.Empty;
    public Dictionary<string, object> Raw { get; set; } = new();
}
