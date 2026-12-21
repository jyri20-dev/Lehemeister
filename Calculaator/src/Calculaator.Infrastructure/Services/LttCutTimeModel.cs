using System.Globalization;
using System.Text.RegularExpressions;
using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.Infrastructure.Services;

/// <summary>
/// Lõikeaeg TruTops LTT tabelist (loikeparameetrid.rpt), sobitatud TruTops Calculate'i detailiaegade järgi
/// (20 detaili, AlMg3 2 mm, STAR12: mediaanviga 1,0 %, max 12 %).
///
/// Rea valik: masina LTT grupp × võimsus (machines.json ltt_group / ltt_power_w) × materjal (perekonna järgi:
/// must teras → 1.0038, roostevaba → 1.4301, alumiinium → AlMg3, vask → Cu, messing → CuZn, titaan → Ti,
/// tsingitud → 1.0038) × gaas (valitud; masina vaikegaas; praktika gaas BySofti kalibreeringust, millega seda
/// perekonda sellel masinal sellel paksusel enim lõigatakse; automaatne: N2 kui selle paksuse jaoks on N2 rida,
/// muidu O2; titaanil argoon) × paksus (täpne või kahe lähima rea vahel interpoleeritud; kuni
/// <see cref="EdgeClampMm"/> väljaspool vahemikku lähim rida, mis on märgitud Clamped ja aega ei anna).
/// Toru- ja tollitabelid jäetakse välja. Duplikaatidest (sama grupp/võimsus/materjal/paksus/gaas, erinev
/// objektiiv/protsess/variant) valitakse deterministlikult: variant 1, materialStandard 0 &lt; 3 &lt; muu, masina
/// eelistatud objektiiv, grupi sagedasim objektiiv, protsess S0, väikseim id.
///
/// Aeg detaili kohta (sekundites), iga kontuuri c kohta:
///   klass: välispiir → GK; auk: TruTopsi reeglistiku (trutops_rules.json, TcRegelwerk m_flaeche_min_* cm²) järgi pindalast:
///          A ≥ GK_min → GK, A ≥ MK_min → MK, muidu KK (A &lt; KK_min → KK + märkus); reeglistiku või pindala puudumisel varureegel
///          suurus = max(kasti laius, kõrgus): KK kui ≤ k_KK × t (vaikimisi 5), MK kui ≤ k_MK × t (15), muidu GK
///   t_lõige = L / v_klass (ettenihe m/min; MK puudumisel KK, KK puudumisel MK, siis GK)
///   torge = PCS (GK/MK) või PCS-red (KK) ms; puudumisel TNorm/TRed, siis _Tops (reeglistiku optionPCS = 0, nt TC16 GAAS
///           „Standaard”: TNorm/TRed enne PCS-i). Väärtus ≤ 1 ms (0 või 1 ms, FinEsti
///           loodud TC44 ridadel kohatäide) loetakse määramata (<see cref="PlaceholderPierceMs"/>); kui klassil ei ole
///           ühtegi torkeaega, on torge 0 ja detail märgitakse „torkeaeg puudub” (LttPartTime.PierceMissing) – aeg ei ole
///           siis puhas LTT aeg. Interpoleeritud paksusel peab torge olema mõlemal real.
///   nurgad: iga suunamuutus ≥ 20° maksab mudelis "stop" v/a (täispeatus; a = masina "nurga kiirendus", sobitatud 1,8 m/s²:
///           TruTops arvestab 13 m/min juures ≈ 0,12 s nurga kohta; LTT enda kiirendus 6–10 m/s² alahindab 3–6×) ja mudelis
///           "cycle" v/a_rida + c (a_rida = LTT rea m_schnBeschleu GK-l / m_schnBeschleuRed MK/KK-l, jerk arvestamata;
///           c = masina ltt_corner_cycle_s, vaikimisi 0,09 s = TcNCZyklus „0,1 s klass”); kumb on õige, otsustab Jüri teine näidis
///   kontuuri algus/lõpp: mudelis "stop" üks nurgakulu v/a, mudelis "cycle" kiirendus 0 → v (v/a_rida, tsüklikuluta; 20 detaili
///           sobitus: tsükkel ainult nurkades) + kontuuri lisaaeg (vaikimisi 0 s; 20 detaili sobitus: mediaan 1,0 %, keskmine −0,1 %, max 12 %)
///   pealesõit: reeglistiku m_anfahrWeg_klass / v (või vRed, kui m_anfahrRed) ainult lipuga ltt_lead_in (vaikimisi väljas)
///   t = Σ (t_lõige + torge + t_pealesõit + nurgad × t_nurk + t_algus + lisaaeg); kiirkäiku detaili sees ja NC-tsükleid 25/37 ei arvestata.
/// </summary>
public static class LttCutTimeModel
{
    public const double ThicknessTol = 0.01;
    /// <summary>Vahemiku servast kuni nii kaugel (mm) leitakse lähim rida (Clamped: näidatakse, aega ei arvutata).</summary>
    public const double EdgeClampMm = 1.0;
    public const double DefaultKkFactor = 5.0;
    public const double DefaultMkFactor = 15.0;
    public const double DefaultCornerAccelMs2 = 1.8;
    public const double DefaultContourOverheadS = 0.0;
    /// <summary>NC-tsükli püsikulu nurga kohta mudelis "cycle" (TcNCZyklus 10053 tsüklid 7/8/9/15/16/17/21: 0,092…0,110 s).</summary>
    public const double DefaultCornerCycleS = 0.09;
    /// <summary>Kaare kiiruse piirang v ≤ √(a·r): sobitusel ei parandanud, jääb välja lülitatuks.</summary>
    public const bool UseArcLimit = false;
    /// <summary>
    /// Torkeaeg (ms) kuni selle väärtuseni on kohatäide, mitte mõõdetud aeg: tabelis esinevad ainult 0 ja 1 ms
    /// (TC44 24 kW ridadel m_einstTPCSRed = 1 ms 73 real 78-st, päris väärtus on _Tops veerus); väikseim päris torge on üle 1 ms.
    /// </summary>
    public const double PlaceholderPierceMs = 1.0;

    // ── Materjal ─────────────────────────────────────────────────────────────

    private static readonly (string Ltt, string Regex, string Note)[] MarkRules =
    {
        ("", @"kumm|\bpom\b|plastik|polüst|tsink\b|nikkel|pronks|ramax", ""),
        ("Ti", @"titaan|\bTi\b|\bgrade\s?[125]\b|\bTi6Al4V\b", ""),
        ("AlMg3", @"\bAW[\s-]?\d{4}|alumiinium|\bAlMg", ""),
        ("1.4301", @"\b(EN\s?)?1[.,]4\d{3}|AISI\s?-?[34]\d\d|\b253\s?MA\b|roostevaba", ""),
        ("1.0038", @"\+Z\b|\+AZ|\+ZE|\+ZM|DX5\dD|S\d{3}GD|\bZM\d", "tsingitud = must teras LTT-s"),
        ("CuZn", @"messing|CuZn|CW[56]\d\d[LN]|\bMS\s?\d\d", ""),
        ("Cu", @"\bvask|CW0\d\dA|CuOf|OF-Cu|\bCu\b", ""),
    };

