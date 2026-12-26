using ACadSharp;
using ACadSharp.Entities;
using ACadSharp.Tables;
using static DwgScaleFixtures;

/// <summary>2.7.34: väljamõeldud joonised, kus iga objekt on omas nimelises plokis nagu konstruktsiooniprogrammi ekspordis
/// („Part-… - vaade“, „Bolt-…“, „StraightDimension-…“, „Mark-…“). Kasutavad DrawingPrep.Regression ja Ui.Smoke.</summary>
public sealed class BlockSheet
{
    public readonly CadDocument Doc = NewDoc();
    readonly LineType dotted = new("DXK_LINE_DOT2");
    int serial;
    public BlockSheet() { Doc.LineTypes.Add(dotted); }

    public BlockRecord Block(string kind, int view)
    {
        var block = new BlockRecord($"{kind}-{++serial}-1 - {view}");
        Doc.BlockRecords.Add(block);
        Doc.Entities.Add(new Insert(block) { InsertPoint = P(0, 0) });
        return block;
    }
    public void Line(BlockRecord b, double x1, double y1, double x2, double y2, bool hidden = false)
    {
        var line = new Line { StartPoint = P(x1, y1), EndPoint = P(x2, y2) };
        if (hidden) line.LineType = dotted;
        b.Entities.Add(line);
    }
    /// <summary>Plaat joontena; <paramref name="chordY"/> on detaili sees risti läbi jooksev joon (külgservad on seal poolitatud), lisaks teise külje peitjooned.</summary>
    public void Plate(int view, double x, double y, double w, double h, double? chordY = null, bool hidden = false)
    {
        var b = Block("Part", view);
        Line(b, x, y, x + w, y); Line(b, x + w, y + h, x, y + h);
        if (chordY is double c)
        {
            Line(b, x + w, y, x + w, y + c); Line(b, x + w, y + c, x + w, y + h);
            Line(b, x, y + h, x, y + c); Line(b, x, y + c, x, y);
            Line(b, x, y + c, x + w, y + c);
        }
        else { Line(b, x + w, y, x + w, y + h); Line(b, x, y + h, x, y); }
        if (hidden) { Line(b, x + 2, y + 2, x + w - 2, y + 2, true); Line(b, x + 2, y + h - 2, x + w - 2, y + h - 2, true); Line(b, x, y, x + w, y, true); }
    }
    /// <summary>Ümar ava keskristiga; üks ristijoon on lisaks nullpikkusega nagu päris ekspordis.</summary>
    public void Bolt(int view, double cx, double cy, double r)
    {
        var b = Block("Bolt", view);
        b.Entities.Add(new Circle { Center = P(cx, cy), Radius = r });
        Line(b, cx - r - 2, cy, cx + r + 2, cy); Line(b, cx, cy - r - 2, cx, cy + r + 2); Line(b, cx, cy, cx, cy);
    }
    /// <summary>Piklik ava: kaks kaart ja sirged, mis on tükeldatud lühikesteks lõikudeks; keskrist.</summary>
    public void Slot(int view, double cx, double cy, double length, double r)
    {
        var b = Block("Bolt", view);
        double half = length / 2;
        for (int i = 0; i < 4; i++)
        {
            double a = cx - half + length * i / 4, z = cx - half + length * (i + 1) / 4;
            Line(b, a, cy - r, z, cy - r); Line(b, z, cy + r, a, cy + r);
        }
        b.Entities.Add(new Arc { Center = P(cx + half, cy), Radius = r, StartAngle = -Math.PI / 2, EndAngle = Math.PI / 2 });
        b.Entities.Add(new Arc { Center = P(cx - half, cy), Radius = r, StartAngle = Math.PI / 2, EndAngle = 3 * Math.PI / 2 });
        Line(b, cx - half - r - 2, cy, cx + half + r + 2, cy); Line(b, cx, cy - r - 2, cx, cy + r + 2);
    }
    /// <summary>Sirgmõõt nagu ekspordis: mõõtjoon, kaks abijoont, kaks kaldkriipsu, arv mõõtjoone kohal ja jooksev mõõt abijoone otsas.</summary>
    public void Dimension(int view, double x1, double x2, double y, double partEdgeY, string shown, string running = "")
    {
        var b = Block("StraightDimension", view);
        Line(b, x1, y, x2, y);
        Line(b, x1, partEdgeY - 2, x1, y - 4); Line(b, x1 + 1.5, y + .6, x1 - 1.5, y - .6);
        Line(b, x2, partEdgeY - 2, x2, y - 4); Line(b, x2 - 1.5, y - .6, x2 + 1.5, y + .6);
        b.Entities.Add(new TextEntity { Value = shown, InsertPoint = P((x1 + x2) / 2 - shown.Length * 1.2, y + 1.2), Height = 2.4 });
        if (running.Length > 0) b.Entities.Add(new TextEntity { Value = running, InsertPoint = P(x2 - 1, y - 4), Height = 2.4, Rotation = Math.PI / 2 });
    }
    public void VerticalDimension(int view, double y1, double y2, double x, double partEdgeX, string shown)
    {
        var b = Block("StraightDimension", view);
        Line(b, x, y1, x, y2);
        Line(b, partEdgeX - 2, y1, x - 4, y1); Line(b, x + .6, y1 - 1.5, x - .6, y1 + 1.5);
        Line(b, partEdgeX - 2, y2, x - 4, y2); Line(b, x - .6, y2 + 1.5, x + .6, y2 - 1.5);
        b.Entities.Add(new TextEntity { Value = shown, InsertPoint = P(x - 1.2, (y1 + y2) / 2 - shown.Length * 1.2), Height = 2.4, Rotation = Math.PI / 2 });
    }
    public void Mark(int view, double x, double y, string value)
    {
        var b = Block("Mark", view);
        Line(b, x, y, x + 20, y + 20); Line(b, x + 20, y + 20, x + 45, y + 20);
        b.Entities.Add(new TextEntity { Value = value, InsertPoint = P(x + 21, y + 21), Height = 2.4 });
    }
}

static class DwgBlockFixtures
{
    /// <summary>Plaat 200 × 80 põhivaates (vaade 100): kaks ümarat ava, üks piklik, detaili sees joon, peitjooned, kolm mõõtu, märgis; kõrvalvaade (200 × 8) kaugel.</summary>
    public static BlockSheet Standard(string wide = "200", string high = "80", string part = "50", bool innerLine = true, bool hidden = true)
    {
        var s = new BlockSheet();
        s.Plate(100, 300, 100, 200, 80, chordY: innerLine ? 30 : null, hidden: hidden);
        s.Bolt(100, 340, 150, 9); s.Bolt(100, 460, 150, 9); s.Slot(100, 400, 115, 20, 6);
        s.Dimension(100, 300, 500, 80, 100, wide);
        s.Dimension(100, 300, 350, 90, 100, part, running: "50");
        s.VerticalDimension(100, 100, 180, 280, 300, high);
        s.Mark(100, 480, 170, "PL8");
        s.Plate(200, 5000, 100, 200, 8);
        s.Dimension(200, 5000, 5200, 80, 100, wide);
        return s;
    }
}
