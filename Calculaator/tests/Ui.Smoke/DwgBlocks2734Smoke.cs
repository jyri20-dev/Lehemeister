using System.Collections.ObjectModel;
using System.IO;
using System.Reflection;
using System.Windows.Controls;
using FinestSteelCalculator.App.Wpf;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.App.Wpf.Views;
using static DwgScaleFixtures;
using static DwgBlockFixtures;

/// <summary>
/// 2.7.34 (Jüri 26.12.2026: „proovisin laadida calculaatorisse jooniseid see peaks automaatselt need puhastama aga ta ei teinud seda“): konstruktsiooniprogrammi
/// eksport (iga objekt omas nimelises plokis) andis hulgipuhastajas rea „VAJAB KONTUURIDE VALIKUT“ ja avas käsitsi ülevaatuse. Nüüd on selline rida roheline,
/// ülevaatust ei pakuta, „Märgi kõik kasutatavad“ võtab selle kaasa ja lahtris on kirjas, mis detaili seest välja jäi. Ainult väljamõeldud joonised.
/// </summary>
sealed class DwgBlocks2734Smoke : ISmokeSection
{
    public string Title => "DWG cleaner 2734: a drawing of named blocks is a green row that needs no manual review";

    const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;

    static PreparedDrawing Analyze(string path, string work, string? language = null)
    {
        var request = new Dictionary<string, object> { ["input"] = path, ["layers"] = "", ["join_tolerance"] = .1, ["tolerance"] = .05 };
        return Task.Run(() => DrawingPreparationService.AnalyzeAsync(request, work, CancellationToken.None, language)).GetAwaiter().GetResult();
    }

    public void Run(SmokeContext ctx)
    {
        var check = ctx.Check;
        string dir = Path.Combine(Path.GetTempPath(), $"fscc-dwg2734-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        var oldChild = DwgConversionService.ChildExecutable;
        try
        {
            DwgConversionService.ChildExecutable = null;
            string path = Write(Standard(innerLine: false, hidden: false).Doc, Path.Combine(dir, "plokid.dwg"));
            var row = new BatchDrawingRow { FilePath = path };
            row.Apply(Analyze(path, Path.Combine(dir, "w-a")));
            check(row.Level == BatchRowLevel.Ok && !row.NeedsContourChoice && !row.NeedsLook && !row.ScaleBlocked && !row.SelectionGuessed && !row.GeometryAttention && !row.Status.Contains("KONTROLLI"),
                $"a DWG of named blocks is a green row: no contour choice, no look at the scale, no orange ({row.Level}: {row.Status})");
            check(Math.Abs(row.RealWidth - 200) < .01 && row.Status.Contains("Mõõtkava ×1 (3 mõõtu)"),
                $"the row shows the real width 200 and the scale from three dimensions ({row.RealWidth:0.#}: {row.Status})");
            check(row.Detail.Contains("Detail võeti joonise nimelistest plokkidest") && row.Detail.Contains("Välismõõt 200 × 80 mm on joonise mõõtude seas olemas."),
                $"the tooltip of the row says where the part came from and that the overall size is dimensioned ({row.Detail})");

            var window = new DrawingBatchPreparationWindow();
            try
            {
                bool guidance = (bool)typeof(DrawingBatchPreparationWindow).GetMethod("WantsGuidance", Flags)!.Invoke(window, new object[] { row })!;
                check(!guidance, "the review window is not offered for such a row");
                var list = (ObservableCollection<BatchDrawingRow>)typeof(DrawingBatchPreparationWindow).GetField("rows", Flags)!.GetValue(window)!;
                list.Add(row);
                typeof(DrawingBatchPreparationWindow).GetMethod("SetReviewedAll", Flags)!.Invoke(window, new object[] { true });
                check(row.Reviewed, "\"Märgi kõik kasutatavad\" ticks the row (" + ((TextBlock)typeof(DrawingBatchPreparationWindow).GetField("status", Flags)!.GetValue(window)!).Text + ")");
            }
            finally { window.Close(); }

            // a line inside the part (an edge or a bend line) was left out: yellow, the operator looks and ticks; no review window by itself, "tick all" leaves it
            string bentPath = Write(Standard().Doc, Path.Combine(dir, "sisejoon.dwg"));
            var bent = new BatchDrawingRow { FilePath = bentPath };
            bent.Apply(Analyze(bentPath, Path.Combine(dir, "w-bent")));
            var second = new DrawingBatchPreparationWindow();
            try
            {
                bool guidance = (bool)typeof(DrawingBatchPreparationWindow).GetMethod("WantsGuidance", Flags)!.Invoke(second, new object[] { bent })!;
                var list = (ObservableCollection<BatchDrawingRow>)typeof(DrawingBatchPreparationWindow).GetField("rows", Flags)!.GetValue(second)!;
                list.Add(bent);
                typeof(DrawingBatchPreparationWindow).GetMethod("SetReviewedAll", Flags)!.Invoke(second, new object[] { true });
                check(bent.Level == BatchRowLevel.Warn && bent.NeedsLook && !guidance && !bent.Reviewed && bent.Status.Contains("KONTROLLI: detaili sees olevad jooned (1 tk: serv või paindejoon) jäid lõikekontuurist välja"),
                    $"a part with a line left out inside it is yellow and asks for a look: no review window by itself, \"tick all\" leaves it ({bent.Level}, guidance {guidance}, ticked {bent.Reviewed}: {bent.Status})");
                bent.Reviewed = true;
                check(bent.Reviewed, "the operator can tick such a row");
            }
            finally { second.Close(); }

            var en = BatchDrawingRow.Compute(Analyze(bentPath, Path.Combine(dir, "w-en"), "en"), "en");
            check(en.Level == BatchRowLevel.Warn && en.Status.Contains("CHECK: the lines inside the part (1: an edge or a bend line) were left out of the cut contour") && !System.Text.RegularExpressions.Regex.IsMatch(en.Status + en.Detail.Replace("sisejoon.dwg", ""), "[õäöüÕÄÖÜšž]"),
                $"in English the row and its tooltip are in English ({en.Status} || {en.Detail})");
        }
        finally
        {
            DwgConversionService.ChildExecutable = oldChild;
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
