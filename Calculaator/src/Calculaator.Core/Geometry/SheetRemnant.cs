using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.Core.Geometry;

/// <summary>How far a layout reaches along the sheet's long side and the one full-width strip left after it.
/// The nesting compacts parts towards X = 0 on a landscape sheet (towards Y = 0 on a portrait one), so the remnant is
/// the strip at the far end, like the right-hand strip planners cut off (historical plans: the remnant is a right strip
/// and dense sheets come first, the leftover on the last sheet).</summary>
/// <param name="UsedLength">Farthest footprint edge plus the gap (where the remnant is cut off), at most the sheet length.</param>
/// <param name="Width">Remnant width (along X); the full sheet width when the strip runs along Y.</param>
/// <param name="Height">Remnant height (along Y); the full sheet height when the strip runs along X.</param>
/// <param name="AlongX">True on a landscape (or square) sheet: the used length is measured along X.</param>
/// <param name="UsedArea">Sheet material the layout takes: used length × the full sheet size across.</param>
public readonly record struct SheetRemnant(double UsedLength, double Width, double Height, bool AlongX, double UsedArea)
{
    public double Area => Width * Height;

    /// <summary>E.g. "Jääk 1415×1500 mm"; "Jääki pole" when nothing is left.</summary>
    public string Text => Width >= 0.5 && Height >= 0.5 ? $"Jääk {Width:0}×{Height:0} mm" : "Jääki pole";

    /// <summary>Kiri v2 (Jüri 08.11): kas riba on kasutatav jääk – kitsam kui jäägi miinimum laius (<paramref name="minMm"/>,
    /// <see cref="SheetConsumption.DefaultMinRemnantMm"/>) on praak, mitte jääk.</summary>
    public bool IsReusable(double minMm) => Width >= 0.5 && Height >= 0.5 && Math.Min(Width, Height) >= Math.Max(0, minMm) - 1e-6;

    /// <summary>Remnant of one sheet. <paramref name="gap"/> is the part spacing of the layout (the cut keeps it too).</summary>
    public static SheetRemnant Of(NestSheet sheet, double gap)
    {
        bool alongX = sheet.RemnantAlongX ?? sheet.Width >= sheet.Height;   // 2.7.31: ladumise suund
        double length = alongX ? sheet.Width : sheet.Height, across = alongX ? sheet.Height : sheet.Width;
        // Jüri 28.10: ulatus alguse nurgast (NestSheet.StartCorner); vaikimisi nurk on lehe nullpunkt nagu varem.
        double reach = sheet.PlacedParts.Count == 0 ? 0
            : sheet.PlacedParts.Max(p => { var b = NestCorner.Box(sheet, p.X, p.Y, p.Width, p.Height); return alongX ? b.X1 : b.Y1; });
        double used = sheet.PlacedParts.Count == 0 ? 0 : Math.Clamp(reach + Math.Max(0, gap), 0, length);
        double rest = length - used;
        return alongX ? new(used, rest, sheet.Height, true, used * across) : new(used, sheet.Width, rest, false, used * across);
    }

    /// <summary>The least used sheet: the one the remnant is cut from (-1 when there are no sheets).</summary>
    public static int TailIndex(IReadOnlyList<NestSheet> sheets, double gap)
    {
        int tail = -1;
        double least = double.PositiveInfinity;
        for (int i = 0; i < sheets.Count; i++)
        {
            double used = Of(sheets[i], gap).UsedArea;
            if (used < least - 1e-9) { least = used; tail = i; }
        }
        return tail;
    }
}
