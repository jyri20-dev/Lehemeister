using System.IO;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Infrastructure.Services;

sealed class TimeAdjustmentExportSmoke : ISmokeSection
{
    public string Title => "material thickness time additions export";
    public void Run(SmokeContext ctx)
    {
        var export = typeof(NestingPdfExportService).GetMethod("Export")!;
        bool refreshSupported = export.GetParameters().Any(p => p.Name == "currentParts");
        ctx.Check(refreshSupported, "time additions PDF: can receive current calculation times");
        if (!refreshSupported) return;
        var stale = new Part { Id = "adjusted-part", Name = "Synthetic", WidthMm = 100, HeightMm = 50,
            ThicknessMm = 3, CutTimeMin = 1, MaterialKey = "synthetic" };
        var current = new Part { Id = stale.Id, Name = stale.Name, WidthMm = 100, HeightMm = 50,
            ThicknessMm = 3, Quantity = 2, CutTimeMin = 3.5, CutTimeStatus = "LTT", WeightKg = 1, MaterialKey = "synthetic" };
        var placed = new PlacedPart { Part = stale, X = 10, Y = 10 };
        PartPlacement.Apply(placed, 0, false, false);
        var sheets = new[] { new NestSheet { Width = 1000, Height = 500, RepeatCount = 2, PlacedParts = new() { placed } } };
        string path = Path.Combine(Path.GetTempPath(), "time-adjustment-export-" + Guid.NewGuid().ToString("N") + ".pdf");
        var drawn = new List<string>();
        var previousSink = NestingPdfExportService.DrawnTextSink;
        NestingPdfExportService.DrawnTextSink = drawn;
        try
        {
            object?[] parameters = export.GetParameters().Select(p => p.Name switch
            {
                "path" => (object)path, "sheets" => sheets, "client" => "Synthetic", "machine" => "Synthetic",
                "gapMm" => 5d, "marginMm" => 10d, "hideCutTime" => false, "currentParts" => new[] { current },
                _ => p.DefaultValue
            }).ToArray();
            export.Invoke(null, parameters);
            ctx.Check(File.Exists(path) && drawn.Any(t => t.StartsWith("Lõikeaeg kokku: 7 min")),
                "time additions PDF: two repeats use updated total 7 minutes in rendered report");
            ctx.Check(stale.CutTimeMin == 3.5 && stale.CutTimeStatus == "LTT"
                && sheets[0].RepeatCount == 2 && placed.X == 10 && placed.Y == 10 && stale.Quantity == 1,
                "time additions PDF: refreshes time/status while preserving layout and quantities");
            var job = MonitorSheetWriter.FromNest(sheets, new[] { current }, Array.Empty<MaterialConfig>(), null, null);
            ctx.Check(job.Parts.Single().CutTimeMin == 3.5 && job.Parts.Single().Quantity == 2,
                "time additions XLSX: current time and repeat quantity agree with PDF");
        }
        finally
        {
            NestingPdfExportService.DrawnTextSink = previousSink;
            if (File.Exists(path)) File.Delete(path);
        }
    }
}
