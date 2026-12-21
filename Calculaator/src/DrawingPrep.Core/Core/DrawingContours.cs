using System.Globalization;
using System.Text;
using FinestSteelCalculator.Core.Common;
using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.Core.Geometry;

/// <summary>Selected, calibrated contour sets become separate parts with their holes.</summary>
public static class DrawingContours
{
    public static List<Part> MakeParts(IEnumerable<List<Point2D>> selected, double widthMm, string name)=>MakeParts(selected,widthMm,name,out _);

    /// <param name="touches">How many pairs of different contours touch each other at a point (a hole on the outline, two views at one corner) without crossing:
    /// 2.7.29 - such contours are no longer refused (a real corpus of 4736 drawings had 425 files whose "all contours selected" failed on touching alone and none on a
    /// real crossing); the caller may tell the operator. Crossing contours, contours that overlap along a line and a contour that touches itself are still refused.</param>
    public static List<Part> MakeParts(IEnumerable<List<Point2D>> selected, double widthMm, string name, out int touches)
        => MakeParts(selected, widthMm, name, Array.Empty<PartPath>(), Array.Empty<PartPath>(), out touches);

    /// <summary>Attaches tool paths using the same calibration and owner origin as the selected cut contours.</summary>
    public static List<Part> MakeParts(IEnumerable<List<Point2D>> selected, double widthMm, string name,
        IReadOnlyList<PartPath> openCuts, IReadOnlyList<PartPath> engravings, out int touches)
    {
        foreach (var path in openCuts) PartPathGeometry.Validate(path, openCut: true);
        foreach (var path in engravings) PartPathGeometry.Validate(path);
        var rings=selected.Select(NormalizeRing).Where(r=>r.Count>=3).OrderByDescending(r=>Math.Abs(NestGeometry.Area(r))).ToList();
        touches=Validate(rings);
        if(rings.Count==0) throw new ArgumentException("Vali vähemalt üks kontuur.").WithEnglish("Choose at least one contour.");
        double minX=rings.SelectMany(r=>r).Min(p=>p.X),minY=rings.SelectMany(r=>r).Min(p=>p.Y);
        double span=rings.SelectMany(r=>r).Max(p=>p.X)-minX;
        if(!double.IsFinite(widthMm)||widthMm<=0||span<=0) throw new ArgumentException("Tegelik laius peab olema positiivne.").WithEnglish("The real width must be positive.");
        double scale=widthMm/span;
        rings=rings.Select(r=>r.Select(p=>new Point2D((p.X-minX)*scale,(p.Y-minY)*scale)).ToList()).ToList();
        var parents=Enumerable.Repeat(-1,rings.Count).ToArray();var depths=new int[rings.Count];
        for(int i=0;i<rings.Count;i++)
        {
            for(int j=0;j<i;j++) if(Contains(rings[j],rings[i])) parents[i]=j;
            depths[i]=parents[i]<0?0:depths[parents[i]]+1;
        }
        var parts=new List<Part>();
        var origins=new List<(double X,double Y)>();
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
            parts.Add(part); origins.Add((x,y));
        }
        Attach(openCuts, true);
        Attach(engravings, false);
        return parts;

