using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FinestSteelCalculator.Core.Models;

/// <summary>
/// BySofti PAR-vahemälu (ConfigData\bysoft_par.json, kohalik ja gitignore'itud): tehnoloogiakomplektide S0…S7 kiirused ja
/// torkeajad masina × perekonna × gaasi × paksuse kaupa BySofti .PAR failidest ning ava läbimõõdu reeglid (ByFiber_N2/O2.box)
/// komplekti valikuks. Faili teeb tööriist tools\BySoftParCache (Infrastructure BySoftParImporter); iga masina read
/// asendatakse eraldi. Bystronicu omand: repo ei lähe.
/// </summary>
public sealed class BySoftParTable
{
    public int SchemaVersion { get; set; } = 1;
    /// <summary>Viimase muutmise aeg (ISO 8601).</summary>
    public string Generated { get; set; } = string.Empty;
    /// <summary>Masina kaupa, kust read loeti.</summary>
    public List<BySoftParSource> Sources { get; set; } = new();
    public List<BySoftParRow> Rows { get; set; } = new();
    public List<BySoftRuleRow> Rules { get; set; } = new();

    /// <summary>Sisu räsi (12 heksamärki; read ja reeglid, mitte failikuju) – auditi räsi osa. Arvutab laadija
    /// (<see cref="BySoftParJson.Parse"/>) või <see cref="ComputeFingerprint"/>.</summary>
    [JsonIgnore] public string Fingerprint { get; set; } = string.Empty;

