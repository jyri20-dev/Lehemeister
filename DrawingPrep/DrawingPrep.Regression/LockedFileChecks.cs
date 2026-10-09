using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Services;

/// <summary>
/// 2.7.27 viimistlus: a DXF (or BOX) that is open in a CAD program. The CAD program holds a write handle on the file and lets others read it; the import used
/// to open the file with the share mode "read only" (File.ReadAllBytes, File.OpenRead, StreamReader(path), netDxf's path overloads) and failed with the raw
/// IOException "The process cannot access the file ... because it is being used by another process" although nothing was wrong with the file.
/// Now: a file held with a write handle imports like any other (every reader of the calculator that touches DXF / BOX files opens it shared), a file the
/// other program really locks (share mode none) is refused with one clear Estonian message, and other files of the same selection are not affected.
/// Synthetic files only; the CAD program is played by a FileStream of this test.
/// </summary>
static class LockedFileChecks
{
    private const string Clear = "Fail on teises programmis lukus – sulge see seal ja proovi uuesti";

    /// <summary>What the CAD program does: opens the file for writing and lets others read it (nothing else).</summary>
    private static FileStream CadProgram(string path) => new(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);

    private static bool Same(DxfParseResult a, DxfParseResult b)
        => a.Part.WidthMm == b.Part.WidthMm && a.Part.HeightMm == b.Part.HeightMm && a.Part.PerimeterMm == b.Part.PerimeterMm
           && a.Part.Outlines.Count == b.Part.Outlines.Count && a.Part.Outlines.Zip(b.Part.Outlines).All(p => p.First.Count == p.Second.Count)
           && a.Diagnostics.Select(d => d.Code).SequenceEqual(b.Diagnostics.Select(d => d.Code));