    /// <summary>Kalkulaatori materjal → LTT materjalinimi (1.0038, 1.4301, AlMg3, Cu, CuZn, Ti); tühi = LTT-s puudub.</summary>
    public static string ResolveMaterial(MaterialConfig mat, out string note)
    {
        note = string.Empty;
        string mark = mat.Mark ?? string.Empty;
        string group = (mat.Group ?? string.Empty).Trim().ToLowerInvariant();
        foreach (var (ltt, pattern, ruleNote) in MarkRules)
        {
            if (!IsMatch(mark, pattern)) continue;
            note = ruleNote;
            return ltt;
        }
        return group switch
        {
            "must_teras" => "1.0038",
            "alumiinium" => "AlMg3",
            _ => string.Empty, // roostevaba grupp ilma roostevaba margita, eri, tundmatu: LTT-s puudub
        };
    }

    public static bool IsMapped(MachineConfig machine)
        => machine.LttEnabled && !string.IsNullOrWhiteSpace(machine.LttGroup) && machine.LttPowerW > 0;

    /// <summary>LTT gaasinimi kalkulaatori gaasist ("" / N2 / O2 / AIR).</summary>
    public static string ToLttGas(string? gas)
    {
        var g = (gas ?? string.Empty).Trim().ToUpperInvariant();
        return g is "N2" or "O2" or "AIR" or "AR" ? g : string.Empty;
    }

    // ── Otsing ───────────────────────────────────────────────────────────────

    /// <summary>Grupi/võimsuse lehe- ja meetrilised read, millel on GK ettenihe (ainult need on kasutatavad).</summary>
    public static List<CuttingParameterRow> UsableRows(CuttingParameterTable table, string group, int powerW)
        => table.Rows.Where(r => Same(r.Group, group) && r.PowerW == powerW && !r.IsTube && !r.IsInchTable && r.FeedGK is > 0).ToList();

    /// <param name="practiceGas">Gaas, millega seda materjali sellel masinal sellel paksusel praktikas lõigatakse
    /// (BySofti kalibreering, <c>CutTimeModel.ResolveGas</c>); kehtib ainult automaatsel valikul (valitud ja masina
    /// vaikegaas on ees). Kui praktika gaasiga rida puudub, valitakse N2/O2 ja allikasse jääb märkus.</param>
    /// <remarks>2.7.16: ridade allikas masina <see cref="MachineConfig.LttTableSource"/> järgi ("rpt" = <paramref name="table"/>.Rows,
    /// "lst" = <see cref="CuttingParameterTable.Lst"/>; LST-ridade puudumisel rpt + <see cref="UnverifiedPrefix"/>). Boost-mudelis
    /// järjestatakse duplikaadid <see cref="MachineConfig.LttVariantRules"/> ja <see cref="CuttingParameterRow.PracticeCount"/> järgi.</remarks>
    public static LttLookup Lookup(CuttingParameterTable? table, MachineConfig machine, MaterialConfig mat, double thicknessMm, string? gas,
        string? practiceGas = null)
    {
        string requested = ToLttGas(gas);
        string practice = ToLttGas(practiceGas);
        // Tühi rpt-tabel (cutting_parameters.json puudub, ltt_lst.json on) on „tabel puudub” masinale, kes loeb rpt-ridu
        // (2.7.15 tekst ja käitumine); ltt_table_source "lst" masinale ainult siis, kui ka LST-tabel on tühi.
        bool lstSource = LttTableSources.Normalize(machine.LttTableSource) == LttTableSources.Lst;
        if (table == null || (table.Rows.Count == 0 && !(lstSource && (table.Lst?.Rows.Count ?? 0) > 0)))
            return new LttLookup(null, requested, "LTT tabel puudub");
        if (!IsMapped(machine))
            return new LttLookup(null, requested, $"masin {machine.Id} pole LTT grupiga seotud");

        string material = ResolveMaterial(mat, out string note);
        if (material.Length == 0)
            return new LttLookup(null, requested, $"materjal „{mat.Mark}” ({mat.Group}) pole LTT tabelis");

        // Ridade allikas: rpt (2.7.15) või kohalik LST-tabel; LST-ridade puudumisel grupil/võimsusel rpt + „LTT kontrollimata”.
        var sourceTable = table;
        List<CuttingParameterRow> groupRows;
        if (lstSource)
        {
            var lstRows = table.Lst != null ? UsableRows(table.Lst, machine.LttGroup, machine.LttPowerW) : new List<CuttingParameterRow>();
            if (lstRows.Count > 0)
            {
                groupRows = lstRows;
                sourceTable = table.Lst!;
            }
            else
            {
                groupRows = UsableRows(table, machine.LttGroup, machine.LttPowerW);
                note = Join(LstMissingNote, note);
            }
        }
        else
            groupRows = UsableRows(table, machine.LttGroup, machine.LttPowerW);
        if (groupRows.Count == 0)
            return new LttLookup(null, requested, $"LTT grupis {machine.LttGroup} {Kw(machine.LttPowerW)} pole lehetabeli ridu", note);
        // Boost-mudel: duplikaatide eelistus muster-reeglite ja LST praktika järgi; calculate = 2.7.15 järjekord.
        bool boostModel = LttModels.Normalize(machine.LttModel) == LttModels.Boost;
        var variant = boostModel
            ? new VariantOrder(machine.LttVariantRules ?? new List<LttVariantRule>())
            : null;
        var candidates = groupRows.Where(r => Same(r.Material, material)).ToList();
        if (candidates.Count == 0)
            return new LttLookup(null, requested, $"LTT {machine.LttGroup} {Kw(machine.LttPowerW)}: materjalil {material} pole ridu", note);

        var lensFrequency = groupRows.Where(r => r.LensInch is > 0).GroupBy(r => r.LensInch!.Value).ToDictionary(g => g.Key, g => g.Count());
        double? preferredLens = machine.LttLensInch is > 0 ? machine.LttLensInch : null;

        // Gaas: valitud, kui selle gaasiga rida katab paksuse; muidu masina vaikegaas; muidu praktika gaas
        // (BySofti kalibreering); muidu automaatne (N2 enne O2, titaanil argoon).
        var byGas = candidates.GroupBy(r => r.Gas).ToDictionary(g => g.Key, g => g.ToList());
        string machineGas = ToLttGas(machine.LttGas);
        string[] auto = Same(material, "Ti") ? new[] { "AR", "N2", "O2", "AIR" } : new[] { "N2", "O2", "AR", "AIR" };
        var order = requested.Length > 0 ? new List<string> { requested }
            : new[] { machineGas, practice }.Concat(auto).Where(g => g.Length > 0).Distinct().ToList();
        string chosen = string.Empty;
        LttMatch? match = null;
        foreach (var g in order)
        {
            if (!byGas.TryGetValue(g, out var rows)) continue;
            var m = MatchThickness(rows, thicknessMm, preferredLens, lensFrequency, clamp: false, variant, g);
            if (m == null) continue;
            chosen = g; match = m;
            break;
        }
        if (match == null)
        {
            // Ükski gaas ei kata paksust: lähim rida kuni EdgeClampMm servast (näitamiseks, aega ei anna).
            foreach (var g in order)
            {
                if (!byGas.TryGetValue(g, out var rows)) continue;
                var m = MatchThickness(rows, thicknessMm, preferredLens, lensFrequency, clamp: true, variant, g);
                if (m == null) continue;
                chosen = g; match = m;
                break;
            }
            double lo = candidates.Min(r => r.ThicknessMm), hi = candidates.Max(r => r.ThicknessMm);
            string gases = string.Join("/", byGas.Keys.OrderBy(k => k, StringComparer.Ordinal));
            string reason = $"LTT {machine.LttGroup} {Kw(machine.LttPowerW)} {material}: paksus {F(thicknessMm)} mm väljaspool ridu ({F(lo)}–{F(hi)} mm, {gases})";
            if (requested.Length > 0 && !byGas.ContainsKey(requested))
                reason = $"LTT {machine.LttGroup} {Kw(machine.LttPowerW)} {material} {F(thicknessMm)} mm: valitud gaasiga {requested} rida puudub (saadaval {gases})";
            return new LttLookup(match, chosen.Length > 0 ? chosen : requested, reason, note);
        }
        if (requested.Length > 0 && requested != chosen)
            note = Join(note, $"valitud {requested} ei kehti: {material} {F(thicknessMm)} mm LTT-s {requested}-ga puudub, gaas {chosen}");
        else if (requested.Length == 0 && machineGas.Length == 0 && practice.Length > 0 && practice != chosen)
            note = Join(note, $"praktikas {practice} (BySoft), LTT {machine.LttGroup} {Kw(machine.LttPowerW)} {material} {F(thicknessMm)} mm {practice}-ga puudub, gaas {chosen}");
        // TC44 rpt kohatäite märkus („LTT kontrollimata” → CalcResult.LttUnverified → lõppkontroll H18) ainult 2.7.16 mudeli masinal
        // (ltt_table_source lst või ltt_model boost). Profiil 2.7.15 (calculate + rpt) jääb 2.7.15 allikatekstiga ja LttUnverified = false –
        // muidu hoiataks lõppkontroll Laser 1 O2-ridadel ka „TruTops Calculate ühilduvas” profiilis (integratsioonikontroll, laine 1 leid 1).
        // Aeg, gaas, reegel ja rida on mõlemas profiilis samad.
        if (lstSource || boostModel) note = Join(note, PlaceholderRowNote(match));
        match.Group = machine.LttGroup;
        match.PowerW = machine.LttPowerW;
        match.Material = material;
        match.Gas = chosen;
        match.ThicknessMm = thicknessMm;
        match.TableFingerprint = sourceTable.Fingerprint;
        return new LttLookup(match, chosen, string.Empty, note);
    }

