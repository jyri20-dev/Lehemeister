namespace FinestSteelCalculator.Core.Models;

public class AppSettings
{
    public List<CutTimeAdjustment> CutTimeAdjustments { get; set; } = new();

    public bool ShowMaterialTemperFilter { get; set; } = false;

    public string Theme { get; set; } = "light";
    /// <summary>2.7.32 (Jüri 27.10): DXF korrastaja (DxfSorter.App.exe) asukoht päise nupu „DXF korrastaja” jaoks; tühi = otsitakse ise
    /// (rakenduse kõrval, DXF_korrastaja repo väljundist) ja küsitakse esimesel korral.</summary>
    public string KorrastajaExePath { get; set; } = string.Empty;
    public int UiFontSize { get; set; } = 16;
    public string Language { get; set; } = "et";
    /// <summary>Jüri 08.11 (kiri v2): vasaku detailide nimekirja vaade – <see cref="PartsListViews.Hybrid"/> (vaikimisi: partiid pingi ja
    /// materjali päistena, detailid nende all) või <see cref="PartsListViews.TruTops"/> (üks nimekiri, igal real pink ja materjal).
    /// settings.json "parts_list_view".</summary>
    public string PartsListView { get; set; } = PartsListViews.Hybrid;

    // Customer-facing report identity. The application brand never appears in printed PDF reports.
    public string CompanyName { get; set; } = string.Empty;
    public string CompanyRegistryCode { get; set; } = string.Empty;
    public string CompanyVatCode { get; set; } = string.Empty;
    public string CompanyAddress { get; set; } = string.Empty;
    public string CompanyEmail { get; set; } = string.Empty;
    public string CompanyPhone { get; set; } = string.Empty;
    public string CompanyLogoPath { get; set; } = string.Empty;

    // Hinnakujundus
    public double MarginPct { get; set; } = 27.0;
    public double OverheadPct { get; set; } = 16.0;
    public double MinPartPrice { get; set; } = 0.0;
    public double RemnantCostFactor { get; set; } = 0.01;
    /// <summary>Kas kalkulatsiooni lehel näidatakse hinda (ühikuhind/summa veerud, hinnajaotuse paneel).
    /// Vaikimisi peidetud; kogused/ajad/kaalud jäävad alati nähtavaks. Vahetatakse Masinate lehelt.</summary>
    public bool ShowPricing { get; set; } = false;
    public bool SkipFinalCheckPrompt { get; set; } = false;
    /// <summary>Kas Nesting lehel näidatakse nuppu "Impordi CAD" (otseimport nestingusse, mööda kalkulatsiooni
    /// lehest). Peidetud vaikimisi, et vältida topelt importi; lülitatakse sisse Masinate lehelt.</summary>
    public bool ShowNestCadImport { get; set; } = false;

    // Monitor-eksport (Table p. 1 leht — Nesting "XLSX" nupp ja Kalkulatsiooni Excel)
    /// <summary>Veerg H igal Monitor-ekspordi detailireal (nt kliendi/ettevõtte nimi). Tühi = veergu ei kirjutata.
    /// Veerg G on detaili kogus (TruTopsi näidises G = 5 = kogus), seega seda eraldi ei seadistata — vt MonitorSheetWriter.</summary>
    public string MonitorCompanyName { get; set; } = "";

