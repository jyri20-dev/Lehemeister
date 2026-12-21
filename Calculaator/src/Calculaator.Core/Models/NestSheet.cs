namespace FinestSteelCalculator.Core.Models;

public class NestSheet
{
    public int Index { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }

    // Põhinimi
    public List<PlacedPart> PlacedParts { get; set; } = new();

    // Ühilduvus varasemate failidega
    public List<PlacedPart> Placed
    {
        get => PlacedParts;
        set => PlacedParts = value;
    }

    /// <summary>
    /// Mitu korda sama layoute tuleb lõigata.
    /// Kui 1, siis unikaalne leht. Kui 3, siis sama lehte lõigatakse 3x.
    /// </summary>
    public int RepeatCount { get; set; } = 1;

    public string SheetName { get; set; } = string.Empty;

    /// <summary>2.7.31 (ladumise suund, kiri p 3.1): kuhu jääk jääb – true = paremale (detailid laotud veergudena, kasutatud pikkus X-telge mööda),
    /// false = üles (read vasakult paremale). null = lehe kuju järgi (senine: laial lehel paremale). Paneb nestingu mootor.</summary>
    public bool? RemnantAlongX { get; set; }

    /// <summary>Jüri 28.10: nurk, kust detailid on laotud (nestingu mootor lükkab need sinna). Jääk ja kulu mõõdetakse sellest nurgast; vaikimisi alt vasak.</summary>
    public FinestSteelCalculator.Core.Geometry.NestStartCorner StartCorner { get; set; }

    /// <summary>Jüri 10.11 (jäägiladu): leht on laojääk (<see cref="StockRemnant.Id"/>) – seda on täpselt üks (kordus alati 1), lehe mõõt on
    /// jäägi mõõt. null = tavaline leht.</summary>
    public string? StockRemnantId { get; set; }

    /// <summary>Laojäägi number „J-0012” (lõuendil, kaardil ja ekspordis „Jääk J-0012”).</summary>
    public string? StockRemnantNumber { get; set; }

    public bool IsStockRemnant => !string.IsNullOrEmpty(StockRemnantId);

    /// <summary>Kopeerib laojäägi tähise teiselt lehelt (lehe koopiad: nurka lükkamine, ümberarvutus, projekti avamine).</summary>
    public NestSheet WithStockRemnantOf(NestSheet other)
    {
        StockRemnantId = other.StockRemnantId;
        StockRemnantNumber = other.StockRemnantNumber;
        return this;
    }

    public double UsedArea => PlacedParts.Sum(EstimatePartAreaMm2);
    public double UtilPct => Width <= 0 || Height <= 0 ? 0 : UsedArea / (Width * Height) * 100.0;

    private static double EstimatePartAreaMm2(PlacedPart placed)
    {
        if (placed.Part.SourceMeta.TryGetValue("net_area_mm2", out var nav))
        {
            if (nav is System.Text.Json.JsonElement nj && nj.ValueKind == System.Text.Json.JsonValueKind.Number && nj.TryGetDouble(out var nv) && nv > 0) return nv;
            if (nav is double nd && nd > 0) return nd;
            if (nav is float nf && nf > 0) return nf;
            if (nav is int ni && ni > 0) return ni;
            if (nav is decimal nm && nm > 0) return (double)nm;
            if (nav is string ns && double.TryParse(ns, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var np) && np > 0)
                return np;
        }

        if (placed.Part.SourceMeta.TryGetValue("AreaMm2", out var av))
        {
            if (av is System.Text.Json.JsonElement aj && aj.ValueKind == System.Text.Json.JsonValueKind.Number && aj.TryGetDouble(out var an) && an > 0) return an;
            if (av is double ad && ad > 0) return ad;
            if (av is float af && af > 0) return af;
            if (av is int ai && ai > 0) return ai;
            if (av is decimal am && am > 0) return (double)am;
            if (av is string s && double.TryParse(s, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var parsed) && parsed > 0)
                return parsed;
        }

        return FinestSteelCalculator.Core.Geometry.NestGeometry.NetArea(placed.Part);
    }

    public int LayoutPartCount => PlacedParts.Count;
    public int ProducedPartCount => PlacedParts.Count * Math.Max(1, RepeatCount);
    public double ProducedArea => UsedArea * Math.Max(1, RepeatCount);
    public string DisplayName => RepeatCount > 1 ? $"{SheetName} ×{RepeatCount}" : SheetName;
    public string RepeatLabel => RepeatCount > 1 ? $"Sama leht {RepeatCount}x" : "1x";
}