    public string ComputeFingerprint()
    {
        var sb = new StringBuilder();
        var ci = CultureInfo.InvariantCulture;
        // Järjekorrast sõltumatu: read ja reeglid kanoonilises järjekorras.
        var rows = Rows.ToList();
        rows.Sort(BySoftParRow.Compare);
        var rules = Rules.ToList();
        rules.Sort(BySoftRuleRow.Compare);
        foreach (var r in rows)
            sb.Append(r.MachineId).Append('|').Append(r.Family).Append('|').Append(r.Gas).Append('|').Append(r.ThicknessMm.ToString("R", ci))
              .Append('|').Append(r.Set).Append('|').Append(r.SpeedMmMin.ToString("R", ci)).Append('|').Append(r.PierceS.ToString("R", ci))
              .Append('\n');
        sb.Append("--\n");
        foreach (var r in rules)
            sb.Append(r.MachineId).Append('|').Append(r.Gas).Append('|').Append(r.ThicknessMm.ToString("R", ci)).Append('|')
              .Append(r.FromMm.ToString("R", ci)).Append('|').Append(r.ToMm?.ToString("R", ci) ?? "").Append('|').Append(r.Set).Append('\n');
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())))[..12];
    }

    /// <summary>Asendab masina <paramref name="machineId"/> read, reeglid ja päritolu <paramref name="imported"/> omadega;
    /// teiste masinate read jäävad (tööriist BySoftParCache, Seadete nupp „Loe PAR-id”). Muudab tabelit kohapeal: kutsu
    /// eraldi laaditud tabelil (LoadBySoftParAsync), mitte arvutuses kasutataval SharedState.CutTimeCalibration.Par-il.</summary>
    public void ReplaceMachine(string machineId, BySoftParTable imported)
    {
        bool Same(string? a) => string.Equals(a?.Trim(), machineId.Trim(), StringComparison.OrdinalIgnoreCase);
        Rows.RemoveAll(r => Same(r.MachineId));
        Rules.RemoveAll(r => Same(r.MachineId));
        Sources.RemoveAll(s => Same(s.MachineId));
        Rows.AddRange(imported.Rows.Where(r => Same(r.MachineId)));
        Rules.AddRange(imported.Rules.Where(r => Same(r.MachineId)));
        Sources.AddRange(imported.Sources.Where(s => Same(s.MachineId)));
        Rows.Sort(BySoftParRow.Compare);
        Rules.Sort(BySoftRuleRow.Compare);
        Sources.Sort((a, b) => string.CompareOrdinal(a.MachineId, b.MachineId));
        InvalidateIndex();
        Fingerprint = ComputeFingerprint();
    }

    // ── Otsinguindeks (BySoftParModel): masin × perekond × gaas → paksused → komplektid ─────────
    // Indeks on üks muutumatu hetktõmmis (üks viide): InvalidateIndex või teise lõime ümberehitus ei saa pooleli olevat otsingut
    // katkestada (NullReferenceException) – iga otsing kasutab oma kohalikku hetktõmmist. Read kopeeritakse enne rühmitamist
    // massiivi (List.ToArray ei loenda), nii et paralleelne muutmine ei viska „Collection was modified”. Ridade muutmine
    // (ReplaceMachine) on siiski mõeldud eraldi tabelile (Seadete „Loe PAR-id”: loe fail, muuda, salvesta, laadi uuesti).
    private sealed record IndexSnapshot(
        List<BySoftParRow> Rows, int RowCount, List<BySoftRuleRow> Rules, int RuleCount,
        Dictionary<string, List<(double T, Dictionary<int, BySoftParRow> Sets)>> ParIndex,
        Dictionary<string, List<(double T, List<BySoftRuleRow> Rules)>> RuleIndex);

    private volatile IndexSnapshot? _snapshot;

    /// <summary>Tühistab otsinguindeksi (ridade lisamise/eemaldamise järel; kiiruse/torke muutus kohapeal ei vaja seda).</summary>
    public void InvalidateIndex() => _snapshot = null;

    private static string Key(params string?[] parts) => string.Join("\u001f", parts.Select(p => (p ?? string.Empty).Trim().ToUpperInvariant()));

    /// <summary>Paksused (kasvavalt) koos komplektide ridadega masina, perekonna ja gaasi kohta; tühi, kui ridu pole.</summary>
    public IReadOnlyList<(double T, Dictionary<int, BySoftParRow> Sets)> Thicknesses(string machineId, string family, string gas)
        => EnsureIndex().ParIndex.TryGetValue(Key(machineId, family, gas), out var list) ? list : Array.Empty<(double, Dictionary<int, BySoftParRow>)>();

    /// <summary>Reeglistiku paksused (kasvavalt) masina ja gaasi kohta.</summary>
    public IReadOnlyList<(double T, List<BySoftRuleRow> Rules)> RuleThicknesses(string machineId, string gas)
        => EnsureIndex().RuleIndex.TryGetValue(Key(machineId, gas), out var list) ? list : Array.Empty<(double, List<BySoftRuleRow>)>();

    private IndexSnapshot EnsureIndex()
    {
        var rows = Rows ?? new List<BySoftParRow>();
        var rules = Rules ?? new List<BySoftRuleRow>();
        var snap = _snapshot;
        if (snap != null && ReferenceEquals(snap.Rows, rows) && snap.RowCount == rows.Count
            && ReferenceEquals(snap.Rules, rules) && snap.RuleCount == rules.Count)
            return snap;
        var rowArr = rows.ToArray();
        var ruleArr = rules.ToArray();
        var idx = new Dictionary<string, List<(double T, Dictionary<int, BySoftParRow> Sets)>>();
        foreach (var g in rowArr.Where(r => r != null).GroupBy(r => Key(r.MachineId, r.Family, r.Gas)))
            idx[g.Key] = g.GroupBy(r => Math.Round(r.ThicknessMm, 3)).OrderBy(x => x.Key)
                .Select(x => (x.Key, x.GroupBy(r => r.Set).ToDictionary(s => s.Key, s => s.First()))).ToList();
        var ridx = new Dictionary<string, List<(double T, List<BySoftRuleRow> Rules)>>();
        foreach (var g in ruleArr.Where(r => r != null).GroupBy(r => Key(r.MachineId, r.Gas)))
            ridx[g.Key] = g.GroupBy(r => Math.Round(r.ThicknessMm, 3)).OrderBy(x => x.Key)
                .Select(x => (x.Key, x.ToList())).ToList();
        snap = new IndexSnapshot(rows, rowArr.Length, rules, ruleArr.Length, idx, ridx);
        _snapshot = snap;
        return snap;
    }
}