    // Nesting
    public double MinPartSpacing { get; set; } = 5.0;
    /// <summary>2.7.28 (Jüri 13.10): TwinLine (ühislõige) kiire laius, mm (settings.json "twinline_beam_mm", vaikimisi 0,125, vahemik 0–2).
    /// Kui nestingu lehel on TwinLine sisse lülitatud, on KAHE DETAILI VAHEL täpselt see vahe (tavaline detaili vahe reegel ei kehti).
    /// Lüliti välja korral ei mõjuta midagi. Detaili geomeetria, pind, hind ja lõikepikkus ei muutu.</summary>
    public double TwinLineBeamMm { get; set; } = FinestSteelCalculator.Core.Geometry.PartSpacingPolicy.DefaultTwinLineBeamMm;
    public double EdgeMarginThin { get; set; } = 5.0;
    public double EdgeMarginThick { get; set; } = 5.0;
    public bool AllowRotation { get; set; } = true;
    public bool UseHoleNesting { get; set; } = true;
    public bool TrueShapeNesting { get; set; } = true;
    public string NestingProfile { get; set; } = "balanced";
    public int RotationStepDeg { get; set; } = 90;   // 27.10 (Jüri): vaikimisi vaba 90°
    /// <summary>Automatic time: a material group ends after this long without a better layout (0 = off).</summary>
    public double NestPatienceSeconds { get; set; } = 10.0;
    /// <summary>Jüri 02.11: esimene nesting (nupp „Nesting”, automaatne nesting, partiid) – <see cref="NestFirstModes.Quick"/> (vaikimisi, ~10 s)
    /// või <see cref="NestFirstModes.Full"/> (täis otsing „Arvutusaja” järgi). settings.json "nest_first_mode".</summary>
    public string NestFirstMode { get; set; } = NestFirstModes.Quick;
    /// <summary>Kiri v2 (Jüri 08.11): jäägi miinimum laius mm (Seaded → Nesting ja eksport; settings.json "nest_min_remnant_mm", vaikimisi 300,
    /// vahemik 0–5000; 0 = iga jääk on kasutatav). Kitsam jääk ei ole kasutatav – see läheb materjali kulu ja praagi alla (statistika,
    /// lõuendi jääk, Kalkulatsiooni Exceli praak %).</summary>
    public double NestMinRemnantMm { get; set; } = FinestSteelCalculator.Core.Geometry.SheetConsumption.DefaultMinRemnantMm;

    // Masinad
    public double RapidSpeedMmMin { get; set; } = 30000.0;

    // TruTops LTT kontuuriklassid (× paksus): auk on Kleinkontur kuni k_KK × t, Mittelkontur kuni k_MK × t, muidu Großkontur
    public double LttKkFactor { get; set; } = 5.0;
    public double LttMkFactor { get; set; } = 15.0;

    /// <summary>Lõikeaja allikas (Seaded → Nesting ja eksport → Lõikeaja allikas; settings.json "cut_time_source"):
    /// CutTimeSources.Auto = TruTops LTT → BySofti kalibreering → tehnoloogiareeglid (senine); Ltt = ainult TruTops LTT
    /// („Calculaatori andmebaas”: rea puudumisel reeglid, kalibreeringut ei kasutata); Calibration = LTT vahele,
    /// lõikefailidest genereeritud kalibreering → reeglid. Tundmatu väärtus = Auto.</summary>
    public string CutTimeSource { get; set; } = CutTimeSources.Auto;

    // TruTops Calculate: operaatori kulu ja aktiivsusfaktori semantika (Seaded → Üldine ja hinnastamine)
    /// <summary>Operaatori tunnihind €/h (settings.json "operator_hourly_rate", vaikimisi 0 = TruTopsi TcStdSatz Bediener 0 €/h).
    /// Kulu rida „Operaator” = masinaaeg (h) × tunnihind × masina aktiivsusfaktor/100; 0 korral rida peidus.</summary>
    public double OperatorHourlyRate { get; set; } = 0.0;
    /// <summary>Kas masina aktiivsusfaktor skaleerib LTT lõikeaega (t / (faktor/100)); settings.json "activity_factor_scales_time",
    /// vaikimisi false. Sisse lülitada AINULT siis, kui TruTops Calculate seda tõesti teeb – 20 TB Works detaili kontroll näitas,
    /// et ei tee (STAR12 50 % → aeg = LTT aeg × 1,0); sisselülitatuna erinevad Monitori xlsx ajad TruTopsist ja eksport hoiatab.</summary>
    public bool ActivityFactorScalesTime { get; set; } = false;

    // Inimfaktor (masina käsitsemisajad, Core.Services.HumanFactor): kuhu see lisaks Nestingu statistikale ja hinnajaotusele jõuab
    /// <summary>Inimfaktor lisatakse Monitori xlsx aegadesse (settings.json "human_factor_in_monitor", vaikimisi false): iga detaili
    /// tüki ajale (veerg D) lisatakse tema osa lehe käsitsemisajast + detaili käsitsemine; C = D × kogus nagu enne. Sisselülitatuna
    /// ei võrdu xlsx ajad TruTopsiga ja eksport hoiatab. Väljas = xlsx muutumatu.</summary>
    public bool HumanFactorInMonitor { get; set; } = false;
    /// <summary>Inimfaktor näidatakse nestingu PDF-i kokkuvõttes eraldi reana ja töö koguaeg „Lõikeaeg + inimfaktor”
    /// (settings.json "human_factor_in_pdf", vaikimisi true). Kliendi-PDF (lõikeaeg peidetud) peidab selle koos lõikeajaga.</summary>
    public bool HumanFactorInPdf { get; set; } = true;

