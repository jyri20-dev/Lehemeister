using System.Globalization;
using System.Text.RegularExpressions;

namespace FinestSteelCalculator.Core.Models;

/// <summary>
/// TruTops laseri tehnoloogiatabel (LTT, "loikeparameetrid.rpt": SQL Serveri fikseeritud laiusega tekstieksport).
/// Tabel hoiab iga rea kõik veerud toorteksti kujul (<see cref="CuttingParameterRow.Raw"/>), et import → eksport
/// annaks sama faili tagasi; tüübitud väljad tuletatakse veerunimede järgi (veergude järjekord võib muutuda).
/// Ühikud: ettenihked m/min, kerf mm, võimsus W, kiirendus m/s², torkeajad ms, objektiiv tolli, paksus mm.
/// </summary>
public sealed class CuttingParameterTable
{
    public string SourceFile { get; set; } = string.Empty;
    public long SourceBytes { get; set; }
    /// <summary>Importimise hetk (ISO 8601).</summary>
    public string ImportedAt { get; set; } = string.Empty;
    public int RowCount => Rows.Count;
    /// <summary>Veerud, ilma milleta lõikeaega arvutada ei saa: import (Lõikeparameetrite leht) ja serverist sünkroonimine nõuavad neid.</summary>
    public static readonly string[] RequiredColumns =
    {
        "m_id", "m_gruppe", "m_laserLeistung", "m_werkstoffName", "m_blechdicke", "m_schneidgas_id",
        "m_schnVorschub_GK", "m_schnVorschub_KK",
    };
    /// <summary>Ridade sisu räsi (12 heksamärki): muutub iga uue impordiga, on auditi räsi osa.</summary>
    public string Fingerprint { get; set; } = string.Empty;
    /// <summary>Veerunimed faili järjekorras (86 TruTopsi ekspordis).</summary>
    public string[] ColumnNames { get; set; } = Array.Empty<string>();
    /// <summary>Veerulaiused kriipsurealt; .rpt ekspordil paigutatakse väärtused samadesse laiustesse.</summary>
    public int[] ColumnWidths { get; set; } = Array.Empty<int>();
    public List<CuttingParameterRow> Rows { get; set; } = new();
    /// <summary>Kohalik LST-tabel (ConfigData\ltt_lst.json, masina LST-failidest tools\LttFromLst-iga); masinad, mille
    /// ltt_table_source on "lst", võtavad read siit. null = faili pole. Ei kuulu selle tabeli sisu ega sõrmejälje hulka.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public CuttingParameterTable? Lst { get; set; }

    /// <summary>LST-impordi lisaveerud (ainult ltt_lst.json; rpt/xlsx/csv eksport jätab need välja).</summary>
    public static readonly string[] LstExtraColumns =
    {
        "fs_source", "fs_practice_count", "fs_leadin_gk_mm", "fs_leadin_kk_mm", "fs_corner_cool_s", "fs_last_date",
    };

    /// <summary>Veerg on FinEsti lisaveerg ("fs_" eesliide), mida TruTopsi ekspordis ei ole.</summary>
    public static bool IsExtraColumn(string? name) => (name ?? string.Empty).Trim().StartsWith("fs_", StringComparison.OrdinalIgnoreCase);

    private Dictionary<string, int>? _index;

    /// <summary>Veeru indeks nime järgi (tõstutundetu); -1 kui veergu pole.</summary>
    public int ColumnIndex(string name)
    {
        _index ??= BuildIndex(ColumnNames);
        return _index.TryGetValue(name, out var i) ? i : -1;
    }

    public void InvalidateIndex() => _index = null;

    public static Dictionary<string, int> BuildIndex(string[] names)
    {
        var index = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < names.Length; i++)
            index.TryAdd(names[i].Trim(), i);
        return index;
    }

    /// <summary>Ehitab tüübitud read toorväärtustest (pärast laadimist või importi).</summary>
    public void RebuildRows(IEnumerable<string[]> rawRows)
    {
        var index = BuildIndex(ColumnNames);
        Rows = rawRows.Select(r => CuttingParameterRow.FromRaw(r, index)).ToList();
        _index = index;
    }

    /// <summary>Ridade sisu räsi (veerunimed + kõik toorväärtused), 12 heksamärki; sama sisu annab sama räsi sõltumata failikujust.</summary>
    public string ComputeFingerprint()
    {
        using var sha = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
        var sep = new byte[] { 0x1F };
        var nl = new byte[] { 0x1E };
        foreach (var n in ColumnNames) { sha.AppendData(System.Text.Encoding.UTF8.GetBytes(n)); sha.AppendData(sep); }
        sha.AppendData(nl);
        foreach (var row in Rows)
        {
            foreach (var v in row.Raw) { sha.AppendData(System.Text.Encoding.UTF8.GetBytes(v)); sha.AppendData(sep); }
            sha.AppendData(nl);
        }
        return Convert.ToHexString(sha.GetHashAndReset())[..12];
    }
}

