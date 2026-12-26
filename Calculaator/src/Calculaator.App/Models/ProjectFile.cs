using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.App.Wpf.Models;

public class ProjectFile
{
    public DateTime SavedAt { get; set; }
    public string MachineId { get; set; } = string.Empty;
    /// <summary>Lõikegaas: "" = automaatne, "N2" või "O2". Vanas failis puudub = automaatne.</summary>
    public string CutGas { get; set; } = string.Empty;
    public string SelectedMaterialGroup { get; set; } = string.Empty;
    /// <summary>Klient/ettevõte, kellele projekt tehti — vanas failis puudub (tühi = pole valitud).</summary>
    public string ClientName { get; set; } = string.Empty;
    public string SelectedMaterialMark { get; set; } = string.Empty;
    public bool SelectedMaterialFilm { get; set; }
    public bool SelectedMaterialAnodized { get; set; }
    public string SelectedMaterialTemper { get; set; } = string.Empty;
    public double? SelectedThicknessMm { get; set; }
    /// <summary>2.7.33: valitud täpne laokirje (materjali võti); vanas failis puudub = mark ja paksus.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? SelectedMaterialKey { get; set; }
    public string PrimarySheetSizeText { get; set; } = string.Empty;
    public string SecondarySheetSizeText { get; set; } = string.Empty;
    public string TertiarySheetSizeText { get; set; } = string.Empty;
    public List<string> AdditionalSheetSizes { get; set; } = new();
    public bool UseSecondarySheet { get; set; }
    public bool UseTertiarySheet { get; set; }
    public string SheetPriorityMode { get; set; } = "LargestFirst";
    public ProjectNestingState? Nesting { get; set; }
    public List<ProjectRow> Rows { get; set; } = new();
    /// <summary>2.7.16 lõppkontrolli kinnitus (sõrmejälg, aeg, kinnitatud hoiatused, vaigistus); vanas failis puudub = kinnitamata.</summary>
    public FinalCheckState? FinalCheck { get; set; }
    /// <summary>Valitud masina lõikeaja profiil salvestamise hetkel ("2.7.16" / "2.7.15"); vanas failis tühi (2.7.15 või varasem).</summary>
    public string CutTimeModel { get; set; } = string.Empty;
    /// <summary>2.7.31 (partiid, Jüri 26.10): töö kõik partiid – igaüks oma masina, materjali, margi, paksuse, ridade ja nestinguga
    /// (sama kuju mis projektifail ise, ilma kliendita). Aktiivse partii koht on <c>null</c>: aktiivne partii on selle faili enda
    /// väljad (masin, read, nesting …), nii et vanem programm avab uuest failist aktiivse partii. Vanas failis puudub (null) = üks partii.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<ProjectFile?>? Batches { get; set; }
    /// <summary>2.7.31: partii töökava nimi (impordiaken); vanas failis puudub.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? WorkPlanName { get; set; }
    /// <summary>2.7.31: aktiivse partii koht <see cref="Batches"/>-is (0…).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int ActiveBatchIndex { get; set; }
}

public class ProjectRow
{
    public string SourceType { get; set; } = "DXF";
    public Dictionary<string, object> SourceMeta { get; set; } = new();
    public double TotalPrice { get; set; }
    public double WeightKg { get; set; }
    public double OpsPrice { get; set; }
    public List<PartOperation> Operations { get; set; } = new();
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = "";
    public double Width { get; set; }
    public double Height { get; set; }
    public double Thickness { get; set; }
    public int Quantity { get; set; }
    public double Area { get; set; }
    public double NetAreaMm2 { get => Area; set => Area = value; }
    public double Perimeter { get; set; }
    public int PierceCount { get; set; } = 1;
    public string MaterialKey { get; set; } = "";
    public string SourceFile { get; set; } = "";
    public string FilePath { get => SourceFile; set => SourceFile = value ?? string.Empty; }
    public double UnitPrice { get; set; }
    public double CutTimeMin { get; set; }
    public List<List<Point2D>> Outlines { get; set; } = new();
    public List<PartPath> OpenCutPaths { get; set; } = new();
    public List<PartPath> EngravingPaths { get; set; } = new();
    public string AllowedAngles { get; set; } = string.Empty;
    public bool AllowPartsInHoles { get; set; } = true;
    public bool Mirrorable { get; set; }
    /// <summary>2.7.29: kasutaja valik, kas detail võib kasutada TwinLine'i (ühislõiget); puudub (null) = automaatne: neljakandiline detail sees, muu väljas.
    /// Vanas (2.7.28 ja varasemas) failis puudub.</summary>
    public bool? TwinLine { get; set; }
    /// <summary>Kontuuride kokkuvõte LTT lõikeaja jaoks; puudub vanades failides (siis tuletatakse Outlines-ist).</summary>
    public List<ContourInfo> Contours { get; set; } = new();
}

