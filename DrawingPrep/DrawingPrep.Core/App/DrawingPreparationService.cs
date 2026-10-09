using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Services;

namespace FinestSteelCalculator.App.Wpf.Services;

public sealed class PreparedContour
{
    public int Id { get; set; }
    public int Parent { get; set; }
    public double Area { get; set; }
    public bool Selected { get; set; }
    public List<Point2D> Points { get; set; } = new();
}
public sealed class PreparedDrawing
{
    public string Input { get; set; } = "";
    public string Preview { get; set; } = "";
    public Dictionary<string, JsonElement> Stats { get; set; } = new();
    public List<PreparedContour> Contours { get; set; } = new();
    /// <summary>What the file itself says about scale and layout (dimensions, text positions); null for sources without it (PDF, images).</summary>
    [JsonIgnore] public DrawingHints? Hints { get; set; }
    /// <summary>Scale of the contours selected when the drawing was analysed (see <see cref="DrawingContourSelection.UpdateScale"/>).</summary>
    [JsonIgnore] public DwgScaleDecision? Scale { get; set; }
    /// <summary>Width and height of the paper frame that was removed, in drawing units.</summary>
    [JsonIgnore] public (double Width, double Height)? Sheet { get; set; }
    /// <summary>Ids of the contours recognised as the title block.</summary>
    [JsonIgnore] public HashSet<int> TitleBlocks { get; } = new();
    /// <summary>Several similar dimensioned views (at least two), in the reading order of the sheet; empty when the drawing has one clear main view.</summary>
    [JsonIgnore] public List<ViewCandidate> ViewCandidates { get; } = new();
    /// <summary>Index into <see cref="ViewCandidates"/> of the view whose contours are selected now; -1 when there are no candidates or the contours were chosen by hand.</summary>
    [JsonIgnore] public int ActiveView { get; set; } = -1;
    /// <summary>The operator chose the view (picker or single cleaner) or took over the contour selection: the program's guess no longer stands in for a decision.</summary>
    [JsonIgnore] public bool ViewChosenByOperator { get; set; }
    /// <summary>The drawing has several similar views and nobody has chosen between them yet: the file cannot be used as it is.</summary>
    [JsonIgnore] public bool ViewChoiceOpen => ViewCandidates.Count > 1 && !ViewChosenByOperator;
}

public static class DrawingPreparationService
{
    /// <summary>Everything runs on a pool thread, never on the caller's (the window's) thread: reading, conversion, contour
    /// work and the preview image can take seconds on a large drawing.</summary>
    public static Task<PreparedDrawing> AnalyzeAsync(Dictionary<string,object> request, string workspace, CancellationToken ct)
        => Task.Run(() => AnalyzeCoreAsync(request, workspace, ct), ct);

    private static async Task<PreparedDrawing> AnalyzeCoreAsync(Dictionary<string,object> request, string workspace, CancellationToken ct)
    {
        Directory.CreateDirectory(workspace);
        string source = Convert.ToString(request["input"]) ?? "";
        if(string.Equals(Path.GetExtension(source),".dwg",StringComparison.OrdinalIgnoreCase))
        {
            DwgConversion converted;
            try { converted=await DwgConversionService.ConvertAsync(source,Path.Combine(workspace,"dwg"),ct).ConfigureAwait(false); }
            catch(OperationCanceledException) { throw; }
            catch(InvalidDataException) { throw; }   // already says what is wrong (version, size, memory, lost geometry)
            catch(Exception ex) { throw new InvalidDataException(DwgConversionService.FailureMessage(ex,source),ex); }   // short Estonian reason in the row; the exception stays as InnerException for the log
            var convertedRequest=new Dictionary<string,object>(request) { ["input"]=converted.DxfPath };
            if(converted.Hints!=null)convertedRequest["hints"]=converted.Hints;
            var prepared=await AnalyzeCoreAsync(convertedRequest,workspace,ct).ConfigureAwait(false);
            prepared.Input=source;
            var warnings=new List<string> { "DWG teisendati kohalikult DXF-iks. Kontrolli kontuure ja mõõtkava; originaali ei muudetud." };
            warnings.AddRange(converted.Warnings);
            if(prepared.Stats.TryGetValue("warnings",out var existing)&&existing.ValueKind==JsonValueKind.Array)
                warnings.AddRange(existing.EnumerateArray().Select(w=>w.GetString()??""));
            prepared.Stats["warnings"]=JsonSerializer.SerializeToElement(warnings);
            prepared.Stats["converted_from"]=JsonSerializer.SerializeToElement("dwg");
            prepared.Stats["dwg_version"]=JsonSerializer.SerializeToElement(converted.Version);
            return prepared;
        }
        // The built-in DXF reader handles closed CUT geometry without a Python installation.
        // Keep the optional worker for an explicit layer override and for PDF/raster input.
        if (string.Equals(Path.GetExtension(source), ".dxf", StringComparison.OrdinalIgnoreCase)
            && string.IsNullOrWhiteSpace(Convert.ToString(request.GetValueOrDefault("layers"))))
        {
            double joinTolerance = request.GetValueOrDefault("join_tolerance") is double join ? join : 0;
            try { return await AnalyzeDxfAsync(source, joinTolerance, workspace, request.GetValueOrDefault("hints") as DrawingHints, ct).ConfigureAwait(false); }
            catch (OutlineNotClosedException ex) when (FindPython() != null)
            {
                // The outline stays open for the built-in reader; the installed worker stitches it its own way.
                var prepared = await AnalyzeWithWorkerAsync(request, workspace, ct).ConfigureAwait(false);
                var warnings = new List<string> { "Sisseehitatud DXF-lugeja: " + ex.Reason + " Kasutati Pythoni impordimootorit; kontrolli kontuure eelvaates." };
                if (prepared.Stats.TryGetValue("warnings", out var existing) && existing.ValueKind == JsonValueKind.Array)
                    warnings.AddRange(existing.EnumerateArray().Select(w => w.GetString() ?? ""));
                prepared.Stats["warnings"] = JsonSerializer.SerializeToElement(warnings);
                return prepared;
            }
        }
        return await AnalyzeWithWorkerAsync(request, workspace, ct).ConfigureAwait(false);
    }

