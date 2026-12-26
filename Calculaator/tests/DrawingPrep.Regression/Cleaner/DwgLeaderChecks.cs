using System.Text.Json;
using ACadSharp;
using ACadSharp.Entities;
using ACadSharp.IO;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Services;
using static DwgScaleFixtures;

/// <summary>
/// 2.7.35 (Jüri 26.12.2026: „vaata et loeks ilusti detaili, vajadusel puhasta; tähtis on avade arv ja kontuur“): viitejoon (lühike sirge joon detaili
/// kõrval, mis näitab detailile või on teksti juures) jäetakse lõikest välja ja fail ei peatu enam selle taha; lahtine joon, mis võib olla detaili
/// piir, peatab nagu enne. Mitu detaili koos tekstidega on lõikefail; plaadi kõrvale joonistatud külgvaade ei ole. Ainult väljamõeldud joonised.
/// </summary>
sealed class DwgLeaderChecks : ICleanerSection
{
    public string Title => "DWG cleaner 2735: leader lines are left out, loose lines that may be an outline are not; parts with labels against views";

    static PreparedDrawing Analyze(string path, string work)
    {
        var request = new Dictionary<string, object> { ["input"] = path, ["layers"] = "", ["join_tolerance"] = .1, ["tolerance"] = .05 };
        return Task.Run(() => DrawingPreparationService.AnalyzeAsync(request, work, CancellationToken.None, "et")).GetAwaiter().GetResult();
    }
    static bool Flag(PreparedDrawing d, string key) => d.Stats.TryGetValue(key, out var v) && v.ValueKind == JsonValueKind.True;
    static string Warnings(PreparedDrawing d) => d.Stats.TryGetValue("warnings", out var v) && v.ValueKind == JsonValueKind.Array ? string.Join(" | ", v.EnumerateArray().Select(w => w.GetString())) : "";
    static CadDocument Build(Action<CadDocument> build) { var doc = NewDoc(); build(doc); return doc; }
    static void Line(CadDocument d, double x1, double y1, double x2, double y2) => d.Entities.Add(new Line { StartPoint = P(x1, y1), EndPoint = P(x2, y2) });
    static void Part(CadDocument d, double x = 0, double y = 0) { Rect(d, x, y, 100, 50); Hole(d, x + 50, y + 25, 5); }

