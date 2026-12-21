using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using ClosedXML.Excel;

namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>
/// Koguste tabel (Jüri 27.10): Exceli (.xlsx/.xlsm) või tekstitabel (.csv/.txt/.tsv), kus on jooniste nimed ja kogused. Nimed sobitatakse
/// juba laaditud detailidega (DXF-i nimi), kogused täidetakse tabelist. Veerud leitakse päise järgi („nimi/joonis/detail/drawing/part/name”,
/// „kogus/tk/qty/quantity/pcs/arv”); päiseta tabelis on nimi esimene tekstiveerg ja kogus esimene täisarvuveerg. Sobitamine: täpne nimi
/// (tõstutundetu, ilma laiendi, koguse tähise „_2TK/2 pce” ja eraldajateta), siis ühene eesliide, siis ühene sisaldumine. Midagi ei oletata:
/// mitmele detailile sobiv ebatäpne nimi jääb sobitamata ja operaator näeb selle eelvaateaknas.
/// </summary>
public static class QuantityTable
{
    /// <param name="ThicknessMm">Paksus tabeli veerust „Paksus / Thickness / t / mm” (Jüri 27.10); null = veergu pole või lahter tühi.</param>
    public sealed record Row(string Name, int Quantity, int Line, double? ThicknessMm = null);

    /// <summary>Üks sobitus: sihtobjekt, selle nimi, tabeli rida ja kuidas see sobitus („täpne”, „eesliide”, „sisaldub”).</summary>
    public sealed record Matched<T>(T Target, string TargetName, Row Row, string How);

    public sealed record Result<T>(string Source, IReadOnlyList<Row> Rows, IReadOnlyList<Matched<T>> Matches, IReadOnlyList<Row> UnmatchedRows, IReadOnlyList<T> UnmatchedTargets);

    public static readonly string[] Extensions = { ".xlsx", ".xlsm", ".csv", ".txt", ".tsv" };
    public const string FileFilter = "Koguste tabel (*.xlsx;*.xlsm;*.csv;*.txt;*.tsv)|*.xlsx;*.xlsm;*.csv;*.txt;*.tsv|Excel (*.xlsx;*.xlsm)|*.xlsx;*.xlsm|Tekst (*.csv;*.txt;*.tsv)|*.csv;*.txt;*.tsv|Kõik failid (*.*)|*.*";

