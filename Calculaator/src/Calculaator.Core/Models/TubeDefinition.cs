namespace FinestSteelCalculator.Core.Models;

public enum TubeProfile { Round, Square, Rectangular, Oval }

/// <summary>Ühe torulõike geomeetria definitsioon.</summary>
public class TubeDefinition
{
    public string Id   { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = "Toru";

    public TubeProfile Profile { get; set; } = TubeProfile.Round;

    // Ümmargune toru
    public double OuterDiameterMm { get; set; } = 60;

    // Kanttoru / ristkülikukujuline
    public double WidthMm  { get; set; } = 60;
    public double HeightMm { get; set; } = 40;

    // Kõik torud
    public double WallThicknessMm { get; set; } = 3;
    public double LengthMm        { get; set; } = 6000;
    public string MaterialKey     { get; set; } = string.Empty;

    // Lõikude nimekiri
    public List<TubeCut> Cuts { get; set; } = new();

    // Arvutatud (kirjutatakse TubeService poolt)
    public double UnwrapWidthMm  { get; set; }   // ümmargune: π × D
    public double ScrapLengthMm  { get; set; }
    public double UtilizationPct { get; set; }
}

/// <summary>Üks lõige torumooduli cut-list-is.</summary>
public class TubeCut
{
    public string Id       { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Name     { get; set; } = "Lõige";
    public int    Quantity { get; set; } = 1;
    public double LengthMm { get; set; } = 200;
    public double AngleDeg { get; set; } = 90;   // Lõikenurk (90 = sirge lõige)

    // Arvutatud
    public double UnitPrice  { get; set; }
    public double TotalPrice { get; set; }
}