    // ── 2.7.16: lõikeaja allikad masina kaupa, BySofti PAR ja LST kaustad (Seaded → Lõikeaeg ja inimfaktor) ──
    /// <summary>Lõikeaja allikate järjekord masina kaupa (settings.json "cut_time_source_by_machine"): masina id → loend
    /// sõnedest <see cref="CutTimeSources.Ltt"/>, <see cref="CutTimeSources.Calibration"/>, <see cref="CutTimeSources.BySoftPar"/>,
    /// <see cref="CutTimeSources.Rules"/>; esimene kasutatav allikas võidab, „rules” on alati kaudselt viimane
    /// (<see cref="CutTimeSources.Order"/>). Masin, mida siin pole, kasutab 2.7.15 järjekorda ltt → calibration → rules.
    /// Tühi sõnastik (vaikimisi) = 2.7.15 käitumine. Kehtib ainult üldise allika „auto” korral.</summary>
    public Dictionary<string, List<string>> CutTimeSourceByMachine { get; set; } = new();
    /// <summary>Madala täpsuse lävi % (settings.json "low_accuracy_mdape_pct", vaikimisi 25 = 2.7.15): kalibreeringu või PAR-kihi
    /// kontrollvalimi mediaanviga üle selle → CalcResult.LowAccuracy.</summary>
    public double LowAccuracyMdapePct { get; set; } = 25.0;
    /// <summary>BySofti PAR-kaust masina kaupa (settings.json "bysoft_par_folders"; ainult lugemiseks, nupp „Loe PAR-id”).</summary>
    public Dictionary<string, string> BySoftParFolders { get; set; } = new();
    /// <summary>BySofti lõikereeglistike kaust (ByFiber_N2.box, ByFiber_O2.box; settings.json "bysoft_rule_folder").</summary>
    public string BySoftRuleFolder { get; set; } = string.Empty;
    /// <summary>PAR-vahemälu fail (settings.json "bysoft_par_cache_path"); tühi = ConfigData\bysoft_par.json.</summary>
    public string BySoftParCachePath { get; set; } = string.Empty;
    /// <summary>TRUMPFi LST-failide kaust masina kaupa (settings.json "lst_import_folders"; LTT import LST-failidest).</summary>
    public Dictionary<string, string> LstImportFolders { get; set; } = new();
    /// <summary>Töö koguaeg (masinaaeg + inimfaktor) hinda (settings.json "total_time_in_price", vaikimisi false = 2.7.15 hind).</summary>
    public bool TotalTimeInPrice { get; set; } = false;
    /// <summary>Konfiguratsiooni versioon, millele ConfigData on uuendatud (settings.json "config_version"; tühi = enne 2.7.16).</summary>
    public string ConfigVersion { get; set; } = string.Empty;