    private static readonly Regex NameHeader = new(@"^(nimi|nimetus|joonis|joonise\s*nr|joonise\s*nimi|detail|detaili\s*nimi|part|part\s*name|name|drawing|drawing\s*no|artikkel|item|pos|positsioon)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex QtyHeader = new(@"^(kogus|kogused|tk|tükki|arv|qty|quantity|pcs|pieces|count|anzahl|stk|määrä|antal)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex ThicknessHeader = new(@"^(paksus|paksus\s*mm|thickness|thk|t|s|mm|dicke|tjocklek|paksus,?\s*mm)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex ThicknessText = new(@"^\s*(\d{1,3}(?:[.,]\d{1,2})?)\s*(?:mm)?\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex QtyText = new(@"^\s*(\d{1,6})(?:[.,]0+)?\s*(?:tk|pcs?|pce|x|st|stk)?\s*\.?\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex QuantitySuffix = new(@"[\s_\-]*\(?\d{1,4}\s*(?:tk|pcs?|pce|x|st|stk)\)?\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Extension = new(@"\.(dxf|dwg|step|stp|iges|igs|pdf|box)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Separators = new(@"[\s_\-\.\/\\,;:]+", RegexOptions.CultureInvariant);

    public static bool IsTableFile(string path) => Extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    /// <summary>Loeb tabeli read; viga (loetamatu fail, veerge ei leitud) tuleb <see cref="InvalidDataException"/>-ina eestikeelse sõnumiga.</summary>
    public static List<Row> Read(string path)
    {
        string ext = Path.GetExtension(path).ToLowerInvariant();
        List<List<string>> cells = ext is ".xlsx" or ".xlsm" ? ReadExcel(path) : ReadText(path);
        return Extract(cells, Path.GetFileName(path));
    }

    private static List<List<string>> ReadExcel(string path)
    {
        using var workbook = new XLWorkbook(path);
        foreach (var sheet in workbook.Worksheets)
        {
            var used = sheet.RangeUsed();
            if (used == null) continue;
            var rows = new List<List<string>>();
            foreach (var row in used.Rows())
            {
                var values = row.Cells().Select(c => c.IsEmpty() ? "" : c.GetFormattedString().Trim()).ToList();
                if (values.Any(v => v.Length > 0)) rows.Add(values);
            }
            if (rows.Count > 0) return rows;   // esimene leht, kus on andmeid
        }
        throw new InvalidDataException("Exceli failis ei ole ühtegi täidetud lehte.");
    }

    private static List<List<string>> ReadText(string path)
    {
        string text = File.ReadAllText(path, DetectEncoding(path));
        var lines = text.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Trim().Length > 0).ToList();
        if (lines.Count == 0) throw new InvalidDataException("Tekstifail on tühi.");
        char delimiter = new[] { '\t', ';', ',' }.OrderByDescending(d => lines.Take(20).Sum(l => l.Count(ch => ch == d))).First();
        if (lines.Take(20).Sum(l => l.Count(ch => ch == delimiter)) == 0) delimiter = ' ';
        return lines.Select(l => SplitLine(l, delimiter)).ToList();
    }

    private static List<string> SplitLine(string line, char delimiter)
    {
        if (delimiter == ' ')
        {
            // Tühikutega eraldatud: nimi on kõik peale viimase (arvu) välja.
            var parts = line.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            return parts.Length >= 2 && QtyText.IsMatch(parts[^1]) ? new List<string> { string.Join(' ', parts[..^1]), parts[^1] } : new List<string> { line.Trim() };
        }
        var result = new List<string>();
        var current = new StringBuilder();
        bool quoted = false;
        foreach (char ch in line)
        {
            if (ch == '"') { quoted = !quoted; continue; }
            if (ch == delimiter && !quoted) { result.Add(current.ToString().Trim()); current.Clear(); continue; }
            current.Append(ch);
        }
        result.Add(current.ToString().Trim());
        return result;
    }

    private static Encoding DetectEncoding(string path)
    {
        var bytes = File.ReadAllBytes(path);
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) return Encoding.UTF8;
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE) return Encoding.Unicode;
        try { new UTF8Encoding(false, true).GetString(bytes); return Encoding.UTF8; }
        catch (DecoderFallbackException) { return Encoding.Latin1; }   // Windows-1257/1252 täpitähed loetavad piisavalt sobitamiseks
    }

    private static List<Row> Extract(List<List<string>> cells, string source)
    {
        int width = cells.Max(r => r.Count);
        int nameCol = -1, qtyCol = -1, thicknessCol = -1, start = 0;
        // 1. Päis: rida, kus on nii nime kui ka koguse pealkiri (esimese 10 rea seas); paksuse veerg on valikuline.
        for (int r = 0; r < Math.Min(10, cells.Count) && nameCol < 0; r++)
        {
            var row = cells[r];
            int n = row.FindIndex(c => NameHeader.IsMatch(c.Trim())), q = row.FindIndex(c => QtyHeader.IsMatch(c.Trim()));
            if (n >= 0 && q >= 0 && n != q)
            {
                nameCol = n; qtyCol = q; start = r + 1;
                thicknessCol = row.FindIndex(c => ThicknessHeader.IsMatch(c.Trim()));
                if (thicknessCol == n || thicknessCol == q) thicknessCol = -1;
            }
        }
        // 2. Päiseta: esimene valdavalt tekstiveerg = nimi, esimene valdavalt täisarvuveerg = kogus.
        if (nameCol < 0)
        {
            int best = -1, bestScore = 0;
            for (int c = 0; c < width; c++)
            {
                int score = cells.Count(r => c < r.Count && r[c].Length > 0 && !QtyText.IsMatch(r[c]));
                if (score > bestScore) { bestScore = score; best = c; }
            }
            nameCol = best;
            for (int c = 0; c < width && qtyCol < 0; c++)
            {
                if (c == nameCol) continue;
                int numeric = cells.Count(r => c < r.Count && QtyText.IsMatch(r[c]));
                if (numeric > 0 && numeric >= cells.Count(r => c < r.Count && r[c].Length > 0) / 2) qtyCol = c;
            }
        }
        if (nameCol < 0 || qtyCol < 0)
            throw new InvalidDataException($"{source}: ei leidnud nime ja koguse veergu. Pane päisesse „Nimi” ja „Kogus” või kaks veergu: nimi, kogus.");
        var rows = new List<Row>();
        for (int r = start; r < cells.Count; r++)
        {
            var row = cells[r];
            if (nameCol >= row.Count || qtyCol >= row.Count) continue;
            string name = row[nameCol].Trim();
            var m = QtyText.Match(row[qtyCol]);
            if (name.Length == 0 || !m.Success || !int.TryParse(m.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int qty) || qty < 1) continue;
            double? thickness = null;
            if (thicknessCol >= 0 && thicknessCol < row.Count)
            {
                var t = ThicknessText.Match(row[thicknessCol]);
                if (t.Success && double.TryParse(t.Groups[1].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double mm) && mm > 0) thickness = mm;
            }
            rows.Add(new Row(name, qty, r + 1, thickness));
        }
        if (rows.Count == 0) throw new InvalidDataException($"{source}: tabelis ei ole ühtegi rida, kus oleks nimi ja kogus (≥ 1).");
        return rows;
    }

    /// <summary>Võrdlusnimi: väiketähed, ilma laiendi, koguse tähise (_2TK, 3 pce) ja eraldajateta („EM-2758_447688+B” → „em2758447688+b”).</summary>
    public static string Normalize(string? name)
    {
        string value = (name ?? "").Trim();
        value = Extension.Replace(value, "");
        value = QuantitySuffix.Replace(value, "");
        value = Separators.Replace(value, "");
        return value.ToLowerInvariant();
    }

    /// <summary>Kiri v2 (ülevaatus): kogu töö tabelis sobitunud detailinimed, mis on mitmes partiis – igaüks saab sama tabelikoguse
    /// (tabelis on nimi üks kord). Tagastab nimed (esimese detaili kirjapildis) koos partiide arvuga, nime järgi.</summary>
    public static List<(string Name, int Batches)> NamesInSeveralGroups<T>(Result<T> result, Func<T, int> groupOf) where T : class
        => result.Matches.GroupBy(m => Normalize(m.TargetName))
            .Select(g => (Name: g.First().TargetName, Batches: g.Select(m => groupOf(m.Target)).Distinct().Count()))
            .Where(x => x.Batches > 1).OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>Sobitab tabeli read sihtobjektidega. Täpne nimi võib sobida mitme detailiga (sama joonis kaks korda); eesliide ja sisaldumine
    /// ainult siis, kui sobib täpselt üks detail ja üks rida.</summary>
    public static Result<T> Match<T>(IEnumerable<T> targets, Func<T, string> nameOf, IReadOnlyList<Row> rows, string source) where T : class
    {
        var targetList = targets.ToList();
        var norm = targetList.ToDictionary(t => t, t => Normalize(nameOf(t)));
        var matches = new List<Matched<T>>();
        var usedRows = new HashSet<Row>();
        var done = new HashSet<T>();

        var byNorm = rows.GroupBy(r => Normalize(r.Name)).Where(g => g.Key.Length > 0).ToDictionary(g => g.Key, g => g.Last());   // korduv nimi: viimane rida kehtib
        foreach (var t in targetList)
            if (byNorm.TryGetValue(norm[t], out var row)) { matches.Add(new Matched<T>(t, nameOf(t), row, "täpne")); usedRows.Add(row); done.Add(t); }

        foreach (var row in rows.Where(r => !usedRows.Contains(r)))
        {
            string key = Normalize(row.Name);
            if (key.Length < 3) continue;
            var prefix = targetList.Where(t => !done.Contains(t) && (norm[t].StartsWith(key, StringComparison.Ordinal) || key.StartsWith(norm[t], StringComparison.Ordinal))).ToList();
            var hit = prefix.Count == 1 ? (prefix[0], "eesliide") : ((T?)null, "");
            if (hit.Item1 == null)
            {
                var contains = targetList.Where(t => !done.Contains(t) && norm[t].Length >= 3 && (norm[t].Contains(key, StringComparison.Ordinal) || key.Contains(norm[t], StringComparison.Ordinal))).ToList();
                if (contains.Count == 1) hit = (contains[0], "sisaldub");
            }
            if (hit.Item1 is { } target) { matches.Add(new Matched<T>(target, nameOf(target), row, hit.Item2)); usedRows.Add(row); done.Add(target); }
        }
        return new Result<T>(source, rows, matches, rows.Where(r => !usedRows.Contains(r)).ToList(), targetList.Where(t => !done.Contains(t)).ToList());
    }
}
