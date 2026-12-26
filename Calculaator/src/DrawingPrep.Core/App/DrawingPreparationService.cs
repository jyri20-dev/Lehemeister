using System.Diagnostics;
using System.Globalization;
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
    public List<string> SourceObjectIds { get; set; } = new();
}
public sealed class PreparedDrawing
{
    [JsonIgnore] public SourceDrawing? Source { get; set; }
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
    /// <param name="language">The language of the texts of the result (<see cref="DwgTexts"/>: warnings, reasons, errors); null = the language of the interface at the moment of the call.</param>
    public static Task<PreparedDrawing> AnalyzeAsync(Dictionary<string,object> request, string workspace, CancellationToken ct, string? language = null)
    {
        language ??= DwgTexts.Language;
        return Task.Run(async () =>
        {
            var drawing=await AnalyzeCoreAsync(request,workspace,ct,language).ConfigureAwait(false);
            string input=Convert.ToString(request.GetValueOrDefault("input"))??"";
            if(drawing.Source==null&&!drawing.Stats.ContainsKey("source_unavailable")&&(Path.GetExtension(input).Equals(".dwg",StringComparison.OrdinalIgnoreCase)||Path.GetExtension(input).Equals(".dxf",StringComparison.OrdinalIgnoreCase)))
            {
                try { drawing.Source=await ReadSourceAsync(input,workspace,ct,language).ConfigureAwait(false); }
                catch(OperationCanceledException){throw;}
                catch(Exception ex) when(ex is IOException or ArgumentException or InvalidOperationException)
                { AddSourceWarning(drawing,ex,language); }
            }
            return drawing;
        }, ct);
    }

