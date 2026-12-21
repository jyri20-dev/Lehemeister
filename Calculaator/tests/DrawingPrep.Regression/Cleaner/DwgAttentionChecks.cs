using System.Text.Json;
using ACadSharp;
using ACadSharp.Entities;
using ACadSharp.IO;
using CSMath;
using FinestSteelCalculator.App.Wpf.Services;
using static DwgScaleFixtures;

/// <summary>
/// 2.7.31 (Jüri 21.10, vastused 16–17), service level: what the analysis records for the orange rows of the batch table - a DWG without a paper frame
/// (no_frame; a DXF part drawing without a frame is normal and is not marked), a title block drawn as a closed rectangle beside the part in such a drawing
/// (deselected, not a part) and objects outside the XY plane in a DXF (left out instead of refusing the file). The row colours themselves are checked in
/// Calculaator's Ui.Smoke (DwgAttentionSmoke). Synthetic drawings only.
/// </summary>
sealed class DwgAttentionChecks : ICleanerSection
{
    public string Title => "DWG cleaner 2731 orange rows at the service level: no frame, title block without a frame, 3D objects in a DXF";

    static PreparedDrawing Analyze(string path, string work, string? language = null)
    {
        var request = new Dictionary<string, object> { ["input"] = path, ["layers"] = "", ["join_tolerance"] = .1, ["tolerance"] = .05 };
        return Task.Run(() => DrawingPreparationService.AnalyzeAsync(request, work, CancellationToken.None, language)).GetAwaiter().GetResult();
    }

