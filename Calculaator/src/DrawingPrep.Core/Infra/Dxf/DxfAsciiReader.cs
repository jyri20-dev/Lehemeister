using System.Globalization;
using System.Text;
using FinestSteelCalculator.Core.Common;
using FinestSteelCalculator.Core.Models;
using netDxf;
using netDxf.Blocks;
using netDxf.Entities;
using netDxf.Tables;

namespace FinestSteelCalculator.Infrastructure.Services;

/// <summary>ASCII DXF reader for versions netDxf cannot load (R12 AC1009, R13 AC1012, R14 AC1014, or files
/// without a header) and for newer text files with geometry netDxf would lose (<see cref="NetDxfLosesGeometry"/>). Builds netDxf entities so the same geometry pipeline applies: LINE, ARC, CIRCLE,
/// ELLIPSE, LWPOLYLINE and POLYLINE with bulges, SPLINE, INSERT/MINSERT with nested BLOCKS, layer
/// on/off/frozen state and $INSUNITS. Every other entity type is counted as ignored (annotation) or
/// unsupported (geometry it cannot read), so nothing disappears silently.</summary>
internal static class DxfAsciiReader
{
    public sealed class Result
    {
        public List<EntityObject> ModelSpace { get; } = new();
        public int InsUnits { get; set; }
        public string Version { get; set; } = "";
    }

