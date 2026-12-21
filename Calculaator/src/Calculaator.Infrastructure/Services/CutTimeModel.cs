using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.Infrastructure.Services;

/// <summary>
/// Kalibreeritud lõikeaeg ühe detaili kohta:
///   aeg_min = perimeeter_mm / v + läbistused × t_läbistus / 60 + t_detail / 60
/// Koefitsiendid tulevad ConfigData/cut_time_calibration.json-ist (BySofti arvutatud lõikeaja järgi sobitatud,
/// vt tools/cut_time_calibration). Otsing: masin × materjaliperekond × gaas × paksus; paksuste vahel
/// lineaarne interpolatsioon (sekundit/mm, t_läbistus, t_detail). Ei ekstrapoleerita: kalibreeritud vahemiku
/// servast kuni EdgeClampMm väljas kasutatakse lähima kihi koefitsiente, kaugemal tehnoloogiareegleid; mõlemal
/// juhul on aeg märgitud kalibreerimata ja Lookup tagastab põhjuse.
/// </summary>
public static class CutTimeModel
{
    private const double ThicknessTol = 0.001;

    /// <summary>
    /// Kalibreeritud paksuste servast kuni nii kaugel (mm) kasutatakse lähima kihi koefitsiente (kalibreerimata).
    /// BySofti andmetel (must teras N2 0,8–1 mm, O2 4 mm, roostevaba 0,8 mm, alumiinium 1–1,5 mm) on lähima kihi
    /// mediaanviga 13–42 %, tehnoloogiareeglitel 125–390 %; 2 mm kaugusel (O2 3 mm → 5 mm) enam mitte.
    /// </summary>
    public const double EdgeClampMm = 1.0;

    /// <summary>Kiht, mille kontrollvalimi mediaanviga on sellest suurem, on vihjes märgitud madala täpsusega.</summary>
    public const double LowConfidenceMdapePct = 25.0;

    // ── Laadimine ────────────────────────────────────────────────────────────

