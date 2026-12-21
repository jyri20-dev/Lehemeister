using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.Core.Geometry;

/// <summary>Jüri 27.10: pikad ribad nestitakse esimesena ühe kompaktse vööna. Ribad lamavad piki lehe pikka külge, read laotakse
/// lehe alguse nurgast (X = Y = servavaru) – laial lehel alt üles, kõrgel lehel vasakult paremale –, nii et jääk jääb paremale või
/// üles nagu ladumise suund (p 3.1) ette näeb. Sama rida mahutab mitu riba otsa kõrval, kui pikkus lubab. Vöö täitub enne järgmist
/// lehte (ribad võimalikult vähestel lehtedel); ülejäänud detailid nestib mootor vöö kõrvale jäävatesse vabadesse aladesse.</summary>
public static class StripBand
{
    /// <summary>Riba: pikkus vähemalt nii mitu korda laius.</summary>
    public const double MinAspect = 8;

    /// <summary>Riba: pikkus vähemalt see osa lehe pikast küljest (lühikesed liistud jäävad tavaliste detailide hulka).</summary>
    public const double MinLengthShare = 0.4;

    /// <summary>Vööd tasub laduda alates nii mitmest riba eksemplarist.</summary>
    public const int MinCopies = 2;

    /// <summary>Kas jalajälg <paramref name="length"/> × <paramref name="thickness"/> (pikkus piki lehe pikka külge) on pikk riba.</summary>
    public static bool IsStrip(double length, double thickness, double sheetLongSide)
        => thickness > 0 && length >= MinAspect * thickness && length >= MinLengthShare * sheetLongSide;

    /// <summary>Üks riba eksemplar: <paramref name="Key"/> on kutsuja oma viide (nt detaili tüüp).</summary>
    public readonly record struct Strip(int Key, double Length, double Thickness);

    /// <summary>Riba koht vöös: <paramref name="Along"/> piki lehe pikka külge, <paramref name="Across"/> risti, mõlemad servavarust.</summary>
    public readonly record struct Slot(int Key, double Along, double Across, double Length, double Thickness);

    /// <summary>Ühe lehe vöö: <see cref="Length"/> = pikima rea ulatus, <see cref="Thickness"/> = ridade kogupaksus (vahedega).</summary>
    public sealed record Band(List<Slot> Slots, double Length, double Thickness);

    /// <summary>Vaba ala vöö kõrval mootori lehena: detail lehe kohal (x′, y′) läheb päris lehel kohale (x′ + OffsetX, y′ + OffsetY).
    /// Mõõdud sisaldavad servavaru mõlemal pool, nagu tavaline leht.</summary>
    public readonly record struct Region(double OffsetX, double OffsetY, double Width, double Height);

    /// <summary>Ribad vöödeks: paksemad ja pikemad enne, iga riba esimesse ritta, kuhu see mahub (rea paksus = rea esimese riba paksus),
    /// muidu uus rida; kui rida lehele ei mahu, algab uus leht. Ribad, mis üksi lehele ei mahu, jäetakse välja (kutsuja kontrollib).</summary>
    public static List<Band> Pack(IReadOnlyList<Strip> strips, double usableLength, double usableAcross, double gap)
    {
        gap = Math.Max(0, gap);
        var bands = new List<Band>();
        var rows = new List<(double Across, double Thickness, double Cursor)>();
        List<Slot>? slots = null;
        double thickness = 0;
        void Close()
        {
            if (slots is { Count: > 0 }) bands.Add(new(slots, rows.Max(r => r.Cursor), thickness));
            slots = null; rows.Clear(); thickness = 0;
        }
        foreach (var s in strips.Where(s => s.Length > 0 && s.Thickness > 0 && s.Length <= usableLength + 1e-9 && s.Thickness <= usableAcross + 1e-9)
                     .OrderByDescending(s => s.Thickness).ThenByDescending(s => s.Length))
        {
            slots ??= new();
            int row = rows.FindIndex(r => s.Thickness <= r.Thickness + 1e-9 && r.Cursor + gap + s.Length <= usableLength + 1e-9);
            if (row < 0)
            {
                double across = rows.Count == 0 ? 0 : thickness + gap;
                if (across + s.Thickness > usableAcross + 1e-9)
                {
                    Close();
                    slots = new();
                    across = 0;
                }
                rows.Add((across, s.Thickness, 0));
                row = rows.Count - 1;
                thickness = across + s.Thickness;
                slots.Add(new(s.Key, 0, across, s.Length, s.Thickness));
                rows[row] = (across, s.Thickness, s.Length);
                continue;
            }
            var r = rows[row];
            slots.Add(new(s.Key, r.Cursor + gap, r.Across, s.Length, s.Thickness));
            rows[row] = (r.Across, r.Thickness, r.Cursor + gap + s.Length);
        }
        Close();
        return bands;
    }

