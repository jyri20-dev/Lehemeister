using System.Globalization;
using System.Threading;
using FinestSteelCalculator.Core.Common;
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using netDxf;
using netDxf.Entities;
using netDxf.Header;

namespace FinestSteelCalculator.Infrastructure.Services;

/// <summary>
/// Impordib DXF faile nii, et tulemus on detaili tegelik geomeetria või selge diagnostika, mitte vaikselt vale detail.
///
///   - AutoCAD 2000+ loeb netDxf, vanemad (R12/R13/R14 või päiseta) failid sisseehitatud ASCII-lugeja;
///     kumbki ei kukuta teist vaikselt tagasi. MINSERT-massiivi või silutud POLYLINE'iga (PEDIT Spline/Fit)
///     ASCII-fail loetakse samuti sisseehitatud lugejaga, sest netDxf kaotab massiivi ja sobituspunktid
///   - INSERT-plokid avatakse rekursiivselt koos asukoha, pöörde, skaala ja peegeldusega
///   - kaared, polüjoone bulge'id, ellipsid ja splainid tükeldatakse kõõluveaga ≤ 0,02 mm
///   - kontuurid ehitatakse graafina (ruumiline räsi, topeltjoonte ühendamine, suletud kontuur lõpetab ahela)
///   - mõõt-, tekst-, painutus- ja raamikihid jäetakse välja; tundmatud kihid jäävad lõikeks, aga raporteeritakse.
///     Kihi nimi on vihje, mitte tõend: kui lõikekihtidel geomeetriat pole või mõõt-/tekstikihi suletud kontuur
///     ümbritseb kogu lõikegeomeetriat, võetakse see hoiatusega tagasi (DxfLayerPolicy)
///   - ühikuid ei skaleerita kunagi vaikselt: $INSUNITS ≠ mm vajab kasutaja kinnitust (DxfImportOptions)
///   - Outlines sisaldab ainult suletud kontuure; avatud jooned lähevad lõikepikkusesse ja diagnostikasse
/// </summary>
public class DxfImportService : IDxfImportService
{
    public static Task<SourceDrawing> ReadSourceAsync(string filePath, DxfImportOptions? options = null, CancellationToken cancellationToken = default)
    {
        if(string.IsNullOrWhiteSpace(filePath))throw new ArgumentException("DXF failitee puudub.",nameof(filePath));
        return Task.Run(()=>
        {
            cancellationToken.ThrowIfCancellationRequested();
            double scale=options?.UnitScaleToMm??1;
            if(!double.IsFinite(scale)||scale<=0)throw new ArgumentOutOfRangeException(nameof(options));
            using var before=DrawingFileAccess.OpenRead(filePath);
            string originalHash=System.Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(before));
            var report=new DxfReadReport();
            var (entities,units)=ReadEntities(filePath,report,cancellationToken,captureReferences:true);
            var collector=new DxfSourceCollector(scale,cancellationToken);
            collector.Collect(entities,scale);
            using var stream=DrawingFileAccess.OpenRead(filePath);
            string hash=System.Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream));
            if(!string.Equals(hash,originalHash,StringComparison.Ordinal))throw new IOException("Algfail muutus lugemise ajal. Laadi joonis uuesti.");
            return new SourceDrawing {SourcePath=filePath,ContentHash=hash,InsUnits=units,Objects=collector.Objects,
                Diagnostics=ReportDiagnostics(report).Concat(collector.Diagnostics).ToList().AsReadOnly(),Hints=DxfDimensionScaleService.Collect(filePath,cancellationToken)};
        },cancellationToken);
    }

    public async Task<Part> ImportAsync(string filePath, CancellationToken cancellationToken = default)
        => (await ParseAsync(filePath, null, cancellationToken).ConfigureAwait(false)).Part;

    public Task<DxfParseResult> ParseAsync(string filePath, DxfImportOptions? options = null, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            throw new ArgumentException("DXF failitee puudub.", nameof(filePath)).WithEnglish("The DXF file path is missing.");
        if (!File.Exists(filePath))
            throw new FileNotFoundException("DXF faili ei leitud.", filePath).WithEnglish("The DXF file was not found.");
        return Task.Run(() => Parse(filePath, options, cancellationToken), cancellationToken);
    }

    /// <summary>Synchronous import; callers on a UI thread should use <see cref="ParseAsync"/>.</summary>
    public static DxfParseResult Parse(string filePath, DxfImportOptions? options = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.Equals(Path.GetExtension(filePath), ".box", StringComparison.OrdinalIgnoreCase))
            return new DxfParseResult { Part = BoxImportService.Import(filePath, cancellationToken) };

        double? confirmed = options?.UnitScaleToMm;
        if (confirmed is double c && (!double.IsFinite(c) || c <= 0))
            throw new ArgumentOutOfRangeException(nameof(options), "Ühiku mõõtkava peab olema positiivne arv.");
        double scale = confirmed ?? 1.0;
        double closeTol = options?.JoinToleranceMm ?? DxfContourBuilder.CloseTol;
        if (!double.IsFinite(closeTol) || closeTol <= 0)
            throw new ArgumentOutOfRangeException(nameof(options), "Otspunktide ühenduse tolerants peab olema positiivne arv (mm).");

        var report = new DxfReadReport();
        var (entities, insUnits) = ReadEntities(filePath, report, cancellationToken);

        if(HasConfirmedMachiningPaths(entities,new HashSet<string>(StringComparer.OrdinalIgnoreCase)))
            throw new InvalidDataException("See DXF sisaldab kinnitatud graveeringut või avatud lõikeradu. Ava fail joonisepuhastajas ja kinnita otstarbed; tavaline import neid radu ei säilita.")
                .WithEnglish("This DXF contains confirmed engraving or open cut paths. Open it in the drawing cleaner and confirm the roles; ordinary import cannot preserve these paths.");
        var collector = new DxfGeometryCollector(scale, report, cancellationToken);
        collector.AddModelSpace(entities);
        DxfLayerPolicy.TakeBackIfNothingCut(collector, report, cancellationToken, closeTol);
        if (collector.Paths.Count == 0)
        {
            var (noGeometry, noGeometryEn) = NoGeometryMessage(report);
            throw new InvalidDataException(noGeometry).WithEnglish(noGeometryEn);
        }

        var contours = DxfContourBuilder.Build(collector.Paths, cancellationToken, closeTol);
        if (DxfLayerPolicy.TakeBackOutline(collector, contours, report))
            contours = DxfContourBuilder.Build(collector.Paths, cancellationToken, closeTol);
        contours = DxfLinetypePolicy.LeaveOutDashed(collector, contours, report, cancellationToken, closeTol);
        contours = DxfLeaderPolicy.LeaveOutLeaders(collector, contours, report, cancellationToken, closeTol,
            () => DxfDimensionScaleService.Collect(filePath, cancellationToken)?.TextAnchors ?? (IReadOnlyList<Point2D>)Array.Empty<Point2D>());
        if (contours.Rings.Count == 0 && contours.OpenChains.Count == 0)
            throw new InvalidDataException(FormattableString.Invariant(
                $"DXF-failis ei leitud lõikegeomeetriat: kõik jooned on lühemad kui {closeTol:0.##} mm."))
                .WithEnglish(FormattableString.Invariant($"No cut geometry was found in the DXF file: all lines are shorter than {closeTol:0.##} mm."));
        var result = new DxfParseResult();
        result.ClosedContourCandidates = contours.Rings.Select(r => r.ToList()).ToList();
        result.Diagnostics.AddRange(ReportDiagnostics(report));
        result.Part = BuildPart(filePath, contours, collector.Paths.Count, result.Diagnostics, closeTol);

        var units = DxfUnitsDecision.Create(insUnits, result.Part.WidthMm / scale, result.Part.HeightMm / scale, confirmed);
        result.Units = units;
        result.Diagnostics.AddRange(UnitDiagnostics(units, result.Part));
        WriteMeta(result);
        return result;
    }

    /// <summary>Confirms the unit of an already parsed file without reading it again, when its geometry was read at
    /// that scale (the usual case: millimetres confirmed for a file without a mm header). Returns false when the
    /// file must be parsed again with <see cref="DxfImportOptions"/>, because scale also changes the tolerances.</summary>
    public static bool TryConfirmUnits(DxfParseResult result, double scaleToMm)
    {
        var units = result.Units;
        if (units == null || !double.IsFinite(scaleToMm) || scaleToMm <= 0 || Math.Abs(units.AppliedScaleToMm - scaleToMm) > 1e-12)
            return false;
        var part = result.Part;
        result.Units = DxfUnitsDecision.Create(units.InsUnits, part.WidthMm / scaleToMm, part.HeightMm / scaleToMm, scaleToMm);
        result.Diagnostics.RemoveAll(d => d.Code is "UNITS_UNCONFIRMED" or "UNITS_CONFIRMED" or "UNUSUAL_SIZE");
        result.Diagnostics.AddRange(UnitDiagnostics(result.Units, part));
        WriteMeta(result);
        return true;
    }

    private static bool HasConfirmedMachiningPaths(IEnumerable<EntityObject> entities,HashSet<string> visitedBlocks)
    {
        foreach(var entity in entities)
        {
            if(entity.XData.ContainsAppId("CALCULAATOR_PATH"))
            {
                if(entity.Layer?.Name.Equals("ENGRAVE",StringComparison.OrdinalIgnoreCase)==true||entity is Polyline2D {IsClosed:false})return true;
                string metadata=string.Concat(entity.XData["CALCULAATOR_PATH"].XDataRecord.Select(r=>r.Value?.ToString()));
                try
                {
                    using var json=System.Text.Json.JsonDocument.Parse(metadata);
                    if(!json.RootElement.TryGetProperty("id",out var id)||id.ValueKind!=System.Text.Json.JsonValueKind.String||!string.IsNullOrEmpty(id.GetString()))return true;
                }
                catch(System.Text.Json.JsonException){return true;}
            }
            if(entity is Insert {Block:not null} insert&&visitedBlocks.Add(insert.Block.Name)&&HasConfirmedMachiningPaths(insert.Block.Entities,visitedBlocks))return true;
        }
        return false;
    }
    // ─── Lugemine ─────────────────────────────────────────────────────────────

    private static (IEnumerable<EntityObject> Entities, int InsUnits) ReadEntities(string filePath, DxfReadReport report, CancellationToken ct, bool captureReferences = false)
    {
        // Kohe pärast kopeerimist/allalaadimist võib fail olla hetkeks lukus (viirusetõrje skannib, pilvesünkroonimine
        // nagu OneDrive/Dropbox, või mõni teine programm on selle veel lahti hoidnud) — see pole päris viga, vaid
        // mööduv seisund. Ootame enne lugemist, selle asemel et kohe "faili ei saa lugeda" veaga alistuda.
        WaitUntilReadable(filePath, ct);

        // Every read goes through DrawingFileAccess: shared like a viewer, so a DXF that a CAD program keeps open for writing can be imported
        // (netDxf's own path overloads open the file with "read only" sharing and fail then). A file that is really locked stays DrawingFileLockedException.
        bool binary;
        DxfVersion version;
        try { using var stream = DrawingFileAccess.OpenRead(filePath); version = DxfDocument.CheckDxfFileVersion(stream, out binary); }
        catch (DrawingFileLockedException) { throw; }
        catch (Exception) { version = DxfVersion.Unknown; binary = DxfAsciiReader.IsBinary(filePath); }

        // netDxf may drop unsupported binary entities without exposing their inventory. Source review
        // cannot certify an incomplete original; the ordinary import contract remains unchanged.
        if(captureReferences&&binary)
            report.Extra.Add(new(ImportSeverity.Blocking,"SOURCE_BINARY_FIDELITY",
                "Binaar-DXF-i kõiki algobjekte ei saa kontrollida. Salvesta CAD-is tekstipõhine ASCII DXF ja ava see uuesti lõikuse ning graveeringu määramiseks.",
                "The complete object inventory of a binary DXF cannot be verified. Save an ASCII DXF in CAD and reopen it to assign cut and engraving roles."));
        // netDxf reads AutoCAD 2000 and newer; everything older goes to the ASCII reader directly.
        if (version < DxfVersion.AutoCad2000)
        {
            var old = DxfAsciiReader.Read(filePath, report, ct, captureReferences);
            report.Extra.Add(new(ImportSeverity.Info, "OLD_VERSION",
                $"DXF-versioon {(old.Version.Length > 0 ? old.Version : "ilma päiseta")} loeti sisseehitatud lugejaga.",
                $"DXF version {(old.Version.Length > 0 ? old.Version : "without a header")} was read with the built-in reader."));
            return (old.ModelSpace, old.InsUnits);
        }

        List<(int Code, string Value)>? pairs = null;
        if (!binary)
        {
            try { pairs = DxfAsciiReader.ReadPairs(filePath); }
            catch (InvalidDataException) { }
            // netDxf keeps one copy of a MINSERT array and only the frame of a spline-fit POLYLINE.
            string? lost = pairs == null ? null : DxfAsciiReader.NetDxfLosesGeometry(pairs);
            if (lost != null)
            {
                var own = DxfAsciiReader.Read(filePath, report, ct, captureReferences);
                report.Extra.Add(new(ImportSeverity.Info, "BUILTIN_READER", $"Failis on {lost}; loeti sisseehitatud lugejaga.",
                    $"The file has {DxfAsciiReader.NetDxfLossEn(lost)}; it was read with the built-in reader."));
                return (own.ModelSpace, own.InsUnits);
            }
        }

        DxfDocument? doc = null;
        Exception? failure = null;
        try { using var stream = DrawingFileAccess.OpenRead(filePath); doc = DxfDocument.Load(stream); }
        catch (DrawingFileLockedException) { throw; }
        catch (Exception ex) when (ex is not OperationCanceledException) { failure = ex; }
        if (doc == null)
        {
            if (binary)
                throw new InvalidDataException("DXF faili laadimine ebaõnnestus" + (failure != null ? $": {failure.Message}" : "."), failure)
                    .WithEnglish("Loading the DXF file failed" + (failure != null ? $": {failure.Message}" : "."));
            // Second chance with the ASCII reader; it reports every entity type it cannot read.
            var old = DxfAsciiReader.Read(filePath, report, ct, captureReferences);
            report.Extra.Add(new(ImportSeverity.Warning, "NETDXF_FAILED",
                $"netDxf ei suutnud faili lugeda ({failure?.Message ?? "tühi tulemus"}); kasutati sisseehitatud lugejat.",
                $"netDxf could not read the file ({failure?.Message ?? "empty result"}); the built-in reader was used."));
            return (old.ModelSpace, old.InsUnits);
        }

        // netDxf drops ACIS bodies and proxies on load; count them so they are not lost silently.
        if (pairs != null)
            foreach (var (type, count) in DxfAsciiReader.ScanUnreadableGeometry(pairs))
                DxfReadReport.Add(report.UnsupportedEntities, type, count);
        // Only model space is part geometry; paper-space layouts are drawing sheets.
        foreach (var layout in doc.Layouts)
            if (layout.IsPaperSpace && layout.AssociatedBlock != null)
                report.PaperSpace += layout.AssociatedBlock.Entities.Count(e => e is not Viewport);
        var model=doc.Entities.All.ToList();
        if(captureReferences&&!binary)
        {
            try
            {
                var original=DxfAsciiReader.Read(filePath,new DxfReadReport(),ct,captureReferences:true);
                SupplementReferences(model,original.ModelSpace,e=>model.Add(e),new HashSet<string>(StringComparer.OrdinalIgnoreCase));
            }
            catch(OperationCanceledException){throw;}
            catch(DxfTooComplexException){throw;}
            catch(Exception ex) when(ex is InvalidDataException or ArgumentException or FormatException or OverflowException)
            {
                report.Extra.Add(new(ImportSeverity.Warning,"SOURCE_REFERENCE_SCAN","Osa algjoonise toetamata viiteid jäi lugemata. "+ex.Message,"Some unsupported source references could not be read. "+ex.Message));
            }
        }
        return (model, (int)doc.DrawingVariables.InsUnits);
    }

    private static void SupplementReferences(IReadOnlyList<EntityObject> native,IReadOnlyList<EntityObject> raw,
        Action<EntityObject> append,HashSet<string> visited)
    {
        var byHandle=native.Where(e=>!string.IsNullOrWhiteSpace(e.Handle)).GroupBy(e=>e.Handle,StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g=>g.Key,g=>g.First(),StringComparer.OrdinalIgnoreCase);
        foreach(var entity in raw)
        {
            var metadata=DxfSourceMetadataStore.Get(entity);
            string handle=metadata?.Handle??entity.Handle??"";
            if(metadata?.IsReference==true)
            {
                if(handle.Length==0||!byHandle.ContainsKey(handle))append(entity);
                continue;
            }
            if(entity is Insert original&&original.Block!=null&&visited.Add(original.Block.Name))
            {
                var target=byHandle.GetValueOrDefault(handle) as Insert
                    ??native.OfType<Insert>().FirstOrDefault(i=>i.Block?.Name==original.Block.Name);
                if(target?.Block!=null)
                    SupplementReferences(target.Block.Entities.ToList(),original.Block.Entities.ToList(),e=>target.Block.Entities.Add(e),visited);
            }
        }
    }
    /// <summary>Waits until <paramref name="path"/> can be opened for reading (the way the reader opens it, see
    /// <see cref="DrawingFileAccess.OpenRead"/>), retrying a sharing-violation (<see cref="IOException"/>) for a few
    /// seconds. Covers the common transient case — antivirus scanning a just-copied file, a cloud-sync client
    /// (OneDrive/Dropbox) still materialising it, or a viewer that is about to close it — without silently hiding a
    /// file that stays genuinely locked (e.g. held by another program that excludes readers): that case still fails,
    /// but as <see cref="DrawingFileLockedException"/> with a clear, actionable message instead of the raw .NET text.
    /// A file that another program only has open for writing is no reason to wait: the probe succeeds at once.</summary>
    private static void WaitUntilReadable(string path, CancellationToken ct)
    {
        const int attempts = 8;
        IOException? last = null;
        for (int i = 0; i < attempts; i++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                using var probe = DrawingFileAccess.OpenRead(path);
                return;
            }
            // A missing file or folder is also an IOException, but no amount of waiting brings it back: let it
            // surface as itself instead of a misleading "locked" message after the retries.
            catch (IOException ex) when (ex is not FileNotFoundException and not DirectoryNotFoundException)
            {
                last = ex;
                Thread.Sleep(Math.Min(200 * (i + 1), 1000));
            }
        }
        // Still locked after the wait: DrawingFileLockedException as it is; any other persistent failure surfaces as itself, not mislabelled as "locked".
        System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(last!).Throw();
    }

    /// <summary>The message of an empty result in Estonian and English.</summary>
    private static (string Et, string En) NoGeometryMessage(DxfReadReport report)
    {
        // Missing or cyclic blocks and reader fallbacks explain an empty result better than the counts.
        var notes = report.Extra.Where(d => d.Severity != ImportSeverity.Info).ToList();
        var parts = new List<string>();
        var partsEn = new List<string>();
        if (report.ExcludedLayers.Count > 0) { parts.Add("mitte-lõikekihtidel: " + DxfReadReport.List(report.ExcludedLayers)); partsEn.Add("on non-cut layers: " + DxfReadReport.List(report.ExcludedLayers, english: true)); }
        if (report.HiddenLayers.Count > 0) { parts.Add("peidetud kihtidel: " + DxfReadReport.List(report.HiddenLayers)); partsEn.Add("on hidden layers: " + DxfReadReport.List(report.HiddenLayers, english: true)); }
        if (report.IgnoredEntities.Count > 0) { parts.Add("mitte-lõikeobjektid: " + DxfReadReport.List(report.IgnoredEntities)); partsEn.Add("non-cut objects: " + DxfReadReport.List(report.IgnoredEntities, english: true)); }
        if (report.UnsupportedEntities.Count > 0) { parts.Add("toetamata: " + DxfReadReport.List(report.UnsupportedEntities)); partsEn.Add("unsupported: " + DxfReadReport.List(report.UnsupportedEntities, english: true)); }
        if (report.FailedEntities.Count > 0) { parts.Add("vigased: " + DxfReadReport.List(report.FailedEntities)); partsEn.Add("invalid: " + DxfReadReport.List(report.FailedEntities, english: true)); }
        if (report.NonPlanar > 0) { parts.Add($"3D-objekte: {report.NonPlanar}"); partsEn.Add($"3D objects: {report.NonPlanar}"); }
        if (report.PaperSpace > 0) { parts.Add($"paberiruumis (joonise lehel) objekte: {report.PaperSpace}"); partsEn.Add($"objects in paper space (on the drawing sheet): {report.PaperSpace}"); }
        string et = "DXF-failis ei leitud lõikegeomeetriat."
            + (parts.Count > 0 ? " Leitud " + string.Join("; ", parts) + "." : "")
            + (notes.Count > 0 ? " " + string.Join(" ", notes.Select(d => d.Message)) : "")
            + (parts.Count == 0 && notes.Count == 0 ? " Fail on tühi." : "");
        string en = "No cut geometry was found in the DXF file."
            + (partsEn.Count > 0 ? " Found " + string.Join("; ", partsEn) + "." : "")
            + (notes.Count > 0 ? " " + string.Join(" ", notes.Select(d => d.Text("en"))) : "")
            + (partsEn.Count == 0 && notes.Count == 0 ? " The file is empty." : "");
        return (et, en);
    }

    // ─── Detaili ehitus ───────────────────────────────────────────────────────

    private static Part BuildPart(string filePath, DxfContourSet contours, int pathCount, List<ImportDiagnostic> diagnostics, double closeTol)
    {
        var all = contours.Rings.Concat(contours.OpenChains).SelectMany(c => c).ToList();
        double minX = all.Min(p => p.X), minY = all.Min(p => p.Y), maxX = all.Max(p => p.X), maxY = all.Max(p => p.Y);
        double width = maxX - minX, height = maxY - minY;

        double ringLength = contours.Rings.Sum(r => DxfContourBuilder.Length(r, true));
        double openLength = contours.OpenChains.Sum(c => DxfContourBuilder.Length(c, false));
        double area = 0;
        for (int i = 0; i < contours.Rings.Count; i++)
            area += Math.Abs(DxfContourBuilder.SignedArea(contours.Rings[i])) * (contours.Depth[i] % 2 == 0 ? 1 : -1);

        int openOutside = contours.OpenInside.Count(inside => !inside);
        int openInside = contours.OpenChains.Count - openOutside;
        double openInsideLength = contours.OpenChains.Where((c, i) => contours.OpenInside[i]).Sum(c => DxfContourBuilder.Length(c, false));
        int outerCount = contours.Depth.Count(d => d == 0);
        int islands = contours.Depth.Count(d => d >= 2);
        // The closed rings are the nesting shape only when no open cut line leaves them and no two of them cross.
        bool trustRings = contours.Rings.Count > 0 && openOutside == 0 && contours.Crossings == 0;

        string size = FormattableString.Invariant($"{width:0.##} × {height:0.##} mm");
        if (contours.Rings.Count == 0)
            diagnostics.Add(new(ImportSeverity.Blocking, "NO_CLOSED_CONTOUR",
                $"Ühtegi suletud kontuuri ei leitud ({contours.OpenChains.Count} avatud joont). Nestingus kasutatakse ümbritsevat ristkülikut {size}.",
                $"No closed contour was found (open lines: {contours.OpenChains.Count}). The enclosing rectangle {size} is used in nesting."));
        else if (openOutside > 0)
            diagnostics.Add(new(ImportSeverity.Blocking, "INCOMPLETE_GEOMETRY",
                $"Detaili välispiir ei ole suletud: {openOutside} avatud joont ulatub suletud kontuuridest välja. " +
                $"Nestingus kasutatakse ümbritsevat ristkülikut {size}; lõikepikkus ja pindala ei ole usaldusväärsed.",
                $"The outer boundary of the part is not closed: open lines extending beyond the closed contours: {openOutside}. " +
                $"The enclosing rectangle {size} is used in nesting; the cut length and area are not reliable."));
        if (openInside > 0)
            diagnostics.Add(new(ImportSeverity.Warning, "OPEN_CONTOUR",
                FormattableString.Invariant($"{openInside} avatud joont detaili sees, kokku {openInsideLength:0.#} mm: arvestatud lõikepikkusesse, nestingu kujus ei ole. ") +
                "Kontrolli, kas need on lõiked, märgistus või painutusjooned.",
                FormattableString.Invariant($"Open lines inside the part: {openInside}, {openInsideLength:0.#} mm in total: counted in the cut length, not in the nesting shape. ") +
                "Check whether they are cuts, marking or bend lines."));
        if (contours.BranchNodes > 0)
            diagnostics.Add(new(ImportSeverity.Warning, "BRANCHED_CONTOUR",
                $"Jooned hargnevad kontuuril {contours.BranchNodes} kohas (nt painutus- või abijoon puutub kontuuri). Välispiiriks võeti välimine kontuur.",
                $"Branching points on the contour: {contours.BranchNodes} (e.g. a bend or auxiliary line touches the contour). The outermost contour was taken as the outer boundary."));
        if (contours.Crossings > 0)
            diagnostics.Add(new(ImportSeverity.Blocking, "CONTOURS_CROSS",
                $"Suletud kontuurid lõikuvad üksteisega {contours.Crossings} kohas (nt kattuvad detailid või enda peale keerduv kontuur). " +
                $"Nestingus kasutatakse ümbritsevat ristkülikut {size}; pindala ei ole usaldusväärne. Paranda joonis.",
                $"Crossings between closed contours: {contours.Crossings} (e.g. overlapping parts or a contour that loops over itself). " +
                $"The enclosing rectangle {size} is used in nesting; the area is not reliable. Fix the drawing."));
        if (trustRings && outerCount > 1)
            diagnostics.Add(new(ImportSeverity.Warning, "MULTIPLE_OUTER",
                $"Failis on {outerCount} eraldi välispiiri. Kas need on eraldi detailid või joonise vaated/raam?",
                $"The file has {outerCount} separate outer boundaries. Are they separate parts, or views/frame of the drawing?"));
        if (trustRings && islands > 0)
            diagnostics.Add(new(ImportSeverity.Warning, "ISLAND",
                $"{islands} kontuuri asub augu sees. Kas joonisel on raam või mitu detaili üksteise sees?",
                $"Contours inside a hole: {islands}. Does the drawing contain a frame, or several parts inside each other?"));
        if (contours.DuplicateSegments > 0 || contours.DuplicateRings > 0)
            diagnostics.Add(new(ImportSeverity.Info, "DUPLICATES_REMOVED",
                FormattableString.Invariant($"Topelt- ja kattuvad jooned eemaldati: {contours.DuplicateSegments} lõiku ({contours.DuplicateLength:0.#} mm)") +
                (contours.DuplicateRings > 0 ? $", {contours.DuplicateRings} kontuuri." : "."),
                FormattableString.Invariant($"Duplicate and overlapping lines were removed: segments {contours.DuplicateSegments} ({contours.DuplicateLength:0.#} mm)") +
                (contours.DuplicateRings > 0 ? $", contours {contours.DuplicateRings}." : ".")));
        if (contours.StubsRemoved > 0)
            diagnostics.Add(new(ImportSeverity.Info, "STUBS_REMOVED",
                FormattableString.Invariant($"Eemaldati {contours.StubsRemoved} lühikest otsa või täppi (kuni {closeTol:0.##} mm, kokku {contours.StubLength:0.###} mm)."),
                FormattableString.Invariant($"Short stubs or dots removed: {contours.StubsRemoved} (up to {closeTol:0.##} mm, {contours.StubLength:0.###} mm in total).")));
        if (contours.GapsClosed > 0)
            diagnostics.Add(new(ImportSeverity.Info, "GAPS_CLOSED",
                FormattableString.Invariant($"Suleti {contours.GapsClosed} pilu (suurim {contours.MaxGapClosed:0.###} mm, lubatud kuni {closeTol:0.##} mm)."),
                FormattableString.Invariant($"Gaps closed: {contours.GapsClosed} (largest {contours.MaxGapClosed:0.###} mm, allowed up to {closeTol:0.##} mm).")));

        var outlines = trustRings
            ? contours.Rings.Select(r => { var ring = r.ToList(); ring.Add(r[0]); return ring; }).ToList()
            : new List<List<Point2D>>();
        int pierces = contours.Rings.Count + contours.OpenChains.Count;
        // Kontuuride kokkuvõte lõikeaja jaoks (LTT klassid ja nurgad): rõngad sügavuse järgi, avatud jooned nagu augud.
        var contourInfos = new List<ContourInfo>(pierces);
        for (int i = 0; i < contours.Rings.Count; i++)
            contourInfos.Add(ContourGeometry.Analyze(contours.Rings[i], closed: true, isOuter: contours.Depth[i] % 2 == 0));
        foreach (var chain in contours.OpenChains)
            contourInfos.Add(ContourGeometry.Analyze(chain, closed: false, isOuter: false));
        return new Part
        {
            Name = Path.GetFileNameWithoutExtension(filePath),
            FilePath = filePath,
            SourceType = Path.GetExtension(filePath).TrimStart('.').ToUpperInvariant(),
            WidthMm = Math.Round(width, 2),
            HeightMm = Math.Round(height, 2),
            PerimeterMm = Math.Round(ringLength + openLength, 2),
            PierceCount = Math.Max(1, pierces),
            Quantity = 1,
            MaterialKey = string.Empty,
            Outlines = outlines,
            Contours = contourInfos,
            SourceMeta = new Dictionary<string, object>
            {
                ["MinX"] = minX,
                ["MinY"] = minY,
                ["MaxX"] = maxX,
                ["MaxY"] = maxY,
                // Untrusted rings: the conservative box stands in for the area as it does for nesting.
                ["AreaMm2"] = Math.Round(trustRings ? area : width * height, 2),
                ["ContourCount"] = contours.Rings.Count + contours.OpenChains.Count,
                ["ClosedContourCount"] = contours.Rings.Count,
                ["OpenContourCount"] = contours.OpenChains.Count,
                ["HasOpenContours"] = contours.OpenChains.Count > 0,
                ["OpenLengthMm"] = Math.Round(openLength, 2),
                ["SegmentCount"] = pathCount,
            }
        };
    }

    // ─── Diagnostika ──────────────────────────────────────────────────────────

    private static IEnumerable<ImportDiagnostic> ReportDiagnostics(DxfReadReport r)
    {
        foreach (var extra in r.Extra) yield return extra;
        if (r.NonPlanar > 0)
            yield return new(ImportSeverity.Blocking, "NON_PLANAR", $"{r.NonPlanar} objekti ei ole XY-tasandis (3D) ja jäi importimata.",
                $"Objects not in the XY plane (3D) were not imported: {r.NonPlanar}.");
        if (r.FailedEntities.Count > 0)
            yield return new(ImportSeverity.Blocking, "ENTITY_FAILED",
                $"Neid objekte ei õnnestunud teisendada: {DxfReadReport.List(r.FailedEntities)}. Kontuur võib olla puudulik.",
                $"These objects could not be converted: {DxfReadReport.List(r.FailedEntities, english: true)}. The contour may be incomplete.");
        if (r.UnsupportedEntities.Count > 0)
            yield return new(ImportSeverity.Warning, "UNSUPPORTED_ENTITY",
                $"Toetamata geomeetria jäi importimata: {DxfReadReport.List(r.UnsupportedEntities)}. Detail võib olla puudulik.",
                $"Unsupported geometry was not imported: {DxfReadReport.List(r.UnsupportedEntities, english: true)}. The part may be incomplete.");
        if (r.SmoothedPolylines > 0)
            yield return new(ImportSeverity.Info, "SMOOTHED_POLYLINE",
                $"{r.SmoothedPolylines} silutud polüjoonel (PEDIT Spline) puudusid sobituspunktid; kõver arvutati B-splainina raamipunktide järgi.",
                $"Smoothed polylines (PEDIT Spline) without fit points: {r.SmoothedPolylines}; the curve was calculated as a B-spline from the frame points.");
        if (r.FitPointSplines > 0)
            yield return new(ImportSeverity.Warning, "FIT_SPLINE",
                $"{r.FitPointSplines} splainil puuduvad kontrollpunktid; kasutati sobituspunkte murdjoonena.",
                $"Splines without control points: {r.FitPointSplines}; the fit points were used as a polyline.");
        if (r.UnknownLayers.Count > 0)
            yield return new(ImportSeverity.Info, "LAYER_UNKNOWN",
                $"Lõikeks loeti tundmatu tähendusega kihid: {DxfReadReport.List(r.UnknownLayers)}. Kontrolli, et need ei ole mõõt-, tekst- ega painutusjooned.",
                $"Layers of unknown meaning were taken as cut layers: {DxfReadReport.List(r.UnknownLayers, english: true)}. Check that they are not dimension, text or bend lines.");
        if (r.ExcludedLayers.Count > 0)
            yield return new(ImportSeverity.Info, "LAYER_EXCLUDED",
                $"Mitte-lõikekihid jäeti välja (mõõdud, tekst, painutus, raam): {DxfReadReport.List(r.ExcludedLayers)}.",
                $"Non-cut layers were left out (dimensions, text, bending, frame): {DxfReadReport.List(r.ExcludedLayers, english: true)}.");
        if (r.LeaderLines > 0)
            yield return new(ImportSeverity.Info, "LEADERS_EXCLUDED",
                $"Viitejooned ({r.LeaderLines} tk: lühike sirge joon detaili kõrval, näitab detailile või on teksti juures) jäeti lõikest välja.",
                $"Leader lines ({r.LeaderLines}: a short straight line beside the part that points at it or carries a text) were left out of the cut.");
        if (r.DashedLines > 0)
            yield return new(ImportSeverity.Info, "DASHED_EXCLUDED",
                $"Kriips- ja telgjooned (painutus- ja varjatud jooned) jäeti lõikepikkusest välja: {r.DashedLines} joont, kokku {r.DashedLength.ToString("0.#", CultureInfo.InvariantCulture)} mm.",
                $"Dashed and centre lines (bend and hidden lines) were left out of the cut length: {r.DashedLines} lines, {r.DashedLength.ToString("0.#", CultureInfo.InvariantCulture)} mm in total.");
        if (r.DashedRings > 0)
            yield return new(ImportSeverity.Warning, "DASHED_CONTOUR",
                $"Kriipsjoonega kinnine kontuur jäi lõikest välja: {r.DashedRings} tk, kokku {r.DashedRingLength.ToString("0.#", CultureInfo.InvariantCulture)} mm. Kui see on ava, tee joon joonisel pidevaks ja impordi uuesti.",
                $"Closed contours drawn dashed were left out of the cut: {r.DashedRings}, {r.DashedRingLength.ToString("0.#", CultureInfo.InvariantCulture)} mm in total. If this is a hole, make the line continuous in the drawing and import it again.");
        if (r.HiddenLayers.Count > 0)
            yield return new(ImportSeverity.Info, "LAYER_HIDDEN",
                $"Välja lülitatud või külmutatud kihid jäeti välja: {DxfReadReport.List(r.HiddenLayers)}.",
                $"Layers that are switched off or frozen were left out: {DxfReadReport.List(r.HiddenLayers, english: true)}.");
        if (r.HiddenEntities > 0)
            yield return new(ImportSeverity.Info, "ENTITY_HIDDEN", $"{r.HiddenEntities} nähtamatut objekti jäeti välja.",
                $"Invisible objects left out: {r.HiddenEntities}.");
        if (r.PaperSpace > 0)
            yield return new(ImportSeverity.Info, "PAPER_SPACE", $"{r.PaperSpace} paberiruumi objekti jäeti välja.",
                $"Paper space objects left out: {r.PaperSpace}.");
        if (r.IgnoredEntities.Count > 0)
            yield return new(ImportSeverity.Info, "IGNORED_ENTITIES",
                $"Mitte-lõikeobjektid jäeti välja: {DxfReadReport.List(r.IgnoredEntities)}.",
                $"Non-cut objects were left out: {DxfReadReport.List(r.IgnoredEntities, english: true)}.");
    }

    private static IEnumerable<ImportDiagnostic> UnitDiagnostics(DxfUnitsDecision units, Part part)
    {
        string header = units.InsUnits == 0 ? "$INSUNITS puudub (ühikuta)" : $"$INSUNITS = {units.InsUnits} ({units.DeclaredUnit})";
        string headerEn = units.InsUnits == 0 ? "$INSUNITS missing (unitless)" : $"$INSUNITS = {units.InsUnits} ({units.DeclaredUnitEn})";
        if (units.NeedsConfirmation && !units.Confirmed)
        {
            yield return new(ImportSeverity.Blocking, "UNITS_UNCONFIRMED",
                $"Ühik vajab kinnitust: {header}. Millimeetritena {units.SizeText(1)}, " +
                $"{units.AlternativeUnit} {units.SizeText(units.AlternativeScaleToMm)}. Praegu loetud millimeetritena.",
                $"The unit needs confirmation: {headerEn}. In millimetres {units.SizeText(1)}, " +
                $"in {units.AlternativeUnitEn} {units.SizeText(units.AlternativeScaleToMm)}. Currently read as millimetres.");
        }
        else if (units.NeedsConfirmation)
        {
            string chosen = Math.Abs(units.AppliedScaleToMm - 1) < 1e-12 ? "mm"
                : Math.Abs(units.AppliedScaleToMm - units.AlternativeScaleToMm) < 1e-12 ? units.AlternativeUnit
                : "×" + units.AppliedScaleToMm.ToString("0.######", CultureInfo.InvariantCulture);
            string chosenEn = chosen == units.AlternativeUnit ? units.AlternativeUnitEn : chosen;
            yield return new(ImportSeverity.Info, "UNITS_CONFIRMED", $"Ühik kinnitatud: {chosen} ({header}).", $"Unit confirmed: {chosenEn} ({headerEn}).");
        }
        double largest = Math.Max(part.WidthMm, part.HeightMm);
        if ((!units.NeedsConfirmation || units.Confirmed) && !DxfUnitsDecision.Plausible(largest))
            yield return new(ImportSeverity.Warning, "UNUSUAL_SIZE",
                FormattableString.Invariant($"Detaili mõõdud {part.WidthMm:0.##} × {part.HeightMm:0.##} mm on ebatavalised. Kontrolli ühikut ja joonist."),
                FormattableString.Invariant($"The part dimensions {part.WidthMm:0.##} × {part.HeightMm:0.##} mm are unusual. Check the unit and the drawing."));
    }

    /// <summary>Findings travel with the part (and the project file) through SourceMeta.</summary>
    private static void WriteMeta(DxfParseResult result)
    {
        var meta = result.Part.SourceMeta;
        var units = result.Units!;
        meta["dxf_insunits"] = units.InsUnits;
        meta["units_confirmed"] = !units.NeedsConfirmation || units.Confirmed;
        if (Math.Abs(units.AppliedScaleToMm - 1.0) > 1e-12)
            meta["unit_scale"] = units.AppliedScaleToMm.ToString("0.######", CultureInfo.InvariantCulture);
        meta["import_status"] = result.IsBlocked ? "blocked" : result.NeedsAttention ? "warning" : "ok";
        meta["import_diagnostics"] = string.Join("\n", result.Diagnostics
            .OrderByDescending(d => d.Severity).Select(d => d.ToString()));
    }
}
