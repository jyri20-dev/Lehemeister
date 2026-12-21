using FinestSteelCalculator.Core.Models;
using netDxf;
using netDxf.Entities;
using netDxf.Tables;

namespace FinestSteelCalculator.Infrastructure.Services;

/// <summary>Unfiltered source capture. Reuses the exact curve tessellator of ordinary import.</summary>
internal sealed class DxfSourceCollector
{
    private readonly List<SourceObject> _objects = new();
    private readonly List<ImportDiagnostic> _diagnostics = new();
    private readonly DxfGeometryCollector _geometry;
    private readonly CancellationToken _ct;
    public IReadOnlyList<SourceObject> Objects => _objects.AsReadOnly();
    public IReadOnlyList<ImportDiagnostic> Diagnostics => _diagnostics.AsReadOnly();

    public DxfSourceCollector(double scale, CancellationToken ct)
    {
        _ct=ct;
        _geometry=new DxfGeometryCollector(scale,new DxfReadReport(),ct);
    }
    public void Collect(IEnumerable<EntityObject> entities,double scale)
        => Visit(entities,Affine2.Scale(scale),null,null,null,true,"root",new HashSet<string>(StringComparer.OrdinalIgnoreCase),0);

    private void Visit(IEnumerable<EntityObject> entities,Affine2 transform,Layer? inheritedLayer,int? inheritedColor,
        string? inheritedLine,bool inheritedVisible,string path,HashSet<string> blocks,int depth)
    {
        int ordinal=0;
        foreach(var entity in entities)
        {
            _ct.ThrowIfCancellationRequested();
            var metadata=DxfSourceMetadataStore.Get(entity);
            string originalLayer=metadata?.Layer??DxfSourceMetadataStore.LayerName(entity.Layer);
            var layer=inheritedLayer!=null&&originalLayer.Equals("0",StringComparison.OrdinalIgnoreCase)?inheritedLayer:entity.Layer;
            bool visible=inheritedVisible&&entity.IsVisible&&layer?.IsFrozen!=true&&layer?.IsVisible!=false;
            string handle=metadata?.Handle??entity.Handle??"";
            string instance=path+"/"+(ordinal++).ToString(System.Globalization.CultureInfo.InvariantCulture)+":"+handle;
            var color=entity.Color;
            var mode=color==null?SourceColorMode.Unknown:color.IsByLayer?SourceColorMode.ByLayer:color.IsByBlock?SourceColorMode.ByBlock:color.UseTrueColor?SourceColorMode.TrueColor:SourceColorMode.Aci;
            int? rgb=mode is SourceColorMode.TrueColor or SourceColorMode.Aci?Rgb(color!):null;
            int? effective=mode==SourceColorMode.ByLayer?ResolvedColor(layer?.Color):mode==SourceColorMode.ByBlock?inheritedColor:rgb;
            string rawLine=metadata?.Linetype??entity.Linetype?.Name??"ByLayer";
            string line=rawLine.Equals("ByLayer",StringComparison.OrdinalIgnoreCase)?DxfSourceMetadataStore.LayerLinetype(layer)
                :rawLine.Equals("ByBlock",StringComparison.OrdinalIgnoreCase)?inheritedLine??"UNKNOWN":rawLine;
            if(entity is Insert insert)
            {
                var block=insert.Block;
                if(block==null)continue;
                if(depth>=DxfGeometryCollector.MaxBlockDepth||!blocks.Add(block.Name))
                {
                    _diagnostics.Add(new(ImportSeverity.Blocking,"SOURCE_BLOCK_DEPTH","Algjoonise plokipesastus on tsükliline või liiga sügav.","The source block nesting is circular or too deep."));
                    continue;
                }
                var m=insert.GetTransformation();
                double size=Math.Max(1e-12,Math.Max(Math.Abs(m.M11)+Math.Abs(m.M12),Math.Max(Math.Abs(m.M21)+Math.Abs(m.M22),Math.Abs(m.M33))));
                if(Math.Abs(m.M13)>1e-6*size||Math.Abs(m.M23)>1e-6*size||Math.Abs(m.M31)>1e-6*size||Math.Abs(m.M32)>1e-6*size)
                {
                    _diagnostics.Add(new(ImportSeverity.Blocking,"SOURCE_NONPLANAR","Algjoonise plokk ei ole XY-tasapinnas.","A source block is not in the XY plane."));
                    blocks.Remove(block.Name);continue;
                }
                var local=new Affine2(m.M11,m.M12,m.M21,m.M22,
                    insert.Position.X-m.M11*block.Origin.X-m.M12*block.Origin.Y,
                    insert.Position.Y-m.M21*block.Origin.X-m.M22*block.Origin.Y);
                Visit(block.Entities,transform.After(local),layer,effective,line,visible,instance+"["+block.Name+"]",blocks,depth+1);
                blocks.Remove(block.Name);
                continue;
            }
            string kind=metadata?.Kind??DxfGeometryCollector.KindName(entity);
            var paths=new List<DxfPath>();
            bool supported=metadata?.IsReference!=true&&entity is Line or Arc or Circle or Ellipse or Polyline2D or Polyline3D or Spline;
            if(supported)
            {
                try { _geometry.AddGeometry(entity,transform,DxfSourceMetadataStore.LayerName(layer),kind,paths); }
                catch(OperationCanceledException) { throw; }
                catch(DxfTooComplexException) { throw; }
                catch(Exception)
                {
                    supported=false;
                    _diagnostics.Add(new(ImportSeverity.Warning,"SOURCE_GEOMETRY_UNREADABLE",$"Algobjekti {kind} geomeetriat ei saa usaldusväärselt lugeda.",$"The source {kind} geometry cannot be read reliably."));
                }
            }
            var points=paths.Count>0?paths[0].Points.ToArray():ReferencePoints(entity,metadata,transform);
            bool closed=paths.Count>0&&paths[0].Closed;
            var defaultRole=visible&&supported&&points.Length>=2&&DxfLayerPolicy.Classify(DxfSourceMetadataStore.LayerName(layer))!=DxfLayerPolicy.Kind.NonCut?DrawingObjectRole.Cut:DrawingObjectRole.Exclude;
            var suggestion=visible&&supported&&effective==0x00ff00?DrawingObjectRole.Cut
                :visible&&supported&&effective==0xffff00?DrawingObjectRole.Engrave:defaultRole;
            _objects.Add(new SourceObject
            {
                Id=instance,Handle=handle,SourceObjectIds=Array.AsReadOnly(new[]{instance}),BlockPath=path,Transform=new(transform.A,transform.B,transform.C,transform.D,transform.Tx,transform.Ty),
                SourceLayer=originalLayer,Layer=DxfSourceMetadataStore.LayerName(layer),ColorMode=mode,Aci=color?.Index,
                Rgb=rgb,EffectiveRgb=effective,Linetype=line,Kind=kind,IsVisible=visible,GeometrySupported=supported&&points.Length>=2,
                Closed=closed,Points=Array.AsReadOnly(points),ReferenceText=metadata?.Text??ReferenceText(entity),DefaultRole=defaultRole,SuggestedRole=suggestion
            });
        }
    }
    private static int Rgb(AciColor color)=>(color.R<<16)|(color.G<<8)|color.B;
    private static int? ResolvedColor(AciColor? color)=>color==null||color.IsByBlock||color.IsByLayer?null:Rgb(color);
    private static string ReferenceText(EntityObject entity)=>entity switch {Text text=>text.Value,MText text=>text.Value,Dimension dim=>dim.UserText??"",_=>""};
    private static Point2D[] ReferencePoints(EntityObject entity,DxfSourceMetadata? metadata,Affine2 transform)
    {
        var points=metadata?.Anchors.ToList()??new List<(double X,double Y)>();
        if(points.Count==0)
        {
            switch(entity)
            {
                case Text text:points.Add((text.Position.X,text.Position.Y));break;
                case MText text:points.Add((text.Position.X,text.Position.Y));break;
                case Dimension dim:

                    points.Add((dim.TextReferencePoint.X,dim.TextReferencePoint.Y));
                    if(dim is LinearDimension linear){points.Add((linear.FirstReferencePoint.X,linear.FirstReferencePoint.Y));points.Add((linear.SecondReferencePoint.X,linear.SecondReferencePoint.Y));}
                    else if(dim is AlignedDimension aligned){points.Add((aligned.FirstReferencePoint.X,aligned.FirstReferencePoint.Y));points.Add((aligned.SecondReferencePoint.X,aligned.SecondReferencePoint.Y));}
                    break;
                case netDxf.Entities.Point point:points.Add((point.Position.X,point.Position.Y));break;
            }
        }
        return points.Select(p=>transform.Apply(p.X,p.Y)).Where(p=>double.IsFinite(p.X)&&double.IsFinite(p.Y)).Select(p=>new Point2D(p.X,p.Y)).ToArray();
    }
}