    static bool Flag(PreparedDrawing d, string key) => d.Stats.TryGetValue(key, out var v) && v.ValueKind == JsonValueKind.True;
    static int Number(PreparedDrawing d, string key) => d.Stats.TryGetValue(key, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : 0;
    static double SelectedWidth(PreparedDrawing d)
    {
        var points = d.Contours.Where(c => c.Selected).SelectMany(c => c.Points).ToList();
        return points.Count == 0 ? 0 : points.Max(p => p.X) - points.Min(p => p.X);
    }

    public void Run(SmokeContext ctx)
    {
        var check = ctx.Check;
        string dir = Path.Combine(Path.GetTempPath(), $"drawingprep-dwg2731-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            // 17: a DWG without a paper frame is marked, a framed one is not, a DXF part drawing without a frame is not
            var frameless = Analyze(Write(Build(d => { Rect(d, 0, 0, 100, 50); Hole(d, 50, 25, 5); }), Path.Combine(dir, "a-frameless.dwg")), Path.Combine(dir, "w-a"));
            check(Flag(frameless, "no_frame") && !Flag(frameless, "frame_found") && Near(SelectedWidth(frameless), 100),
                $"17: a DWG without a paper frame: no_frame is recorded, the part (100 wide) is selected ({SelectedWidth(frameless):0.#})");
            var framedDoc = NewDoc(); PartView(framedDoc, 1, 100, 50); SheetWithTitleBlock(framedDoc, 1);
            var framed = Analyze(Write(framedDoc, Path.Combine(dir, "b-framed.dwg")), Path.Combine(dir, "w-b"));
            check(!Flag(framed, "no_frame") && Flag(framed, "frame_found"), "17: a DWG with a paper frame: no no_frame");
            var dxfDoc = Build(d => { Rect(d, 0, 0, 100, 50); Hole(d, 50, 25, 5); });
            string dxfPath = Path.Combine(dir, "c-frameless.dxf");
            DxfWriter.Write(dxfPath, dxfDoc, false, null, (_, _) => { });
            var dxf = Analyze(dxfPath, Path.Combine(dir, "w-c"));
            check(!Flag(dxf, "no_frame"), "17: a DXF part drawing without a frame is not marked (a frame is not expected there)");

            // 17: a title block drawn as a closed rectangle beside the part, no paper frame: the title block is not a part
            var titled = Analyze(Write(Build(d =>
            {
                Rect(d, 0, 0, 100, 50); Hole(d, 50, 25, 5);
                Rect(d, 150, 0, 80, 30);
                for (int i = 0; i < 5; i++) Text(d, "T" + i, 155 + 14 * i, 10);
            }), Path.Combine(dir, "d-titleblock.dwg")), Path.Combine(dir, "w-d"));
            check(Flag(titled, "no_frame") && Number(titled, "title_blocks_deselected") == 1 && Near(SelectedWidth(titled), 100) && titled.TitleBlocks.Count == 1,
                $"17: a frameless DWG with a title block beside the part: the title block is deselected, only the part (100 wide) stays selected ({SelectedWidth(titled):0.#}, {Number(titled, "title_blocks_deselected")})");
            // the guard: a single part with five labels inside is still the part
            var labelled = Analyze(Write(Build(d =>
            {
                Rect(d, 0, 0, 100, 50);
                for (int i = 0; i < 5; i++) Text(d, "L" + i, 10 + 15 * i, 20);
            }), Path.Combine(dir, "e-labels.dwg")), Path.Combine(dir, "w-e"));
            check(Number(labelled, "title_blocks_deselected") == 0 && Near(SelectedWidth(labelled), 100), "17: a single part with five texts inside is not taken for a title block");

            // 17: a frame with a binding margin (277 × 190, found by the relaxed rule of the guess, not by the usual A-series one) is a frame: the row is not "no frame"
            var margin = Analyze(Write(Build(d => { Rect(d, -20, -20, 277, 190); Rect(d, 140, -10, 100, 30); Rect(d, 0, 30, 100, 50); Hole(d, 45, 35, 5); }), Path.Combine(dir, "g-margin.dwg")), Path.Combine(dir, "w-g"));
            check(margin.Stats.ContainsKey("frame_removed") && Flag(margin, "frame_found") && !Flag(margin, "no_frame") && Near(SelectedWidth(margin), 100),
                $"17: a DWG whose frame has a binding margin: the frame is found and removed by the relaxed rule, so no no_frame (part {SelectedWidth(margin):0.#} wide; {string.Join(",", margin.Stats.Keys)}; {margin.Contours.Count} contours)");

            // 16: a DXF with an object outside the XY plane: left out with a warning, the 2D contours are taken (until 2.7.30: refused)
            var threeDoc = Build(d =>
            {
                Rect(d, 0, 0, 100, 50); Hole(d, 50, 25, 5);
                d.Entities.Add(new Circle { Center = new XYZ(300, 0, 0), Radius = 10, Normal = new XYZ(1, 0, 0) });
            });
            string threePath = Path.Combine(dir, "f-3d.dxf");
            DxfWriter.Write(threePath, threeDoc, false, null, (_, _) => { });
            PreparedDrawing? three = null; Exception? failure = null;
            try { three = Analyze(threePath, Path.Combine(dir, "w-f")); } catch (Exception ex) { failure = ex.GetBaseException(); }
            string warnings = three != null && three.Stats.TryGetValue("warnings", out var w) ? string.Join(" | ", w.EnumerateArray().Select(x => x.GetString())) : "";
            check(three != null && Number(three, "three_d_objects") == 1 && warnings.Contains("3D-objekti") && Near(SelectedWidth(three), 100),
                "16: a DXF with a 3D object: not refused, 1 3D object recorded, the part (100 wide) selected (" + (failure?.Message ?? warnings) + ")");
            if (DwgTexts.Translator != null)
            {
                var threeEn = Analyze(threePath, Path.Combine(dir, "w-f-en"), "en");
                string warningsEn = threeEn.Stats.TryGetValue("warnings", out var we) ? string.Join(" | ", we.EnumerateArray().Select(x => x.GetString())) : "";
                check(warningsEn.Contains("3D objects (not in the XY plane) were left out"), "16: ... the warning in English (" + warningsEn + ")");
            }
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    static bool Near(double a, double b, double tolerance = .01) => Math.Abs(a - b) <= tolerance;

    static CadDocument Build(Action<CadDocument> build)
    {
        var doc = NewDoc();
        build(doc);
        return doc;
    }
}