    /// <summary>Rühmadevaheline leping (2.7.16 ptk 7.5): LTT aeg, mille andmed ei ole kontrollitud (LST-tabel puudub,
    /// TC44 rpt kohatäide). w1-bysoft teeb sellest CalcResult.LttUnverified, lõppkontroll reegli H18.</summary>
    public const string UnverifiedPrefix = "LTT kontrollimata";
    /// <summary><see cref="LttLookup.Note"/>: masin on ltt_table_source "lst", aga LST-tabelis pole selle grupi/võimsuse ridu.</summary>
    public const string LstMissingNote = UnverifiedPrefix + ": LST-tabel puudub, kasutatud rpt";

    /// <summary>rpt TC44 rida, mille nimes on „-O2”, aga gaas ei ole O2 (FinEsti kohatäide: nimi O2, gaas ja kiirused N2):
    /// „LTT kontrollimata: rea nimi O2, gaas N2 (TC44 rpt kohatäide)”; muidu tühi. <see cref="Lookup"/> lisab selle ainult
    /// ltt_table_source "lst" või ltt_model "boost" masinal (profiil 2.7.15 jääb 2.7.15 tekstiga).</summary>
    public static string PlaceholderRowNote(LttMatch match)
    {
        foreach (var r in match.Interpolated ? new[] { match.RowLo, match.RowHi } : new[] { match.RowLo })
        {
            if (string.Equals(r.Source, "LST", StringComparison.OrdinalIgnoreCase)) continue;
            if (!Same(r.Group, "TC44")) continue;
            if (r.Name.IndexOf("-O2", StringComparison.OrdinalIgnoreCase) < 0 || Same(r.Gas, "O2")) continue;
            string g = r.Gas.Length > 0 ? r.Gas : "?";
            return $"{UnverifiedPrefix}: rea nimi O2, gaas {g} (TC44 rpt kohatäide)";
        }
        return string.Empty;
    }

    /// <summary>Boost-mudeli duplikaatide eelistus (<see cref="MachineConfig.LttVariantRules"/>); null = 2.7.15 järjekord.</summary>
    private sealed record VariantOrder(IReadOnlyList<LttVariantRule> Rules);

    private static LttMatch? MatchThickness(List<CuttingParameterRow> rows, double t, double? preferredLens,
        IReadOnlyDictionary<double, int> lensFrequency, bool clamp, VariantOrder? variant = null, string gas = "")
    {
        var byT = rows.GroupBy(r => Math.Round(r.ThicknessMm, 3)).OrderBy(g => g.Key).ToList();
        if (byT.Count == 0) return null;
        // Duplikaatide paksus = rühma (rea) paksus: variandi reegli min_mm/max_mm kehtib selle rea paksusele.
        CuttingParameterRow Best(IGrouping<double, CuttingParameterRow> dup) => variant == null
            ? OrderDuplicates(dup, preferredLens, lensFrequency).First()
            : OrderDuplicates(dup, preferredLens, lensFrequency, variant.Rules, gas, dup.Key).First();

        var exact = byT.FirstOrDefault(g => Math.Abs(g.Key - t) <= ThicknessTol);
        if (exact != null)
        {
            var row = Best(exact);
            return new LttMatch(row, row, 0, interpolated: false, clamped: false);
        }
        if (clamp)
        {
            var edge = t < byT[0].Key ? byT[0] : t > byT[^1].Key ? byT[^1] : null;
            if (edge == null || Math.Abs(edge.Key - t) > EdgeClampMm + ThicknessTol) return null;
            var row = Best(edge);
            return new LttMatch(row, row, 0, interpolated: false, clamped: true);
        }
        for (int i = 0; i + 1 < byT.Count; i++)
        {
            if (t > byT[i].Key && t < byT[i + 1].Key)
            {
                var lo = Best(byT[i]); var hi = Best(byT[i + 1]);
                double w = (t - byT[i].Key) / (byT[i + 1].Key - byT[i].Key);
                return new LttMatch(lo, hi, w, interpolated: true, clamped: false);
            }
        }
        return null;
    }

