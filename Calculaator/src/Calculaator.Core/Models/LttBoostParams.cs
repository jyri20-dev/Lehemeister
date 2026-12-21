using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace FinestSteelCalculator.Core.Models;

/// <summary>machines.json "ltt_model": LTT ajamudel. "calculate" = 2.7.15 (TruTops Calculate'i sobitus, bitt-täpselt);
/// "boost" = 2.7.16 TruTops Boosti (LST <c>Bearbeitungszeit</c>) järgi sobitatud mudel masinapõhiste parameetritega
/// (<see cref="LttBoostParams"/>).</summary>
public static class LttModels
{
    public const string Calculate = "calculate";
    public const string Boost = "boost";

    public static bool IsKnown(string? value)
        => string.Equals(value?.Trim(), Calculate, StringComparison.OrdinalIgnoreCase) || string.Equals(value?.Trim(), Boost, StringComparison.OrdinalIgnoreCase);

    /// <summary>"boost" (tõstutundetult, tühikud ei loe) → boost; kõik muu (tühi, tundmatu) → calculate.</summary>
    public static string Normalize(string? value)
        => string.Equals(value?.Trim(), Boost, StringComparison.OrdinalIgnoreCase) ? Boost : Calculate;
}

/// <summary>machines.json "ltt_class_mode": kontuuriklassi reegel. "rules_area" = 2.7.15 (TruTopsi reeglistiku pindala,
/// varureegel 5×t/15×t); "size" = TruTops Boost: auk on KK, kui kasti suurim külg ≤ k·t, muidu GK (MK ainult
/// <see cref="LttBoostParams.MkSizeFactor"/> &gt; k korral).</summary>
public static class LttClassModes
{
    public const string RulesArea = "rules_area";
    public const string Size = "size";

    public static bool IsKnown(string? value)
        => string.Equals(value?.Trim(), RulesArea, StringComparison.OrdinalIgnoreCase) || string.Equals(value?.Trim(), Size, StringComparison.OrdinalIgnoreCase);

    /// <summary>Teadaolev väärtus jääb; tühi või tundmatu → mudeli vaikeväärtus (calculate → rules_area, boost → size).</summary>
    public static string Normalize(string? value, string? model)
    {
        if (string.Equals(value?.Trim(), Size, StringComparison.OrdinalIgnoreCase)) return Size;
        if (string.Equals(value?.Trim(), RulesArea, StringComparison.OrdinalIgnoreCase)) return RulesArea;
        return DefaultFor(model);
    }

    /// <summary>Koodi vaikeväärtus, kui võti puudub: calculate → rules_area, boost → size.</summary>
    public static string DefaultFor(string? model) => LttModels.Normalize(model) == LttModels.Boost ? Size : RulesArea;
}

/// <summary>machines.json "ltt_table_source": LTT ridade allikas. "rpt" = cutting_parameters.json (imporditud loikeparameetrid.rpt);
/// "lst" = kohalik ConfigData\ltt_lst.json (masina LST-failidest, tools\LttFromLst), puudumisel rpt + „LTT kontrollimata”.</summary>
public static class LttTableSources
{
    public const string Rpt = "rpt";
    public const string Lst = "lst";

    public static bool IsKnown(string? value)
        => string.Equals(value?.Trim(), Rpt, StringComparison.OrdinalIgnoreCase) || string.Equals(value?.Trim(), Lst, StringComparison.OrdinalIgnoreCase);

    /// <summary>"lst" → lst; kõik muu (tühi, tundmatu) → rpt.</summary>
    public static string Normalize(string? value)
        => string.Equals(value?.Trim(), Lst, StringComparison.OrdinalIgnoreCase) ? Lst : Rpt;
}

/// <summary>
/// LTT duplikaatide eelistus (machines.json "ltt_variant_rules", ainult "boost"-mudelis): <see cref="Match"/> on tõstutundetu
/// regex LTT rea nimel (<see cref="CuttingParameterRow.Name"/>), <see cref="Gas"/> tühi = iga gaas, paksus
/// <see cref="MinMm"/> ≤ t ≤ <see cref="MaxMm"/>. Duplikaatidest võidab suurim Σ <see cref="Score"/> sobivatest reeglitest.
/// Reeglites on ainult nimemustrid, mitte kiirusi.
/// </summary>
public sealed class LttVariantRule
{
    public const double DefaultMaxMm = 999;

