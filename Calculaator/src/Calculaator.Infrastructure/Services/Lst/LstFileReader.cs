using System.Globalization;
using System.Text;

namespace FinestSteelCalculator.Infrastructure.Services.Lst;

/// <summary>
/// TRUMPF TruTopsi .LST (seadistusplaan + NC-programm) tabelite lugeja (vorming: FinEst_Steel_nest docs\lst-format.md).
/// Fail on cp1252 tekst; iga NC-programm on üks BD…ED sektsioon (uuel ajastul ka töö päisesektsioon ilma programmita).
/// Tabel: BEGIN_&lt;NIMI&gt;, veerud (ZA,MM,n + n rida MM,AT,…,'&lt;väljanimi&gt;',,'&lt;ühik&gt;',T|Z), andmed (ZA,DA,n + DA,… read;
/// „*” jätkab väärtuste loendit, „-” jätkab ühte poolitatud väärtust), ENDE_&lt;NIMI&gt;. NC-tekst (START_TEXT … STOP_TEXT) jäetakse
/// vahele. Veerg on adresseeritav <b>id</b> järgi (<c>MM,AT,1,&lt;id&gt;,…</c>, püsiv võti; <see cref="LstColumnIds"/>) ja nime
/// järgi; importija väljad otsitakse id järgi, tabelis puuduva id korral nime järgi. Veerunimesid võrreldakse normaliseeritult
/// (<see cref="NormalizeName"/>: umlaudid ä/ö/ü/ß → ae/oe/ue/ss, tõstutundetu), sest ajastute vahel on sama väli kirjutatud nii
/// „Eckenkuehlzeit” kui „Eckenkühlzeit”. Lähtefaile ainult loetakse.
/// </summary>
public static class LstFileReader
{
    private static Encoding? _cp1252;

    /// <summary>Windows-1252 (CodePagesEncodingProvider registreeritakse esimesel kasutusel).</summary>
    public static Encoding Cp1252
    {
        get
        {
            if (_cp1252 != null) return _cp1252;
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return _cp1252 = Encoding.GetEncoding(1252);
        }
    }

