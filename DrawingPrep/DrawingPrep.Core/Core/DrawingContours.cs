using System.Globalization;
using System.Text;
using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.Core.Geometry;

/// <summary>Selected, calibrated contour sets become separate parts with their holes.</summary>
public static class DrawingContours
{
    public static List<Part> MakeParts(IEnumerable<List<Point2D>> selected, double widthMm, string name)
    {
        var rings=selected.Select(NormalizeRing).Where(r=>r.Count>=3).OrderByDescending(r=>Math.Abs(NestGeometry.Area(r))).ToList();
        Validate(rings);
        if(rings.Count==0) throw new ArgumentException("Vali vähemalt üks kontuur.");
        double minX=rings.SelectMany(r=>r).Min(p=>p.X),minY=rings.SelectMany(r=>r).Min(p=>p.Y);
        double span=rings.SelectMany(r=>r).Max(p=>p.X)-minX;
        if(!double.IsFinite(widthMm)||widthMm<=0||span<=0) throw new ArgumentException("Tegelik laius peab olema positiivne.");
        double scale=widthMm/span;
        rings=rings.Select(r=>r.Select(p=>new Point2D((p.X-minX)*scale,(p.Y-minY)*scale)).ToList()).ToList();
        var parents=Enumerable.Repeat(-1,rings.Count).ToArray();var depths=new int[rings.Count];
        for(int i=0;i<rings.Count;i++)
        {
            for(int j=0;j<i;j++) if(Contains(rings[j],rings[i][0])) parents[i]=j;
            depths[i]=parents[i]<0?0:depths[parents[i]]+1;
        }
        var parts=new List<Part>();
        for(int i=0;i<rings.Count;i++)
        {
            if(depths[i]%2!=0)continue;
            var outlines=new List<List<Point2D>>{rings[i]};
            for(int j=i+1;j<rings.Count;j++)if(parents[j]==i)outlines.Add(rings[j]);
            double x=outlines.SelectMany(r=>r).Min(p=>p.X),y=outlines.SelectMany(r=>r).Min(p=>p.Y);
            outlines=outlines.Select(r=>r.Select(p=>new Point2D(p.X-x,p.Y-y)).ToList()).ToList();
            var part=new Part{Name=$"{name}_{parts.Count+1}",SourceType="PREPARED",Quantity=1,Outlines=outlines,
                WidthMm=outlines.SelectMany(r=>r).Max(p=>p.X),HeightMm=outlines.SelectMany(r=>r).Max(p=>p.Y),PierceCount=outlines.Count};
            part.PerimeterMm=outlines.Sum(r=>Enumerable.Range(0,r.Count).Sum(k=>Distance(r[k],r[(k+1)%r.Count])));
            part.SourceMeta["net_area_mm2"]=NestGeometry.NetArea(part);part.SourceMeta["AreaMm2"]=part.SourceMeta["net_area_mm2"];
            parts.Add(part);
        }
        return parts;
    }
    private static List<Point2D> NormalizeRing(List<Point2D> source)
    {
        // CAD readers may explicitly repeat the first vertex at the end of a closed ring.
        // Do not treat that zero-length closing edge as a self-intersection.
        var ring=new List<Point2D>();
        foreach(var point in source) if(ring.Count==0||!double.IsFinite(point.X)||!double.IsFinite(point.Y)
            ||!double.IsFinite(ring[^1].X)||!double.IsFinite(ring[^1].Y)||Distance(ring[^1],point)>1e-9)ring.Add(point);
        if(ring.Count>1&&Distance(ring[0],ring[^1])<=1e-9)ring.RemoveAt(ring.Count-1);
        return ring;
    }
    private sealed record Edge(int Ring,int Index,int Count,Point2D A,Point2D B)
    {
        public double Left=>Math.Min(A.X,B.X);public double Right=>Math.Max(A.X,B.X);
        public double Bottom=>Math.Min(A.Y,B.Y);public double Top=>Math.Max(A.Y,B.Y);
    }
    private static void Validate(List<List<Point2D>> rings)
    {
        if(rings.Sum(r=>r.Count)>30000)throw new ArgumentException("Valitud kontuurid on liiga keerukad. Puhasta väiksemate osade kaupa.");
        var edges=new List<Edge>();
        for(int k=0;k<rings.Count;k++)
        {
            var ring=rings[k];
            if(ring.Any(p=>!double.IsFinite(p.X)||!double.IsFinite(p.Y))||Math.Abs(NestGeometry.Area(ring))<1e-9)
                throw new ArgumentException("Kontuur sisaldab vigaseid koordinaate või puudub pindala.");
            for(int i=0;i<ring.Count;i++)edges.Add(new(k,i,ring.Count,ring[i],ring[(i+1)%ring.Count]));
        }
        var active=new List<Edge>();
        foreach(var edge in edges.OrderBy(e=>e.Left))
        {
            active.RemoveAll(e=>e.Right<edge.Left-1e-8);
            foreach(var other in active)
            {
                if(other.Top<edge.Bottom-1e-8||edge.Top<other.Bottom-1e-8)continue;
                if(other.Ring==edge.Ring&&(Math.Abs(other.Index-edge.Index)==1||Math.Abs(other.Index-edge.Index)==edge.Count-1))continue;
                if(Intersects(edge.A,edge.B,other.A,other.B))
                    throw new ArgumentException("Valitud kontuurid lõikuvad või puudutavad üksteist. Eemalda üleliigne kontuur või paranda algjoonis.");
            }
            active.Add(edge);
        }
    }
    private static double Cross(Point2D a,Point2D b,Point2D c)=>(b.X-a.X)*(c.Y-a.Y)-(b.Y-a.Y)*(c.X-a.X);
    private static bool On(Point2D a,Point2D b,Point2D p)=>Math.Abs(Cross(a,b,p))<1e-8&&p.X>=Math.Min(a.X,b.X)-1e-8&&p.X<=Math.Max(a.X,b.X)+1e-8&&p.Y>=Math.Min(a.Y,b.Y)-1e-8&&p.Y<=Math.Max(a.Y,b.Y)+1e-8;
    private static bool Intersects(Point2D a,Point2D b,Point2D c,Point2D d)
    {
        double x=Cross(a,b,c),y=Cross(a,b,d),z=Cross(c,d,a),t=Cross(c,d,b);
        return (((x>0&&y<0)||(x<0&&y>0))&&((z>0&&t<0)||(z<0&&t>0)))||On(a,b,c)||On(a,b,d)||On(c,d,a)||On(c,d,b);
    }
    public static string ExportDxf(IEnumerable<Part> parts)
    {
        var text=new StringBuilder();
        void Pair(int code,object value) {text.AppendLine(code.ToString(CultureInfo.InvariantCulture));text.AppendLine(Convert.ToString(value,CultureInfo.InvariantCulture));}
        Pair(0,"SECTION");Pair(2,"HEADER");Pair(9,"$ACADVER");Pair(1,"AC1015");Pair(9,"$INSUNITS");Pair(70,4);Pair(0,"ENDSEC");
        Pair(0,"SECTION");Pair(2,"ENTITIES");double offset=0;
        foreach(var part in parts)
        {
            foreach(var ring in part.Outlines)
            {
                Pair(0,"LWPOLYLINE");Pair(100,"AcDbEntity");Pair(8,"CUT");Pair(100,"AcDbPolyline");Pair(90,ring.Count);Pair(70,1);
                foreach(var p in ring){Pair(10,p.X+offset);Pair(20,p.Y);}
            }
            offset+=part.WidthMm+10; // Separate parts in the exchange file; nesting happens afterwards.
        }
        Pair(0,"ENDSEC");Pair(0,"EOF");return text.ToString();
    }
    private static double Distance(Point2D a,Point2D b)=>Math.Sqrt((a.X-b.X)*(a.X-b.X)+(a.Y-b.Y)*(a.Y-b.Y));
    private static bool Contains(List<Point2D> r,Point2D p)
    {
        bool inside=false;
        for(int i=0,j=r.Count-1;i<r.Count;j=i++)
            if((r[i].Y>p.Y)!=(r[j].Y>p.Y)&&p.X<(r[j].X-r[i].X)*(p.Y-r[i].Y)/(r[j].Y-r[i].Y)+r[i].X)inside=!inside;
        return inside;
    }
}
