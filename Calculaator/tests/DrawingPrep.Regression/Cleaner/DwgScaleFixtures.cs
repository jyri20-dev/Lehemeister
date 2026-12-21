using System.IO;
using ACadSharp;
using ACadSharp.Entities;
using ACadSharp.IO;
using ACadSharp.Tables;
using CSMath;

/// <summary>2.7.27 (DWG puhastaja): sünteetilised DWG-d testidele – ACadSharp ehitab dokumendi, DwgWriter kirjutab AC1032 DWG. Kliendi faile ei kasutata.
/// Mõõdud saavad ekraaniploki (<c>UpdateBlock</c>): nagu SolidWorksi joonisel näitab plokk mõõdu väärtust × DIMLFAC. Joonise mõõtkava k tähendab,
/// et geomeetria on joonistatud 1/k-ga päris suurusest ja mõõdustiili DIMLFAC on k (SolidWorksi vaate 1:k).</summary>
static class DwgScaleFixtures
{
    public static XYZ P(double x, double y) => new XYZ(x, y, 0);

    /// <summary>Uus dokument; $INSUNITS ja $MEASUREMENT seatakse nimega (enumi nimed, et ei sõltuks nimeruumist).</summary>
    public static CadDocument NewDoc(string insUnits = "Millimeters", string measurement = "Metric")
    {
        var doc = new CadDocument();
        SetEnum(doc.Header, "InsUnits", insUnits);
        SetEnum(doc.Header, "MeasurementUnits", measurement);
        return doc;
    }

    private static void SetEnum(object target, string property, string name)
    {
        var p = target.GetType().GetProperty(property)!;
        p.SetValue(target, Enum.Parse(p.PropertyType, name));
    }

    public static LwPolyline Rect(CadDocument doc, double x, double y, double w, double h)
    {
        var pl = new LwPolyline { IsClosed = true };
        pl.Vertices.Add(new LwPolyline.Vertex(new XY(x, y))); pl.Vertices.Add(new LwPolyline.Vertex(new XY(x + w, y)));
        pl.Vertices.Add(new LwPolyline.Vertex(new XY(x + w, y + h))); pl.Vertices.Add(new LwPolyline.Vertex(new XY(x, y + h)));
        doc.Entities.Add(pl);
        return pl;
    }

    /// <summary>Vanamoodne suletud ristkülik: POLYLINE + <paramref name="vertices"/> tippu (nurgad ja vahepunktid alumisel serval) + SEQEND. DXF-i kirjutaja
    /// annab sellele ENTITIES-sektsioonis ühe kirje iga tipu kohta, kuigi mudeliruumis on see üks olem.</summary>
    public static Polyline2D OldPolyline(CadDocument doc, double x, double y, double w, double h, int vertices = 12)
    {
        var pl = new Polyline2D { IsClosed = true };
        int extra = Math.Max(0, vertices - 4);
        pl.Vertices.Add(new Vertex2D(new XYZ(x, y, 0)));
        for (int i = 1; i <= extra; i++) pl.Vertices.Add(new Vertex2D(new XYZ(x + w * i / (extra + 1), y, 0)));
        pl.Vertices.Add(new Vertex2D(new XYZ(x + w, y, 0))); pl.Vertices.Add(new Vertex2D(new XYZ(x + w, y + h, 0))); pl.Vertices.Add(new Vertex2D(new XYZ(x, y + h, 0)));
        doc.Entities.Add(pl);
        return pl;
    }

    /// <summary>Plokk ainult tekstiga ja selle INSERT koos <paramref name="attributes"/> atribuudiga (ENTITIES-is INSERT + ATTRIB-id + SEQEND), nagu kirjanurga tempel.</summary>
    public static Insert StampWithAttributes(CadDocument doc, string name, double x, double y, int attributes = 6)
    {
        var block = new BlockRecord(name);
        block.Entities.Add(new TextEntity { Value = name, InsertPoint = P(0, 0), Height = 2.5 });
        doc.BlockRecords.Add(block);
        var insert = new Insert(block) { InsertPoint = P(x, y) };
        for (int i = 0; i < attributes; i++) insert.Attributes.Add(new AttributeEntity { Tag = "T" + i, Value = "v" + i, InsertPoint = P(x + i, y), Height = 2.5 });
        doc.Entities.Add(insert);
        return insert;
    }

    /// <summary>Ristkülik paberiruumis (R14 failis on seal teine komplekt vaateid; see ei tohi lõikekontuuride hulka sattuda).</summary>
    public static LwPolyline PaperRect(CadDocument doc, double x, double y, double w, double h)
    {
        var pl = new LwPolyline { IsClosed = true };
        pl.Vertices.Add(new LwPolyline.Vertex(new XY(x, y))); pl.Vertices.Add(new LwPolyline.Vertex(new XY(x + w, y)));
        pl.Vertices.Add(new LwPolyline.Vertex(new XY(x + w, y + h))); pl.Vertices.Add(new LwPolyline.Vertex(new XY(x, y + h)));
        doc.PaperSpace.Entities.Add(pl);
        return pl;
    }

    public static Circle Hole(CadDocument doc, double cx, double cy, double r)
    {
        var circle = new Circle { Center = P(cx, cy), Radius = r };
        doc.Entities.Add(circle);
        return circle;
    }