    public string Match { get; set; } = string.Empty;
    public string Gas { get; set; } = string.Empty;
    public double MinMm { get; set; }
    public double MaxMm { get; set; } = DefaultMaxMm;
    public double Score { get; set; }
    public string Note { get; set; } = string.Empty;

    public LttVariantRule Clone() => new() { Match = Match, Gas = Gas, MinMm = MinMm, MaxMm = MaxMm, Score = Score, Note = Note };

    private static readonly ConcurrentDictionary<string, Regex?> Cache = new(StringComparer.Ordinal);

    /// <summary>Kompileeritud muster (IgnoreCase | CultureInvariant, ajapiirang 200 ms); vigane või tühi muster → null.</summary>
    public static Regex? TryRegex(string? pattern)
    {
        if (string.IsNullOrWhiteSpace(pattern)) return null;
        return Cache.GetOrAdd(pattern, p =>
        {
            try { return new Regex(p, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(200)); }
            catch (ArgumentException) { return null; }
        });
    }

    /// <summary>Reegel kehtib reale: gaas (tühi = iga), paksus vahemikus ja nimi sobib mustriga. Vigane regex või ajapiirangu
    /// ületus → ei kehti (jäetakse vahele).</summary>
    public bool Applies(string? rowName, string? gas, double thicknessMm)
    {
        if (Gas.Trim().Length > 0 && !string.Equals(Gas.Trim(), (gas ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase)) return false;
        if (thicknessMm < MinMm - 1e-9 || thicknessMm > MaxMm + 1e-9) return false;
        var rx = TryRegex(Match);
        if (rx == null) return false;
        try { return rx.IsMatch(rowName ?? string.Empty); }
        catch (RegexMatchTimeoutException) { return false; }
    }

    /// <summary>Σ score kõigist reale kehtivatest reeglitest (tühi loend → 0).</summary>
    public static double TotalScore(IReadOnlyList<LttVariantRule>? rules, string? rowName, string? gas, double thicknessMm)
    {
        if (rules == null || rules.Count == 0) return 0;
        double sum = 0;
        foreach (var r in rules)
            if (r != null && r.Applies(rowName, gas, thicknessMm)) sum += r.Score;
        return sum;
    }

    // ── JSON (machines.json) ─────────────────────────────────────────────
    public Dictionary<string, object?> ToJson() => new()
    {
        ["match"] = Match, ["gas"] = Gas, ["min_mm"] = MinMm, ["max_mm"] = MaxMm, ["score"] = Score, ["note"] = Note,
    };

    /// <summary>Leebe lugemine: vale tüübiga väli → vaikeväärtus (ConfigValidator märgib vea).</summary>
    public static LttVariantRule FromJson(JsonElement el) => new()
    {
        Match = LttJson.Str(el, "match"),
        Gas = LttJson.Str(el, "gas").Trim().ToUpperInvariant(),
        MinMm = LttJson.Num(el, "min_mm") ?? 0,
        MaxMm = LttJson.Num(el, "max_mm") ?? DefaultMaxMm,
        Score = LttJson.Num(el, "score") ?? 0,
        Note = LttJson.Str(el, "note"),
    };

    /// <summary>machines.json "ltt_variant_rules" massiiv; puuduv või vale tüüp → tühi loend.</summary>
    public static List<LttVariantRule> ListFromJson(JsonElement el)
        => el.ValueKind == JsonValueKind.Array
            ? el.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Object).Select(FromJson).ToList()
            : new List<LttVariantRule>();

    public static List<Dictionary<string, object?>> ListToJson(IEnumerable<LttVariantRule>? rules)
        => (rules ?? Enumerable.Empty<LttVariantRule>()).Where(r => r != null).Select(r => r.ToJson()).ToList();
}