public class ProjectNestingState
{
    /// <summary>2.7.31: paigutus oli salvestamisel vananenud (sisend muutus, arvutus pooleli või ebaõnnestus) – avamisel arvutatakse uuesti
    /// ja eksport ootab selle ära.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool NestStale { get; set; }
    public double Gap { get; set; } = 5;
    public bool GapAutomatic { get; set; }
    public double GapMm { get => Gap; set => Gap = value; }
    public double Margin { get; set; } = 10;
    public double MarginMm { get => Margin; set => Margin = value; }
    public int RotationStepDeg { get; set; } = 45;
    public int CurrentSheetIndex { get; set; }
    public double ZoomFactor { get; set; } = 1.0;
    public string PrimarySheetSizeText { get; set; } = string.Empty;
    public string SecondarySheetSizeText { get; set; } = string.Empty;
    public string TertiarySheetSizeText { get; set; } = string.Empty;
    public List<string> AdditionalSheetSizes { get; set; } = new();
    public bool UseSecondarySheet { get; set; }
    public bool UseTertiarySheet { get; set; }
    public string SheetPriorityMode { get; set; } = "LargestFirst";
    /// <summary>Nesting page default for parts without their own allowed angles.</summary>
    public string AllowedAngles { get; set; } = string.Empty;
    public bool AllowMirror { get; set; }
    /// <summary>2.7.28: TwinLine (ühislõige) lüliti Nestingu lehel; vanas failis puudub = välja lülitatud.</summary>
    public bool TwinLine { get; set; }
    /// <summary>2.7.31 (Lehe kiri p 3.1–3.3): ladumise suund („Auto”/„X”/„Y”), pikem külg piki lehte, jäägi arvestus (TrimMode); vanas failis puuduvad.</summary>
    public string LayingDirection { get; set; } = "Auto";
    public bool LongSideAlongSheet { get; set; }
    public string TrimMode { get; set; } = "OneCommonCut";
    /// <summary>Jüri 28.10: alguse nurk („BottomLeft”/„TopLeft”/„BottomRight”/„TopRight”); vanas failis puudub = alt vasak.</summary>
    public string StartCorner { get; set; } = "BottomLeft";
    /// <summary>Rules the saved layout was built with; manual edits after loading use them. Missing in older files (then the
    /// saved page fields are used).</summary>
    public ProjectNestRules? LayoutRules { get; set; }
    public List<ProjectNestingSheet> Sheets { get; set; } = new();
    /// <summary>Jüri 10.11 (jäägiladu): Lehe formaatidesse lisatud laojäägid (koopia laokirjest valiku hetkel); vanas failis puudub = jääke pole.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<StockRemnant>? StockRemnants { get; set; }
}