    public static MText Text(CadDocument doc, string value, double x, double y, double height = 2.5)
    {
        var t = new MText { Value = value, InsertPoint = P(x, y), Height = height };
        doc.Entities.Add(t);
        return t;
    }

    /// <summary>Paberiraam (A3 × <paramref name="k"/>, külgede suhe √2) ja kirjanurk (175×27 × k, <paramref name="texts"/> teksti sees, soovi korral massimärge).
    /// Raam asub detailist vasakul/all, kirjanurk raami all paremas nurgas. Tagastab raami (x, y, w, h).</summary>
    public static (double X, double Y, double W, double H) SheetWithTitleBlock(CadDocument doc, double k, int texts = 5, string? massNote = null, double x = -40, double y = -40)
    {
        double w = 420 * k, h = 297 * k;
        x *= k; y *= k;
        Rect(doc, x, y, w, h);
        double tx = x + w - 185 * k, ty = y + 10 * k, tw = 175 * k, th = 27 * k;
        Rect(doc, tx, ty, tw, th);
        for (int i = 0; i < texts; i++) Text(doc, i == 0 && massNote != null ? massNote : "Kirjanurk " + i, tx + (5 + i * 3) * k, ty + (4 + i * 4) * k % (th - 2 * k), 2.5 * k);
        return (x, y, w, h);
    }

    public static DimensionStyle Style(CadDocument doc, string name, double lfac)
    {
        var style = new DimensionStyle(name) { LinearScaleFactor = lfac };
        doc.DimensionStyles.Add(style);
        return style;
    }

    /// <summary>Lineaarne mõõt (rotatsioon 0 = horisontaalne, <paramref name="vertical"/> = püsti) kahe punkti vahel; ekraaniplokk näitab pikkus × DIMLFAC
    /// või <paramref name="text"/> (käsitsi ülekirjutus), nagu AutoCAD/SolidWorks.</summary>
    public static DimensionLinear Linear(CadDocument doc, DimensionStyle style, double x1, double y1, double x2, double y2, bool vertical = false, string? text = null, double offset = 6)
    {
        var d = new DimensionLinear { Style = style, FirstPoint = P(x1, y1), SecondPoint = P(x2, y2), Rotation = vertical ? Math.PI / 2 : 0 };
        d.DefinitionPoint = vertical ? P(x2 + offset, y2) : P(x2, y2 - offset);
        d.TextMiddlePoint = vertical ? P(x2 + offset, (y1 + y2) / 2) : P((x1 + x2) / 2, y2 - offset);
        if (text != null) d.Text = text;
        d.UpdateBlock();
        doc.Entities.Add(d);
        return d;
    }

    /// <summary>Detail <paramref name="realW"/> × <paramref name="realH"/> mm, joonistatud mõõtkavas 1:<paramref name="k"/>: ristkülik, auk Ø10/k ja kolm mõõtu
    /// (laius, kõrgus, augu kaugus) mõõdustiiliga DIMLFAC = k. Tagastab mõõdustiili.</summary>
    public static DimensionStyle PartView(CadDocument doc, double k, double realW, double realH, double x = 0, double y = 0, string? styleName = null)
    {
        double w = realW / k, h = realH / k;
        Rect(doc, x, y, w, h);
        Hole(doc, x + w / 2, y + h / 2, Math.Min(realW, realH) / 10 / k);
        var style = Style(doc, styleName ?? ("S" + k.ToString(System.Globalization.CultureInfo.InvariantCulture)), k);
        Linear(doc, style, x, y, x + w, y);
        Linear(doc, style, x + w, y, x + w, y + h, vertical: true);
        Linear(doc, style, x, y + h / 2, x + w / 2, y + h / 2, offset: -8 / k - 2);
        return style;
    }

    public static string Write(CadDocument doc, string path)
    {
        DwgWriter.Write(path, doc);
        return path;
    }

    /// <summary>R13/R14 kirjaviis: mudeliruumi plokikirje nimi on „*MODEL_SPACE”. ACadSharp lubab nime muuta ainult peegelduse kaudu.</summary>
    public static void UseR14ModelSpaceName(CadDocument doc, bool alsoPaperSpace = false)
    {
        var field = typeof(TableEntry).GetField("name", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        field.SetValue(doc.ModelSpace, "*MODEL_SPACE");
        if (alsoPaperSpace) field.SetValue(doc.PaperSpace, "*PAPER_SPACE");
    }

    /// <summary>Käsitsi kirjutatud ASCII DXF ühikuga mm: LINE-id (x1, y1, x2, y2) ENTITIES-sektsioonis; ilma joonteta tühi ENTITIES.</summary>
    public static string AsciiDxf(string path, params (double X1, double Y1, double X2, double Y2)[] lines)
    {
        var sb = new System.Text.StringBuilder("0\nSECTION\n2\nHEADER\n9\n$INSUNITS\n70\n4\n0\nENDSEC\n0\nSECTION\n2\nENTITIES\n");
        foreach (var (x1, y1, x2, y2) in lines)
            sb.Append(FormattableString.Invariant($"0\nLINE\n8\n0\n10\n{x1}\n20\n{y1}\n11\n{x2}\n21\n{y2}\n"));
        sb.Append("0\nENDSEC\n0\nEOF\n");
        File.WriteAllText(path, sb.ToString());
        return path;
    }
}