    /// <summary>Duplikaatide deterministlik järjekord (esimene võidab).</summary>
    public static IOrderedEnumerable<CuttingParameterRow> OrderDuplicates(IEnumerable<CuttingParameterRow> rows, double? preferredLens,
        IReadOnlyDictionary<double, int> lensFrequency)
        => rows
            .OrderByDescending(r => r.LttVariant == 1)
            .ThenBy(r => r.MaterialStandard switch { 0 => 0, 3 => 1, _ => 2 })
            .ThenByDescending(r => preferredLens is { } p && r.LensInch is { } l && Math.Abs(l - p) < 0.05)
            .ThenByDescending(r => r.LensInch is { } l && lensFrequency.TryGetValue(l, out var n) ? n : 0)
            .ThenByDescending(r => r.ProcessCode == "S0")
            .ThenBy(r => r.Id);

    /// <summary>Boost-mudeli duplikaatide järjekord (esimene võidab): Σ sobivate <paramref name="rules"/> score kahanevalt
    /// (<see cref="LttVariantRule.Applies"/>: nimi regex IgnoreCase | CultureInvariant 200 ms, gaas, paksus; vigane regex jäetakse
    /// vahele), siis <see cref="CuttingParameterRow.PracticeCount"/> kahanevalt (LST praktika), siis 2.7.15 järjekord
    /// (<see cref="OrderDuplicates(IEnumerable{CuttingParameterRow}, double?, IReadOnlyDictionary{double, int})"/>).</summary>
    public static IOrderedEnumerable<CuttingParameterRow> OrderDuplicates(IEnumerable<CuttingParameterRow> rows, double? preferredLens,
        IReadOnlyDictionary<double, int> lensFrequency, IReadOnlyList<LttVariantRule>? rules, string? gas, double thicknessMm)
        => rows
            .OrderByDescending(r => LttVariantRule.TotalScore(rules, r.Name, gas, thicknessMm))
            .ThenByDescending(r => r.PracticeCount)
            .ThenByDescending(r => r.LttVariant == 1)
            .ThenBy(r => r.MaterialStandard switch { 0 => 0, 3 => 1, _ => 2 })
            .ThenByDescending(r => preferredLens is { } p && r.LensInch is { } l && Math.Abs(l - p) < 0.05)
            .ThenByDescending(r => r.LensInch is { } l && lensFrequency.TryGetValue(l, out var n) ? n : 0)
            .ThenByDescending(r => r.ProcessCode == "S0")
            .ThenBy(r => r.Id);

    // ── Aeg ──────────────────────────────────────────────────────────────────

    /// <summary>Varureegel: klass suurima küljemõõdu järgi (≤ kk × t → KK, ≤ mk × t → MK, muidu GK); välispiir GK.</summary>
    public static LttContourClass Classify(ContourInfo c, double thicknessMm, double kkFactor, double mkFactor)
    {
        if (c.IsOuter) return LttContourClass.GK;
        double size = c.MaxSideMm;
        double t = Math.Max(thicknessMm, 0.1);
        if (size <= kkFactor * t) return LttContourClass.KK;
        if (size <= mkFactor * t) return LttContourClass.MK;
        return LttContourClass.GK;
    }

    /// <summary>Klass TruTopsi reeglistiku pindalapiiride järgi (cm² → mm²): välispiir GK; A ≥ GK_min → GK; A ≥ MK_min → MK;
    /// muidu KK. Reeglistiku või pindala (<see cref="ContourInfo.AreaMm2"/> = 0) puudumisel varureegel 5×t / 15×t.</summary>
    public static LttContourClass Classify(ContourInfo c, LttRule? rule, double thicknessMm, double kkFactor, double mkFactor)
        => Classify(c, rule, thicknessMm, kkFactor, mkFactor, out _, out _);

    /// <param name="byArea">Klass tuli pindalareeglist (mitte varureeglist).</param>
    /// <param name="belowKk">Pindala on alla reeglistiku KK piiri (TruTopsi käitumine teadmata; klass KK).</param>
    public static LttContourClass Classify(ContourInfo c, LttRule? rule, double thicknessMm, double kkFactor, double mkFactor,
        out bool byArea, out bool belowKk)
    {
        byArea = false; belowKk = false;
        if (c.IsOuter) return LttContourClass.GK;
        if (rule == null || !(c.AreaMm2 > 0) || !(rule.AreaMinGkCm2 > 0))
            return Classify(c, thicknessMm, kkFactor, mkFactor);
        byArea = true;
        double a = c.AreaMm2;
        if (a >= rule.AreaMinGkCm2 * 100.0) return LttContourClass.GK;
        if (a >= rule.AreaMinMkCm2 * 100.0) return LttContourClass.MK;
        belowKk = rule.AreaMinKkCm2 > 0 && a < rule.AreaMinKkCm2 * 100.0;
        return LttContourClass.KK;
    }

    /// <summary>Klass "size" (TruTops Boost, 2.7.16): välispiir GK; auk KK, kui kasti suurim külg ≤ k·max(t, 0,1); muidu MK, kui
    /// <paramref name="mkFactor"/> &gt; k ja suurim külg ≤ mk·t; muidu GK (MK vaikimisi välja: mk = 0).</summary>
    public static LttContourClass ClassifyBySize(ContourInfo c, double thicknessMm, double kFactor, double mkFactor)
    {
        if (c.IsOuter) return LttContourClass.GK;
        double t = Math.Max(thicknessMm, 0.1);
        double size = c.MaxSideMm;
        if (size <= kFactor * t) return LttContourClass.KK;
        if (mkFactor > kFactor && size <= mkFactor * t) return LttContourClass.MK;
        return LttContourClass.GK;
    }

    /// <summary>Nurgakulu sekundites: "stop" → v/a_nurk; "cycle" → v/a_rida + c (a_rida puudumisel nagu "stop").</summary>
    public static double CornerTimeS(double vMs, LttMatch match, LttContourClass cls, LttTimeOptions options)
        => StartTimeS(vMs, match, cls, options) + (options.CornerModel == LttCornerModels.Cycle && match.AccelMs2(cls) > 0 ? Math.Max(0, options.CornerCycleS) : 0);

    /// <summary>Kontuuri alguse kulu (kiirendus 0 → v): "stop" → v/a_nurk (= nurgakulu); "cycle" → v/a_rida ilma tsüklikuluta
    /// (20 detaili sobitus: NC-tsükli konstant kehtib nurkades, kontuuri kohta konstant sobitub 0-ga).</summary>
    public static double StartTimeS(double vMs, LttMatch match, LttContourClass cls, LttTimeOptions options)
    {
        double aStop = options.CornerAccelMs2 > 0 ? options.CornerAccelMs2 : DefaultCornerAccelMs2;
        if (options.CornerModel != LttCornerModels.Cycle) return vMs / aStop;
        double aRow = match.AccelMs2(cls);
        return vMs / (aRow > 0 ? aRow : aStop);
    }

