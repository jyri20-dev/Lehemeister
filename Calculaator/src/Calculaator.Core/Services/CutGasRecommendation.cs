using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.Core.Services;

/// <summary>Sales estimate default. An operator's explicit selection takes priority.</summary>
public static class CutGasRecommendation
{
    public static string For(MaterialConfig material) => material.Group.Trim().ToLowerInvariant() switch
    {
        "must_teras" => "O2",
        "roostevaba" or "alumiinium" => "N2",
        _ => string.Empty
    };
}
