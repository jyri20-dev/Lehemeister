using System.Text.Json;
using ACadSharp;
using ACadSharp.Entities;
using ACadSharp.IO;
using ACadSharp.Tables;
using FinestSteelCalculator.App.Wpf.Services;
using static DwgScaleFixtures;
using static DwgBlockFixtures;

/// <summary>
/// 2.7.34 (Jüri 26.12.2026: laaditud joonised peavad ise puhtaks saama): konstruktsiooniprogrammi eksport, kus iga objekt on omas nimelises plokis
/// („Part-… - vaade“, „Bolt-…“, „StraightDimension-…“, „Mark-…“). Detail võetakse põhivaate plokkidest: väliskontuur ja avad; keskristid, peitjooned,
/// detaili sees olev joon, mõõdud, märgised ja kõrvalvaade jäävad välja, mõõtkava tuleb ploki mõõtudest. Ainult väljamõeldud joonised.
/// </summary>
sealed class DwgBlockExportChecks : ICleanerSection
{
    public string Title => "DWG cleaner 2734: a drawing exported as named blocks (part, bolts, dimensions per view) is cleaned by the blocks";

    static PreparedDrawing Analyze(string path, string work, string? language = null)
    {
        var request = new Dictionary<string, object> { ["input"] = path, ["layers"] = "", ["join_tolerance"] = .1, ["tolerance"] = .05 };
        return Task.Run(() => DrawingPreparationService.AnalyzeAsync(request, work, CancellationToken.None, language)).GetAwaiter().GetResult();
    }

