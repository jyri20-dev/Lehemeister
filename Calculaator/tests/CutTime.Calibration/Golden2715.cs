using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Services;

/// <summary>
/// 2.7.15 kuldvektorid (c5c875e): lõikeaja allikate järjekorra muudatus (2.7.16) ei tohi muuta ühtegi 2.7.15 tulemust, kui
/// võtit cut_time_source_by_machine pole ja kalibreerimistabelis on ainult 2.7.15 kihid, ega profiiliga 2.7.15.
/// Vektorid: 5 masinat × 5 materjali × 9 paksust × 3 gaasi × (3 üldallikat × LTT tabelita/sünteetilise LTT-ga + kontuurideta LTT)
/// = 4725. Iga vektori kohta on failis golden_2715.json 8-märgiline räsi tulemusest (ajad bittidena, allikatekst, gaas, reegel,
/// olekud, LTT võti, hind) ja 8-märgiline räsi auditi sisendräsist (MakeInputHash). Faili tegi c5c875e kood
/// (harness3\w1-bysoft\Golden2715Gen); masinad on failis (2.7.15 väljad), et machines.json-i hilisemad muudatused
/// (nt ltt_model) ei mõjutaks võrdlust. Sünteetiline LTT tabel on välja mõeldud (mitte TRUMPFi väärtused).
/// </summary>
internal static class Golden2715
{
    public const string FileName = "golden_2715.json";
    public static readonly string[] MachineIds = { "star12", "disc", "laser1", "gaas", "fiiber" };
    public static readonly (string Group, string Mark, double Density)[] Materials =
    {
        ("must_teras", "S355 J2+N", 7.85), ("roostevaba", "EN1.4301 2B", 7.9), ("alumiinium", "AW5754 H111", 2.67),
        ("must_teras", "DX51D+Z275", 7.85), ("eri", "Messing CW508L", 8.4),
    };
    public static readonly double[] Thicknesses = { 1, 1.5, 2, 3, 5, 7, 10, 16, 25.5 };
    public static readonly string[] Gases = { "", "N2", "O2" };
    public static readonly string[] Sources = { "auto", "ltt", "calibration" };

    public sealed record Vector(MachineConfig Machine, MaterialConfig Mat, double T, string Gas, string Source, bool WithLtt, bool WithContours)
    {
        public string Key => $"{Machine.Id}|{Mat.Mark}|{T.ToString(CultureInfo.InvariantCulture)}|{Gas}|{Source}|{(WithLtt ? "ltt" : "-")}|{(WithContours ? "k" : "-")}";
    }

    // Detail: ristkülik 300 × 200 + avad Ø10 ja Ø40 (3 läbistust).
    public const double W = 300, H = 200;
    public static readonly double Perimeter = 1000 + Math.PI * 10 + Math.PI * 40;
    public static readonly double Area = W * H - Math.PI * 25 - Math.PI * 400;
    public const int Pierces = 3;
    public static List<ContourInfo> Contours() => new()
    {
        new() { LengthMm = 1000, BBoxWMm = W, BBoxHMm = H, IsOuter = true, CornerCount = 4, AreaMm2 = W * H },
        new() { LengthMm = Math.PI * 10, BBoxWMm = 10, BBoxHMm = 10, AreaMm2 = Math.PI * 25 },
        new() { LengthMm = Math.PI * 40, BBoxWMm = 40, BBoxHMm = 40, AreaMm2 = Math.PI * 400 },
    };

    public static MaterialConfig Mat((string Group, string Mark, double Density) m, double t) => new()
    {
        Key = $"{m.Group}__{m.Mark}__{t.ToString(CultureInfo.InvariantCulture)}", Group = m.Group, Mark = m.Mark, ThicknessMm = t,
        Density = m.Density, PricePerKg = 2.5,
    };

    public static IEnumerable<Vector> Vectors(IReadOnlyDictionary<string, MachineConfig> machines)
    {
        foreach (var id in MachineIds)
        foreach (var m in Materials)
        foreach (var t in Thicknesses)
        foreach (var gas in Gases)
        {
            foreach (var src in Sources)
            foreach (var ltt in new[] { false, true })
                yield return new Vector(machines[id], Mat(m, t), t, gas, src, ltt, true);
            yield return new Vector(machines[id], Mat(m, t), t, gas, "auto", true, false);
        }
    }

