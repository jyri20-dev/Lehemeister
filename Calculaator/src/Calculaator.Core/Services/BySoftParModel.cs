using System.Globalization;
using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.Core.Services;

/// <summary>
/// BySofti PAR-mudel (2.7.16, allikas <see cref="CutTimeSources.BySoftPar"/>): detaili lõikeaeg BySofti PAR-failide
/// tehnoloogiakomplektide kiirustest ja torkeaegadest (spetsifikatsioon ptk 1.4.3):
/// <code>
/// t = Σ_c [ L/(k_v·v_S) + tp_S + c_pierce + nurgad·v_S/a_corner + v_S/a_start + c_contour ] + c_part
/// </code>
/// Komplekt S: välispiir → S0; auk → BySofti reeglistiku (ByFiber_&lt;gaas&gt;.box) järgi: lähim reegli paksus ≤ t (muidu
/// lähim), vahemik annab komplekti (OpMode1 → S0, OpMode2 → S1, OpMode4 → S3); sobiva vahemiku või komplekti kiiruse
/// puudumisel S0. Reegli tõlgendus on valitav (<see cref="BySoftParParams.RuleO2Source"/>, <see cref="BySoftParParams.RuleUpperBound"/>,
/// <see cref="BySoftParParams.RuleDiameter"/>; 2.7.16 = own / exclusive / bbox, 2.7.17 vaikimisi own / inclusive / area –
/// mõõdetud BySofti programmidel; "n2" on valitav, aga alles pärast O2 konstantide ümbersobitust, vt <see cref="HoleDiameter"/>, <see cref="RuleGas"/>, <see cref="MatchRule"/>). Paksuste vahel 1/v ja torge lineaarselt; kuni 1 mm väljaspool PAR-paksusi
/// lähim (Extrapolated), kaugemal allikas ei kehti. Puhas arvutus (ainult Core).
/// </summary>
public static class BySoftParModel
{
    /// <summary>PAR-paksuste servast kuni nii kaugel (mm) kasutatakse lähimat paksust (märgitud „ekstrapoleeritud”).</summary>
    public const double EdgeMm = 1.0;
    public const double ThicknessTol = 0.001;

    public static BySoftParResult? PartTime(BySoftParTable? par, BySoftParParams? p, string machineId, string family, string gas, double t,
        IReadOnlyList<ContourInfo> contours)
        => PartTime(par, p, machineId, family, gas, t, contours, out _);

    /// <param name="reason">Miks allikas ei kehti (tühi, kui tulemus on olemas).</param>
    public static BySoftParResult? PartTime(BySoftParTable? par, BySoftParParams? p, string machineId, string family, string gas, double t,
        IReadOnlyList<ContourInfo> contours, out string reason)
    {
        reason = string.Empty;
        if (par == null) { reason = "PAR-vahemälu puudub"; return null; }
        if (p == null || !p.IsValid) { reason = $"masinal {machineId} pole PAR-mudeli parameetreid"; return null; }
        if (string.IsNullOrWhiteSpace(family)) { reason = "materjal pole BySofti perekonnas"; return null; }
        if (string.IsNullOrWhiteSpace(gas)) { reason = "gaas teadmata"; return null; }
        if (contours == null || contours.Count == 0) { reason = "kontuurid puuduvad"; return null; }
        var levels = par.Thicknesses(machineId, family, gas);
        if (levels.Count == 0) { reason = $"PAR: {machineId} {family} {gas} ridu pole"; return null; }

        var br = Bracket(levels, t);
        if (br == null)
        {
            reason = $"PAR: {family} {gas} {F(t)} mm väljaspool PAR-paksusi ({F(levels[0].T)}–{F(levels[^1].T)} mm)";
            return null;
        }
        var (lo, hi, w, extrapolated) = br.Value;

        // Komplekti kiirus (mm/min) ja torge (s) paksusel t; null = komplekti kiirus puudub (mõlemal naaberpaksusel peab olema).
        (double V, double Tp)? SetAt(int s)
        {
            if (!lo.Sets.TryGetValue(s, out var a) || !(a.SpeedMmMin > 0)) return null;
            if (!hi.Sets.TryGetValue(s, out var b) || !(b.SpeedMmMin > 0)) return null;
            double inv = Lerp(1.0 / a.SpeedMmMin, 1.0 / b.SpeedMmMin, w);
            return (1.0 / inv, Lerp(Math.Max(0, a.PierceS), Math.Max(0, b.PierceS), w));
        }
        var s0 = SetAt(0);
        if (s0 == null) { reason = $"PAR: {family} {gas} {F(t)} mm S0 kiirus puudub"; return null; }

        var rules = par.RuleThicknesses(machineId, RuleGas(par, machineId, gas, p));
        var ruleLevel = RuleLevel(rules, t);
        bool inclusive = p.InclusiveUpper;
        var result = new BySoftParResult
        {
            Family = family, Gas = gas, ThicknessMm = t, FromThicknessMm = lo.T, ToThicknessMm = hi.T,
            Interpolated = w > 0 && w < 1 && lo.T != hi.T, Extrapolated = extrapolated,
            S0SpeedMmMin = p.KV * s0.Value.V, S0PierceS = s0.Value.Tp + p.CPierce,
        };
        var cache = new Dictionary<int, (double V, double Tp)?>();
        foreach (var c in contours)
        {
            int set = 0;
            if (!c.IsOuter && ruleLevel != null)
            {
                double d = HoleDiameter(c, p.RuleDiameter);
                var rule = MatchRule(ruleLevel, d, inclusive);
                if (rule == null) result.FallbackToS0++;
                else set = rule.Set;
            }
            (double V, double Tp)? vs;
            if (set == 0) vs = s0;
            else
            {
                if (!cache.TryGetValue(set, out vs)) cache[set] = vs = SetAt(set);
                if (vs == null) { set = 0; vs = s0; result.FallbackToS0++; }
            }
            var (v, tp) = vs!.Value;
            double vMmS = p.KV * v / 60.0;          // lõikeliige: efektiivne kiirus mm/s
            double vMS = v / 60000.0;               // nurga ja kontuuri alguse liige: PAR kiirus m/s (spetsifikatsioon ptk 1.4.3)
            result.CutS += Math.Max(0, c.LengthMm) / vMmS;
            result.PierceS += tp + p.CPierce;
            result.MotionS += Math.Max(0, c.CornerCount) * vMS / p.ACorner + vMS / p.AStart;
            result.ExtraS += p.CContour;
            result.LengthMm += Math.Max(0, c.LengthMm);
            result.SetCounts[Math.Clamp(set, 0, 7)]++;
            AddFile(result, lo.Sets.GetValueOrDefault(set) ?? lo.Sets.GetValueOrDefault(0));
            AddFile(result, hi.Sets.GetValueOrDefault(set) ?? hi.Sets.GetValueOrDefault(0));
        }
        result.ExtraS += p.CPart;
        return result;
    }