/// <summary>Ühe masina PAR-impordi päritolu.</summary>
public sealed class BySoftParSource
{
    public string MachineId { get; set; } = string.Empty;
    public string ParFolder { get; set; } = string.Empty;
    public string RuleFolder { get; set; } = string.Empty;
    /// <summary>Masina/pea/võimsuse eesliide, nt ByStarFiber6225_L605_12000.</summary>
    public string Prefix { get; set; } = string.Empty;
    public string Imported { get; set; } = string.Empty;
    public int FilesUsed { get; set; }
    public int FilesSkipped { get; set; }
    public List<string> RuleSets { get; set; } = new();
}

/// <summary>Üks PAR-rida: masin × perekond × gaas × paksus × tehnoloogiakomplekt S (0…7).</summary>
public sealed class BySoftParRow
{
    public string MachineId { get; set; } = string.Empty;
    /// <summary>Kalibreerimisperekond (must_teras, roostevaba, alumiinium, tsingitud, messing, vask).</summary>
    public string Family { get; set; } = string.Empty;
    public string Gas { get; set; } = string.Empty;
    public double ThicknessMm { get; set; }
    /// <summary>Tehnoloogiakomplekt (NC G10 S&lt;n&gt;): 0 CW, 1 PULS, 2 märkimine, 3 MACRO 1 (väikesed avad), … 7 aurustamine.</summary>
    public int Set { get; set; }
    /// <summary>PAR Speed, mm/min (≤ 0 = komplekti kiirus puudub).</summary>
    public double SpeedMmMin { get; set; }
    /// <summary>Σ Pierce1Time…Pierce6Time, s.</summary>
    public double PierceS { get; set; }
    /// <summary>PAR-faili nimi (allikatekst).</summary>
    public string File { get; set; } = string.Empty;
    /// <summary>BySofti materjalikood (DC01, 1.4301, AW5754, …).</summary>
    public string MaterialCode { get; set; } = string.Empty;
    /// <summary>Faili variant ("" = alus, Quality, Speed).</summary>
    public string Variant { get; set; } = string.Empty;

    public static int Compare(BySoftParRow a, BySoftParRow b)
    {
        int c = string.CompareOrdinal(a.MachineId, b.MachineId);
        if (c == 0) c = string.CompareOrdinal(a.Family, b.Family);
        if (c == 0) c = string.CompareOrdinal(a.Gas, b.Gas);
        if (c == 0) c = a.ThicknessMm.CompareTo(b.ThicknessMm);
        if (c == 0) c = a.Set.CompareTo(b.Set);
        if (c == 0) c = a.SpeedMmMin.CompareTo(b.SpeedMmMin);
        if (c == 0) c = a.PierceS.CompareTo(b.PierceS);
        return c;
    }
}

/// <summary>BySofti lõikereegel (ByFiber_&lt;gaas&gt;.box ContourCuttingRule): ava läbimõõt From ≤ d &lt; To → komplekt
/// (2.7.16 tõlgendus; BySofti programmid järgivad From ≤ d ≤ To, vt <see cref="BySoftParParams.RuleUpperBound"/>).</summary>
public sealed class BySoftRuleRow
{
    public string MachineId { get; set; } = string.Empty;
    public string Gas { get; set; } = string.Empty;
    /// <summary>CuttingRuleThickness Thickness, mm.</summary>
    public double ThicknessMm { get; set; }
    public double FromMm { get; set; }
    /// <summary>null = ülempiirita.</summary>
    public double? ToMm { get; set; }
    /// <summary>Komplekt OperationModeL järgi: OpMode1 → 0, OpMode2 → 1, OpMode4 → 3 (muu → 0).</summary>
    public int Set { get; set; }
    /// <summary>OperationModeL number (1, 2, 4, …).</summary>
    public int OpMode { get; set; }
    /// <summary>Reeglistiku nimi (ByFiber_N2).</summary>
    public string RuleSet { get; set; } = string.Empty;