/// <summary>Üks LTT rida: masinagrupp × võimsus × materjal × paksus × gaas (+ objektiiv, düüs, variant).</summary>
public sealed class CuttingParameterRow
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Group { get; set; } = string.Empty;
    public int PowerW { get; set; }
    public string Material { get; set; } = string.Empty;
    public int MaterialId { get; set; }
    public double ThicknessMm { get; set; }
    public bool IsTube { get; set; }
    public int LttVariant { get; set; }
    public int MaterialStandard { get; set; }
    public bool LaserOnly { get; set; }
    /// <summary>Tollitabel: m_materialStandard = 1, nimevariant IA/AC/NC/OC või paksus on tollisamm (k × 0,254 mm).</summary>
    public bool IsInchTable { get; set; }
    /// <summary>Nimevariant (MD = meetriline, IA = tolli, MG = variant 3, …) nime 6.–7. märgist.</summary>
    public string NameVariant { get; set; } = string.Empty;
    public double? LensInch { get; set; }
    public string Nozzle { get; set; } = string.Empty;
    /// <summary>Protsessikood nimest (S0 standard, H0 kiire, HF, SF, B0, …); tühi vanadel nimedel.</summary>
    public string ProcessCode { get; set; } = string.Empty;
    public int GasId { get; set; }
    /// <summary>O2, N2, AR, AIR või tühi.</summary>
    public string Gas { get; set; } = string.Empty;
    public double? FeedGK { get; set; }
    public double? FeedMK { get; set; }
    public double? FeedKK { get; set; }
    public double? FeedRedGK { get; set; }
    public double? FeedRedMK { get; set; }
    public double? FeedRedKK { get; set; }
    public double? KerfGK { get; set; }
    public double? KerfMK { get; set; }
    public double? KerfKK { get; set; }
    public double? PowerGK { get; set; }
    public double? PowerMK { get; set; }
    public double? PowerKK { get; set; }
    public double? AccelMs2 { get; set; }
    public double? AccelRedMs2 { get; set; }
    public double? AccelSpecialMs2 { get; set; }
    public double? PierceNormMs { get; set; }
    public double? PierceRedMs { get; set; }
    public double? PiercePcsMs { get; set; }
    public double? PiercePcsRedMs { get; set; }
    public double? PiercePcsTopsMs { get; set; }
    public double? PiercePcsRedTopsMs { get; set; }
    public double? PierceSprintMs { get; set; }
    public double? VaporizeMs { get; set; }
    /// <summary>LST-impordil: mitu programmi seda tabelit kasutas (fs_practice_count); rpt-ridadel 0. Boost-mudelis duplikaatide
    /// viigi murdja.</summary>
    public int PracticeCount { get; set; }
    /// <summary>Rea allikas (fs_source): "LST" = masina LST-failidest; tühi = TruTops Calculate'i rpt.</summary>
    public string Source { get; set; } = string.Empty;
    /// <summary>Pealesõidu pikkus mm suure (GK) / väikese (KK) kontuuri korral (LST LEAD_IN; fs_leadin_gk_mm / fs_leadin_kk_mm).</summary>
    public double? LeadInGkMm { get; set; }
    public double? LeadInKkMm { get; set; }
    /// <summary>Nurgajahutuse aeg s (LST SCHN Eckenkühlzeit; fs_corner_cool_s).</summary>
    public double? CornerCoolS { get; set; }
    /// <summary>Viimase seda tabelit kasutanud programmi kuupäev (yyyy-MM-dd; fs_last_date).</summary>
    public string LastDate { get; set; } = string.Empty;
    /// <summary>Kõik veerud trimmitud toortekstina faili järjekorras (edasi-tagasi eksport).</summary>
    public string[] Raw { get; set; } = Array.Empty<string>();

    private static readonly Regex NamePattern = new(@"^(?<mat>[A-Z]{2})(?<t>\d{3})(?<var>[A-Z]{2})(?<n>\d)-(?<gas>[A-Z0-9]{2})(?<proc>[A-Z0-9]{2})-",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public static CuttingParameterRow FromRaw(string[] raw, IReadOnlyDictionary<string, int> index)
    {
        string S(string col) => index.TryGetValue(col, out var i) && i < raw.Length ? raw[i] : string.Empty;
        double? N(string col) => LttValue.Num(S(col));
        int I(string col) => LttValue.Int(S(col)) ?? 0;

        var row = new CuttingParameterRow
        {
            Raw = raw,
            Id = I("m_id"),
            Name = S("m_bezeichnung"),
            Group = S("m_gruppe"),
            PowerW = I("m_laserLeistung"),
            Material = S("m_werkstoffName"),
            MaterialId = I("m_werkstoff_id"),
            ThicknessMm = N("m_blechdicke") ?? 0,
            IsTube = I("m_isTubeLtt") == 1,
            LttVariant = I("m_ltt_variante"),
            MaterialStandard = LttValue.Int(S("m_materialStandard")) ?? -1,
            LaserOnly = I("m_laserOnly") == 1,
            LensInch = N("m_linsenBrennweite"),
            Nozzle = S("m_duesenDurchmesser"),
            GasId = I("m_schneidgas_id"),
            FeedGK = N("m_schnVorschub_GK"), FeedMK = N("m_schnVorschub_MK"), FeedKK = N("m_schnVorschub_KK"),
            FeedRedGK = N("m_schnVorschubRed_GK"), FeedRedMK = N("m_schnVorschubRed_MK"), FeedRedKK = N("m_schnVorschubRed_KK"),
            KerfGK = N("m_schnittspalt_GK"), KerfMK = N("m_schnittspalt_MK"), KerfKK = N("m_schnittspalt_KK"),
            PowerGK = N("m_schnLeistung_GK"), PowerMK = N("m_schnLeistung_MK"), PowerKK = N("m_schnLeistung_KK"),
            AccelMs2 = N("m_schnBeschleu"), AccelRedMs2 = N("m_schnBeschleuRed"), AccelSpecialMs2 = N("m_beschlSonder"),
            PierceNormMs = N("m_einstTNorm"), PierceRedMs = N("m_einstTRed"),
            PiercePcsMs = N("m_einstTPCS"), PiercePcsRedMs = N("m_einstTPCSRed"),
            PiercePcsTopsMs = N("m_einstTPCS_Tops"), PiercePcsRedTopsMs = N("m_einstTPCSRed_Tops"),
            PierceSprintMs = N("m_einstTSprintLas"), VaporizeMs = N("m_abdPunktZeit"),
            // LST-impordi lisaveerud (puuduv veerg = rpt rida: 0 / tühi / null)
            PracticeCount = Math.Max(0, LttValue.Int(S("fs_practice_count")) ?? 0),
            Source = S("fs_source"),
            LeadInGkMm = N("fs_leadin_gk_mm"), LeadInKkMm = N("fs_leadin_kk_mm"),
            CornerCoolS = N("fs_corner_cool_s"),
            LastDate = S("fs_last_date"),
        };
        row.Gas = LttValue.GasName(row.GasId);
        var m = NamePattern.Match(row.Name);
        if (m.Success)
        {
            row.NameVariant = m.Groups["var"].Value;
            row.ProcessCode = m.Groups["proc"].Value;
        }
        row.IsInchTable = row.MaterialStandard == 1
            || row.NameVariant is "IA" or "AC" or "NC" or "OC"
            || LttValue.IsInchThickness(row.ThicknessMm);
        return row;
    }

    public string PowerKwText => (PowerW / 1000.0).ToString("0.#", CultureInfo.InvariantCulture) + " kW";
}