        void Attach(IReadOnlyList<PartPath> paths, bool isCut)
        {
            foreach (var sourcePath in paths)
            {
                var calibrated = sourcePath.Copy(p => new Point2D((p.X-minX)*scale,(p.Y-minY)*scale));
                var owners = new List<(Part Part, PartPath Path)>();
                for (int k=0;k<parts.Count;k++)
                {
                    var origin=origins[k];
                    var local=calibrated.Copy(p => new Point2D(p.X-origin.X,p.Y-origin.Y));
                    if(PartPathGeometry.IsInside(parts[k],local))owners.Add((parts[k],local));
                }
                if(owners.Count!=1)
                    throw new ArgumentException("Lõike- või graveerimisraja detailiomanik on määramata või mitmetähenduslik; vali õige detail ja rada.")
                        .WithEnglish("The cut or engraving path has no unique part owner; choose its part and path.");
                var owner=owners[0];
                if(isCut)
                {
                    if(owner.Part.Contours.Count==0)owner.Part.Contours=ContourGeometry.FromOutlines(owner.Part.Outlines);
                    owner.Part.Contours.Add(ContourGeometry.Analyze(owner.Path.Points,false,false));
                    owner.Part.OpenCutPaths.Add(owner.Path);
                    owner.Part.PerimeterMm+=PartPathGeometry.Length(owner.Path);
                    owner.Part.PierceCount++;
                }
                else owner.Part.EngravingPaths.Add(owner.Path);
            }
        }
    }
    /// <summary>Whether these contours can be made into parts (what <see cref="MakeParts(IEnumerable{List{Point2D}},double,string,out int)"/> checks first): null when they can, otherwise
    /// the exception <see cref="MakeParts(IEnumerable{List{Point2D}},double,string,out int)"/> would throw for them. Nothing is thrown.</summary>
    /// <param name="touches">The pairs of different contours that touch at a point (see MakeParts).</param>
    public static ArgumentException? Check(IEnumerable<List<Point2D>> selected, out int touches)
    {
        touches=0;
        var rings=selected.Select(NormalizeRing).Where(r=>r.Count>=3).ToList();
        if(rings.Count==0)return new ArgumentException("Vali vähemalt üks kontuur.").WithEnglish("Choose at least one contour.");
        try { touches=Validate(rings); return null; }
        catch(ArgumentException ex) { return ex; }
    }
    /// <summary>The ring <paramref name="inner"/> lies inside the ring <paramref name="outer"/>: every vertex of it is inside or on the outer ring, and at least one is strictly inside.
    /// A contour that touches the outer one at a corner is still inside it; one that crosses it, lies beside it or coincides with it is not. At most 13 vertices of the inner ring
    /// (evenly spread, the first among them) are looked at: a drawing of a thousand contours inside a ring of tens of thousands of vertices (a perforated plate) took two minutes
    /// with every vertex; a contour that is only partly inside and has all of its sampled vertices inside is told by the validation of the selection (<see cref="Check"/>).</summary>
    public static bool RingInside(IReadOnlyList<Point2D> outer,IReadOnlyList<Point2D> inner)
    {
        int n=inner.Count,step=Math.Max(1,n/12);
        bool strict=false;
        for(int k=0;k<n;k+=step)
            switch(Locate(outer,inner[k]))
            {
                case 0:return false;
                case 1:strict=true;break;
            }
        return strict;
    }
    /// <summary>Explicit boundary contact; unlike ray casting, this is independent of which side is touched.</summary>
    public static bool RingBoundariesTouch(IReadOnlyList<Point2D> outer,IReadOnlyList<Point2D> inner)
        => inner.Any(p=>Locate(outer,p)==2)||outer.Any(p=>Locate(inner,p)==2);
    /// <summary>Where a point is against a ring: 0 outside, 1 inside, 2 on the ring (within 1e-7). One pass over the edges.</summary>
    private static int Locate(IReadOnlyList<Point2D> r,Point2D p)
    {
        bool inside=false;
        for(int i=0,j=r.Count-1;i<r.Count;j=i++)
        {
            var a=r[j];var b=r[i];
            if(p.X>=Math.Min(a.X,b.X)-1e-7&&p.X<=Math.Max(a.X,b.X)+1e-7&&p.Y>=Math.Min(a.Y,b.Y)-1e-7&&p.Y<=Math.Max(a.Y,b.Y)+1e-7&&(On(a,b,p)||DistanceToSegment(a,b,p)<1e-7))return 2;
            if((b.Y>p.Y)!=(a.Y>p.Y)&&p.X<(a.X-b.X)*(p.Y-b.Y)/(a.Y-b.Y)+b.X)inside=!inside;
        }
        return inside?1:0;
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
    /// <summary>Refuses what cannot be a part (a contour that crosses another, contours that share a stretch of line, a contour that touches itself) and counts the
    /// pairs of different contours that only touch at a point.</summary>
    private static int Validate(List<List<Point2D>> rings)
    {
        if(rings.Sum(r=>r.Count)>30000)throw new ArgumentException("Valitud kontuurid on liiga keerukad. Puhasta väiksemate osade kaupa.").WithEnglish("The selected contours are too complex. Clean them in smaller parts.");
        var edges=new List<Edge>();
        for(int k=0;k<rings.Count;k++)
        {
            var ring=rings[k];
            if(ring.Any(p=>!double.IsFinite(p.X)||!double.IsFinite(p.Y))||Math.Abs(NestGeometry.Area(ring))<1e-9)
                throw new ArgumentException("Kontuur sisaldab vigaseid koordinaate või puudub pindala.").WithEnglish("A contour has invalid coordinates or no area.");
            for(int i=0;i<ring.Count;i++)edges.Add(new(k,i,ring.Count,ring[i],ring[(i+1)%ring.Count]));
        }
        var active=new List<Edge>();
        var touching=new HashSet<(int,int)>();
        foreach(var edge in edges.OrderBy(e=>e.Left))
        {
            active.RemoveAll(e=>e.Right<edge.Left-1e-8);
            foreach(var other in active)
            {
                if(other.Top<edge.Bottom-1e-8||edge.Top<other.Bottom-1e-8)continue;
                if(other.Ring==edge.Ring&&(Math.Abs(other.Index-edge.Index)==1||Math.Abs(other.Index-edge.Index)==edge.Count-1))continue;
                var contact=Contact(edge.A,edge.B,other.A,other.B);
                if(contact==Touch.None)continue;
                // a point contact between two different contours is allowed; everything else (crossing, shared line, a contour touching itself) is not
                if(contact==Touch.Point&&other.Ring!=edge.Ring){touching.Add((Math.Min(edge.Ring,other.Ring),Math.Max(edge.Ring,other.Ring)));continue;}
                throw new ArgumentException("Valitud kontuurid lõikuvad või puudutavad üksteist. Eemalda üleliigne kontuur või paranda algjoonis.").WithEnglish("The selected contours cross or touch each other. Remove the superfluous contour or fix the original drawing.");
            }
            active.Add(edge);
        }
        // Edges that only touch can still make a crossing: a contour whose two vertices lie on the edge of another one and that lies on both sides of it passes through it without
        // any pair of edges crossing properly (a diamond centred on the edge of a plate, a hexagon sticking out of a hole). A contour that touches another is therefore either
        // inside it or outside it; one that has points strictly inside and strictly outside is a crossing (the kontroll of 2.7.29: the first version of the touch rule let these through).
        foreach(var (a,b) in touching)
            if(Straddles(rings[a],rings[b])||Straddles(rings[b],rings[a]))
                throw new ArgumentException("Valitud kontuurid lõikuvad või puudutavad üksteist. Eemalda üleliigne kontuur või paranda algjoonis.").WithEnglish("The selected contours cross or touch each other. Remove the superfluous contour or fix the original drawing.");
        return touching.Count;
    }
    /// <summary>The ring <paramref name="r"/> has a vertex (or the middle of an edge) strictly inside the ring <paramref name="o"/> and another strictly outside it. Points on the ring
    /// <paramref name="o"/> count for neither side. Only called for rings that touch at points, so that no edges cross.</summary>
    private static bool Straddles(List<Point2D> r,List<Point2D> o)
    {
        bool inside=false,outside=false;
        for(int i=0;i<r.Count;i++)
        {
            var a=r[i];var b=r[(i+1)%r.Count];
            foreach(var p in new[]{a,new Point2D((a.X+b.X)/2,(a.Y+b.Y)/2)})
            {
                int where=Locate(o,p);
                if(where==1)inside=true;else if(where==0)outside=true;
                if(inside&&outside)return true;
            }
        }
        return false;
    }
    private static double Cross(Point2D a,Point2D b,Point2D c)=>(b.X-a.X)*(c.Y-a.Y)-(b.Y-a.Y)*(c.X-a.X);
    private static bool On(Point2D a,Point2D b,Point2D p)=>Math.Abs(Cross(a,b,p))<1e-8&&p.X>=Math.Min(a.X,b.X)-1e-8&&p.X<=Math.Max(a.X,b.X)+1e-8&&p.Y>=Math.Min(a.Y,b.Y)-1e-8&&p.Y<=Math.Max(a.Y,b.Y)+1e-8;
    private enum Touch { None, Point, Cross }
    /// <summary>How two edges meet: not at all, at a point (a shared end, an end on the other edge, a tangent end) or properly (they cross or lie on one line over a stretch).</summary>
    private static Touch Contact(Point2D a,Point2D b,Point2D c,Point2D d)
    {
        double x=Cross(a,b,c),y=Cross(a,b,d),z=Cross(c,d,a),t=Cross(c,d,b);
        if(((x>0&&y<0)||(x<0&&y>0))&&((z>0&&t<0)||(z<0&&t>0)))return Touch.Cross;
        if(!(On(a,b,c)||On(a,b,d)||On(c,d,a)||On(c,d,b)))return Touch.None;
        // collinear edges that share more than an end point lie on each other
        double length=Distance(a,b);
        if(length>0&&Math.Abs(x)<=1e-6*length&&Math.Abs(y)<=1e-6*length)
        {
            double tc=((c.X-a.X)*(b.X-a.X)+(c.Y-a.Y)*(b.Y-a.Y))/(length*length),td=((d.X-a.X)*(b.X-a.X)+(d.Y-a.Y)*(b.Y-a.Y))/(length*length);
            double from=Math.Max(0,Math.Min(tc,td)),to=Math.Min(1,Math.Max(tc,td));
            if((to-from)*length>1e-6)return Touch.Cross;
        }
        return Touch.Point;
    }
    public static string ExportDxf(IEnumerable<Part> parts)
    {
        parts=parts.ToList();
        if(parts.Any(p=>p.OpenCutPaths.Count>0||p.EngravingPaths.Count>0))
            throw new InvalidOperationException("Kasuta graveeringu ja avatud lõigete säilitamiseks CAD-eksporti. / Use the CAD export service to retain engraving and open cuts.");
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
    /// <summary>The inner ring lies inside the outer one. A ring that touches the outer one at a point is still inside: the first vertex that is not on the outer
    /// ring decides (no crossing is possible here, the rings were validated); a ring all of whose vertices are on the outer one is not inside it.</summary>
    private static bool Contains(List<Point2D> outer,List<Point2D> inner)
    {
        foreach(var p in inner)
        {
            int where=Locate(outer,p);
            if(where==2)continue;
            return where==1;
        }
        return false;
    }
    private static double DistanceToSegment(Point2D a,Point2D b,Point2D p)
    {
        double dx=b.X-a.X,dy=b.Y-a.Y,l2=dx*dx+dy*dy;
        if(l2<=0)return Distance(a,p);
        double t=Math.Clamp(((p.X-a.X)*dx+(p.Y-a.Y)*dy)/l2,0,1);
        return Distance(new Point2D(a.X+t*dx,a.Y+t*dy),p);
    }
    private static bool Contains(List<Point2D> r,Point2D p)
    {
        bool inside=false;
        for(int i=0,j=r.Count-1;i<r.Count;j=i++)
            if((r[i].Y>p.Y)!=(r[j].Y>p.Y)&&p.X<(r[j].X-r[i].X)*(p.Y-r[i].Y)/(r[j].Y-r[i].Y)+r[i].X)inside=!inside;
        return inside;
    }
}