    /// <summary>Piiride tolerants (mm) kaasava ülempiiri korral: pindalast tuletatud läbimõõt võib ringi nominaalist erineda
    /// ujukomamüra võrra (1e-14), see ei tohi ava järgmisele reeglile viia.</summary>
    public const double InclusiveEpsMm = 1e-6;

    /// <summary>Vana (2.7.16) tõlgendus: From ≤ d &lt; To.</summary>
    public bool Contains(double d) => Contains(d, false);

    /// <summary>From ≤ d &lt; To (<paramref name="inclusiveUpper"/> = false) või BySofti From ≤ d ≤ To (true; ülempiiril tolerants
    /// <see cref="InclusiveEpsMm"/>).</summary>
    public bool Contains(double d, bool inclusiveUpper)
        => d >= FromMm && (ToMm is not { } to || (inclusiveUpper ? d <= to + InclusiveEpsMm : d < to));

    public static int OpModeToSet(int opMode) => opMode switch { 1 => 0, 2 => 1, 4 => 3, _ => 0 };

    public static int Compare(BySoftRuleRow a, BySoftRuleRow b)
    {
        int c = string.CompareOrdinal(a.MachineId, b.MachineId);
        if (c == 0) c = string.CompareOrdinal(a.Gas, b.Gas);
        if (c == 0) c = a.ThicknessMm.CompareTo(b.ThicknessMm);
        if (c == 0) c = a.FromMm.CompareTo(b.FromMm);
        if (c == 0) c = (a.ToMm ?? double.MaxValue).CompareTo(b.ToMm ?? double.MaxValue);
        if (c == 0) c = a.Set.CompareTo(b.Set);
        return c;
    }
}

/// <summary>
/// BySofti PAR-mudeli parameetrid masina kohta (cut_time_calibration.json "par_model.&lt;masin&gt;"):
/// t = Σ_c [ L/(k_v·v_S) + tp_S + c_pierce + nurgad·v_S/a_corner + v_S/a_start + c_contour ] + c_part.
/// </summary>
public sealed class BySoftParParams
{
    /// <summary>PAR kiiruse kordaja (0,3–3); v_eff = k_v · v_S.</summary>
    public double KV { get; set; } = 1.0;
    /// <summary>Nurga kiirendus m/s² (0,1–100).</summary>
    public double ACorner { get; set; } = 4.28;
    /// <summary>Kontuuri alguse/lõpu kiirendus m/s² (0,1–100).</summary>
    public double AStart { get; set; } = 4.28;
    /// <summary>Torke lisaaeg s kontuuri kohta (0–10).</summary>
    public double CPierce { get; set; }
    /// <summary>Kontuuri lisaaeg s (sisenemine, kiirkäik kontuuride vahel; 0–10).</summary>
    public double CContour { get; set; }
    /// <summary>Detaili lisaaeg s (kiirkäik detailide vahel, jääk; 0–60).</summary>
    public double CPart { get; set; }

    // ── Ava-reeglite tõlgendus (2.7.17 nc N1; cut_time_calibration.json par_model.<masin>.rule_*) ──────────────────────
    // Mõõdetud BySofti programmidel (STAR12 + FIBER1 korpus, 17 024 programmi): tegelik komplekt S0/S1/S3 vs reegli ennustus.
    // Vaikeväärtused own / inclusive / area: komplekti kokkulangevus paraneb ja aja viga (MdAPE vs BySofti Cuttingtime) ei halvene
    // ühelgi mõõdetud valimil. "n2" parandab O2 komplekti kokkulangevust (80 → 98 %), aga par_model konstandid on sobitatud vana
    // O2 komplektidega ja O2 aja viga halveneb (FIBER1 O2 +1,1 pp, usaldusvahemik ei sisalda 0:t) – kasuta alles pärast O2 konstantide
    // ümbersobitust. Vana 2.7.16 käitumine (own / exclusive / bbox) on valitav.

