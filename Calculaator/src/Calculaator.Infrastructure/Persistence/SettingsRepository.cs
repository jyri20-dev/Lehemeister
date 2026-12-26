using System.Globalization;
using System.Linq;
using System.IO;
using System.Text.Json;
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;

namespace FinestSteelCalculator.Infrastructure.Persistence;

public class SettingsRepository : ISettingsRepository
{
    private readonly string _configDir;
    private readonly SharedServerClient? _server;
    private static readonly JsonSerializerOptions _jo = new() { WriteIndented = true };

    public SettingsRepository(string configDir, bool useSharedServer = true)
    {
        _configDir = configDir;
        var configError = "";
        _server = useSharedServer ? SharedServerClient.FromUserConfig(out configError) : null;
        ServerConfigError = configError;
        if (_server != null) SharedConfiguration.Register(configDir, _server);
    }

    public bool UsesSharedServer => _server != null;

    /// <summary>Vigase server.json-i kirjeldus (fail ja põhjus); tühi = korras. Vigase faili korral töötab kohalik režiim.</summary>
    public string ServerConfigError { get; }

    /// <summary>Vigase kohaliku clients.json-i kirjeldus pärast <see cref="ValidateKnownConfigFilesAsync"/>; tühi = korras.
    /// Vigane fail ei peata konfi laadimist: kliente ei laeta ja <see cref="SaveClientsAsync"/> ei kirjuta faili üle, kuni see on parandatud.</summary>
    public string ClientsFileError { get; private set; } = string.Empty;

    // ─── Validate known config files ─────────────────────────────────────────
    public async Task ValidateKnownConfigFilesAsync(CancellationToken ct = default)
    {
        ClientsFileError = string.Empty;
        // F-09: machines.json ja materials.json on NÕUTAVAD — ilma nendeta ei tööta rakendus.
        // Teised failid on valikulised (required=false).
        await ValidateJsonFileAsync("machines.json",         required: true,  ct);
        await ValidateJsonFileAsync("materials.json",        required: true,  ct);
        await ValidateJsonFileAsync("settings.json",         required: false, ct);
        await ValidateJsonFileAsync("nesting_profiles.json", required: false, ct);
        await ValidateJsonFileAsync("part_operations.json",  required: false, ct);
        await ValidateJsonFileAsync("sheet_formats.json",    required: false, ct);
        await ValidateJsonFileAsync("technologies.json",     required: false, ct);
        // clients.json: vigane fail ei tohi peatada kogu konfi laadimist (materjalid ja masinad jääksid laadimata), vaid jääb
        // hoiatuseks (ClientsFileError); kutsuja näitab seda olekureal ja logis. Serverirežiimis kohalikku faili ei kasutata.
        if (_server == null)
        {
            try { await ValidateJsonFileAsync("clients.json", required: false, ct); }
            catch (InvalidOperationException ex) { ClientsFileError = ex.Message; }
        }
        // cut_time_calibration.json ei ole siin: vigane tabel ei peata konfiguratsiooni laadimist, vaid
        // LoadCutTimeCalibrationAsync viskab JsonException ja kutsuja käsitleb tabelit puuduvana (kõik kalibreerimata).
    }

    // ─── Load settings ────────────────────────────────────────────────────────
    public async Task<AppSettings> LoadSettingsAsync(CancellationToken ct = default)
    {
        var raw = await LoadDictAsync("settings.json", ct) ?? new Dictionary<string, JsonElement>();
        if (_server != null && await LoadDictAsync("cut_time_settings.json", ct) is { } shared)
            foreach (var (key, value) in shared.Where(kv => SharedCutTimeKeys.Contains(kv.Key))) raw[key] = value;

        return new AppSettings
        {
            Theme = S(raw, "theme", "light"),
            Language = S(raw, "language", "et"),
            PartsListView = PartsListViews.Normalize(S(raw, "parts_list_view", PartsListViews.Hybrid)),   // Jüri 08.11 (kiri v2)
            UiFontSize = I(raw, "ui_font_size", 16),
            MarginPct = D(raw, "margin_pct", 27.0),
            OverheadPct = D(raw, "overhead_pct", 16.0),
            MinPartPrice = D(raw, "min_part_price", 0.0),
            RemnantCostFactor = D(raw, "remnant_cost_factor", 0.01),
            ShowMaterialTemperFilter = B(raw, "show_material_temper_filter", false),
            ShowPricing = B(raw, "show_pricing", false),
            SkipFinalCheckPrompt = B(raw, "skip_final_check_prompt", false),
            ShowNestCadImport = B(raw, "show_nest_cad_import", false),
            MonitorCompanyName = S(raw, "monitor_company_name", ""),
            CompanyName = S(raw, "company_name", ""),
            CompanyRegistryCode = S(raw, "company_registry_code", ""),
            CompanyVatCode = S(raw, "company_vat_code", ""),
            CompanyAddress = S(raw, "company_address", ""),
            CompanyEmail = S(raw, "company_email", ""),
            CompanyPhone = S(raw, "company_phone", ""),
            CompanyLogoPath = S(raw, "company_logo_path", ""),
            MinPartSpacing = D(raw, "min_part_spacing", 5.0),
            // 2.7.28: TwinLine kiire laius (puudub vanas settings.json-is = 0,125); vigane või vahemikust väljas väärtus parandatakse.
            TwinLineBeamMm = PartSpacingPolicy.NormalizeBeamMm(D(raw, "twinline_beam_mm", PartSpacingPolicy.DefaultTwinLineBeamMm)),
            EdgeMarginThin = D(raw, "edge_margin_thin", 5.0),
            EdgeMarginThick = D(raw, "edge_margin_thick", 5.0),
            AllowRotation = B(raw, "allow_rotation", true),
            UseHoleNesting = B(raw, "use_hole_nesting", true),
            TrueShapeNesting = B(raw, "true_shape_nesting", true),
            NestingProfile = S(raw, "nesting_profile", "balanced"),
            RotationStepDeg = I(raw, "rotation_step_deg", 90),
            NestPatienceSeconds = D(raw, "nest_patience_s", 10.0),
            NestFirstMode = NestFirstModes.Normalize(S(raw, "nest_first_mode", NestFirstModes.Quick)),
            // Kiri v2: jäägi miinimum laius (puudub vanas settings.json-is = 300); vigane või vahemikust väljas → piiratakse 0…5000.
            NestMinRemnantMm = NormalizeMinRemnantMm(D(raw, "nest_min_remnant_mm", SheetConsumption.DefaultMinRemnantMm)),
            RapidSpeedMmMin = D(raw, "rapid_speed_mm_min", 30000.0),
            LttKkFactor = D(raw, "ltt_kk_factor", 5.0),
            LttMkFactor = D(raw, "ltt_mk_factor", 15.0),
            CutTimeSource = CutTimeSources.Normalize(S(raw, "cut_time_source", CutTimeSources.Auto)),
            // TruTops Calculate: operaatori tunnihind ja aktiivsusfaktori aja-lüliti (vaikimisi 0 €/h, ei skaleeri aega).
            OperatorHourlyRate = D(raw, "operator_hourly_rate", 0.0),
            ActivityFactorScalesTime = B(raw, "activity_factor_scales_time", false),
            // Inimfaktor: Monitori xlsx aegadesse vaikimisi EI lisata (ajad = TruTops), PDF-is näidatakse vaikimisi.
            HumanFactorInMonitor = B(raw, "human_factor_in_monitor", false),
            HumanFactorInPdf = B(raw, "human_factor_in_pdf", true),
            CutTimeAdjustments = raw.TryGetValue(CutTimeAdjustmentPolicy.Key, out var timeAdditions)
                && CutTimeAdjustmentPolicy.TryParse(timeAdditions, out var parsedTimeAdditions, out _) ? parsedTimeAdditions : new(),
            // 2.7.16: lõikeaja allikad masina kaupa, madala täpsuse lävi, BySofti PAR ja LST kaustad, koguaeg hinda, versioon.
            // Puuduv võti = koodi vaikeväärtus (tühi sõnastik / 25 / "" / false) = 2.7.15 käitumine.
            CutTimeSourceByMachine = SourceOrderMap(raw, "cut_time_source_by_machine"),
            LowAccuracyMdapePct = D(raw, "low_accuracy_mdape_pct", 25.0),
            BySoftParFolders = StringMap(raw, "bysoft_par_folders"),
            BySoftRuleFolder = S(raw, "bysoft_rule_folder", ""),
            BySoftParCachePath = S(raw, "bysoft_par_cache_path", ""),
            LstImportFolders = StringMap(raw, "lst_import_folders"),
            TotalTimeInPrice = B(raw, "total_time_in_price", false),
            ConfigVersion = S(raw, "config_version", ""),
            // 2.7.17 jõudlus (Seaded → Jõudlus): puuduv või vale tüüpi võti = koodi vaikeväärtus; režiimid normaliseeritakse
            // (tundmatu → vaikeväärtus), arvud loetakse nii nagu failis (ka tekst-arv ja 2048.0) – vahemikku surub kasutamisel
            // Core.Services.PerformanceSettings, vahemikust väljas väärtuse kohta hoiatab ConfigValidator.
            PerfAppMemoryLimitGb = Whole(raw, PerformanceSettings.KeyAppMemoryGb, PerformanceSettings.AppMemoryGbDefault),
            PerfNestMemoryMode = PerformanceSettings.NormalizeMemoryMode(Text(raw, PerformanceSettings.KeyNestMemoryMode)),
            PerfNestMemoryPct = Whole(raw, PerformanceSettings.KeyNestMemoryPct, PerformanceSettings.MemoryPctDefault),
            PerfNestMemoryMb = Whole(raw, PerformanceSettings.KeyNestMemoryMb, PerformanceSettings.MemoryMbDefault),
            PerfNestCpuMode = PerformanceSettings.NormalizeCpuMode(Text(raw, PerformanceSettings.KeyNestCpuMode)),
            PerfNestCpuCount = Whole(raw, PerformanceSettings.KeyNestCpuCount, PerformanceSettings.CpuCountDefault),
            PerfNestCpuReserve = Whole(raw, PerformanceSettings.KeyNestCpuReserve, PerformanceSettings.CpuReserveDefault),
            PerfNestPriority = PerformanceSettings.NormalizePriority(Text(raw, PerformanceSettings.KeyNestPriority)),
            PerfRenderMode = PerformanceSettings.NormalizeRenderMode(Text(raw, PerformanceSettings.KeyRenderMode)),
            PerfRedrawMinIntervalMs = Whole(raw, PerformanceSettings.KeyRedrawMinIntervalMs, PerformanceSettings.RedrawMsDefault),
            PerfLogHeartbeatS = Whole(raw, PerformanceSettings.KeyLogHeartbeatS, PerformanceSettings.HeartbeatDefault),
            PerfFailedRunsKeep = Whole(raw, PerformanceSettings.KeyFailedRunsKeep, PerformanceSettings.FailedRunsDefault),
            Raw = RawOf(raw)
        };
    }