    /// <summary>Annotation and other entities that never carry cut geometry.</summary>
    private static readonly HashSet<string> NonCutTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "TEXT", "MTEXT", "ATTDEF", "ATTRIB", "DIMENSION", "ARC_DIMENSION", "LEADER", "MULTILEADER", "MLEADER",
        "TOLERANCE", "HATCH", "POINT", "SOLID", "TRACE", "3DFACE", "SHAPE", "IMAGE", "OLE2FRAME", "OLEFRAME",
        "VIEWPORT", "WIPEOUT", "XLINE", "RAY", "UNDERLAY", "PDFUNDERLAY", "DWFUNDERLAY", "DGNUNDERLAY", "LIGHT",
        "SUN", "TABLE", "ACAD_TABLE",
    };

    /// <summary>Geometry netDxf drops on load (ACIS bodies, proxies). Scanned separately for the netDxf path.</summary>
    public static readonly HashSet<string> UnreadableGeometryTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "REGION", "3DSOLID", "BODY", "SURFACE", "PLANESURFACE", "EXTRUDEDSURFACE", "LOFTEDSURFACE",
        "REVOLVEDSURFACE", "SWEPTSURFACE", "NURBSURFACE", "HELIX", "ACAD_PROXY_ENTITY",
    };

    private sealed record Raw(string Type, List<(int Code, string Value)> Codes)
    {
        public List<Raw> Children { get; } = new();
        public string? Str(int code) => Codes.FirstOrDefault(c => c.Code == code).Value;
        public double D(int code, double fallback = 0)
        {
            foreach (var (c, v) in Codes)
                if (c == code)
                    return double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && double.IsFinite(d)
                        ? d : throw new InvalidDataException($"Vigane arv {Type} koodis {code}: „{v}”.");
            return fallback;
        }
        public int I(int code, int fallback = 0)
        {
            foreach (var (c, v) in Codes)
                if (c == code)
                    return int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) ? i : fallback;
            return fallback;
        }
        public IEnumerable<double> All(int code)
            => Codes.Where(c => c.Code == code).Select(c => double.Parse(c.Value, NumberStyles.Float, CultureInfo.InvariantCulture));
    }

    private sealed class BlockDef
    {
        public string Name = "";
        public int Flags;
        public Vector3 Base;
        public List<Raw> Entities = new();
        public Block? Built;
        public bool Building;
    }

    public static bool IsBinary(string path)
    {
        using var s = DrawingFileAccess.OpenRead(path);          // shared like a viewer: a CAD program may hold the file open for writing
        var head = new byte[22];
        int n = s.Read(head, 0, head.Length);
        return n >= 18 && Encoding.ASCII.GetString(head, 0, 18) == "AutoCAD Binary DXF";
    }

    /// <summary>Reads group code / value pairs. UTF-8 when valid, otherwise Latin-1 (codes and numbers are ASCII).
    /// A UTF-8 byte order mark is skipped, as File.ReadAllLines did in the old importer.</summary>
    public static List<(int Code, string Value)> ReadPairs(string path)
    {
        var bytes = DrawingFileAccess.ReadAllBytes(path);        // shared like a viewer (File.ReadAllBytes fails while a CAD program holds a write handle)
        int skip = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
        string text;
        try { text = new UTF8Encoding(false, true).GetString(bytes, skip, bytes.Length - skip); }
        catch (DecoderFallbackException) { text = Encoding.Latin1.GetString(bytes, skip, bytes.Length - skip); }
        var lines = text.Split('\n');
        int count = lines.Length;
        while (count > 0 && lines[count - 1].Trim().Length == 0) count--;
        var pairs = new List<(int, string)>(count / 2);
        for (int i = 0; i + 1 < count; i += 2)
        {
            string codeText = lines[i].Trim();
            if (!int.TryParse(codeText, NumberStyles.Integer, CultureInfo.InvariantCulture, out int code))
                throw new InvalidDataException($"DXF rida {i + 1} ei ole grupikood: „{codeText}”. Fail on vigane või binaarne.")
                    .WithEnglish($"DXF line {i + 1} is not a group code: \"{codeText}\". The file is damaged or binary.");
            pairs.Add((code, lines[i + 1].TrimEnd('\r').Trim()));
        }
        return pairs;
    }

    /// <summary>Header version string ($ACADVER), or empty when missing.</summary>
    public static string HeaderVersion(List<(int Code, string Value)> pairs)
    {
        for (int i = 0; i + 1 < pairs.Count && i < 4000; i++)
            if (pairs[i].Code == 9 && pairs[i].Value.Equals("$ACADVER", StringComparison.OrdinalIgnoreCase))
                return pairs[i + 1].Value.Trim();
        return "";
    }

    /// <summary>Counts entity types in the ENTITIES section that no reader can turn into geometry.</summary>
    public static Dictionary<string, int> ScanUnreadableGeometry(List<(int Code, string Value)> pairs)
    {
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        bool inEntities = false;
        for (int i = 0; i < pairs.Count; i++)
        {
            var (code, value) = pairs[i];
            if (code != 0) continue;
            if (value == "SECTION" && i + 1 < pairs.Count && pairs[i + 1].Code == 2)
                inEntities = pairs[i + 1].Value.Equals("ENTITIES", StringComparison.OrdinalIgnoreCase);
            else if (value == "ENDSEC") inEntities = false;
            else if (inEntities && UnreadableGeometryTypes.Contains(value)) DxfReadReport.Add(counts, value.ToUpperInvariant());
        }
        return counts;
    }

    /// <summary>Names geometry that netDxf loads incompletely, or null: a MINSERT array (netDxf keeps one copy) or a
    /// spline-fit POLYLINE (netDxf keeps only the frame). Curve-fit polylines go the same way, because this reader keeps
    /// their fitted vertices and bulges as written. Text files with any of these are read by this reader.</summary>
    public static string? NetDxfLosesGeometry(List<(int Code, string Value)> pairs)
    {
        bool minsert = false, smoothed = false;
        string section = "";
        for (int i = 0; i < pairs.Count; i++)
        {
            if (pairs[i].Code != 0) continue;
            string type = pairs[i].Value;
            if (type == "SECTION" && i + 1 < pairs.Count && pairs[i + 1].Code == 2) { section = pairs[i + 1].Value.ToUpperInvariant(); continue; }
            if (section is not ("ENTITIES" or "BLOCKS") || type is not ("INSERT" or "POLYLINE")) continue;
            int c70 = 0, c71 = 0;
            for (int j = i + 1; j < pairs.Count && pairs[j].Code != 0; j++)
            {
                if (pairs[j].Code == 70) int.TryParse(pairs[j].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out c70);
                else if (pairs[j].Code == 71) int.TryParse(pairs[j].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out c71);
            }
            // INSERT: 70/71 = column/row count. POLYLINE: 70 flags, 2 = curve-fit, 4 = spline-fit, 16/64 = meshes.
            if (type == "INSERT") minsert |= c70 > 1 || c71 > 1;
            else smoothed |= (c70 & 6) != 0 && (c70 & (16 | 64)) == 0;
        }
        return minsert && smoothed ? "MINSERT-massiiv ja silutud POLYLINE"
            : minsert ? "MINSERT-massiiv" : smoothed ? "silutud POLYLINE (PEDIT Spline/Fit)" : null;
    }

    /// <summary>The English wording of what <see cref="NetDxfLosesGeometry"/> returns.</summary>
    public static string NetDxfLossEn(string estonian) => estonian switch
    {
        "MINSERT-massiiv ja silutud POLYLINE" => "a MINSERT array and a smoothed POLYLINE",
        "MINSERT-massiiv" => "a MINSERT array",
        "silutud POLYLINE (PEDIT Spline/Fit)" => "a smoothed POLYLINE (PEDIT Spline/Fit)",
        _ => estonian
    };

    public static Result Read(string path, DxfReadReport report, CancellationToken ct, bool captureReferences = false)
    {
        if (IsBinary(path))
            throw new InvalidDataException("Binaarne DXF vanemas versioonis kui AutoCAD 2000 ei ole toetatud. Salvesta fail ASCII DXF-ina.")
                .WithEnglish("Binary DXF in a version older than AutoCAD 2000 is not supported. Save the file as ASCII DXF.");
        var pairs = ReadPairs(path);
        var result = new Result { Version = HeaderVersion(pairs) };
        var layers = new Dictionary<string, Layer>(StringComparer.OrdinalIgnoreCase);
        var blocks = new Dictionary<string, BlockDef>(StringComparer.OrdinalIgnoreCase);
        List<Raw>? entities = null;

        for (int i = 0; i < pairs.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (pairs[i].Code != 0 || pairs[i].Value != "SECTION" || i + 1 >= pairs.Count || pairs[i + 1].Code != 2) continue;
            string section = pairs[i + 1].Value.ToUpperInvariant();
            int start = i + 2, end = start;
            while (end < pairs.Count && !(pairs[end].Code == 0 && pairs[end].Value is "ENDSEC" or "EOF")) end++;
            switch (section)
            {
                case "HEADER": ReadHeader(pairs, start, end, result); break;
                case "TABLES": ReadLayers(pairs, start, end, layers); break;
                case "BLOCKS": ReadBlocks(pairs, start, end, blocks); break;
                case "ENTITIES": entities = ReadEntities(pairs, start, end); break;
            }
            i = end;
        }
        if (entities == null) throw new InvalidDataException("DXF-failis puudub ENTITIES sektsioon.").WithEnglish("The DXF file has no ENTITIES section.");

        Layer LayerOf(Raw raw)
        {
            string name = raw.Str(8) ?? "0";
            if (!layers.TryGetValue(name, out var layer)) layers[name] = layer = MakeLayer(name, 0, 7);
            return layer;
        }

        Block? BlockOf(string name)
        {
            if (!blocks.TryGetValue(name, out var def))
            {
                report.Extra.Add(new(ImportSeverity.Blocking, "BLOCK_MISSING", $"INSERT viitab puuduvale plokile „{name}”; see jäi importimata.",
                    $"INSERT refers to a missing block \"{name}\"; it was not imported."));
                return null;
            }
            if (def.Built != null) return def.Built;
            if (def.Building)
            {
                report.Extra.Add(new(ImportSeverity.Blocking, "BLOCK_DEPTH", $"Plokk „{name}” viitab iseendale; see jäi importimata.",
                    $"The block \"{name}\" refers to itself; it was not imported."));
                return null;
            }
            if ((def.Flags & 4) != 0)
            {
                DxfReadReport.Add(report.UnsupportedEntities, "XREF");
                return null;
            }
            def.Building = true;
            var block = new Block(SafeName(def.Name, "PLOKK")) { Origin = def.Base };
            foreach (var raw in def.Entities)
                foreach (var e in Convert(raw, LayerOf, BlockOf, report, captureReferences))
                    block.Entities.Add(e);
            def.Building = false;
            return def.Built = block;
        }

        foreach (var raw in entities)
        {
            ct.ThrowIfCancellationRequested();
            // The layout's own viewport is not a drawn object; netDxf leaves it out of the count as well.
            if (raw.I(67) == 1) { if (raw.Type != "VIEWPORT") report.PaperSpace++; continue; }
            result.ModelSpace.AddRange(Convert(raw, LayerOf, BlockOf, report, captureReferences));
        }
        return result;
    }

    private static void ReadHeader(List<(int Code, string Value)> pairs, int start, int end, Result result)
    {
        for (int i = start; i + 1 < end; i++)
            if (pairs[i].Code == 9 && pairs[i].Value.Equals("$INSUNITS", StringComparison.OrdinalIgnoreCase) && pairs[i + 1].Code == 70
                && int.TryParse(pairs[i + 1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int units))
                result.InsUnits = units;
    }

    private static void ReadLayers(List<(int Code, string Value)> pairs, int start, int end, Dictionary<string, Layer> layers)
    {
        bool inLayerTable = false;
        for (int i = start; i < end; i++)
        {
            if (pairs[i].Code != 0) continue;
            if (pairs[i].Value == "TABLE") { inLayerTable = i + 1 < end && pairs[i + 1].Code == 2 && pairs[i + 1].Value.Equals("LAYER", StringComparison.OrdinalIgnoreCase); continue; }
            if (pairs[i].Value == "ENDTAB") { inLayerTable = false; continue; }
            if (!inLayerTable || pairs[i].Value != "LAYER") continue;
            string name = "0"; int flags = 0, color = 7; int? rgb = null; string line = "CONTINUOUS";
            for (int j = i + 1; j < end && pairs[j].Code != 0; j++)
            {
                if (pairs[j].Code == 2) name = pairs[j].Value;
                else if (pairs[j].Code == 70) int.TryParse(pairs[j].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out flags);
                else if (pairs[j].Code == 62) int.TryParse(pairs[j].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out color);
                else if (pairs[j].Code == 420 && int.TryParse(pairs[j].Value, out int trueColor)) rgb = trueColor;
                else if (pairs[j].Code == 6) line = pairs[j].Value;
            }
            var parsedLayer = MakeLayer(name, flags, color);
            if (rgb is int value) parsedLayer.Color = new AciColor((byte)(value >> 16), (byte)(value >> 8), (byte)value);
            try { parsedLayer.Linetype = new Linetype(SafeName(line, "CONTINUOUS")); } catch (ArgumentException) { }
            DxfSourceMetadataStore.SetLayer(parsedLayer,name,line);
            layers[name] = parsedLayer;
        }
    }

    private static Layer MakeLayer(string name, int flags, int color)
    {
        // A negative colour means the layer is off; flag 1 means frozen.
        var layer = new Layer(SafeName(name, "KIHT")) { IsVisible = color >= 0, IsFrozen = (flags & 1) != 0,
            Color = new AciColor((short)Math.Clamp(Math.Abs(color), 1, 255)) };
        DxfSourceMetadataStore.SetLayer(layer,name,"CONTINUOUS");
        return layer;
    }

    /// <summary>netDxf rejects some characters in table names; they only matter for display.</summary>
    private static string SafeName(string name, string fallback)
    {
        var chars = (name ?? "").Select(c => "\\/:*?\"<>|;,=`".Contains(c) || char.IsControl(c) ? '_' : c).ToArray();
        string safe = new string(chars).Trim();
        return safe.Length == 0 ? fallback : safe;
    }

    private static void ReadBlocks(List<(int Code, string Value)> pairs, int start, int end, Dictionary<string, BlockDef> blocks)
    {
        int i = start;
        while (i < end)
        {
            if (pairs[i].Code == 0 && pairs[i].Value == "BLOCK")
            {
                var header = ReadCodes(pairs, ref i, end, "BLOCK");
                int blockEnd = i;
                while (blockEnd < end && !(pairs[blockEnd].Code == 0 && pairs[blockEnd].Value == "ENDBLK")) blockEnd++;
                var def = new BlockDef
                {
                    Name = header.Str(2) ?? header.Str(3) ?? "",
                    Flags = header.I(70),
                    Base = new Vector3(header.D(10), header.D(20), header.D(30)),
                    Entities = ReadEntities(pairs, i, blockEnd),
                };
                if (def.Name.Length > 0) blocks[def.Name] = def;
                i = blockEnd + 1;
            }
            else i++;
        }
    }

    private static Raw ReadCodes(List<(int Code, string Value)> pairs, ref int i, int end, string type)
    {
        var codes = new List<(int, string)>();
        i++;
        while (i < end && pairs[i].Code != 0) codes.Add(pairs[i++]);
        return new Raw(type, codes);
    }

    private static List<Raw> ReadEntities(List<(int Code, string Value)> pairs, int start, int end)
    {
        var list = new List<Raw>();
        int i = start;
        while (i < end)
        {
            if (pairs[i].Code != 0) { i++; continue; }
            string type = pairs[i].Value.ToUpperInvariant();
            var raw = ReadCodes(pairs, ref i, end, type);
            if (type == "POLYLINE" || (type == "INSERT" && raw.I(66) == 1))
            {
                // Followed by VERTEX (or ATTRIB) records up to SEQEND.
                while (i < end && pairs[i].Code == 0 && pairs[i].Value != "SEQEND")
                {
                    string childType = pairs[i].Value.ToUpperInvariant();
                    if (childType != "VERTEX" && childType != "ATTRIB") break;
                    raw.Children.Add(ReadCodes(pairs, ref i, end, childType));
                }
                if (i < end && pairs[i].Code == 0 && pairs[i].Value == "SEQEND") ReadCodes(pairs, ref i, end, "SEQEND");
            }
            list.Add(raw);
        }
        return list;
    }

    private static Vector3 Normal(Raw raw) => new(raw.D(210), raw.D(220), raw.D(230, 1));

    /// <summary>OCS point to world coordinates (arbitrary axis algorithm, via netDxf).</summary>
    private static Vector3 ToWorld(Vector3 ocsPoint, Vector3 normal)
        => normal.Equals(Vector3.UnitZ) ? ocsPoint : MathHelper.Transform(ocsPoint, normal, CoordinateSystem.Object, CoordinateSystem.World);

    private static IEnumerable<EntityObject> Convert(Raw raw, Func<Raw, Layer> layerOf, Func<string, Block?> blockOf, DxfReadReport report, bool captureReferences)
    {
        var result = new List<EntityObject>();
        EntityObject? single = null;
        try
        {
            var normal = Normal(raw);
            switch (raw.Type)
            {
                case "LINE":
                    single = new Line(new Vector3(raw.D(10), raw.D(20), raw.D(30)), new Vector3(raw.D(11), raw.D(21), raw.D(31)));
                    break;
                case "CIRCLE":
                    single = new Circle(ToWorld(new Vector3(raw.D(10), raw.D(20), raw.D(30)), normal), raw.D(40)) { Normal = normal };
                    break;
                case "ARC":
                    single = new Arc(ToWorld(new Vector3(raw.D(10), raw.D(20), raw.D(30)), normal), raw.D(40), raw.D(50), raw.D(51)) { Normal = normal };
                    break;
                case "ELLIPSE":
                    single = MakeEllipse(raw, normal);
                    break;
                case "LWPOLYLINE":
                {
                    var verts = new List<Polyline2DVertex>();
                    foreach (var (code, value) in raw.Codes)
                    {
                        double v = double.Parse(code is 10 or 20 or 42 ? value : "0", NumberStyles.Float, CultureInfo.InvariantCulture);
                        if (code == 10) verts.Add(new Polyline2DVertex(v, 0));
                        else if (code == 20 && verts.Count > 0) verts[^1].Position = new Vector2(verts[^1].Position.X, v);
                        else if (code == 42 && verts.Count > 0) verts[^1].Bulge = v;
                    }
                    single = new Polyline2D(verts, (raw.I(70) & 1) != 0) { Normal = normal, Elevation = raw.D(38) };
                    break;
                }
                case "POLYLINE":
                {
                    int flags = raw.I(70);
                    if ((flags & (16 | 64)) != 0) { DxfReadReport.Add(report.UnsupportedEntities, (flags & 64) != 0 ? "POLYFACE" : "POLYGONMESH"); return result; }
                    // Vertex flag 16 = spline frame control point, not on the curve; flag 8 = fitted point on it.
                    var verts = raw.Children.Where(c => c.Type == "VERTEX" && (c.I(70) & 16) == 0).ToList();
                    bool closed = (flags & 1) != 0;
                    var smooth = PolylineSmoothType.NoSmooth;
                    if ((flags & 4) != 0 && verts.Count < 2)
                    {
                        // Spline-fit without fitted points (netDxf writes only the frame): the collector evaluates the
                        // B-spline over the frame. Group 75: 5 = quadratic, 6 = cubic.
                        verts = raw.Children.Where(c => c.Type == "VERTEX").ToList();
                        smooth = raw.I(75) == 5 ? PolylineSmoothType.Quadratic : PolylineSmoothType.Cubic;
                    }
                    if ((flags & 8) != 0)
                        single = new Polyline3D(verts.Select(v => new Vector3(v.D(10), v.D(20), v.D(30))), closed) { SmoothType = smooth };
                    else
                        single = new Polyline2D(verts.Select(v => new Polyline2DVertex(v.D(10), v.D(20), v.D(42))), closed)
                            { Normal = normal, Elevation = raw.D(30), SmoothType = smooth };
                    break;
                }
                case "SPLINE":
                    single = MakeSpline(raw, normal, report);
                    break;
                case "INSERT":
                {
                    var block = blockOf(raw.Str(2) ?? "");
                    if (block == null) return result;
                    double rot = raw.D(50);
                    var scale = new Vector3(raw.D(41, 1), raw.D(42, 1), raw.D(43, 1));
                    int cols = Math.Max(1, raw.I(70, 1)), rows = Math.Max(1, raw.I(71, 1));
                    double colSpacing = raw.D(44), rowSpacing = raw.D(45);
                    double cr = Math.Cos(rot * Math.PI / 180), sr = Math.Sin(rot * Math.PI / 180);
                    if ((long)cols * rows > 100_000) throw new DxfTooComplexException("MINSERT massiiv on liiga suur.", "The MINSERT array is too large.");
                    for (int r = 0; r < rows; r++)
                        for (int c = 0; c < cols; c++)
                        {
                            // MINSERT offsets are along the rotated block axes, in the OCS.
                            double ox = c * colSpacing, oy = r * rowSpacing;
                            var ocs = new Vector3(raw.D(10) + ox * cr - oy * sr, raw.D(20) + ox * sr + oy * cr, raw.D(30));
                            result.Add(Stamp(new Insert(block, ToWorld(ocs, normal)) { Rotation = rot, Scale = scale, Normal = normal }, raw, layerOf));
                        }
                    return result;
                }
                default:
                    DxfReadReport.Add(NonCutTypes.Contains(raw.Type) ? report.IgnoredEntities : report.UnsupportedEntities, raw.Type);
                    if (captureReferences)
                    {
                        var reference = Stamp(new netDxf.Entities.Point(new Vector3(raw.D(10),raw.D(20),raw.D(30))), raw, layerOf);
                        result.Add(reference);
                    }
                    return result;
            }
        }
        catch (DxfTooComplexException) { throw; }
        catch (Exception)
        {
            DxfReadReport.Add(report.FailedEntities, raw.Type);
            return result;
        }
        if (single != null) result.Add(Stamp(single, raw, layerOf));
        return result;
    }

    private static EntityObject Stamp(EntityObject entity, Raw raw, Func<Raw, Layer> layerOf)
    {
        entity.Layer = layerOf(raw);
        entity.IsVisible = raw.I(60) != 1;
        int color = raw.I(62,256);
        entity.Color = raw.Str(420) != null
            ? new AciColor((byte)(raw.I(420) >> 16),(byte)(raw.I(420) >> 8),(byte)raw.I(420))
            : color == 0 ? AciColor.ByBlock : color == 256 ? AciColor.ByLayer : new AciColor((short)Math.Clamp(Math.Abs(color),1,255));
        string line = raw.Str(6) ?? "ByLayer";
        try { entity.Linetype = line.Equals("ByLayer",StringComparison.OrdinalIgnoreCase) ? Linetype.ByLayer
            : line.Equals("ByBlock",StringComparison.OrdinalIgnoreCase) ? Linetype.ByBlock : new Linetype(SafeName(line,"CONTINUOUS")); } catch (ArgumentException) { }
        var anchors = new List<(double,double)>();
        foreach(int code in raw.Type == "DIMENSION" ? new[]{10,13,14,15,16} : new[]{10})
            if(raw.Str(code)!=null)anchors.Add((raw.D(code),raw.D(code+10)));
        DxfSourceMetadataStore.Set(entity,new DxfSourceMetadata(raw.Str(5)??"",raw.Str(8)??"0",line,raw.Type,
            string.Concat(raw.Codes.Where(p=>p.Code is 1 or 3).Select(p=>p.Value)),anchors.AsReadOnly(),
            entity is netDxf.Entities.Point));
        return entity;
    }

    private static Ellipse MakeEllipse(Raw raw, Vector3 normal)
    {
        var center = new Vector3(raw.D(10), raw.D(20), raw.D(30));
        var major = new Vector3(raw.D(11), raw.D(21), raw.D(31));
        double ratio = raw.D(40, 1), t0 = raw.D(41), t1 = raw.D(42, 2 * Math.PI);
        double a = major.Modulus(), b = a * ratio;
        var majorOcs = normal.Equals(Vector3.UnitZ) ? major : MathHelper.Transform(major, normal, CoordinateSystem.World, CoordinateSystem.Object);
        var ellipse = new Ellipse(center, 2 * a, 2 * b)
        {
            Normal = normal,
            Rotation = Math.Atan2(majorOcs.Y, majorOcs.X) * 180 / Math.PI,
        };
        bool full = Math.Abs(Math.Abs(t1 - t0) - 2 * Math.PI) < 1e-9 || Math.Abs(t1 - t0) < 1e-12;
        if (!full)
        {
            // netDxf keeps polar angles; DXF stores parameters.
            ellipse.StartAngle = Polar(t0, a, b);
            ellipse.EndAngle = Polar(t1, a, b);
        }
        return ellipse;
    }

    private static double Polar(double t, double a, double b)
    {
        double deg = Math.Atan2(b * Math.Sin(t), a * Math.Cos(t)) * 180 / Math.PI;
        return deg < 0 ? deg + 360 : deg;
    }

    private static EntityObject MakeSpline(Raw raw, Vector3 normal, DxfReadReport report)
    {
        int flags = raw.I(70);
        short degree = (short)raw.I(71, 3);
        var knots = raw.All(40).ToList();
        var weights = raw.All(41).ToList();
        var xs = raw.All(10).ToList(); var ys = raw.All(20).ToList(); var zs = raw.All(30).ToList();
        var control = xs.Select((x, k) => new Vector3(x, k < ys.Count ? ys[k] : 0, k < zs.Count ? zs[k] : 0)).ToList();
        if (control.Count < 2)
        {
            var fx = raw.All(11).ToList(); var fy = raw.All(21).ToList(); var fz = raw.All(31).ToList();
            var fit = fx.Select((x, k) => new Vector3(x, k < fy.Count ? fy[k] : 0, k < fz.Count ? fz[k] : 0)).ToList();
            if (fit.Count < 2) throw new InvalidDataException("SPLINE ilma punktideta.");
            // Fit points only: kept as a polyline through them and reported.
            report.FitPointSplines++;
            return new Polyline3D(fit, (flags & 1) != 0);
        }
        bool periodic = (flags & 2) != 0;
        if (periodic && degree > 0 && control.Count > degree && knots.Count == control.Count + degree + 1)
        {
            // AutoCAD writes a periodic spline wrapped: the first `degree` control points repeat at the end. netDxf
            // keeps them unwrapped with the same knot vector (n + 2·degree + 1 knots).
            control.RemoveRange(control.Count - degree, degree);
            if (weights.Count == control.Count + degree) weights.RemoveRange(weights.Count - degree, degree);
        }
        return new Spline(control, weights.Count == control.Count ? weights : null, knots, degree, periodic) { Normal = normal };
    }
}
