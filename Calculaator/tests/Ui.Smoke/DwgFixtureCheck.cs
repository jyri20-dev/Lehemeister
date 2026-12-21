using System.Collections.ObjectModel;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.App.Wpf.Views;
using FinestSteelCalculator.Core.Models;

/// <summary>
/// 2.7.27: the check of a folder of drawings, for the real files of the customer (<c>CALCULAATOR_DWG_FIXTURES</c>) and for the synthetic folder of
/// the test. Every file must either reach its contours (and then be confirmed like in the batch cleaner) or be a refusal that is expected: the
/// caller lists the file names that may be refused (<c>CALCULAATOR_DWG_EXPECTED_REFUSALS</c> for the real folder) and the refusal must name its cause.
/// Any other refusal fails the check, and so does a folder without DWG files. The section does not stop at the first refused file (until 2.7.26
/// only an <see cref="IOException"/> about contours was caught, so the first <see cref="InvalidDataException"/> ended the section and the checks of
/// the remaining files never ran; the first 2.7.27 version let every refusal with a word like "DWG" or "DXF" pass, so a real file that regressed to
/// "DWG teisendus ei andnud geomeetriat" was still counted as checked).
/// </summary>
static class DwgFixtureCheck
{
    /// <summary>What a refusal may say: the cause is named, so the operator knows what to do.</summary>
    private static readonly string[] Causes = { "kontuur", "välispiir", "geomeetria", "lõikuvad", "DWG", "DXF", "mõõt", "liiga suur", "rikutud", "mälu", "tühi" };

    /// <summary>Messages that tell the operator nothing about the file: a conversion that lost the geometry, "Fail on tühi" (2.7.26's name for the R14 fault).</summary>
    private static readonly string[] Unhelpful = { "Fail on tühi", "ei andnud geomeetriat" };

    internal static bool IsDiagnostic(Exception ex)
        => ex is InvalidDataException or IOException or ArgumentException or InvalidOperationException or NotSupportedException
           && ex.Message.Length > 0 && Causes.Any(c => ex.Message.Contains(c, StringComparison.OrdinalIgnoreCase))
           && !Unhelpful.Any(u => ex.Message.Contains(u, StringComparison.OrdinalIgnoreCase));