    static bool Flag(PreparedDrawing d, string key) => d.Stats.TryGetValue(key, out var v) && v.ValueKind == JsonValueKind.True;
    static int Number(PreparedDrawing d, string key) => d.Stats.TryGetValue(key, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : -1;
    static string Word(PreparedDrawing d, string key) => d.Stats.TryGetValue(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
    static string Warnings(PreparedDrawing d) => d.Stats.TryGetValue("warnings", out var v) && v.ValueKind == JsonValueKind.Array ? string.Join(" | ", v.EnumerateArray().Select(w => w.GetString())) : "";
    static (double W, double H, int Count) Selected(PreparedDrawing d)
    {
        var chosen = d.Contours.Where(c => c.Selected).ToList();
        var points = chosen.SelectMany(c => c.Points).ToList();
        return points.Count == 0 ? (0, 0, 0) : (points.Max(p => p.X) - points.Min(p => p.X), points.Max(p => p.Y) - points.Min(p => p.Y), chosen.Count);
    }

    static bool Near(double a, double b, double tolerance = .01) => Math.Abs(a - b) <= tolerance;
    static CadDocument Build(Action<CadDocument> build) { var doc = NewDoc(); build(doc); return doc; }

    public void Run(SmokeContext ctx)
    {
        var check = ctx.Check;
        string dir = Path.Combine(Path.GetTempPath(), $"drawingprep-dwg2734-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            // A: DWG – detail tuleb plokkidest, rida ei vaja kontuuride valikut ega ole „raamita“
            var dwg = Analyze(Write(Standard().Doc, Path.Combine(dir, "a-plokid.dwg")), Path.Combine(dir, "w-a"));
            var size = Selected(dwg);
            check(Flag(dwg, "structured_export") && size.Count == 4 && Near(size.W, 200) && Near(size.H, 80),
                $"A: a DWG of named blocks: the outline and three openings of the main view are the part (200 × 80, 4 contours; got {size.W:0.#} × {size.H:0.#}, {size.Count}; {Warnings(dwg)})");
            check(!dwg.Stats.ContainsKey("geometry_review_required") && !dwg.Stats.ContainsKey("selection_guess") && !Flag(dwg, "no_frame"),
                "A: no contour choice, no guess and no 'no frame' mark: the row needs no manual work");
            check(Number(dwg, "structured_views") == 2 && Number(dwg, "structured_inner_lines") == 1 && Number(dwg, "structured_hidden_lines") == 3,
                $"A: two views found, one line inside the part and three hidden lines left out ({Number(dwg, "structured_views")}, {Number(dwg, "structured_inner_lines")}, {Number(dwg, "structured_hidden_lines")})");
            check(Word(dwg, "dimension_scale_state") == "ok" && Number(dwg, "dimension_scale_evidence") == 3,
                $"A: the scale is confirmed by the three dimensions of the main view, the running dimension and the other view do not count ({Word(dwg, "dimension_scale_state")}, {Number(dwg, "dimension_scale_evidence")})");
            check(Flag(dwg, "structured_size_dimensioned") && Warnings(dwg).Contains("jooned (1 tk: serv või paindejoon) jäid lõikekontuurist välja") && Warnings(dwg).Contains("200 × 80 mm on joonise mõõtude seas"),
                $"A: the row says that an inner line was left out and that the overall size is among the dimensions ({Warnings(dwg)})");
            check(dwg.Input.EndsWith("a-plokid.dwg", StringComparison.Ordinal), "A: the result belongs to the original file, not to the reduced drawing");
            check(Flag(dwg, "structured_review") && !Flag(Analyze(Write(Standard(innerLine: false, hidden: false).Doc, Path.Combine(dir, "a2-sile.dwg")), Path.Combine(dir, "w-a2")), "structured_review"),
                "A: a line left out inside the part asks for a look (structured_review); the same part without it, without hidden lines and with its size dimensioned does not");
            var hiddenOnly = Analyze(Write(Standard(innerLine: false).Doc, Path.Combine(dir, "a3-peit.dwg")), Path.Combine(dir, "w-a3"));
            check(Flag(hiddenOnly, "structured_review") && Warnings(hiddenOnly).Contains("detailil on peitjooni (3 tk"),
                $"A: hidden lines alone (an edge of the other side, a flange bent down) ask for a look too ({Warnings(hiddenOnly)})");
            var english = Analyze(Path.Combine(dir, "a-plokid.dwg"), Path.Combine(dir, "w-a-en"), "en");
            check(Flag(english, "structured_export"), "A: the same in English does not fail");

            // B: sama joonis DXF-ina
            string dxfPath = Path.Combine(dir, "b-plokid.dxf");
            DxfWriter.Write(dxfPath, Standard().Doc, false, null, (_, _) => { });
            var dxf = Analyze(dxfPath, Path.Combine(dir, "w-b"));
            var dxfSize = Selected(dxf);
            check(Flag(dxf, "structured_export") && dxfSize.Count == 4 && Near(dxfSize.W, 200) && Word(dxf, "dimension_scale_state") == "ok",
                $"B: the same drawing as a DXF is cleaned the same way ({dxfSize.W:0.#}, {dxfSize.Count}, {Word(dxf, "dimension_scale_state")})");

            // C: mõõdud ütlevad, et joonis on 1:2 – mõõtkava tuleb mõõtudest ja välismõõt on päris suuruses
            var half = Analyze(Write(Standard("400", "160", "100").Doc, Path.Combine(dir, "c-moot.dwg")), Path.Combine(dir, "w-c"));
            check(Flag(half, "structured_export") && half.Scale != null && Near(half.Scale.EffectiveScale, 2) && Flag(half, "structured_size_dimensioned") && Warnings(half).Contains("400 × 160 mm"),
                $"C: dimensions that show twice the drawn size give the scale 2 and the real size 400 × 160 ({half.Scale?.EffectiveScale:0.###}; {Warnings(half)})");

            // D: mõõdud puuduvad – mõõtkava jääb eelduseks nagu ennegi ja rida ütleb, et välismõõtu mõõtude seast ei leitud
            var bare = new BlockSheet(); bare.Plate(100, 0, 0, 150, 60); bare.Bolt(100, 40, 30, 8); bare.Plate(200, 4000, 0, 150, 6);
            var undimensioned = Analyze(Write(bare.Doc, Path.Combine(dir, "d-mooduta.dwg")), Path.Combine(dir, "w-d"));
            check(Flag(undimensioned, "structured_export") && Flag(undimensioned, "structured_review") && Word(undimensioned, "dimension_scale_state") == "assumed" && !Flag(undimensioned, "structured_size_dimensioned")
                && Warnings(undimensioned).Contains("mõõtude seast ei leitud") && Selected(undimensioned).Count == 2,
                $"D: without dimensions the part is still taken by the blocks, the scale stays assumed and the row says so ({Word(undimensioned, "dimension_scale_state")}; {Warnings(undimensioned)})");

            // E: kaitsed – sellise ülesehituseta joonis läheb senist teed
            var loose = Standard(); loose.Doc.Entities.Add(new Line { StartPoint = P(0, 0), EndPoint = P(50, 0) });
            check(!Flag(Analyze(Write(loose.Doc, Path.Combine(dir, "e-lahtine.dwg")), Path.Combine(dir, "w-e")), "structured_export"),
                "E: a loose line in model space beside the blocks: not cleaned by the blocks");
            var plain = Analyze(Write(Build(d => { Rect(d, 0, 0, 100, 50); Hole(d, 50, 25, 5); }), Path.Combine(dir, "f-tavaline.dwg")), Path.Combine(dir, "w-f"));
            check(!Flag(plain, "structured_export") && Flag(plain, "no_frame"), "E: an ordinary DWG is analysed as before (no_frame is still recorded)");
            var two = new BlockSheet(); two.Plate(100, 0, 0, 150, 60); two.Plate(100, 200, 0, 40, 40); two.Plate(200, 4000, 0, 150, 6);
            check(!Flag(Analyze(Write(two.Doc, Path.Combine(dir, "g-kaks.dwg")), Path.Combine(dir, "w-g")), "structured_export"),
                "E: two separate plates in the main view: the choice is left to the general cleaner and the operator");
            // teise kontrollija leiud (26.12): ava ei tohi vaikselt kaduda ja väljalõige ei tohi saada detailiks
            var joined = new BlockSheet(); joined.Plate(200, 4000, 0, 300, 6);
            var jb = joined.Block("Part", 100);
            joined.Line(jb, 0, 0, 300, 0); joined.Line(jb, 300, 0, 300, 100); joined.Line(jb, 300, 100, 0, 100); joined.Line(jb, 0, 100, 0, 0);
            foreach (double x in new[] { 40.0, 200.0 }) { joined.Line(jb, x, 30, x + 60, 30); joined.Line(jb, x + 60, 30, x + 60, 70); joined.Line(jb, x + 60, 70, x, 70); joined.Line(jb, x, 70, x, 30); }
            joined.Line(jb, 100, 50, 125, 55); joined.Line(jb, 125, 55, 150, 45); joined.Line(jb, 150, 45, 175, 55); joined.Line(jb, 175, 55, 200, 50);
            check(!Flag(Analyze(Write(joined.Doc, Path.Combine(dir, "k-uhendus.dwg")), Path.Combine(dir, "w-k")), "structured_export"),
                "E: two cutouts joined by a line of four pieces: not cleaned by the blocks (the cutouts must not vanish)");
            var gap = new BlockSheet(); gap.Plate(200, 4000, 0, 300, 6);
            var gb = gap.Block("Part", 100);
            gap.Line(gb, 0, 0, 300, 0); gap.Line(gb, 300, 0, 300, 100); gap.Line(gb, 300, 100, 0, 100); gap.Line(gb, 0, 100, 0, 0.05);
            gap.Line(gb, 40, 30, 120, 30); gap.Line(gb, 120, 30, 120, 70); gap.Line(gb, 120, 70, 40, 70); gap.Line(gb, 40, 70, 40, 30);
            var gapResult = Analyze(Write(gap.Doc, Path.Combine(dir, "l-pilu.dwg")), Path.Combine(dir, "w-l"));
            check(Flag(gapResult, "structured_failed") && !DrawingGeometryConfidence.IsPlainPartDrawing(gapResult), "E: a named-block export the blocks could not settle is not a plain part drawing for the general cleaner either (its views would go along as parts)");
            check(!Flag(gapResult, "structured_export") && Selected(gapResult).W > 250, $"E: a gap of 0.05 in the outline: not cleaned by the blocks, the cutout is not taken for the part ({Selected(gapResult).W:0.#})");
            // ploki definitsioon ilma paigutuseta (käsitsi puhastatud DXF) ei ole plokkidega eksport
            var cleaned = Build(d => { Rect(d, 0, 0, 100, 50); Hole(d, 50, 25, 5); }); cleaned.BlockRecords.Add(new BlockRecord("Part-7-1 - 100"));
            string cleanedPath = Path.Combine(dir, "m-puhastatud.dxf"); DxfWriter.Write(cleanedPath, cleaned, false, null, (_, _) => { });
            check(!StructuredExportReducer.IsNamedBlockExport(cleanedPath) && StructuredExportReducer.IsNamedBlockExport(dxfPath),
                "E: a DXF that only keeps the definition of a part block (no insert in model space) is not a named-block export; the real one is");
            // ahelmõõt: üks pikk mõõtjoon kolme abijoonega ja kahe arvuga ei anna mõõtkava tõendit
            var chain = Standard(innerLine: false); var cd = chain.Block("StraightDimension", 100);
            chain.Line(cd, 300, 60, 500, 60); chain.Line(cd, 300, 98, 300, 56); chain.Line(cd, 400, 98, 400, 56); chain.Line(cd, 500, 98, 500, 56);
            cd.Entities.Add(new TextEntity { Value = "50", InsertPoint = P(345, 61.2), Height = 2.4 }); cd.Entities.Add(new TextEntity { Value = "50", InsertPoint = P(445, 61.2), Height = 2.4 });
            var chainResult = Analyze(Write(chain.Doc, Path.Combine(dir, "n-ahel.dwg")), Path.Combine(dir, "w-n"));
            check(Flag(chainResult, "structured_export") && Number(chainResult, "dimension_scale_evidence") == 3 && chainResult.Scale != null && Near(chainResult.Scale.EffectiveScale, 1),
                $"A: a chain dimension (one long line, three extension lines, two numbers) is no scale evidence: the three plain dimensions still say x1 ({Number(chainResult, "dimension_scale_evidence")}, {chainResult.Scale?.EffectiveScale:0.###})");
            var assembly = new BlockSheet(); assembly.Plate(100, 0, 0, 150, 60); assembly.Plate(100, 40, 20, 30, 20); assembly.Plate(200, 4000, 0, 150, 6);
            check(!Flag(Analyze(Write(assembly.Doc, Path.Combine(dir, "g-koost.dwg")), Path.Combine(dir, "w-g2")), "structured_export"),
                "E: a second part block inside the outline of the first (an assembly view): not a cutout, not cleaned by the blocks");
            var twice = Standard(); twice.Bolt(100, 340, 150, 9);
            var twiceResult = Analyze(Write(twice.Doc, Path.Combine(dir, "j-topelt.dwg")), Path.Combine(dir, "w-j"));
            check(Flag(twiceResult, "structured_export") && Selected(twiceResult).Count == 4, $"A: the same opening drawn twice is one opening ({Selected(twiceResult).Count})");
            // joon, mis läbib ava: plokkide järgi ei ole selge, kumb on ava – ava ei tohi vaikselt kaduda
            var crossed = new BlockSheet(); crossed.Plate(200, 4000, 0, 150, 6);
            var cb = crossed.Block("Part", 100);
            crossed.Line(cb, 0, 0, 150, 0); crossed.Line(cb, 150, 0, 150, 30); crossed.Line(cb, 150, 30, 150, 60); crossed.Line(cb, 150, 60, 0, 60); crossed.Line(cb, 0, 60, 0, 30); crossed.Line(cb, 0, 30, 0, 0);
            crossed.Line(cb, 60, 20, 90, 20); crossed.Line(cb, 90, 20, 90, 30); crossed.Line(cb, 90, 30, 90, 40); crossed.Line(cb, 90, 40, 60, 40); crossed.Line(cb, 60, 40, 60, 30); crossed.Line(cb, 60, 30, 60, 20);
            crossed.Line(cb, 0, 30, 60, 30); crossed.Line(cb, 90, 30, 150, 30);
            var crossedResult = Analyze(Write(crossed.Doc, Path.Combine(dir, "i-labiv.dwg")), Path.Combine(dir, "w-i"));
            check(!Flag(crossedResult, "structured_export"), "E: a line inside the part that runs through a cutout: not cleaned by the blocks (the cutout must not vanish silently)");
            var foreign = Standard(); foreign.Block("Part", 100).Entities.Add(new LwPolyline { IsClosed = true, Vertices = { new LwPolyline.Vertex(new CSMath.XY(310, 110)), new LwPolyline.Vertex(new CSMath.XY(320, 110)), new LwPolyline.Vertex(new CSMath.XY(320, 120)) } });
            check(!Flag(Analyze(Write(foreign.Doc, Path.Combine(dir, "h-muu.dwg")), Path.Combine(dir, "w-h")), "structured_export"),
                "E: a part block with an object other than a line, an arc or a circle: not cleaned by the blocks");
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }
}