    /// <summary>settings.json sisu mälus olevast seadistusest: kõik laadimisel loetud võtmed (Raw, ka tundmatud) jäävad
    /// alles, tuntud võtmed kirjutatakse üle. Sama kuju, mida <see cref="SaveSettingsAsync"/> kirjutab; eksport (Seaded leht).</summary>
    public static string SerializeSettings(AppSettings s)
    {
        var dict = s.Raw.ToDictionary(k => k.Key, v => (object?)v.Value);
        ApplySettings(dict, s);
        return JsonSerializer.Serialize(dict, _exchangeOptions);
    }

    private static void ApplySettings(Dictionary<string, object?> dict, AppSettings s)
    {
        dict["theme"] = s.Theme;
        // 2.7.16 võtmed: kirjutatakse alati (ka tühjad sõnastikud), et import/eksport ja uuendus näeksid kõiki seadeid.
        dict["cut_time_source_by_machine"] = (s.CutTimeSourceByMachine ?? new Dictionary<string, List<string>>())
            .ToDictionary(kv => kv.Key, kv => kv.Value ?? new List<string>());
        dict["low_accuracy_mdape_pct"] = s.LowAccuracyMdapePct;
        dict["bysoft_par_folders"] = new Dictionary<string, string>(s.BySoftParFolders ?? new Dictionary<string, string>());
        dict["bysoft_rule_folder"] = s.BySoftRuleFolder ?? string.Empty;
        dict["bysoft_par_cache_path"] = s.BySoftParCachePath ?? string.Empty;
        dict["lst_import_folders"] = new Dictionary<string, string>(s.LstImportFolders ?? new Dictionary<string, string>());
        dict["total_time_in_price"] = s.TotalTimeInPrice;
        dict["config_version"] = s.ConfigVersion ?? string.Empty;
        // 2.7.17 jõudlus: 11 võtit kirjutatakse alati (import/eksport, seadete pakett ja uuendus näevad kõiki seadeid).
        dict[PerformanceSettings.KeyAppMemoryGb] = Math.Clamp(s.PerfAppMemoryLimitGb,PerformanceSettings.AppMemoryGbMin,PerformanceSettings.AppMemoryGbMax);
        dict[PerformanceSettings.KeyNestMemoryMode] = PerformanceSettings.NormalizeMemoryMode(s.PerfNestMemoryMode);
        dict[PerformanceSettings.KeyNestMemoryPct] = s.PerfNestMemoryPct;
        dict[PerformanceSettings.KeyNestMemoryMb] = s.PerfNestMemoryMb;
        dict[PerformanceSettings.KeyNestCpuMode] = PerformanceSettings.NormalizeCpuMode(s.PerfNestCpuMode);
        dict[PerformanceSettings.KeyNestCpuCount] = s.PerfNestCpuCount;
        dict[PerformanceSettings.KeyNestCpuReserve] = s.PerfNestCpuReserve;
        dict[PerformanceSettings.KeyNestPriority] = PerformanceSettings.NormalizePriority(s.PerfNestPriority);
        dict[PerformanceSettings.KeyRenderMode] = PerformanceSettings.NormalizeRenderMode(s.PerfRenderMode);
        dict[PerformanceSettings.KeyRedrawMinIntervalMs] = s.PerfRedrawMinIntervalMs;
        dict[PerformanceSettings.KeyLogHeartbeatS] = s.PerfLogHeartbeatS;
        dict[PerformanceSettings.KeyFailedRunsKeep] = s.PerfFailedRunsKeep;
        dict["language"] = s.Language;
        dict["parts_list_view"] = PartsListViews.Normalize(s.PartsListView);
        dict["ui_font_size"] = s.UiFontSize;
        dict["margin_pct"] = s.MarginPct;
        dict["overhead_pct"] = s.OverheadPct;
        dict["min_part_price"] = s.MinPartPrice;
        dict["remnant_cost_factor"] = s.RemnantCostFactor;
        dict["show_material_temper_filter"] = s.ShowMaterialTemperFilter;
        dict["show_pricing"] = s.ShowPricing;
        dict["skip_final_check_prompt"] = s.SkipFinalCheckPrompt;
        dict["show_nest_cad_import"] = s.ShowNestCadImport;
        dict["monitor_company_name"] = s.MonitorCompanyName;
        dict["company_name"] = s.CompanyName;
        dict["company_registry_code"] = s.CompanyRegistryCode;
        dict["company_vat_code"] = s.CompanyVatCode;
        dict["company_address"] = s.CompanyAddress;
        dict["company_email"] = s.CompanyEmail;
        dict["company_phone"] = s.CompanyPhone;
        dict["company_logo_path"] = s.CompanyLogoPath;
        // "monitor_g_value" (21.09) enam ei loeta: veerg G on detaili kogus. Vana võti jääb failis puutumata.
        dict["min_part_spacing"] = s.MinPartSpacing;
        dict["twinline_beam_mm"] = PartSpacingPolicy.NormalizeBeamMm(s.TwinLineBeamMm);
        dict["edge_margin_thin"] = s.EdgeMarginThin;
        dict["edge_margin_thick"] = s.EdgeMarginThick;
        dict["allow_rotation"] = s.AllowRotation;
        dict["use_hole_nesting"] = s.UseHoleNesting;
        dict["true_shape_nesting"] = s.TrueShapeNesting;
        dict["nesting_profile"] = s.NestingProfile;
        dict["rotation_step_deg"] = s.RotationStepDeg;
        dict["nest_patience_s"] = s.NestPatienceSeconds;
        dict["nest_first_mode"] = NestFirstModes.Normalize(s.NestFirstMode);
        dict["nest_min_remnant_mm"] = NormalizeMinRemnantMm(s.NestMinRemnantMm);
        dict["rapid_speed_mm_min"] = s.RapidSpeedMmMin;
        dict["ltt_kk_factor"] = s.LttKkFactor;
        dict["ltt_mk_factor"] = s.LttMkFactor;
        dict["cut_time_source"] = CutTimeSources.Normalize(s.CutTimeSource);
        dict["operator_hourly_rate"] = s.OperatorHourlyRate;
        dict["activity_factor_scales_time"] = s.ActivityFactorScalesTime;
        dict["human_factor_in_monitor"] = s.HumanFactorInMonitor;
        dict["human_factor_in_pdf"] = s.HumanFactorInPdf;
        if (!CutTimeAdjustmentPolicy.TryValidate(s.CutTimeAdjustments, out string adjustmentError))
            throw new InvalidDataException(adjustmentError);
        dict[CutTimeAdjustmentPolicy.Key] = (s.CutTimeAdjustments ?? new()).Select(row => new CutTimeAdjustment
        {
            MaterialGroup = row.MaterialGroup.Trim().ToLowerInvariant(), ThicknessMm = row.ThicknessMm,
            Percent = row.Percent, MinutesPerPart = row.MinutesPerPart
        }).ToList();
    }

    public static readonly string[] SharedCutTimeKeys = { "cut_time_adjustments", "cut_time_source", "cut_time_source_by_machine", "low_accuracy_mdape_pct", "total_time_in_price", "rapid_speed_mm_min", "ltt_kk_factor", "ltt_mk_factor", "operator_hourly_rate", "activity_factor_scales_time", "human_factor_in_monitor", "human_factor_in_pdf" };

    // ─── Save settings ────────────────────────────────────────────────────────
    public async Task SaveSettingsAsync(AppSettings s, CancellationToken ct = default)
    {
        var path = Path.Combine(_configDir, "settings.json");

        // Loe olemasolev raw, uuenda muudetud väljad
        Dictionary<string, JsonElement> raw = new();
        if (File.Exists(path))
            raw = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(
                await File.ReadAllTextAsync(path, ct)) ?? new();

        var dict = raw.ToDictionary(k => k.Key, v => (object?)JsonSerializer.Deserialize<object>(v.Value.GetRawText()));
        ApplySettings(dict, s);
        if (_server != null)
        {
            var common = dict.Where(kv => SharedCutTimeKeys.Contains(kv.Key)).OrderBy(kv => kv.Key).ToDictionary(kv => kv.Key, kv => kv.Value);
            var commonJson = JsonSerializer.Serialize(common, _jo);
            var commonPath = Path.Combine(_configDir, "cut_time_settings.json");
            var old = File.Exists(commonPath) ? await File.ReadAllTextAsync(commonPath, ct) : "";
            // A theme or folder change should never bump the server's cutting settings revision.
            var unchanged = false;
            if (old.Length > 0)
            {
                var previous = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(old) ?? new();
                var canonical = JsonSerializer.Serialize(previous.OrderBy(kv => kv.Key).ToDictionary(kv => kv.Key, kv => kv.Value), _jo);
                unchanged = canonical == commonJson;
            }
            if (!unchanged)
            {
                await SharedConfiguration.SaveAsync(_configDir, "cut_time_settings.json", commonJson, ct);
                ConfigFileExchange.ReplaceFile(commonPath, commonJson);
            }
        }

        // Atomaarne (nagu SaveMachinesAsync): ajutine fail samas kaustas + asendus, poolikut settings.json-i ei teki.
        Directory.CreateDirectory(_configDir);
        var tmp = path + ".tmp";
        await File.WriteAllTextAsync(tmp, JsonSerializer.Serialize(dict, _jo), ConfigFileExchange.Utf8NoBom, ct);
        File.Move(tmp, path, overwrite: true);
    }

