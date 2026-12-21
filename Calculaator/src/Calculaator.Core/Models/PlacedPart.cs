namespace FinestSteelCalculator.Core.Models;

public class PlacedPart
{
    public required Part Part { get; set; }
    public int SheetIndex { get; set; }
    public double X { get; set; }
    public double Y { get; set; }

    // Põhinimed, mida WPF viewmodelid kasutavad.
    public double Width { get; set; }
    public double Height { get; set; }
    public double AngleDegrees { get; set; }

    public bool Rotated { get; set; }
    public bool MirrorX { get; set; }
    public bool MirrorY { get; set; }

    // Ühilduvus varasemate failidega.
    public double W
    {
        get => Width;
        set => Width = value;
    }

    public double H
    {
        get => Height;
        set => Height = value;
    }

    public double AngleDeg
    {
        get => AngleDegrees;
        set => AngleDegrees = value;
    }

    public (double X1, double Y1, double X2, double Y2) Bbox() => (X, Y, X + Width, Y + Height);

    public bool Overlaps(PlacedPart other, double gap = 0)
    {
        return !(X + Width + gap <= other.X || other.X + other.Width + gap <= X || Y + Height + gap <= other.Y || other.Y + other.Height + gap <= Y);
    }
}
