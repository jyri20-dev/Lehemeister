using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace FinestSteelCalculator.Core.Models;

/// <summary>
/// Inimfaktori ja töö koguaja seadistus – fail <c>ConfigData\human_factor.json</c>, skeem 1 (2.7.16 spetsifikatsioon ptk 2.2).
/// JSON-i võtmed on snake_case (<see cref="JsonPropertyNameAttribute"/>) ja vastavad spetsifikatsiooni näidisele 1:1.
/// <list type="bullet">
/// <item>Faili EI tarnita: <c>HumanFactorRepository.LoadAsync</c> loob selle esimesel käivitusel <see cref="Defaults"/>-ist ja
///   migreerib 2.7.15 <c>machines.json</c> <c>handling_*</c> väärtused masina legacy-plokkidesse (ptk 2.6).</item>
/// <item>Masina plokk <c>machines.&lt;id&gt;</c> kirjutab globaalsed väärtused sügavalt üle (<see cref="EffectiveFor"/>): objektid
///   ühendatakse võtme kaupa, massiivid asendatakse tervikuna, <c>null</c> masina plokis = pärib globaalse väärtuse.</item>
/// <item><c>updated_by</c> tühi = ajad kinnitamata (<see cref="IsConfirmed"/>): Monitori xlsx-i kaalupõhist inimfaktorit ei lisata.</item>
/// <item>Tundmatud võtmed säilivad (<see cref="Extra"/>, <see cref="HumanFactorMachineBlock.Overrides"/>).</item>
/// </list>
/// Arvutus: <c>Core.Services.HumanFactorModel</c> ja <c>Core.Services.JobTime</c>. <c>null</c> seadistus (fail laadimata) → 2.7.15 käitumine.
/// </summary>
public sealed class HumanFactorConfig
{
    public const string SchemaName = "finest.human_factor";
    public const int CurrentVersion = 1;
    public const string ModeWeighted = "weighted";
    public const string ModeLegacy = "legacy";

    [JsonPropertyName("schema")] public string Schema { get; set; } = SchemaName;
    [JsonPropertyName("version")] public int Version { get; set; } = CurrentVersion;
    /// <summary>Viimase kinnituse/muutmise kuupäev (yyyy-MM-dd).</summary>
    [JsonPropertyName("updated")] public string Updated { get; set; } = string.Empty;
    /// <summary>Kes ajad kinnitas (Seadete nupp „Kinnita inimfaktori ajad”); tühi = kinnitamata hinnangud.</summary>
    [JsonPropertyName("updated_by")] public string UpdatedBy { get; set; } = string.Empty;
    [JsonPropertyName("notes")] public string Notes { get; set; } = string.Empty;
    [JsonPropertyName("activities")] public HumanFactorActivities Activities { get; set; } = new();
    /// <summary>Lehe klassid (peale panemine, mahavõtt, restvõre); aeg <see cref="HumanFactorClass.Min"/> minutites.</summary>
    [JsonPropertyName("sheet_classes")] public List<HumanFactorClass> SheetClasses { get; set; } = new();
    /// <summary>Detaili klassid (detailide käsitsemine); aeg <see cref="HumanFactorClass.S"/> sekundites tüki kohta.</summary>
    [JsonPropertyName("part_classes")] public List<HumanFactorClass> PartClasses { get; set; } = new();
    [JsonPropertyName("conditions")] public List<HumanFactorCondition> Conditions { get; set; } = new();
    [JsonPropertyName("machine_side")] public HumanFactorMachineSide MachineSide { get; set; } = new();
    [JsonPropertyName("pricing")] public HumanFactorPricing Pricing { get; set; } = new();
    [JsonPropertyName("estimate")] public HumanFactorEstimate Estimate { get; set; } = new();
    [JsonPropertyName("final_check")] public HumanFactorFinalCheck FinalCheck { get; set; } = new();
    /// <summary>Masina plokid id järgi (machines.json id).</summary>
    [JsonPropertyName("machines")] public Dictionary<string, HumanFactorMachineBlock> Machines { get; set; } = new(StringComparer.Ordinal);
    [JsonPropertyName("migrated_from"), JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public HumanFactorMigration? MigratedFrom { get; set; }
    /// <summary>Tundmatud juurvõtmed (uuem skeem, käsitsi lisatud) – salvestusel kirjutatakse tagasi.</summary>
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }

    /// <summary>Ajad on kinnitatud (<see cref="UpdatedBy"/> ei ole tühi).</summary>
    [JsonIgnore] public bool IsConfirmed => !string.IsNullOrWhiteSpace(UpdatedBy);

    /// <summary>Faili JSON-i kuju: taandega, null-väärtused välja jäetud (v.a <c>max_kg</c>, <c>max_mm</c>, <c>pallet_changer</c>,
    /// <c>migrated_from</c>, mille null on tähenduslik), eesti tähed tähtedena, kommentaarid ja lõpukomad lubatud lugemisel.</summary>
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>Spetsifikatsiooni ptk 2.2 vaikeväärtused, sh masinaplokid disc/laser1/gaas/star12/fiiber (<c>machine_side</c>,
    /// <c>estimate.default_sheets</c>) ja <c>final_check</c>. Gaasi <c>sheet_cycle_s</c> = 0 (D4 „andmete järgi”: [L §3.1] lehe konstant
    /// 0 s, V09 paletivahetuse aega ei anna; 30 s on ainult TruTops Calculate'i mall). Masinaplokkide <c>between_parts_s</c> on
    /// D10 järgi <c>w1-trumpf</c> [L] korpuse tükiekvivalendi mediaan (s/detailikutse, integraatori laine 2 eeltöö, ptk 7.4 p 6):
    /// disc 0,36 (n 20 826; algväärtus [T] 0,5), laser1 0,44 (n 3 529; 0,3), gaas 0,38 (n 8 492; 0,17) – kõik erinesid algväärtusest
    /// üle 20 %.</summary>
    public static HumanFactorConfig Defaults()
    {
        static HumanFactorMachineBlock Block(double cycleS, double betweenS, params HumanFactorDefaultSheet[] sheets) => new()
        {
            MachineSide = new HumanFactorMachineSide { SheetCycleS = cycleS, BetweenPartsS = betweenS, PalletChanger = true },
            Estimate = new HumanFactorEstimate { DefaultSheets = sheets.ToList() },
        };
        static HumanFactorDefaultSheet Sheet(double? maxMm, double w, double h) => new() { MaxMm = maxMm, W = w, H = h };

        return new HumanFactorConfig
        {
            Schema = SchemaName,
            Version = CurrentVersion,
            Updated = "2026-09-29",
            UpdatedBy = string.Empty,
            Notes = "Vaikeajad on hinnangud (TruTops Calculate'is 0); kinnitada ajauuringuga.",
            Activities = HumanFactorActivities.Defaults(),
            SheetClasses = new List<HumanFactorClass>
            {
                new() { Id = "S0", Label = "1 inimene", MaxKg = 25, Persons = 1, Min = 1.0, Lift = false, SizeMaxMm = 2000 },
                new() { Id = "S1", Label = "2 inimest", MaxKg = 35, Persons = 2, Min = 1.5, Lift = false },
                new() { Id = "S2", Label = "vaakumtõstuk/kraana", MaxKg = 500, Persons = 1, Min = 3.0, Lift = true },
                new() { Id = "S3", Label = "kraana, raske leht", MaxKg = null, Persons = 1, Min = 5.0, Lift = true },
            },
            PartClasses = new List<HumanFactorClass>
            {
                new() { Id = "P0", Label = "väike", MaxKg = 1, Persons = 1, S = 3, Lift = false },
                new() { Id = "P1", Label = "üks käsi", MaxKg = 5, Persons = 1, S = 6, Lift = false },
                new() { Id = "P2", Label = "kaks kätt", MaxKg = 25, Persons = 1, S = 15, Lift = false, SizeMaxMm = 1500 },
                new() { Id = "P3", Label = "kaks inimest", MaxKg = 35, Persons = 2, S = 30, Lift = false },
                new() { Id = "P4", Label = "tõsteabivahend", MaxKg = null, Persons = 1, S = 90, Lift = true },
            },
            Conditions = new List<HumanFactorCondition>(),
            MachineSide = new HumanFactorMachineSide
            {
                SheetCycleS = 0.0, BetweenPartsS = 0.0, PalletChanger = null, AutoLoader = false, SheetCycleWithManualLoad = false,
            },
            Pricing = new HumanFactorPricing { OperatorFactorPct = 100, BlockingToMachineRate = false, CountPersons = true },
            Estimate = new HumanFactorEstimate
            {
                SheetCountMode = HumanFactorEstimate.ModeCeil,
                UtilizationByThickness = HumanFactorEstimate.DefaultUtilizationByThickness(),
                DefaultSheet = "3000x1500",
                BboxCheck = true,
            },
            FinalCheck = new HumanFactorFinalCheck
            {
                Mode = "on_change",
                Require = new List<string> { "material", "thickness" },
                AlsoShow = new List<string> { "machine", "gas", "cut_source", "sheet_format", "quantity", "heavy_parts" },
                HeavyPartWarnClass = "P3",
                ShowLegacyTime = true,
                FilenamePatterns = new List<HumanFactorFilenamePattern>(),
            },
            Machines = new Dictionary<string, HumanFactorMachineBlock>(StringComparer.Ordinal)
            {
                ["disc"] = Block(28, 0.36, Sheet(null, 3000, 1500)),
                ["laser1"] = Block(38, 0.44, Sheet(12, 4000, 1500), Sheet(null, 6000, 2000)),
                ["gaas"] = Block(0, 0.38, Sheet(null, 3000, 1500)),
                ["star12"] = Block(0, 0, Sheet(3, 3000, 1500), Sheet(12, 4000, 1500), Sheet(null, 6000, 1500)),
                ["fiiber"] = Block(52, 0, Sheet(null, 2500, 1250)),
            },
            MigratedFrom = null,
        };
    }

    /// <summary>Faili tekst (<see cref="JsonOptions"/>).</summary>
    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);

