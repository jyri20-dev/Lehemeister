namespace FinestSteelCalculator.Core.Models;

public class MachineConfig
{
    public override string ToString() => Name;
    public string Id                   { get; set; } = string.Empty;
    public string Name                 { get; set; } = string.Empty;
    public bool   Visible              { get; set; } = true;
    public bool   Enabled              { get; set; } = true;
    public double BedWidthMm           { get; set; } = 3000;
    public double BedHeightMm          { get; set; } = 1500;
    public double PowerKw              { get; set; }
    public double HourlyRate           { get; set; }
    public double GasHourlyRate        { get; set; }
    public double ConsumablesHourlyRate{ get; set; }
    public double PierceTimeSec        { get; set; } = 0.5;
    public double SetupTimeMin         { get; set; } = 0.3;
    public double RapidSpeedMmMin      { get; set; } = 30000;
    public string Vendor               { get; set; } = string.Empty;
    public string VendorFamily         { get; set; } = string.Empty;
    /// <summary>Monitor ERP operatsiooni-/töökeskuse kood (machines.json "monitor_code"), mida Monitor-eksport
    /// kirjutab "Part group : {kood} / …" ja "20 / Operation: {kood}" ridadele. Tühi = <see cref="DefaultMonitorCode"/>
    /// nimest. Peab vastama täpselt Monitori koodile (nt STAR12), sest pistik loeb seda tekstina.</summary>
    public string MonitorCode          { get; set; } = string.Empty;
    /// <summary>Kõik machines.json kirje võtmed laadimise seisuga (väärtused JsonElement-kloonid), et salvestus ja eksport
    /// kannaksid kaasa ka võtmed, mida see mudel ei tunne (type, parameter_profile, …).</summary>
    public Dictionary<string, object> Raw { get; set; } = new();

    // ── TruTopsi masin (Jüri Masinagruppid.xlsx: Nimetus1, Nimetus2, Id) ─────
    /// <summary>TruTopsi masina nimetus (Nimetus1), nt "TruLaser 3060 (L66) -1 (Sin 840D)". Kirjeldav.</summary>
    public string TruTopsMachine       { get; set; } = string.Empty;
    /// <summary>Laseriallikas (Nimetus2), nt "TruDisk 8000" – sellest tuleb LTT võimsus.</summary>
    public string TruTopsLaser         { get; set; } = string.Empty;
    /// <summary>TruTopsi masina id (Id), nt 10053; 0 = teadmata.</summary>
    public int    TruTopsMachineId     { get; set; }
    /// <summary>Vaba märkus (machines.json "notes"), nt "kontrollida" – tunnimäär on kopeeritud, mitte kinnitatud.</summary>
    public string Notes                { get; set; } = string.Empty;

    /// <summary>2.7.29 (Jüri 14.10): masin tohib TwinLine'i (ühislõiget) kasutada (machines.json "twinline"). Ainult Laser 1 ja Star 12.
    /// Nestingu lehe TwinLine'i märkeruut on lubatud ainult sellise masinaga; teise masina valimisel lülitub see välja.</summary>
    public bool   TwinLine             { get; set; }

    /// <summary>Vaikeväärtus, kui machines.json-is on võti puudu: Laser 1 ja Star 12 (id või Monitori kood LASER1 / STAR12), muud ei.</summary>
    public static bool TwinLineDefaultFor(string? id, string? monitorCode)
        => new[] { id, monitorCode }.Any(v => string.Equals(v?.Trim(), "laser1", StringComparison.OrdinalIgnoreCase)
            || string.Equals(v?.Trim(), "star12", StringComparison.OrdinalIgnoreCase));
    /// <summary>Nt "TruDisk 8000 · id 10053" või tühi.</summary>
    public string TruTopsLabel => string.Join(" · ", new[] { TruTopsLaser, TruTopsMachineId > 0 ? $"id {TruTopsMachineId}" : "" }.Where(s => s.Length > 0));