    public static CutTimeCalibration Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var cal = new CutTimeCalibration
        {
            Fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json)))[..12],
        };
        if (root.TryGetProperty("provenance", out var prov) && prov.ValueKind == JsonValueKind.Object)
        {
            cal.Source = Str(prov, "source");
            cal.DateFrom = Str(prov, "date_from");
            cal.DateTo = Str(prov, "date_to");
            cal.Generated = Str(prov, "generated");
            cal.RecentFrom = Str(prov, "recent_from");
            cal.ProgramsUsed = (int)(Num(prov, "programs_used") ?? 0);
        }
        if (root.TryGetProperty("material_rules", out var rules) && rules.ValueKind == JsonValueKind.Array)
        {
            foreach (var r in rules.EnumerateArray())
            {
                cal.MaterialRules.Add(new CutTimeMaterialRule
                {
                    Family = Str(r, "family"),
                    MarkRegex = Str(r, "mark_regex"),
                    Groups = r.TryGetProperty("groups", out var g) && g.ValueKind == JsonValueKind.Array
                        ? g.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x.Length > 0).ToList()
                        : new(),
                    Note = Str(r, "note"),
                });
            }
        }
        if (root.TryGetProperty("entries", out var entries) && entries.ValueKind == JsonValueKind.Array)
        {
            foreach (var e in entries.EnumerateArray())
            {
                var entry = new CutTimeCalibrationEntry
                {
                    MachineId = Str(e, "machine_id"),
                    Family = Str(e, "family"),
                    Gas = Str(e, "gas"),
                    ThicknessMm = Num(e, "thickness_mm") ?? 0,
                    CutSpeedMmMin = Num(e, "cut_speed_mm_min") ?? 0,
                    PierceTimeSec = Num(e, "pierce_time_s") ?? 0,
                    PartTimeSec = Num(e, "part_time_s") ?? 0,
                    N = (int)(Num(e, "n") ?? 0),
                    NRecent = (int)(Num(e, "n_recent") ?? 0),
                    DateFrom = Str(e, "date_from"),
                    DateTo = Str(e, "date_to"),
                    HoldoutMdapePct = Num(e, "holdout_mdape_pct"),
                    HoldoutWithin15Pct = Num(e, "holdout_within15_pct"),
                    Disabled = e.TryGetProperty("disabled", out var dis) && dis.ValueKind == JsonValueKind.True,
                };
                // Vigane rida (kiirus puudub) ei tohi anda lõpmatut ega negatiivset aega.
                if (entry.CutSpeedMmMin > 0 && entry.ThicknessMm > 0 && entry.PierceTimeSec >= 0 && entry.PartTimeSec >= 0
                    && entry.MachineId.Length > 0 && entry.Family.Length > 0)
                    cal.Entries.Add(entry);
            }
        }
        // 2.7.16: BySofti PAR-mudeli parameetrid, lehe konstant sobitusel, PAR-kihtide täpsus ja masinapõhine päritolu.
        if (root.TryGetProperty("par_model", out var parModel) && parModel.ValueKind == JsonValueKind.Object)
        {
            foreach (var m in parModel.EnumerateObject())
            {
                if (m.Value.ValueKind != JsonValueKind.Object || m.Name.Trim().Length == 0) continue;
                var p = new BySoftParParams();
                p.KV = Num(m.Value, "k_v") ?? p.KV;
                p.ACorner = Num(m.Value, "a_corner") ?? p.ACorner;
                p.AStart = Num(m.Value, "a_start") ?? p.AStart;
                p.CPierce = Num(m.Value, "c_pierce") ?? p.CPierce;
                p.CContour = Num(m.Value, "c_contour") ?? p.CContour;
                p.CPart = Num(m.Value, "c_part") ?? p.CPart;
                // 2.7.17 nc N1: ava-reeglite tõlgendus; puuduv või tundmatu väärtus = koodi vaikeväärtus.
                p.RuleO2Source = BySoftParParams.NormalizeO2Source(Str(m.Value, "rule_o2_source"), p.RuleO2Source);
                p.RuleUpperBound = BySoftParParams.NormalizeUpperBound(Str(m.Value, "rule_upper_bound"), p.RuleUpperBound);
                p.RuleDiameter = BySoftParParams.NormalizeDiameter(Str(m.Value, "rule_diameter"), p.RuleDiameter);
                cal.ParModel[m.Name.Trim()] = p;
            }
        }
        if (root.TryGetProperty("sheet_time_s", out var sheet) && sheet.ValueKind == JsonValueKind.Object)
            foreach (var m in sheet.EnumerateObject())
                if (m.Value.ValueKind == JsonValueKind.Number && m.Value.GetDouble() is var s && double.IsFinite(s) && s >= 0)
                    cal.SheetTimeS[m.Name.Trim()] = s;
        if (root.TryGetProperty("par_accuracy", out var acc) && acc.ValueKind == JsonValueKind.Array)
        {
            foreach (var a in acc.EnumerateArray())
            {
                if (a.ValueKind != JsonValueKind.Object || Num(a, "holdout_mdape_pct") is not { } mdape || Num(a, "thickness_mm") is not { } t) continue;
                cal.ParAccuracy.Add(new BySoftParAccuracy
                {
                    MachineId = Str(a, "machine_id"), Family = Str(a, "family"), Gas = Str(a, "gas"), ThicknessMm = t,
                    HoldoutMdapePct = mdape, N = (int)(Num(a, "n") ?? 0),
                });
            }
        }
        if (root.TryGetProperty("provenance_by_machine", out var pbm) && pbm.ValueKind == JsonValueKind.Object)
        {
            foreach (var m in pbm.EnumerateObject())
            {
                if (m.Value.ValueKind != JsonValueKind.Object) continue;
                var p = new CutTimeMachineProvenance
                {
                    Source = Str(m.Value, "source"), DateFrom = Str(m.Value, "date_from"), DateTo = Str(m.Value, "date_to"),
                    ProgramsUsed = (int)(Num(m.Value, "programs_used") ?? 0), Generated = Str(m.Value, "generated"),
                };
                if (m.Value.TryGetProperty("holdout_pooled", out var hp) && hp.ValueKind == JsonValueKind.Object)
                    foreach (var h in hp.EnumerateObject())
                        if (h.Value.ValueKind == JsonValueKind.Number) p.HoldoutPooled[h.Name] = h.Value.GetDouble();
                cal.ProvenanceByMachine[m.Name.Trim()] = p;
            }
        }
        return cal;
    }

    /// <summary>
    /// Masinad, mille kihid olid valitud gaasi kehtivuse („kas perekonda selle gaasiga praktikas lõigatakse”) alus ka teistele masinatele:
    /// 2.7.15 kalibreerimistabeli masin STAR12. Alates 2.7.26-st (L7: valitud gaas kehtib alati) <see cref="ResolveGas"/> seda ei kasuta;
    /// konstant jääb 2.7.15 kuldvektorite klassifikatsiooniks (tests/CutTime.Calibration, Golden2715.Classify). Teiste masinate kihid (2.7.16: FIBER1) olid alus ainult
    /// oma masinale, et nende lisamine ei muudaks teiste masinate tulemust – nt FIBER1 tsingitud N2 kihid ei tühista disc/laser1/gaas
    /// ega võtmeta star12 valitud O2-d (spetsifikatsioon ptk 1.4.1: disc, laser1, gaas = 2.7.15).
    /// </summary>
    public static readonly IReadOnlyList<string> GasPracticeMachines = new[] { "star12" };

    /// <summary>
    /// Kalibreerimistabel, mida masina <paramref name="machineId"/> lõikeaja otsing näeb (2.7.16): kui SELLE masina oma järjekorras
    /// (settings.json cut_time_source_by_machine) kalibreeringut pole, on tema kihid peidetud – nagu neid tabelis poleks. Nii annab
    /// profiil 2.7.15 (fiiber ["ltt","rules"]) FIBER1 kihtidega tarnitud tabeliga 2.7.15 tulemuse (gaas, reegel, allikatekst).
    /// Peidetakse ainult arvutatava masina kihid: teise masina järjekorra muutmine selle masina tulemust ei muuda.
    /// Võtmeta masinal, kalibreeringuga loendil või kihtideta masinal tagastatakse sama objekt.
    /// </summary>
    public static CutTimeCalibration? ForMachine(CutTimeCalibration? cal, AppSettings? settings, string? machineId)
    {
        if (cal == null || !CutTimeSources.HasMachineOrder(settings, machineId)
            || CutTimeSources.MachineListContains(settings, machineId, CutTimeSources.Calibration)
            || !cal.Entries.Any(e => Same(e.MachineId, machineId)))
            return cal;
        return new CutTimeCalibration
        {
            Source = cal.Source, DateFrom = cal.DateFrom, DateTo = cal.DateTo, Generated = cal.Generated, RecentFrom = cal.RecentFrom,
            ProgramsUsed = cal.ProgramsUsed, Fingerprint = cal.Fingerprint, MaterialRules = cal.MaterialRules,
            Entries = cal.Entries.Where(e => !Same(e.MachineId, machineId)).ToList(),
            ParModel = cal.ParModel, SheetTimeS = cal.SheetTimeS, ParAccuracy = cal.ParAccuracy,
            ProvenanceByMachine = cal.ProvenanceByMachine, Par = cal.Par,
        };
    }

    // ── Materjal ja gaas ─────────────────────────────────────────────────────

    /// <summary>Kalkulaatori materjal → kalibreerimisperekond (tühi = kalibreerimata/ebaselge).</summary>
    public static string ResolveFamily(CutTimeCalibration? cal, MaterialConfig mat)
    {
        if (cal == null) return string.Empty;
        string mark = mat.Mark ?? string.Empty;
        string group = (mat.Group ?? string.Empty).Trim();
        foreach (var rule in cal.MaterialRules)
        {
            bool markOk = string.IsNullOrWhiteSpace(rule.MarkRegex) || IsMatch(mark, rule.MarkRegex);
            bool groupOk = rule.Groups.Count == 0
                || rule.Groups.Any(g => string.Equals(g, group, StringComparison.OrdinalIgnoreCase));
            if (markOk && groupOk && (!string.IsNullOrWhiteSpace(rule.MarkRegex) || rule.Groups.Count > 0))
                return rule.Family ?? string.Empty;
        }
        return string.Empty;
    }

    public static string NormalizeGas(string? gas)
    {
        var g = (gas ?? string.Empty).Trim().ToUpperInvariant();
        return g is "N2" or "O2" or "AIR" ? g : string.Empty;
    }

    /// <summary>
    /// Lõikegaas otsinguks ja tehnoloogiareegli valikuks.
    /// Valitud gaas kehtib alati (2.7.26, Jüri L7: lõikeparameetrid valib operaator): puuduv kalibreeringukiht ei muuda gaasi, aeg
    /// tuleb siis kalibreerimata allikast ja see on allikatekstis märgitud. 2.7.15–2.7.17 asendas valitud gaasi automaatsega, kui
    /// perekonda selle gaasiga STAR12 kihtides (<see cref="GasPracticeMachines"/>) ei lõigatud (nt O2 roostevabal).
    /// Tühja gaasi (PricingService.Calculate täidab selle enne materjali soovitusega, <c>CutGasRecommendation</c>) lahendab
    /// praktika: automaatne = gaas, millega perekonda SELLEL masinal sellel paksusel viimase 12 kuu jooksul enim lõigati
    /// (NRecent, paksuste vahel kaalutud; kui värskeid andmeid pole, kogu periood); vahemikku kattev kiht on eelistatud
    /// servast kuni EdgeClampMm kaugusel olevale. Nt STAR12 must teras 8–15 mm: kuni 2025 O2, alates 2025. a teisest
    /// poolest valdavalt N2. Tühi, kui masinal pole selle perekonna kalibreeringut või paksus on kaugel: siis valitakse
    /// tehnoloogiareegel gaasist sõltumata, nagu enne gaasivalikut (teise masina gaas ei kandu üle).
    /// </summary>
    public static string ResolveGas(CutTimeCalibration? cal, string machineId, MaterialConfig mat, double thicknessMm, string? gas)
    {
        var requested = NormalizeGas(gas);
        if (cal == null) return requested;
        string family = ResolveFamily(cal, mat);
        if (family.Length == 0) return requested;
        // Operator/sales selection is authoritative; missing calibration must not change the gas.
        if (requested.Length > 0) return requested;

        var byGas = cal.Entries.Where(e => Same(e.Family, family) && Same(e.MachineId, machineId))
            .GroupBy(e => e.Gas.ToUpperInvariant()).ToList();
        bool useRecent = byGas.SelectMany(g => g).Any(e => e.NRecent > 0);
        double Count(CutTimeCalibrationEntry e) => useRecent ? e.NRecent : e.N;
        string Best(Func<IEnumerable<CutTimeCalibrationEntry>, double> weight) => byGas
            .Select(g => (Gas: g.Key, Weight: weight(g)))
            .Where(x => x.Weight >= 0)
            .OrderByDescending(x => x.Weight).ThenBy(x => x.Gas, StringComparer.Ordinal)
            .Select(x => x.Gas)
            .FirstOrDefault() ?? string.Empty;
        string inRange = Best(g => Bracket(g, thicknessMm) is { } b ? Lerp(Count(b.Lo), Count(b.Hi), b.W) : -1);
        return inRange.Length > 0 ? inRange : Best(g => NearestEdge(g, thicknessMm) is { } e ? Count(e) : -1);
    }

    // ── Otsing ───────────────────────────────────────────────────────────────

    public static CutTimeLookup Lookup(CutTimeCalibration? cal, string machineId, MaterialConfig mat, double thicknessMm, string? gas)
    {
        string requested = NormalizeGas(gas);
        if (cal == null || cal.Entries.Count == 0)
            return new CutTimeLookup(null, requested, "kalibreerimistabel puudub");

        string resolvedGas = ResolveGas(cal, machineId, mat, thicknessMm, gas);
        string family = ResolveFamily(cal, mat);
        // Valitud gaasi ei rakendatud (perekonda selle gaasiga ei lõigata): märge allika kirjeldusse.
        string note = requested.Length > 0 && requested != resolvedGas
            ? $"valitud {requested} ei kehti: {family} ei lõigata {requested}-ga, gaas automaatne"
              + (resolvedGas.Length > 0 ? $" ({resolvedGas})" : "")
            : string.Empty;
        if (family.Length == 0)
            return new CutTimeLookup(null, resolvedGas, $"materjal „{mat.Mark}” ({mat.Group}) pole kalibreeritud perekonnas", note);

        var forMachine = cal.Entries
            .Where(e => Same(e.MachineId, machineId) && Same(e.Family, family))
            .ToList();
        if (forMachine.Count == 0)
            return new CutTimeLookup(null, resolvedGas, $"masinal {machineId} pole {family} kalibreeringut", note);

        if (resolvedGas.Length == 0)
        {
            // Automaatne gaas ei leidnud ühtegi kihti, mis seda paksust kataks.
            double lo = forMachine.Min(e => e.ThicknessMm), hi = forMachine.Max(e => e.ThicknessMm);
            return new CutTimeLookup(null, resolvedGas,
                $"{family} {F(thicknessMm)} mm väljaspool kalibreeritud paksusi ({F(lo)}–{F(hi)} mm)", note);
        }

        var forGas = forMachine.Where(e => Same(e.Gas, resolvedGas)).ToList();
        if (forGas.Count == 0)
            return new CutTimeLookup(null, resolvedGas, $"{family} {resolvedGas}: masinal {machineId} kalibreering puudub", note);

        if (Bracket(forGas, thicknessMm) is { } bracket)
        {
            // Välja lülitatud kiht (disabled) jäetakse vahele: kalibreering seda paksust ei kata, järjekord läheb edasi.
            if (DisabledLayer(bracket.Lo, bracket.Hi) is { Length: > 0 } off)
                return new CutTimeLookup(null, resolvedGas, $"{family} {resolvedGas} {F(thicknessMm)} mm: kiht välja lülitatud", note, off);
            var match = MakeMatch(bracket, family, thicknessMm, clamped: false);
            return new CutTimeLookup(match, match.Gas, string.Empty, note);
        }

        double gLo = forGas.Min(e => e.ThicknessMm), gHi = forGas.Max(e => e.ThicknessMm);
        string outside = $"{family} {resolvedGas} {F(thicknessMm)} mm väljaspool kalibreeritud paksusi ({F(gLo)}–{F(gHi)} mm)";
        // Servast kuni EdgeClampMm: lähima kihi koefitsiendid (mitte ekstrapolatsioon), aeg jääb kalibreerimata.
        if (NearestEdge(forGas, thicknessMm) is { } edge)
        {
            if (DisabledLayer(edge, edge) is { Length: > 0 } off)
                return new CutTimeLookup(null, resolvedGas, $"{outside}; lähim kiht välja lülitatud", note, off);
            return new CutTimeLookup(MakeMatch((edge, edge, 0.0), family, thicknessMm, clamped: true), resolvedGas, outside, note);
        }
        return new CutTimeLookup(null, resolvedGas, outside, note);
    }

    /// <summary>Väljalülitatud kiht(id) kirjeldusena („fiiber must_teras N2 3 mm”); tühi, kui kumbki pole välja lülitatud.</summary>
    private static string DisabledLayer(CutTimeCalibrationEntry lo, CutTimeCalibrationEntry hi)
    {
        var off = new[] { lo, hi }.Distinct().Where(e => e.Disabled).ToList();
        return off.Count == 0 ? string.Empty
            : $"{lo.MachineId} {lo.Family} {lo.Gas} " + string.Join(", ", off.Select(e => F(e.ThicknessMm) + " mm"));
    }

    private static CutTimeCalibrationMatch MakeMatch(
        (CutTimeCalibrationEntry Lo, CutTimeCalibrationEntry Hi, double W) bracket, string family, double thicknessMm, bool clamped)
    {
        var (a, b, w) = bracket;
        double secPerMm = Lerp(60.0 / a.CutSpeedMmMin, 60.0 / b.CutSpeedMmMin, w);
        double? holdout = a.HoldoutMdapePct is null && b.HoldoutMdapePct is null
            ? null
            : Math.Max(a.HoldoutMdapePct ?? 0, b.HoldoutMdapePct ?? 0);
        return new CutTimeCalibrationMatch(
            a.MachineId, family, a.Gas, thicknessMm,
            CutSpeedMmMin: 60.0 / secPerMm,
            PierceTimeSec: Lerp(a.PierceTimeSec, b.PierceTimeSec, w),
            PartTimeSec: Lerp(a.PartTimeSec, b.PartTimeSec, w),
            Interpolated: !ReferenceEquals(a, b),
            FromThicknessMm: a.ThicknessMm, ToThicknessMm: b.ThicknessMm,
            N: Math.Min(a.N, b.N), HoldoutMdapePct: holdout,
            DateFrom: string.CompareOrdinal(a.DateFrom, b.DateFrom) <= 0 ? a.DateFrom : b.DateFrom,
            DateTo: string.CompareOrdinal(a.DateTo, b.DateTo) >= 0 ? a.DateTo : b.DateTo,
            Clamped: clamped);
    }

    /// <summary>Kalibreeritud vahemiku lähim servakiht, kui paksus on sellest väljas kuni EdgeClampMm; muidu null.</summary>
    private static CutTimeCalibrationEntry? NearestEdge(IEnumerable<CutTimeCalibrationEntry> entries, double t)
    {
        var list = entries.OrderBy(e => e.ThicknessMm).ToList();
        if (list.Count == 0) return null;
        var edge = t < list[0].ThicknessMm ? list[0] : t > list[^1].ThicknessMm ? list[^1] : null;
        return edge != null && Math.Abs(edge.ThicknessMm - t) <= EdgeClampMm + ThicknessTol ? edge : null;
    }

    private static (CutTimeCalibrationEntry Lo, CutTimeCalibrationEntry Hi, double W)? Bracket(
        IEnumerable<CutTimeCalibrationEntry> entries, double t)
    {
        var list = entries.OrderBy(e => e.ThicknessMm).ToList();
        foreach (var e in list)
            if (Math.Abs(e.ThicknessMm - t) <= ThicknessTol)
                return (e, e, 0.0);
        for (int i = 0; i + 1 < list.Count; i++)
        {
            var a = list[i];
            var b = list[i + 1];
            if (t > a.ThicknessMm && t < b.ThicknessMm)
                return (a, b, (t - a.ThicknessMm) / (b.ThicknessMm - a.ThicknessMm));
        }
        return null;
    }

    private static bool IsMatch(string text, string pattern)
    {
        try
        {
            return Regex.IsMatch(text, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(200));
        }
        catch (Exception ex) when (ex is ArgumentException or RegexMatchTimeoutException)
        {
            return false; // vigane reegel JSON-is ei tohi kalkulatsiooni peatada; materjal jääb kalibreerimata
        }
    }

    private static double Lerp(double a, double b, double w) => a + (b - a) * w;

    private static bool Same(string? a, string? b)
        => string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);

    private static string F(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);

    private static string Str(JsonElement e, string name)
        => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    private static double? Num(JsonElement e, string name)
        => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;
}

