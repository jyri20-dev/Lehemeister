using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.Core.Geometry;

/// <summary>
/// Jüri 18.11 (P-RL-005.DXF, 21 513 ava): kontuuride ümbritsevate kastide ruudustik – „milliste kontuuride kast katab selle punkti?”
/// ilma kõiki kontuure läbi käimata. Aukude ja saarte sügavuse arvutus (kas kontuur on teise sees) oli iga kontuuri paari kaupa
/// (n²): 21 531 kontuuriga 23,7 s ühe nestingu ettevalmistuses (ja kaks korda ühe töö kohta). Ruudustikuga on see sekundi murdosa.
/// </summary>
public sealed class RingBoxIndex
{
    private readonly (double MinX, double MinY, double MaxX, double MaxY)[] _boxes;
    private readonly List<int>[]? _cells;
    private readonly List<int> _wide = new();   // kastid, mis kataks liiga palju lahtreid – kontrollitakse alati
    private readonly double _x0, _y0, _cw, _ch;
    private readonly int _g;

    public RingBoxIndex(IReadOnlyList<(double MinX, double MinY, double MaxX, double MaxY)> boxes)
    {
        _boxes = boxes.ToArray();
        int n = _boxes.Length;
        if (n == 0) { _g = 0; return; }
        double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
        foreach (var b in _boxes)
        {
            x0 = Math.Min(x0, b.MinX); y0 = Math.Min(y0, b.MinY);
            x1 = Math.Max(x1, b.MaxX); y1 = Math.Max(y1, b.MaxY);
        }
        _g = Math.Clamp((int)Math.Sqrt(n / 2.0) + 1, 1, 128);
        _x0 = x0; _y0 = y0;
        _cw = Math.Max((x1 - x0) / _g, 1e-9);
        _ch = Math.Max((y1 - y0) / _g, 1e-9);
        _cells = new List<int>[_g * _g];
        int wideCells = Math.Max(4, _g * _g / 8);
        for (int i = 0; i < n; i++)
        {
            var b = _boxes[i];
            if (double.IsNaN(b.MinX) || double.IsNaN(b.MinY) || double.IsNaN(b.MaxX) || double.IsNaN(b.MaxY)) continue;
            int cx0 = Cell(b.MinX, _x0, _cw), cx1 = Cell(b.MaxX, _x0, _cw), cy0 = Cell(b.MinY, _y0, _ch), cy1 = Cell(b.MaxY, _y0, _ch);
            if ((long)(cx1 - cx0 + 1) * (cy1 - cy0 + 1) > wideCells) { _wide.Add(i); continue; }
            for (int cy = cy0; cy <= cy1; cy++)
                for (int cx = cx0; cx <= cx1; cx++)
                    (_cells[cy * _g + cx] ??= new List<int>()).Add(i);
        }
    }

    public static RingBoxIndex Of(IReadOnlyList<IReadOnlyList<Point2D>> rings) => new(rings.Select(BoxOf).ToList());

    /// <summary>Kontuuri ümbritsev kast (tühi kontuur: NaN-kast, mida ükski päring ei leia).</summary>
    public static (double MinX, double MinY, double MaxX, double MaxY) BoxOf(IReadOnlyList<Point2D> ring)
    {
        if (ring.Count == 0) return (double.NaN, double.NaN, double.NaN, double.NaN);
        double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
        foreach (var p in ring)
        {
            if (p.X < minX) minX = p.X;
            if (p.X > maxX) maxX = p.X;
            if (p.Y < minY) minY = p.Y;
            if (p.Y > maxY) maxY = p.Y;
        }
        return (minX, minY, maxX, maxY);
    }

    public (double MinX, double MinY, double MaxX, double MaxY) Box(int index) => _boxes[index];

    /// <summary>Kontuurid, mille kast katab punkti (piir kaasa arvatud), kasvavas järjekorras.</summary>
    public List<int> Covering(double x, double y)
    {
        var result = new List<int>();
        if (_g == 0 || _cells == null) return result;
        void Add(int i)
        {
            var b = _boxes[i];
            if (x >= b.MinX && x <= b.MaxX && y >= b.MinY && y <= b.MaxY) result.Add(i);
        }
        foreach (int i in _wide) Add(i);
        int cx = Cell(x, _x0, _cw), cy = Cell(y, _y0, _ch);
        var cell = _cells[cy * _g + cx];
        if (cell != null) foreach (int i in cell) Add(i);
        result.Sort();
        return result;
    }

    private int Cell(double v, double origin, double size) => Math.Clamp((int)Math.Floor((v - origin) / size), 0, _g - 1);
}