    /// <summary>Reeglistiku pealesõit mm klassi järgi (m_anfahrWeg_*).</summary>
    public static double LeadInMm(LttRule rule, LttContourClass cls)
        => cls switch { LttContourClass.KK => rule.AnfahrWegKk, LttContourClass.MK => rule.AnfahrWegMk, _ => rule.AnfahrWegGk };

    /// <summary>Pealesõit vähendatud ettenihkega (m_anfahrRed_*).</summary>
    public static bool LeadInReduced(LttRule rule, LttContourClass cls)
        => cls switch { LttContourClass.KK => rule.AnfahrRedKk, LttContourClass.MK => rule.AnfahrRedMk, _ => rule.AnfahrRedGk };

    /// <summary>Detaili aeg kontuuride kaupa; kontuurideta detailil kasuta <see cref="Core.Geometry.ContourGeometry.Estimate"/>.</summary>
    public static LttPartTime PartTime(LttMatch match, IReadOnlyList<ContourInfo> contours, double thicknessMm, LttTimeOptions options)
    {
        // 2.7.16 „boost” (ltt_model = boost): eraldi haru; "calculate" allpool on 2.7.15 kood muutmata (bitt-täpselt).
        if (LttModels.Normalize(options.Model) == LttModels.Boost)
            return PartTimeBoost(match, contours, thicknessMm, options);
        var rule = options.Rule;
        bool optionPcs = rule?.OptionPcs ?? true;
        var result = new LttPartTime { RuleId = rule?.Id ?? 0, RuleLabel = rule?.Label ?? string.Empty };
        foreach (var c in contours)
        {
            var cls = Classify(c, rule, thicknessMm, options.KkFactor, options.MkFactor, out bool byArea, out bool belowKk);
            if (rule != null && !c.IsOuter) { if (byArea) result.ClassByAreaCount++; else result.ClassFallbackCount++; }
            if (belowKk) result.BelowKkCount++;
            double v = match.FeedMmMin(cls);
            if (v <= 0) v = match.FeedMmMin(LttContourClass.GK);
            if (v <= 0) continue;
            double vMmS = v * 1000.0 / 60.0, vMs = v / 60.0;
            double cut = c.LengthMm / vMmS;
            // Torkeaeg puudub (kõik veerud määramata või kohatäide): torge 0 ja detail märgitakse – mitte vaikimisi väärtus.
            if (!match.HasPierce(cls, optionPcs)) result.AddMissingPierce(cls);
            double pierce = match.PierceMs(cls, optionPcs) / 1000.0;
            double corner = CornerTimeS(vMs, match, cls, options);
            double motion = c.CornerCount * corner + StartTimeS(vMs, match, cls, options) + Math.Max(0, options.ContourOverheadS);
            if (options.UseLeadIn && rule != null)
            {
                double lead = LeadInMm(rule, cls);
                if (lead > 0)
                {
                    double vRed = match.FeedRedMmMin(cls);
                    double vLead = LeadInReduced(rule, cls) && vRed > 0 ? vRed * 1000.0 / 60.0 : vMmS;
                    cut += lead / vLead;
                    result.LeadInS += lead / vLead;
                }
            }
            result.CutS += cut;
            result.PierceS += pierce;
            result.MotionS += motion;
            result.Corners += c.CornerCount;
            result.Add(cls, c.LengthMm);
        }
        return result;
    }

    /// <summary>
    /// „boost”-mudel (spetsifikatsioon 2.7.16 ptk 1.3.2), iga kontuuri c kohta (v = klassi ettenihe, v_s m/s, v_mm mm/s):
    /// <code>
    /// t_c = feed_factor·L/v_mm + pierce_factor·torge_LTT (puudumisel pierce_fallback(gaas, t), muidu 0 + „torge puudub”)
    ///     + nurgad·(v_s/a_n + corner_s) + v_s/a_s + contour_s
    ///     + lead_in_factor·L_peale(klass)/v_GK      (reeglistiku m_anfahrWeg; reeglistikuta LST rea fs_leadin_*; muidu 0)
    ///     + corner_cool_factor·nurgad·jahutus(rida)  (LST rea fs_corner_cool_s)
    /// t = Σ t_c + (rapid_m_min &gt; 0 ja ≥ 2 kontuuri ? 0,7124·√(n·W·H)/v_kiirkäik : 0), W×H = välispiiri (puudumisel suurim) kast
    /// </code>
    /// Klass: "size" → <see cref="ClassifyBySize"/> (k = kk_size_table ?? kk_size_factor); "rules_area" → reeglistiku pindala nagu
    /// 2.7.15. Torke varuväärtust torkekordajaga ei korrutata (see on mõõdetud jääk sekundites).
    /// Jaotus: CutS = lõige + pealesõit; PierceS = torge; MotionS = nurgad + algus + lisaaeg + jahutus + kiirkäik.
    /// </summary>
    private static LttPartTime PartTimeBoost(LttMatch match, IReadOnlyList<ContourInfo> contours, double thicknessMm, LttTimeOptions options)
    {
        var rule = options.Rule;
        bool optionPcs = rule?.OptionPcs ?? true;
        var b = (options.Boost ?? new LttBoostParams()).Clone().Normalize();
        string material = string.IsNullOrWhiteSpace(options.LttMaterial) ? match.Material : options.LttMaterial;
        bool bySize = LttClassModes.Normalize(options.ClassMode, LttModels.Boost) == LttClassModes.Size;
        double k = b.KkFactorFor(material, thicknessMm);
        bool rowAccel = b.UsesRowAccel(material);
        double? fallbackPierce = b.PierceFallbackFor(match.Gas, thicknessMm);
        double coolS = match.CornerCoolS;
        double vGkMmS = match.FeedMmMin(LttContourClass.GK) * 1000.0 / 60.0;
        var result = new LttPartTime { RuleId = rule?.Id ?? 0, RuleLabel = rule?.Label ?? string.Empty, IsBoost = true };
        int counted = 0;
        foreach (var c in contours)
        {
            LttContourClass cls;
            if (bySize)
                cls = ClassifyBySize(c, thicknessMm, k, b.MkSizeFactor);
            else
            {
                cls = Classify(c, rule, thicknessMm, options.KkFactor, options.MkFactor, out bool byArea, out bool belowKk);
                if (rule != null && !c.IsOuter) { if (byArea) result.ClassByAreaCount++; else result.ClassFallbackCount++; }
                if (belowKk) result.BelowKkCount++;
            }
            double v = match.FeedMmMin(cls);
            if (v <= 0) v = match.FeedMmMin(LttContourClass.GK);
            if (v <= 0) continue;
            counted++;
            double vMmS = v * 1000.0 / 60.0, vMs = v / 60.0;
            double cut = b.FeedFactor * c.LengthMm / vMmS;

            double pierce;
            if (match.HasPierce(cls, optionPcs))
                pierce = b.PierceFactor * match.PierceMs(cls, optionPcs) / 1000.0;
            else if (fallbackPierce is { } fs)
            {
                pierce = fs;
                result.FallbackPierceCount++;
            }
            else
            {
                pierce = 0;
                result.AddMissingPierce(cls);
            }

            double aN = b.CornerAccel;
            double aS = b.StartAccel > 0 ? b.StartAccel : b.CornerAccel;
            if (rowAccel && match.AccelMs2(cls) is var aRow && aRow > 0)
            {
                aN = Math.Min(aN, aRow);
                aS = Math.Min(aS, aRow);
            }
            double corners = c.CornerCount * (vMs / aN + b.CornerS);
            double start = vMs / aS + b.ContourS;

            double lead = 0;
            if (b.LeadInFactor > 0 && vGkMmS > 0)
            {
                double leadMm = rule != null ? LeadInMm(rule, cls) : match.RowLeadInMm(cls);
                if (leadMm > 0) lead = b.LeadInFactor * leadMm / vGkMmS;
            }
            double cool = b.CornerCoolFactor > 0 && coolS > 0 ? b.CornerCoolFactor * c.CornerCount * coolS : 0;

            result.CutS += cut + lead;
            result.LeadInS += lead;
            result.PierceS += pierce;
            result.MotionS += corners + start + cool;
            result.CoolS += cool;
            result.Corners += c.CornerCount;
            result.Add(cls, c.LengthMm);
        }
        if (b.RapidMMin > 0 && counted >= 2)
        {
            var box = contours.Where(c => c.IsOuter).OrderByDescending(c => c.BBoxWMm * c.BBoxHMm).FirstOrDefault()
                      ?? contours.OrderByDescending(c => c.BBoxWMm * c.BBoxHMm).First();
            double area = Math.Max(0, box.BBoxWMm) * Math.Max(0, box.BBoxHMm);
            double rapid = LttBoostParams.RapidBhhConstant * Math.Sqrt(counted * area) / (b.RapidMMin * 1000.0 / 60.0);
            result.RapidS = rapid;
            result.MotionS += rapid;
        }
        return result;
    }