/// <summary>
/// Otsingu tulemus: kalibreering (Match) või põhjus, miks seda pole. Match koos põhjusega = lähim kiht vahemiku
/// servast kuni EdgeClampMm väljas (Match.Clamped, kalibreerimata). Note = valitud gaasi ei rakendatud.
/// DisabledLayer = kiht leiti, aga see on välja lülitatud (disabled): Match on null ja allikas läheb järgmise juurde.
/// </summary>
public sealed record CutTimeLookup(CutTimeCalibrationMatch? Match, string Gas, string Reason, string Note = "", string DisabledLayer = "");

public sealed record CutTimeCalibrationMatch(
    string MachineId, string Family, string Gas, double ThicknessMm,
    double CutSpeedMmMin, double PierceTimeSec, double PartTimeSec,
    bool Interpolated, double FromThicknessMm, double ToThicknessMm,
    int N, double? HoldoutMdapePct, string DateFrom, string DateTo,
    bool Clamped = false)
{
    /// <summary>Lõikeaeg ühe detaili kohta minutites (ilma seadistuse ja lehe vahetuseta).</summary>
    public double PartMinutes(double perimeterMm, int pierces)
        => perimeterMm / CutSpeedMmMin + Math.Max(1, pierces) * PierceTimeSec / 60.0 + PartTimeSec / 60.0;

    /// <summary>Madala täpsuse lävi % (Seaded low_accuracy_mdape_pct; vaikimisi 25 = <see cref="CutTimeModel.LowConfidenceMdapePct"/>).</summary>
    public double LowAccuracyThresholdPct { get; init; } = CutTimeModel.LowConfidenceMdapePct;

    /// <summary>Kihi kontrollvalimi mediaanviga on üle läve (vaikimisi 25 %, nt roostevaba N2 2 mm).</summary>
    public bool LowConfidence => HoldoutMdapePct is { } e && e > LowAccuracyThresholdPct;

    /// <summary>Kasutatud kiht (või kihtide vahemik) koos päritolu ja kontrollveaga.</summary>
    public string Layer
    {
        get
        {
            var ci = CultureInfo.InvariantCulture;
            string where = Interpolated
                ? $"{Family} {Gas} {ThicknessMm.ToString("0.##", ci)} mm, interpoleeritud {FromThicknessMm.ToString("0.##", ci)}–{ToThicknessMm.ToString("0.##", ci)} mm"
                : $"{Family} {Gas} {FromThicknessMm.ToString("0.##", ci)} mm";
            string err = HoldoutMdapePct is { } e
                ? $", kontrollvalimi mediaanviga {e.ToString("0.#", ci)} %" + (LowConfidence ? " – madal täpsus" : "")
                : "";
            return $"{MachineId} {where} (BySoft {DateFrom}…{DateTo}, n={N}{err})";
        }
    }

    public string Description => Clamped ? $"kalibreerimata: lähim kiht {Layer}" : $"kalibreeritud: {Layer}";
}