    public static async Task Run(Action<bool, string> check, string fixtureDir, string workDir, IDxfImportService svc)
    {
        Directory.CreateDirectory(workDir);
        string Copy(string name)
        {
            string target = Path.Combine(workDir, name + ".dxf");
            File.Copy(Path.Combine(fixtureDir, name + ".dxf"), target, true);
            return target;
        }

        // The lock of the test is a real one: the old way of reading (File.ReadAllBytes, share mode "read only") fails on it. Without this the checks below would prove nothing.
        string probe = Copy("bulge_stadium");
        using (var cad = CadProgram(probe))
        {
            Exception? oldWay = null;
            try { File.ReadAllBytes(probe); } catch (IOException ex) { oldWay = ex; }
            check(oldWay != null && DrawingFileAccess.IsSharingViolation((IOException)oldWay),
                "locked DXF (premise): while the CAD program holds a write handle File.ReadAllBytes fails with a sharing violation - the case this section is about");
        }

        // Every way the importer reads a DXF: netDxf (AutoCAD 2000+), the built-in ASCII reader for old files (R14) and the same reader for newer files that netDxf would
        // damage (MINSERT array), and the repo example with dimensions. The result under the lock is the result without it.
        foreach (var (name, how) in new[] { ("bulge_stadium", "netDxf"), ("r14_lwpoly_insert", "built-in reader, R14"), ("minsert_ac1015", "built-in reader, MINSERT"), ("sample_with_dimensions", "netDxf, dimensions") })
        {
            string path = Copy(name);
            var free = await svc.ParseAsync(path);
            DxfParseResult held;
            using (var cad = CadProgram(path)) held = await svc.ParseAsync(path);
            bool truth = !Fixtures.Truth.TryGetValue(name, out var t) || (Math.Abs(held.Part.WidthMm - t.W) <= Math.Max(0.05, t.W * 0.001) && Math.Abs(held.Part.HeightMm - t.H) <= Math.Max(0.05, t.H * 0.001)
                && (int)held.Part.SourceMeta["ClosedContourCount"] == t.Closed);
            check(Same(free, held) && truth && held.Part.Outlines.Count > 0,
                $"locked DXF ({how}): {name}.dxf open in a CAD program (write handle, others may read) imports as without it: {held.Part.WidthMm:0.##} x {held.Part.HeightMm:0.##} mm, {held.Part.Outlines.Count} outline(s), same diagnostics");
        }

        // The scale analysis reads the DXF text a second time (cleaner): the same.
        string dims = Copy("sample_with_dimensions");
        using (var cad = CadProgram(dims))
        {
            var hints = DxfDimensionScaleService.Collect(dims);
            Exception? analyseFailure = null;
            try { DxfDimensionScaleService.Analyze(dims); } catch (Exception ex) { analyseFailure = ex; }
            check(hints != null && analyseFailure == null, $"locked DXF (scale analysis): DxfDimensionScaleService.Collect and Analyze read a file held with a write handle ({analyseFailure?.Message})");
        }

        // BOX.
        string box = Path.Combine(workDir, "ring.box");
        const string xml = """
            <Part Name="Circle" Thickness="3" EffectiveArea="314.1592653589793" xmlns:box="http://www.bystronic.com/bysoft7/scheme">
              <Material box:uri="box://System/Materials/DD11#test"/>
              <Geometries><Contour><Vertices>
              <Vertex Location="0 0" Bulge="1"/><Vertex Location="20 0" Bulge="1"/><Vertex Location="0 0"/>
              </Vertices></Contour></Geometries></Part>
            """;
        using (var f = File.Create(box)) using (var zip = new GZipStream(f, CompressionLevel.Optimal)) zip.Write(Encoding.UTF8.GetBytes(xml));
        var boxFree = await svc.ParseAsync(box);
        DxfParseResult boxHeld;
        using (var cad = CadProgram(box)) boxHeld = await svc.ParseAsync(box);
        check(boxHeld.Part.WidthMm == boxFree.Part.WidthMm && boxHeld.Part.PerimeterMm == boxFree.Part.PerimeterMm && Math.Abs(boxHeld.Part.WidthMm - 20) < .05,
            $"locked BOX: a BOX open in a CAD program imports as without it ({boxHeld.Part.WidthMm:0.##} mm wide)");
        Exception? boxLocked = null;
        var watch = Stopwatch.StartNew();
        using (new FileStream(box, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            try { await svc.ParseAsync(box); } catch (Exception ex) { boxLocked = ex; }
        }
        check(boxLocked is DrawingFileLockedException { Message: Clear } && boxLocked.InnerException is IOException,
            $"locked BOX: a BOX the other program really locks is refused with the clear message, the original IOException kept for the log ({boxLocked?.GetType().Name}: {boxLocked?.Message})");

        // A DXF the other program really locks (share mode none): the clear message, not the raw .NET text; it stays per file: the files around it import and the
        // locked one imports after the other program lets go. (The importer waits a few seconds for a transient lock first: antivirus, cloud sync.)
        string good1 = Copy("bulge_stadium"), locked = Copy("r14_lwpoly_insert"), good2 = Copy("sample_with_dimensions");
        var done = new List<string>(); var failed = new List<(string File, Exception Error)>();
        watch.Restart();
        using (new FileStream(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            foreach (string file in new[] { good1, locked, good2 })
            {
                try { await svc.ParseAsync(file); done.Add(Path.GetFileName(file)); }
                catch (Exception ex) { failed.Add((file, ex)); }       // what the import windows do for every file of a selection
            }
        }
        var failure = failed.SingleOrDefault().Error;
        check(done.SequenceEqual(new[] { "bulge_stadium.dxf", "sample_with_dimensions.dxf" }) && failed.Count == 1 && failed[0].File == locked,
            $"locked DXF: of three files the locked one is reported by itself ({string.Join(", ", failed.Select(f => Path.GetFileName(f.File)))}), the other two are imported ({string.Join(", ", done)})");
        check(failure is DrawingFileLockedException { Message: Clear } locks && locks.FilePath == locked && !failure.Message.Contains("process cannot access") && failure.InnerException is IOException,
            $"locked DXF: the message is the clear one, without the English .NET text, and says what to do ({failure?.GetType().Name}: {failure?.Message})");
        check(watch.Elapsed < TimeSpan.FromSeconds(30), $"locked DXF: the wait for a transient lock is short ({watch.Elapsed.TotalSeconds:0.0} s)");
        check(DrawingFileLockedException.MessageEt == Clear && DrawingFileLockedException.MessageEn.Length > 10 && DrawingFileLockedException.MessageEn != Clear,
            "locked DXF: the Estonian message and its English twin are defined side by side");
        var afterwards = await svc.ParseAsync(locked);
        check(afterwards.Part.Outlines.Count > 0, "locked DXF: after the other program lets go the same file imports (nothing stays refused)");
    }
}