    /// <summary>Kood, mida eksport tegelikult kasutab: seadistatud <see cref="MonitorCode"/> või nimest tuletatud vaikekood.</summary>
    public string MonitorCodeOrDefault => string.IsNullOrWhiteSpace(MonitorCode) ? DefaultMonitorCode(Name) : MonitorCode.Trim();

    /// <summary>Vaikekood masina nimest: suurtähed ilma tühikute ja sidekriipsudeta ("Star 12" → STAR12,
    /// "Fiber-1" → FIBER1, "24kW Laser 1" → 24KWLASER1).</summary>
    public static string DefaultMonitorCode(string? name)
        => new string((name ?? string.Empty).Where(c => !char.IsWhiteSpace(c) && c != '-' && c != '–').ToArray()).ToUpperInvariant();

    // ── TruTops LTT lõikeparameetrite seos (machines.json ltt_*) ──────────────
    /// <summary>LTT masinagrupp (nt TC30, TC41, TC44); tühi = LTT aega ei arvutata.</summary>
    public string LttGroup             { get; set; } = string.Empty;
    /// <summary>LTT tabeli võimsus W (nt 6000, 8000, 24000).</summary>
    public int    LttPowerW            { get; set; }
    /// <summary>Vaikegaas, kui kalkulatsioonil on gaas automaatne: "" = automaatne, O2, N2, AIR.</summary>
    public string LttGas               { get; set; } = string.Empty;
    /// <summary>Eelistatud objektiiv tollides duplikaatridade valikul; null = grupi sagedasim.</summary>
    public double? LttLensInch         { get; set; }
    /// <summary>Nurga kiirendus m/s² (täispeatuse mudel v/a nurga ja kontuuri alguse/lõpu kohta); sobitatud 1,8.</summary>
    public double LttCornerAccelMs2    { get; set; } = 1.8;
    /// <summary>Lisaaeg iga kontuuri kohta sekundites; sobitusel parim 0 (nurga kiirendus katab kontuuri alguse/lõpu).</summary>
    public double LttContourOverheadS  { get; set; } = 0.0;
    public bool   LttEnabled           { get; set; } = true;

    // ── TruTops reeglistik ja nurgamudel (machines.json ltt_corner_model, ltt_corner_cycle_s, ltt_lead_in, ltt_option_pcs) ──
    /// <summary>Nurga mudel: "stop" = täispeatus v/a nurga kiirendusega (<see cref="LttCornerAccelMs2"/>, sobitatud 1,8; vaikimisi);
    /// "cycle" = v/a_rida (LTT rea kiirendus m_schnBeschleu / -Red, jerk arvestamata) + <see cref="LttCornerCycleS"/>.</summary>
    public string LttCornerModel       { get; set; } = LttCornerModels.Stop;
    /// <summary>NC-tsükli püsikulu nurga kohta sekundites mudelis "cycle" (TcNCZyklus 10053 „0,1 s klass”; vaikimisi 0,09).</summary>
    public double LttCornerCycleS      { get; set; } = 0.09;
    /// <summary>Pealesõit (TcRegelwerk m_anfahrWeg_*) lõikepikkusesse; sobitus ei toeta → vaikimisi väljas.</summary>
    public bool   LttLeadIn            { get; set; }
    /// <summary>PierceLine (PCS) torkesensor masinal (TcArbeitsplatz m_optionPCS; kõigil FinEsti laseritel 1): reeglistiku
    /// variantidest eelistatakse sama optionPCS-iga varianti (1P/5P vs 1/5).</summary>
    public bool   LttOptionPcs         { get; set; } = true;