/// <summary>Saved form of the nesting rules (Core.Geometry.NestRules).</summary>
public class ProjectNestRules
{
    public double Gap { get; set; }
    /// <summary>2.7.30: the layout was built with every thickness at its own automatic spacing (<see cref="Gap"/> = the largest). Missing in older files = off.</summary>
    public bool GapByThickness { get; set; }
    public double Margin { get; set; }
    public bool TrueShape { get; set; } = true;
    public bool UseHoles { get; set; }
    /// <summary>Default allowed angles, e.g. "0±25; 180±25"; empty = all.</summary>
    public string AllowedAngles { get; set; } = string.Empty;
    public bool AllowMirror { get; set; }
    /// <summary>2.7.28: the layout was built with TwinLine (common cut) on: the spacing between two parts was <see cref="TwinLineBeamMm"/>.
    /// Missing in older files = off.</summary>
    public bool TwinLine { get; set; }
    /// <summary>Beam width the TwinLine layout was built with (mm).</summary>
    public double TwinLineBeamMm { get; set; } = FinestSteelCalculator.Core.Geometry.PartSpacingPolicy.DefaultTwinLineBeamMm;
    /// <summary>2.7.31: laying direction, long side along the sheet and the sheet's long axis the layout was built with (missing in older files).</summary>
    public string LayingDirection { get; set; } = "Auto";
    public bool LongSideAlongSheet { get; set; }
    public bool SheetLongAxisX { get; set; } = true;
    /// <summary>Jüri 28.10: alguse nurk, millega paigutus tehti (puudub vanas failis = alt vasak).</summary>
    public string StartCorner { get; set; } = "BottomLeft";
    /// <summary>2.7.29: the layout was built with the per part TwinLine rule (only two TwinLine parts at the beam width). Missing in 2.7.28 files,
    /// where TwinLine meant every part of the job: the placed parts of such a layout all count as TwinLine parts.</summary>
    public bool TwinLinePerPart { get; set; }
}

public class ProjectNestingSheet
{
    public int Index { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
    public string SheetName { get; set; } = string.Empty;
    public int RepeatCount { get; set; } = 1;
    /// <summary>2.7.31: jäägi suund (ladumise suund); puudub = lehe kuju järgi.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public bool? RemnantAlongX { get; set; }
    /// <summary>Jüri 28.10: nurk, kust lehe detailid on laotud (jääk mõõdetakse sellest); puudub = alt vasak.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? StartCorner { get; set; }
    /// <summary>Jüri 10.11 (jäägiladu): leht on laojääk (kirje id ja number „J-0012”); puudub = tavaline leht.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? StockRemnantId { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? StockRemnantNumber { get; set; }
    public List<ProjectPlacedPart> PlacedParts { get; set; } = new();
    public List<ProjectPlacedPart> Parts
    {
        get => PlacedParts;
        set => PlacedParts = value ?? new();
    }
}

public class ProjectNestSheet : ProjectNestingSheet
{
}

public class ProjectPlacedPart
{
    public string SourceType { get; set; } = "DXF";
    public Dictionary<string, object> SourceMeta { get; set; } = new();
    public List<PartOperation> Operations { get; set; } = new();
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public double WidthMm { get; set; }
    public double HeightMm { get; set; }
    public double ThicknessMm { get; set; }
    public string MaterialKey { get; set; } = string.Empty;
    public string SourceFile { get; set; } = string.Empty;
    public string FilePath
    {
        get => SourceFile;
        set => SourceFile = value ?? string.Empty;
    }
    public double PerimeterMm { get; set; }
    public int PierceCount { get; set; } = 1;
    public double UnitPrice { get; set; }
    public double CutTimeMin { get; set; }
    public double NetAreaMm2 { get; set; }
    public List<List<Point2D>> Outlines { get; set; } = new();
    public List<PartPath> OpenCutPaths { get; set; } = new();
    public List<PartPath> EngravingPaths { get; set; } = new();
    public string AllowedAngles { get; set; } = string.Empty;
    public bool AllowPartsInHoles { get; set; } = true;
    public bool Mirrorable { get; set; }
    /// <summary>2.7.29: TwinLine'i luba, millega detail paigutati (kehtiv väärtus); puudub (null) vanas failis.</summary>
    public bool? TwinLine { get; set; }

    public double X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
    public double AngleDegrees { get; set; }
    public bool Rotated { get; set; }
    public bool MirrorX { get; set; }
    public bool MirrorY { get; set; }
}