    // Korrastaja (DrawingPrep M2): Calculaatori impordimootorit ei kasutata.
    private static string? FindPython() => null;

    private static async Task<PreparedDrawing> AnalyzeWithWorkerAsync(Dictionary<string,object> request, string workspace, CancellationToken ct)
        => throw new NotSupportedException("Seda joonist ei saa korrastaja sisseehitatud lugejaga analüüsida (PDF, pilt või käsitsi valitud kiht vajaks Calculaatori impordimootorit).");

    /// <summary>The built-in reader found no closed outline (NO_CLOSED_CONTOUR / INCOMPLETE_GEOMETRY): the one case
    /// where the Python worker, stitching with its own rules, may still find the contours.</summary>
    private sealed class OutlineNotClosedException(string message, string reason) : IOException(message)
    {
        public string Reason { get; } = reason;
    }

    private static async Task<PreparedDrawing> AnalyzeDxfAsync(string source, double joinToleranceMm, string workspace, DrawingHints? hints, CancellationToken ct)
    {
        // Drawing units are read as millimetres and count as confirmed: the cleaner has no units dialog. The user
        // confirms the real width of the selected contours instead (as on the Python path), so a unitless or inch
        // file must reach its contours instead of stopping at UNITS_UNCONFIRMED. The join field replaces the 0.25 mm default.
        // Sisseehitatud tee ei tohi olla rangem kui senine 0,25 mm vaikeväärtus (UI välja vaikeväärtus 0,1 on Pythoni tee jaoks).
        var options = new DxfImportOptions(1.0, joinToleranceMm > 0 ? Math.Max(joinToleranceMm, 0.25) : null);
        var result = await new DxfImportService().ParseAsync(source, options, ct).ConfigureAwait(false);
        var blockingDiagnostics = result.Diagnostics.Where(d => d.Severity == ImportSeverity.Blocking).ToList();
        // Open lines outside the contours (INCOMPLETE_GEOMETRY) and closed contours that cross each other (CONTOURS_CROSS: the title block
        // against its own cells, a symbol on the view) do not stop the cleaner while closed contour candidates exist: it chooses the contours
        // itself, and DrawingContours.MakeParts validates what was chosen. Crossing contours need the frame logic to make that choice (below).
        bool useCandidates = result.IsBlocked && result.ClosedContourCandidates.Count > 0
            && blockingDiagnostics.All(d => d.Code is "INCOMPLETE_GEOMETRY" or "CONTOURS_CROSS");
        bool crossing = blockingDiagnostics.Any(d => d.Code == "CONTOURS_CROSS");
        bool openRemoved = blockingDiagnostics.Any(d => d.Code == "INCOMPLETE_GEOMETRY");
        string BlockedMessage() => "DXF-i kontuure ei saa ohutult kasutada: " + string.Join("; ", blockingDiagnostics.Select(d => d.Message));
        if (result.IsBlocked && !useCandidates)
        {
            string reason = string.Join("; ", blockingDiagnostics.Select(d => d.Message));
            string message = BlockedMessage();
            if (blockingDiagnostics.Any(d => d.Code is "NO_CLOSED_CONTOUR" or "INCOMPLETE_GEOMETRY"))
                throw new OutlineNotClosedException(message + " Kontrolli kontuure korrastaja kontuuride parandajas.", reason);
            throw new InvalidDataException(message);
        }
        var outlines = (useCandidates ? result.ClosedContourCandidates : result.Part.Outlines).Where(ring => ring.Count >= 3).ToList();
        if (outlines.Count == 0)
            throw new InvalidDataException("DXF-ist ei leitud suletud lõikekontuure. Kontrolli lõikekihte või vali puhastajas vajalik DXF-kiht käsitsi.");
        // Scale is confirmed here by the real width, so the importer's "units confirmed as mm" note would mislead.
        var warnings = result.Diagnostics.Where(d => d.Code != "UNITS_CONFIRMED" && !(useCandidates && d.Code is "INCOMPLETE_GEOMETRY" or "CONTOURS_CROSS")).Select(d => d.Message).ToList();
        if(crossing)warnings.Insert(0,"Lehe raami või kirjanurga kontuurid lõikuvad omavahel; puhastaja valib kontuurid ise ja kontrollib valitud kontuure eraldi. Kontrolli valikut eelvaates.");
        if(openRemoved)warnings.Insert(0,"Puhastaja eemaldas lahtised jooned ja säilitas tegelikud suletud kontuurid. Kontrolli, et puudu ei oleks detaili osa; üleliigsed vaated/raamid eemalda eelvaates.");
        int insUnits = result.Units?.InsUnits ?? DxfUnitsDecision.Millimetres;
        bool unitsKnown = insUnits == DxfUnitsDecision.Millimetres;
        if (insUnits == 1)
            warnings.Insert(0, FormattableString.Invariant($"DXF on tollides ($INSUNITS = 1): kontuurid loeti joonisühikutes, millimeetrites ×25,4 (laius {result.Part.WidthMm * 25.4:0.##} mm). Sisesta valitud kontuuride tegelik laius mm."));
        else if (!unitsKnown)
            warnings.Insert(0, (insUnits == 0 ? "DXF on ühikuta ($INSUNITS puudub)" : $"DXF-i ühik ei ole millimeeter ($INSUNITS = {insUnits}, {result.Units?.DeclaredUnit})")
                + ": kontuurid loeti joonisühikutes. Sisesta valitud kontuuride tegelik laius mm.");
        // The cleaner's "Originaali eelvaade" tab shows this file; the Python worker writes the same source.png.
        string preview = Path.Combine(workspace, "source.png");
        if (RenderPreview(outlines, preview) is Exception renderError)
        {
            preview = "";
            warnings.Add("DXF originaali pildieelvaadet ei saanud luua (" + renderError.Message + "); kontuurid on allpool kontrollitavad.");
        }
        var stats = new Dictionary<string, JsonElement>
        {
            ["source"] = JsonSerializer.SerializeToElement("dxf-native"),
            ["units_known"] = JsonSerializer.SerializeToElement(unitsKnown),
            ["ins_units"] = JsonSerializer.SerializeToElement(insUnits),
            ["candidate_contours"] = JsonSerializer.SerializeToElement(outlines.Count),
            ["warnings"] = JsonSerializer.SerializeToElement(warnings.ToArray())
        };
        // What the file itself says (dimensions, texts, mass note): from the DWG when this file came from one, otherwise read from the DXF text.
        hints ??= DxfDimensionScaleService.Collect(source, ct);
        if (hints == null)
        {
            // Binary or unreadable DXF: the numeric dimension overrides of the older analysis are all there is.
            var dimensionScale = DxfDimensionScaleService.Analyze(source, ct);
            stats["dimension_scale"] = JsonSerializer.SerializeToElement(dimensionScale.SuggestedScale);
            stats["dimension_scale_conflict"] = JsonSerializer.SerializeToElement(dimensionScale.Conflict);
            stats["dimension_scale_message"] = JsonSerializer.SerializeToElement(dimensionScale.Message);
        }
        var drawing = new PreparedDrawing
        {
            Input = source,
            Preview = preview,
            Stats = stats,
            Hints = hints,
            Contours = outlines.Select((ring, index) => new PreparedContour
            {
                Id = index,
                Parent = -1,
                Area = Math.Abs(NestGeometry.Area(ring)),
                Selected = true,
                Points = ring.ToList()
            }).ToList()
        };
        bool framed = DrawingContourSelection.Apply(drawing);
        if (crossing && !framed)
            throw new InvalidDataException(BlockedMessage());
        if (drawing.Stats.TryGetValue("main_view_warning", out var viewWarning))
        {
            warnings.Insert(0, viewWarning.GetString() ?? "");
            drawing.Stats["warnings"] = JsonSerializer.SerializeToElement(warnings.ToArray());
        }
        DrawingContourSelection.UpdateScale(drawing);
        return drawing;
    }

    /// <summary>Korrastaja (DrawingPrep M1): WPF-i pildieelvaadet ei looda; korrastajal on oma eelvaade. null = viga pole, hoiatust ei lisata.</summary>
    private static Exception? RenderPreview(IReadOnlyList<List<Point2D>> outlines, string path) => null;
}