/// <summary>"ltt_boost.kk_size_table" kirje: LTT materjal (1.0038 / 1.4301 / AlMg3 …) × paksus min_mm…max_mm → KK piir k (× t).</summary>
public sealed class LttKkSizeEntry
{
    public string Material { get; set; } = string.Empty;
    public double MinMm { get; set; }
    public double MaxMm { get; set; } = LttVariantRule.DefaultMaxMm;
    public double K { get; set; } = 1.0;

    public LttKkSizeEntry Clone() => new() { Material = Material, MinMm = MinMm, MaxMm = MaxMm, K = K };
    public Dictionary<string, object?> ToJson() => new() { ["material"] = Material, ["min_mm"] = MinMm, ["max_mm"] = MaxMm, ["k"] = K };
    public static LttKkSizeEntry FromJson(JsonElement el) => new()
    {
        Material = LttJson.Str(el, "material").Trim(),
        MinMm = LttJson.Num(el, "min_mm") ?? 0,
        MaxMm = LttJson.Num(el, "max_mm") ?? LttVariantRule.DefaultMaxMm,
        K = LttJson.Num(el, "k") ?? 1.0,
    };
}

/// <summary>"ltt_boost.pierce_fallback" kirje: kui LTT reas torkeaeg puudub (−1 või ≤ 1 ms, nt paks O2 sensoriga PierceLine),
/// kasutatakse gaasi ja paksuse järgi seda torkeaega s (sekundites, torkekordajata).</summary>
public sealed class LttPierceFallbackEntry
{
    public string Gas { get; set; } = string.Empty;
    public double MinMm { get; set; }
    public double MaxMm { get; set; } = LttVariantRule.DefaultMaxMm;
    public double S { get; set; }

    public LttPierceFallbackEntry Clone() => new() { Gas = Gas, MinMm = MinMm, MaxMm = MaxMm, S = S };
    public Dictionary<string, object?> ToJson() => new() { ["gas"] = Gas, ["min_mm"] = MinMm, ["max_mm"] = MaxMm, ["s"] = S };
    public static LttPierceFallbackEntry FromJson(JsonElement el) => new()
    {
        Gas = LttJson.Str(el, "gas").Trim().ToUpperInvariant(),
        MinMm = LttJson.Num(el, "min_mm") ?? 0,
        MaxMm = LttJson.Num(el, "max_mm") ?? LttVariantRule.DefaultMaxMm,
        S = LttJson.Num(el, "s") ?? 0,
    };
}

/// <summary>
/// „boost”-mudeli parameetrid (machines.json "ltt_boost", spetsifikatsioon 2.7.16 ptk 1.3.2 ja 1.3.4). Iga kontuuri c kohta:
/// <code>
/// t_c = feed_factor·L/v + pierce_factor·torge (puudumisel pierce_fallback) + nurgad·(v/a_n + corner_s) + v/a_s + contour_s
///     + lead_in_factor·L_peale/v_GK + corner_cool_factor·nurgad·jahutus(rida)
/// t_detail = Σ t_c + (rapid_m_min &gt; 0 ja ≥ 2 kontuuri ? 0,7124·√(n·W·H)/v_kiirkäik : 0)
/// </code>
/// a_n = corner_accel, a_s = start_accel (0 = corner_accel); materjalil <see cref="RowAccelMaterials"/>-is piirab LTT rea
/// kiirendus. Klass "size": KK, kui ava ≤ k·t (k = <see cref="KkSizeTable"/> ?? <see cref="KkSizeFactor"/>), MK ainult
/// <see cref="MkSizeFactor"/> &gt; k korral. Puuduv võti = koodi vaikeväärtus (siin); tarnitud väärtused on machines.json-is.
/// </summary>
public sealed class LttBoostParams
{
    public const double DefaultCornerAccel = 12.0;
    public const double DefaultContourS = 0.4;
    /// <summary>Kiirkäigu hinnang √(n·W·H) juhuslike punktide keskmise tee kordajana (Beardwood–Halton–Hammersley konstant).</summary>
    public const double RapidBhhConstant = 0.7124;