    // ── 2.7.16 TRUMPF „boost” (machines.json ltt_model, ltt_class_mode, ltt_table_source, ltt_variant_rules, ltt_boost) ──
    /// <summary>LTT ajamudel: <see cref="LttModels.Calculate"/> (2.7.15, vaikimisi, kui võti puudub) või <see cref="LttModels.Boost"/>
    /// (TruTops Boosti LST aja järgi sobitatud, parameetrid <see cref="LttBoost"/>).</summary>
    public string LttModel             { get; set; } = LttModels.Calculate;
    /// <summary>Kontuuriklassi reegel: <see cref="LttClassModes.RulesArea"/> (reeglistiku pindala, 2.7.15) või
    /// <see cref="LttClassModes.Size"/> (ava suurus × paksus). Määramata (vaikimisi; ka võtme puudumisel machines.json-is),
    /// tühi või tundmatu väärtus = mudeli järgi: calculate → rules_area, boost → size. Lugemine annab alati kehtiva väärtuse
    /// (<see cref="LttClassModes.Normalize"/> praeguse <see cref="LttModel"/>-iga), nii et koodis loodud või hiljem boost-iks
    /// muudetud masin ilma klassireeglita saab size, mitte pindala-klassi; selgelt seatud väärtus jääb.</summary>
    public string LttClassMode
    {
        get => LttClassModes.Normalize(_lttClassMode, LttModel);
        set => _lttClassMode = value?.Trim() ?? string.Empty;
    }
    private string _lttClassMode = string.Empty;
    /// <summary>LTT ridade allikas: <see cref="LttTableSources.Rpt"/> (cutting_parameters.json) või <see cref="LttTableSources.Lst"/>
    /// (kohalik ltt_lst.json masina LST-failidest; puudumisel rpt + „LTT kontrollimata”).</summary>
    public string LttTableSource       { get; set; } = LttTableSources.Rpt;
    /// <summary>LTT duplikaatide eelistus (nimemustrid, ainult boost-mudelis); tühi = 2.7.15 järjekord.</summary>
    public List<LttVariantRule> LttVariantRules { get; set; } = new();
    /// <summary>Boost-mudeli parameetrid (nurga kiirendus, kontuuri lisaaeg, KK piir, …); puuduv võti = koodi vaikeväärtused.</summary>
    public LttBoostParams LttBoost     { get; set; } = new();

    /// <summary>Nt "TC30 6 kW" või tühi.</summary>
    public string LttLabel => string.IsNullOrWhiteSpace(LttGroup) ? string.Empty
        : $"{LttGroup} {(LttPowerW / 1000.0).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)} kW";

    // ── TruTops Calculate: aktiivsusfaktor ja LTT aja korrektsioon (machines.json activity_factor, ltt_time_correction_pct) ──
    /// <summary>TruTops Calculate'i Tätigkeitsfaktor (%, 0…100; JSON "activity_factor"): kui suure osa masinaajast on operaator
    /// seotud. TcWorkingStep m_taetigkeitsFaktor: STAR12 ja FIBER1 50, DISCL1/GAAS/LASER1 100. Mõjutab ainult operaatori kulu
    /// (<c>AppSettings.OperatorHourlyRate</c>), EI muuda lõikeaega – kontrollitud 20 TB Works detailiga (STAR12 50 % → TruTopsi
    /// aeg = LTT aeg × 1,0). Aega skaleerib ainult lüliti <c>AppSettings.ActivityFactorScalesTime</c>. Puuduv väli = 100.</summary>
    public int    ActivityFactorPct     { get; set; } = 100;
    /// <summary>LTT lõikeaja korrektsioon protsentides (JSON "ltt_time_correction_pct"; TruTopsi m_corrHauptzeit analoog):
    /// PricingService korrutab LTT aja väärtusega pct/100. 100 = TruTopsi aeg (vaikimisi); muu väärtus teeb Monitori xlsx
    /// ajad TruTopsist erinevaks ja eksport hoiatab. ≤ 0 loetakse 100-ks.</summary>
    public double LttTimeCorrectionPct  { get; set; } = 100;
    /// <summary>Tegelik LTT aja kordaja (1,0 = muutmata): ltt_time_correction_pct / 100, kui see on > 0.</summary>
    public double LttTimeCorrectionFactor => LttTimeCorrectionPct > 0 ? LttTimeCorrectionPct / 100.0 : 1.0;