    /// <summary>Loeb faili teksti; vigane JSON või vale tüüp viskab <see cref="JsonException"/>. Kontroll: <c>HumanFactorRepository.ValidateJson</c>.</summary>
    public static HumanFactorConfig FromJson(string json)
        => JsonSerializer.Deserialize<HumanFactorConfig>(json, JsonOptions) ?? throw new JsonException("human_factor.json on tühi (null)");

    /// <summary>Sügav koopia (JSON-i kaudu, tundmatud võtmed kaasa arvatud).</summary>
    public HumanFactorConfig Clone() => FromJson(ToJson());

    /// <summary>Masina plokk id järgi (täpne, siis tõstutundetu vaste); puudub → null.</summary>
    public HumanFactorMachineBlock? BlockFor(string? machineId)
    {
        if (string.IsNullOrWhiteSpace(machineId) || Machines == null) return null;
        if (Machines.TryGetValue(machineId, out var exact)) return exact;
        foreach (var (id, block) in Machines)
            if (string.Equals(id?.Trim(), machineId.Trim(), StringComparison.OrdinalIgnoreCase)) return block;
        return null;
    }

    /// <summary>Masina režiim: <see cref="ModeLegacy"/> (2.7.15 valem, ptk 2.4.2) või <see cref="ModeWeighted"/> (vaikimisi).</summary>
    public string ModeFor(string? machineId)
        => string.Equals(BlockFor(machineId)?.Mode?.Trim(), ModeLegacy, StringComparison.OrdinalIgnoreCase) ? ModeLegacy : ModeWeighted;

    public bool IsLegacy(string? machineId) => ModeFor(machineId) == ModeLegacy;

