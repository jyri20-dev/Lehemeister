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
    DrawingHints? Hints = null, string Version = "", int ModelEntities = 0, int DxfEntities = 0, string Repair = "");

/// <summary>Local DWG conversion into a private workspace; never modifies the source.</summary>
public static class DwgConversionService
{
    /// <summary>Largest DWG read; ACadSharp reads the whole file into memory and cannot be interrupted, and a damaged
    /// file can claim far more than it holds. The same limit as for the DXF scale analysis.</summary>
    public const long MaxFileBytes = 50_000_000;
    private const string StandardModelSpaceName = "*Model_Space";

    /// <summary>The program that converts in a child process (see <see cref="DwgConversionChild"/>): the application itself when this code runs in
    /// it, null elsewhere (tests, tools), where the conversion runs in-process. A test can point it at <c>Calculaator.exe</c>.</summary>
    public static string? ChildExecutable { get; set; } = DefaultChildExecutable();

    /// <summary>Memory the converter child may use before it is stopped, in MB; null = a share of the free memory of the computer (60 %, 768–3072 MB).</summary>
    public static int? ChildMemoryLimitMb { get; set; }

    private static string? DefaultChildExecutable()
    {
        try
        {
            var entry = System.Reflection.Assembly.GetEntryAssembly();
            string? path = Environment.ProcessPath;
            return entry != null && entry == typeof(DwgConversionService).Assembly && path != null && File.Exists(path) ? path : null;
        }
        catch (Exception) { return null; }
    }

    private static long MemoryLimitBytes()
    {
        if (ChildMemoryLimitMb is int fixedMb) return fixedMb * 1_048_576L;
        var memory = AppLogger.SystemMemory();
        long mb = memory is { } m ? (long)Math.Clamp(m.FreeMb * 0.6, 768, 3072) : 1536;
        return mb * 1_048_576L;
    }

    public static async Task<DwgConversion> ConvertAsync(string source, string workspace, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!File.Exists(source)) throw new FileNotFoundException("DWG-faili ei leitud.", source);
        long size = new FileInfo(source).Length;
        if (size > MaxFileBytes)
            throw new InvalidDataException(string.Create(CultureInfo.InvariantCulture,
                $"DWG-fail on liiga suur ({size / 1e6:0.#} MB, piir {MaxFileBytes / 1_000_000} MB). Salvesta CAD-programmist väiksem DXF."));
        Directory.CreateDirectory(workspace);
        if (ChildExecutable is { } executable)
        {
            try { return await DwgConversionChild.ConvertAsync(executable, source, workspace, MemoryLimitBytes(), ct).ConfigureAwait(false); }
            catch (DwgConversionChild.StartFailure ex)
            {
                // The converter process could not be started (a blocked program, a missing file): the conversion is not given up, it runs here as before.
                AppLogger.Log("Puhastaja", "DWG teisendusprotsessi ei saanud käivitada, teisendan selles protsessis: " + ex.Message);
            }
        }
        // The CAD reader cannot be stopped from outside, so the work runs on its own task and the caller stops waiting at once
        // when the time limit or "Peata" cancels; a late failure of the abandoned task is observed and not left unhandled.
        var work = Task.Run(() => ConvertInProcess(source, workspace, ct), CancellationToken.None);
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

    /// <summary>The text of a failed DWG conversion in the row of the cleaner: a short Estonian reason (vigane / kärbitud / ei ole DWG) and what to do, never the
    /// English text of the .NET exception. The exception itself (type, message, stack) is written to app.log by whoever catches it
    /// (<see cref="DwgConversionChild"/> hands it over as <c>Details</c>, the batch cleaner logs the exception it gets).</summary>
    public static string FailureMessage(Exception ex, string source)
    {
        if (ex is DrawingFileLockedException || ex is IOException io && DrawingFileAccess.IsSharingViolation(io)) return DrawingFileLockedException.MessageEt;
        string reason = ClassifyFailure(ex, source) switch
        {
            DwgDamage.NotDwg => "fail ei ole DWG-fail (päis puudub või on tundmatu)",
            DwgDamage.Truncated => "fail on kärbitud (lõpp puudub, nt katkenud kopeerimine)",
            DwgDamage.Damaged => "fail on vigane",
            _ => "fail võib olla vigane või sisaldada toetamata CAD-objekte"
        };
        return $"DWG teisendamine ebaõnnestus: {reason}. Vajadusel salvesta CAD-programmist DXF.";
    }

