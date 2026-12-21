using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using ACadSharp;
using ACadSharp.Entities;
using ACadSharp.IO;
using FinestSteelCalculator.Infrastructure.Services;

namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>Result of a local DWG → DXF conversion. <see cref="Hints"/> is what the DWG itself says about its scale and layout
/// (read before the document is written), <see cref="ModelEntities"/> and <see cref="DxfEntities"/> the entity counts before and after
/// (top-level entities: the vertices of a polyline and the attributes of an insert belong to it and are not counted).
/// <see cref="Repair"/> says what the conversion had to do for the DXF to hold the model space: "" = nothing (the normal case),
/// "standardnimi" = the R13/R14 model space block name was replaced by the standard spelling, "koopia" = the entities were copied into a new document.</summary>
public sealed record DwgConversion(string DxfPath, IReadOnlyList<string> Warnings, bool DimensionsReliable = true,
    DrawingHints? Hints = null, string Version = "", int ModelEntities = 0, int DxfEntities = 0, string Repair = "",
    int SkippedEntities = 0, int SkippedSolids = 0);

/// <summary>Local DWG conversion into a private workspace; never modifies the source.</summary>
public static class DwgConversionService
{
    /// <summary>Largest DWG read; ACadSharp reads the whole file into memory and cannot be interrupted, and a damaged
    /// file can claim far more than it holds. The same limit as for the DXF scale analysis.</summary>
    public const long MaxFileBytes = 50_000_000;
    private const string StandardModelSpaceName = "*Model_Space";

    /// <summary>The program that converts in a child process (see <see cref="DwgConversionChild"/>). Null by default: the conversion runs in-process (tests, tools, a host that
    /// has no converter program). 2.7.30 (E4): set by the host to its own executable, which calls <see cref="DwgConversionChild.RunChild"/> when it is started with
    /// <see cref="DwgConversionChild.Switch"/> (Calculaator: Calculaator.exe, see DrawingPrepHost; the cleaner: DrawingPrep.Worker.exe). A test can point it at any such program.</summary>
    public static string? ChildExecutable { get; set; }

    /// <summary>Memory the converter child may use before it is stopped, in MB; null = a share of the free memory of the computer (60 %, 768–3072 MB).</summary>
    public static int? ChildMemoryLimitMb { get; set; }

    /// <summary>For tests only: called with the document right after it was read (in-process conversion), so that a test can add the objects a real CAD file carries
    /// (VisualStyle, ProxyObject, proxy entities ...) to a synthetic DWG, which ACadSharp's own DWG writer does not write. Null in the application.</summary>
    public static Action<CadDocument>? AfterReadHook { get; set; }


    private static long MemoryLimitBytes()
    {
        if (ChildMemoryLimitMb is int fixedMb) return fixedMb * 1_048_576L;
        var memory = DrawingPrepLog.SystemMemory();
        long mb = memory is { } m ? (long)Math.Clamp(m.FreeMb * 0.6, 768, 3072) : 1536;
        return mb * 1_048_576L;
    }

