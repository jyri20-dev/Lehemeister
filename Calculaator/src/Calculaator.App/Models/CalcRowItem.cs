using FinestSteelCalculator.Core.Models;
using System.ComponentModel;

namespace FinestSteelCalculator.App.Wpf.Models;

/// <summary>
/// Üks rida kalkulatsiooni tabelis — implements INotifyPropertyChanged
/// et DataGrid uuendaks kõik arvutatud veerud automaatselt.
/// </summary>
public class CalcRowItem : INotifyPropertyChanged
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public List<PartPath> OpenCutPaths { get; set; } = new();
    private List<PartPath> _engravingPaths = new();
    public List<PartPath> EngravingPaths
    {
        get => _engravingPaths;
        set { _engravingPaths=value??new(); Notify(nameof(EngravingPaths)); Notify(nameof(ImportLevel)); Notify(nameof(ImportStatus)); Notify(nameof(ImportDiagnostics)); Notify(nameof(HasImportDiagnostics)); }
    }
    public string SourceType { get; set; } = "DXF";
    public Dictionary<string, object> SourceMeta { get; set; } = new();

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Notify(string name) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    private string _name = "";
    private double _width, _height, _thickness;
    private int _quantity = 1;
    private double _area, _perimeter;
    private string _materialKey = "", _sourceFile = "";
    private int _pierceCount = 1;
    private double _unitPrice, _totalPrice, _cutTimeMin, _weightKg, _opsPrice;
    private List<PartOperation> _operations = new();
    private List<List<Point2D>> _outlines = new();
    private string _allowedAngles = string.Empty;
    private bool _allowPartsInHoles = true;
    private bool _mirrorable;

    /// <summary>Whether this part may be mirrored in nesting (a mirrored part is geometrically a different part).</summary>
    public bool Mirrorable { get => _mirrorable; set { _mirrorable = value; Notify(nameof(Mirrorable)); } }

    private bool? _twinLineSetting;

    /// <summary>2.7.29 (Jüri 14.10): kasutaja valik, kas detail võib kasutada TwinLine'i (ühislõiget); null = automaatne (neljakandiline detail on
    /// sees, muu väljas). Salvestub projekti (<c>ProjectRow.TwinLine</c>) ja kandub nestingu detailile (<see cref="Part.TwinLineSetting"/>).</summary>
    public bool? TwinLineSetting { get => _twinLineSetting; set { _twinLineSetting = value; Notify(nameof(TwinLineSetting)); Notify(nameof(TwinLine)); } }

    /// <summary>Veeru „TwinLine” väärtus: kasutaja valik või, kui seda pole, kuju järgi (ristkülik = sees). Märkeruudu muutmine fikseerib valiku.
    /// 2.7.30 (Jüri 22.10): kaarjal/ümaral detailil on TwinLine alati väljas ja märkeruutu ei saa sisse lülitada (<see cref="TwinLineEditable"/>).</summary>
    public bool TwinLine
    {
        get => TwinLineEditable && (_twinLineSetting ?? true);
        set
        {
            if (value && !TwinLineEditable) { Notify(nameof(TwinLine)); return; }
            _twinLineSetting = value; Notify(nameof(TwinLine)); Notify(nameof(TwinLineSetting));
        }
    }

    /// <summary>Kas detail on kandiline (välisserv ristkülik) – ainult siis saab veeru „TwinLine” märkeruutu muuta.</summary>
    public bool TwinLineEditable => FinestSteelCalculator.Core.Geometry.TwinLineRule.IsRectangularCached(_outlines);

    /// <summary>Allowed rotation ranges for this part, e.g. "0±25" (grain). Empty = nesting page default.</summary>
    public string AllowedAngles { get => _allowedAngles; set { _allowedAngles = value?.Trim() ?? string.Empty; Notify(nameof(AllowedAngles)); } }
    /// <summary>Whether other parts may be nested in this part's holes.</summary>
    public bool AllowPartsInHoles { get => _allowPartsInHoles; set { if (_allowPartsInHoles == value) return; _allowPartsInHoles = value; Notify(nameof(AllowPartsInHoles)); } }

    public string Name { get => _name; set { _name = value; Notify(nameof(Name)); } }
    public double Width { get => _width; set { if (_width == value) return; _width = value; Notify(nameof(Width)); Notify(nameof(WidthMm)); } }
    public double Height { get => _height; set { if (_height == value) return; _height = value; Notify(nameof(Height)); Notify(nameof(HeightMm)); } }
    public double Thickness { get => _thickness; set { if (_thickness == value) return; _thickness = value; Notify(nameof(Thickness)); Notify(nameof(ThicknessMm)); Notify(nameof(ThicknessMissing)); } }
    /// <summary>S0: real puudub paksus (0 = valimata): paksuse lahter on punane, kuni operaator paksuse valib.</summary>
    public bool ThicknessMissing => !(_thickness > 0);
    public int Quantity { get => _quantity; set { if (_quantity == value) return; _quantity = value; Notify(nameof(Quantity)); Notify(nameof(TotalPriceStr)); } }
    public double Area { get => _area; set { _area = value; Notify(nameof(Area)); Notify(nameof(AreaCm2Str)); } }
    public double Perimeter { get => _perimeter; set { _perimeter = value; Notify(nameof(Perimeter)); Notify(nameof(PerimeterMm)); } }
    public string MaterialKey { get => _materialKey; set { _materialKey = value; Notify(nameof(MaterialKey)); } }
    public string SourceFile { get => _sourceFile; set { _sourceFile = value; Notify(nameof(SourceFile)); Notify(nameof(FilePath)); Notify(nameof(HasDxf)); } }
    public int PierceCount { get => _pierceCount; set { _pierceCount = value; Notify(nameof(PierceCount)); } }
    public double UnitPrice { get => _unitPrice; set { _unitPrice = value; Notify(nameof(UnitPrice)); Notify(nameof(UnitPriceStr)); } }
    public double TotalPrice { get => _totalPrice; set { _totalPrice = value; Notify(nameof(TotalPrice)); Notify(nameof(TotalPriceStr)); } }
    public double CutTimeMin { get => _cutTimeMin; set { _cutTimeMin = value; Notify(nameof(CutTimeMin)); Notify(nameof(CutTimeStr)); } }

    private string _cutTimeStatus = string.Empty, _cutTimeSource = string.Empty;
    /// <summary>"kalibreeritud", "kalibreerimata", "LTT", "LTT, torge puudub" (<see cref="CutTimeStatuses"/>) või tühi (arvutamata).
    /// Ei salvestata projekti.</summary>
    public string CutTimeStatus { get => _cutTimeStatus; set { _cutTimeStatus = value ?? string.Empty; Notify(nameof(CutTimeStatus)); } }
    /// <summary>Lõikeaja allika kirjeldus (kalibreeringu kiht või kalibreerimata põhjus) tööriistavihjeks.</summary>
    public string CutTimeSource { get => _cutTimeSource; set { _cutTimeSource = value ?? string.Empty; Notify(nameof(CutTimeSource)); } }
    public double WeightKg { get => _weightKg; set { _weightKg = value; Notify(nameof(WeightKg)); Notify(nameof(WeightStr)); } }
    public double OpsPrice { get => _opsPrice; set { _opsPrice = value; Notify(nameof(OpsPrice)); Notify(nameof(OpsStr)); Notify(nameof(OpsShortStr)); Notify(nameof(OpsVisible)); } }

    public List<PartOperation> Operations
    {
        get => _operations;
        set { _operations = value ?? new(); Notify(nameof(Operations)); Notify(nameof(OpsStr)); Notify(nameof(OpsShortStr)); Notify(nameof(OpsVisible)); Notify(nameof(OpsIndicator)); }
    }



    // Ühilduvusbindingud ja vanad nimed
    public double WidthMm
    {
        get => Width;
        set { Width = value; Notify(nameof(WidthMm)); }
    }

    public double HeightMm
    {
        get => Height;
        set { Height = value; Notify(nameof(HeightMm)); }
    }

    public double ThicknessMm
    {
        get => Thickness;
        set { Thickness = value; Notify(nameof(ThicknessMm)); }
    }

    public double PerimeterMm
    {
        get => Perimeter;
        set { Perimeter = value; Notify(nameof(PerimeterMm)); }
    }

    public string FilePath
    {
        get => SourceFile;
        set { SourceFile = value; Notify(nameof(FilePath)); Notify(nameof(HasDxf)); }
    }

    public bool HasDxf => !string.IsNullOrWhiteSpace(SourceFile);

    public List<List<Point2D>> Outlines
    {
        get => _outlines;
        set { _outlines = value ?? new(); Notify(nameof(Outlines)); Notify(nameof(TwinLine)); Notify(nameof(TwinLineEditable)); }
    }

    private List<ContourInfo> _contours = new();
    /// <summary>Kontuuride kokkuvõte LTT lõikeaja jaoks (DXF-impordist; puudumisel tuletatakse Outlines-ist).</summary>
    public List<ContourInfo> Contours
    {
        get => _contours;
        set { _contours = value ?? new(); Notify(nameof(Contours)); }
    }

    // Computed display strings
    public string UnitPriceStr => UnitPrice > 0 ? $"{UnitPrice + OpsPrice:0.00}" : "—";
    public string TotalPriceStr => TotalPrice > 0 ? $"{TotalPrice:0.00}" : "—";
    public string CutTimeStr => CutTimeMin > 0 ? $"{CutTimeMin:0.00}" : "—";
    public string WeightStr => WeightKg > 0 ? $"{WeightKg:0.000}" : "—";
    public string AreaCm2Str => $"{Area / 100.0:0.0}";
    public string OpsStr => Operations.Count > 0
        ? string.Join(", ", Operations.Select(o => $"{o.Name}×{o.Quantity}"))
        : "—";

    /// <summary>Lisatöö indikaator tabelis — ⚙ kui on, tühi kui ei ole.</summary>
    public string OpsIndicator => Operations.Count > 0 ? "⚙" : "";

    /// <summary>Lühike lisatöö tekst tabelis — esimene töö nimi + arv.</summary>
    public string OpsShortStr
    {
        get
        {
            if (Operations.Count == 0) return "";
            if (Operations.Count == 1)
            {
                var op = Operations[0];
                string name = op.Name?.Length > 10 ? op.Name[..10] + "…" : (op.Name ?? "Lisatöö");
                return op.Quantity > 1 ? $"{name} ×{op.Quantity}" : name;
            }
            return $"⚙ {Operations.Count} lisatööd";
        }
    }

    /// <summary>DXF impordi olek SourceMeta-st: "ok", "warning", "blocked" või tühi (käsitsi rida, BOX). STEP-rea hoiatus, mis sõltub lehe praegusest
    /// valikust (<see cref="SetLiveImport"/>), tõstab "ok" / tühja oleku hoiatuseks.</summary>
    public string ImportLevel
    {
        get
        {
            string level = MetaText("import_status");
            return (LiveImportWarning || EngravingPaths.Count > 0) && level != "blocked" ? "warning" : level;
        }
    }

    private string _liveImportNote = string.Empty;
    private bool _liveImportWarning;

    /// <summary>Impordi märked, mis sõltuvad lehe PRAEGUSEST valikust (STEP-rea paksusega materjalikirje puudub; valitud paksus erineb): arvutatakse
    /// iga kord, kui rida arvutatakse, ega ole SourceMeta-s – muidu jääksid need pärast materjali või paksuse vahetust vanaks. Ei salvestata projekti.</summary>
    public string LiveImportNote => _liveImportNote;
    public bool LiveImportWarning => _liveImportWarning;

    /// <summary>SourceMeta impordi võtmed muutusid väljastpoolt (nt koguste tabeli paksuse konflikt): Import-veerg ja nimekiri uuenevad.</summary>
    public void NotifySourceMetaChanged()
    {
        Notify(nameof(SourceMeta)); Notify(nameof(ImportLevel)); Notify(nameof(ImportStatus)); Notify(nameof(ImportDiagnostics)); Notify(nameof(HasImportDiagnostics));
    }

    /// <summary>Seab praeguse valiku märked (tühi tekst = märkeid ei ole) ja teavitab Import-veergu.</summary>
    public void SetLiveImport(string note, bool warning)
    {
        note ??= string.Empty;
        if (_liveImportNote == note && _liveImportWarning == warning) return;
        _liveImportNote = note;
        _liveImportWarning = warning;
        Notify(nameof(LiveImportNote)); Notify(nameof(ImportLevel)); Notify(nameof(ImportStatus)); Notify(nameof(ImportDiagnostics)); Notify(nameof(HasImportDiagnostics));
    }

    /// <summary>Impordi veeru tekst: ✓ / ⚠ Kontrolli / ⛔ Viga.</summary>
    public string ImportStatus => ImportLevel switch
    {
        "blocked" => "⛔ Viga",
        "warning" => "⚠ Kontrolli",
        "ok" => "✓",
        _ => ""
    };

    /// <summary>Kõik impordi leiud, üks rida leiu kohta (tööriistavihje).</summary>
    public string ImportDiagnostics
    {
        get
        {
            string stored = MetaText("import_diagnostics");
            string engraving = EngravingPaths.Count == 0 ? string.Empty : SharedState.Settings?.Language == "en"
                ? "Engraving is retained on a separate ENGRAVE layer. Engraving time and price are excluded from cutting time and cutting price; add a separate operation when needed."
                : "Graveering säilib eraldi ENGRAVE-kihil. Graveerimise aeg ja hind ei sisaldu lõikeajas ega lõikehinnas; määra vajadusel eraldi lisatöö.";
            return string.Join("\n",new[]{_liveImportNote,stored,engraving}.Where(text=>!string.IsNullOrEmpty(text)));
        }
    }
    public bool HasImportDiagnostics => ImportDiagnostics.Length > 0;
    public bool ImportBlocked => ImportLevel == "blocked";

    private string MetaText(string key)
        => SourceMeta.TryGetValue(key, out var value) && value != null ? value.ToString() ?? "" : "";

    /// <summary>Vidget nähtavus — Visible kui on lisatöid.</summary>
    public System.Windows.Visibility OpsVisible =>
        Operations.Count > 0
            ? System.Windows.Visibility.Visible
            : System.Windows.Visibility.Collapsed;

    public Part ToPart() => new()
    {
        Id = Id,
        SourceType = SourceType,
        SourceMeta = new(SourceMeta),
        Name = Name,
        FilePath = SourceFile,
        WidthMm = Width,
        HeightMm = Height,
        ThicknessMm = Thickness,
        Quantity = Quantity,
        PerimeterMm = Perimeter,
        PierceCount = PierceCount,
        MaterialKey = MaterialKey,
        Outlines = Outlines,
        OpenCutPaths = FinestSteelCalculator.Core.Geometry.PartPathGeometry.CopyAll(OpenCutPaths),
        EngravingPaths = FinestSteelCalculator.Core.Geometry.PartPathGeometry.CopyAll(EngravingPaths),
        Contours = Contours,
        Operations = Operations,
        AllowedAngles = AllowedAngles,
        AllowPartsInHoles = AllowPartsInHoles,
        Mirrorable = Mirrorable,
        TwinLineSetting = TwinLineSetting,
        // Kalkulatsiooni lehel juba arvutatud väärtused — ilma nendeta olid nesting/eksport pooleks (Part'i
        // vaikeväärtus on 0), ehkki Kalkulatsiooni lehel endal olid õiged numbrid: Monitor-eksport näitas
        // seetõttu iga detaili aja, kaalu ja hinna 0.00-na.
        UnitPrice = UnitPrice,
        TotalPrice = TotalPrice,
        CutTimeMin = CutTimeMin,
        // Lõikeaja olek käib ajaga kaasas: Monitor-eksport hoiatab kalibreerimata aja eest, mitte ei vaiki.
        CutTimeStatus = CutTimeStatus,
        WeightKg = WeightKg,
        OperationsPrice = OpsPrice,
    };

    public Part ToNormalizedPart()
    {
        var part = ToPart();
        part.Quantity = Quantity;

        if (Outlines is { Count: > 0 } && TryGetOutlineBounds(Outlines, out double minX, out double minY, out double maxX, out double maxY))
        {
            part.WidthMm = Math.Max(0, maxX - minX);
            part.HeightMm = Math.Max(0, maxY - minY);

            if (Perimeter <= 0)
            {
                double perim = 0;
                foreach (var outline in Outlines)
                {
                    if (outline == null || outline.Count < 2) continue;
                    for (int i = 1; i < outline.Count; i++)
                        perim += Distance(outline[i - 1], outline[i]);

                    if (outline.Count > 2 && Distance(outline[0], outline[^1]) > 0.001)
                        perim += Distance(outline[^1], outline[0]);
                }
                part.PerimeterMm = perim;
            }

            if (part.PierceCount < 1)
            {
                part.PierceCount = Outlines.Count(o => o is { Count: > 2 } && Distance(o[0], o[^1]) < 0.25);
                if (part.PierceCount < 1)
                    part.PierceCount = Math.Max(1, Outlines.Count);
            }
        }

        return part;
    }

    private static bool TryGetOutlineBounds(List<List<Point2D>> outlines, out double minX, out double minY, out double maxX, out double maxY)
    {
        minX = double.MaxValue;
        minY = double.MaxValue;
        maxX = double.MinValue;
        maxY = double.MinValue;
        bool hasPoints = false;

        foreach (var outline in outlines)
        {
            if (outline == null) continue;
            foreach (var p in outline)
            {
                hasPoints = true;
                if (p.X < minX) minX = p.X;
                if (p.Y < minY) minY = p.Y;
                if (p.X > maxX) maxX = p.X;
                if (p.Y > maxY) maxY = p.Y;
            }
        }

        return hasPoints;
    }

    private static double Distance(Point2D a, Point2D b)
    {
        double dx = b.X - a.X;
        double dy = b.Y - a.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    /// <summary>Viimane <c>PricingService.Calculate</c> tulemus: CalcPage.RecalcRow täidab selle igal kutsel (BOX / materjalita /
    /// masinata rida → null). Kasutavad lõppkontroll ja töö koguaja kuvamine (laine 2). Ei teavita (Notify) ega salvestu projekti.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public FinestSteelCalculator.Infrastructure.Services.CalcResult? LastResult { get; set; }

    // ── 2.7.16 (w2-total-ui): töö koguaeg tüki kohta (JobTimeBreakdown.PerPartShare) – täidab CalcPage.TotalTime.cs pärast
    //    RecalcAll-i / RefreshSummary-t; kasutavad kaardid, hinnajaotus „AEG TÜKI KOHTA” ja Excel. Ei salvestu projekti. ──
    private double _humanMinPerPiece, _machineExtraMinPerPiece, _totalMinPerPiece;

    /// <summary>Inimfaktor min tüki kohta (τ jaotatud tükkidele: lehe read lehel olevate tükkide, töö read kõigi tükkide vahel).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public double HumanMinPerPiece
    {
        get => _humanMinPerPiece;
        set { _humanMinPerPiece = value; Notify(nameof(HumanMinPerPiece)); Notify(nameof(HumanMinPerPieceStr)); }
    }

    /// <summary>Masina lisad min tüki kohta: lehe tsükkel + detailidevaheline aeg + seadistus / kogus.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public double MachineExtraMinPerPiece
    {
        get => _machineExtraMinPerPiece;
        set { _machineExtraMinPerPiece = value; Notify(nameof(MachineExtraMinPerPiece)); Notify(nameof(MachineExtraMinPerPieceStr)); }
    }

    /// <summary>Koguaeg min tüki kohta = puhas lõikeaeg + masina lisad + inimfaktor.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public double TotalMinPerPiece
    {
        get => _totalMinPerPiece;
        set { _totalMinPerPiece = value; Notify(nameof(TotalMinPerPiece)); Notify(nameof(TotalMinPerPieceStr)); }
    }

    /// <summary>„0,42”; töö koguaeg arvutamata (masin valimata) → „—”.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public string HumanMinPerPieceStr => TotalMinPerPiece > 0 ? $"{HumanMinPerPiece:0.00}" : "—";
    [System.Text.Json.Serialization.JsonIgnore] public string MachineExtraMinPerPieceStr => TotalMinPerPiece > 0 ? $"{MachineExtraMinPerPiece:0.00}" : "—";
    [System.Text.Json.Serialization.JsonIgnore] public string TotalMinPerPieceStr => TotalMinPerPiece > 0 ? $"{TotalMinPerPiece:0.00}" : "—";
}