    /// <summary>File names separated by commas or semicolons (<c>"a.dwg, b.dwg"</c>), compared without regard to letter case.</summary>
    internal static IReadOnlySet<string> ParseExpected(string? text)
        => new HashSet<string>((text ?? "").Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), StringComparer.OrdinalIgnoreCase);

    /// <summary>The expected refusals of the real-file folder: <c>CALCULAATOR_DWG_EXPECTED_REFUSALS</c>; none when it is not set.</summary>
    internal static IReadOnlySet<string> ExpectedFromEnvironment() => ParseExpected(Environment.GetEnvironmentVariable("CALCULAATOR_DWG_EXPECTED_REFUSALS"));

    /// <summary>The files of the real-file folder whose drawing has several similar views and must ask for a view choice: <c>CALCULAATOR_DWG_EXPECTED_VIEWCHOICE</c>;
    /// none when it is not set (then every file must have one clear main view).</summary>
    internal static IReadOnlySet<string> ExpectedViewChoiceFromEnvironment() => ParseExpected(Environment.GetEnvironmentVariable("CALCULAATOR_DWG_EXPECTED_VIEWCHOICE"));

    /// <summary>Opt-in picture of a window (CALCULAATOR_DWG_SCREENSHOT = folder): laid out and drawn into a PNG without being shown, so nothing reaches a screen.</summary>
    internal static void Screenshot(Window window, string name, double width = 1500, double height = 800)
    {
        string? folder = Environment.GetEnvironmentVariable("CALCULAATOR_DWG_SCREENSHOT");
        if (string.IsNullOrEmpty(folder) || window.Content is not FrameworkElement content) return;
        Directory.CreateDirectory(folder);
        var size = new Size(width, height);
        window.Width = width; window.Height = height;
        content.Measure(size); content.Arrange(new Rect(size)); content.UpdateLayout();
        foreach (var element in LogicalTreeHelper.GetChildren(content).OfType<FrameworkElement>().ToList()) element.ApplyTemplate();
        content.UpdateLayout();
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen()) context.DrawRectangle(window.Background ?? Brushes.White, null, new Rect(size));
        var bitmap = new RenderTargetBitmap((int)width, (int)height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual); bitmap.Render(content);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(Path.Combine(folder, name)); encoder.Save(stream);
    }

    /// <param name="expectedRefusals">File names that may be refused (with a named diagnostic); any other refused file fails the check. None = every file must be usable.</param>
    /// <param name="expectedViewChoice">File names whose drawing has several similar views and must wait for the operator's choice; every other file must have one clear main view
    /// (the rule of 08.10: only such files come out separately, the rest are as before). None = no file needs a choice.</param>
    public static void Run(Action<bool, string> check, string folder, string workDir, DrawingBatchPreparationWindow window, string screenshot = "batch-folder.png", IReadOnlySet<string>? expectedRefusals = null, IReadOnlySet<string>? expectedViewChoice = null)
    {
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var rows = (ObservableCollection<BatchDrawingRow>)typeof(DrawingBatchPreparationWindow).GetField("rows", flags)!.GetValue(window)!;
        var setReviewedAll = typeof(DrawingBatchPreparationWindow).GetMethod("SetReviewedAll", flags)!;
        var confirmedParts = typeof(DrawingBatchPreparationWindow).GetMethod("ConfirmedParts", flags)!;
        try { RunFiles(check, folder, workDir, window, rows, setReviewedAll, confirmedParts, expectedRefusals ?? ParseExpected(null), expectedViewChoice ?? ParseExpected(null)); }
        finally { Screenshot(window, screenshot); }
    }

    private static void RunFiles(Action<bool, string> check, string folder, string workDir, DrawingBatchPreparationWindow window, ObservableCollection<BatchDrawingRow> rows, MethodInfo setReviewedAll, MethodInfo confirmedParts, IReadOnlySet<string> expectedRefusals, IReadOnlySet<string> expectedViewChoice)
    {
        var files = Directory.GetFiles(folder, "*.dwg").OrderBy(f => f, StringComparer.Ordinal).ToList();
        if (files.Count == 0) check(false, $"real DWG: the folder has no *.dwg files, nothing was checked ({folder})");
        foreach (string file in files)
        {
            string name = Path.GetFileName(file);
            var request = new Dictionary<string, object> { ["input"] = file, ["layers"] = "", ["join_tolerance"] = .1 };
            try
            {
                var real = Task.Run(() => DrawingPreparationService.AnalyzeAsync(request, Path.Combine(workDir, "real-" + Path.GetFileNameWithoutExtension(file)), CancellationToken.None)).GetAwaiter().GetResult();
                check(real.Contours.Count > 0, $"real DWG: {name} has {real.Contours.Count} cleaned contours; " + real.Stats.GetValueOrDefault("dimension_scale_message"));
                if (Environment.GetEnvironmentVariable("CALCULAATOR_DWG_TRACE") == "1")
                    foreach (var c in real.Contours) Console.WriteLine($"CONTOUR {name} #{c.Id}: n={c.Points.Count} area={c.Area:0.##} box=({c.Points.Min(p => p.X):0.##},{c.Points.Min(p => p.Y):0.##}) {c.Points.Max(p => p.X) - c.Points.Min(p => p.X):0.##}x{c.Points.Max(p => p.Y) - c.Points.Min(p => p.Y):0.##}");
                var row = new BatchDrawingRow { FilePath = file };
                row.Apply(real);
                rows.Add(row);
                setReviewedAll.Invoke(window, new object[] { true });
                if (row.NeedsViewChoice)
                {
                    // several similar views: the file comes out separately, "tick all" leaves it and the operator chooses (here the view the program would have taken)
                    check(expectedViewChoice.Contains(name), $"real DWG: {name} has {real.ViewCandidates.Count} similar views and needs a view choice (it is listed as expected: {string.Join(" | ", real.ViewCandidates.Select(v => v.SizeText))} mm)");
                    check(!row.Reviewed && row.Level == BatchRowLevel.Choose && real.ViewCandidates.Count(v => v.Recommended) == 1, $"real DWG: {name} is blue and is left unticked by \"Märgi kõik kasutatavad\" ({row.Status})");
                    window.ApplyViewChoice(row, real.ViewCandidates.FindIndex(v => v.Recommended));
                    check(!row.NeedsViewChoice, $"real DWG: {name} after the operator's choice of view {real.ActiveView + 1}/{real.ViewCandidates.Count}: {row.SizeText} mm, ×{row.ScaleText}, row {(row.Reviewed ? "ticked" : "not ticked")}");
                }
                else check(!expectedViewChoice.Contains(name), $"real DWG: {name} has one clear main view and needs no view choice");
                if (row.RealWidth > 0)
                {
                    // a yellow row (weak scale evidence, several similar views) is not ticked by "tick all": the operator does it after looking
                    if (row.NeedsLook || row.SelectionGuessed) { check(!row.Reviewed, $"real DWG: {name} is yellow and is left unticked by \"Märgi kõik kasutatavad\" ({row.Status})"); row.Reviewed = true; }
                    var accepted = (List<(BatchDrawingRow Row, List<Part> Parts)>)confirmedParts.Invoke(window, null)!;
                    check(row.Reviewed && accepted.Any(x => x.Row == row && x.Parts.Count > 0), $"real DWG: {name} completes batch confirmation and part creation for calculation (scale ×{row.Scale:0.###}, {row.SizeText} mm)");
                    check(accepted.Single(x => x.Row == row).Parts.Count == 1 && (real.Stats.ContainsKey("frame_removed") || real.Stats.ContainsKey("selection_guess")), $"real DWG: {name} imports one principal part, no drawing sheet/title block/side view");
                }
                else
                    check(!row.Reviewed && row.Level == BatchRowLevel.Error, $"real DWG: {name} has no usable scale: the row is red and stays unticked until the operator enters one ({row.Status})");
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // Only a refusal that the caller listed passes, and it must say why. "Fail on tühi" for a file that is not empty is the R14 conversion
                // fault of 2.7.26; "ei andnud geomeetriat" is the conversion losing the geometry: neither is a diagnostic.
                if (expectedRefusals.Contains(name))
                    check(IsDiagnostic(ex), $"real DWG: {name} is refused with a named diagnostic (expected refusal): {ex.GetType().Name}: {ex.Message}");
                else
                    check(false, $"real DWG: {name} is refused but was not expected to be (list expected refusals in CALCULAATOR_DWG_EXPECTED_REFUSALS): {ex.GetType().Name}: {ex.Message}");
            }
        }
    }
}