    /// <summary>Migratsioon on selle masina jaoks veel tegemata (ptk 2.6 samm 1): masinal on <c>machines.json</c> <c>handling_*</c> &gt; 0,
    /// ploki <c>mode</c> puudub ja <c>migrated_from.machines</c> teda ei sisalda. Nii on masin, mis lisati või imporditi pärast
    /// laadimist (või mida laadimisel ei olnud), kuni järgmise <c>HumanFactorRepository.LoadAsync</c>-ini.</summary>
    public bool IsMigrationPending(MachineConfig? machine)
    {
        if (machine == null || string.IsNullOrWhiteSpace(machine.Id) || !HumanFactorLegacy.HasValues(machine)) return false;
        if (!string.IsNullOrWhiteSpace(BlockFor(machine.Id)?.Mode)) return false;
        return !(MigratedFrom?.Machines ?? new List<string>())
            .Any(id => string.Equals(id?.Trim(), machine.Id.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Masin arvutab 2.7.15 valemiga: plokk <c>mode = legacy</c> VÕI migratsioon on veel tegemata (<see cref="IsMigrationPending"/>;
    /// siis kehtivad masina <c>handling_*</c> väärtused täpselt nagu 2.7.15-s – andmeid ei kaota ka enne migratsiooni).</summary>
    public bool IsLegacyFor(MachineConfig? machine)
        => machine != null && (IsLegacy(machine.Id) || IsMigrationPending(machine));

    /// <summary>Legacy-väärtused masinale: ploki <c>legacy</c> (legacy-režiim), masina <c>handling_*</c> (migratsioon tegemata) või null
    /// (kaalupõhine).</summary>
    public HumanFactorLegacy? LegacyFor(MachineConfig? machine)
    {
        if (machine == null) return null;
        if (IsLegacy(machine.Id)) return BlockFor(machine.Id)?.Legacy ?? new HumanFactorLegacy();
        return IsMigrationPending(machine) ? HumanFactorLegacy.FromMachine(machine) : null;
    }

    /// <summary>Masina tegelik seadistus: globaalsed väärtused + masina ploki sügav ülekirjutus (<c>machine_side</c>, <c>estimate</c>,
    /// ja plokis olevad muud jaotised, nt <c>activities</c>, <c>sheet_classes</c>, <c>pricing</c>). Objektid ühendatakse võtme
    /// kaupa, massiivid asendatakse, masina ploki <c>null</c> pärib globaalse väärtuse. Tulemuse <see cref="Machines"/> sisaldab
    /// ainult selle masina plokki (režiim ja legacy-väärtused jäävad kättesaadavaks), globaalne seadistus ei muutu.</summary>
    public HumanFactorConfig EffectiveFor(string? machineId)
    {
        var block = BlockFor(machineId);
        var root = JsonSerializer.SerializeToNode(this, JsonOptions)!.AsObject();
        root.Remove("machines");
        if (block != null)
        {
            var overrides = JsonSerializer.SerializeToNode(block, JsonOptions)!.AsObject();
            overrides.Remove("mode");
            overrides.Remove("legacy");
            DeepMerge(root, overrides);
        }
        var effective = root.Deserialize<HumanFactorConfig>(JsonOptions) ?? new HumanFactorConfig();
        effective.Machines = new Dictionary<string, HumanFactorMachineBlock>(StringComparer.Ordinal);
        if (block != null && !string.IsNullOrWhiteSpace(machineId))
            effective.Machines[machineId] = block.Clone();
        return effective;
    }

    /// <summary>Objektid võtme kaupa, massiivid ja lihtväärtused asendatakse; allika null jäetakse vahele (pärib sihi väärtuse).</summary>
    private static void DeepMerge(JsonObject target, JsonObject source)
    {
        foreach (var (key, value) in source.ToList())
        {
            if (value == null) continue;
            if (value is JsonObject sourceObject && target[key] is JsonObject targetObject)
                DeepMerge(targetObject, sourceObject);
            else
                target[key] = value.DeepClone();
        }
    }
}

/// <summary>Kümme tegevust (ptk 2.1). Iga tegevuse vaikeväärtus on spetsifikatsiooni oma; puuduv võti failis = vaikeväärtus.</summary>
public sealed class HumanFactorActivities
{
    public const string SheetSearchKey = "sheet_search";
    public const string SheetPrepareKey = "sheet_prepare";
    public const string SheetLoadKey = "sheet_load";
    public const string SheetUnloadKey = "sheet_unload";
    public const string SkeletonRemoveKey = "skeleton_remove";
    public const string TableCleanKey = "table_clean";
    public const string PartHandlingKey = "part_handling";
    public const string MicrojointBreakKey = "microjoint_break";
    public const string LiftSetupKey = "lift_setup";
    public const string PartSortKey = "part_sort";

    /// <summary>Tegevuste võtmed Jüri valemi järjekorras.</summary>
    public static readonly IReadOnlyList<string> Keys = new[]
    {
        SheetSearchKey, SheetPrepareKey, SheetLoadKey, SheetUnloadKey, SkeletonRemoveKey, TableCleanKey,
        PartHandlingKey, MicrojointBreakKey, LiftSetupKey, PartSortKey,
    };

    [JsonPropertyName("sheet_search")] public HumanFactorActivity SheetSearch { get; set; } = new() { MinPerSheetType = 5.0 };
    [JsonPropertyName("sheet_prepare")] public HumanFactorActivity SheetPrepare { get; set; } = new() { MinPerSheet = 0.5 };
    [JsonPropertyName("sheet_load")] public HumanFactorActivity SheetLoad { get; set; } = new() { ClassTable = HumanFactorActivity.SheetClassesTable };
    [JsonPropertyName("sheet_unload")] public HumanFactorActivity SheetUnload { get; set; } = new()
        { ClassTable = HumanFactorActivity.SheetClassesTable, UnloadMode = HumanFactorActivity.UnloadPickOnPallet };
    [JsonPropertyName("skeleton_remove")] public HumanFactorActivity SkeletonRemove { get; set; } = new() { ClassTable = HumanFactorActivity.SheetClassesTable };
    [JsonPropertyName("table_clean")] public HumanFactorActivity TableClean { get; set; } = new()
    {
        ByThickness = new List<HumanFactorThicknessStep>
        {
            new() { MaxMm = 3, MinPerSheet = 0.3 }, new() { MaxMm = 8, MinPerSheet = 0.5 },
            new() { MaxMm = 15, MinPerSheet = 1.0 }, new() { MaxMm = null, MinPerSheet = 2.0 },
        },
        DeepCleanMin = 0.0, DeepCleanEverySheets = 0,
    };
    [JsonPropertyName("part_handling")] public HumanFactorActivity PartHandling { get; set; } = new()
        { ClassTable = HumanFactorActivity.PartClassesTable, ExtraSPerPart = 0.0 };
    [JsonPropertyName("microjoint_break")] public HumanFactorActivity MicrojointBreak { get; set; } = new() { SPerMicrojoint = 1.0 };
    [JsonPropertyName("lift_setup")] public HumanFactorActivity LiftSetup { get; set; } = new() { MinPerJob = 3.0 };
    [JsonPropertyName("part_sort")] public HumanFactorActivity PartSort { get; set; } = new() { Enabled = false, SPerPartTypePerSheet = 0.0 };
    /// <summary>Tundmatud tegevused (säilivad salvestusel, arvutus neid ei kasuta).</summary>
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }

    public static HumanFactorActivities Defaults() => new();

    /// <summary>Tegevus võtme järgi (<see cref="Keys"/>); tundmatu → null.</summary>
    public HumanFactorActivity? Get(string key) => key switch
    {
        SheetSearchKey => SheetSearch,
        SheetPrepareKey => SheetPrepare,
        SheetLoadKey => SheetLoad,
        SheetUnloadKey => SheetUnload,
        SkeletonRemoveKey => SkeletonRemove,
        TableCleanKey => TableClean,
        PartHandlingKey => PartHandling,
        MicrojointBreakKey => MicrojointBreak,
        LiftSetupKey => LiftSetup,
        PartSortKey => PartSort,
        _ => null,
    };
}

/// <summary>Üks tegevus. Igal tegevusel on <c>enabled</c> ja oma väljad (ülejäänud on null ega lähe faili):
/// <c>sheet_search.min_per_sheet_type</c>, <c>sheet_prepare.min_per_sheet</c>, <c>sheet_load/sheet_unload/skeleton_remove/part_handling.class_table</c>,
/// <c>sheet_unload.unload_mode</c>, <c>table_clean.by_thickness/deep_clean_min/deep_clean_every_sheets</c>,
/// <c>part_handling.extra_s_per_part</c>, <c>microjoint_break.s_per_microjoint</c>, <c>lift_setup.min_per_job</c>,
/// <c>part_sort.s_per_part_type_per_sheet</c>.</summary>
public sealed class HumanFactorActivity
{
    public const string SheetClassesTable = "sheet_classes";
    public const string PartClassesTable = "part_classes";
    public const string UnloadPickOnPallet = "pick_on_pallet";
    public const string UnloadWholeSheet = "whole_sheet";

    [JsonPropertyName("enabled")] public bool Enabled { get; set; } = true;
    [JsonPropertyName("min_per_sheet_type")] public double? MinPerSheetType { get; set; }
    [JsonPropertyName("min_per_sheet")] public double? MinPerSheet { get; set; }
    [JsonPropertyName("class_table")] public string? ClassTable { get; set; }
    [JsonPropertyName("unload_mode")] public string? UnloadMode { get; set; }
    [JsonPropertyName("by_thickness")] public List<HumanFactorThicknessStep>? ByThickness { get; set; }
    [JsonPropertyName("deep_clean_min")] public double? DeepCleanMin { get; set; }
    [JsonPropertyName("deep_clean_every_sheets")] public int? DeepCleanEverySheets { get; set; }
    [JsonPropertyName("extra_s_per_part")] public double? ExtraSPerPart { get; set; }
    [JsonPropertyName("s_per_microjoint")] public double? SPerMicrojoint { get; set; }
    [JsonPropertyName("min_per_job")] public double? MinPerJob { get; set; }
    [JsonPropertyName("s_per_part_type_per_sheet")] public double? SPerPartTypePerSheet { get; set; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }
}

/// <summary>Paksuse järgi astmeline väärtus (<c>table_clean.by_thickness</c>): esimene rida, mille <c>max_mm</c> ≥ paksus (null = ∞).</summary>
public sealed class HumanFactorThicknessStep
{
    [JsonPropertyName("max_mm"), JsonIgnore(Condition = JsonIgnoreCondition.Never)] public double? MaxMm { get; set; }
    [JsonPropertyName("min_per_sheet")] public double MinPerSheet { get; set; }
}

/// <summary>Kaaluklass (lehe klass S0…S3 või detaili klass P0…P4). Klass on esimene, mille <c>max_kg ≥ m</c> (null = ∞); kui suurim
/// mõõt ületab <c>size_max_mm</c>, võetakse järgmine klass.</summary>
public sealed class HumanFactorClass
{
    [JsonPropertyName("id")] public string Id { get; set; } = string.Empty;
    [JsonPropertyName("label")] public string Label { get; set; } = string.Empty;
    [JsonPropertyName("max_kg"), JsonIgnore(Condition = JsonIgnoreCondition.Never)] public double? MaxKg { get; set; }
    [JsonPropertyName("persons")] public int Persons { get; set; } = 1;
    /// <summary>Kestus minutites (lehe klassid).</summary>
    [JsonPropertyName("min")] public double? Min { get; set; }
    /// <summary>Kestus sekundites tüki kohta (detaili klassid).</summary>
    [JsonPropertyName("s")] public double? S { get; set; }
    /// <summary>Klass vajab tõsteabivahendit (detaili klassis käivitab <c>lift_setup</c>).</summary>
    [JsonPropertyName("lift")] public bool Lift { get; set; }
    [JsonPropertyName("size_max_mm")] public double? SizeMaxMm { get; set; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }

    /// <summary>Kestus minutites ühe ühiku kohta: lehe tabelis <c>min</c> (puudumisel s/60), detaili tabelis <c>s</c>/60 (puudumisel min).</summary>
    public double UnitMinutes(bool partTable)
        => partTable ? (S.HasValue ? S.Value / 60.0 : Min ?? 0.0) : (Min ?? (S.HasValue ? S.Value / 60.0 : 0.0));
}

/// <summary>Tingimus: sobival juhul korrutatakse tegevuse ühikuaeg teguriga <c>factor</c> ja lisatakse <c>add_s</c> sekundit ühiku kohta.</summary>
public sealed class HumanFactorCondition
{
    [JsonPropertyName("when")] public HumanFactorConditionWhen When { get; set; } = new();
    [JsonPropertyName("activity")] public string Activity { get; set; } = string.Empty;
    [JsonPropertyName("factor")] public double Factor { get; set; } = 1.0;
    [JsonPropertyName("add_s")] public double AddS { get; set; }
}

public sealed class HumanFactorConditionWhen
{
    /// <summary>materials.json <c>group</c> (alumiinium, roostevaba, must_teras, eri); tühi/null = iga.</summary>
    [JsonPropertyName("material_family")] public string? MaterialFamily { get; set; }
    [JsonPropertyName("min_thickness_mm")] public double? MinThicknessMm { get; set; }
    [JsonPropertyName("max_thickness_mm")] public double? MaxThicknessMm { get; set; }
    [JsonPropertyName("min_part_kg")] public double? MinPartKg { get; set; }
    [JsonPropertyName("max_part_kg")] public double? MaxPartKg { get; set; }
}

/// <summary>Masinapoolne aeg (D4, ptk 1.5): lehe tsükkel ja detailidevaheline aeg on MASINAAEG (<c>JobTime</c> masina read), mitte
/// inimfaktor. Masina plokis on kõik väljad valikulised (null = pärib globaalse).</summary>
public sealed class HumanFactorMachineSide
{
    /// <summary>Masina lehe konstant sekundites lehe kohta (automaatlaadimine, paletivahetus).</summary>
    [JsonPropertyName("sheet_cycle_s")] public double? SheetCycleS { get; set; }
    /// <summary>Detailidevaheline aeg sekundites tüki kohta.</summary>
    [JsonPropertyName("between_parts_s")] public double? BetweenPartsS { get; set; }
    /// <summary>true = paletivahetaja (inimtegevused ei blokeeri masinat); false/null (teadmata) = käsitsi laadimine, blokeerib.</summary>
    [JsonPropertyName("pallet_changer"), JsonIgnore(Condition = JsonIgnoreCondition.Never)] public bool? PalletChanger { get; set; }
    /// <summary>Automaatne laadur (nt LiftMaster): inimese lehe peale panemist pole (<c>sheet_load</c> = 0). Puudub = false.</summary>
    [JsonPropertyName("auto_loader")] public bool? AutoLoader { get; set; }
    /// <summary>Lehe tsükkel arvestatakse ka käsitsi laadimisel (paletivahetajata masinal).</summary>
    [JsonPropertyName("sheet_cycle_with_manual_load")] public bool? SheetCycleWithManualLoad { get; set; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }
}

public sealed class HumanFactorPricing
{
    [JsonPropertyName("operator_factor_pct")] public double OperatorFactorPct { get; set; } = 100;
    [JsonPropertyName("blocking_to_machine_rate")] public bool BlockingToMachineRate { get; set; }
    /// <summary>true = inimminutid τ·p (kahe inimese klass loeb kaks korda); false = inimminutid = τ.</summary>
    [JsonPropertyName("count_persons")] public bool CountPersons { get; set; } = true;
}

/// <summary>Lehtede hinnang enne nestingut (ptk 2.4.3). Globaalses plokis <c>sheet_count_mode</c>, <c>utilization_by_thickness</c>,
/// <c>default_sheet</c>, <c>bbox_check</c>; masina plokis <c>default_sheets</c> (paksuse järgi).</summary>
public sealed class HumanFactorEstimate
{
    public const string ModeCeil = "ceil";
    public const string ModeFractional = "fractional";

    [JsonPropertyName("sheet_count_mode")] public string? SheetCountMode { get; set; }
    [JsonPropertyName("utilization_by_thickness")] public List<HumanFactorUtilizationStep>? UtilizationByThickness { get; set; }
    /// <summary>Üldine vaikeleht "3000x1500" (kui masinal <see cref="DefaultSheets"/> puudub).</summary>
    [JsonPropertyName("default_sheet")] public string? DefaultSheet { get; set; }
    [JsonPropertyName("bbox_check")] public bool? BboxCheck { get; set; }
    /// <summary>Masina vaikelehed paksuse järgi: esimene rida, mille <c>max_mm</c> ≥ paksus (null = ∞).</summary>
    [JsonPropertyName("default_sheets")] public List<HumanFactorDefaultSheet>? DefaultSheets { get; set; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }

    /// <summary>Spetsifikatsiooni ptk 2.2 kasutus paksuse järgi: ≤ 10 mm 67 %, ≤ 20 mm 58 %, üle selle 30 %. Kasutatakse ka siis, kui
    /// failis <c>utilization_by_thickness</c> puudub, on tühi või ükski rida paksusele ei sobi (<c>JobTime.Utilization</c>).</summary>
    public static List<HumanFactorUtilizationStep> DefaultUtilizationByThickness() => new()
    {
        new() { MaxMm = 10, Pct = 67 }, new() { MaxMm = 20, Pct = 58 }, new() { MaxMm = null, Pct = 30 },
    };
}

public sealed class HumanFactorUtilizationStep
{
    [JsonPropertyName("max_mm"), JsonIgnore(Condition = JsonIgnoreCondition.Never)] public double? MaxMm { get; set; }
    /// <summary>Kasutus protsentides (0, 100].</summary>
    [JsonPropertyName("pct")] public double Pct { get; set; }
}

public sealed class HumanFactorDefaultSheet
{
    [JsonPropertyName("max_mm"), JsonIgnore(Condition = JsonIgnoreCondition.Never)] public double? MaxMm { get; set; }
    [JsonPropertyName("w")] public double W { get; set; }
    [JsonPropertyName("h")] public double H { get; set; }
}

/// <summary>Lõppkontrolli seaded (ptk 5; kasutab rühm w1-check / w2-check-ui).</summary>
public sealed class HumanFactorFinalCheck
{
    [JsonPropertyName("mode")] public string Mode { get; set; } = "on_change";
    [JsonPropertyName("require")] public List<string> Require { get; set; } = new() { "material", "thickness" };
    [JsonPropertyName("also_show")] public List<string> AlsoShow { get; set; } = new() { "machine", "gas", "cut_source", "sheet_format", "quantity", "heavy_parts" };
    [JsonPropertyName("heavy_part_warn_class")] public string HeavyPartWarnClass { get; set; } = "P3";
    [JsonPropertyName("show_legacy_time")] public bool ShowLegacyTime { get; set; } = true;
    [JsonPropertyName("filename_patterns")] public List<HumanFactorFilenamePattern> FilenamePatterns { get; set; } = new();
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }
}

/// <summary>Failinime muster (H20): regex ja mida see annab (material / thickness).</summary>
public sealed class HumanFactorFilenamePattern
{
    [JsonPropertyName("regex")] public string Regex { get; set; } = string.Empty;
    [JsonPropertyName("kind")] public string Kind { get; set; } = string.Empty;
}

/// <summary>Masina plokk <c>machines.&lt;id&gt;</c>: režiim, legacy-väärtused ja globaalsete väärtuste ülekirjutused.</summary>
public sealed class HumanFactorMachineBlock
{
    /// <summary><c>weighted</c> (vaikimisi, puudub) või <c>legacy</c> (2.7.15 valem <see cref="Legacy"/> väärtustega).</summary>
    [JsonPropertyName("mode")] public string? Mode { get; set; }
    [JsonPropertyName("legacy")] public HumanFactorLegacy? Legacy { get; set; }
    [JsonPropertyName("machine_side")] public HumanFactorMachineSide? MachineSide { get; set; }
    [JsonPropertyName("estimate")] public HumanFactorEstimate? Estimate { get; set; }
    /// <summary>Muud ülekirjutatavad jaotised (<c>activities</c>, <c>sheet_classes</c>, <c>part_classes</c>, <c>conditions</c>, <c>pricing</c>,
    /// <c>final_check</c>) JSON-ina; <see cref="HumanFactorConfig.EffectiveFor"/> ühendab need sügavalt.</summary>
    [JsonExtensionData] public Dictionary<string, JsonElement>? Overrides { get; set; }

    public HumanFactorMachineBlock Clone()
        => JsonSerializer.Deserialize<HumanFactorMachineBlock>(JsonSerializer.Serialize(this, HumanFactorConfig.JsonOptions), HumanFactorConfig.JsonOptions)!;
}

/// <summary>2.7.15 <c>machines.json</c> <c>handling_*</c> väärtused (legacy-režiim, ptk 2.4.2).</summary>
public sealed class HumanFactorLegacy
{
    [JsonPropertyName("sheet_load_min")] public double SheetLoadMin { get; set; }
    [JsonPropertyName("sheet_unload_min")] public double SheetUnloadMin { get; set; }
    [JsonPropertyName("table_clean_min")] public double TableCleanMin { get; set; }
    [JsonPropertyName("pallet_change_min")] public double PalletChangeMin { get; set; }
    [JsonPropertyName("per_part_s")] public double PerPartS { get; set; }

    /// <summary>Kas masinal on mõni 2.7.15 käsitsemisaeg (<c>handling_*</c> &gt; 0).</summary>
    public static bool HasValues(MachineConfig machine)
        => Positive(machine.HandlingSheetLoadMin) || Positive(machine.HandlingSheetUnloadMin) || Positive(machine.HandlingTableCleanMin)
           || Positive(machine.HandlingPalletChangeMin) || Positive(machine.HandlingPerPartS);

    private static bool Positive(double value) => double.IsFinite(value) && value > 0;

    /// <summary>Väärtused masina <c>handling_*</c> väljadest.</summary>
    public static HumanFactorLegacy FromMachine(MachineConfig machine) => new()
    {
        SheetLoadMin = machine.HandlingSheetLoadMin,
        SheetUnloadMin = machine.HandlingSheetUnloadMin,
        TableCleanMin = machine.HandlingTableCleanMin,
        PalletChangeMin = machine.HandlingPalletChangeMin,
        PerPartS = machine.HandlingPerPartS,
    };
}

/// <summary>Migratsiooni jälg (ptk 2.6): kust ja millal legacy-plokid tehti ning millised masinad.</summary>
public sealed class HumanFactorMigration
{
    public const string HandlingSource = "machines.json handling_*";

    [JsonPropertyName("source")] public string Source { get; set; } = HandlingSource;
    [JsonPropertyName("date")] public string Date { get; set; } = string.Empty;
    [JsonPropertyName("app_version")] public string AppVersion { get; set; } = "2.7.15";
    [JsonPropertyName("machines")] public List<string> Machines { get; set; } = new();
}