    /// <summary>Riba lehe koordinaatides (jalajälje nurk): laial lehel (<paramref name="alongX"/>) Along = X, kõrgel Along = Y.</summary>
    public static (double X, double Y) Position(Slot slot, double margin, bool alongX)
        => alongX ? (margin + slot.Along, margin + slot.Across) : (margin + slot.Across, margin + slot.Along);

    /// <summary>Vöö kõrvale jäävad vabad alad mootori lehtedena: suur ala vöö kohal (laial lehel) / kõrval (kõrgel lehel) ja tasku vöö otsas.
    /// Alad ei kattu omavahel ega vööga (vahe <paramref name="gap"/> igal pool); liiga kitsad alad jäetakse välja.</summary>
    public static List<Region> FreeRegions(Band band, double sheetWidth, double sheetHeight, double margin, double gap, bool alongX, double minSize = 1)
    {
        var result = new List<Region>();
        double m = Math.Max(0, margin), g = Math.Max(0, gap), b = band.Thickness, l = band.Length;
        void Add(double ox, double oy, double w, double h)
        {
            if (w - 2 * m >= minSize && h - 2 * m >= minSize) result.Add(new(ox, oy, w, h));
        }
        if (alongX)
        {
            Add(0, b + g, sheetWidth, sheetHeight - b - g);       // vöö kohal kogu laiuses
            Add(l + g, 0, sheetWidth - l - g, b + 2 * m);          // tasku vöö paremas otsas
        }
        else
        {
            Add(b + g, 0, sheetWidth - b - g, sheetHeight);        // vöö kõrval kogu kõrguses
            Add(0, l + g, b + 2 * m, sheetHeight - l - g);         // tasku vöö ülemises otsas
        }
        return result;
    }

    /// <summary>Kas lehe ribad (<paramref name="isStrip"/>) on üks kompaktne vöö: kõik lamavad piki lehe pikka külge ja nende read algavad
    /// lehe alguse servast (servavaru) ning järgnevad üksteisele vahega kuni <paramref name="gap"/> + <paramref name="tolerance"/> (testidele ja diagnostikale).</summary>
    public static bool IsCompactBand(NestSheet sheet, Func<PlacedPart, bool> isStrip, double margin, double gap, double tolerance = 1)
    {
        bool alongX = sheet.Width >= sheet.Height;
        var strips = sheet.PlacedParts.Where(isStrip).ToList();
        if (strips.Count == 0) return false;
        if (strips.Any(p => alongX ? p.Width < p.Height : p.Height < p.Width)) return false;
        var rows = strips.Select(p => alongX ? (A0: p.Y, A1: p.Y + p.Height) : (A0: p.X, A1: p.X + p.Width)).OrderBy(r => r.A0).ToList();
        if (rows[0].A0 > margin + tolerance) return false;
        double end = rows[0].A1;
        foreach (var r in rows.Skip(1))
        {
            if (r.A0 > end + gap + tolerance) return false;
            end = Math.Max(end, r.A1);
        }
        return true;
    }
}
