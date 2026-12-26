using FinestSteelCalculator.App.Wpf.Models;
using FinestSteelCalculator.Core.Models;
using System.Collections.ObjectModel;
using System.Globalization;

namespace FinestSteelCalculator.App.Wpf;

public static class SharedState
{
    public static ObservableCollection<CalcRowItem> CalcRows { get; } = new();

    // ── 2.7.31 partiid (Jüri 26.10): üks töö, mitu paksust/masinat ──
    /// <summary>Töö partiid; <c>Batches[ActiveBatchIndex]</c> on see, mida Kalkulatsiooni ja Nestingu leht praegu näitavad (selle elavad
    /// andmed on <see cref="CalcRows"/>, <see cref="NestSheets"/> ja Selected* väljadel). Alati vähemalt üks partii (MainWindow hoiab).</summary>
    public static List<ProductionBatch> Batches { get; } = new();
    /// <summary>2.7.31 (Lehe kiri p 1.2.1): töökavade mallid (ConfigData\work_plans.json); laaditakse koos konfiguratsiooniga.</summary>
    public static List<FinestSteelCalculator.Core.Services.WorkPlan> WorkPlans { get; set; } = new();
    /// <summary>Aktiivse partii töökava nimi (impordiaknas valitud); tühi = valimata.</summary>
    public static string SelectedWorkPlanName { get; set; } = string.Empty;
    /// <summary>Aktiivse partii koht <see cref="Batches"/>-is.</summary>
    public static int ActiveBatchIndex { get; set; }
    /// <summary>Kas töös on üle ühe partii (siis koondavad Monitori Excel ja nestingu XML/XLSX kõik partiid).</summary>
    public static bool HasMultipleBatches => Batches.Count > 1;
    /// <summary>MainWindow seab: kogub kõigi partiide andmed koondekspordiks (jäädvustab enne aktiivse partii ja arvutab failist avatud,
    /// iga mitteaktiivse partii korra uuesti läbi). Funktsioon null = partiisid ei kasutata (testid); tulemus null = eksport katkestati.</summary>
    public static Func<IReadOnlyList<BatchExportData>?>? CollectBatchesForExport { get; set; }

    public static List<MaterialConfig> Materials { get; set; } = new();
    public static List<MachineConfig> Machines { get; set; } = new();
    public static List<TechnologyRule> Technologies { get; set; } = new();
    /// <summary>Kliendid (clients.json) — Kalkulatsiooni "Klient" valik; ilmub Monitor-ekspordi veergu H.</summary>
    public static List<ClientConfig> Clients { get; set; } = new();
    /// <summary>Hetkel valitud kliendi nimi (mitte Id — combo on redigeeritav, uus nimi salvestub kohe).
    /// Tühi = Monitor-eksport kasutab Seaded lehe MonitorCompanyName varuväärtust.</summary>
    public static string SelectedClientName { get; set; } = string.Empty;
    /// <summary>Tõuseb, kui kliendinimekiri või valik muutub kusagil (vasak menüüriba, Kalkulatsiooni
    /// leht, Kliendid leht) — kuulajad värskendavad oma combo, et kõik kohad näitaksid sama valikut
    /// ilma lehevahetuseta.</summary>
    public static event Action? SelectedClientChanged;
    public static void RaiseSelectedClientChanged() => SelectedClientChanged?.Invoke();
    /// <summary>Lõikeaja kalibreerimistabel (cut_time_calibration.json); null = kõik ajad kalibreerimata.</summary>
    public static CutTimeCalibration? CutTimeCalibration { get; set; }
    /// <summary>TruTops LTT lõikeparameetrid (cutting_parameters.json); null = tabel importimata, LTT aega ei arvutata.
    /// Iga omistus teatab <see cref="CuttingParametersChanged"/> (2.7.16: laadimise märkuse logi, MainWindow.FinalCheck.cs).</summary>
    public static CuttingParameterTable? CuttingParameters
    {
        get => _cuttingParameters;
        set { _cuttingParameters = value; CuttingParametersChanged?.Invoke(value); }
    }
    private static CuttingParameterTable? _cuttingParameters;
    /// <summary><see cref="CuttingParameters"/> omistati (käivitus, konfiguratsiooni uuesti laadimine, Lõikeparameetrite leht).</summary>
    public static event Action<CuttingParameterTable?>? CuttingParametersChanged;
    /// <summary>TruTopsi reeglistikud (ConfigData/trutops_rules.json, valikuline): klass pindala järgi, torge optionPCS järgi.</summary>
    public static TruTopsRules? TruTopsRules { get; set; }
    /// <summary>Inimfaktori ja töö koguaja seadistus (ConfigData\human_factor.json, 2.7.16; MainWindow.LoadSharedConfigAsync laeb
    /// HumanFactorRepository.LoadAsync-iga kõigi masinatega). null = laadimata → kõik kohad käituvad nagu 2.7.15 (masina handling_*).</summary>
    public static HumanFactorConfig? HumanFactor { get; set; }
    /// <summary>human_factor.json laadimise hoiatused ja logiread (kontroll, faili loomine, migratsioon, laadimise viga).</summary>
    public static List<string> HumanFactorWarnings { get; set; } = new();
    public static AppSettings Settings { get; set; } = new();
    public static string SelectedMachineId
    {
        get => _selectedMachineId;
        set
        {
            value ??= string.Empty;
            if (string.Equals(_selectedMachineId, value, StringComparison.Ordinal)) return;
            _selectedMachineId = value;
            SelectedMachineChanged?.Invoke();
        }
    }
    private static string _selectedMachineId = string.Empty;
    /// <summary>2.7.29: valitud masin vahetus (Kalkulatsioon, projekti avamine, pakkumise avamine) – Nestingu leht lülitab TwinLine'i välja, kui uus masin seda ei luba.</summary>
    public static event Action? SelectedMachineChanged;