    // ─── Load machines ────────────────────────────────────────────────────────
    public async Task<IReadOnlyList<MachineConfig>> LoadMachinesAsync(CancellationToken ct = default)
    {
        var list = await LoadListAsync("machines.json", ct) ?? new List<Dictionary<string, JsonElement>>();

        // Leebe laadimine (vana fail käivitub): tekst-arv või tekst-tõeväärtus loetakse, kui saab, muidu vaikeväärtus;
        // ConfigValidator.ValidateMachinesJson märgib sellised võtmed veaks (import keeldub, käivitusel MainWindow hoiatab).
        // Id ja nimi on äärmiste tühikuteta, sest valik ja tehnoloogiareeglid võrdlevad id-d täpselt.
        var machines = list.Select(x => new MachineConfig
        {
            Id = S(x, "id", "").Trim(),
            Name = S(x, "name", "").Trim(),
            Visible = B(x, "visible", true),
            Enabled = B(x, "enabled", true),
            BedWidthMm = D(x, "bed_width_mm", 3000),
            BedHeightMm = D(x, "bed_height_mm", 1500),
            PowerKw = D(x, "power_kw", 0),
            HourlyRate = D(x, "hourly_rate", 0),
            PierceTimeSec = D(x, "pierce_time", 0.5),
            GasHourlyRate = D(x, "gas_hourly_rate", 0.0),
            ConsumablesHourlyRate = D(x, "consumables_hourly_rate", 0.0),
            RapidSpeedMmMin = D(x, "rapid_mm_min", D(x, "rapid_speed_mm_min", 30000.0)),
            SetupTimeMin = D(x, "setup_time", 0.3),
            Vendor = S(x, "vendor", ""),
            VendorFamily = S(x, "vendor_family", ""),
            MonitorCode = S(x, "monitor_code", "").Trim(),
            Raw = RawOf(x),
            // TruTops LTT seos (puuduvad võtmed = seos puudub, vaikimisi kiirendus/lisaaeg sobitatud STAR12 järgi)
            LttGroup = S(x, "ltt_group", "").Trim().ToUpperInvariant(),
            LttPowerW = I(x, "ltt_power_w", 0),
            LttGas = S(x, "ltt_gas", "").Trim().ToUpperInvariant(),
            LttLensInch = N(x, "ltt_lens"),
            LttCornerAccelMs2 = D(x, "ltt_corner_accel", 1.8),
            LttContourOverheadS = D(x, "ltt_contour_overhead_s", 0.0),
            LttEnabled = B(x, "ltt_enabled", true),
            // TruTops reeglistik ja nurgamudel (puuduvad võtmed = senine käitumine: täispeatus, pealesõit väljas, PCS)
            LttCornerModel = LttCornerModels.Normalize(S(x, "ltt_corner_model", LttCornerModels.Stop)),
            LttCornerCycleS = D(x, "ltt_corner_cycle_s", 0.09),
            LttLeadIn = B(x, "ltt_lead_in", false),
            LttOptionPcs = B(x, "ltt_option_pcs", true),
            // 2.7.16 boost-mudel (puuduvad võtmed = 2.7.15: calculate, rules_area, rpt, reegliteta; ltt_class_mode puudumisel
            // mudeli järgi: boost → size). Tundmatu väärtus → vaikeväärtus, vale tüüp → vaikeväärtus (ConfigValidator märgib).
            LttModel = LttModels.Normalize(S(x, "ltt_model", LttModels.Calculate)),
            LttClassMode = S(x, "ltt_class_mode", ""), // puudub/tundmatu → MachineConfig tuletab mudelist (calculate → rules_area, boost → size)
            LttTableSource = LttTableSources.Normalize(S(x, "ltt_table_source", LttTableSources.Rpt)),
            LttVariantRules = LttVariantRule.ListFromJson(x.GetValueOrDefault("ltt_variant_rules")),
            LttBoost = LttBoostParams.FromJson(x.GetValueOrDefault("ltt_boost")),
            // TruTopsi masin (Masinagruppid.xlsx: Nimetus1, Nimetus2, Id) – kirjeldav; märkus vaba tekst.
            TruTopsMachine = S(x, "trutops_machine", "").Trim(),
            TruTopsLaser = S(x, "trutops_laser", "").Trim(),
            TruTopsMachineId = I(x, "trutops_machine_id", 0),
            Notes = S(x, "notes", "").Trim(),
            // 2.7.29 (Jüri 14.10): TwinLine (ühislõige) on lubatud ainult Laser 1 ja Star 12 masinal; puuduv võti = need kaks masinat (id / Monitori kood), muud ei.
            TwinLine = B(x, "twinline", MachineConfig.TwinLineDefaultFor(S(x, "id", ""), S(x, "monitor_code", ""))),
            // TruTops Calculate: aktiivsusfaktor (kulule) ja LTT aja korrektsioon (puuduv võti = 100 = TruTopsi aeg).
            ActivityFactorPct = I(x, "activity_factor", 100),
            LttTimeCorrectionPct = D(x, "ltt_time_correction_pct", 100.0),
            // Jüri 28.10: aja kordaja kõigile aegadele (puuduv võti = 1,00 = muutmata).
            TimeMultiplier = D(x, "time_multiplier", 1.0),
            // Inimfaktor: käsitsemisajad (puuduv võti = 0 = TruTopsi FinEsti töökohad).
            HandlingSheetLoadMin    = D(x, "handling_sheet_load_min", 0.0),
            HandlingSheetUnloadMin  = D(x, "handling_sheet_unload_min", 0.0),
            HandlingTableCleanMin   = D(x, "handling_table_clean_min", 0.0),
            HandlingPalletChangeMin = D(x, "handling_pallet_change_min", 0.0),
            HandlingPerPartS        = D(x, "handling_per_part_s", 0.0),
        }).ToList();
        foreach (var machine in machines)
        {
            var bed = MachineSheetPolicy.Bed(machine);
            machine.BedWidthMm = bed.Width;
            machine.BedHeightMm = bed.Height;
        }
        return machines;
    }

    // ─── Save machines ────────────────────────────────────────────────────────
    /// <summary>Kirjutab machines.json-i uuesti loendist: iga masina kirje alus on failis olev kirje (id järgi) või masina
    /// Raw, nii et võtmed, mida mudel ei tunne (type, parameter_profile, …), jäävad alles; tuntud võtmed kirjutatakse üle.
    /// Kirjutamine on atomaarne (ajutine fail + asendus); <paramref name="backup"/> jätab vana faili
    /// machines.json.backup_&lt;aeg&gt; nime alla (import).</summary>
    public async Task SaveMachinesAsync(IReadOnlyList<MachineConfig> machines, bool backup = false, CancellationToken ct = default)
    {
        Directory.CreateDirectory(_configDir);
        var path = Path.Combine(_configDir, "machines.json");
        Dictionary<string, Dictionary<string, JsonElement>>? existing = null;
        if (File.Exists(path))
        {
            try
            {
                existing = (JsonSerializer.Deserialize<List<Dictionary<string, JsonElement>>>(await File.ReadAllTextAsync(path, ct)) ?? new())
                    .Where(e => e.TryGetValue("id", out var idEl) && idEl.ValueKind == JsonValueKind.String)
                    .GroupBy(e => e["id"].GetString()!.Trim())
                    .ToDictionary(g => g.Key, g => g.First());
            }
            catch (JsonException) { existing = null; } // vigane fail kirjutatakse üle laetud masinatega
        }
        string json = SerializeMachines(machines, existing);
        await SharedConfiguration.SaveAsync(_configDir, Path.GetFileName(path), json, ct);
        if (backup)
            ConfigFileExchange.ReplaceFile(path, json);
        else
        {
            var tmp = path + ".tmp";
            await File.WriteAllTextAsync(tmp, json, ConfigFileExchange.Utf8NoBom, ct);
            File.Move(tmp, path, overwrite: true);
        }
    }