    // ── Abi ──────────────────────────────────────────────────────────────────

    private static bool IsMatch(string text, string pattern)
    {
        try { return Regex.IsMatch(text, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(200)); }
        catch (Exception ex) when (ex is ArgumentException or RegexMatchTimeoutException) { return false; }
    }

    private static bool Same(string? a, string? b) => string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);
    private static string Join(string a, string b) => a.Length == 0 ? b : b.Length == 0 ? a : a + "; " + b;
    internal static string F(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);
    internal static string Kw(int powerW) => (powerW / 1000.0).ToString("0.#", CultureInfo.InvariantCulture) + " kW";
}

public enum LttContourClass { GK, MK, KK }

/// <summary>Aja mudeli seaded: klassipiirid (× paksus; varureegel), nurga kiirendus m/s², kontuuri lisaaeg s; lisaks
/// reeglistik (<see cref="Rule"/>: klass pindala järgi, torge optionPCS järgi, pealesõit), nurgamudel ("stop" / "cycle"),
/// NC-tsükli püsikulu ja pealesõidu lipp (machines.json ltt_corner_model, ltt_corner_cycle_s, ltt_lead_in).</summary>
public sealed record LttTimeOptions(double KkFactor, double MkFactor, double CornerAccelMs2, double ContourOverheadS)
{
    /// <summary>LTT rea reeglistik (trutops_rules.json); null = varureegel 5×t / 15×t, torge PCS ees, pealesõiduta.</summary>
    public LttRule? Rule { get; init; }
    /// <summary><see cref="LttCornerModels.Stop"/> (vaikimisi) või <see cref="LttCornerModels.Cycle"/>.</summary>
    public string CornerModel { get; init; } = LttCornerModels.Stop;
    /// <summary>NC-tsükli püsikulu nurga kohta s mudelis "cycle" (vaikimisi 0,09).</summary>
    public double CornerCycleS { get; init; } = LttCutTimeModel.DefaultCornerCycleS;
    /// <summary>Pealesõit (reeglistiku m_anfahrWeg) lõikepikkusesse; vaikimisi väljas.</summary>
    public bool UseLeadIn { get; init; }
    /// <summary>2.7.16: LTT ajamudel <see cref="LttModels.Calculate"/> (vaikimisi, 2.7.15 valem) või <see cref="LttModels.Boost"/>.</summary>
    public string Model { get; init; } = LttModels.Calculate;
    /// <summary>Boost-mudeli klassireegel (<see cref="LttClassModes"/>); tühi = mudeli vaikeväärtus. "calculate" ei kasuta seda.</summary>
    public string ClassMode { get; init; } = string.Empty;
    /// <summary>Boost-mudeli parameetrid; null = koodi vaikeväärtused.</summary>
    public LttBoostParams? Boost { get; init; }
    /// <summary>Duplikaatide eelistus (masina ltt_variant_rules; Lookup kasutab masina väärtust otse).</summary>
    public IReadOnlyList<LttVariantRule> VariantRules { get; init; } = Array.Empty<LttVariantRule>();
    /// <summary>LTT materjal (1.0038 / 1.4301 / AlMg3 …) kk_size_table ja row_accel_materials jaoks; tühi = PartTime võtab
    /// <see cref="LttMatch.Material"/>-ist.</summary>
    public string LttMaterial { get; init; } = string.Empty;

    public static LttTimeOptions Default => new(LttCutTimeModel.DefaultKkFactor, LttCutTimeModel.DefaultMkFactor,
        LttCutTimeModel.DefaultCornerAccelMs2, LttCutTimeModel.DefaultContourOverheadS);

    /// <summary>Masina ja seadete järgi. Puuduv või tundmatu ltt_model/ltt_class_mode annab 2.7.15 käitumise (calculate).</summary>
    public static LttTimeOptions From(AppSettings? settings, MachineConfig machine, LttRule? rule = null) => new(
        settings?.LttKkFactor is > 0 ? settings.LttKkFactor : LttCutTimeModel.DefaultKkFactor,
        settings?.LttMkFactor is > 0 ? settings.LttMkFactor : LttCutTimeModel.DefaultMkFactor,
        machine.LttCornerAccelMs2 > 0 ? machine.LttCornerAccelMs2 : LttCutTimeModel.DefaultCornerAccelMs2,
        machine.LttContourOverheadS >= 0 ? machine.LttContourOverheadS : LttCutTimeModel.DefaultContourOverheadS)
    {
        Rule = rule,
        CornerModel = LttCornerModels.Normalize(machine.LttCornerModel),
        CornerCycleS = machine.LttCornerCycleS >= 0 ? machine.LttCornerCycleS : LttCutTimeModel.DefaultCornerCycleS,
        UseLeadIn = machine.LttLeadIn,
        Model = LttModels.Normalize(machine.LttModel),
        ClassMode = LttClassModes.Normalize(machine.LttClassMode, machine.LttModel),
        Boost = (machine.LttBoost ?? new LttBoostParams()).Clone().Normalize(),
        VariantRules = (machine.LttVariantRules ?? new List<LttVariantRule>()).ToList(),
    };
}