    private static void AddFile(BySoftParResult r, BySoftParRow? row)
    {
        if (row != null && row.File.Length > 0 && !r.Files.Contains(row.File)) r.Files.Add(row.File);
    }

    /// <summary>Reeglistiku tase paksusel t: suurim reegli paksus ≤ t, muidu väikseim; null, kui reegleid pole.</summary>
    public static IReadOnlyList<BySoftRuleRow>? RuleLevel(IReadOnlyList<(double T, List<BySoftRuleRow> Rules)> levels, double t)
    {
        if (levels.Count == 0) return null;
        (double T, List<BySoftRuleRow> Rules)? best = null;
        foreach (var l in levels)
            if (l.T <= t + ThicknessTol) best = l;
        return (best ?? levels[0]).Rules;
    }

    /// <summary>Komplekt, mille reeglistik annab augule (välispiir S0); -1 = reeglit pole (→ S0). <paramref name="p"/> = reegli
    /// tõlgendus (par_model rule_*); puudub → <see cref="BySoftParParams"/> vaikeväärtused.</summary>
    public static int RuleSet(BySoftParTable par, string machineId, string gas, double t, ContourInfo c, BySoftParParams? p = null)
    {
        if (c.IsOuter) return 0;
        p ??= new BySoftParParams();
        var level = RuleLevel(par.RuleThicknesses(machineId, RuleGas(par, machineId, gas, p)), t);
        return level == null ? -1 : MatchRule(level, HoleDiameter(c, p.RuleDiameter), p.InclusiveUpper)?.Set ?? -1;
    }

    /// <summary>
    /// Ava läbimõõt reegli jaoks. "area" = pindalaekvivalent 2·√(A/π) (BySofti programmidel 98,1 % → 99,8 % komplektidest õige
    /// STAR12 N2 puhul, piirdekasti suurem külg 97,2 %: pikk kitsas pilu või diagonaalis ava ei ole „suur”); pindala teadmata
    /// (0: avatud joon, vana projektifail) → piirdekasti suurem külg.
    /// </summary>
    public static double HoleDiameter(ContourInfo c, string? mode)
    {
        if (string.Equals(mode, BySoftParParams.DiameterArea, StringComparison.OrdinalIgnoreCase) && c.AreaMm2 > 0 && double.IsFinite(c.AreaMm2))
            return 2 * Math.Sqrt(c.AreaMm2 / Math.PI);
        return c.MaxSideMm;
    }

