namespace FinestSteelCalculator.Core.Geometry;

/// <summary>Part spacing in millimetres.
/// 2.7.29 (Jüri 14.10): without TwinLine the ordinary spacing rule applies – the default spacing by thickness (blank = automatic) or a manual value of
/// at least the minimum by thickness; 0 mm is no longer allowed (the old 0 mm confirmation is gone). A spacing below the minimum exists only as the
/// TwinLine beam (<c>twinline_beam_mm</c>, default 0.125 mm) between two TwinLine parts, on a machine that allows TwinLine (Laser 1, Star 12).
/// The geometry, area, price, weight and cut length of a part never change – only the room the layout leaves between parts.</summary>
public static class PartSpacingPolicy
{
    /// <summary>Default beam width: the spacing between two parts when TwinLine is on (settings.json <c>twinline_beam_mm</c>).</summary>
    public const double DefaultTwinLineBeamMm = 0.125;
    /// <summary>Largest value the setting accepts (the validator range is 0–2 mm).</summary>
    public const double MaxTwinLineBeamMm = 2.0;
    /// <summary>Numerical slack the checks accept under the TwinLine beam (mm): numerical noise only, not the 0.01 mm of the ordinary spacing rule.</summary>
    public const double TwinLineToleranceMm = 0.001;

    public static double MinimumMm(double thicknessMm) => thicknessMm <= 5 ? 5 : thicknessMm <= 10 ? 7.5 : thicknessMm <= 20 ? 10 : 15;

    public static double AutomaticMm(double thicknessMm) => thicknessMm <= 5 ? 5 : thicknessMm <= 15 ? 10 : thicknessMm <= 20 ? 14 : 25;

    /// <summary>A manual ordinary spacing: at least the minimum by thickness. 0 mm is not allowed any more (2.7.29).</summary>
    public static bool IsAllowed(double gapMm, double thicknessMm) =>
        double.IsFinite(gapMm) && double.IsFinite(thicknessMm) && thicknessMm > 0 && gapMm >= MinimumMm(thicknessMm);

    /// <summary>The ordinary spacing of a nester that has no spacing field of its own (the SVGnest window): the settings value
    /// (Seaded: väikseim vahe), but never below the minimum by thickness – the setting accepts 0, and 0 mm is not a spacing any more (2.7.29).</summary>
    public static double OrdinaryFloorMm(double settingMm, double thicknessMm)
        => Math.Max(double.IsFinite(settingMm) ? settingMm : 0, MinimumMm(double.IsFinite(thicknessMm) && thicknessMm > 0 ? thicknessMm : 0));

    /// <summary>A usable beam width: a finite value in 0–<see cref="MaxTwinLineBeamMm"/>, anything else (NaN, negative, too large)
    /// becomes the default / the nearest limit, so a damaged setting cannot make a nest unplaceable.</summary>
    public static double NormalizeBeamMm(double beamMm)
        => !double.IsFinite(beamMm) ? DefaultTwinLineBeamMm : Math.Clamp(beamMm, 0, MaxTwinLineBeamMm);
}