    // ── 2.7.17: jõudlus (Seaded → Jõudlus; arvutused ja piirid Core.Services.PerformanceSettings) ──
    /// <summary>Nesting-mootori mälupiiri režiim (settings.json "perf_nest_memory_mode"): "auto" (vaikimisi) = väiksem kahest:
    /// 50 % arvuti mälust või vaba mälu − 1 GB, mitte alla 512 MB; "percent" = <see cref="PerfNestMemoryPct"/> % arvuti mälust;
    /// "mb" = <see cref="PerfNestMemoryMb"/> MB. Piiri täitumisel peatatakse nesting selge teatega.</summary>
    /// <summary>Programmi ja tema arvutusabiprotsesside koondmälupiir GB-des, 0 = fikseeritud piirita (vaikimisi), muidu 1–256; rakendub käivitusel.</summary>
    public int PerfAppMemoryLimitGb { get; set; } = 0;
    public string PerfNestMemoryMode { get; set; } = "auto";
    /// <summary>Mälupiir protsentides arvuti mälust (settings.json "perf_nest_memory_pct", 10–90, vaikimisi 50).</summary>
    public int PerfNestMemoryPct { get; set; } = 50;
    /// <summary>Mälupiir megabaitides (settings.json "perf_nest_memory_mb", 512–262144, vaikimisi 4096).</summary>
    public int PerfNestMemoryMb { get; set; } = 4096;
    /// <summary>Nesting-mootori tuumade režiim (settings.json "perf_nest_cpu_mode"): "auto" (vaikimisi) = kõik loogilised tuumad
    /// miinus <see cref="PerfNestCpuReserve"/>; "count" = <see cref="PerfNestCpuCount"/> tuuma.</summary>
    public string PerfNestCpuMode { get; set; } = "auto";
    /// <summary>Loogiliste tuumade arv režiimis "count" (settings.json "perf_nest_cpu_count", 1–256, vaikimisi 4): mootor saab nii mitu
    /// madalaima numbriga loogilist tuuma (hüperlõimega protsessoril kaks ühe füüsilise tuuma kohta).</summary>
    public int PerfNestCpuCount { get; set; } = 4;
    /// <summary>Arvutile jäetavate tuumade arv režiimis "auto" (settings.json "perf_nest_cpu_reserve", 0–8, vaikimisi 1).</summary>
    public int PerfNestCpuReserve { get; set; } = 1;
    /// <summary>Nesting-mootori protsessi prioriteet (settings.json "perf_nest_priority"): "normal", "below_normal" (vaikimisi,
    /// arvuti jääb kasutatavaks) või "idle".</summary>
    public string PerfNestPriority { get; set; } = "below_normal";
    /// <summary>Akna joonistamise režiim (settings.json "perf_render_mode"): "auto" (vaikimisi, WPF otsustab), "hardware" või
    /// "software" (RenderOptions.ProcessRenderMode = SoftwareOnly). Rakendub järgmisel käivitusel.</summary>
    public string PerfRenderMode { get; set; } = "auto";
    /// <summary>Nestingu vahetulemuste ümberjoonistuste vähim vahe ms (settings.json "perf_redraw_min_interval_ms", 100–5000, vaikimisi 500).</summary>
    public int PerfRedrawMinIntervalMs { get; set; } = 500;
    /// <summary>Nestingu logi elumärgi vahe sekundites (settings.json "perf_log_heartbeat_s"; 0 = väljas, muidu 5–600, vaikimisi 10).</summary>
    public int PerfLogHeartbeatS { get; set; } = 10;
    /// <summary>Mitu ebaõnnestunud nestingu tõendikausta alles hoitakse (settings.json "perf_failed_runs_keep", 0–50, vaikimisi 5).</summary>
    public int PerfFailedRunsKeep { get; set; } = 5;

    /// <summary>Kõik settings.json võtmed laadimise seisuga (väärtused JsonElement-kloonid): eksport kirjutab ka võtmed,
    /// mida see mudel ei tunne (monitor_api_*, canvas_style, …), täpselt nii nagu need failis olid.</summary>
    public Dictionary<string, object> Raw { get; set; } = new();
}

/// <summary>Jüri 02.11: esimese nestingu viis (<see cref="AppSettings.NestFirstMode"/>): kiire (~10 s, vaikimisi) või täpne (täis otsing).
/// „Täpsem nesting” nupp teeb alati täpse.</summary>
public static class NestFirstModes
{
    public const string Quick = "quick";
    public const string Full = "full";

    /// <summary>Tundmatu või tühi väärtus = <see cref="Quick"/>.</summary>
    public static string Normalize(string? mode) => string.Equals(mode?.Trim(), Full, StringComparison.OrdinalIgnoreCase) ? Full : Quick;

    public static bool IsQuick(string? mode) => Normalize(mode) == Quick;
}

/// <summary>Jüri 08.11 (kiri v2): detailide nimekirja vaade (<see cref="AppSettings.PartsListView"/>, Seaded → Paigutused).</summary>
public static class PartsListViews
{
    /// <summary>Partiid (pink · materjal) nimekirja päistena, detailid nende all; päise nool peidab detailid.</summary>
    public const string Hybrid = "hybrid";
    /// <summary>Üks nimekiri nagu TruTopsi kalkulaatoris: igal real pink ja materjal.</summary>
    public const string TruTops = "trutops";

    /// <summary>Tundmatu või tühi väärtus = <see cref="Hybrid"/>.</summary>
    public static string Normalize(string? view) => string.Equals(view?.Trim(), TruTops, StringComparison.OrdinalIgnoreCase) ? TruTops : Hybrid;

    public static bool IsHybrid(string? view) => Normalize(view) == Hybrid;
}