    private static async Task<PreparedDrawing> AnalyzeCoreAsync(Dictionary<string,object> request, string workspace, CancellationToken ct, string? language)
    {
        Directory.CreateDirectory(workspace);
        string source = Convert.ToString(request["input"]) ?? "";
        if(string.Equals(Path.GetExtension(source),".dwg",StringComparison.OrdinalIgnoreCase))
        {
            DwgConversion converted;
            try { converted=await DwgConversionService.ConvertAsync(source,Path.Combine(workspace,"dwg"),ct,language).ConfigureAwait(false); }
            catch(OperationCanceledException) { throw; }
            catch(InvalidDataException) { throw; }   // already says what is wrong (version, size, memory, lost geometry)
            catch(Exception ex) { throw new InvalidDataException(DwgConversionService.FailureMessage(ex,source,language),ex); }   // short reason in the language of the row; the exception stays as InnerException for the log
            var convertedRequest=new Dictionary<string,object>(request) { ["input"]=converted.DxfPath };
            if(converted.Hints!=null)convertedRequest["hints"]=converted.Hints;
            var prepared=await AnalyzeCoreAsync(convertedRequest,workspace,ct,language).ConfigureAwait(false);
            prepared.Input=source;
            if (prepared.Source != null) prepared.Source = SourceFromConversion(prepared.Source, source, converted);
            // 2.7.34: plokkide järgi võetud detaili mõõtkava tõend on plokkide mõõdud, mitte DWG (olematud) mõõduobjektid – ka siis, kui kasutaja valikut muudab.
            if (prepared.Source != null && prepared.Hints != null && prepared.Stats.ContainsKey("structured_export")) prepared.Source = prepared.Source with { Hints = prepared.Hints };
            var warnings=new List<string> { DwgTexts.T(DwgTexts.DwgConverted,language) };
            warnings.AddRange(converted.Warnings);
            if(prepared.Stats.TryGetValue("warnings",out var existing)&&existing.ValueKind==JsonValueKind.Array)
                warnings.AddRange(existing.EnumerateArray().Select(w=>w.GetString()??""));
            prepared.Stats["warnings"]=JsonSerializer.SerializeToElement(warnings);
            prepared.Stats["converted_from"]=JsonSerializer.SerializeToElement("dwg");
            prepared.Stats["dwg_version"]=JsonSerializer.SerializeToElement(converted.Version);
            // 2.7.31 (Jüri 21.10, vastused 16–18): what makes the row orange - 3D or region objects left out, proxy objects or tables skipped, no paper frame found
            int threeD=converted.SkippedSolids+(prepared.Stats.TryGetValue("three_d_objects",out var planar)&&planar.ValueKind==JsonValueKind.Number?planar.GetInt32():0);
            prepared.Stats["three_d_objects"]=JsonSerializer.SerializeToElement(threeD);
            prepared.Stats["skipped_entities"]=JsonSerializer.SerializeToElement(converted.SkippedEntities);
            if(prepared.Stats.TryGetValue("frame_found",out var frame)&&frame.ValueKind==JsonValueKind.False&&!prepared.Stats.ContainsKey("structured_export"))prepared.Stats["no_frame"]=JsonSerializer.SerializeToElement(true);
            return prepared;
        }
        // The built-in DXF reader handles closed CUT geometry without a Python installation.
        // Keep the optional worker for an explicit layer override and for PDF/raster input.
        if (string.Equals(Path.GetExtension(source), ".dxf", StringComparison.OrdinalIgnoreCase)
            && string.IsNullOrWhiteSpace(Convert.ToString(request.GetValueOrDefault("layers"))))
        {
            double joinTolerance = request.GetValueOrDefault("join_tolerance") is double join ? join : 0;
            // 2.7.34: konstruktsiooniprogrammi eksport (nimelised plokid) – detail võetakse plokkide järgi; kui see ei õnnestu, kehtib senine tee.
            if (StructuredExportReducer.TryReduce(source, Path.Combine(workspace, "plokid")) is { } structured)
            {
                try
                {
                    var reduced = await AnalyzeDxfAsync(structured.DxfPath, joinTolerance, workspace, StructuredExportReducer.HintsOf(structured, request.GetValueOrDefault("hints") as DrawingHints ?? DxfDimensionScaleService.Collect(source, ct), "dxf"), ct, language).ConfigureAwait(false);
                    if (reduced.Contours.Count(c => c.Selected) == structured.Holes + 1 && !reduced.Stats.ContainsKey("geometry_review_required") && !reduced.Stats.ContainsKey("selection_guess"))
                    {
                        reduced.Input = source;
                        StructuredExportReducer.Annotate(reduced, structured, language);
                        return reduced;
                    }
                    DrawingPrepLog.Log("Puhastaja", "Plokkide järgi puhastatud joonis ei andnud ühest tulemust: kasutan üldist puhastajat.");
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) when (ex is InvalidDataException or IOException or InvalidOperationException)
                {
                    DrawingPrepLog.Log("Puhastaja", "Plokkide järgi puhastatud joonist ei saanud analüüsida: " + ex.Message);
                }
            }
            try
            {
                var general = await AnalyzeDxfAsync(source, joinTolerance, workspace, request.GetValueOrDefault("hints") as DrawingHints, ct, language).ConfigureAwait(false);
                // Plokkidega eksport, millest plokkide järgi detaili ei saadud (pilu kontuuris, mitu detailiplokki, ebaselge kuju): üldise lugeja tulemus
                // ei ole „puhas detailijoonis“ – failis on vaated ja need läheksid muidu detailidena kaasa. Kasutaja vaatab üle.
                if (StructuredExportReducer.IsNamedBlockExport(source)) general.Stats["structured_failed"] = JsonSerializer.SerializeToElement(true);
                return general;
            }
            catch (OutlineNotClosedException ex) when (FindPython() != null)
            {
                // The outline stays open for the built-in reader; the installed worker stitches it its own way.
                var prepared = await AnalyzeWithWorkerAsync(request, workspace, ct, language).ConfigureAwait(false);
                var warnings = new List<string> { DwgTexts.Fmt(DwgTexts.BuiltInReaderPython, language, ex.Reason) };
                if (prepared.Stats.TryGetValue("warnings", out var existing) && existing.ValueKind == JsonValueKind.Array)
                    warnings.AddRange(existing.EnumerateArray().Select(w => w.GetString() ?? ""));
                prepared.Stats["warnings"] = JsonSerializer.SerializeToElement(warnings);
                return prepared;
            }
        }
        return await AnalyzeWithWorkerAsync(request, workspace, ct, language).ConfigureAwait(false);
    }

