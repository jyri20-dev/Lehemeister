namespace FinestSteelCalculator.Core.Models;

/// <summary>
/// Ühe lõikekontuuri kokkuvõte lõikeaja jaoks (TruTops LTT: Groß-/Mittel-/Kleinkontur klass suuruse järgi,
/// nurgad kiirenduse/pidurduse jaoks). Täidetakse DXF-impordil; vanade projektide ja BOX-failide puhul
/// tuletatakse Outlines-ist (<see cref="FinestSteelCalculator.Core.Geometry.ContourGeometry.FromOutlines"/>).
/// </summary>
public sealed class ContourInfo
{
    public double LengthMm { get; set; }
    public double BBoxWMm { get; set; }
    public double BBoxHMm { get; set; }
    /// <summary>Välispiir (paarisarvuline sügavus) = Großkontur; auk = klass suuruse järgi.</summary>
    public bool IsOuter { get; set; }
    /// <summary>Nurgad, kus lõikesuund muutub vähemalt <see cref="FinestSteelCalculator.Core.Geometry.ContourGeometry.CornerAngleDeg"/>° (ringil 0).</summary>
    public int CornerCount { get; set; }
    /// <summary>Avatud lõikejoon (ei sulgu); klassifitseeritakse nagu auk.</summary>
    public bool IsOpen { get; set; }
    /// <summary>Suletud kontuuri pindala mm² (shoelace, kaared segmenteeritult); TruTopsi reeglistiku klassipiirid
    /// (TcRegelwerk m_flaeche_min_* cm²) on pindala järgi. 0 = teadmata (vana projektifail, avatud joon) → varureegel 5×t/15×t.</summary>
    public double AreaMm2 { get; set; }

    public double MaxSideMm => Math.Max(BBoxWMm, BBoxHMm);
}