    public static CalcResult Run(Vector v, AppSettings settings, IReadOnlyList<TechnologyRule> rules, CutTimeCalibration? cal, CuttingParameterTable ltt)
        => v.WithContours
            ? PricingService.Calculate(W, H, Area, Perimeter, v.T, Pierces, 1, v.Mat, v.Machine, settings, rules, cal, v.Gas,
                v.WithLtt ? ltt : null, Contours(), null)
            : PricingService.Calculate(0, 0, 0, Perimeter, v.T, Pierces, 1, v.Mat, v.Machine, settings, rules, cal, v.Gas,
                v.WithLtt ? ltt : null, null, null);

    public static string ResultText(CalcResult r) => string.Join("|",
        Bits(r.CutTimeMin), Bits(r.CutTimeCutOnly), Bits(r.CutTimePierceMin), Bits(r.CutTimeRapidMin), r.CutTimeSource, r.CutGas,
        r.TechnologyRuleId, r.CutTimeCalibrated, r.CutTimeNearestLayer, r.CutTimeLtt, r.LttKey, Bits(r.TotalPriceEur),
        Bits(r.CutSpeedMmMin), Bits(r.PierceTimeSec), Bits(r.OperatorCostEur));

    public static string HashText(Vector v, AppSettings settings, CalcResult r)
        => PricingService.MakeInputHash(v.WithContours ? W : 0, v.WithContours ? H : 0, v.T, 1, v.Mat.Key, Perimeter, Pierces, v.Machine,
            settings, v.Gas, r.CutGas, "calfp", r.LttKey);

    // ── Jüri L7 (LOE_MIND.md, 07.10.2026): lõikeparameetrid valib alati operaator; programm soovitab ainult materjali järgi ──────
    // 2.7.26 gaasireegel (PricingService.Calculate, CutTimeModel.ResolveGas, LttCutTimeModel.Lookup):
    //   1) valitud gaas jääb alati kehtima (2.7.15 vahetas selle automaatse vastu, kui perekonnal polnud seda gaasi kihti, nt O2 roostevabal);
    //   2) tühi gaas = materjali soovitus (CutGasRecommendation: must teras O2, roostevaba N2, alumiinium N2; muu = tühi → automaatne).
    // Kuldvektorid (c5c875e) jagunevad seetõttu kaheks: L7-st mõjutamata vektorid peavad olema 2.7.15-ga bitt-täpselt samad, mõjutatud
    // vektoritel kontrollitakse L7 gaasi (mitte 2.7.15 aega). Mõjutatud on (golden_2715.json, 4725 vektorit):
    //   SelectedGasSwapped2715  – valitud gaas, mille 2.7.15 asendas: 630 vektorit (O2 roostevabal ja alumiiniumil, 5 masinat × 2 × 63), kõik muutunud;
    //   EmptyGasRecommended     – tühi gaas ja materjalil on soovitus: 1260 vektorit (S355, DX51D must_teras rühmas, roostevaba, alumiinium),
    //                             neist 971 muutunud, 289 langeb 2.7.15 automaatse gaasiga kokku;
    //   Unaffected              – ülejäänud 2835 (kõik valitud N2, O2 must terasel/tsingitul/messingil, tühi gaas messingil): muutumata.
    public enum L7Kind { Unaffected, SelectedGasSwapped2715, EmptyGasRecommended }

    public const int ExpectedUnaffected = 2835, ExpectedSwapped = 630, ExpectedRecommended = 1260, ExpectedChanged = 1601;