    /// <summary>2.7.29 (Jüri 14.10): TwinLine on lubatud ainult masinatel, mille seadetes see on sees (machines.json "twinline"; Laser 1 ja Star 12).
    /// Valitud masinata (tühi id või tundmatu masin) TwinLine'i ei kasutata.</summary>
    public static bool SelectedMachineAllowsTwinLine
        => Machines.FirstOrDefault(m => string.Equals(m.Id, _selectedMachineId, StringComparison.OrdinalIgnoreCase)) is { } machine && machine.TwinLine;

    /// <summary>Masinate loend muutus (Masinad leht: salvestus, lisamine, eemaldamine, import) – kalkulatsiooni masinavalik
    /// täidetakse uuesti. Masinad ja Seaded lehed on igal avamisel uued eksemplarid, seega käib side siit, mitte lehe viitega.</summary>
    public static event Action? MachinesChanged;
    public static void RaiseMachinesChanged() => MachinesChanged?.Invoke();
    /// <summary>settings.json asendati (Seaded leht: import) – lehed loevad <see cref="Settings"/> uuesti.</summary>
    public static event Action? SettingsChanged;
    public static void RaiseSettingsChanged() => SettingsChanged?.Invoke();
    /// <summary>Lõikegaas: "" = automaatne (perekonna tavaline gaas antud paksusel), "N2" või "O2".</summary>
    public static string SelectedCutGas { get; set; } = string.Empty;
    /// <summary>Nesti lehed. Uue loendi eksemplari omistus hoiab <see cref="NestOrigin"/>-i ajakohase (2.7.16 H11): NestPage asendab
    /// loendi käsitsi paigutusel, nesti tühjendamisel ja projekti taastamisel (<c>NestPage_additions</c>) ilma päritolu puudutamata –
    /// päritolu (nesti masin ja paksus) kandub uuele loendile, tühi loend kustutab selle, päritoluta uus loend eeldab hetke valikut.</summary>
    public static IReadOnlyList<NestSheet> NestSheets
    {
        get => _nestSheets;
        set
        {
            var sheets = value ?? Array.Empty<NestSheet>();
            if (!ReferenceEquals(sheets, _nestSheets)) NestOrigin = NestOriginFor(sheets);
            _nestSheets = sheets;
        }
    }
    private static IReadOnlyList<NestSheet> _nestSheets = Array.Empty<NestSheet>();

    private static NestOrigin? NestOriginFor(IReadOnlyList<NestSheet> sheets)
    {
        if (sheets.Count == 0) return null;
        var origin = NestOrigin;
        return origin != null ? origin with { Sheets = sheets } : new NestOrigin(sheets, SelectedMachineId, SelectedThicknessMm);
    }