    public void Run(SmokeContext ctx)
    {
        var check = ctx.Check;
        string dir = Path.Combine(Path.GetTempPath(), $"drawingprep-dwg2735-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        int n = 0;
        PreparedDrawing Run(Action<CadDocument> build) { n++; return Analyze(Write(Build(build), Path.Combine(dir, $"l{n}.dwg")), Path.Combine(dir, $"w{n}")); }
        try
        {
            // viide, mis näitab detaili servale, riiuliga ja tekstiga
            var pointed = Run(d => { Part(d); Line(d, 100, 25, 130, 45); Line(d, 130, 45, 160, 45); Text(d, "2 tk", 132, 46); });
            check(!Flag(pointed, "open_removed") && DrawingGeometryConfidence.IsPlainPartDrawing(pointed) && pointed.Contours.Count(c => c.Selected) == 2 && Warnings(pointed).Contains("Viitejooned (1 tk"),
                $"a leader that points at the edge of the part (two straight pieces, a label) is left out: the part with its hole is a plain part drawing and the row says so ({Warnings(pointed)})");
            // tekstialune joon detaili kõrval (ei puuduta detaili)
            var underline = Run(d => { Part(d); Line(d, 130, 40, 170, 40); Text(d, "3 mm", 132, 41); });
            check(!Flag(underline, "open_removed") && DrawingGeometryConfidence.IsPlainPartDrawing(underline), $"a short line under a label beside the part is left out too ({Warnings(underline)})");
            // lahtine joon ilma tekstita, ei puuduta detaili: võib olla lahtine kontuur
            var loose = Run(d => { Part(d); Line(d, 150, 0, 190, 30); });
            check(Flag(loose, "open_removed") && !DrawingGeometryConfidence.IsPlainPartDrawing(loose), "a loose line without a label that touches nothing stays a reason to look");
            // joon, mis läheb detaili sisse
            var crossing = Run(d => { Part(d); Line(d, 80, 25, 130, 45); Line(d, 130, 45, 160, 45); Text(d, "2 tk", 132, 46); });
            check(!DrawingGeometryConfidence.IsPlainPartDrawing(crossing), "a line that runs into the part is not taken for a leader (it may be a cut)");
            // kaar ei ole viide
            var arc = Run(d => { Part(d); d.Entities.Add(new Arc { Center = P(100, 60), Radius = 35, StartAngle = -Math.PI / 2, EndAngle = 0 }); Text(d, "R", 120, 40); });
            check(!DrawingGeometryConfidence.IsPlainPartDrawing(arc), "an open arc that touches the part is not a leader");
            // katkine välispiir (neli joont, nurkades vahed), sees ava ja serva juures tekst: tükid ei ole viited
            var broken = Run(d => { Hole(d, 50, 25, 5); Line(d, 1, 0, 99, 0); Line(d, 100, 1, 100, 49); Line(d, 99, 50, 1, 50); Line(d, 0, 49, 0, 1); Text(d, "plaat", 20, 2); });
            check(!DrawingGeometryConfidence.IsPlainPartDrawing(broken) && !Warnings(broken).Contains("Viitejooned"),
                $"the pieces of a broken outline around a hole are not leaders even with a label beside them ({Warnings(broken)})");
            // teise kontrollija juhud (26.12): lahtine päris detail nimega kõrval ei ole viide
            var bracket = Run(d => { Part(d); Line(d, 150, 0, 210, 0); Line(d, 210, 0, 150, 40); Line(d, 150, 39, 150, 1); Text(d, "NURGIK 2 tk", 160, 45); });
            check(Flag(bracket, "open_removed") && !Warnings(bracket).Contains("Viitejooned"), "a triangular bracket with a gap of 1 mm and its name beside it is not a leader: it stays a reason to look");
            var tab = Run(d => { Part(d); Line(d, 100, 10, 120, 10); Line(d, 120, 10, 120, 30); Line(d, 120, 30, 101, 30); Text(d, "sakk", 105, 32); });
            check(!DrawingGeometryConfidence.IsPlainPartDrawing(tab) && !Warnings(tab).Contains("Viitejooned"), "a tab whose last piece stops 1 mm before the edge is not a leader");
            var bare = Run(d => { Part(d); Line(d, 100, 25, 300, 60); });
            check(!DrawingGeometryConfidence.IsPlainPartDrawing(bare) && !Warnings(bare).Contains("Viitejooned"), "a line that touches the edge but has no label is not taken for a leader");
            var far = Run(d => { Part(d); Line(d, 150, 80, 1150, 80); Text(d, "tekst", 400, 300); });
            check(!DrawingGeometryConfidence.IsPlainPartDrawing(far), "a line of 1000 mm with a text far from it is not an underline");
            var rails = Run(d => { Part(d); Line(d, 150, 80, 250, 80); Line(d, 150, 90, 250, 90); Text(d, "latt", 160, 92); });
            check(!DrawingGeometryConfidence.IsPlainPartDrawing(rails) && !Warnings(rails).Contains("Viitejooned"), "two parallel lines (a bar without its ends) with a label are not underlines");
            // kolmanda kinnitaja juhud (26.12)
            var neighbour = Run(d => { Part(d); Line(d, 100, 0, 160, 0); Line(d, 160, 0, 160, 50); Text(d, "NR 2", 140, 20); });
            check(!Warnings(neighbour).Contains("Viitejooned") && !DrawingGeometryConfidence.IsPlainPartDrawing(neighbour), "a neighbouring part that shares an edge and misses one side (its name inside) is not a leader");
            var pair = Run(d => { Part(d); Line(d, 150, 0, 260, 0); Line(d, 150, 58, 260, 58); Text(d, "LATT", 180, 29); });
            check(!Warnings(pair).Contains("Viitejooned") && !DrawingGeometryConfidence.IsPlainPartDrawing(pair), "two parallel lines of the same extent with a label between them are not underlines");
            var wedge = Run(d => { Part(d); Line(d, 100, 5, 150, 25); Line(d, 150, 25, 110, 45); Text(d, "sakk", 152, 26); });
            check(!Warnings(wedge).Contains("Viitejooned") && !DrawingGeometryConfidence.IsPlainPartDrawing(wedge), "a triangular tab whose free end turns back towards the part is not a leader");
            var bars = Run(d => { Rect(d, 0, 0, 200, 30); Rect(d, 0, 40, 200, 30); Rect(d, 0, 80, 200, 30); Text(d, "3 tk", 210, 40); });
            check(DrawingGeometryConfidence.IsPlainPartDrawing(bars), "three equal bars under each other with a label are a cut file, not views of each other: plain");
            // mitu detaili koos tekstidega on lõikefail
            var labelled = Run(d => { Part(d); Part(d, 150, 10); Text(d, "2 tk", 10, 60); Text(d, "4 tk", 160, 70); });
            check(DrawingGeometryConfidence.IsPlainPartDrawing(labelled) && labelled.Contours.Count(c => c.Selected) == 4, "two parts with labels and no dimensions are a cut file: plain");
            // plaadi alla joonistatud külgvaade (sama laius, auguta ristkülik) ei ole teine detail
            var views = Run(d => { Part(d); Rect(d, 0, -30, 100, 8); });
            check(!DrawingGeometryConfidence.IsPlainPartDrawing(views), "a side view drawn under the plate (a rectangle of the same width, no holes) is not a second part: not plain");
            var beside = Run(d => { Part(d); Rect(d, 130, 0, 8, 50); });
            check(!DrawingGeometryConfidence.IsPlainPartDrawing(beside), "the same beside the plate (same height)");
            var shifted = Run(d => { Part(d); Rect(d, 1.5, -30, 100, 8); Text(d, "A-A", 10, -40); });
            check(!DrawingGeometryConfidence.IsPlainPartDrawing(shifted), "a side view shifted by 1.5 mm, with a label, is still a view: not plain");
            var section = Run(d => { Part(d); Rect(d, 20, -30, 60, 8); Text(d, "B-B", 30, -40); });
            check(!DrawingGeometryConfidence.IsPlainPartDrawing(section), "a shorter section view inside the extent of the plate: not plain");
            var bent = Run(d =>
            {
                Part(d);
                var l = new LwPolyline { IsClosed = true };
                foreach (var (x, y) in new[] { (0.0, -40.0), (100, -40), (100, -37), (3, -37), (3, -10), (0, -10) }) l.Vertices.Add(new LwPolyline.Vertex(new CSMath.XY(x, y)));
                d.Entities.Add(l);
            });
            check(!DrawingGeometryConfidence.IsPlainPartDrawing(bent), "an L-shaped side view (a bent edge) under the plate: not plain");
            var plates = Run(d => { Part(d); Rect(d, 130, 0, 80, 50); });
            check(DrawingGeometryConfidence.IsPlainPartDrawing(plates), "a real plate of the same height beside the part (80 wide, not thin) is another part: plain");
            var strips = Run(d => { Part(d); Rect(d, 150, 70, 60, 8); });
            check(DrawingGeometryConfidence.IsPlainPartDrawing(strips), "a strip that is not in line with the plate is just another part");

            // DXF otse (kalkulatsiooni „Lisa CAD“): viitejoon ei blokeeri enam, lahtine joon blokeerib
            string dxf = Path.Combine(dir, "viide.dxf");
            DxfWriter.Write(dxf, Build(d => { Part(d); Line(d, 100, 25, 130, 45); Line(d, 130, 45, 160, 45); Text(d, "2 tk", 132, 46); }), false, null, (_, _) => { });
            var direct = Task.Run(() => new DxfImportService().ParseAsync(dxf, new DxfImportOptions(1.0), CancellationToken.None)).GetAwaiter().GetResult();
            check(!direct.IsBlocked && direct.Diagnostics.Any(x => x.Code == "LEADERS_EXCLUDED" && x.Severity == ImportSeverity.Info) && direct.Part.Outlines.Count == 2 && direct.Part.PierceCount == 2,
                $"read directly, a DXF with a leader is not blocked: outline and hole, 2 pierces, a note about the leader ({string.Join(",", direct.Diagnostics.Select(x => x.Code))}, {direct.Part.PierceCount})");
            string dxfLoose = Path.Combine(dir, "lahtine.dxf");
            DxfWriter.Write(dxfLoose, Build(d => { Part(d); Line(d, 150, 0, 190, 30); }), false, null, (_, _) => { });
            var blocked = Task.Run(() => new DxfImportService().ParseAsync(dxfLoose, new DxfImportOptions(1.0), CancellationToken.None)).GetAwaiter().GetResult();
            check(blocked.IsBlocked, "read directly, a DXF with a loose unlabelled line is blocked as before");
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }
}