    /// <summary>machines.json sisu loendist (vt <see cref="SaveMachinesAsync"/>); <paramref name="fileEntries"/> = failis
    /// olevad kirjed id järgi (eelistatud alus), puudumisel masina Raw. Kena JSON, arvud punktiga (invariant).</summary>
    public static string SerializeMachines(IEnumerable<MachineConfig> machines,
        IReadOnlyDictionary<string, Dictionary<string, JsonElement>>? fileEntries = null)
    {
        var rawList = machines.Select(m =>
        {
            var entry = fileEntries != null && fileEntries.TryGetValue(m.Id.Trim(), out var raw)
                ? raw.ToDictionary(k => k.Key, v => (object?)v.Value)
                : m.Raw.ToDictionary(k => k.Key, v => (object?)v.Value);
            // Masina liik (type/process/mode/machine_type): mallita loodud masinal on Raw tühi, kirje saab lehelaseri
            // vaikeväärtused (Jüri: laser/sheet), et fail oleks sama kujuga kui tarnitav machines.json.
            if (!entry.ContainsKey("type")) entry["type"] = "laser";
            if (!entry.ContainsKey("process")) entry["process"] = "sheet";
            if (!entry.ContainsKey("mode")) entry["mode"] = "sheet";
            if (!entry.ContainsKey("machine_type")) entry["machine_type"] = "sheet";
            entry["id"]                     = m.Id.Trim();
            entry["name"]                   = m.Name.Trim();
            entry["vendor"]                 = m.Vendor;
            entry["vendor_family"]          = m.VendorFamily;
            entry["power_kw"]               = m.PowerKw;
            entry["hourly_rate"]            = m.HourlyRate;
            entry["pierce_time"]            = m.PierceTimeSec;
            entry["setup_time"]             = m.SetupTimeMin;
            entry["bed_width_mm"]           = m.BedWidthMm;
            entry["bed_height_mm"]          = m.BedHeightMm;
            entry["rapid_mm_min"]           = m.RapidSpeedMmMin;
            entry["gas_hourly_rate"]        = m.GasHourlyRate;
            entry["consumables_hourly_rate"]= m.ConsumablesHourlyRate;
            entry["enabled"]                = m.Enabled;
            entry["visible"]                = m.Visible;
            entry["monitor_code"]           = m.MonitorCode;
            // TruTops LTT seos: samad võtmed, mida LoadMachinesAsync loeb (ltt_lens null = grupi sagedasim).
            entry["ltt_group"]              = m.LttGroup;
            entry["ltt_power_w"]            = m.LttPowerW;
            entry["ltt_gas"]                = m.LttGas;
            entry["ltt_lens"]               = m.LttLensInch;
            entry["ltt_corner_accel"]       = m.LttCornerAccelMs2;
            entry["ltt_contour_overhead_s"] = m.LttContourOverheadS;
            entry["ltt_enabled"]            = m.LttEnabled;
            entry["ltt_corner_model"]       = LttCornerModels.Normalize(m.LttCornerModel);
            entry["ltt_corner_cycle_s"]     = m.LttCornerCycleS;
            entry["ltt_lead_in"]            = m.LttLeadIn;
            entry["ltt_option_pcs"]         = m.LttOptionPcs;
            // 2.7.16 boost-mudel: kirjutatakse alati (ltt_boost kõigi väljadega, reeglid massiivina).
            entry["ltt_model"]              = LttModels.Normalize(m.LttModel);
            entry["ltt_class_mode"]         = LttClassModes.Normalize(m.LttClassMode, m.LttModel);
            entry["ltt_table_source"]       = LttTableSources.Normalize(m.LttTableSource);
            entry["ltt_variant_rules"]      = LttVariantRule.ListToJson(m.LttVariantRules);
            entry["ltt_boost"]              = (m.LttBoost ?? new LttBoostParams()).ToJson();
            entry["trutops_machine"]        = m.TruTopsMachine;
            entry["trutops_laser"]          = m.TruTopsLaser;
            entry["trutops_machine_id"]     = m.TruTopsMachineId > 0 ? m.TruTopsMachineId : null;
            entry["notes"]                  = m.Notes;
            entry["twinline"]               = m.TwinLine;
            entry["activity_factor"]        = m.ActivityFactorPct;
            entry["ltt_time_correction_pct"] = m.LttTimeCorrectionPct;
            entry["time_multiplier"]        = m.TimeMultiplier;
            entry["handling_sheet_load_min"]    = m.HandlingSheetLoadMin;
            entry["handling_sheet_unload_min"]  = m.HandlingSheetUnloadMin;
            entry["handling_table_clean_min"]   = m.HandlingTableCleanMin;
            entry["handling_pallet_change_min"] = m.HandlingPalletChangeMin;
            entry["handling_per_part_s"]        = m.HandlingPerPartS;
            return entry;
        }).ToList();
        return JsonSerializer.Serialize(rawList, _exchangeOptions);
    }

    /// <summary>Import/eksport ja masinate salvestus: kena JSON, eesti tähed kirjutatakse tähtedena (mitte \u00xx).</summary>
    private static readonly JsonSerializerOptions _exchangeOptions = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>Kirje kõik võtmed JsonElement-kloonidena: tüüp (arv, tekst, tõeväärtus, objekt) jääb alles, nii et
    /// salvestus ja eksport kirjutavad tundmatud võtmed täpselt nii, nagu need failis olid.</summary>
    private static Dictionary<string, object> RawOf(Dictionary<string, JsonElement> d)
        => d.ToDictionary(k => k.Key, v => (object)v.Value.Clone());

    // ─── Load materials ───────────────────────────────────────────────────────
    public async Task<IReadOnlyList<MaterialConfig>> LoadMaterialsAsync(CancellationToken ct = default)
    {
        var dict = await LoadNestedDictAsync("materials.json", ct) ?? new Dictionary<string, Dictionary<string, JsonElement>>();

        return dict.Select(kv => new MaterialConfig
        {
            Key = kv.Key,
            Name = S(kv.Value, "name", kv.Key),
            Group = S(kv.Value, "group", ""),
            Mark = S(kv.Value, "mark", ""),
            ThicknessMm = D(kv.Value, "thickness_mm", 0),
            Density = D(kv.Value, "density", 7.85),
            PricePerKg = D(kv.Value, "price_per_kg", 0),
            PricePerM2 = D(kv.Value, "price_per_m2", 0),
            SpeedFactor = D(kv.Value, "speed_factor", 1.0),
            PierceFactor = D(kv.Value, "pierce_factor", 1.0),
            SheetSizes = kv.Value.TryGetValue("sheet_sizes", out var ss) && ss.ValueKind == JsonValueKind.Array
                ? ss.EnumerateArray().Select(e => e.GetString() ?? "").ToList()
                : new(),
            Raw = RawOf(kv.Value)
        }).ToList();
    }