    /// <param name="language">The language of the texts of errors and warnings (<see cref="DwgTexts"/>); null = the language of the interface at the moment of the call.
    /// The converter child gets it as an argument (the child itself has no settings).</param>
    public static async Task<DwgConversion> ConvertAsync(string source, string workspace, CancellationToken ct, string? language = null)
    {
        language ??= DwgTexts.Language;
        ct.ThrowIfCancellationRequested();
        if (!File.Exists(source)) throw new FileNotFoundException(DwgTexts.T(DwgTexts.DwgMissing, language), source);
        long size = new FileInfo(source).Length;
        if (size > MaxFileBytes)
            throw DwgTexts.Invalid(DwgTexts.DwgTooLarge, language, (size / 1e6).ToString("0.#", CultureInfo.InvariantCulture), MaxFileBytes / 1_000_000);
        Directory.CreateDirectory(workspace);
        if (ChildExecutable is { } executable)
        {
            try { return await DwgConversionChild.ConvertAsync(executable, source, workspace, MemoryLimitBytes(), ct, language).ConfigureAwait(false); }
            catch (DwgConversionChild.StartFailure ex)
            {
                // The converter process could not be started (a blocked program, a missing file): the conversion is not given up, it runs here as before.
                DrawingPrepLog.Log("Puhastaja", "DWG teisendusprotsessi ei saanud käivitada, teisendan selles protsessis: " + ex.Message);
            }
        }
        // The CAD reader cannot be stopped from outside, so the work runs on its own task and the caller stops waiting at once
        // when the time limit or "Peata" cancels; a late failure of the abandoned task is observed and not left unhandled.
        var work = Task.Run(() => ConvertInProcess(source, workspace, ct, language), CancellationToken.None);
        try { return await work.WaitAsync(ct).ConfigureAwait(false); }
        catch (OperationCanceledException)
        {
            _ = work.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously);
            throw;
        }
    }

    /// <summary>Why a DWG could not be read, as far as the exception and the file's first bytes tell.</summary>
    public enum DwgDamage { Unknown, NotDwg, Truncated, Damaged }

    /// <summary>Sorts the failure of the DWG reader (ACadSharp, which trusts the file and fails with whatever .NET exception the damage happens to cause)
    /// into the three reasons the operator can act on: not a DWG at all (the file does not start with the version mark "AC" + 4 digits, or is shorter than it),
    /// cut off (the reader ran out of file) and damaged (the sizes or numbers inside are impossible). Anything else stays <see cref="DwgDamage.Unknown"/>.</summary>
    public static DwgDamage ClassifyFailure(Exception ex, string source)
    {
        try
        {
            using var stream = DrawingFileAccess.OpenRead(source);
            var head = new byte[6];
            int n = stream.Read(head, 0, head.Length);
            if (n < head.Length || head[0] != (byte)'A' || head[1] != (byte)'C' || !head.Skip(2).All(b => b is >= (byte)'0' and <= (byte)'9')) return DwgDamage.NotDwg;
        }
        catch (Exception probe) when (probe is IOException or UnauthorizedAccessException) { /* the header cannot be read: the exception alone decides */ }
        return ex switch
        {
            EndOfStreamException => DwgDamage.Truncated,
            ArgumentException or IndexOutOfRangeException or OverflowException or NullReferenceException or InvalidCastException or FormatException => DwgDamage.Damaged,
            _ => DwgDamage.Unknown
        };
    }

    /// <summary>The text of a failed DWG conversion in the row of the cleaner: a short reason (vigane / kärbitud / ei ole DWG; damaged / truncated / not a DWG) in the language of
    /// the interface and what to do, never the English text of the .NET exception. The exception itself (type, message, stack) is written to app.log by whoever catches it
    /// (<see cref="DwgConversionChild"/> hands it over as <c>Details</c>, the batch cleaner logs the exception it gets).</summary>
    public static string FailureMessage(Exception ex, string source, string? language = null)
    {
        language ??= DwgTexts.Language;
        if (ex is DrawingFileLockedException || ex is IOException io && DrawingFileAccess.IsSharingViolation(io))
            return language == "en" ? DrawingFileLockedException.MessageEn : DrawingFileLockedException.MessageEt;
        string reason = DwgTexts.T(ClassifyFailure(ex, source) switch
        {
            DwgDamage.NotDwg => DwgTexts.ReasonNotDwg,
            DwgDamage.Truncated => DwgTexts.ReasonTruncated,
            DwgDamage.Damaged => DwgTexts.ReasonDamaged,
            _ => DwgTexts.ReasonUnknown
        }, language);
        return DwgTexts.Fmt(DwgTexts.ConversionFailed, language, reason);
    }

    /// <summary>The conversion itself, in this process (the converter child calls it; so do tests and tools).</summary>
    internal static DwgConversion ConvertInProcess(string source, string workspace, CancellationToken ct, string? language = null)
    {
        language ??= DwgTexts.Language;
        ct.ThrowIfCancellationRequested();
        var warnings = new List<string>(); var styleNotices = new List<string>();
        var notices = new Notices(ct);
        var errors = notices.Errors;
        void Notification(object sender, NotificationEventArgs e)
        {
            ct.ThrowIfCancellationRequested();
            if (IsDimensionStyleNotice(e.Message)) styleNotices.Add(e.Message);
            else if (e.NotificationType is NotificationType.Error or NotificationType.NotSupported or NotificationType.NotImplemented) notices.Sort(e.Message);
            else if (e.NotificationType == NotificationType.Warning)
            {
                // 2.7.30 (check of E4): ACadSharp 3.8.0 says "ACadSharp.Entities.Hatch does not implement IDxfClassDefined" for a type it has no class record for (seen with R14 and some newer files).
                // It is about the CLASSES section, never about cut geometry, and the row would show a technical English line for it (3 % of a sample of drawings): to the log instead.
                if (Notices.IsClassRecordNotice(e.Message)) notices.ClassRecords.Add(e.Message["ACadSharp.".Length..e.Message.IndexOf(" does not implement", StringComparison.Ordinal)]);
                else warnings.Add(e.Message);
            }
        }
        CadDocument doc;
        try { doc = DwgReader.Read(source, Notification); }
        catch (OutOfMemoryException ex)
        {
            DrawingPrepLog.LogOutOfMemory("Puhastaja", ex, "DWG lugemine: " + source);
            throw new InvalidDataException(DwgTexts.T(DwgTexts.ReadMemory, language), ex);
        }
        ct.ThrowIfCancellationRequested();
        if (errors.Count > 0) throw DwgTexts.Invalid(DwgTexts.ReadErrors, language, string.Join(" · ", errors.Distinct().Take(4)));
        if (notices.ReadSkipped.Count > 0)
        {
            DrawingPrepLog.Log("Puhastaja", $"DWG lugemisel jäeti {notices.ReadSkipped.Count} mitte-geomeetria teadet vahele: " + string.Join(" | ", notices.ReadSkipped.Distinct().Take(4)));
            warnings.Add(DwgTexts.Fmt(DwgTexts.ReadSkipped, language, notices.ReadSkipped.Count));
        }
        AfterReadHook?.Invoke(doc);
        string version = doc.Header.VersionString ?? "";
        bool dimensionsReliable = !DimensionStyleFailureAffectsDimensions(styleNotices);
        if (styleNotices.Count > 0)
            DrawingPrepLog.Log("Puhastaja", $"DWG mõõdustiili märkused ({(dimensionsReliable ? "ei puuduta mõõte" : "puudutavad mõõte")}): " + string.Join(" | ", styleNotices.Distinct().Take(4)));
        if (!dimensionsReliable)
            warnings.Add(DwgTexts.Fmt(DwgTexts.StyleNotRead, language, styleNotices.First()));
        var hints = DwgDimensionScale.Read(doc, ct);
        hints.StylesReadable = dimensionsReliable;
        int modelEntities = doc.ModelSpace.Entities.Count(e => e is not Viewport);

        string target = Path.Combine(workspace, "dwg-converted.dxf");
        // R13/R14 files name the model space block "*MODEL_SPACE"; the DXF writer does not recognise that spelling as the model space,
        // writes its geometry into BLOCKS and leaves ENTITIES empty (ACadSharp 3.7.1). The standard spelling fixes that and keeps
        // everything else of the document (blocks, dimension styles, layer properties); if it cannot be set, or ENTITIES stays
        // short anyway, the model space entities are copied into a fresh document that has the standard name.
        string originalName = doc.ModelSpace.Name;
        bool standardName = string.Equals(originalName, StandardModelSpaceName, StringComparison.Ordinal);
        string repair = "";
        if (!standardName && UseStandardSpaceNames(doc)) repair = "standardnimi";
        int written = Write(doc, target, notices, Notification, ct, language);
        int expected = modelEntities;
        // ENTITIES must hold the model space and nothing else (the entities are counted as the model space counts them: the vertices of a
        // polyline and the attributes of an insert are no entities of their own): less than half of it is the R14 fault, more than it is another
        // space leaking in. Only then the entities are copied into a new document; the log line names the reason that was really there.
        string copyReason = "";
        if (modelEntities > 0)
        {
            if (written * 2 < modelEntities)
                copyReason = standardName ? "ENTITIES jäi mudeliruumist lühemaks" : repair.Length > 0 ? "ENTITIES jäi lühikeseks ka pärast nime parandamist" : "nime ei saanud parandada ja ENTITIES jäi lühikeseks";
            else if (written > modelEntities)
                copyReason = "ENTITIES-es on mudeliruumist rohkem olemeid, teise ruumi olemid on sisse sattunud";
        }
        if (copyReason.Length > 0)
        {
            int firstWritten = written;
            written = Write(CopyModelSpace(doc, ct), target, notices, Notification, ct, language);
            expected = doc.ModelSpace.Entities.Count(e => e is not Viewport and not Dimension);
            repair = "koopia";
            DrawingPrepLog.Log("Puhastaja", $"DWG versioon {version}: mudeliruumi plokk '{originalName}' {(standardName ? "on standardne" : "ei ole standardne")}, DXF-i ENTITIES-es oli {firstWritten} olemit, mudeliruumis {modelEntities}: {copyReason}; parandus: koopia (→ DXF {written}).");
        }
        if (modelEntities > 0 && written * 2 < expected - notices.SkippedSolids.Count)
            throw DwgTexts.Invalid(DwgTexts.NoGeometry, language, version, modelEntities, written);
        if (modelEntities == 0)
            throw DwgTexts.Invalid(DwgTexts.ModelSpaceEmpty, language, version);
        if (repair == "standardnimi")
            DrawingPrepLog.Log("Puhastaja", $"DWG versioon {version}: mudeliruumi plokk oli '{originalName}' (ei ole standardne); parandus: standardnimi ({modelEntities} olemit → DXF {written}).");
        if (written < expected)
            warnings.Add(DwgTexts.Fmt(DwgTexts.WrittenFewer, language, written, expected));
        warnings.AddRange(notices.Warnings);
        if (notices.ClassRecords.Count > 0)
            DrawingPrepLog.Log("Puhastaja", $"DWG: {notices.ClassRecords.Distinct().Count()} olemitüübil puudub klassikirje (ACadSharp \"does not implement IDxfClassDefined\"; lõikegeomeetriat see ei puuduta): " + Summary(notices.ClassRecords));
        return new DwgConversion(target, MergeRepeated(warnings, language), dimensionsReliable, hints, version, modelEntities, written, repair,
            notices.SkippedEntities.Count, notices.SkippedSolids.Count);
    }

    private static readonly Regex Digits = new(@"\d+", RegexOptions.CultureInvariant);

    /// <summary>The same warning over and over, with only a number (a handle) different, becomes one line with a count: a real drawing had 7852 "Invalid entity ... Wipeout with handle N"
    /// and the tooltip of the row was a wall of them. Messages that occur fewer than three times are kept as they are; the order is that of the first occurrence.</summary>
    internal static List<string> MergeRepeated(IEnumerable<string> messages, string? language)
    {
        var distinct = messages.Distinct().ToList();
        // the key of a message: its numbers (handles) are one "N"; a dictionary entry that was not found (a layer state, a plot style: the name differs every time) is one line too
        static string Key(string m) => m.StartsWith("Entry not found ", StringComparison.Ordinal) && m.Contains(" for dictionary ", StringComparison.Ordinal)
            ? "Entry not found N for dictionary N" : Digits.Replace(m, "N");
        var groups = distinct.GroupBy(Key).ToDictionary(g => g.Key, g => g.Count());
        var result = new List<string>(); var done = new HashSet<string>();
        foreach (string m in distinct)
        {
            string key = Key(m);
            if (groups[key] < 3) { result.Add(m); continue; }
            if (done.Add(key)) result.Add(DwgTexts.Fmt(DwgTexts.WarningRepeated, language, key, groups[key]));
        }
        return result;
    }

    private static int Write(CadDocument document, string target, Notices notices, NotificationEventHandler notification, CancellationToken ct, string? language)
    {
        notices.Errors.Clear(); notices.SkippedEntities.Clear(); notices.SkippedObjects.Clear(); notices.SkippedSolids.Clear();
        notices.Writing = true;
        try { DxfWriter.Write(target, document, false, null, notification); }
        catch (OutOfMemoryException ex)
        {
            DrawingPrepLog.LogOutOfMemory("Puhastaja", ex, "DWG → DXF kirjutamine");
            throw new InvalidDataException(DwgTexts.T(DwgTexts.WriteMemory, language), ex);
        }
        finally { notices.Writing = false; }
        ct.ThrowIfCancellationRequested();
        if (notices.SkippedObjects.Count > 0)
            DrawingPrepLog.Log("Puhastaja", $"DXF-i kirjutamisel jäeti {notices.SkippedObjects.Count} mitte-geomeetria objekti vahele (ei kanna lõikegeomeetriat): " + Summary(notices.SkippedObjects));
        if (notices.SkippedEntities.Count > 0)
        {
            DrawingPrepLog.Log("Puhastaja", $"DXF-i kirjutamisel jäeti {notices.SkippedEntities.Count} proxy-/tabeliolemit vahele: " + Summary(notices.SkippedEntities));
            notices.Warnings.Add(DwgTexts.Fmt(DwgTexts.WriteSkippedEntities, language, notices.SkippedEntities.Count, Summary(notices.SkippedEntities)));
        }
        // 2.7.31 (Jüri 21.10, vastus 16): a region, a 3D solid or another entity the writer cannot write no longer refuses the whole file. It is left out, the 2D contours of the rest of
        // the drawing are taken and the row is orange until the operator has checked that the cut contour is still there.
        if (notices.SkippedSolids.Count > 0)
        {
            DrawingPrepLog.Log("Puhastaja", $"DXF-i kirjutamisel jäeti {notices.SkippedSolids.Count} 3D-/Region-olemit välja: " + Summary(notices.SkippedSolids));
            notices.Warnings.Add(DwgTexts.Fmt(DwgTexts.WriteSkippedSolids, language, notices.SkippedSolids.Count, Summary(notices.SkippedSolids)));
        }
        if (notices.Errors.Count > 0)
        {
            // an entity type the writer cannot write and that may be cut geometry (a region, a 3D solid) is named as such; anything else keeps the general text
            var distinct = notices.Errors.Distinct().ToList();
            if (distinct.All(e => EntityNotice.IsMatch(e)))
                throw DwgTexts.Invalid(DwgTexts.WriteUnsupportedEntity, language, string.Join(", ", distinct.Select(e => EntityNotice.Match(e).Groups[1].Value).Distinct().Take(4)));
            throw DwgTexts.Invalid(DwgTexts.WriteUnsupported, language, string.Join(" · ", distinct.Take(4)));
        }
        if (!File.Exists(target) || new FileInfo(target).Length == 0) throw DwgTexts.Invalid(DwgTexts.NoDxfCreated, language);
        return CountEntities(target, ct);
    }

    private static string Summary(List<string> names) => string.Join(", ", names.GroupBy(n => n).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).Take(6)
        .Select(g => g.Count() > 1 ? $"{g.Key} ×{g.Count()}" : g.Key));

    private static readonly Regex ObjectNotice = new(@"^Object not implemented\s*:?\s*ACadSharp\.Objects\.([\w\.]+)\s*$", RegexOptions.CultureInvariant);
    private static readonly Regex EntityNotice = new(@"^Entity type not implemented\s+(?:ACadSharp\.Entities\.)?([\w\.]+)\s*$", RegexOptions.CultureInvariant);
    private static readonly Regex SymbolTableDuplicate = new(@"^\[AcDbSymbolTable\]\s+the entry .+ already exists\s*$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    private static readonly Regex PartListRead = new(@"^Could not read ACMPART\w*\b", RegexOptions.CultureInvariant);
    private static readonly Regex ClassRecordNotice = new(@"^ACadSharp\.[\w\.]+ does not implement IDxfClassDefined\s*$", RegexOptions.CultureInvariant);

    /// <summary>Entity types the DXF writer cannot write and that are not cut geometry: the picture a third-party CAD add-on left behind (proxy) and
    /// the table of a title block. They are left out with a warning. Any other entity the writer cannot write (a region, a 3D solid) is left out as well since 2.7.31, counted apart
    /// (<see cref="Notices.SkippedSolids"/>): it may be a real contour, so the row asks the operator to check the contours.</summary>
    internal static readonly string[] SkippableEntities = { "ProxyEntity", "TableEntity" };

    /// <summary>What the reader and the writer of ACadSharp say, sorted: the notices that decide the fate of the file and the ones that are only about
    /// the objects around the geometry. 2.7.29: until then every "not implemented" and every "error" stopped the file, and ACadSharp's DXF writer
    /// reports VisualStyle (nearly every DWG of 2007 or later), DimensionAssociation, ProxyObject and a few others as "Object not implemented" - 98 % of a
    /// real corpus of 4736 drawings was refused for that. An object (as opposed to an entity) is a non-graphical record (styles, dictionaries,
    /// associations) and never carries a cut line.</summary>
    public sealed class Notices(CancellationToken ct)
    {
        public List<string> Errors { get; } = new();
        /// <summary>Non-geometry objects the DXF writer skipped (type names).</summary>
        public List<string> SkippedObjects { get; } = new();
        /// <summary>Proxy and table entities the DXF writer skipped (type names).</summary>
        public List<string> SkippedEntities { get; } = new();
        /// <summary>Other entities the DXF writer could not write and left out (type names: Region, Solid3D ...; 2.7.31).</summary>
        public List<string> SkippedSolids { get; } = new();
        /// <summary>Read errors that are about tables and part lists, not about geometry (the messages).</summary>
        public List<string> ReadSkipped { get; } = new();
        public List<string> Warnings { get; } = new();
        /// <summary>Types ACadSharp has no class record for (type names; see <see cref="IsClassRecordNotice"/>).</summary>
        public List<string> ClassRecords { get; } = new();
        /// <summary>True while the DXF writer runs (the same notice has another meaning there than in the reader).</summary>
        public bool Writing { get; set; }

        /// <summary>ACadSharp's remark "ACadSharp.&lt;type&gt; does not implement IDxfClassDefined": the type has no record in the CLASSES section. Harmless for the geometry.</summary>
        public static bool IsClassRecordNotice(string message) => ClassRecordNotice.IsMatch(message);

        public void Sort(string message)
        {
            ct.ThrowIfCancellationRequested();
            if (Writing)
            {
                if (ObjectNotice.Match(message) is { Success: true } o) { SkippedObjects.Add(o.Groups[1].Value); return; }
                if (EntityNotice.Match(message) is { Success: true } e) { (SkippableEntities.Contains(e.Groups[1].Value, StringComparer.Ordinal) ? SkippedEntities : SkippedSolids).Add(e.Groups[1].Value); return; }
            }
            else if (SymbolTableDuplicate.IsMatch(message) || PartListRead.IsMatch(message)) { ReadSkipped.Add(message); return; }
            Errors.Add(message);
        }
    }

    /// <summary>Sets the standard spelling of the model space block name ("*Model_Space"). ACadSharp lets a default entry's name change only
    /// through its private field; false when that field is not there (another ACadSharp version). The paper space block keeps its R14 spelling
    /// on purpose: with the standard name the writer puts the paper space entities (a second copy of the views) into ENTITIES as well.</summary>
    private static bool UseStandardSpaceNames(CadDocument doc)
    {
        try
        {
            var field = typeof(ACadSharp.Tables.TableEntry).GetField("name", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            if (field == null || field.FieldType != typeof(string)) return false;
            field.SetValue(doc.ModelSpace, StandardModelSpaceName);
            return string.Equals(doc.ModelSpace.Name, StandardModelSpaceName, StringComparison.Ordinal);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return false; }
    }

    /// <summary>A new document (default tables, standard model space name) with copies of the cut-relevant model space entities of
    /// <paramref name="doc"/>. Dimensions are left out: the importer ignores them (the scale was read from the original document),
    /// and a copied dimension brings its display block along, whose generated name can collide in the new document.</summary>
    private static CadDocument CopyModelSpace(CadDocument doc, CancellationToken ct)
    {
        var fresh = new CadDocument();
        fresh.Header.InsUnits = doc.Header.InsUnits;
        int skipped = 0;
        foreach (var entity in doc.ModelSpace.Entities)
        {
            ct.ThrowIfCancellationRequested();
            if (entity is Viewport or Dimension) continue;
            try { fresh.ModelSpace.Entities.Add((Entity)entity.Clone()); }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or NullReferenceException) { skipped++; }
        }
        if (skipped > 0) DrawingPrepLog.Log("Puhastaja", $"DWG koopia jättis {skipped} olemit vahele (ei saanud uude dokumenti lisada).");
        return fresh;
    }

    /// <summary>Number of entities in the ENTITIES section of an ASCII DXF, counted the way the model space counts them: viewports are not counted,
    /// and neither are the records that belong to the entity before them (the VERTEX records and the SEQEND of a POLYLINE, the ATTRIB records and
    /// the SEQEND of an INSERT). A polyline of 40 vertices is one entity, not 42 records.</summary>
    internal static int CountEntities(string dxfPath, CancellationToken ct = default)
    {
        using var reader = new StreamReader(dxfPath);
        bool entities = false, expectName = false;
        int count = 0; long pairs = 0;
        while (reader.ReadLine() is string codeText)
        {
            if (reader.ReadLine() is not string value) break;
            if (codeText.Trim() == "0")
            {
                value = value.Trim();
                if (value == "SECTION") expectName = true;
                else if (value == "ENDSEC") entities = false;
                else if (entities && value is not ("VIEWPORT" or "VERTEX" or "ATTRIB" or "SEQEND")) count++;
            }
            else if (expectName && codeText.Trim() == "2") { entities = value.Trim() == "ENTITIES"; expectName = false; }
            if ((++pairs & 0x3FF) == 0) ct.ThrowIfCancellationRequested();
        }
        return count;
    }

    internal static bool IsDimensionStyleNotice(string message)
        => IsDimensionStyleReadFailure(message) || DimensionStyleReference.IsMatch(message);

    internal static bool IsDimensionStyleReadFailure(string message)
        => message.StartsWith("Could not read DIMSTYLE with handle:", StringComparison.OrdinalIgnoreCase);

    private static readonly Regex FailedStyle = new(@"Could not read DIMSTYLE with handle:\s*(\d+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex DimensionStyleReference = new(@"DimensionStyle table reference with handle:\s*(\d+)\b.*?not found for\s+(\S+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline);

    /// <summary>True only when a dimension style that could not be read is used by a DIMENSION: the reader names the object that
    /// referred to it ("… not found for ACadSharp.Entities.Leader"). A leader's style is no reason to doubt the dimensions.</summary>
    internal static bool DimensionStyleFailureAffectsDimensions(IEnumerable<string> notices)
    {
        var list = notices.ToList();
        var failed = list.Select(n => FailedStyle.Match(n)).Where(m => m.Success).Select(m => m.Groups[1].Value).ToHashSet();
        if (failed.Count == 0) return false;
        return list.Select(n => DimensionStyleReference.Match(n))
            .Any(m => m.Success && failed.Contains(m.Groups[1].Value) && m.Groups[2].Value.Contains("Dimension", StringComparison.OrdinalIgnoreCase));
    }
}