    /// <summary>Nurga kiirendus m/s² (v/a nurga kohta).</summary>
    public double CornerAccel { get; set; } = DefaultCornerAccel;
    /// <summary>Kontuuri alguse kiirendus m/s²; 0 = <see cref="CornerAccel"/>.</summary>
    public double StartAccel { get; set; }
    /// <summary>Püsikulu nurga kohta s.</summary>
    public double CornerS { get; set; }
    /// <summary>Kontuuri lisaaeg s (torge-sisse/välja, pea liikumine).</summary>
    public double ContourS { get; set; } = DefaultContourS;
    /// <summary>Lõikeaja kordaja (× L/v).</summary>
    public double FeedFactor { get; set; } = 1.0;
    /// <summary>LTT torkeaja kordaja.</summary>
    public double PierceFactor { get; set; } = 1.0;
    /// <summary>Pealesõidu kordaja (× L_peale / v_GK); 0 = pealesõit välja.</summary>
    public double LeadInFactor { get; set; }
    /// <summary>Detaili sisese kiirkäigu efektiivne kiirus m/min; 0 = välja.</summary>
    public double RapidMMin { get; set; }
    /// <summary>KK piir × t (auk on KK, kui kasti suurim külg ≤ k·t).</summary>
    public double KkSizeFactor { get; set; } = 1.0;
    /// <summary>MK piir × t; 0 (või ≤ k) = MK-d ei kasutata.</summary>
    public double MkSizeFactor { get; set; }
    /// <summary>Valikuline KK piir materjali × paksuse järgi (esimene sobiv kirje võidab <see cref="KkSizeFactor"/> üle).</summary>
    public List<LttKkSizeEntry> KkSizeTable { get; set; } = new();
    /// <summary>Torke varuväärtus gaasi × paksuse järgi, kui LTT torge puudub (esimene sobiv kirje).</summary>
    public List<LttPierceFallbackEntry> PierceFallback { get; set; } = new();
    /// <summary>Nurgajahutuse kordaja (× nurgad × LST rea fs_corner_cool_s); 0 = välja.</summary>
    public double CornerCoolFactor { get; set; }
    /// <summary>LTT materjalid (nt AlMg3), millel LTT rea kiirendus piirab nurga ja kontuuri alguse kiirendust.</summary>
    public List<string> RowAccelMaterials { get; set; } = new();

    /// <summary>Arvuväljade JSON-võti, vahemik (väljaspool = ConfigValidatori viga) ja koodi vaikeväärtus.</summary>
    public static readonly (string Key, double Min, double Max, double Default)[] NumberRanges =
    {
        ("corner_accel", 0.1, 100, DefaultCornerAccel),
        ("start_accel", 0, 100, 0),
        ("corner_s", 0, 2, 0),
        ("contour_s", 0, 5, DefaultContourS),
        ("feed_factor", 0.5, 2, 1.0),
        ("pierce_factor", 0, 5, 1.0),
        ("lead_in_factor", 0, 10, 0),
        ("rapid_m_min", 0, 400, 0),
        ("kk_size_factor", 0, 10, 1.0),
        ("mk_size_factor", 0, 20, 0),
        ("corner_cool_factor", 0, 5, 0),
    };
    /// <summary>kk_size_table[].k vahemik.</summary>
    public const double KkTableMin = 0, KkTableMax = 10;
    /// <summary>pierce_fallback[].s vahemik (s).</summary>
    public const double PierceFallbackMin = 0, PierceFallbackMax = 60;
    /// <summary>Kõik "ltt_boost" objekti võtmed (tundmatu võti = validaatori hoiatus).</summary>
    public static readonly string[] Keys = NumberRanges.Select(r => r.Key).Concat(new[] { "kk_size_table", "pierce_fallback", "row_accel_materials" }).ToArray();

    public static LttBoostParams CodeDefaults() => new();

