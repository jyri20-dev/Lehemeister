using System.Collections.Immutable;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>Immutable draft and prepared geometry snapshot. Each Part access returns a detached deep copy.</summary>
public sealed record DocumentExportTarget
{
    private readonly string? _partJson;
    public DocumentPartDraft Draft { get; }
    public string VisibleName { get; }
    public string RelativePath { get; }
    public ImmutableArray<string> Errors { get; }
    public Part? PreparedPart => _partJson is null ? null : JsonSerializer.Deserialize<Part>(_partJson);
    internal DocumentExportTarget(DocumentPartDraft draft, string visibleName, string relativePath, Part? part, ImmutableArray<string> errors)
    {
        Draft = draft; VisibleName = visibleName; RelativePath = relativePath; Errors = errors;
        _partJson = part is null ? null : JsonSerializer.Serialize(part);
    }
}

public sealed record DocumentExportPlan
{
    public string Destination { get; }
    public string PreviewSessionName { get; }
    public ImmutableArray<DocumentExportTarget> Targets { get; }
    public ImmutableArray<string> Errors { get; }
    public bool IsValid => Errors.IsEmpty && !Targets.IsEmpty;
    internal DocumentExportPlan(string destination, string sessionName, ImmutableArray<DocumentExportTarget> targets,
        ImmutableArray<string> errors)
        => (Destination, PreviewSessionName, Targets, Errors) = (destination, sessionName, targets, errors);
}

public enum DocumentExportPartStatus { Verified, Failed, Cancelled }
public sealed record DocumentExportPartResult(DocumentPartDraft Draft, string FilePath,
    DocumentExportPartStatus Status, bool FileWritten, bool WriterVerified, bool IndependentReadbackVerified, string? Error);
public sealed record DocumentExportReport(string? SessionDirectory, string? ReportPath,
    ImmutableArray<DocumentExportPartResult> Results, ImmutableArray<string> Errors, bool Cancelled)
{
    public bool Completed => !Cancelled && Errors.IsEmpty && !Results.IsEmpty
        && Results.All(r => r.Status == DocumentExportPartStatus.Verified && r.FileWritten && r.WriterVerified && r.IndependentReadbackVerified);
    public string VerificationOrigin => "PreparedDxfExportService writer check + independent netDxf reopen/DocumentDxfVerification";
}

/// <summary>Failinime reegel väljastpoolt (Calculaatoris DXF korrastaja <c>CleanName</c>/<c>NameProblem</c>: 12 märki detaili nimele ja
/// failinime põhiosale; laiend ja <c>_2TK</c> ei loe). Probleem ei lühenda nime vaikselt, vaid blokeerib detaili, kuni operaator nime parandab.</summary>
public sealed record DocumentFileNameRule(Func<string, string> Clean, Func<string, string?> Problem);

public sealed class DocumentExportService
{
    /// <summary>Paksuseta kinnitatud detailide kaust (sama mis korrastajal); kalkulatsioon ja tootmine nõuavad paksust.</summary>
    public const string NoThicknessFolder = "Paksuseta";
    /// <summary>Plaani vea eesliide, kui nimi rikub <see cref="DocumentFileNameRule"/>; järel on reegli enda põhjus.</summary>
    public const string NameRuleError = "Part name breaks the naming rule: ";
    private readonly IProgress<DocumentExportPartResult>? _progress;
    private readonly DocumentFileNameRule? _names;
    /// <param name="progress">Called from the export worker after recording a result. Progress&lt;T&gt; may post asynchronously.</param>
    /// <param name="names">Optional part name rule; null keeps only the Windows filename checks.</param>
    public DocumentExportService(IProgress<DocumentExportPartResult>? progress = null, DocumentFileNameRule? names = null)
        => (_progress, _names) = (progress, names);