/// <summary>Otsingu tulemus: rida (Match) või põhjus. Match koos põhjusega = lähim rida vahemiku servast (Clamped).</summary>
public sealed record LttLookup(LttMatch? Match, string Gas, string Reason, string Note = "")
{
    /// <summary>Kasutatav LTT aeg on olemas (rida leitud ja mitte väljaspool vahemikku).</summary>
    public bool Usable => Match is { Clamped: false };
}

/// <summary>Valitud rida (või kaks rida paksuse interpolatsiooniks) koos kasutatud grupi, gaasi ja materjaliga.</summary>
public sealed class LttMatch
{
    public LttMatch(CuttingParameterRow lo, CuttingParameterRow hi, double w, bool interpolated, bool clamped)
    {
        RowLo = lo; RowHi = hi; Weight = w; Interpolated = interpolated; Clamped = clamped;
    }

    public CuttingParameterRow RowLo { get; }
    public CuttingParameterRow RowHi { get; }
    /// <summary>Interpolatsiooni kaal 0 (RowLo) … 1 (RowHi).</summary>
    public double Weight { get; }
    public bool Interpolated { get; }
    public bool Clamped { get; }
    public string Group { get; set; } = string.Empty;
    public int PowerW { get; set; }
    public string Material { get; set; } = string.Empty;
    public string Gas { get; set; } = string.Empty;
    public double ThicknessMm { get; set; }
    public string TableFingerprint { get; set; } = string.Empty;

    public CuttingParameterRow Row => RowLo;
    public int RowId => RowLo.Id;
    /// <summary>Auditi räsi osa: tabeli sõrmejälg + kasutatud read.</summary>
    public string Key => Interpolated ? $"{TableFingerprint}:{RowLo.Id}/{RowHi.Id}@{Weight:0.###}" : $"{TableFingerprint}:{RowLo.Id}";

    /// <summary>Klassi ettenihe m/min (MK puudumisel KK, KK puudumisel MK, siis GK); paksuste vahel interpoleeritakse 1/v.</summary>
    public double FeedMmMin(LttContourClass cls)
    {
        double a = Feed(RowLo, cls), b = Feed(RowHi, cls);
        if (a <= 0 || b <= 0) return Math.Max(a, b);
        if (!Interpolated) return a;
        double secPerMm = Lerp(1 / a, 1 / b, Weight);
        return 1 / secPerMm;
    }

    /// <summary>Klassi torge ms; 0, kui torkeaeg puudub (<see cref="HasPierce"/> on siis false). Interpoleeritud paksusel
    /// on torge olemas ainult siis, kui mõlemal real on see olemas (poole torke asemel 0 + märge).
    /// <paramref name="optionPcs"/> false (reeglistiku m_optionPCS = 0) → TNorm/TRed enne PCS-i.</summary>
    public double PierceMs(LttContourClass cls, bool optionPcs = true)
        => HasPierce(cls, optionPcs) ? (Interpolated ? Lerp(Pierce(RowLo, cls, optionPcs), Pierce(RowHi, cls, optionPcs), Weight) : Pierce(RowLo, cls, optionPcs)) : 0;
    /// <summary>Klassil on tabelis torkeaeg (mitte kohatäide) kõigil kasutatud ridadel.</summary>
    public bool HasPierce(LttContourClass cls, bool optionPcs = true)
        => PierceOrNull(RowLo, cls, optionPcs) != null && (!Interpolated || PierceOrNull(RowHi, cls, optionPcs) != null);
    /// <summary>Klassi LTT kiirendus m/s² (GK → m_schnBeschleu, MK/KK → m_schnBeschleuRed, puudumisel GK oma); interpoleeritud
    /// paksusel lineaarne; 0 = puudub.</summary>
    public double AccelMs2(LttContourClass cls)
    {
        double a = Accel(RowLo, cls), b = Accel(RowHi, cls);
        if (a <= 0 || b <= 0) return Math.Max(a, b);
        return Interpolated ? Lerp(a, b, Weight) : a;
    }
    /// <summary>Klassi vähendatud ettenihe m/min (m_schnVorschubRed_*; pealesõit m_anfahrRed korral); 0 = puudub.</summary>
    public double FeedRedMmMin(LttContourClass cls)
    {
        double a = FeedRed(RowLo, cls), b = FeedRed(RowHi, cls);
        if (a <= 0 || b <= 0) return Math.Max(a, b);
        if (!Interpolated) return a;
        return 1 / Lerp(1 / a, 1 / b, Weight);
    }
    public double? KerfMm => Interpolated && RowLo.KerfGK is { } ka && RowHi.KerfGK is { } kb ? Lerp(ka, kb, Weight) : RowLo.KerfGK;

    /// <summary>Nurgajahutuse aeg s LST rea fs_corner_cool_s järgi (interpoleeritud paksusel lineaarne, kui mõlemal real olemas,
    /// muidu olemasolev); rpt-rida → 0.</summary>
    public double CornerCoolS => Blend(RowLo.CornerCoolS, RowHi.CornerCoolS);

    /// <summary>LST rea pealesõidu pikkus mm klassi järgi (KK → fs_leadin_kk_mm, GK/MK → fs_leadin_gk_mm); puudub → 0.</summary>
    public double RowLeadInMm(LttContourClass cls)
        => cls == LttContourClass.KK ? Blend(RowLo.LeadInKkMm, RowHi.LeadInKkMm) : Blend(RowLo.LeadInGkMm, RowHi.LeadInGkMm);

    private double Blend(double? lo, double? hi)
    {
        if (!Interpolated) return lo ?? 0;
        if (lo is { } a && hi is { } b) return Lerp(a, b, Weight);
        return lo ?? hi ?? 0;
    }

    public static double Feed(CuttingParameterRow r, LttContourClass cls) => cls switch
    {
        LttContourClass.KK => r.FeedKK ?? r.FeedMK ?? r.FeedGK ?? 0,
        LttContourClass.MK => r.FeedMK ?? r.FeedKK ?? r.FeedGK ?? 0,
        _ => r.FeedGK ?? 0,
    };

    public static double Accel(CuttingParameterRow r, LttContourClass cls)
        => cls == LttContourClass.GK ? r.AccelMs2 ?? 0 : r.AccelRedMs2 ?? r.AccelMs2 ?? 0;

    public static double FeedRed(CuttingParameterRow r, LttContourClass cls) => cls switch
    {
        LttContourClass.KK => r.FeedRedKK ?? r.FeedRedMK ?? 0,
        LttContourClass.MK => r.FeedRedMK ?? r.FeedRedKK ?? 0,
        _ => r.FeedRedGK ?? 0,
    };