    // ─── Save material prices ─────────────────────────────────────────────────
    /// <summary>Kirjutab materials.json-i uuesti, muutes ainult price_per_kg / price_per_m2 välju
    /// nende materjalide juures, mis kv-list sisaldab (võtme järgi). Kõik muud väljad (paksus, tihedus,
    /// lehesuurused jne) ja materjalid, mida siin pole, jäävad täpselt samaks nagu failis olid.</summary>
    public async Task SaveMaterialPricesAsync(IReadOnlyList<MaterialConfig> materials, CancellationToken ct = default)
    {
        var path = Path.Combine(_configDir, "materials.json");

        Dictionary<string, Dictionary<string, JsonElement>> raw = new();
        if (File.Exists(path))
            raw = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, JsonElement>>>(
                await File.ReadAllTextAsync(path, ct)) ?? new();

        // JsonElement ei ole otse muudetav, seega iga materjali kohta ehitame uue object-dict'i,
        // kus enamik väärtusi on JsonElement (jäävad muutmata) ja hinnaväljad kirjutatakse üle.
        var outDict = raw.ToDictionary(
            kv => kv.Key,
            kv => kv.Value.ToDictionary(k => k.Key, v => (object?)v.Value));

        foreach (var m in materials)
        {
            if (!outDict.TryGetValue(m.Key, out var entry))
                continue; // uut materjali siit ei looda — ainult olemasolevate hind uueneb
            entry["price_per_kg"] = m.PricePerKg;
            entry["price_per_m2"] = m.PricePerM2;
        }

        await SharedConfiguration.SaveAsync(_configDir, Path.GetFileName(path), JsonSerializer.Serialize(outDict, _jo), ct);
        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(outDict, _jo), ct);
    }

    public async Task<string> SaveMaterialDensitiesAsync(IReadOnlyDictionary<string, double> densities, CancellationToken ct = default)
    {
        var path = Path.Combine(_configDir, "materials.json");
        string before = await File.ReadAllTextAsync(path, ct);
        var raw = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, JsonElement>>>(before) ?? new();
        var outDict = raw.ToDictionary(kv => kv.Key, kv => kv.Value.ToDictionary(k => k.Key, v => (object?)v.Value));
        foreach (var (key, density) in densities)
            if (outDict.TryGetValue(key, out var entry)) entry["density"] = density;
        string backup = path + $".enne-tihedust-{DateTime.Now:yyyyMMdd-HHmmss}";
        await File.WriteAllTextAsync(backup, before, ct);
        string after = JsonSerializer.Serialize(outDict, _jo);
        await SharedConfiguration.SaveAsync(_configDir, Path.GetFileName(path), after, ct);
        await File.WriteAllTextAsync(path, after, ct);
        return backup;
    }

    // ─── Delete materials ──────────────────────────────────────────────────────
    /// <summary>Eemaldab materials.json-ist need kirjed, mille võti esineb <paramref name="keys"/>-is.
    /// Kasutatakse listist duplikaatide/vananenud markide eemaldamiseks (Hinnastamine / Materjalid leht).</summary>
    public async Task DeleteMaterialsAsync(IReadOnlyList<string> keys, CancellationToken ct = default)
    {
        var path = Path.Combine(_configDir, "materials.json");
        if (!File.Exists(path) || keys.Count == 0) return;

        var raw = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, JsonElement>>>(
            await File.ReadAllTextAsync(path, ct)) ?? new();

        var toRemove = new HashSet<string>(keys);
        var outDict = raw.Where(kv => !toRemove.Contains(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value);

        await SharedConfiguration.SaveAsync(_configDir, Path.GetFileName(path), JsonSerializer.Serialize(outDict, _jo), ct);
        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(outDict, _jo), ct);
    }

    // ─── Load technology rules ────────────────────────────────────────────────
    public async Task<IReadOnlyList<TechnologyRule>> LoadTechnologyRulesAsync(CancellationToken ct = default)
    {
        var list = await LoadListAsync("technologies.json", ct) ?? new List<Dictionary<string, JsonElement>>();

        return list.Select(x => new TechnologyRule
        {
            Id = S(x, "id", Guid.NewGuid().ToString("N")[..8]),
            Enabled = B(x, "enabled", true),
            Priority = I(x, "priority", 0),
            MachineId = S(x, "machine_id", ""),
            MaterialKey = S(x, "material_key", ""),
            MaterialGroup = S(x, "material_group", ""),
            MaterialMark = S(x, "material_mark", ""),
            Gas = S(x, "gas", ""),
            ThicknessMinMm = D(x, "thickness_min_mm", 0),
            ThicknessMaxMm = D(x, "thickness_max_mm", double.MaxValue),
            CutSpeedMmMin = N(x, "cut_speed_mm_min"),
            PierceTimeSec = N(x, "pierce_time_sec"),
            KerfMm = N(x, "kerf_mm"),
            LeadInMm = N(x, "lead_in_mm"),
            RapidSpeedMmMin = N(x, "rapid_speed_mm_min"),
            RapidFactor = N(x, "rapid_factor"),
            Notes = S(x, "notes", ""),
            Raw = RawOf(x)
        })
        .OrderByDescending(t => t.Priority)
        .ThenBy(t => t.MachineId)
        .ToList();
    }

    // ─── Load cut time calibration ────────────────────────────────────────────
    /// <summary>
    /// Lõikeaja kalibreerimistabel; null, kui faili pole (siis on kõik lõikeajad kalibreerimata).
    /// Vigane JSON viskab JsonException (MainWindow logib selle ja jätkab ilma tabelita).
    /// </summary>
    public async Task<CutTimeCalibration?> LoadCutTimeCalibrationAsync(CancellationToken ct = default)
    {
        var content = await ReadJsonFileAsync("cut_time_calibration.json", ct);
        if (string.IsNullOrWhiteSpace(content)) return null;
        var cal = FinestSteelCalculator.Infrastructure.Services.CutTimeModel.Parse(content);
        // 2.7.16: kohalik BySofti PAR-vahemälu (bysoft_par_cache_path või ConfigData\bysoft_par.json); puuduv või vigane fail →
        // Par = null (PAR-allikas ei kehti), põhjus LastBySoftParError-is. Kalibreerimistabel laetakse ikka.
        cal.Par = await LoadBySoftParAsync(ct);
        return cal;
    }

    public const string CutTimeCalibrationFileName = "cut_time_calibration.json";
    public const string BySoftParFileName = "bysoft_par.json";

    /// <summary>Viimase PAR-vahemälu laadimise viga (tühi = korras või faili pole).</summary>
    public string LastBySoftParError { get; private set; } = string.Empty;

    /// <summary>PAR-vahemälu tee: settings.json "bysoft_par_cache_path" (suhteline tee ConfigData suhtes) või ConfigData\bysoft_par.json.</summary>
    public async Task<string> BySoftParPathAsync(CancellationToken ct = default)
    {
        string configured = string.Empty;
        try
        {
            if (await LoadDictAsync("settings.json", ct) is { } raw)
                configured = S(raw, "bysoft_par_cache_path", "").Trim();
        }
        catch (InvalidOperationException) { /* vigane settings.json: vaiketee */ }
        return ResolveBySoftParPath(configured);
    }

    private string ResolveBySoftParPath(string configured)
    {
        if (string.IsNullOrWhiteSpace(configured)) return Path.Combine(_configDir, BySoftParFileName);
        string p = Environment.ExpandEnvironmentVariables(configured.Trim());
        return Path.IsPathRooted(p) ? p : Path.Combine(_configDir, p);
    }

    /// <summary>BySofti PAR-vahemälu (tools\BySoftParCache / Seadete „Loe PAR-id”); null, kui faili pole või see on vigane
    /// (põhjus <see cref="LastBySoftParError"/>).</summary>
    public async Task<BySoftParTable?> LoadBySoftParAsync(CancellationToken ct = default)
    {
        LastBySoftParError = string.Empty;
        string path = await BySoftParPathAsync(ct);
        if (!File.Exists(path)) return null;
        try
        {
            return BySoftParJson.Parse(await File.ReadAllTextAsync(path, ct));
        }
        catch (Exception ex) when (ex is JsonException or IOException or InvalidDataException or UnauthorizedAccessException
                                   or NotSupportedException or InvalidOperationException)
        {
            LastBySoftParError = $"{Path.GetFileName(path)} on vigane: {ex.Message}";
            return null;
        }
    }

    /// <summary>Kirjutab PAR-vahemälu atomaarselt (read ja reeglid kanoonilises järjekorras); vana fail jääb varukoopiaks
    /// &lt;fail&gt;.backup_&lt;aeg&gt;. Kutsuja tabelit ei muudeta (ainult Fingerprint), seega võib see olla ka arvutuses kasutusel.</summary>
    public async Task SaveBySoftParAsync(BySoftParTable table, CancellationToken ct = default)
    {
        string path = await BySoftParPathAsync(ct);
        var rows = table.Rows.ToList();
        rows.Sort(BySoftParRow.Compare);
        var rules = table.Rules.ToList();
        rules.Sort(BySoftRuleRow.Compare);
        var copy = new BySoftParTable
        {
            SchemaVersion = table.SchemaVersion, Generated = table.Generated, Sources = table.Sources.ToList(), Rows = rows, Rules = rules,
        };
        table.Fingerprint = copy.ComputeFingerprint();
        await SharedConfiguration.SaveAsync(_configDir, Path.GetFileName(path), BySoftParJson.Serialize(copy), ct);
        ConfigFileExchange.ReplaceFile(path, BySoftParJson.Serialize(copy));
    }

    /// <summary>
    /// Kirjutab cut_time_calibration.json-i mudelist (Seaded: kihtide v, t, disabled; PAR-mudel): failis olevad kirjed (masin ×
    /// perekond × gaas × paksus järgi) on aluseks, nii et võtmed, mida mudel ei tunne (fit_mdape_pct, bysoft_codes, …), ja
    /// tundmatud tipptaseme võtmed jäävad alles; muudetakse ainult väärtusi, mis erinevad. Kirjete järjekord = mudeli järjekord.
    /// Puuduva või vigase alusfaili korral kirjutatakse ka material_rules ja ülemine provenance mudelist.
    /// Atomaarne; vana fail jääb varukoopiaks cut_time_calibration.json.backup_&lt;aeg&gt;.
    /// </summary>
    public async Task SaveCutTimeCalibrationAsync(CutTimeCalibration cal, CancellationToken ct = default)
    {
        var path = Path.Combine(_configDir, CutTimeCalibrationFileName);
        System.Text.Json.Nodes.JsonObject root;
        string? existing = File.Exists(path) ? await File.ReadAllTextAsync(path, ct) : null;
        try
        {
            root = (string.IsNullOrWhiteSpace(existing) ? null : System.Text.Json.Nodes.JsonNode.Parse(existing) as System.Text.Json.Nodes.JsonObject)
                   ?? new System.Text.Json.Nodes.JsonObject { ["schema_version"] = 1 };
        }
        catch (JsonException)
        {
            root = new System.Text.Json.Nodes.JsonObject { ["schema_version"] = 1 }; // vigane fail asendatakse, varukoopia jääb
        }

        // Puuduv või vigane alusfail (või alus ilma nende võtmeteta): ülemine päritolu ja materjalireeglid tulevad mudelist.
        // Ilma material_rules-ita ei leiaks ResolveFamily pärast uuesti laadimist ühtegi perekonda ja kõik ajad oleksid reeglitest.
        // Olemasolevas failis jäävad need muutmata (Seaded neid ei muuda; failikuju ja tundmatud võtmed jäävad).
        if (root["provenance"] is not System.Text.Json.Nodes.JsonObject
            && (cal.Source.Length > 0 || cal.DateFrom.Length > 0 || cal.DateTo.Length > 0 || cal.Generated.Length > 0 || cal.ProgramsUsed > 0))
        {
            var prov = new System.Text.Json.Nodes.JsonObject();
            if (cal.Source.Length > 0) prov["source"] = cal.Source;
            prov["programs_used"] = cal.ProgramsUsed;
            if (cal.DateFrom.Length > 0) prov["date_from"] = cal.DateFrom;
            if (cal.DateTo.Length > 0) prov["date_to"] = cal.DateTo;
            if (cal.RecentFrom.Length > 0) prov["recent_from"] = cal.RecentFrom;
            if (cal.Generated.Length > 0) prov["generated"] = cal.Generated;
            root["provenance"] = prov;
        }
        if (root["material_rules"] is not System.Text.Json.Nodes.JsonArray && cal.MaterialRules.Count > 0)
        {
            var mr = new System.Text.Json.Nodes.JsonArray();
            foreach (var r in cal.MaterialRules)
            {
                var o = new System.Text.Json.Nodes.JsonObject { ["family"] = string.IsNullOrEmpty(r.Family) ? null : r.Family };
                if (!string.IsNullOrEmpty(r.MarkRegex)) o["mark_regex"] = r.MarkRegex;
                if (r.Groups.Count > 0) o["groups"] = new System.Text.Json.Nodes.JsonArray(r.Groups.Select(g => (System.Text.Json.Nodes.JsonNode?)g).ToArray());
                if (!string.IsNullOrEmpty(r.Note)) o["note"] = r.Note;
                mr.Add(o);
            }
            root["material_rules"] = mr;
        }

        string EntryKey(string m, string f, string g, double t) => $"{m.Trim().ToLowerInvariant()}|{f.Trim().ToLowerInvariant()}|{g.Trim().ToUpperInvariant()}|{Math.Round(t, 3).ToString(CultureInfo.InvariantCulture)}";
        var pool = new Dictionary<string, Queue<System.Text.Json.Nodes.JsonObject>>();
        if (root["entries"] is System.Text.Json.Nodes.JsonArray oldEntries)
            foreach (var o in oldEntries.OfType<System.Text.Json.Nodes.JsonObject>())
            {
                string key = EntryKey(NodeString(o["machine_id"]), NodeString(o["family"]), NodeString(o["gas"]), NodeNumber(o["thickness_mm"]) ?? 0);
                if (!pool.TryGetValue(key, out var q)) pool[key] = q = new Queue<System.Text.Json.Nodes.JsonObject>();
                q.Enqueue((System.Text.Json.Nodes.JsonObject)o.DeepClone());
            }
        var entries = new System.Text.Json.Nodes.JsonArray();
        foreach (var e in cal.Entries)
        {
            var o = pool.TryGetValue(EntryKey(e.MachineId, e.Family, e.Gas, e.ThicknessMm), out var q) && q.Count > 0
                ? q.Dequeue() : new System.Text.Json.Nodes.JsonObject();
            SetString(o, "machine_id", e.MachineId);
            SetString(o, "family", e.Family);
            SetString(o, "gas", e.Gas);
            SetNumber(o, "thickness_mm", e.ThicknessMm);
            SetNumber(o, "cut_speed_mm_min", e.CutSpeedMmMin);
            SetNumber(o, "pierce_time_s", e.PierceTimeSec);
            SetNumber(o, "part_time_s", e.PartTimeSec);
            SetNumber(o, "n", e.N);
            SetNumber(o, "n_recent", e.NRecent);
            if (e.DateFrom.Length > 0 || o.ContainsKey("date_from")) SetString(o, "date_from", e.DateFrom);
            if (e.DateTo.Length > 0 || o.ContainsKey("date_to")) SetString(o, "date_to", e.DateTo);
            SetNullableNumber(o, "holdout_mdape_pct", e.HoldoutMdapePct);
            SetNullableNumber(o, "holdout_within15_pct", e.HoldoutWithin15Pct);
            if (e.Disabled) o["disabled"] = true;
            else if (o.ContainsKey("disabled")) o["disabled"] = false;
            entries.Add(o);
        }
        root["entries"] = entries;

        // par_model: masina objekt failist on alus (tundmatud võtmed jäävad), mudelist puuduvad masinad eemaldatakse.
        if (cal.ParModel.Count > 0 || root.ContainsKey("par_model"))
        {
            var old = root["par_model"] as System.Text.Json.Nodes.JsonObject;
            var pm = new System.Text.Json.Nodes.JsonObject();
            foreach (var (id, p) in cal.ParModel)
            {
                var o = old?[id] is System.Text.Json.Nodes.JsonObject oo ? (System.Text.Json.Nodes.JsonObject)oo.DeepClone() : new System.Text.Json.Nodes.JsonObject();
                SetNumber(o, "k_v", p.KV); SetNumber(o, "a_corner", p.ACorner); SetNumber(o, "a_start", p.AStart);
                SetNumber(o, "c_pierce", p.CPierce); SetNumber(o, "c_contour", p.CContour); SetNumber(o, "c_part", p.CPart);
                pm[id] = o;
            }
            root["par_model"] = pm;
        }
        if (cal.SheetTimeS.Count > 0 || root.ContainsKey("sheet_time_s"))
        {
            var old = root["sheet_time_s"] as System.Text.Json.Nodes.JsonObject;
            var st = new System.Text.Json.Nodes.JsonObject();
            foreach (var (id, s) in cal.SheetTimeS)
            {
                st[id] = old?[id] is System.Text.Json.Nodes.JsonValue ov && NodeNumber(ov) == s ? ov.DeepClone() : System.Text.Json.Nodes.JsonValue.Create(s);
            }
            root["sheet_time_s"] = st;
        }
        if (cal.ParAccuracy.Count > 0 || root.ContainsKey("par_accuracy"))
        {
            var accPool = new Dictionary<string, Queue<System.Text.Json.Nodes.JsonObject>>();
            if (root["par_accuracy"] is System.Text.Json.Nodes.JsonArray oldAcc)
                foreach (var o in oldAcc.OfType<System.Text.Json.Nodes.JsonObject>())
                {
                    string key = EntryKey(NodeString(o["machine_id"]), NodeString(o["family"]), NodeString(o["gas"]), NodeNumber(o["thickness_mm"]) ?? 0);
                    if (!accPool.TryGetValue(key, out var q)) accPool[key] = q = new Queue<System.Text.Json.Nodes.JsonObject>();
                    q.Enqueue((System.Text.Json.Nodes.JsonObject)o.DeepClone());
                }
            var acc = new System.Text.Json.Nodes.JsonArray();
            foreach (var a in cal.ParAccuracy)
            {
                var o = accPool.TryGetValue(EntryKey(a.MachineId, a.Family, a.Gas, a.ThicknessMm), out var q) && q.Count > 0
                    ? q.Dequeue() : new System.Text.Json.Nodes.JsonObject();
                SetString(o, "machine_id", a.MachineId); SetString(o, "family", a.Family); SetString(o, "gas", a.Gas);
                SetNumber(o, "thickness_mm", a.ThicknessMm); SetNumber(o, "holdout_mdape_pct", a.HoldoutMdapePct); SetNumber(o, "n", a.N);
                acc.Add(o);
            }
            root["par_accuracy"] = acc;
        }
        if (cal.ProvenanceByMachine.Count > 0 || root.ContainsKey("provenance_by_machine"))
        {
            var old = root["provenance_by_machine"] as System.Text.Json.Nodes.JsonObject;
            var pbm = new System.Text.Json.Nodes.JsonObject();
            foreach (var (id, p) in cal.ProvenanceByMachine)
            {
                var o = old?[id] is System.Text.Json.Nodes.JsonObject oo ? (System.Text.Json.Nodes.JsonObject)oo.DeepClone() : new System.Text.Json.Nodes.JsonObject();
                SetString(o, "source", p.Source); SetString(o, "date_from", p.DateFrom); SetString(o, "date_to", p.DateTo);
                SetNumber(o, "programs_used", p.ProgramsUsed); SetString(o, "generated", p.Generated);
                if (p.HoldoutPooled.Count > 0 || o.ContainsKey("holdout_pooled"))
                {
                    var hp = o["holdout_pooled"] as System.Text.Json.Nodes.JsonObject ?? new System.Text.Json.Nodes.JsonObject();
                    foreach (var (k, v) in p.HoldoutPooled) SetNumber(hp, k, v);
                    o["holdout_pooled"] = hp;
                }
                pbm[id] = o;
            }
            root["provenance_by_machine"] = pbm;
        }

        string json = root.ToJsonString(_exchangeOptions) + "\n";
        await SharedConfiguration.SaveAsync(_configDir, Path.GetFileName(path), json, ct);
        ConfigFileExchange.ReplaceFile(path, json);
        cal.Fingerprint = FinestSteelCalculator.Infrastructure.Services.CutTimeModel.Parse(json).Fingerprint;
    }

    // ── Abimeetodid (2.7.16 seaded ja kalibreerimistabel) ─────────────────────
    /// <summary>settings.json objekt { masin: ["ltt", …] } → sõnastik (id tõstutundetult); vigane kuju = tühi (validaator hoiatab).</summary>
    private static Dictionary<string, List<string>> SourceOrderMap(Dictionary<string, JsonElement> d, string key)
    {
        var map = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        if (!d.TryGetValue(key, out var v) || v.ValueKind != JsonValueKind.Object) return map;
        foreach (var m in v.EnumerateObject())
        {
            if (m.Value.ValueKind != JsonValueKind.Array || m.Name.Trim().Length == 0) continue;
            map[m.Name.Trim()] = m.Value.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String)
                .Select(x => (x.GetString() ?? string.Empty).Trim()).Where(x => x.Length > 0).ToList();
        }
        return map;
    }

    /// <summary>settings.json objekt { masin: "tee" } → sõnastik (id tõstutundetult); mittetekstid jäetakse vahele.</summary>
    private static Dictionary<string, string> StringMap(Dictionary<string, JsonElement> d, string key)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!d.TryGetValue(key, out var v) || v.ValueKind != JsonValueKind.Object) return map;
        foreach (var m in v.EnumerateObject())
            if (m.Value.ValueKind == JsonValueKind.String && m.Name.Trim().Length > 0)
                map[m.Name.Trim()] = m.Value.GetString() ?? string.Empty;
        return map;
    }

    private static string NodeString(System.Text.Json.Nodes.JsonNode? n)
        => n is System.Text.Json.Nodes.JsonValue v && v.TryGetValue<string>(out var s) ? s : string.Empty;

    private static double? NodeNumber(System.Text.Json.Nodes.JsonNode? n)
        => n is System.Text.Json.Nodes.JsonValue v && v.GetValueKind() == JsonValueKind.Number && v.TryGetValue<double>(out var d) ? d : null;

    private static void SetString(System.Text.Json.Nodes.JsonObject o, string key, string value)
    {
        if (o.ContainsKey(key) && NodeString(o[key]) == value && o[key]?.GetValueKind() == JsonValueKind.String) return;
        o[key] = value;
    }

    /// <summary>Arv muudetakse ainult siis, kui väärtus erineb (failikuju, nt 2.0, jääb muutmata).</summary>
    private static void SetNumber(System.Text.Json.Nodes.JsonObject o, string key, double value)
    {
        if (NodeNumber(o[key]) is { } cur && cur == value) return;
        o[key] = value == Math.Floor(value) && Math.Abs(value) < 1e15 ? System.Text.Json.Nodes.JsonValue.Create((long)value) : System.Text.Json.Nodes.JsonValue.Create(value);
    }

    private static void SetNullableNumber(System.Text.Json.Nodes.JsonObject o, string key, double? value)
    {
        if (value is { } v) SetNumber(o, key, v);
        else if (o.ContainsKey(key) && o[key] != null) o[key] = null;
    }

    private static string GetDefaultNestingProfilesJson()
    {
        return """
[
  {
    "id": "fast",
    "name": "Fast",
    "description": "Kiire nesting: vähem katseid, sobib kiireks pakkumiseks.",
    "settings": {
      "smart_nesting": true,
      "smart_time_budget_s": 1.0,
      "prefer_fewer_sheets": true,
      "try_all_rotations": false
    }
  },
  {
    "id": "balanced",
    "name": "Balanced",
    "description": "Tasakaalus: hea kasutus ja mõistlik kiirus.",
    "settings": {
      "smart_nesting": true,
      "smart_time_budget_s": 2.5,
      "prefer_fewer_sheets": true,
      "try_all_rotations": true
    }
  },
  {
    "id": "max_yield",
    "name": "Max Yield",
    "description": "Maksimaalne kasutus: rohkem strateegiaid ja tugevam täitmine.",
    "settings": {
      "smart_nesting": true,
      "smart_time_budget_s": 8.0,
      "prefer_fewer_sheets": true,
      "try_all_rotations": true
    }
  }
]
""";
    }

    // ─── JSON helpers ─────────────────────────────────────────────────────────
    private async Task ValidateJsonFileAsync(string fileName, bool required, CancellationToken ct)
    {
        var path = Path.Combine(_configDir, fileName);
        if (!File.Exists(path))
        {
            if (required)
                throw new FileNotFoundException($"Konfiguratsioonifail puudub: {fileName}", path);
            return;
        }

        try
        {
            var content = await File.ReadAllTextAsync(path, ct);
            if (string.IsNullOrWhiteSpace(content))
                return;
            JsonDocument.Parse(content);
        }
        catch (JsonException ex)
        {
            if (string.Equals(fileName, "nesting_profiles.json", StringComparison.OrdinalIgnoreCase))
            {
                await File.WriteAllTextAsync(path, GetDefaultNestingProfilesJson(), ct);
                return;
            }

            throw new InvalidOperationException($"JSON viga failis '{fileName}': {ex.Message}", ex);
        }
    }

    private async Task<Dictionary<string, JsonElement>?> LoadDictAsync(string fileName, CancellationToken ct)
    {
        var content = await ReadJsonFileAsync(fileName, ct);
        if (string.IsNullOrWhiteSpace(content)) return null;
        return DeserializeWithFileInfo<Dictionary<string, JsonElement>>(content, fileName);
    }

    private async Task<List<Dictionary<string, JsonElement>>?> LoadListAsync(string fileName, CancellationToken ct)
    {
        var content = await ReadJsonFileAsync(fileName, ct);
        if (string.IsNullOrWhiteSpace(content)) return null;
        return DeserializeWithFileInfo<List<Dictionary<string, JsonElement>>>(content, fileName);
    }

    private async Task<Dictionary<string, Dictionary<string, JsonElement>>?> LoadNestedDictAsync(string fileName, CancellationToken ct)
    {
        var content = await ReadJsonFileAsync(fileName, ct);
        if (string.IsNullOrWhiteSpace(content)) return null;
        return DeserializeWithFileInfo<Dictionary<string, Dictionary<string, JsonElement>>>(content, fileName);
    }

    private async Task<string?> ReadJsonFileAsync(string fileName, CancellationToken ct)
    {
        var path = Path.Combine(_configDir, fileName);
        if (!File.Exists(path))
            return null;

        try
        {
            return await File.ReadAllTextAsync(path, ct);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException($"Konfiguratsioonifaili '{fileName}' lugemine ebaõnnestus: {ex.Message}", ex);
        }
    }

    private static T DeserializeWithFileInfo<T>(string json, string fileName)
    {
        try
        {
            return JsonSerializer.Deserialize<T>(json)
                ?? throw new InvalidOperationException($"Konfiguratsioonifail '{fileName}' on tühi või vigane.");
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException($"JSON viga failis '{fileName}': {ex.Message}", ex);
        }
    }

    private static string S(Dictionary<string, JsonElement> d, string k, string def)
    {
        if (!d.TryGetValue(k, out var v)) return def;
        return v.ValueKind switch
        {
            JsonValueKind.String => v.GetString() ?? def,
            JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => v.ToString(),
            _ => def
        };
    }

    private static double D(Dictionary<string, JsonElement> d, string k, double def)
        => N(d, k) ?? def;

    /// <summary>Kiri v2: jäägi miinimum laius 0…5000 mm; NaN/∞ → vaikimisi 300.</summary>
    internal static double NormalizeMinRemnantMm(double mm)
        => double.IsFinite(mm) ? Math.Clamp(mm, 0, 5000) : SheetConsumption.DefaultMinRemnantMm;

    private static double? N(Dictionary<string, JsonElement> d, string k)
    {
        if (!d.TryGetValue(k, out var v)) return null;
        return v.ValueKind switch
        {
            JsonValueKind.Number when v.TryGetDouble(out var r) => r,
            JsonValueKind.String when double.TryParse(v.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var r) => r,
            _ => null
        };
    }

    private static int I(Dictionary<string, JsonElement> d, string k, int def)
    {
        if (!d.TryGetValue(k, out var v)) return def;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i)) return i;
        return v.ValueKind == JsonValueKind.String && int.TryParse(v.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out i)
            ? i
            : def;
    }

    /// <summary>Tekstivõti ainult siis, kui see on failis tekst (arv, tõeväärtus, massiiv, null = puudub → null).</summary>
    private static string? Text(Dictionary<string, JsonElement> d, string k)
        => d.TryGetValue(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    /// <summary>Täisarv leebelt: arv (ka 2048.0, 1e3, 2.4 → 2) või tekst-arv; int piiridest väljas väärtus surutakse piiridesse
    /// (ületäitumist ei teki), muu tüüp või mitte-arv = <paramref name="def"/>.</summary>
    private static int Whole(Dictionary<string, JsonElement> d, string k, int def)
    {
        if (N(d, k) is not { } v || double.IsNaN(v)) return def;
        return v >= int.MaxValue ? int.MaxValue : v <= int.MinValue ? int.MinValue : (int)Math.Round(v, MidpointRounding.AwayFromZero);
    }

    private static bool B(Dictionary<string, JsonElement> d, string k, bool def)
    {
        if (!d.TryGetValue(k, out var v)) return def;
        return v.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.String when bool.TryParse(v.GetString(), out var parsed) => parsed,
            JsonValueKind.Number when v.TryGetInt32(out var number) => number != 0,
            _ => def
        };
    }

    // ─── TruTops LTT lõikeparameetrid ─────────────────────────────────────────
    public const string CuttingParametersFileName = "cutting_parameters.json";

    /// <summary>
    /// LTT tabel ConfigData/cutting_parameters.json-ist (kompaktne: veerunimed, laiused, read toortekstina; tüübitud
    /// read ehitatakse laadimisel). null, kui faili pole või see on vigane/tühi — vigane fail ei peata rakendust,
    /// põhjus logitakse kutsuja poolt (<see cref="LastCuttingParametersError"/>).
    /// </summary>
    public async Task<CuttingParameterTable?> LoadCuttingParametersAsync(CancellationToken ct = default)
    {
        LastCuttingParametersError = string.Empty;
        var path = Path.Combine(_configDir, CuttingParametersFileName);
        // 2.7.16: kohalik LST-tabel (ltt_lst.json, masinad ltt_table_source "lst") laetakse rpt-tabeli kõrvale (table.Lst).
        // LST-faili viga ei võta rpt-tabelit ära: põhjus lisatakse LastCuttingParametersError-isse.
        var lst = await LoadLstTableAsync(ct);
        if (!File.Exists(path))
            return lst == null ? null : new CuttingParameterTable { Lst = lst };
        try
        {
            await using var stream = File.OpenRead(path);
            var store = await JsonSerializer.DeserializeAsync<CuttingParameterStore>(stream, _storeOptions, ct);
            var table = BuildTable(store, out var error);
            if (table == null)
            {
                LastCuttingParametersError = JoinLttError(CuttingParametersFileName + ": " + error, LastCuttingParametersError);
                return lst == null ? null : new CuttingParameterTable { Lst = lst };
            }
            table.Lst = lst;
            return table;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            LastCuttingParametersError = JoinLttError($"cutting_parameters.json on vigane: {ex.Message}", LastCuttingParametersError);
            return lst == null ? null : new CuttingParameterTable { Lst = lst };
        }
    }

    /// <summary>Kohaliku LST-tabeli fail (tools\LttFromLst, .gitignore-is); sama salvestusvorm kui cutting_parameters.json.</summary>
    public const string LstCuttingParametersFileName = "ltt_lst.json";

    /// <summary>ltt_lst.json sama BuildTable teega; null, kui faili pole või see on vigane (põhjus LastCuttingParametersError-isse).</summary>
    private async Task<CuttingParameterTable?> LoadLstTableAsync(CancellationToken ct)
    {
        var path = Path.Combine(_configDir, LstCuttingParametersFileName);
        if (!File.Exists(path)) return null;
        try
        {
            await using var stream = File.OpenRead(path);
            var store = await JsonSerializer.DeserializeAsync<CuttingParameterStore>(stream, _storeOptions, ct);
            var table = BuildTable(store, out var error);
            if (table == null) LastCuttingParametersError = JoinLttError(LastCuttingParametersError, LstCuttingParametersFileName + ": " + error);
            return table;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            LastCuttingParametersError = JoinLttError(LastCuttingParametersError, $"{LstCuttingParametersFileName} on vigane: {ex.Message}");
            return null;
        }
    }

    private static string JoinLttError(string a, string b) => a.Length == 0 ? b : b.Length == 0 ? a : a + "; " + b;

    /// <summary>Hoidla kirjest tabel (tüübitud read, sõrmejälg); null + põhjus, kui veerud või read puuduvad.</summary>
    private static CuttingParameterTable? BuildTable(CuttingParameterStore? store, out string error)
    {
        error = string.Empty;
        if (store?.Columns == null || store.Columns.Length == 0 || store.Rows == null)
        {
            error = "veerud või read puuduvad";
            return null;
        }
        var table = new CuttingParameterTable
        {
            ColumnNames = store.Columns,
            ColumnWidths = store.Widths ?? Array.Empty<int>(),
            SourceFile = store.Provenance?.SourceFile ?? string.Empty,
            SourceBytes = store.Provenance?.SourceBytes ?? 0,
            ImportedAt = store.Provenance?.Imported ?? string.Empty,
        };
        int cols = store.Columns.Length;
        var rows = new List<string[]>(store.Rows.Length);
        foreach (var r in store.Rows)
        {
            if (r == null) continue;
            var raw = new string[cols];
            for (int c = 0; c < cols; c++) raw[c] = c < r.Length ? r[c] ?? string.Empty : string.Empty;
            rows.Add(raw);
        }
        table.RebuildRows(rows);
        table.Fingerprint = table.ComputeFingerprint();
        return table;
    }

    /// <summary>
    /// Serverist saadud lõikeparameetrite faili kontroll enne kohaliku tabeli asendamist: sama parser kui
    /// <see cref="LoadCuttingParametersAsync"/> ja samad nõuded kui käsitsi impordil (vähemalt üks andmerida,
    /// <see cref="CuttingParameterTable.RequiredColumns"/> olemas). Vigane fail → InvalidDataException põhjusega.
    /// </summary>
    public static CuttingParameterTable ValidateServerCuttingParameters(byte[] bytes)
    {
        CuttingParameterTable? table;
        string error;
        try
        {
            table = BuildTable(JsonSerializer.Deserialize<CuttingParameterStore>(bytes, _storeOptions), out error);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("Serveri lõikeparameetrite fail on vigane: " + ex.Message, ex);
        }
        if (table == null) throw new InvalidDataException("Serveri lõikeparameetrite fail on vigane: " + error);
        if (table.RowCount == 0) throw new InvalidDataException("Serveri lõikeparameetrite failis ei ole ühtegi andmerida.");
        var missing = CuttingParameterTable.RequiredColumns.Where(c => table.ColumnIndex(c) < 0).ToList();
        if (missing.Count > 0)
            throw new InvalidDataException("Serveri lõikeparameetrite failis puuduvad lõikeaja jaoks vajalikud veerud: " + string.Join(", ", missing));
        return table;
    }

    /// <summary>Viimase laadimise viga (tühi = korras või fail puudub).</summary>
    public string LastCuttingParametersError { get; private set; } = string.Empty;

    public async Task SaveCuttingParametersAsync(CuttingParameterTable table, CancellationToken ct = default)
    {
        if (_server != null)
            throw new InvalidOperationException("Ühise serveri korral uuenda lõikeparameetreid serveris, seejärel värskenda klienti.");
        Directory.CreateDirectory(_configDir);
        var path = Path.Combine(_configDir, CuttingParametersFileName);
        var tmp = path + ".tmp";
        var store = new CuttingParameterStore
        {
            SchemaVersion = 1,
            Provenance = new CuttingParameterProvenance
            {
                SourceFile = table.SourceFile,
                SourceBytes = table.SourceBytes,
                Imported = table.ImportedAt,
                RowCount = table.RowCount,
                Fingerprint = table.Fingerprint,
            },
            Columns = table.ColumnNames,
            Widths = table.ColumnWidths,
            Rows = table.Rows.Select(r => r.Raw).ToArray(),
        };
        await using (var stream = File.Create(tmp))
            await JsonSerializer.SerializeAsync(stream, store, _storeOptions, ct);
        File.Move(tmp, path, overwrite: true);
    }

    // ─── Kliendid ──────────────────────────────────────────────────────────
    public const string ClientsFileName = "clients.json";

    /// <summary>Kohalik nimekiri clients.json-ist; puuduv või tühi fail = tühi nimekiri. Vigane fail viskab (faili nimega),
    /// mitte ei paista tühja nimekirjana, sest järgmine salvestus kirjutaks siis kõik kliendid üle.</summary>
    public async Task<IReadOnlyList<ClientConfig>> LoadClientsAsync(CancellationToken ct = default)
    {
        if (_server != null) return await _server.LoadClientsAsync(ct);
        var content = await ReadJsonFileAsync(ClientsFileName, ct);
        if (string.IsNullOrWhiteSpace(content)) return Array.Empty<ClientConfig>();
        return DeserializeWithFileInfo<List<ClientConfig>>(content, ClientsFileName);
    }

    /// <summary>Salvestab atomaarselt (tmp + Move). Olemasolevat vigast/poolikut faili üle ei kirjutata, et kliendid ei kaoks;
    /// muutunud sisu korral jääb eelmisest failist varukoopia clients.json.backup_{aeg} (viimased 10 hoitakse alles).</summary>
    public async Task SaveClientsAsync(IReadOnlyList<ClientConfig> clients, CancellationToken ct = default)
    {
        if (_server != null) { await _server.SaveClientsAsync(clients, ct); return; }
        Directory.CreateDirectory(_configDir);
        var path = Path.Combine(_configDir, ClientsFileName);
        var json = JsonSerializer.Serialize(clients, _jo);
        var existing = await ReadJsonFileAsync(ClientsFileName, ct);
        if (!string.IsNullOrWhiteSpace(existing))
        {
            if (existing == json) return;
            try { DeserializeWithFileInfo<List<ClientConfig>>(existing, ClientsFileName); }
            catch (InvalidOperationException ex)
            {
                throw new InvalidOperationException(
                    $"Olemasolev {ClientsFileName} on vigane ja seda ei kirjutata üle, et kliendid ei kaoks. Paranda või eemalda fail: {path}. {ex.Message}", ex);
            }
            File.Copy(path, path + ".backup_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"), overwrite: true);
            foreach (var old in Directory.GetFiles(_configDir, ClientsFileName + ".backup_*").OrderByDescending(f => f, StringComparer.Ordinal).Skip(10))
                try { File.Delete(old); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* vana varukoopia jääb alles (nt kirjutuskaitstud), salvestus jätkub */ }
        }
        var tmp = path + ".tmp";
        await File.WriteAllTextAsync(tmp, json, ct);
        File.Move(tmp, path, overwrite: true);
    }

    /// <summary>Viimase serverist sünkroonimise tulemus logimiseks (tühi = kohalik režiim või viga viskas).</summary>
    public string LastCuttingParametersSyncMessage { get; private set; } = string.Empty;

    /// <summary>
    /// Toob ühise LTT tabeli serverist ja võtab selle kohalikult kasutusele (<see cref="ApplyServerCuttingParametersAsync"/>).
    /// Serveris puuduv fail (404) ei ole viga: kohalik tabel jääb kasutusele; ühenduse viga ja vigane fail viskavad ja
    /// eelmine kontrollitud fail jääb alles. Tagastab false, kui polnud midagi sünkida (server puudub või 404).
    /// </summary>
    public async Task<bool> SyncCuttingParametersAsync(CancellationToken ct = default)
    {
        LastCuttingParametersSyncMessage = string.Empty;
        if (_server == null) return false;
        var bytes = await _server.GetCuttingParametersAsync(ct);
        if (bytes == null)
        {
            LastCuttingParametersSyncMessage = "Serveris pole veel lõikeparameetreid; kohalik tabel jääb kasutusele.";
            return false;
        }
        await ApplyServerCuttingParametersAsync(bytes, ct);
        return true;
    }

    /// <summary>
    /// Serverist saadud faili kasutuselevõtt: fail peab läbima <see cref="ValidateServerCuttingParameters"/>; kohalikuga sama
    /// (samad baidid või sama sõrmejälg) faili ei kirjutata; erinevuse korral jääb kohalikust failist varukoopia
    /// cutting_parameters.json.backup_{aeg} (sama muster kui masinate impordil) ja uus fail kirjutatakse atomaarselt.
    /// </summary>
    public async Task ApplyServerCuttingParametersAsync(byte[] bytes, CancellationToken ct = default)
    {
        var path = Path.Combine(_configDir, CuttingParametersFileName);
        var local = File.Exists(path) ? await File.ReadAllBytesAsync(path, ct) : null;
        if (local != null && local.AsSpan().SequenceEqual(bytes))
        {
            LastCuttingParametersSyncMessage = "Serveri lõikeparameetrid on kohalikuga samad; faili ei kirjutatud.";
            return;
        }
        // Parsimine (22 000 rida ~1 s) käib taustalõimes, et kutsuja UI-lõim ei seisaks.
        var (table, sameContent) = await Task.Run(() =>
        {
            var server = ValidateServerCuttingParameters(bytes);
            CuttingParameterTable? current = null;
            if (local != null)
                try { current = BuildTable(JsonSerializer.Deserialize<CuttingParameterStore>(local, _storeOptions), out _); }
                catch (JsonException) { /* vigane kohalik fail asendatakse, varukoopia jääb */ }
            return (server, current != null && current.Fingerprint == server.Fingerprint);
        }, ct);
        if (sameContent)
        {
            LastCuttingParametersSyncMessage = $"Serveri lõikeparameetrid on kohalikuga sama sisuga (sõrmejälg {table.Fingerprint}); faili ei kirjutatud.";
            return;
        }
        Directory.CreateDirectory(_configDir);
        string backup = string.Empty;
        if (local != null)
        {
            backup = path + ".backup_" + DateTime.Now.ToString("yyyyMMdd_HHmmss");
            File.Copy(path, backup, overwrite: true);
        }
        var temp = path + ".server.tmp";
        await File.WriteAllBytesAsync(temp, bytes, ct);
        File.Move(temp, path, true);
        LastCuttingParametersSyncMessage = $"Serveri lõikeparameetrid võetud kasutusele: {table.RowCount} rida, sõrmejälg {table.Fingerprint}"
            + (backup.Length > 0 ? $"; eelmine tabel varundatud: {Path.GetFileName(backup)}" : "");
    }

    // ─── TruTops reeglistikud (trutops_rules.json) ────────────────────────────
    public const string TruTopsRulesFileName = "trutops_rules.json";
    public string LastTruTopsRulesError { get; private set; } = string.Empty;

    /// <summary>
    /// Reeglistikud ConfigData/trutops_rules.json-ist (tools/trutops_rules_export.py väljund: schema, source, rules, lttRules,
    /// machines). Valikuline: puuduv fail → null ilma veata; vigane fail → null + <see cref="LastTruTopsRulesError"/>,
    /// rakendus jätkab varureegliga 5×t / 15×t.
    /// </summary>
    public async Task<TruTopsRules?> LoadTruTopsRulesAsync(CancellationToken ct = default)
    {
        LastTruTopsRulesError = string.Empty;
        var path = Path.Combine(_configDir, TruTopsRulesFileName);
        if (!File.Exists(path)) return null;
        try
        {
            await using var stream = File.OpenRead(path);
            var rules = await JsonSerializer.DeserializeAsync<TruTopsRules>(stream, _rulesOptions, ct);
            if (rules == null || rules.Rules == null || rules.Rules.Count == 0 || rules.LttRules == null || rules.LttRules.Count == 0)
            {
                LastTruTopsRulesError = TruTopsRulesFileName + ": reeglid (rules) või seosed (lttRules) puuduvad";
                return null;
            }
            rules.Normalize();
            return rules;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            LastTruTopsRulesError = $"{TruTopsRulesFileName} on vigane: {ex.Message}";
            return null;
        }
    }

    /// <summary>Reeglistikufaili kirjutamine (testid, tööriistad): camelCase võtmed nagu ekspordiskriptil.</summary>
    public static string SerializeTruTopsRules(TruTopsRules rules) => JsonSerializer.Serialize(rules, _rulesOptions);

    private static readonly JsonSerializerOptions _rulesOptions = new()
    {
        WriteIndented = false,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowReadingFromString,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static readonly JsonSerializerOptions _storeOptions = new()
    {
        WriteIndented = false,
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private sealed class CuttingParameterStore
    {
        public int SchemaVersion { get; set; } = 1;
        public CuttingParameterProvenance? Provenance { get; set; }
        public string[]? Columns { get; set; }
        public int[]? Widths { get; set; }
        public string?[]?[]? Rows { get; set; }
    }

    private sealed class CuttingParameterProvenance
    {
        public string SourceFile { get; set; } = string.Empty;
        public long SourceBytes { get; set; }
        public string Imported { get; set; } = string.Empty;
        public int RowCount { get; set; }
        public string Fingerprint { get; set; } = string.Empty;
    }
}