    public const string O2Own = "own", O2N2 = "n2";
    public const string BoundExclusive = "exclusive", BoundInclusive = "inclusive";
    public const string DiameterBBox = "bbox", DiameterArea = "area";

    /// <summary>Millise gaasi reeglistikku O2 puhul kasutatakse: "own" = ByFiber_O2 (2.7.16 ja 2.7.17 vaikeväärtus), "n2" = ByFiber_N2
    /// lävendid (päris BySofti programmid järgivad N2 tabelit ka O2 puhul; aja viga halveneb praeguste konstantidega, vt ülal).
    /// N2 ja AIR gaasil ei mõjuta; kui masinal N2 reegleid pole, "own".</summary>
    public string RuleO2Source { get; set; } = O2Own;
    /// <summary>Reegli ülempiir: "exclusive" = From ≤ d &lt; To (2.7.16), "inclusive" = BySofti From ≤ d ≤ To.</summary>
    public string RuleUpperBound { get; set; } = BoundInclusive;
    /// <summary>Ava läbimõõt reegli jaoks: "bbox" = piirdekasti suurem külg (2.7.16), "area" = pindalaekvivalent 2·√(A/π)
    /// (pindala teadmata → piirdekast).</summary>
    public string RuleDiameter { get; set; } = DiameterArea;

    public bool InclusiveUpper => string.Equals(RuleUpperBound, BoundInclusive, StringComparison.OrdinalIgnoreCase);

    public static string NormalizeO2Source(string? v, string fallback = O2Own) => (v ?? string.Empty).Trim().ToLowerInvariant() switch
        { O2Own => O2Own, O2N2 => O2N2, _ => fallback };
    public static string NormalizeUpperBound(string? v, string fallback = BoundInclusive) => (v ?? string.Empty).Trim().ToLowerInvariant() switch
        { BoundExclusive => BoundExclusive, BoundInclusive => BoundInclusive, _ => fallback };
    public static string NormalizeDiameter(string? v, string fallback = DiameterArea) => (v ?? string.Empty).Trim().ToLowerInvariant() switch
        { DiameterBBox => DiameterBBox, DiameterArea => DiameterArea, _ => fallback };

    /// <summary>Parameetrid on kasutatavad (kiirused ja kiirendused positiivsed, lisaajad ≥ 0, kõik lõplikud).
    /// Ava-reeglite tõlgenduse (rule_*) tundmatu väärtus ei tee mudelit kehtetuks: loetakse vaikeväärtuseks.</summary>
    public bool IsValid => KV > 0 && ACorner > 0 && AStart > 0 && CPierce >= 0 && CContour >= 0 && CPart >= 0
        && double.IsFinite(KV + ACorner + AStart + CPierce + CContour + CPart);
}

/// <summary>PAR-mudeli kontrollvalimi täpsus kihi kohta (cut_time_calibration.json "par_accuracy").</summary>
public sealed class BySoftParAccuracy
{
    public string MachineId { get; set; } = string.Empty;
    public string Family { get; set; } = string.Empty;
    public string Gas { get; set; } = string.Empty;
    public double ThicknessMm { get; set; }
    public double HoldoutMdapePct { get; set; }
    public int N { get; set; }
}