/// <summary>LTT väärtuste lugemine: komakoht on koma (ka punkt lubatud), negatiivne (-1, -1000) või NULL = määramata.</summary>
public static class LttValue
{
    /// <summary>Arv või null (tühi, "NULL", loetamatu, negatiivne = määramata).</summary>
    public static double? Num(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var t = s.Trim();
        if (t.Equals("NULL", StringComparison.OrdinalIgnoreCase)) return null;
        if (!double.TryParse(t.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) || !double.IsFinite(v))
            return null;
        return v < 0 ? null : v;
    }

    /// <summary>Täisarv nagu failis (ka negatiivne, nt m_materialStandard = -1); null kui loetamatu.</summary>
    public static int? Int(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var t = s.Trim();
        if (int.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i)) return i;
        return double.TryParse(t.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && double.IsFinite(d)
            ? (int)Math.Round(d) : null;
    }

    /// <summary>Gaasi id → nimi: 1 = O2, 2 = N2, 3 = AR (argoon), 4 = AIR (suruõhk); muu = tühi.</summary>
    public static string GasName(int id) => id switch { 1 => "O2", 2 => "N2", 3 => "AR", 4 => "AIR", _ => string.Empty };

    public static int GasId(string? gas) => (gas ?? string.Empty).Trim().ToUpperInvariant() switch
    {
        "O2" => 1, "N2" => 2, "AR" => 3, "AIR" or "AI" => 4, _ => -1
    };

    /// <summary>Paksus on tollisamm (k × 0,254 mm, ±0,002) ega ole poolmillimeetri samm (nt 1,016; 2,54; 12,7).</summary>
    public static bool IsInchThickness(double t)
    {
        if (t <= 0) return false;
        double k = Math.Round(t / 0.254);
        bool inch = k >= 1 && Math.Abs(t - k * 0.254) <= 0.002;
        double m = Math.Round(t / 0.5);
        bool metric = m >= 1 && Math.Abs(t - m * 0.5) <= 0.002;
        return inch && !metric;
    }

    /// <summary>Arv failikujul: koma komakohaks, ilma liigsete nullideta.</summary>
    public static string Format(double v) => v.ToString("0.####", CultureInfo.InvariantCulture).Replace('.', ',');
}
