using System.Text.Json.Serialization;

namespace FinestSteelCalculator.Core.Models;

/// <summary>Additional cutting time for one material group and exact thickness, shared by all machines.</summary>
public sealed class CutTimeAdjustment
{
    [JsonPropertyName("material_group")]
    public string MaterialGroup { get; set; } = string.Empty;
    [JsonPropertyName("thickness_mm")]
    public double ThicknessMm { get; set; }
    [JsonPropertyName("percent")]
    public double Percent { get; set; }
    [JsonPropertyName("minutes_per_part")]
    public double MinutesPerPart { get; set; }
}