    /// <summary>
    /// Gaas, mille reeglistikku ava komplekti valikuks kasutatakse: O2 + <see cref="BySoftParParams.RuleO2Source"/> = n2 → N2
    /// (kui masinal N2 reegleid on), muidu kalkulatsiooni gaas.
    /// </summary>
    public static string RuleGas(BySoftParTable par, string machineId, string gas, BySoftParParams? p)
    {
        if (p != null && string.Equals(gas?.Trim(), "O2", StringComparison.OrdinalIgnoreCase)
            && string.Equals(p.RuleO2Source, BySoftParParams.O2N2, StringComparison.OrdinalIgnoreCase)
            && par.RuleThicknesses(machineId, "N2").Count > 0)
            return "N2";
        return gas ?? string.Empty;
    }

    /// <summary>
    /// Reegel, mis läbimõõdule d sobib. Exclusive (2.7.16): tabeli järjekorras esimene From ≤ d &lt; To. Inclusive (BySoft): From ≤ d ≤ To;
    /// piiril (d = To = järgmise From) sobivad mõlemad ja võidab madalam (väikseim From, siis väikseim To) – tabeli järjekorrast sõltumatult.
    /// </summary>
    public static BySoftRuleRow? MatchRule(IReadOnlyList<BySoftRuleRow> level, double d, bool inclusiveUpper)
    {
        if (!inclusiveUpper)
        {
            foreach (var r in level) if (r.Contains(d, false)) return r;
            return null;
        }
        BySoftRuleRow? best = null;
        foreach (var r in level)
        {
            if (!r.Contains(d, true)) continue;
            if (best == null || r.FromMm < best.FromMm || (r.FromMm == best.FromMm && (r.ToMm ?? double.MaxValue) < (best.ToMm ?? double.MaxValue)))
                best = r;
        }
        return best;
    }

    /// <summary>Naaberpaksused: täpne (sama, sama, 0), vahel (lo, hi, w) või kuni <see cref="EdgeMm"/> servast lähim (Extrapolated).</summary>
    public static ((double T, Dictionary<int, BySoftParRow> Sets) Lo, (double T, Dictionary<int, BySoftParRow> Sets) Hi, double W, bool Extrapolated)?
        Bracket(IReadOnlyList<(double T, Dictionary<int, BySoftParRow> Sets)> levels, double t)
    {
        if (levels.Count == 0) return null;
        foreach (var l in levels)
            if (Math.Abs(l.T - t) <= ThicknessTol) return (l, l, 0.0, false);
        for (int i = 0; i + 1 < levels.Count; i++)
            if (t > levels[i].T && t < levels[i + 1].T)
                return (levels[i], levels[i + 1], (t - levels[i].T) / (levels[i + 1].T - levels[i].T), false);
        var edge = t < levels[0].T ? levels[0] : levels[^1];
        return Math.Abs(edge.T - t) <= EdgeMm + ThicknessTol ? (edge, edge, 0.0, true) : null;
    }

    /// <summary>
    /// Gaas PAR-ajale, kui kalkulatsiooni gaas on automaatne ja kalibreering gaasi ei andnud: valitud gaas, kui sellega on
    /// PAR-read paksuse jaoks; muidu esimene gaas järjekorras N2, O2, AIR, millega on (kuni 1 mm servani); muidu tühi.
    /// </summary>
    public static string ResolveGas(BySoftParTable? par, string machineId, string family, double t, string? requested)
    {
        if (par == null || string.IsNullOrWhiteSpace(family)) return string.Empty;
        var req = (requested ?? string.Empty).Trim().ToUpperInvariant();
        if (req.Length > 0) return Bracket(par.Thicknesses(machineId, family, req), t) != null ? req : string.Empty;
        foreach (var g in new[] { "N2", "O2", "AIR" })
            if (Bracket(par.Thicknesses(machineId, family, g), t) != null) return g;
        return string.Empty;
    }

    /// <summary>PAR-kihi kontrollvalimi täpsus (par_accuracy) kasutatud PAR-paksustel: suurim MdAPE; null, kui kihti pole.</summary>
    public static BySoftParAccuracy? Accuracy(IReadOnlyList<BySoftParAccuracy>? table, string machineId, BySoftParResult r)
    {
        if (table == null || table.Count == 0) return null;
        BySoftParAccuracy? worst = null;
        foreach (var a in table)
        {
            if (!Same(a.MachineId, machineId) || !Same(a.Family, r.Family) || !Same(a.Gas, r.Gas)) continue;
            if (Math.Abs(a.ThicknessMm - r.FromThicknessMm) > ThicknessTol && Math.Abs(a.ThicknessMm - r.ToThicknessMm) > ThicknessTol) continue;
            if (worst == null || a.HoldoutMdapePct > worst.HoldoutMdapePct) worst = a;
        }
        return worst;
    }

    private static bool Same(string? a, string? b) => string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);
    private static double Lerp(double a, double b, double w) => a + (b - a) * w;
    private static string F(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);
}
