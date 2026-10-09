using System.Globalization;
using System.Threading;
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
    public async Task<Part> ImportAsync(string filePath, CancellationToken cancellationToken = default)
        => (await ParseAsync(filePath, null, cancellationToken).ConfigureAwait(false)).Part;

    public Task<DxfParseResult> ParseAsync(string filePath, DxfImportOptions? options = null, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            throw new ArgumentException("DXF failitee puudub.", nameof(filePath));
        if (!File.Exists(filePath))
            throw new FileNotFoundException("DXF faili ei leitud.", filePath);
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

        var collector = new DxfGeometryCollector(scale, report, cancellationToken);
        collector.AddModelSpace(entities);
        DxfLayerPolicy.TakeBackIfNothingCut(collector, report, cancellationToken, closeTol);
        if (collector.Paths.Count == 0)
            throw new InvalidDataException(NoGeometryMessage(report));

        var contours = DxfContourBuilder.Build(collector.Paths, cancellationToken, closeTol);
        if (DxfLayerPolicy.TakeBackOutline(collector, contours, report))
            contours = DxfContourBuilder.Build(collector.Paths, cancellationToken, closeTol);
        if (contours.Rings.Count == 0 && contours.OpenChains.Count == 0)
            throw new InvalidDataException(FormattableString.Invariant(
                $"DXF-failis ei leitud lõikegeomeetriat: kõik jooned on lühemad kui {closeTol:0.##} mm."));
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

    // ─── Lugemine ─────────────────────────────────────────────────────────────

    private static (IEnumerable<EntityObject> Entities, int InsUnits) ReadEntities(string filePath, DxfReadReport report, CancellationToken ct)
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

        // netDxf reads AutoCAD 2000 and newer; everything older goes to the ASCII reader directly.
        if (version < DxfVersion.AutoCad2000)
        {
            var old = DxfAsciiReader.Read(filePath, report, ct);
            report.Extra.Add(new(ImportSeverity.Info, "OLD_VERSION",
                $"DXF-versioon {(old.Version.Length > 0 ? old.Version : "ilma päiseta")} loeti sisseehitatud lugejaga."));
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
                var own = DxfAsciiReader.Read(filePath, report, ct);
                report.Extra.Add(new(ImportSeverity.Info, "BUILTIN_READER", $"Failis on {lost}; loeti sisseehitatud lugejaga."));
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
                throw new InvalidDataException("DXF faili laadimine ebaõnnestus" + (failure != null ? $": {failure.Message}" : "."), failure);
            // Second chance with the ASCII reader; it reports every entity type it cannot read.
            var old = DxfAsciiReader.Read(filePath, report, ct);
            report.Extra.Add(new(ImportSeverity.Warning, "NETDXF_FAILED",
                $"netDxf ei suutnud faili lugeda ({failure?.Message ?? "tühi tulemus"}); kasutati sisseehitatud lugejat."));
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
        return (doc.Entities.All.ToList(), (int)doc.DrawingVariables.InsUnits);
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

    private static string NoGeometryMessage(DxfReadReport report)
    {
        // Missing or cyclic blocks and reader fallbacks explain an empty result better than the counts.
        var notes = report.Extra.Where(d => d.Severity != ImportSeverity.Info).Select(d => d.Message).ToList();
        var parts = new List<string>();
        if (report.ExcludedLayers.Count > 0) parts.Add("mitte-lõikekihtidel: " + DxfReadReport.List(report.ExcludedLayers));
        if (report.HiddenLayers.Count > 0) parts.Add("peidetud kihtidel: " + DxfReadReport.List(report.HiddenLayers));
        if (report.IgnoredEntities.Count > 0) parts.Add("mitte-lõikeobjektid: " + DxfReadReport.List(report.IgnoredEntities));
        if (report.UnsupportedEntities.Count > 0) parts.Add("toetamata: " + DxfReadReport.List(report.UnsupportedEntities));
        if (report.FailedEntities.Count > 0) parts.Add("vigased: " + DxfReadReport.List(report.FailedEntities));
        if (report.NonPlanar > 0) parts.Add($"3D-objekte: {report.NonPlanar}");
        if (report.PaperSpace > 0) parts.Add($"paberiruumis (joonise lehel) objekte: {report.PaperSpace}");
        return "DXF-failis ei leitud lõikegeomeetriat."
            + (parts.Count > 0 ? " Leitud " + string.Join("; ", parts) + "." : "")
            + (notes.Count > 0 ? " " + string.Join(" ", notes) : "")
            + (parts.Count == 0 && notes.Count == 0 ? " Fail on tühi." : "");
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
                $"Ühtegi suletud kontuuri ei leitud ({contours.OpenChains.Count} avatud joont). Nestingus kasutatakse ümbritsevat ristkülikut {size}."));
        else if (openOutside > 0)
            diagnostics.Add(new(ImportSeverity.Blocking, "INCOMPLETE_GEOMETRY",
                $"Detaili välispiir ei ole suletud: {openOutside} avatud joont ulatub suletud kontuuridest välja. " +
                $"Nestingus kasutatakse ümbritsevat ristkülikut {size}; lõikepikkus ja pindala ei ole usaldusväärsed."));
        if (openInside > 0)
            diagnostics.Add(new(ImportSeverity.Warning, "OPEN_CONTOUR",
                FormattableString.Invariant($"{openInside} avatud joont detaili sees, kokku {openInsideLength:0.#} mm: arvestatud lõikepikkusesse, nestingu kujus ei ole. ") +
                "Kontrolli, kas need on lõiked, märgistus või painutusjooned."));
        if (contours.BranchNodes > 0)
            diagnostics.Add(new(ImportSeverity.Warning, "BRANCHED_CONTOUR",
                $"Jooned hargnevad kontuuril {contours.BranchNodes} kohas (nt painutus- või abijoon puutub kontuuri). Välispiiriks võeti välimine kontuur."));
        if (contours.Crossings > 0)
            diagnostics.Add(new(ImportSeverity.Blocking, "CONTOURS_CROSS",
                $"Suletud kontuurid lõikuvad üksteisega {contours.Crossings} kohas (nt kattuvad detailid või enda peale keerduv kontuur). " +
                $"Nestingus kasutatakse ümbritsevat ristkülikut {size}; pindala ei ole usaldusväärne. Paranda joonis."));
        if (trustRings && outerCount > 1)
            diagnostics.Add(new(ImportSeverity.Warning, "MULTIPLE_OUTER",
                $"Failis on {outerCount} eraldi välispiiri. Kas need on eraldi detailid või joonise vaated/raam?"));
        if (trustRings && islands > 0)
            diagnostics.Add(new(ImportSeverity.Warning, "ISLAND",
                $"{islands} kontuuri asub augu sees. Kas joonisel on raam või mitu detaili üksteise sees?"));
        if (contours.DuplicateSegments > 0 || contours.DuplicateRings > 0)
            diagnostics.Add(new(ImportSeverity.Info, "DUPLICATES_REMOVED",
                FormattableString.Invariant($"Topelt- ja kattuvad jooned eemaldati: {contours.DuplicateSegments} lõiku ({contours.DuplicateLength:0.#} mm)") +
                (contours.DuplicateRings > 0 ? $", {contours.DuplicateRings} kontuuri." : ".")));
        if (contours.StubsRemoved > 0)
            diagnostics.Add(new(ImportSeverity.Info, "STUBS_REMOVED",
                FormattableString.Invariant($"Eemaldati {contours.StubsRemoved} lühikest otsa või täppi (kuni {closeTol:0.##} mm, kokku {contours.StubLength:0.###} mm).")));
        if (contours.GapsClosed > 0)
            diagnostics.Add(new(ImportSeverity.Info, "GAPS_CLOSED",
                FormattableString.Invariant($"Suleti {contours.GapsClosed} pilu (suurim {contours.MaxGapClosed:0.###} mm, lubatud kuni {closeTol:0.##} mm).")));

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
            yield return new(ImportSeverity.Blocking, "NON_PLANAR", $"{r.NonPlanar} objekti ei ole XY-tasandis (3D) ja jäi importimata.");
        if (r.FailedEntities.Count > 0)
            yield return new(ImportSeverity.Blocking, "ENTITY_FAILED",
                $"Neid objekte ei õnnestunud teisendada: {DxfReadReport.List(r.FailedEntities)}. Kontuur võib olla puudulik.");
        if (r.UnsupportedEntities.Count > 0)
            yield return new(ImportSeverity.Warning, "UNSUPPORTED_ENTITY",
                $"Toetamata geomeetria jäi importimata: {DxfReadReport.List(r.UnsupportedEntities)}. Detail võib olla puudulik.");
        if (r.SmoothedPolylines > 0)
            yield return new(ImportSeverity.Info, "SMOOTHED_POLYLINE",
                $"{r.SmoothedPolylines} silutud polüjoonel (PEDIT Spline) puudusid sobituspunktid; kõver arvutati B-splainina raamipunktide järgi.");
        if (r.FitPointSplines > 0)
            yield return new(ImportSeverity.Warning, "FIT_SPLINE",
                $"{r.FitPointSplines} splainil puuduvad kontrollpunktid; kasutati sobituspunkte murdjoonena.");
        if (r.UnknownLayers.Count > 0)
            yield return new(ImportSeverity.Info, "LAYER_UNKNOWN",
                $"Lõikeks loeti tundmatu tähendusega kihid: {DxfReadReport.List(r.UnknownLayers)}. Kontrolli, et need ei ole mõõt-, tekst- ega painutusjooned.");
        if (r.ExcludedLayers.Count > 0)
            yield return new(ImportSeverity.Info, "LAYER_EXCLUDED",
                $"Mitte-lõikekihid jäeti välja (mõõdud, tekst, painutus, raam): {DxfReadReport.List(r.ExcludedLayers)}.");
        if (r.HiddenLayers.Count > 0)
            yield return new(ImportSeverity.Info, "LAYER_HIDDEN",
                $"Välja lülitatud või külmutatud kihid jäeti välja: {DxfReadReport.List(r.HiddenLayers)}.");
        if (r.HiddenEntities > 0)
            yield return new(ImportSeverity.Info, "ENTITY_HIDDEN", $"{r.HiddenEntities} nähtamatut objekti jäeti välja.");
        if (r.PaperSpace > 0)
            yield return new(ImportSeverity.Info, "PAPER_SPACE", $"{r.PaperSpace} paberiruumi objekti jäeti välja.");
        if (r.IgnoredEntities.Count > 0)
            yield return new(ImportSeverity.Info, "IGNORED_ENTITIES",
                $"Mitte-lõikeobjektid jäeti välja: {DxfReadReport.List(r.IgnoredEntities)}.");
    }

    private static IEnumerable<ImportDiagnostic> UnitDiagnostics(DxfUnitsDecision units, Part part)
    {
        string header = units.InsUnits == 0 ? "$INSUNITS puudub (ühikuta)" : $"$INSUNITS = {units.InsUnits} ({units.DeclaredUnit})";
        if (units.NeedsConfirmation && !units.Confirmed)
        {
            yield return new(ImportSeverity.Blocking, "UNITS_UNCONFIRMED",
                $"Ühik vajab kinnitust: {header}. Millimeetritena {units.SizeText(1)}, " +
                $"{units.AlternativeUnit} {units.SizeText(units.AlternativeScaleToMm)}. Praegu loetud millimeetritena.");
        }
        else if (units.NeedsConfirmation)
        {
            string chosen = Math.Abs(units.AppliedScaleToMm - 1) < 1e-12 ? "mm"
                : Math.Abs(units.AppliedScaleToMm - units.AlternativeScaleToMm) < 1e-12 ? units.AlternativeUnit
                : "×" + units.AppliedScaleToMm.ToString("0.######", CultureInfo.InvariantCulture);
            yield return new(ImportSeverity.Info, "UNITS_CONFIRMED", $"Ühik kinnitatud: {chosen} ({header}).");
        }
        double largest = Math.Max(part.WidthMm, part.HeightMm);
        if ((!units.NeedsConfirmation || units.Confirmed) && !DxfUnitsDecision.Plausible(largest))
            yield return new(ImportSeverity.Warning, "UNUSUAL_SIZE",
                FormattableString.Invariant($"Detaili mõõdud {part.WidthMm:0.##} × {part.HeightMm:0.##} mm on ebatavalised. Kontrolli ühikut ja joonist."));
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