    /// <summary>Loeb faili sektsioonid; <paramref name="wantedTables"/> (null = kõik) piirab, milliste tabelite read parsitakse.</summary>
    public static List<LstSection> ReadFile(string path, ISet<string>? wantedTables = null)
    {
        using var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16), Cp1252,
            detectEncodingFromByteOrderMarks: false);
        return Parse(ReadLines(reader), wantedTables);
    }

    /// <summary>Parsib tekstiread sektsioonideks (erindit ei viska: tundmatu rida jäetakse vahele).</summary>
    public static List<LstSection> Parse(IEnumerable<string> lines, ISet<string>? wantedTables = null)
    {
        var sections = new List<LstSection>();
        LstSection? section = null;
        LstTable? table = null;
        bool skipTable = false, inText = false;
        StringBuilder? pending = null; // kogutav DA-rida (jätkuridadega)

        void FlushRow()
        {
            if (pending == null || table == null) { pending = null; return; }
            table.AddRow(SplitValues(pending.ToString()));
            pending = null;
        }

        foreach (var rawLine in lines)
        {
            if (inText)
            {
                // NC-tekst (enamik faili ridu): ainult lõpumärgi otsing, ilma koopiata.
                if (rawLine.AsSpan().Trim().SequenceEqual("STOP_TEXT")) inText = false;
                continue;
            }
            string ln = rawLine.Trim();
            if (pending != null && ln.Length > 0 && (ln[0] == '*' || ln[0] == '-'))
            {
                string more = ln[1..].Trim();
                if (ln[0] == '-')
                {
                    // „-” jätkab ühte väärtust: eelmise rea lõpukoma ja ülakomad eemaldatakse, pooled liidetakse.
                    string head = pending.ToString().TrimEnd();
                    if (head.EndsWith(',')) head = head[..^1].TrimEnd();
                    if (head.EndsWith('\'') && more.StartsWith('\''))
                    {
                        pending.Clear().Append(head, 0, head.Length - 1);
                        more = more[1..];
                    }
                }
                pending.Append(more);
                continue;
            }
            FlushRow();
            if (ln.Length == 0 || ln == "C" || ln == "SET_METRIC") continue;
            if (ln == "BD")
            {
                section = new LstSection();
                sections.Add(section);
                table = null;
                continue;
            }
            if (ln == "ED")
            {
                section = null;
                table = null;
                continue;
            }
            if (ln == "START_TEXT") { inText = true; continue; }
            if (section == null)
            {
                section = new LstSection();
                sections.Add(section);
            }
            if (ln.StartsWith("BEGIN_", StringComparison.Ordinal))
            {
                string name = ln["BEGIN_".Length..].Trim();
                skipTable = wantedTables != null && !wantedTables.Contains(name);
                if (skipTable) { table = null; continue; }
                if (!section.Tables.TryGetValue(name, out table))
                {
                    table = new LstTable(name);
                    section.Tables[name] = table;
                }
                continue;
            }
            if (ln.StartsWith("ENDE_", StringComparison.Ordinal))
            {
                table = null;
                skipTable = false;
                continue;
            }
            if (table == null || skipTable) continue;
            if (ln.StartsWith("ZA,", StringComparison.Ordinal)) continue; // ZA,MM,n / ZA,DA,n: loendus tuleb ridadest endist
            if (ln.StartsWith("MM,", StringComparison.Ordinal))
            {
                var v = SplitValues(ln);
                // MM,AT,1,<id>,1,1,,'<nimi>',,'<ühik>',T|Z: veeru id on 4. väli (püsiv võti), nimi 8. väli.
                int id = v.Count > 3 && int.TryParse(v[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) ? parsed : -1;
                table.AddColumn(v.Count > 7 ? v[7] : $"col{table.Columns.Count}", v.Count > 9 ? v[9] : string.Empty, id);
                continue;
            }
            if (ln.StartsWith("DA,", StringComparison.Ordinal))
            {
                pending = new StringBuilder(ln.Length * 4).Append(ln, 3, ln.Length - 3);
                continue;
            }
        }
        FlushRow();
        return sections;
    }

    private static IEnumerable<string> ReadLines(StreamReader reader)
    {
        string? line;
        while ((line = reader.ReadLine()) != null) yield return line;
    }

    /// <summary>DA/MM rea väärtused: koma ülakomadest väljaspool eraldab; „''” ülakomade sees on ülakoma; väärtused trimmitakse.</summary>
    public static List<string> SplitValues(string s)
    {
        var outList = new List<string>();
        var cur = new StringBuilder();
        bool quoted = false;
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (quoted)
            {
                if (c == '\'')
                {
                    if (i + 1 < s.Length && s[i + 1] == '\'') { cur.Append('\''); i++; continue; }
                    quoted = false;
                }
                else cur.Append(c);
            }
            else if (c == '\'') quoted = true;
            else if (c == ',') { outList.Add(cur.ToString().Trim()); cur.Clear(); }
            else cur.Append(c);
        }
        outList.Add(cur.ToString().Trim());
        return outList;
    }

    /// <summary>Veerunime võrdlusvõti: umlaudid ASCII-ks (ä→ae, ö→oe, ü→ue, ß→ss), väiketähed, üks tühik.</summary>
    public static string NormalizeName(string? name)
    {
        var sb = new StringBuilder();
        bool space = false;
        foreach (char raw in (name ?? string.Empty).Trim())
        {
            char c = char.ToLowerInvariant(raw);
            if (char.IsWhiteSpace(c)) { if (!space && sb.Length > 0) sb.Append(' '); space = true; continue; }
            space = false;
            switch (c)
            {
                case 'ä': sb.Append("ae"); break;
                case 'ö': sb.Append("oe"); break;
                case 'ü': sb.Append("ue"); break;
                case 'ß': sb.Append("ss"); break;
                default: sb.Append(c); break;
            }
        }
        return sb.ToString().TrimEnd();
    }

    /// <summary>LST arv (punkt komakohaks, ka koma lubatud); null, kui tühi või loetamatu.</summary>
    public static double? Num(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        return double.TryParse(s.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) ? v : null;
    }

    /// <summary>EINRICHTEPLAN_INFO.Datum: dd.MM.yyyy (ka d.M.yyyy, dd.MM.yy, yyyy-MM-dd); null, kui loetamatu.</summary>
    public static DateTime? Date(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        string[] formats = { "dd.MM.yyyy", "d.M.yyyy", "dd.MM.yy", "d.M.yy", "yyyy-MM-dd", "dd.MM.yyyy HH:mm:ss", "dd.MM.yyyy HH:mm" };
        return DateTime.TryParseExact(s.Trim(), formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
    }
}

/// <summary>Üks BD…ED sektsioon (NC-programm või töö päis): tabelid nime järgi.</summary>
public sealed class LstSection
{
    public Dictionary<string, LstTable> Tables { get; } = new(StringComparer.OrdinalIgnoreCase);