    // ── 2.7.16 lõppkontroll (D7, spetsifikatsiooni ptk 5; w2-check-ui) ──
    /// <summary>Lõppkontrolli kinnitus (<c>FinalCheckPolicy.Confirm</c>: sõrmejälg, aeg, kinnitatud hoiatused, vaigistus);
    /// null = kinnitamata. Salvestub projekti (<c>ProjectFile.FinalCheck</c>). NB: see omadus peidab SharedState-i sees klassi
    /// <c>Core.Services.FinalCheck</c> – reegleid kutsutakse täisnimega <c>FinestSteelCalculator.Core.Services.FinalCheck</c>.</summary>
    public static FinalCheckState? FinalCheck { get; set; }
    /// <summary>Projekti avamisel (MainWindow.MenuOpen_Click) failist loetud kinnitus ja salvestatud lõikeaja mudel.
    /// <c>CalcPage.OnProjectLoaded</c> võtab kinnituse üle (<see cref="FinalCheck"/>), võrdleb salvestatud ja ümber arvutatud
    /// lõikeaega (<see cref="ProjectCutTimeChange"/>) ja tühjendab selle; uus projekt või pakkumise avamine (ootel projekti pole)
    /// alustab kinnitamata.</summary>
    public static PendingProjectLoad? PendingProject { get; set; }
    /// <summary>Vana projekti lõikeaeg arvutati avamisel uue mudeliga ümber ja erines salvestatust üle 5 % (ptk 6.2); null = ei
    /// erinenud või projekti pole avatud. Lõppkontrolli aken näitab „lõikeaeg arvutati uue mudeliga ümber: vana X → uus Y min”.</summary>
    public static ProjectCutTimeChange? ProjectCutTimeChange { get; set; }
    /// <summary>Nesti hetke masin ja paksus (H11): <c>NestPage.BtnBuildNest_Click</c> salvestab need koos <see cref="NestSheets"/>-iga,
    /// projekti avamine projekti omadega. Kehtib sama lehtede loendi kohta (<see cref="NestOrigin.Sheets"/>); <see cref="NestSheets"/>
    /// omistus kannab selle uuele loendile (käsitsi muudatus, taastamine) või kustutab tühja loendi korral.</summary>
    public static NestOrigin? NestOrigin { get; set; }
    /// <summary>2.7.28: Nestingu lehe TwinLine (ühislõige) lüliti hetkeseis; SvgNest aken kasutab seda detailide vahe valikul (sees = kiire laius).</summary>
    public static bool NestTwinLine { get; set; }
    /// <summary>2.7.32 (kiri p 3.3): Nestingu lehe praegune jäägi äralõige, paigutuse vahe ja (kiri v2) jäägi miinimum laius (NestPage seab;
    /// aktiivse partii reegel). Kalkulatsiooni Excel arvutab sellega lehtede praagi protsendi (2.7.37: sama reegliga arvutatakse ka Monitori „Table p. 1” veeru B praak %); null = Nestingu leht puudub (testid) → kulu = kogu leht.</summary>
    public static Func<FinestSteelCalculator.Core.Geometry.NestTrimRule>? CurrentNestTrim { get; set; }

    // Kalkulatsiooni lehelt nestingu eelseadistused
    public static string SelectedMaterialGroup { get; set; } = string.Empty;
    public static string SelectedMaterialMark { get; set; } = string.Empty;
    public static bool SelectedMaterialFilm { get; set; }
    public static bool SelectedMaterialAnodized { get; set; }
    public static string SelectedMaterialTemper { get; set; } = string.Empty;
    public static double? SelectedThicknessMm { get; set; }
    /// <summary>Impordi- või partii aknas valitud täpne laokirje (materjali võti); tühi = valiti ainult mark ja paksus. Sama kuvanimega kirjete
    /// seast võetakse see (<see cref="ChosenFirst"/>).</summary>
    public static string SelectedMaterialKey { get; set; } = string.Empty;

    /// <summary>Materjalide tabeli kirje valikuks: rühm, kuvanimi, seisund, kile, anodeeritud ja täpne võti koos. Ainult margi panemine
    /// („S355 J2”) jättis loendis („S355”) valiku tühjaks ja hinnad vana materjali järgi. Paksuse paneb kutsuja.</summary>
    public static void ChooseMaterial(MaterialConfig material)
    {
        SelectedMaterialGroup = material.GroupLabel ?? string.Empty;
        SelectedMaterialMark = FinestSteelCalculator.Core.Services.MaterialSelection.DisplayGrade(material);
        SelectedMaterialTemper = FinestSteelCalculator.Core.Services.MaterialSelection.Temper(material.Mark);
        SelectedMaterialFilm = FinestSteelCalculator.Core.Services.MaterialSelection.HasFilm(material);
        SelectedMaterialAnodized = FinestSteelCalculator.Core.Services.MaterialSelection.IsAnodized(material);
        SelectedMaterialKey = material.Key;
    }

