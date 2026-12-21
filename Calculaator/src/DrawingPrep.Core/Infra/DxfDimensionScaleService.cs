using System.Globalization;
using System.Text.RegularExpressions;
using FinestSteelCalculator.Core.Common;
using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.Infrastructure.Services;

public sealed record DxfDimensionScale(double? SuggestedScale, int EvidenceCount, bool Conflict, string Message, string? MessageEn = null)
{
    /// <summary>The message in the language of the interface: English for "en" when there is an English twin, otherwise the Estonian <see cref="Message"/>.</summary>
    public string Text(string? language) => BilingualText.Pick(Message, MessageEn, language);
}

/// <summary>One linear, aligned or ordinate dimension of a drawing as scale evidence. <c>Shown ÷ Geometry</c> is the scale of
/// the view the dimension belongs to (real size ÷ drawn size): what the drawing displays against what it measures.
/// <c>Lfac</c> is the dimension style's DIMLFAC (NaN when the style is unreadable).</summary>
public sealed record DimensionEvidence(string Kind, double Shown, double Geometry, double Lfac, double Ax, double Ay, double Bx, double By, bool Override)
{
    /// <summary>The drawing really shows a number (display block text or a typed override), not only a style factor.</summary>
    public bool HasDisplay => double.IsFinite(Shown) && Shown > 0;
    /// <summary>Displayed number ÷ measured geometry; the DIMLFAC when only the style is known.</summary>
    public double Ratio => HasDisplay && Geometry > 1e-9 ? Shown / Geometry : Lfac;
    /// <summary>The dimension sits on a region when its anchor points do. An ordinate dimension measures from a datum that can lie anywhere
    /// (other view, outside the part): only the measured feature (B) has to be on the region.</summary>
    public bool Within(Func<double, double, bool> inside) => Kind == "ordinate" ? inside(Bx, By) : inside(Ax, Ay) && inside(Bx, By);
}

/// <summary>What the drawing file itself says about its scale and layout, read before geometry is turned into contours:
/// dimension evidence, positions of text (title block detection) and the mass note. Produced from a DWG document or from DXF text.</summary>
public sealed class DrawingHints
{
    /// <summary>"dwg" or "dxf".</summary>
    public string Source { get; init; } = "";
    public string Version { get; set; } = "";
    public List<DimensionEvidence> Dimensions { get; init; } = new();
    /// <summary>Insertion points of text, attributes and blocks that hold text. A title block surrounds several of them.</summary>
    public List<Point2D> TextAnchors { get; init; } = new();
    /// <summary>"Mass: x kg" of the drawing's own note; null when absent or when the notes disagree.</summary>
    public double? MassKg { get; set; }
    /// <summary>$MEASUREMENT = metric; null when the file does not say.</summary>
    public bool? MetricUnits { get; set; }
    /// <summary>All model-space dimension entities of any kind (evidence is a subset of them).</summary>
    public int DimensionCount { get; set; }
    /// <summary>False when a dimension style that dimensions use could not be read (DIMLFAC unknown or wrong).</summary>
    public bool StylesReadable { get; set; } = true;
}

/// <summary>Reading of dimension text, shared by the DWG and DXF readers.</summary>
public static class DimensionText
{
    public enum Kind
    {
        /// <summary>Empty, "&lt;&gt;" and its decorations: the dimension shows what it measures.</summary>
        Plain,
        /// <summary>A typed number ("100", "100 mm"): a claim about the real size.</summary>
        Number,
        /// <summary>Anything else ("1500 max.", tolerances, prefixes): no scale evidence.</summary>
        Other
    }

