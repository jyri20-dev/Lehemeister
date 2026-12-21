using System.Text.Json;
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;
using netDxf;
using netDxf.Entities;
using netDxf.Tables;
using netDxf.Units;

namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>Writes role paths and checks their layer, metadata, closure and coordinates after DXF reopening.</summary>
public sealed class DxfToolPathWriter
{
    private const string Registry = "CALCULAATOR_PATH";
    private sealed record Expected(string Layout, string Layer, List<Point2D> Points, bool Closed, string Metadata);
    private readonly DxfDocument _document;
    private readonly List<Expected> _expected = new();
    private readonly Layer _cut = new("CUT") { Color = new AciColor(3) };
    private readonly Layer _engrave = new("ENGRAVE") { Color = new AciColor(2) };

    public DxfToolPathWriter(DxfDocument document) => _document = document;

    public void Add(Part owner, PartPath path, bool engraving, double offsetX = 0, double offsetY = 0)
    {
        PartPathGeometry.Validate(path, openCut: !engraving);
        Write(owner, path, engraving ? _engrave : _cut, offsetX, offsetY);
    }

    public void AddOutline(Part owner, IReadOnlyList<Point2D> points, double offsetX = 0, double offsetY = 0)
        => Write(owner, new PartPath { Points = points.ToList(), Closed = true }, _cut, offsetX, offsetY);

    private void Write(Part owner, PartPath path, Layer layer, double offsetX, double offsetY)
    {
        PartPathGeometry.Validate(path);
        var points = path.Points.Select(p => new Point2D(p.X + offsetX, p.Y + offsetY)).ToList();
        var entity = new Polyline2D(points.Select(p => new Polyline2DVertex(p.X, p.Y)), path.Closed)
            { Layer = layer, Color = layer.Color };
        string metadata = JsonSerializer.Serialize(new { owner = owner.Id, id = path.Id, source = path.SourceObjectIds });
        var data = new XData(new ApplicationRegistry(Registry));
        for (int i=0;i<metadata.Length;i+=200)
            data.XDataRecord.Add(new XDataRecord(XDataCode.String, metadata.Substring(i, Math.Min(200,metadata.Length-i))));
        entity.XData.Add(data);
        _document.Entities.Add(entity);
        _expected.Add(new(_document.Entities.ActiveLayout, layer.Name, points, path.Closed, metadata));
    }

    public void Verify(DxfDocument reopened)
    {
        if (reopened.DrawingVariables.InsUnits != DrawingUnits.Millimeters)
            throw new InvalidDataException("DXF tool-path units changed during export.");
        foreach (var group in _expected.GroupBy(e => (e.Layout,e.Layer)))
        {
            reopened.Entities.ActiveLayout=group.Key.Layout;
            var actual=reopened.Entities.All.OfType<Polyline2D>().Where(p=>p.Layer.Name==group.Key.Layer).ToList();
            var expected=group.ToList();
            if(actual.Count!=expected.Count) throw new InvalidDataException("DXF is missing cut or engraving paths.");
            for(int i=0;i<actual.Count;i++)
            {
                var a=actual[i];var e=expected[i];
                short color=group.Key.Layer=="CUT"?(short)3:(short)2;
                if(a.IsClosed!=e.Closed||a.Vertexes.Count!=e.Points.Count||a.Layer.Color.Index!=color)
                    throw new InvalidDataException("DXF tool-path closure, layer or color changed during export.");
                for(int j=0;j<e.Points.Count;j++)
                    if(Math.Abs(a.Vertexes[j].Position.X-e.Points[j].X)>1e-7||Math.Abs(a.Vertexes[j].Position.Y-e.Points[j].Y)>1e-7)
                        throw new InvalidDataException("DXF tool-path position changed during export.");
                if(!a.XData.ContainsAppId(Registry)||string.Concat(a.XData[Registry].XDataRecord.Select(r=>r.Value?.ToString()))!=e.Metadata)
                    throw new InvalidDataException("DXF tool-path identity or owner was lost during export.");
            }
        }
    }
}
