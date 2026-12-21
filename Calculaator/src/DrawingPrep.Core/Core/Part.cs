namespace FinestSteelCalculator.Core.Models;

public class Part
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = "Detail";
    public double WidthMm { get; set; } = 100;
    public double HeightMm { get; set; } = 100;
    public double ThicknessMm { get; set; }
    public int Quantity { get; set; } = 1;
    public string MaterialKey { get; set; } = string.Empty;
    public double PerimeterMm { get; set; }
    public int PierceCount { get; set; } = 1;
    public int ColorIndex { get; set; }
    public string FilePath { get; set; } = string.Empty;
    public List<List<Point2D>> Outlines { get; set; } = new();
    /// <summary>Confirmed internal open cuts, separate from the material boundary.</summary>
    public List<PartPath> OpenCutPaths { get; set; } = new();
    /// <summary>Open or closed engraving paths; never included in cut area, holes or cut pricing.</summary>
    public List<PartPath> EngravingPaths { get; set; } = new();
    /// <summary>Kontuuride kokkuvõte (pikkus, kast, nurgad, välis/auk) LTT lõikeaja jaoks; tühi vanades failides.</summary>
    public List<ContourInfo> Contours { get; set; } = new();
    public List<PartOperation> Operations { get; set; } = new();
    public double UnitPrice { get; set; }
    public double TotalPrice { get; set; }
    public double CutTimeMin { get; set; }
    /// <summary>Lõikeaja allika olek Kalkulatsiooni lehelt (<see cref="CutTimeStatuses"/>): "kalibreeritud", "kalibreerimata",
    /// "LTT", "LTT, torge puudub" või tühi (arvutamata). Sama tähendus kui CalcRowItem.CutTimeStatus; Monitor-eksport hoiatab,
    /// kui eksporditav aeg pole kalibreeritud (LTT aeg on kalibreeritud; torkeajata LTT aeg saab oma hoiatuse).</summary>
    public string CutTimeStatus { get; set; } = string.Empty;
    public double WeightKg { get; set; }
    public double OperationsPrice { get; set; }
    public string SourceType { get; set; } = "DXF";
    public Dictionary<string, object> SourceMeta { get; set; } = new();
    /// <summary>True for a pricing envelope inferred from title-block dimensions, not a cut-ready drawing.</summary>
    public bool IsEstimateOnly => SourceMeta.TryGetValue("estimate_only", out var value) &&
        (value is true || value is System.Text.Json.JsonElement json && json.ValueKind == System.Text.Json.JsonValueKind.True);
    public bool Mirrorable { get; set; }
    /// <summary>2.7.29 (Jüri 14.10): kas see detail võib kasutada TwinLine'i (ühislõiget). null = automaatne: neljakandiline detail
    /// (välisserv on ristkülik, augud lubatud) on sees, muu väljas. Kasutaja valik (veerg „TwinLine”) on true/false ja jääb alles
    /// (projekt, kloonid). Kahe sees oleva detaili vahel on kiire laius, kõigil teistel paaridel tavaline vahe (<see cref="Geometry.NestRules.PairGap"/>).</summary>
    public bool? TwinLineSetting { get; set; }

    /// <summary>Kehtiv TwinLine'i luba: kasutaja valik või, kui seda pole, detaili kuju järgi (<see cref="Geometry.TwinLineRule"/>).
    /// 2.7.30 (Jüri 22.10): TwinLine ainult kandilistel detailidel – kaarjat/ümarat detaili ei saa ka käsitsi sisse lülitada (valik true jääb
    /// sellisel detailil kehtetuks), ristküliku saab välja lülitada. Omistamine fikseerib kasutaja valiku. Ei serialiseerita (salvestub <see cref="TwinLineSetting"/>).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool TwinLineAllowed
    {
        get => AutomaticTwinLine && (TwinLineSetting ?? true);
        set => TwinLineSetting = value;
    }

    /// <summary>Automaatne väärtus kuju järgi (ristkülik = true); vahemälus kontuuride loendi kohta (kloonid jagavad loendit), kuni loend vahetub.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool AutomaticTwinLine => Geometry.TwinLineRule.IsRectangularCached(Outlines);
    public bool MicrotabsEnabled { get; set; }
    public int MicrotabCount { get; set; }
    public double MicrotabSpacingMm { get; set; }
    public bool IncludeInterior { get; set; } = true;
    /// <summary>Allowed rotation ranges, e.g. "0±25; 180±25" (grain direction). Empty = job default.</summary>
    public string AllowedAngles { get; set; } = string.Empty;
    /// <summary>Whether other parts may be nested inside this part's holes (also needs the global setting).</summary>
    public bool AllowPartsInHoles { get; set; } = true;
    public bool HasDxf => !string.IsNullOrWhiteSpace(FilePath);
    public double TotalWithOps => TotalPrice;
}