    // "", "<>", "(<>)", "<>(4x)", "%%c<>", "R<>"
    private static readonly Regex PlainOverride = new(@"^\(?\s*(?:%%c|Ø|R)?\s*<>\s*\)?\s*(?:\(\s*\d+\s*x\s*\)|x\d+)?(?:\s*\|?\s*\(\s*\d+\s*x\s*\))?\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex NumberOverride = new(@"^\d+(?:[.,]\d+)?\s*(?:mm)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex FormatCode = new(@"\\[A-Za-z][^;\\{}]*;", RegexOptions.CultureInvariant);
    private static readonly Regex FirstNumberPattern = new(@"[-+]?\d+(?:[.,]\d+)?", RegexOptions.CultureInvariant);

    /// <summary>MText without its formatting codes (\fGDT; \H2.5x;), line breaks as " | ".</summary>
    public static string Clean(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        string s = FormatCode.Replace(text, "");
        return s.Replace("\\P", " | ").Replace("\r\n", " | ").Replace("\n", " | ").Replace("{", "").Replace("}", "").Trim();
    }

    public static double? FirstNumber(string? text)
    {
        var m = FirstNumberPattern.Match(Clean(text));
        return m.Success && double.TryParse(m.Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double d) ? Math.Abs(d) : null;
    }

    public static Kind Classify(string? overrideText, out double number)
    {
        number = double.NaN;
        string t = (overrideText ?? "").Trim();
        if (t.Length == 0 || PlainOverride.IsMatch(t)) return Kind.Plain;
        if (NumberOverride.IsMatch(t)
            && double.TryParse(Regex.Replace(t, "mm", "", RegexOptions.IgnoreCase).Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out number) && number > 0)
            return Kind.Number;
        return Kind.Other;
    }

    /// <summary>Evidence of one dimension, or null when it says nothing about the scale (other text, no number and no style).</summary>
    public static DimensionEvidence? Evidence(string kind, string? overrideText, IEnumerable<string?> displayedTexts, double geometry, double lfac,
        double ax, double ay, double bx, double by)
    {
        if (!(geometry > 1e-6)) return null;
        var type = Classify(overrideText, out double typed);
        if (type == Kind.Other) return null;
        double shown = double.NaN;
        if (type == Kind.Number) shown = typed;
        else
            foreach (var text in displayedTexts)
                if (FirstNumber(text) is double n) { shown = n; break; }
        if (!double.IsFinite(shown) && !(double.IsFinite(lfac) && lfac > 0)) return null;
        return new DimensionEvidence(kind, shown, geometry, lfac > 0 ? lfac : double.NaN, ax, ay, bx, by, type == Kind.Number);
    }

    private static readonly Regex MassPattern = new(@"(?:mass|kaal|weight|mass\s*\[kg\])\s*[:=]?\s*(\d+(?:[.,]\d+)?)\s*kg", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>"Mass: 12.5 kg" of a title block note.</summary>
    public static double? MassNote(string? text)
    {
        var m = MassPattern.Match(Clean(text));
        return m.Success && double.TryParse(m.Groups[1].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double kg) && kg > 0 ? kg : null;
    }

    /// <summary>One value from all notes, or null when there is none or the notes disagree.</summary>
    public static double? CombineMass(IEnumerable<double> notes)
    {
        var list = notes.ToList();
        return list.Count > 0 && list.All(v => Math.Abs(v / list[0] - 1) < 1e-6) ? list[0] : null;
    }
}

/// <summary>Uses numeric overrides of model-space linear DIMENSION entities, never free text.
/// Suggestions require review: overridden dimensions can be intentional or a broken view.
/// <see cref="Collect"/> reads the richer evidence (DIMLFAC, displayed text of the dimension blocks, title block texts) for the
/// contour-aware scale decision.</summary>
public static class DxfDimensionScaleService
{
    public static DxfDimensionScale Analyze(string path, CancellationToken ct = default)
    {
        if (new FileInfo(path).Length > 50_000_000)
            return new(null, 0, false, "Mõõtkava analüüs: fail ületab 50 MB; kontrolli mõõtu käsitsi.", "Scale analysis: the file exceeds 50 MB; check the dimension by hand.");
        using var reader = new StreamReader(DrawingFileAccess.OpenRead(path));       // shared like a viewer (StreamReader(path) fails while a CAD program holds a write handle)
        var records = new List<Dictionary<int, string>>();
        Dictionary<int, string>? current = null;
        bool modelEntities = false;
        while (reader.ReadLine() is string codeText)
        {
            ct.ThrowIfCancellationRequested();
            string? value = reader.ReadLine();
            if (value == null || !int.TryParse(codeText.Trim(), out int code))
                return new(null, 0, false, "Mõõtkava analüüs: ASCII DXF pole loetav; kontrolli mõõtu käsitsi.", "Scale analysis: the ASCII DXF is not readable; check the dimension by hand.");
            value = value.Trim();
            if (code == 0)
            {
                if (current != null) records.Add(current);
                current = null;
                if (value == "ENDSEC") modelEntities = false;
                if (modelEntities && value == "DIMENSION") current = new();
            }
            if (code == 2 && value == "ENTITIES") modelEntities = true;
            if (current != null) current.TryAdd(code, value);
        }
        if (current != null) records.Add(current);
        var ratios = new List<double>();
        foreach (var d in records)
        {
            if (d.GetValueOrDefault(67) == "1" || (d.TryGetValue(410, out var layout) && !layout.Equals("Model", StringComparison.OrdinalIgnoreCase))) continue;
            if (!int.TryParse(d.GetValueOrDefault(70), out int type) || (type & 7) is not (0 or 1)) continue;
            string label = d.GetValueOrDefault(1) ?? "";
            // Reject tolerances, prefixes, diameter/angle and annotation formatting.
            if (!Regex.IsMatch(label, @"^\d+(?:[.,]\d+)?\s*(?:mm)?$", RegexOptions.IgnoreCase)) continue;
            if (!double.TryParse(Regex.Replace(label, "mm", "", RegexOptions.IgnoreCase).Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double stated) || stated <= 0) continue;
            double Read(int code) => double.TryParse(d.GetValueOrDefault(code), NumberStyles.Float, CultureInfo.InvariantCulture, out double n) ? n : double.NaN;
            double dx = Read(14) - Read(13), dy = Read(24) - Read(23);
            double actual = (type & 7) == 1 ? Math.Sqrt(dx * dx + dy * dy)
                : Math.Abs(dx * Math.Cos((double.IsFinite(Read(50)) ? Read(50) : 0) * Math.PI / 180)
                    + dy * Math.Sin((double.IsFinite(Read(50)) ? Read(50) : 0) * Math.PI / 180));
            if (!double.IsFinite(actual) || actual <= 1e-6) continue;
            double ratio = stated / actual;
            if (double.IsFinite(ratio) && ratio >= .001 && ratio <= 1000) ratios.Add(ratio);
        }
        if (ratios.Count == 0) return new(null, 0, false, "Seotud arvulisi mõõduülekirjutusi ei leitud. Kontrolli ühikut ja tegelikku mõõtu.",
            "No related numeric dimension overrides were found. Check the unit and the real size.");
        ratios.Sort();
        double scale = ratios[ratios.Count / 2];
        bool conflict = ratios.Any(r => Math.Abs(r / scale - 1) > .01);
        return conflict ? new(null, ratios.Count, true, "Mõõdud annavad erineva mõõtkava. Võimalik katkestatud vaade või mitu mõõtkava; automaatne teisendus keelatud.",
                "The dimensions give different scales. Possibly a broken view or several scales; automatic conversion is disabled.")
            : new(scale, ratios.Count, false, FormattableString.Invariant($"Mõõtude järgi soovitus ×{scale:0.######} ({ratios.Count} seotud mõõtu). Kontrolli enne kasutamist."),
                FormattableString.Invariant($"Suggestion from the dimensions ×{scale:0.######} ({ratios.Count} related dimensions). Check before use."));
    }

    private sealed class Record(string type)
    {
        public string Type { get; } = type;
        public bool Paper { get; set; }
        public Dictionary<int, string> First { get; } = new();
        public List<string> Chunks { get; } = new();   // MTEXT continuation (3) and last chunk (1) in file order
    }

    /// <summary>Evidence of an ASCII DXF: dimensions of the model space with their DIMLFAC and the text their display
    /// blocks show, text anchors for title block detection and the mass note. Null when the file cannot be read as ASCII
    /// DXF or is over 50 MB (the caller then keeps <see cref="Analyze"/>).</summary>
    public static DrawingHints? Collect(string path, CancellationToken ct = default)
    {
        try
        {
            if (new FileInfo(path).Length > 50_000_000) return null;
            using var reader = new StreamReader(DrawingFileAccess.OpenRead(path));
            return Parse(reader, ct);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException) { return null; }
    }

    private static DrawingHints? Parse(StreamReader reader, CancellationToken ct)
    {
        var hints = new DrawingHints { Source = "dxf" };
        var styles = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);        // DIMSTYLE name -> DIMLFAC
        var blockTexts = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase); // block name -> texts
        var dimensions = new List<Record>();
        var inserts = new List<(string Block, double X, double Y)>();
        var modelTexts = new List<(double X, double Y, string Text)>();
        string section = "", block = "", pendingHeader = "";
        bool expectSectionName = false;
        Record? current = null;
        void Flush()
        {
            if (current == null) return;
            var r = current; current = null;
            double Num(int code) => double.TryParse(r.First.GetValueOrDefault(code), NumberStyles.Float, CultureInfo.InvariantCulture, out double n) ? n : double.NaN;
            switch (r.Type)
            {
                case "DIMSTYLE":
                    if (r.First.TryGetValue(2, out var styleName)) styles[styleName] = double.IsFinite(Num(144)) ? Num(144) : 1;
                    break;
                case "BLOCK":
                    block = r.First.GetValueOrDefault(2) ?? "";
                    break;
                case "DIMENSION":
                    if (section == "ENTITIES") dimensions.Add(r);
                    break;
                case "INSERT":
                    if (section == "ENTITIES" && !r.Paper && r.First.TryGetValue(2, out var blockName)) inserts.Add((blockName, Num(10), Num(20)));
                    break;
                case "MTEXT" or "TEXT" or "ATTRIB":
                {
                    string text = r.Type == "MTEXT" ? string.Concat(r.Chunks) : r.First.GetValueOrDefault(1) ?? "";
                    if (section == "ENTITIES" && !r.Paper) modelTexts.Add((Num(10), Num(20), text));
                    else if (section == "BLOCKS" && block.Length > 0)
                    {
                        if (!blockTexts.TryGetValue(block, out var list)) blockTexts[block] = list = new();
                        list.Add(text);
                    }
                    break;
                }
            }
        }
        while (reader.ReadLine() is string codeText)
        {
            ct.ThrowIfCancellationRequested();
            string? value = reader.ReadLine();
            if (value == null || !int.TryParse(codeText.Trim(), out int code)) return null;
            value = value.Trim();
            if (code == 0)
            {
                Flush();
                expectSectionName = value == "SECTION";
                if (value == "ENDSEC") section = "";
                else if (value == "ENDBLK") block = "";
                else if ((section is "ENTITIES" or "BLOCKS" or "TABLES") && (value is "DIMENSION" or "DIMSTYLE" or "BLOCK" or "INSERT" or "MTEXT" or "TEXT" or "ATTRIB"))
                    current = new Record(value);
                continue;
            }
            if (code == 2 && expectSectionName) { section = value; expectSectionName = false; continue; }
            if (section == "HEADER")
            {
                if (code == 9) pendingHeader = value;
                else if (code == 70 && pendingHeader == "$MEASUREMENT") { hints.MetricUnits = value == "1"; pendingHeader = ""; }
                continue;
            }
            if (current == null) continue;
            if (code is 1 or 3 && current.Type == "MTEXT") current.Chunks.Add(value);
            if (code == 67 && value == "1") current.Paper = true;
            current.First.TryAdd(code, value);
        }
        Flush();
        // dimensions: model space only, linear / aligned / ordinate
        hints.DimensionCount = dimensions.Count(d => !d.Paper && !(d.First.TryGetValue(410, out var layout) && !layout.Equals("Model", StringComparison.OrdinalIgnoreCase)));
        foreach (var d in dimensions)
        {
            if (d.Paper || (d.First.TryGetValue(410, out var layout) && !layout.Equals("Model", StringComparison.OrdinalIgnoreCase))) continue;
            if (!int.TryParse(d.First.GetValueOrDefault(70), out int type)) continue;
            double Num(int code) => double.TryParse(d.First.GetValueOrDefault(code), NumberStyles.Float, CultureInfo.InvariantCulture, out double n) ? n : double.NaN;
            string kind; double geometry, ax, ay, bx, by;
            switch (type & 7)
            {
                case 0:
                {
                    kind = "linear"; ax = Num(13); ay = Num(23); bx = Num(14); by = Num(24);
                    double rotation = (double.IsFinite(Num(50)) ? Num(50) : 0) * Math.PI / 180;
                    geometry = Math.Abs((bx - ax) * Math.Cos(rotation) + (by - ay) * Math.Sin(rotation));
                    break;
                }
                case 1:
                    kind = "aligned"; ax = Num(13); ay = Num(23); bx = Num(14); by = Num(24);
                    geometry = Math.Sqrt((bx - ax) * (bx - ax) + (by - ay) * (by - ay));
                    break;
                case 6:
                    // ordinate: 10 = origin of the dimension, 13 = measured feature; bit 64 = X datum
                    kind = "ordinate"; ax = Num(10); ay = Num(20); bx = Num(13); by = Num(23);
                    geometry = (type & 64) != 0 ? Math.Abs(bx - ax) : Math.Abs(by - ay);
                    break;
                default: continue;
            }
            if (!double.IsFinite(geometry) || !double.IsFinite(ax + ay + bx + by)) continue;
            double lfac = d.First.TryGetValue(3, out var styleName) && styles.TryGetValue(styleName, out double f) ? Math.Abs(f) : double.NaN;
            var displayed = d.First.TryGetValue(2, out var blockName) && blockTexts.TryGetValue(blockName, out var texts) ? texts : new List<string>();
            var evidence = DimensionText.Evidence(kind, d.First.GetValueOrDefault(1), displayed, geometry, lfac, ax, ay, bx, by);
            if (evidence != null) hints.Dimensions.Add(evidence);
        }
        // text anchors and the mass note: texts of the model space and blocks inserted into it
        var textBlocks = blockTexts.Where(b => !b.Key.StartsWith("*D", StringComparison.OrdinalIgnoreCase) && b.Value.Count > 0).ToDictionary(b => b.Key, b => b.Value, StringComparer.OrdinalIgnoreCase);
        var masses = new List<double>();
        foreach (var (x, y, text) in modelTexts)
        {
            if (double.IsFinite(x + y)) hints.TextAnchors.Add(new Point2D(x, y));
            if (DimensionText.MassNote(text) is double kg) masses.Add(kg);
        }
        foreach (var (name, x, y) in inserts)
        {
            if (!textBlocks.TryGetValue(name, out var texts)) continue;
            if (double.IsFinite(x + y)) hints.TextAnchors.Add(new Point2D(x, y));
            foreach (var text in texts) if (DimensionText.MassNote(text) is double kg) masses.Add(kg);
        }
        hints.MassKg = DimensionText.CombineMass(masses);
        return hints;
    }
}