    // ── Aja kordaja (machines.json time_multiplier; Jüri 28.10) ──
    /// <summary>Lubatud aja kordaja vahemik (Masinad leht, Seaded, ConfigValidator).</summary>
    public const double TimeMultiplierMin = 0.2, TimeMultiplierMax = 5.0;
    /// <summary>Masina lõikeaja kordaja KÕIGILE aja allikatele (LTT, BySofti PAR, kalibreering, tehnoloogiareeglid; JSON "time_multiplier",
    /// vaikimisi 1,00 ka võtme puudumisel), et aeg vastaks TruTopsile/tegelikkusele: kordaja = õige aeg / Calculaatori aeg (nt FIBER1
    /// 0,40 / 0,29 ≈ 1,38). PricingService rakendab selle viimasena: lõikeaeg = alus × LTT korrektsioon (ainult LTT) × aja kordaja
    /// (ajalisand Seadetest on aluse sees). Mõjub Monitori veergudele C/D, nesti koguajale ja Detaili vahekaardile (ja seega ka hinnale).</summary>
    public double TimeMultiplier       { get; set; } = 1.0;
    /// <summary>Tegelik kordaja: <see cref="TimeMultiplier"/> piiratuna 0,2…5,0; ≤ 0 või mittearv = 1,0 (muutmata).</summary>
    public double TimeMultiplierFactor => double.IsFinite(TimeMultiplier) && TimeMultiplier > 0
        ? Math.Clamp(TimeMultiplier, TimeMultiplierMin, TimeMultiplierMax) : 1.0;

    // ── Inimfaktor: käsitsemisajad (machines.json handling_*; Jüri 25.09 „kaua lauda puhastab, lehte vahetab jne”) ──
    // TruTops Calculate'is on samad ajad töökoha küljes (Belade / Entlade / Restgitter-Entnahme / Palettenwechsel), FinEstil kõik 0.
    // Lehe kohta minutites, detaili kohta sekundites; arvutab Core.Services.HumanFactor. Ei muuda lõikeaega ega Monitori
    // xlsx aegu, kui Seadete lüliti human_factor_in_monitor on väljas (vaikimisi).
    /// <summary>Lehe pealepanek masinale, min lehe kohta (JSON "handling_sheet_load_min"; TruTops Beladen).</summary>
    public double HandlingSheetLoadMin   { get; set; }
    /// <summary>Lehe mahavõtt + restvõre eemaldus, min lehe kohta (JSON "handling_sheet_unload_min"; Entladen + Restgitter-Entnahme).</summary>
    public double HandlingSheetUnloadMin { get; set; }
    /// <summary>Laua puhastus, min lehe kohta (JSON "handling_table_clean_min").</summary>
    public double HandlingTableCleanMin  { get; set; }
    /// <summary>Paleti/laua vahetus, min lehe kohta (JSON "handling_pallet_change_min"; Palettenwechsel).</summary>
    public double HandlingPalletChangeMin{ get; set; }
    /// <summary>Detaili käsitsemine/sorteerimine, SEKUNDIT tüki kohta (JSON "handling_per_part_s").</summary>
    public double HandlingPerPartS       { get; set; }
}

/// <summary>machines.json ltt_corner_model väärtused.</summary>
public static class LttCornerModels
{
    public const string Stop = "stop";
    public const string Cycle = "cycle";
    /// <summary>Tundmatu/tühi → "stop"; suur-väiketähed ja tühikud ei loe.</summary>
    public static string Normalize(string? value)
        => string.Equals(value?.Trim(), Cycle, StringComparison.OrdinalIgnoreCase) ? Cycle : Stop;
}