    private static bool SameText(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>Kas vektor kuulub L7 mõjuvälja. <paramref name="cal2715"/> on c5c875e tabel (41 star12 kihti): 2.7.15 reegel „valitud gaas
    /// kehtib ainult siis, kui masina või star12 kihtides on perekonnas see gaas või andmeid pole” on eemaldatud, siin kirjeldatud.</summary>
    public static L7Kind Classify(Vector v, CutTimeCalibration cal2715)
    {
        if (v.Gas.Length == 0) return CutGasRecommendation.For(v.Mat).Length > 0 ? L7Kind.EmptyGasRecommended : L7Kind.Unaffected;
        string family = CutTimeModel.ResolveFamily(cal2715, v.Mat);
        if (family.Length == 0) return L7Kind.Unaffected;
        var evidence = cal2715.Entries.Where(e => SameText(e.Family, family)
            && (SameText(e.MachineId, v.Machine.Id) || CutTimeModel.GasPracticeMachines.Any(p => SameText(e.MachineId, p)))).ToList();
        return evidence.Count > 0 && !evidence.Any(e => SameText(e.Gas, v.Gas)) ? L7Kind.SelectedGasSwapped2715 : L7Kind.Unaffected;
    }

    /// <summary>Gaas, mida L7 järgi tulemuses (CalcResult.CutGas) oodata: valitud gaas või materjali soovitus.</summary>
    public static string ExpectedL7Gas(Vector v, L7Kind kind)
        => kind == L7Kind.EmptyGasRecommended ? CutGasRecommendation.For(v.Mat) : CutTimeModel.NormalizeGas(v.Gas);

    /// <summary>Kuldvektorite võrdlus: mõjutamata vektorid peavad võrduma 2.7.15 kokkuvõtte räsiga, mõjutatutel kontrollitakse L7 gaasi.</summary>
    public sealed record L7Comparison(int Total, int Unaffected, int UnaffectedDiffer, int Swapped, int SwappedChanged, int Recommended,
        int RecommendedChanged, int GasWrong)
    {
        public int Changed => SwappedChanged + RecommendedChanged;
        public bool Ok => UnaffectedDiffer == 0 && GasWrong == 0;
        public string Text => $"{Total} vektorit: {Unaffected} L7-st mõjutamata, erinevusi 2.7.15-st {UnaffectedDiffer}; {Swapped + Recommended} L7-ga mõjutatud, "
                              + $"neist {Changed} muutunud (valitud gaas säilib {SwappedChanged}/{Swapped}, soovitus {RecommendedChanged}/{Recommended}), L7 gaasi eksimusi {GasWrong}";
    }

    public static L7Comparison CompareL7(IReadOnlyList<Vector> vectors, IReadOnlyList<string> resultDigests, CutTimeCalibration cal2715,
        Func<int, Vector, CalcResult> run, Func<Vector, bool>? include = null, Action<string>? log = null)
    {
        int total = 0, unaff = 0, unaffBad = 0, swapped = 0, swappedChanged = 0, rec = 0, recChanged = 0, gasWrong = 0;
        for (int i = 0; i < vectors.Count; i++)
        {
            var v = vectors[i];
            if (include != null && !include(v)) continue;
            total++;
            var kind = Classify(v, cal2715);
            var r = run(i, v);
            bool differs = Sha8(ResultText(r)) != resultDigests[i];
            if (kind == L7Kind.Unaffected)
            {
                unaff++;
                if (differs && unaffBad++ < 5) log?.Invoke($"  erineb (L7-st mõjutamata): {v.Key}: {r.CutTimeMin} {r.CutGas} {r.CutTimeSource}");
                continue;
            }
            if (kind == L7Kind.SelectedGasSwapped2715) { swapped++; if (differs) swappedChanged++; } else { rec++; if (differs) recChanged++; }
            if (r.CutGas != ExpectedL7Gas(v, kind) && gasWrong++ < 5)
                log?.Invoke($"  L7 gaas vale: {v.Key}: kasutati '{r.CutGas}', oodati '{ExpectedL7Gas(v, kind)}' ({r.CutTimeSource})");
        }
        return new L7Comparison(total, unaff, unaffBad, swapped, swappedChanged, rec, recChanged, gasWrong);
    }

    /// <summary>2.7.15 sisendräsi valem (PricingService.MakeInputHash ilma masina järjekorra võtmeta), sõltumatu teostus: väljad ja nende
    /// järjekord nagu c5c875e-s, ainult mootori versioon on parameeter (2.7.15: „2.3.0-cs”).</summary>
    public static string LegacyInputHash(Vector v, AppSettings s, string gasUsed, string lttKey, string engineVersion)
    {
        var obj = new
        {
            v = engineVersion, machine = v.Machine.Id, gas = CutTimeModel.NormalizeGas(v.Gas), gas_used = CutTimeModel.NormalizeGas(gasUsed),
            cal = "calfp", ltt = lttKey ?? string.Empty, w = Math.Round(v.WithContours ? W : 0, 3), h = Math.Round(v.WithContours ? H : 0, 3),
            t2 = Math.Round(v.T, 3), q = 1, mat = v.Mat.Key, perim = Math.Round(Perimeter, 1), pierce = Pierces,
            oh_pct = Math.Round(s.OverheadPct, 2), mg_pct = Math.Round(s.MarginPct, 2), src = CutTimeSources.Normalize(s.CutTimeSource),
            corr = Math.Round(v.Machine.LttTimeCorrectionFactor, 4),
            act = s.ActivityFactorScalesTime && v.Machine.ActivityFactorPct is > 0 and < 100 ? v.Machine.ActivityFactorPct : 0,
        };
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(obj))))[..16];
    }

    public static string Sha8(string s) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s)))[..8];
    private static string Bits(double d) => BitConverter.DoubleToInt64Bits(d).ToString("X16", CultureInfo.InvariantCulture);

    // ── 2.7.15 masinad (tüübitud väljad, mis mõjutavad lõikeaega ja hinda) ────────
    public static Dictionary<string, object?> MachineToJson(MachineConfig m) => new()
    {
        ["id"] = m.Id, ["name"] = m.Name, ["vendor"] = m.Vendor, ["power_kw"] = m.PowerKw, ["hourly_rate"] = m.HourlyRate,
        ["gas_hourly_rate"] = m.GasHourlyRate, ["consumables_hourly_rate"] = m.ConsumablesHourlyRate, ["pierce_time"] = m.PierceTimeSec,
        ["setup_time"] = m.SetupTimeMin, ["rapid_mm_min"] = m.RapidSpeedMmMin, ["ltt_group"] = m.LttGroup, ["ltt_power_w"] = m.LttPowerW,
        ["ltt_gas"] = m.LttGas, ["ltt_lens"] = m.LttLensInch, ["ltt_corner_accel"] = m.LttCornerAccelMs2,
        ["ltt_contour_overhead_s"] = m.LttContourOverheadS, ["ltt_enabled"] = m.LttEnabled, ["ltt_corner_model"] = m.LttCornerModel,
        ["ltt_corner_cycle_s"] = m.LttCornerCycleS, ["ltt_lead_in"] = m.LttLeadIn, ["ltt_option_pcs"] = m.LttOptionPcs,
        ["activity_factor"] = m.ActivityFactorPct, ["ltt_time_correction_pct"] = m.LttTimeCorrectionPct,
        ["handling_per_part_s"] = m.HandlingPerPartS,
    };

    public static MachineConfig MachineFromJson(JsonElement e) => new()
    {
        Id = e.GetProperty("id").GetString()!, Name = e.GetProperty("name").GetString()!, Vendor = e.GetProperty("vendor").GetString()!,
        PowerKw = e.GetProperty("power_kw").GetDouble(), HourlyRate = e.GetProperty("hourly_rate").GetDouble(),
        GasHourlyRate = e.GetProperty("gas_hourly_rate").GetDouble(), ConsumablesHourlyRate = e.GetProperty("consumables_hourly_rate").GetDouble(),
        PierceTimeSec = e.GetProperty("pierce_time").GetDouble(), SetupTimeMin = e.GetProperty("setup_time").GetDouble(),
        RapidSpeedMmMin = e.GetProperty("rapid_mm_min").GetDouble(), LttGroup = e.GetProperty("ltt_group").GetString()!,
        LttPowerW = e.GetProperty("ltt_power_w").GetInt32(), LttGas = e.GetProperty("ltt_gas").GetString()!,
        LttLensInch = e.GetProperty("ltt_lens").ValueKind == JsonValueKind.Number ? e.GetProperty("ltt_lens").GetDouble() : null,
        LttCornerAccelMs2 = e.GetProperty("ltt_corner_accel").GetDouble(), LttContourOverheadS = e.GetProperty("ltt_contour_overhead_s").GetDouble(),
        LttEnabled = e.GetProperty("ltt_enabled").GetBoolean(), LttCornerModel = e.GetProperty("ltt_corner_model").GetString()!,
        LttCornerCycleS = e.GetProperty("ltt_corner_cycle_s").GetDouble(), LttLeadIn = e.GetProperty("ltt_lead_in").GetBoolean(),
        LttOptionPcs = e.GetProperty("ltt_option_pcs").GetBoolean(), ActivityFactorPct = e.GetProperty("activity_factor").GetInt32(),
        LttTimeCorrectionPct = e.GetProperty("ltt_time_correction_pct").GetDouble(), HandlingPerPartS = e.GetProperty("handling_per_part_s").GetDouble(),
    };

    // ── Sünteetiline LTT tabel (välja mõeldud väärtused) ─────────────────────────
    private static readonly string[] LttColumns =
    {
        "m_id", "m_bezeichnung", "m_gruppe", "m_laserLeistung", "m_werkstoffName", "m_werkstoff_id", "m_blechdicke", "m_linsenBrennweite",
        "m_duesenDurchmesser", "m_schneidgas_id", "m_schnBeschleu", "m_schnBeschleuRed", "m_schnittspalt_GK", "m_schnVorschub_GK",
        "m_schnVorschub_MK", "m_schnVorschub_KK", "m_einstTNorm", "m_einstTRed", "m_einstTPCS", "m_einstTPCSRed", "m_laserOnly", "m_istInch",
        "m_ltt_variante", "m_materialStandard", "m_isTubeLtt",
    };

    public static CuttingParameterTable SyntheticLtt()
    {
        var groups = new (string G, int P, double K)[] { ("TC30", 8000, 1.0), ("TC41", 8000, 0.9), ("TC44", 24000, 2.2), ("TC16", 5000, 0.6), ("TC41", 6000, 0.75) };
        var mats = new (string Name, string Code, int Gas, double[] T, double V1)[]
        {
            ("1.0038", "ST", 2, new[] { 1.0, 3, 6, 10, 20 }, 30), ("1.0038", "ST", 1, new[] { 1.0, 3, 6, 10, 20 }, 8),
            ("1.4301", "SS", 2, new[] { 1.0, 3, 6, 10, 20 }, 25), ("AlMg3", "AL", 2, new[] { 1.0, 3, 6 }, 28),
        };
        var rows = new List<string[]>();
        int id = 7000;
        foreach (var (g, p, k) in groups)
        foreach (var (name, code, gas, ts, v1) in mats)
        foreach (var t in ts)
        {
            double v = Math.Round(v1 * k / Math.Pow(t, 0.8), 2);
            string gasTxt = gas == 1 ? "O2" : "N2";
            string label = $"{code}{(int)Math.Round(t * 10):000}MD0-{gasTxt}S0-{g[2..]}-1:{g}-SYN-{p}";
            string F(double x) => x.ToString("0.###", CultureInfo.InvariantCulture).Replace('.', ',');
            rows.Add(new[]
            {
                (id++).ToString(CultureInfo.InvariantCulture), label, g, p.ToString(CultureInfo.InvariantCulture), name, "1",
                F(t), "7,9", "2", gas.ToString(CultureInfo.InvariantCulture), "6", "4", "0,3", F(v), F(v * 0.6), F(v * 0.3),
                "-1000", "-1000", F(40 + 30 * t), F(60 + 40 * t), "1", "0", "1", "0", "0",
            });
        }
        var table = new CuttingParameterTable { ColumnNames = LttColumns, SourceFile = "synthetic_2715" };
        table.RebuildRows(rows);
        table.Fingerprint = table.ComputeFingerprint();
        return table;
    }
}