    public LttBoostParams Clone() => new()
    {
        CornerAccel = CornerAccel, StartAccel = StartAccel, CornerS = CornerS, ContourS = ContourS, FeedFactor = FeedFactor,
        PierceFactor = PierceFactor, LeadInFactor = LeadInFactor, RapidMMin = RapidMMin, KkSizeFactor = KkSizeFactor,
        MkSizeFactor = MkSizeFactor, CornerCoolFactor = CornerCoolFactor,
        KkSizeTable = (KkSizeTable ?? new()).Where(e => e != null).Select(e => e.Clone()).ToList(),
        PierceFallback = (PierceFallback ?? new()).Where(e => e != null).Select(e => e.Clone()).ToList(),
        RowAccelMaterials = (RowAccelMaterials ?? new()).ToList(),
    };

    /// <summary>Arvutuskindel kuju: mitte-lõplik arv → vaikeväärtus, vahemikust väljas → vahemiku servale (validaator annab vea,
    /// aga arvutus ei jagu nulliga), tühjad loendid, materjalide tühikud. Tagastab sama eksemplari.</summary>
    public LttBoostParams Normalize()
    {
        foreach (var (key, min, max, def) in NumberRanges)
        {
            double v = Get(key);
            if (!double.IsFinite(v)) v = def;
            Set(key, Math.Clamp(v, min, max));
        }
        KkSizeTable = (KkSizeTable ?? new()).Where(e => e != null).ToList();
        foreach (var e in KkSizeTable)
        {
            e.Material = (e.Material ?? string.Empty).Trim();
            e.K = double.IsFinite(e.K) ? Math.Clamp(e.K, KkTableMin, KkTableMax) : 1.0;
        }
        PierceFallback = (PierceFallback ?? new()).Where(e => e != null).ToList();
        foreach (var e in PierceFallback)
        {
            e.Gas = (e.Gas ?? string.Empty).Trim().ToUpperInvariant();
            e.S = double.IsFinite(e.S) ? Math.Clamp(e.S, PierceFallbackMin, PierceFallbackMax) : 0;
        }
        RowAccelMaterials = (RowAccelMaterials ?? new()).Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return this;
    }

    /// <summary>KK piir k (× t): esimene <see cref="KkSizeTable"/> kirje, mille materjal (tõstutundetult) ja paksus
    /// (min ≤ t ≤ max) sobivad; muidu <see cref="KkSizeFactor"/>.</summary>
    public double KkFactorFor(string? lttMaterial, double thicknessMm)
    {
        foreach (var e in KkSizeTable ?? new())
            if (e != null && string.Equals(e.Material?.Trim(), lttMaterial?.Trim(), StringComparison.OrdinalIgnoreCase)
                && thicknessMm >= e.MinMm - 1e-9 && thicknessMm <= e.MaxMm + 1e-9)
                return e.K;
        return KkSizeFactor;
    }