    /// <summary>Kirjed järjekorras, milles valitud täpne laokirje on esimene (<see cref="FinestSteelCalculator.Core.Services.MaterialSelection.Ranked"/>).</summary>
    public static IEnumerable<MaterialConfig> ChosenFirst(string? key = null)
    {
        key ??= SelectedMaterialKey;
        return FinestSteelCalculator.Core.Services.MaterialSelection.Ranked(Materials, string.IsNullOrEmpty(key) ? null : Materials.FirstOrDefault(m => m.Key == key));
    }
    public static string PrimarySheetSizeText { get; set; } = "3000x1500";
    public static string SecondarySheetSizeText { get; set; } = string.Empty;
    public static string TertiarySheetSizeText { get; set; } = string.Empty;
    public static List<string> AdditionalSheetSizes { get; set; } = new();
    public static bool UseSecondarySheet { get; set; } = false;
    public static bool UseTertiarySheet { get; set; } = false;

    /// <summary>
    /// PrimaryFirst = kasuta kasutaja järjekorda, SmallerFirst = eelista väiksemaid lehti,
    /// LargerFirst = eelista suuremaid lehti.
    /// </summary>
    public static string SheetPriorityMode { get; set; } = "LargestFirst";

    public static IEnumerable<string> GetAllSheetSizes()
        => Materials
            .SelectMany(m => m.SheetSizes ?? new List<string>())
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(NormalizeSheetSize)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(s => ParseSheetSizeOrZero(s).Width * ParseSheetSizeOrZero(s).Height)
            .ThenBy(s => s, StringComparer.OrdinalIgnoreCase);

    public static IReadOnlyList<string> BuildOrderedSheetSizes(IEnumerable<string?> sizes, string? priorityMode = null)
    {
        var list = sizes
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(NormalizeSheetSize)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        priorityMode ??= SheetPriorityMode;

        IEnumerable<string> ordered = priorityMode switch
        {
            "SmallerFirst" or "SmallestFirst" => list
                .OrderBy(s => ParseSheetSizeOrZero(s).Width * ParseSheetSizeOrZero(s).Height)
                .ThenBy(s => s, StringComparer.OrdinalIgnoreCase),
            "LargerFirst" or "LargestFirst" => list
                .OrderByDescending(s => ParseSheetSizeOrZero(s).Width * ParseSheetSizeOrZero(s).Height)
                .ThenBy(s => s, StringComparer.OrdinalIgnoreCase),
            _ => list
        };

        return ordered.ToList();
    }

    public static string NormalizeSheetSize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;

        return value.Trim().ToLowerInvariant()
            .Replace("×", "x")
            .Replace("mm", string.Empty)
            .Replace(" ", string.Empty);
    }

    public static bool TryParseSheetSize(string? value, out double width, out double height)
    {
        width = height = 0;
        var normalized = NormalizeSheetSize(value);
        if (string.IsNullOrWhiteSpace(normalized))
            return false;

        var parts = normalized.Split('x', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length != 2)
            return false;

        var ci = CultureInfo.InvariantCulture;
        var ns = NumberStyles.Any;
        return double.TryParse(parts[0].Replace(',', '.'), ns, ci, out width)
            && double.TryParse(parts[1].Replace(',', '.'), ns, ci, out height)
            && width > 0 && height > 0;
    }

    public static (double Width, double Height) ParseSheetSizeOrZero(string? value)
        => TryParseSheetSize(value, out var w, out var h) ? (w, h) : (0, 0);

    public static string FormatSheetSize(double width, double height)
        => $"{width:0}x{height:0}";

    public static string GetSheetPriorityLabel(string? mode)
        => mode switch
        {
            "SmallerFirst" or "SmallestFirst" => "Eelista väiksemat lehte",
            "LargerFirst" or "LargestFirst" => "Eelista suuremat lehte",
            _ => "Kasuta valitud järjekorda"
        };
}

/// <summary>Nesti tegemise hetke masin ja valitud paksus (lõppkontroll H11); <see cref="Sheets"/> = selle nesti lehtede loend
/// (<see cref="SharedState.NestSheets"/> omistus hoiab selle ajakohase; muu loend = teadmata päritolu).</summary>
public sealed record NestOrigin(IReadOnlyList<NestSheet> Sheets, string MachineId, double? ThicknessMm);

/// <summary>Projektifailist (.fsp) loetud lõppkontrolli kinnitus ja salvestamise hetke lõikeaja mudel ("2.7.16" / "2.7.15" /
/// tühi = 2.7.15 või varasem fail); ootel kuni <c>CalcPage.OnProjectLoaded</c>.</summary>
public sealed record PendingProjectLoad(FinalCheckState? FinalCheck, string CutTimeModel);

/// <summary>Vana projekti lõikeaja muutus avamisel (ptk 6.2): Σ q·t salvestatud ajaga ja uue mudeliga, võrreldud ridade arv,
/// salvestatud faili lõikeaja mudel (tühi = 2.7.15 või varasem).</summary>
public sealed record ProjectCutTimeChange(double OldMin, double NewMin, int Rows, string SavedModel);