    public LstTable? Table(string name) => Tables.TryGetValue(name, out var t) ? t : null;

    /// <summary>Tabeli esimene rida (puudumisel tühi).</summary>
    public LstRow FirstRow(string name) => Table(name) is { Rows.Count: > 0 } t ? t.Rows[0] : LstRow.Empty;
}

/// <summary>LST tabel: veerud (nimi, ühik, id) ja read. Veerg on adresseeritav id (<see cref="IndexOfId"/>) või nime järgi
/// (<see cref="IndexOf"/>: registris olev kanooniline nimi → id, muidu nimi).</summary>
public sealed class LstTable
{
    public LstTable(string name) => Name = name;
    public string Name { get; }
    public List<(string Name, string Unit)> Columns { get; } = new();
    /// <summary>Veergude id-d (<c>MM,AT,1,&lt;id&gt;,…</c>), sama järjekord kui <see cref="Columns"/>; -1 = id loetamatu.</summary>
    public List<int> ColumnIds { get; } = new();
    public List<LstRow> Rows { get; } = new();
    private readonly Dictionary<string, int> _index = new(StringComparer.Ordinal);
    private readonly Dictionary<int, int> _idIndex = new();

    internal void AddColumn(string name, string unit, int id = -1)
    {
        _index.TryAdd(LstFileReader.NormalizeName(name), Columns.Count);
        if (id >= 0) _idIndex.TryAdd(id, Columns.Count);
        Columns.Add((name, unit));
        ColumnIds.Add(id);
    }

    internal void AddRow(List<string> values) => Rows.Add(new LstRow(this, values));

    /// <summary>Veeru indeks id järgi (-1 kui tabelis sellist id-d pole).</summary>
    public int IndexOfId(int id) => _idIndex.TryGetValue(id, out var i) ? i : -1;

    /// <summary>
    /// Veeru indeks (-1 kui pole). Nimi, mille id on <see cref="LstColumnIds"/> registris (importija väljad), leitakse <b>id järgi</b>
    /// (püsiv võti: sama id all on eri TruTopsi väljaannetes erinev nimi); kui tabelis seda id-d pole, otsitakse nime järgi
    /// (normaliseeritult: umlaudid, tõstutundetu). Registris puuduv nimi otsitakse ainult nime järgi.
    /// </summary>
    public int IndexOf(string name)
    {
        string key = LstFileReader.NormalizeName(name);
        if (LstColumnIds.TryGetId(Name, key, out int id) && _idIndex.TryGetValue(id, out int byId)) return byId;
        return _index.TryGetValue(key, out var i) ? i : -1;
    }

    /// <summary>Registri väljad, mis tabelis on olemas id järgi, aga teise (variant)nimega kui kanooniline: (id, kanooniline nimi,
    /// tegelik nimi). Nimepõhine otsing ei leiaks neid.</summary>
    public IEnumerable<(int Id, string Canonical, string Actual)> NameVariants()
    {
        foreach (var (canonical, id) in LstColumnIds.Fields(Name))
            if (_idIndex.TryGetValue(id, out int i) && LstFileReader.NormalizeName(Columns[i].Name) != canonical)
                yield return (id, canonical, Columns[i].Name);
    }
}

/// <summary>LST tabeli rida: väärtused veeru nime (<see cref="LstTable.IndexOf"/>: id → nimi) või id järgi (puuduv = tühi).</summary>
public sealed class LstRow
{
    public static readonly LstRow Empty = new(null, new List<string>());
    private readonly LstTable? _table;
    public IReadOnlyList<string> Values { get; }

    internal LstRow(LstTable? table, List<string> values) { _table = table; Values = values; }

    public string this[string column]
    {
        get
        {
            if (_table == null) return string.Empty;
            int i = _table.IndexOf(column);
            return i >= 0 && i < Values.Count ? Values[i] : string.Empty;
        }
    }

    /// <summary>Väärtus veeru id järgi (puuduv veerg või lühike rida = tühi).</summary>
    public string ById(int id)
    {
        if (_table == null) return string.Empty;
        int i = _table.IndexOfId(id);
        return i >= 0 && i < Values.Count ? Values[i] : string.Empty;
    }

    public bool Has(string column) => _table != null && _table.IndexOf(column) is var i && i >= 0 && i < Values.Count;

    public bool HasId(int id) => _table != null && _table.IndexOfId(id) is var i && i >= 0 && i < Values.Count;

    public double? Num(string column) => LstFileReader.Num(this[column]);

    public double? NumById(int id) => LstFileReader.Num(ById(id));
}
