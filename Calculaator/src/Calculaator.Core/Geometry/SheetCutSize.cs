using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.Core.Geometry;

public sealed record RequiredCutSize(double Width, double Height, double MinX, double MinY)
{
    public double AreaM2 => Width*Height/1_000_000;
}

/// <summary>Stock rectangle for the current arrangement, with margin on all four sides; no repacking.</summary>
public static class SheetCutSize
{
    public static RequiredCutSize? Measure(NestSheet sheet,double margin)
    {
        if(!double.IsFinite(margin)||margin<0)throw new ArgumentOutOfRangeException(nameof(margin));
        if(sheet.PlacedParts.Count==0)return null;
        var footprints=sheet.PlacedParts.Select(p=>(Placed:p,Shape:PartPlacement.Shape(p))).ToList();
        if(footprints.Any(p=>!double.IsFinite(p.Placed.X)||!double.IsFinite(p.Placed.Y)))throw new ArgumentException("Vigane paigutuse koordinaat.");
        double minX=footprints.Min(p=>p.Placed.X),minY=footprints.Min(p=>p.Placed.Y);
        double maxX=footprints.Max(p=>p.Placed.X+p.Shape.Width),maxY=footprints.Max(p=>p.Placed.Y+p.Shape.Height);
        return new(RoundStockSize(maxX-minX+2*margin,sheet.Width),RoundStockSize(maxY-minY+2*margin,sheet.Height),minX,minY);
    }
    public static double RoundStockSize(double required,double capacity)
    {
        if(!double.IsFinite(required)||required<=0)throw new ArgumentOutOfRangeException(nameof(required));
        double rounded=(Math.Floor((required+1e-7)/5)+1)*5;
        return capacity>=required-1e-7&&rounded>capacity?capacity:rounded;
    }
    public static RequiredCutSize? Trim(NestSheet sheet,double margin)
    {
        var size=Measure(sheet,margin); if(size==null)return null;
        foreach(var p in sheet.PlacedParts)
        {
            p.X+=margin-size.MinX; p.Y+=margin-size.MinY;
            var shape=PartPlacement.Shape(p);p.Width=shape.Width;p.Height=shape.Height;
        }
        sheet.Width=size.Width;sheet.Height=size.Height;
        sheet.SheetName=$"{size.Width:0}×{size.Height:0} mm";
        return size;
    }
    public static void Resize(NestSheet sheet,double width,double height,double margin)
    {
        if(!double.IsFinite(width)||!double.IsFinite(height)||width<=0||height<=0)
            throw new ArgumentException("Lehe laius ja kõrgus peavad olema positiivsed arvud.");
        if(!double.IsFinite(margin)||margin<0)throw new ArgumentOutOfRangeException(nameof(margin));
        // Jüri 28.10: detailid jäävad alguse nurga (StartCorner) juurde – paremalt/ülevalt alustatud lehel nihkuvad koos lehe servaga.
        double dx=sheet.StartCorner.FromRight()?width-sheet.Width:0,dy=sheet.StartCorner.FromTop()?height-sheet.Height:0;
        foreach(var p in sheet.PlacedParts)
            if(!NestGeometry.Fits(PartPlacement.Shape(p),p.X+dx,p.Y+dy,width,height,margin))
                throw new ArgumentException("Detailid ei mahu sellesse lehemõõtu koos servavaruga. Suurenda mõõtu või kasuta esmalt „Tee leht detailide mõõtu”.");
        foreach(var p in sheet.PlacedParts){p.X+=dx;p.Y+=dy;}
        sheet.Width=width;sheet.Height=height;
        sheet.SheetName=$"{width:0.###}×{height:0.###} mm";
    }
}