    /// <param name="includeQuantity">Kogus failinimesse (<c>_2TK</c>) ainult operaatori valikul, nagu korrastajas; puuduv kogus ei ole kunagi 1.</param>
    public DocumentExportPlan Plan(string destination, IReadOnlyList<DocumentPartDraft> drafts, bool includeQuantity = false)
    {
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(drafts);
        var errors = ImmutableArray.CreateBuilder<string>();
        var targets = ImmutableArray.CreateBuilder<DocumentExportTarget>();
        string sessionName = NewSessionName();
        string fullDestination = destination;
        try
        {
            if (string.IsNullOrWhiteSpace(destination)) throw new ArgumentException("Choose an export destination.");
            fullDestination = Path.GetFullPath(destination);
            if (File.Exists(fullDestination)) errors.Add("Export destination is an existing file.");
            if (Path.Combine(fullDestination, sessionName, "report.json").Length > 240)
                errors.Add("The session/report path exceeds 240 UTF-16 units; choose a shorter destination.");
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException)
        { errors.Add("Invalid export destination: " + ex.Message); }
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var input in drafts)
        {
            var draft = input ?? new DocumentPartDraft();
            var itemErrors = new List<string>();
            string visible = draft.Metadata?.Name ?? "";
            try { visible = visible.Normalize(NormalizationForm.FormC); }
            catch (ArgumentException) { itemErrors.Add("Name contains invalid Unicode."); }
            string cleaned = visible;
            if (_names is not null)
            {
                cleaned = _names.Clean(visible);
                if (_names.Problem(cleaned) is { } problem) itemErrors.Add(NameRuleError + problem);
            }
            string safe = string.Concat(cleaned.Select(c => c < 32 || "<>:\"/\\|?*".Contains(c) ? '_' : c));
            if (string.IsNullOrWhiteSpace(safe)) itemErrors.Add("Filename is empty.");
            if (safe.EndsWith(' ') || safe.EndsWith('.')) itemErrors.Add("Filename ends in a space or dot; correct the mapping.");
            string stem = safe.Split('.')[0];
            if (IsReserved(stem)) itemErrors.Add("Filename is a reserved Windows device name; correct the mapping.");
            int? quantity = draft.Metadata?.Quantity;
            string filename = safe + (includeQuantity && quantity is { } q ? "_" + q.ToString(CultureInfo.InvariantCulture) + "TK" : "") + ".dxf";
            double? thickness = draft.Metadata?.ThicknessMm;
            string folder = thickness is { } t && double.IsFinite(t) && t > 0
                ? t.ToString("R", CultureInfo.InvariantCulture) + "mm" : NoThicknessFolder;
            string relative = Path.Combine(folder, filename);
            if (!paths.Add(relative)) itemErrors.Add("Case-insensitive filename collision; correct the mapping.");
            if (!ids.Add(draft.Id)) itemErrors.Add("Duplicate document part identity.");
            try
            {
                if (Path.Combine(fullDestination, sessionName, relative).Length > 240)
                    itemErrors.Add("Final file path exceeds 240 UTF-16 units; correct the mapping.");
            }
            catch (ArgumentException ex) { itemErrors.Add(ex.Message); }
            Part? prepared = null;
            try
            {
                // The geometry bridge enforces policy beyond confirmation fingerprint identity.
                prepared = new DocumentPartGeometry().MakeConfirmedPart(draft, requireThickness: false);
                draft = JsonSerializer.Deserialize<DocumentPartDraft>(JsonSerializer.Serialize(draft, DocumentJson.Options), DocumentJson.Options)!;
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or JsonException)
            { itemErrors.Add(ex.Message); }
            targets.Add(new(draft, visible, relative, prepared, [..itemErrors]));
            foreach (string error in itemErrors) errors.Add($"{draft.Id}: '{visible}' → '{relative}': {error}");
        }
        if (drafts.Count == 0) errors.Add("No document parts selected for export.");
        return new(fullDestination, sessionName, targets.ToImmutable(), errors.ToImmutable());
    }

    public Task<DocumentExportReport> ExportAsync(DocumentExportPlan plan, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(plan);
        // Do not pass ct to Task.Run: even already-cancelled requests need a truthful per-item report.
        return Task.Run(() => Export(plan, ct));
    }

    private DocumentExportReport Export(DocumentExportPlan plan, CancellationToken ct)
    {
        if (!plan.IsValid || ct.IsCancellationRequested)
        {
            bool cancelled = ct.IsCancellationRequested;
            return new(null, null, plan.Targets.Select(t => new DocumentExportPartResult(t.Draft, "",
                cancelled ? DocumentExportPartStatus.Cancelled : DocumentExportPartStatus.Failed, false, false, false,
                cancelled ? "Export cancelled before session reservation." : string.Join(Environment.NewLine, plan.Errors))).ToImmutableArray(), plan.Errors, cancelled);
        }
        string session;
        try { session = ReserveSession(plan.Destination); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception)
        {
            return new(null, null, plan.Targets.Select(t => new DocumentExportPartResult(t.Draft, "",
                DocumentExportPartStatus.Failed, false, false, false, ex.Message)).ToImmutableArray(), [ex.Message], false);
        }
        var results = ImmutableArray.CreateBuilder<DocumentExportPartResult>();
        var errors = ImmutableArray.CreateBuilder<string>();
        foreach (var target in plan.Targets)
        {
            string final = Path.Combine(session, target.RelativePath);
            string staging = Path.Combine(session, ".work", Guid.NewGuid().ToString("N") + ".dxf");
            bool writerVerified = false, written = false, readbackVerified = false;
            var status = DocumentExportPartStatus.Failed;
            string? error = null;
            try
            {
                ct.ThrowIfCancellationRequested();
                Directory.CreateDirectory(Path.GetDirectoryName(final)!);
                Directory.CreateDirectory(Path.GetDirectoryName(staging)!);
                var prepared = target.PreparedPart ?? throw new InvalidDataException("Missing prepared snapshot.");
                PreparedDxfExportService.Export(staging, [prepared]);
                writerVerified = true;
                DocumentDxfVerification.Verify(prepared, DocumentDxfVerification.Read(staging), new());
                ct.ThrowIfCancellationRequested();
                // The legacy writer keeps its overwrite behaviour; only its private staging path is passed to it.
                File.Move(staging, final, overwrite: false);
                written = true;
                readbackVerified = true;
                status = DocumentExportPartStatus.Verified;
            }
            catch (OperationCanceledException) { status = DocumentExportPartStatus.Cancelled; error = "Export cancelled."; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
            { error = ex.Message; }
            finally
            {
                try { if (File.Exists(staging)) File.Delete(staging); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { errors.Add("Staging cleanup: " + ex.Message); }
            }
            var result = new DocumentExportPartResult(target.Draft, final, status, written, writerVerified, readbackVerified, error);
            results.Add(result);
            try { _progress?.Report(result); }
            catch (Exception ex) { errors.Add("Progress observer failed: " + ex.Message); }
        }
        string reportPath = Path.Combine(session, "report.json");
        var report = new DocumentExportReport(session, reportPath, results.ToImmutable(), errors.ToImmutable(), ct.IsCancellationRequested);
        string reportTemp = Path.Combine(session, ".report.json.tmp");
        try
        {
            File.WriteAllText(reportTemp, JsonSerializer.Serialize(report));
            File.Move(reportTemp, reportPath, overwrite: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            errors.Add("Report could not be saved: " + ex.Message);
            report = report with { Errors = errors.ToImmutable() };
        }
        finally
        {
            try { if (File.Exists(reportTemp)) File.Delete(reportTemp); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { report = report with { Errors = report.Errors.Add("Report cleanup: " + ex.Message) }; }
        }
        return report;
    }

    private static bool IsReserved(string name)
    {
        string upper = name.ToUpperInvariant();
        return upper is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$"
            || upper.Length == 4 && (upper.StartsWith("COM", StringComparison.Ordinal) || upper.StartsWith("LPT", StringComparison.Ordinal))
                && "123456789¹²³".Contains(upper[3]);
    }

    private static string NewSessionName() => "Puhastatud_" + DateTime.UtcNow.ToString("yyyyMMdd_HHmmss_fff", CultureInfo.InvariantCulture)
        + "_" + Guid.NewGuid().ToString("N");

    private static string ReserveSession(string destination)
    {
        Directory.CreateDirectory(destination);
        for (int attempt = 0; attempt < 16; attempt++)
        {
            string path = Path.Combine(destination, NewSessionName());
            // Directory.CreateDirectory silently accepts an existing directory. Native mkdir must succeed exclusively.
            bool created = OperatingSystem.IsWindows() ? CreateDirectoryWindows(path, IntPtr.Zero) : MakeDirectoryUnix(path, 448) == 0;
            if (created) return path;
            int error = Marshal.GetLastPInvokeError();
            if (error != (OperatingSystem.IsWindows() ? 183 : 17)) throw new IOException("Cannot reserve export session.", new Win32Exception(error));
        }
        throw new IOException("Cannot reserve a new exclusive export session.");
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateDirectoryW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateDirectoryWindows(string path, IntPtr securityAttributes);
    [DllImport("libc", EntryPoint = "mkdir", SetLastError = true)]
    private static extern int MakeDirectoryUnix([MarshalAs(UnmanagedType.LPUTF8Str)] string path, uint mode);
}