    private static void AddSourceWarning(PreparedDrawing drawing,Exception exception,string? language)
    {
        var warnings=drawing.Stats.TryGetValue("warnings",out var existing)&&existing.ValueKind==JsonValueKind.Array
            ?existing.EnumerateArray().Select(w=>w.GetString()??"").ToList():new List<string>();
        drawing.Stats["source_unavailable"]=JsonSerializer.SerializeToElement(true);
        warnings.Add((language=="en"?"Original-object selection is unavailable for this drawing: ":"Algobjektide valik ei ole selle joonise jaoks saadaval: ")+exception.Message);
        drawing.Stats["warnings"]=JsonSerializer.SerializeToElement(warnings);
    }
    /// <summary>Read original objects even when no usable closed contour can be assembled. The DWG host keeps its existing converter limits.</summary>
    public static async Task<SourceDrawing> ReadSourceAsync(string input, string workspace, CancellationToken ct, string? language = null)
    {
        ct.ThrowIfCancellationRequested();
        if(string.Equals(Path.GetExtension(input),".dwg",StringComparison.OrdinalIgnoreCase))
        {
            var converted=await DwgConversionService.ConvertAsync(input,Path.Combine(workspace,"source-dwg"),ct,language).ConfigureAwait(false);
            var source=await DxfImportService.ReadSourceAsync(converted.DxfPath,new DxfImportOptions(1),ct).ConfigureAwait(false);
            return SourceFromConversion(source,input,converted);
        }
        if(!string.Equals(Path.GetExtension(input),".dxf",StringComparison.OrdinalIgnoreCase))
            throw new NotSupportedException(language=="en"?"Source object selection is supported for DWG and DXF drawings.":"Algobjektide valik toetab DWG- ja DXF-jooniseid.");
        return await DxfImportService.ReadSourceAsync(input,new DxfImportOptions(1),ct).ConfigureAwait(false);
    }