    /// <summary>The conversion itself, in this process (the converter child calls it; so do tests and tools).</summary>
    internal static DwgConversion ConvertInProcess(string source, string workspace, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var warnings = new List<string>(); var errors = new List<string>(); var styleNotices = new List<string>();
        void Notification(object sender, NotificationEventArgs e)
        {
            ct.ThrowIfCancellationRequested();
            if (IsDimensionStyleNotice(e.Message)) styleNotices.Add(e.Message);
            else if (e.NotificationType is NotificationType.Error or NotificationType.NotSupported or NotificationType.NotImplemented)
                errors.Add(e.Message);
            else if (e.NotificationType == NotificationType.Warning) warnings.Add(e.Message);
        }
        CadDocument doc;
        try { doc = DwgReader.Read(source, Notification); }
        catch (OutOfMemoryException ex)
        {
            AppLogger.LogOutOfMemory("Puhastaja", ex, "DWG lugemine: " + source);
            throw new InvalidDataException("DWG lugemiseks ei jätkunud mälu. Sulge teised programmid ja proovi uuesti või salvesta CAD-programmist väiksem DXF.", ex);
        }
        ct.ThrowIfCancellationRequested();
        if (errors.Count > 0) throw new InvalidDataException("DWG-d ei saanud täielikult lugeda. Ekspordi CAD-programmist DXF: " + string.Join(" · ", errors.Distinct().Take(4)));
        string version = doc.Header.VersionString ?? "";
        bool dimensionsReliable = !DimensionStyleFailureAffectsDimensions(styleNotices);
        if (styleNotices.Count > 0)
            AppLogger.Log("Puhastaja", $"DWG mõõdustiili märkused ({(dimensionsReliable ? "ei puuduta mõõte" : "puudutavad mõõte")}): " + string.Join(" | ", styleNotices.Distinct().Take(4)));
        if (!dimensionsReliable)
            warnings.Add("DWG mõõdustiili ei saanud lugeda. Kontuure saab puhastada, kuid tegelik mõõt tuleb käsitsi kontrollida. " + styleNotices.First());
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
        int written = Write(doc, target, errors, Notification, ct);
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
            written = Write(CopyModelSpace(doc, ct), target, errors, Notification, ct);
            expected = doc.ModelSpace.Entities.Count(e => e is not Viewport and not Dimension);
            repair = "koopia";
            AppLogger.Log("Puhastaja", $"DWG versioon {version}: mudeliruumi plokk '{originalName}' {(standardName ? "on standardne" : "ei ole standardne")}, DXF-i ENTITIES-es oli {firstWritten} olemit, mudeliruumis {modelEntities}: {copyReason}; parandus: koopia (→ DXF {written}).");
        }
        if (modelEntities > 0 && written * 2 < expected)
            throw new InvalidDataException($"DWG teisendus ei andnud geomeetriat (DWG versioon {version}: mudeliruumis {modelEntities} olemit, DXF-i jõudis {written}). Salvesta CAD-programmist DXF.");
        if (modelEntities == 0)
            throw new InvalidDataException($"DWG mudeliruum on tühi (DWG versioon {version}). Joonis võib olla paberiruumis; salvesta CAD-programmist DXF mudeliruumi geomeetriaga.");
        if (repair == "standardnimi")
            AppLogger.Log("Puhastaja", $"DWG versioon {version}: mudeliruumi plokk oli '{originalName}' (ei ole standardne); parandus: standardnimi ({modelEntities} olemit → DXF {written}).");
        if (written < expected)
            warnings.Add($"DWG teisendus kirjutas {written} olemit {expected}-st; kontrolli, et detaili osa ei puudu.");
        return new DwgConversion(target, warnings.Distinct().ToList(), dimensionsReliable, hints, version, modelEntities, written, repair);
    }

    private static int Write(CadDocument document, string target, List<string> errors, NotificationEventHandler notification, CancellationToken ct)
    {
        errors.Clear();
        try { DxfWriter.Write(target, document, false, null, notification); }
        catch (OutOfMemoryException ex)
        {
            AppLogger.LogOutOfMemory("Puhastaja", ex, "DWG → DXF kirjutamine");
            throw new InvalidDataException("DWG teisendamiseks ei jätkunud mälu. Sulge teised programmid ja proovi uuesti.", ex);
        }
        ct.ThrowIfCancellationRequested();
        if (errors.Count > 0) throw new InvalidDataException("DWG teisenduses on toetamata elemendid. Ekspordi CAD-programmist DXF: " + string.Join(" · ", errors.Distinct().Take(4)));
        if (!File.Exists(target) || new FileInfo(target).Length == 0) throw new InvalidDataException("DWG teisendus ei loonud DXF-i.");
        return CountEntities(target, ct);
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
        if (skipped > 0) AppLogger.Log("Puhastaja", $"DWG koopia jättis {skipped} olemit vahele (ei saanud uude dokumenti lisada).");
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