/// <summary>BySoftParModel.PartTime tulemus: detaili aeg ja selle osad sekundites.</summary>
public sealed class BySoftParResult
{
    /// <summary>Detaili aeg kokku, s.</summary>
    public double TimeS => CutS + PierceS + MotionS + ExtraS;
    /// <summary>Σ L / (k_v·v_S), s.</summary>
    public double CutS { get; set; }
    /// <summary>Σ (tp_S + c_pierce), s.</summary>
    public double PierceS { get; set; }
    /// <summary>Σ (nurgad·v/a_corner + v/a_start), s.</summary>
    public double MotionS { get; set; }
    /// <summary>Σ c_contour + c_part, s.</summary>
    public double ExtraS { get; set; }
    /// <summary>Kontuuride arv komplekti kaupa (indeks 0…7).</summary>
    public int[] SetCounts { get; } = new int[8];
    /// <summary>Kontuurid, mille reegli komplektil kiirus puudus või sobivat reeglit polnud → S0.</summary>
    public int FallbackToS0 { get; set; }
    public string Family { get; set; } = string.Empty;
    public string Gas { get; set; } = string.Empty;
    public double ThicknessMm { get; set; }
    /// <summary>Kasutatud PAR-paksused (sama = täpne või lähim).</summary>
    public double FromThicknessMm { get; set; }
    public double ToThicknessMm { get; set; }
    public bool Interpolated { get; set; }
    /// <summary>Paksus kuni 1 mm väljaspool PAR-paksusi: kasutati lähimat (märgitud „ekstrapoleeritud”).</summary>
    public bool Extrapolated { get; set; }
    /// <summary>S0 efektiivne kiirus k_v·v, mm/min, ja torge tp_S0 + c_pierce, s (kuvamiseks).</summary>
    public double S0SpeedMmMin { get; set; }
    public double S0PierceS { get; set; }
    public double LengthMm { get; set; }
    /// <summary>Kasutatud PAR-failid (unikaalsed, järjekorras).</summary>
    public List<string> Files { get; } = new();

    /// <summary>„S0 × 1, S3 × 2”.</summary>
    public string SetSummary => string.Join(", ", SetCounts.Select((n, s) => (n, s)).Where(x => x.n > 0).Select(x => $"S{x.s} × {x.n}"));
}

/// <summary>bysoft_par.json lugemine ja kirjutamine (snake_case võtmed, eesti tähed tähtedena).</summary>
public static class BySoftParJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static string Serialize(BySoftParTable table) => JsonSerializer.Serialize(table, Options);

    /// <summary>JSON → tabel; vigane JSON viskab JsonException, puuduv ridade massiiv InvalidDataException. Mittearvulised
    /// või negatiivsed kiirused/torked loetakse puuduvaks (kiirus 0 = komplekt puudub, torge 0).</summary>
    public static BySoftParTable Parse(string json)
    {
        using (var doc = JsonDocument.Parse(json))
        {
            if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("rows", out var rows)
                || rows.ValueKind != JsonValueKind.Array)
                throw new InvalidDataException("bysoft_par.json: juur peab olema objekt, milles on massiiv \"rows\"");
        }
        var table = JsonSerializer.Deserialize<BySoftParTable>(json, Options)
            ?? throw new InvalidDataException("bysoft_par.json on tühi");
        table.Rows ??= new();
        table.Rules ??= new();
        table.Sources ??= new();
        table.Rows.RemoveAll(r => r == null || string.IsNullOrWhiteSpace(r.MachineId) || !(r.ThicknessMm > 0) || !double.IsFinite(r.ThicknessMm));
        foreach (var r in table.Rows)
        {
            if (!(r.SpeedMmMin > 0) || !double.IsFinite(r.SpeedMmMin)) r.SpeedMmMin = 0;
            if (!(r.PierceS >= 0) || !double.IsFinite(r.PierceS)) r.PierceS = 0;
            r.Gas = (r.Gas ?? string.Empty).Trim().ToUpperInvariant();
        }
        table.Rules.RemoveAll(r => r == null || string.IsNullOrWhiteSpace(r.MachineId) || !double.IsFinite(r.ThicknessMm));
        foreach (var r in table.Rules) r.Gas = (r.Gas ?? string.Empty).Trim().ToUpperInvariant();
        table.Fingerprint = table.ComputeFingerprint();
        return table;
    }
}