    private static SourceDrawing SourceFromConversion(SourceDrawing source,string original,DwgConversion conversion)
    {
        using var stream=DrawingFileAccess.OpenRead(original);
        string hash=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream));
        var objects=source.Objects.ToList();
        var notes=source.Diagnostics.ToList();
        var hints=conversion.Hints??source.Hints;
        if(hints!=null)
        {
            int ordinal=0;
            foreach(var dimension in hints.Dimensions)
            {
                if(objects.Any(o=>o.Kind=="DIMENSION"&&o.Points.Any(p=>Math.Abs(p.X-dimension.Ax)<1e-6&&Math.Abs(p.Y-dimension.Ay)<1e-6)))continue;
                objects.Add(new SourceObject {Id="dwg-hint-dimension:"+(ordinal++),Kind="DIMENSION",Layer="(mõõduviide)",
                    Points=Array.AsReadOnly(new[]{new Point2D(dimension.Ax,dimension.Ay),new Point2D(dimension.Bx,dimension.By)}),
                    ReferenceText=double.IsFinite(dimension.Shown)?dimension.Shown.ToString("0.###",CultureInfo.InvariantCulture):"",
                    IsVisible=true,GeometrySupported=false,DefaultRole=DrawingObjectRole.Exclude,SuggestedRole=DrawingObjectRole.Exclude});
            }
            foreach(var anchor in hints.TextAnchors)
            {
                if(objects.Any(o=>(o.Kind is "TEXT" or "MTEXT" or "ATTRIB")&&o.Points.Any(p=>Math.Abs(p.X-anchor.X)<1e-6&&Math.Abs(p.Y-anchor.Y)<1e-6)))continue;
                objects.Add(new SourceObject {Id="dwg-hint-text:"+(ordinal++),Kind="TEXT",Layer="(tekstiviide)",Points=Array.AsReadOnly(new[]{anchor}),
                    IsVisible=true,GeometrySupported=false,DefaultRole=DrawingObjectRole.Exclude,SuggestedRole=DrawingObjectRole.Exclude});
            }
        }
        if(conversion.Repair=="koopia"||!conversion.DimensionsReliable)
            notes.Add(new(ImportSeverity.Warning,"SOURCE_CONVERSION_FIDELITY","DWG teisendamisel taastati mõõduviiteid; nende CAD-värv ja päritolu ei ole teada. Viiteid ei saa värvireegliga lõikeks kinnitada.","DWG conversion restored dimension references; their CAD color and provenance are unknown. A color rule cannot confirm these references as cut geometry."));
        return source with {SourcePath=original,ContentHash=hash,IsConverted=true,Hints=hints,Objects=objects.AsReadOnly(),Diagnostics=notes.AsReadOnly()};
    }
    // ── Hooks (E4, 2.7.30). The library has no WPF and no Python engine of its own; the host plugs them in. Null = the feature is off. ──

    /// <summary>The Python import engine of the host (Calculaator: <c>python.exe</c> of Setup-Import.cmd and <c>ImportTools\worker.py</c>): <see cref="Find"/> gives python.exe or null when the engine is not
    /// installed, <see cref="Analyze"/> runs the worker for a request (PDF, picture, a layer chosen by hand, an outline the built-in reader could not close).</summary>
    public sealed record PythonFallbackHook(Func<string?> Find, Func<Dictionary<string, object>, string, CancellationToken, string?, Task<PreparedDrawing>> Analyze);

    /// <summary>The host's Python fallback; null = there is none: PDF, pictures and a layer chosen by hand are refused with a clear message, an open outline is not sent to Python and the message
    /// does not advise installing the import engine (it ends with <see cref="OpenOutlineAdvice"/> instead).</summary>
    public static PythonFallbackHook? PythonFallback { get; set; }

    /// <summary>The advice that ends the message "no closed outline" when there is no <see cref="PythonFallback"/> (an Estonian sentence, translated by <see cref="DwgTexts.Translator"/> when the host has a translation;
    /// the cleaner: "Kontrolli kontuure korrastaja kontuuride parandajas."); null = no advice.</summary>
    public static string? OpenOutlineAdvice { get; set; }

    /// <summary>Draws the outlines (outer contours and holes) into a PNG at the path given; returns the failure instead of throwing (a missing preview must not block the contours), null when it worked.
    /// The host draws (Calculaator: WPF on a short STA thread, <c>DrawingPreview.Render</c>). Null = no preview is made, <c>Preview</c> of the result is empty and no warning is added.</summary>
    public static Func<IReadOnlyList<List<Point2D>>, string, Exception?>? PreviewRenderer { get; set; }

    /// <summary>python.exe of the host's import engine, or null when there is none or it is not installed.</summary>
    private static string? FindPython()
    {
        try { return PythonFallback?.Find(); }
        catch (Exception) { return null; }
    }

    private static Task<PreparedDrawing> AnalyzeWithWorkerAsync(Dictionary<string,object> request, string workspace, CancellationToken ct, string? language)
    {
        var fallback = PythonFallback;
        if (fallback == null) throw new NotSupportedException(DwgTexts.T(DwgTexts.NoImportEngine, language));
        return fallback.Analyze(request, workspace, ct, language);
    }

    /// <summary>The built-in reader found no closed outline (NO_CLOSED_CONTOUR / INCOMPLETE_GEOMETRY): the one case
    /// where the Python worker, stitching with its own rules, may still find the contours.</summary>
    private sealed class OutlineNotClosedException(string message, string reason) : IOException(message)
    {
        public string Reason { get; } = reason;
    }

    private static async Task<PreparedDrawing> AnalyzeDxfAsync(string source, double joinToleranceMm, string workspace, DrawingHints? hints, CancellationToken ct, string? language)
    {
        // Drawing units are read as millimetres and count as confirmed: the cleaner has no units dialog. The user
        // confirms the real width of the selected contours instead (as on the Python path), so a unitless or inch
        // file must reach its contours instead of stopping at UNITS_UNCONFIRMED. The join field replaces the 0.25 mm default.
        // Sisseehitatud tee ei tohi olla rangem kui senine 0,25 mm vaikeväärtus (UI välja vaikeväärtus 0,1 on Pythoni tee jaoks).
        var options = new DxfImportOptions(1.0, joinToleranceMm > 0 ? Math.Max(joinToleranceMm, 0.25) : null);
        var result = await new DxfImportService().ParseAsync(source, options, ct).ConfigureAwait(false);
        var blockingDiagnostics = result.Diagnostics.Where(d => d.Severity == ImportSeverity.Blocking).ToList();
        // 2.7.31 (Jüri 21.10, vastus 16): objects outside the XY plane (3D) no longer refuse the file. The 2D contours of the rest are taken, and the row is orange: the operator checks them.
        var nonPlanar = blockingDiagnostics.FirstOrDefault(d => d.Code == "NON_PLANAR");
        int threeD = nonPlanar != null && int.TryParse(System.Text.RegularExpressions.Regex.Match(nonPlanar.Message, @"^\d+").Value, NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? Math.Max(n, 1) : nonPlanar != null ? 1 : 0;
        blockingDiagnostics.RemoveAll(d => d.Code == "NON_PLANAR");
        bool blocked = blockingDiagnostics.Count > 0;
        // Open lines outside the contours (INCOMPLETE_GEOMETRY) and closed contours that cross each other (CONTOURS_CROSS: the title block
        // against its own cells, a symbol on the view) do not stop the cleaner while closed contour candidates exist: it chooses the contours
        // itself, and DrawingContours.MakeParts validates what was chosen. Crossing contours need the frame logic to make that choice (below).
        bool useCandidates = blocked && result.ClosedContourCandidates.Count > 0
            && blockingDiagnostics.All(d => d.Code is "INCOMPLETE_GEOMETRY" or "CONTOURS_CROSS");
        bool crossing = blockingDiagnostics.Any(d => d.Code == "CONTOURS_CROSS");
        bool openRemoved = blockingDiagnostics.Any(d => d.Code == "INCOMPLETE_GEOMETRY");
        string BlockedMessage() => DwgTexts.Fmt(DwgTexts.BlockedPrefix, language, string.Join("; ", blockingDiagnostics.Select(d => d.Text(language))));
        if (blocked && !useCandidates)
        {
            string reason = string.Join("; ", blockingDiagnostics.Select(d => d.Text(language)));
            string message = BlockedMessage();
            if (blockingDiagnostics.Any(d => d.Code is "NO_CLOSED_CONTOUR" or "INCOMPLETE_GEOMETRY"))
                throw new OutlineNotClosedException(PythonFallback != null ? DwgTexts.Fmt(DwgTexts.BlockedOpenHint, language, message)
                    : OpenOutlineAdvice is { Length: > 0 } advice ? message + " " + DwgTexts.T(advice, language).Trim() : message, reason);
            throw new InvalidDataException(message);
        }
        var outlines = (useCandidates ? result.ClosedContourCandidates : result.Part.Outlines).Where(ring => ring.Count >= 3).ToList();
        if (outlines.Count == 0)
            throw DwgTexts.Invalid(DwgTexts.NoClosedContours, language);
        // Scale is confirmed here by the real width, so the importer's "units confirmed as mm" note would mislead.
        var warnings = result.Diagnostics.Where(d => d.Code is not ("UNITS_CONFIRMED" or "NON_PLANAR") && !(useCandidates && d.Code is "INCOMPLETE_GEOMETRY" or "CONTOURS_CROSS")).Select(d => d.Text(language)).ToList();
        if (threeD > 0) warnings.Insert(0, DwgTexts.Fmt(DwgTexts.NonPlanarSkipped, language, threeD));
        if(crossing)warnings.Insert(0,DwgTexts.T(DwgTexts.CrossingWarning,language));
        if(openRemoved)warnings.Insert(0,DwgTexts.T(DwgTexts.OpenRemovedWarning,language));
        int insUnits = result.Units?.InsUnits ?? DxfUnitsDecision.Millimetres;
        bool unitsKnown = insUnits == DxfUnitsDecision.Millimetres;
        // 2.7.34: joonise ühik on alati mm (Jüri 08.11 otsus DXF-i kohta, 26.12 ka puhastajas): päise „toll“ (vana AutoCAD-i vaikeseade) ja ühikuta
        // fail loetakse millimeetritena ning see on märkus, mitte takistus. Muu ühik (cm, m) jääb kasutaja kinnitada.
        if (insUnits == 1)
            warnings.Insert(0, DwgTexts.Fmt(DwgTexts.UnitsInches, language, (result.Part.WidthMm * 25.4).ToString("0.##", CultureInfo.InvariantCulture)));
        else if (insUnits == 0)
            warnings.Insert(0, DwgTexts.T(DwgTexts.UnitsUnitlessNote, language));
        else if (!unitsKnown)
            warnings.Insert(0, (insUnits == 0 ? DwgTexts.T(DwgTexts.UnitsUnitlessHead, language)
                    : DwgTexts.Fmt(DwgTexts.UnitsOtherHead, language, insUnits, language == "en" ? result.Units?.DeclaredUnitEn : result.Units?.DeclaredUnit))
                + DwgTexts.T(DwgTexts.UnitsTail, language));
        // The cleaner's "Originaali eelvaade" tab shows this file; the Python worker writes the same source.png.
        // Without a PreviewRenderer (a host without a picture preview) no picture is made, Preview stays empty and no warning is added.
        string preview = "";
        if (PreviewRenderer is { } renderer)
        {
            preview = Path.Combine(workspace, "source.png");
            Exception? renderError;
            try { renderError = renderer(outlines, preview); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { renderError = ex; }   // a failing host renderer never blocks the contours
            if (renderError != null)
            {
                preview = "";
                warnings.Add(DwgTexts.Fmt(DwgTexts.PreviewFailed, language, renderError.Message));
            }
        }
        var stats = new Dictionary<string, JsonElement>
        {
            ["source"] = JsonSerializer.SerializeToElement("dxf-native"),
            ["units_known"] = JsonSerializer.SerializeToElement(unitsKnown),
            ["ins_units"] = JsonSerializer.SerializeToElement(insUnits),
            ["candidate_contours"] = JsonSerializer.SerializeToElement(outlines.Count),
            ["three_d_objects"] = JsonSerializer.SerializeToElement(threeD),
            ["warnings"] = JsonSerializer.SerializeToElement(warnings.ToArray()),
            // 2.7.34: mida lugeja kontuuride kõrvalt leidis – „puhta detailijoonise“ reegel (DrawingGeometryConfidence.IsPlainPartDrawing) loeb neid
            ["open_removed"] = JsonSerializer.SerializeToElement(openRemoved),
            ["contours_cross"] = JsonSerializer.SerializeToElement(crossing),
            ["import_findings"] = JsonSerializer.SerializeToElement(result.Diagnostics.Where(d => d.Severity >= ImportSeverity.Warning
                && d.Code is not ("MULTIPLE_OUTER" or "UNITS_UNCONFIRMED" or "NON_PLANAR" or "INCOMPLETE_GEOMETRY" or "CONTOURS_CROSS")).Select(d => d.Code).Distinct().ToArray())
        };
        // What the file itself says (dimensions, texts, mass note): from the DWG when this file came from one, otherwise read from the DXF text.
        hints ??= DxfDimensionScaleService.Collect(source, ct);
        if (hints == null)
        {
            // Binary or unreadable DXF: the numeric dimension overrides of the older analysis are all there is.
            var dimensionScale = DxfDimensionScaleService.Analyze(source, ct);
            stats["dimension_scale"] = JsonSerializer.SerializeToElement(dimensionScale.SuggestedScale);
            stats["dimension_scale_conflict"] = JsonSerializer.SerializeToElement(dimensionScale.Conflict);
            stats["dimension_scale_message"] = JsonSerializer.SerializeToElement(dimensionScale.Text(language));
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
        try { drawing.Source=(await DxfImportService.ReadSourceAsync(source,options,ct).ConfigureAwait(false)) with {Hints=hints}; }
        catch(OperationCanceledException){throw;}
        catch(Exception ex) when(ex is IOException or ArgumentException or InvalidOperationException)
        { AddSourceWarning(drawing,ex,language); }
        bool framed = DrawingContourSelection.Apply(drawing, drawing.Hints, language);
        if (!framed)
        {
            // 2.7.29: no paper frame was recognised. "All contours" is a part list only when the contours lie apart from each other: contours that cross or touch each other are views of
            // one drawing (the part, a side view, a title block cell, a symbol), not parts. Until 2.7.28 such a file was refused here ("crossing && !framed") or failed in the batch table;
            // now the program chooses the principal view without a frame, says that it was a guess and offers the other outer contours as views. When even that does not make parts,
            // the table row asks the operator to choose the contours.
            var problem = DrawingContours.Check(drawing.Contours.Where(c => c.Selected).Select(c => c.Points), out int touches);
            if (problem != null || touches > 0 || crossing)
                framed = DrawingContourSelection.Apply(drawing, drawing.Hints, language, guessWithoutFrame: true);
            // Kontroll 2.7.29: the guess can give up as well (a plate of the proportion of a sheet with small holes is taken for the sheet and no principal view lies inside it). Then all
            // contours stay selected; until 2.7.28 contours that touch (a sheet border and the marks on it, a view and its centre marks) made that selection an error, now they do not, and
            // a sheet border or a title block would count as parts in a green row that "Märgi kõik kasutatavad" ticks. Such a selection is a guess too: yellow, left to the operator.
            if (!framed && problem == null && (touches > 0 || crossing))
            {
                drawing.Stats["selection_guess"] = JsonSerializer.SerializeToElement(true);
                drawing.Stats["selection_note"] = JsonSerializer.SerializeToElement(DwgTexts.T(DwgTexts.SelectionNoteAllTouching, language));
            }
        }
        // 2.7.31: whether a paper frame was found and removed, by the usual A-series rule or by the relaxed one of the guess (an outer rectangle with a binding margin);
        // the frame imagined around a drawing without one does not count. A DWG without a frame is an orange row (Jüri 21.10, vastus 17).
        drawing.Stats["frame_found"] = JsonSerializer.SerializeToElement(drawing.Stats.ContainsKey("frame_removed"));
        // 2.7.31: still no frame and no guessed view - every contour is selected; a title block drawn as a closed rectangle is not a part (Jüri 21.10, vastus 17)
        if (!framed && !drawing.Stats.ContainsKey("selection_guess"))
        {
            int titles = DrawingContourSelection.DeselectTitleBlocks(drawing);
            if (titles > 0) drawing.Stats["title_blocks_deselected"] = JsonSerializer.SerializeToElement(titles);
        }
        if (drawing.Stats.TryGetValue("main_view_warning", out var viewWarning))
        {
            warnings.Insert(0, viewWarning.GetString() ?? "");
            drawing.Stats["warnings"] = JsonSerializer.SerializeToElement(warnings.ToArray());
        }
        DrawingContourSelection.UpdateScale(drawing, language);
        return drawing;
    }
}
