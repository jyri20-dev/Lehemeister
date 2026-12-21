namespace FinestSteelCalculator.Core.Models;

public class MaterialConfig
{
    public string  Key          { get; set; } = string.Empty;
    public string  Name         { get; set; } = string.Empty;
    public string  Group        { get; set; } = string.Empty;
    public string  Mark         { get; set; } = string.Empty;
    public double  ThicknessMm  { get; set; }
    public double  Density      { get; set; }   // g/cm³
    public double  PricePerKg   { get; set; }
    public double  PricePerM2   { get; set; }
    public double  SpeedFactor  { get; set; } = 1.0;
    public double  PierceFactor { get; set; } = 1.0;
    public List<string> SheetSizes { get; set; } = new();
    public Dictionary<string, object> Raw { get; set; } = new();

    // Mugavuse omadus UI-le
    public string DisplayName => $"{Group.ToUpperInvariant()}  {Mark}  {ThicknessMm:0.##} mm";
    public string GroupLabel  => Group switch
    {
        "alumiinium"  => "Alumiinium",
        "roostevaba"  => "Roostevaba teras",
        "must_teras"  => "Must teras",
        "eri"         => "Erimaterjal",
        _             => Group
    };
}