    /// <summary>Rea torge ms klassi järgi: KK → PCS-red, TRed, PCSRed_Tops; GK/MK → PCS, TNorm, PCS_Tops (optionPCS = 0:
    /// TRed, PCS-red, PCSRed_Tops / TNorm, PCS, PCS_Tops). Määramata (null) ja kohatäide (≤ <see cref="LttCutTimeModel.PlaceholderPierceMs"/>)
    /// jäetakse vahele; null kui ühtegi ei ole.</summary>
    public static double? PierceOrNull(CuttingParameterRow r, LttContourClass cls, bool optionPcs = true)
    {
        var chain = cls == LttContourClass.KK
            ? optionPcs ? new[] { r.PiercePcsRedMs, r.PierceRedMs, r.PiercePcsRedTopsMs } : new[] { r.PierceRedMs, r.PiercePcsRedMs, r.PiercePcsRedTopsMs }
            : optionPcs ? new[] { r.PiercePcsMs, r.PierceNormMs, r.PiercePcsTopsMs } : new[] { r.PierceNormMs, r.PiercePcsMs, r.PiercePcsTopsMs };
        foreach (var v in chain)
            if (v is > LttCutTimeModel.PlaceholderPierceMs) return v;
        return null;
    }

    public static double Pierce(CuttingParameterRow r, LttContourClass cls, bool optionPcs = true) => PierceOrNull(r, cls, optionPcs) ?? 0;

    public string Description
    {
        get
        {
            var ci = CultureInfo.InvariantCulture;
            string t = ThicknessMm.ToString("0.##", ci);
            string rows = Interpolated
                ? $"read {RowLo.Id}/{RowHi.Id} (interpoleeritud {RowLo.ThicknessMm.ToString("0.##", ci)}–{RowHi.ThicknessMm.ToString("0.##", ci)} mm)"
                : $"rida {RowLo.Id}";
            string lens = RowLo.LensInch is { } l ? $"objektiiv {l.ToString("0.#", ci).Replace('.', ',')}″" : "objektiiv ?";
            string nozzle = RowLo.Nozzle.Length > 0 ? $", düüs {RowLo.Nozzle}" : "";
            string head = $"LTT {Group} {LttCutTimeModel.Kw(PowerW)} {Gas} {Material} {t} mm, {rows} ({lens}{nozzle})";
            return Clamped ? $"lähim LTT rida {RowLo.ThicknessMm.ToString("0.##", ci)} mm: {head}" : head;
        }
    }

    private static double Lerp(double a, double b, double w) => a + (b - a) * w;
}

/// <summary>Detaili LTT aeg osade kaupa (sekundites) ja klasside kokkuvõte.</summary>
public sealed class LttPartTime
{
    public double CutS { get; set; }
    public double PierceS { get; set; }
    /// <summary>Nurgad + kontuuri algus/lõpp + lisaaeg.</summary>
    public double MotionS { get; set; }
    public double TotalS => CutS + PierceS + MotionS;
    public int Corners { get; set; }
    /// <summary>Pealesõidu osa lõikeajast (ainult ltt_lead_in korral; sisaldub CutS-is).</summary>
    public double LeadInS { get; set; }
    /// <summary>Kasutatud reeglistik (TcRegelwerk id) ja silt „3994 1P”; 0 / tühi = varureegel.</summary>
    public int RuleId { get; set; }
    public string RuleLabel { get; set; } = string.Empty;
    /// <summary>Auke klassifitseeritud pindala järgi / varureegliga (pindala puudus) reeglistiku olemasolul.</summary>
    public int ClassByAreaCount { get; set; }
    public int ClassFallbackCount { get; set; }
    /// <summary>Auke, mille pindala on alla reeglistiku KK piiri (klass KK; TruTopsi käitumine teadmata).</summary>
    public int BelowKkCount { get; set; }
    /// <summary>2.7.16 boost: detaili sisene kiirkäik s (sisaldub MotionS-is; rapid_m_min = 0 → 0).</summary>
    public double RapidS { get; set; }
    /// <summary>2.7.16 boost: nurgajahutus s (sisaldub MotionS-is).</summary>
    public double CoolS { get; set; }
    /// <summary>2.7.16 boost: kontuure, mille torkeaeg tuli ltt_boost.pierce_fallback-ist (LTT torge puudus).</summary>
    public int FallbackPierceCount { get; set; }
    /// <summary>Aeg on boost-mudelist (<see cref="ClassSummary"/> algab „boost; ”).</summary>
    public bool IsBoost { get; set; }

    /// <summary>Allikateksti märkus: „reeglistik 3994 1P, klass pindala järgi” (+ „, N auku alla KK piiri”; pindalata kontuurid
    /// varureegliga); reeglistikuta tühi.</summary>
    public string RuleNote
    {
        get
        {
            if (RuleId == 0) return string.Empty;
            var sb = new System.Text.StringBuilder($"reeglistik {RuleLabel}");
            if (ClassByAreaCount > 0 && ClassFallbackCount == 0) sb.Append(", klass pindala järgi");
            else if (ClassByAreaCount > 0) sb.Append($", klass pindala järgi ({ClassFallbackCount} kontuuril pindala puudub: 5×t/15×t)");
            else if (ClassFallbackCount > 0) sb.Append(", kontuuridel pindala puudub: klass 5×t/15×t");
            if (BelowKkCount > 0) sb.Append($", {BelowKkCount} auku alla KK piiri");
            return sb.ToString();
        }
    }
    private readonly Dictionary<LttContourClass, (int N, double L)> _classes = new();
    private readonly SortedSet<LttContourClass> _missingPierce = new();

    public void Add(LttContourClass cls, double lengthMm)
    {
        var (n, l) = _classes.TryGetValue(cls, out var v) ? v : (0, 0.0);
        _classes[cls] = (n + 1, l + lengthMm);
    }

    public int Count(LttContourClass cls) => _classes.TryGetValue(cls, out var v) ? v.N : 0;

    public void AddMissingPierce(LttContourClass cls) => _missingPierce.Add(cls);
    /// <summary>Mõne kasutatud klassi torkeaeg puudub LTT reast (torge arvestatud 0 s): aeg ei ole puhas LTT aeg.</summary>
    public bool PierceMissing => _missingPierce.Count > 0;
    /// <summary>Nt "GK" või "GK, KK".</summary>
    public string MissingPierceClasses => string.Join(", ", _missingPierce);

    /// <summary>Nt "GK 1 × 2053 mm, 8 nurka; KK 6 × 25 mm"; boost-mudelis "boost; GK 1 × 2053 mm; …" (+ „; torke varuväärtus n ×”).</summary>
    public string ClassSummary
    {
        get
        {
            var ci = CultureInfo.InvariantCulture;
            var parts = new List<string>();
            if (IsBoost) parts.Add("boost");
            foreach (var cls in new[] { LttContourClass.GK, LttContourClass.MK, LttContourClass.KK })
            {
                if (!_classes.TryGetValue(cls, out var v)) continue;
                double avg = v.N > 0 ? v.L / v.N : 0;
                parts.Add($"{cls} {v.N} × {avg.ToString("0", ci)} mm");
            }
            if (Corners > 0) parts.Add($"{Corners} nurka");
            if (FallbackPierceCount > 0) parts.Add($"torke varuväärtus {FallbackPierceCount} ×");
            return string.Join("; ", parts);
        }
    }
}