    /// <summary>Torke varuväärtus s: esimene <see cref="PierceFallback"/> kirje, mille gaas (tühi = iga) ja paksus
    /// (min ≤ t ≤ max) sobivad; null, kui kirjet pole.</summary>
    public double? PierceFallbackFor(string? gas, double thicknessMm)
    {
        foreach (var e in PierceFallback ?? new())
            if (e != null && (e.Gas.Trim().Length == 0 || string.Equals(e.Gas.Trim(), (gas ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase))
                && thicknessMm >= e.MinMm - 1e-9 && thicknessMm <= e.MaxMm + 1e-9)
                return e.S;
        return null;
    }

    /// <summary>LTT materjal on <see cref="RowAccelMaterials"/>-is (tõstutundetult).</summary>
    public bool UsesRowAccel(string? lttMaterial)
        => !string.IsNullOrWhiteSpace(lttMaterial) && (RowAccelMaterials ?? new()).Any(s => string.Equals(s?.Trim(), lttMaterial.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>Arvuväli JSON-võtme järgi.</summary>
    public double Get(string key) => key switch
    {
        "corner_accel" => CornerAccel, "start_accel" => StartAccel, "corner_s" => CornerS, "contour_s" => ContourS,
        "feed_factor" => FeedFactor, "pierce_factor" => PierceFactor, "lead_in_factor" => LeadInFactor, "rapid_m_min" => RapidMMin,
        "kk_size_factor" => KkSizeFactor, "mk_size_factor" => MkSizeFactor, "corner_cool_factor" => CornerCoolFactor,
        _ => throw new ArgumentException($"tundmatu ltt_boost võti {key}", nameof(key)),
    };

    public void Set(string key, double value)
    {
        switch (key)
        {
            case "corner_accel": CornerAccel = value; break;
            case "start_accel": StartAccel = value; break;
            case "corner_s": CornerS = value; break;
            case "contour_s": ContourS = value; break;
            case "feed_factor": FeedFactor = value; break;
            case "pierce_factor": PierceFactor = value; break;
            case "lead_in_factor": LeadInFactor = value; break;
            case "rapid_m_min": RapidMMin = value; break;
            case "kk_size_factor": KkSizeFactor = value; break;
            case "mk_size_factor": MkSizeFactor = value; break;
            case "corner_cool_factor": CornerCoolFactor = value; break;
            default: throw new ArgumentException($"tundmatu ltt_boost võti {key}", nameof(key));
        }
    }

    // ── JSON (machines.json "ltt_boost") ─────────────────────────────────
    /// <summary>Kõik väljad (SerializeMachines kirjutab alati kogu objekti).</summary>
    public Dictionary<string, object?> ToJson()
    {
        var d = new Dictionary<string, object?>();
        foreach (var (key, _, _, _) in NumberRanges.Take(10)) d[key] = Get(key);
        d["kk_size_table"] = (KkSizeTable ?? new()).Where(e => e != null).Select(e => e.ToJson()).ToList();
        d["pierce_fallback"] = (PierceFallback ?? new()).Where(e => e != null).Select(e => e.ToJson()).ToList();
        d["corner_cool_factor"] = CornerCoolFactor;
        d["row_accel_materials"] = (RowAccelMaterials ?? new()).ToList();
        return d;
    }

    /// <summary>Leebe lugemine (vana või käsitsi muudetud fail käivitub): objekt puudub / vale tüüp → koodi vaikeväärtused;
    /// vale tüübiga väli → selle välja vaikeväärtus (ConfigValidator märgib vea). Tulemus on normaliseeritud.</summary>
    public static LttBoostParams FromJson(JsonElement el)
    {
        var p = new LttBoostParams();
        if (el.ValueKind != JsonValueKind.Object) return p;
        foreach (var (key, _, _, def) in NumberRanges)
            p.Set(key, LttJson.Num(el, key) ?? def);
        if (el.TryGetProperty("kk_size_table", out var kk) && kk.ValueKind == JsonValueKind.Array)
            p.KkSizeTable = kk.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Object).Select(LttKkSizeEntry.FromJson).ToList();
        if (el.TryGetProperty("pierce_fallback", out var pf) && pf.ValueKind == JsonValueKind.Array)
            p.PierceFallback = pf.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Object).Select(LttPierceFallbackEntry.FromJson).ToList();
        if (el.TryGetProperty("row_accel_materials", out var ra) && ra.ValueKind == JsonValueKind.Array)
            p.RowAccelMaterials = ra.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString() ?? string.Empty).ToList();
        return p.Normalize();
    }
}

/// <summary>machines.json LTT võtmete leebe lugemine (arv või invariantse arvuga tekst; muu → null).</summary>
internal static class LttJson
{
    public static double? Num(JsonElement el, string key)
    {
        if (el.ValueKind != JsonValueKind.Object || !el.TryGetProperty(key, out var v)) return null;
        return v.ValueKind switch
        {
            JsonValueKind.Number when v.TryGetDouble(out var d) && double.IsFinite(d) => d,
            JsonValueKind.String when double.TryParse(v.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && double.IsFinite(d) => d,
            _ => null,
        };
    }

    public static string Str(JsonElement el, string key)
    {
        if (el.ValueKind != JsonValueKind.Object || !el.TryGetProperty(key, out var v)) return string.Empty;
        return v.ValueKind == JsonValueKind.String ? v.GetString() ?? string.Empty : string.Empty;
    }
}
