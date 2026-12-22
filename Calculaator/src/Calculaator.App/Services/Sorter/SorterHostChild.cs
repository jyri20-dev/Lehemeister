using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using FinestSteelCalculator.SorterEngine;

namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>Sorteerija S1: Jüri DXF korrastaja reeglimootor (DxfSorter.Core, pin'itud koopia third-party\dxfsorter, kompileeritud
/// Calculaator.SorterHost projektist) lapsprotsessis <c>Calculaator.exe --sorter-host &lt;päring&gt; &lt;vanema protsessi id&gt;</c>.
/// See on ainus Calculaatori fail, mis näeb DxfSorter.* tüüpe. Põhjus: korrastaja <c>Drawing</c> ei ole tühistatav ja DWG lugeja ei
/// ole mälupiiriga; protsessi saab tappa (aeg, mälu, „Tühista”) ja krahh ei vii Calculaatorit kaasa. Testides (ilma Calculaator.exe-ta)
/// jookseb sama kood protsessisiseselt.
/// <para>Kaks käsku: <c>analyze</c> (joonise detailid, olek ja märkused) ja <c>export</c> (valitud detailid antud nimedega eraldi DXF-failideks
/// paksuse kaustadesse, nagu korrastaja väljund). Mõlemad loevad joonise uuesti; tulemus on sama, sest Core on deterministlik.</para>
/// <para>S2: mõlemad kordavad enne tööd dialoogis tehtud kontuurivalikud (<see cref="SorterRequest.Choices"/>). Eelvaade ja valik käivad püsiva
/// sessiooni kaudu (<c>--sorter-host --session</c>, <see cref="SorterSessionEngine"/>, <see cref="SorterSession"/>).</para></summary>
public static class SorterHostChild
{
    public const string Switch = "--sorter-host";

    private static readonly JsonSerializerOptions Json = new() { NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals };

    /// <summary>Lapsprotsessi algus (DrawingPrepHost moodulialustajast, enne akent): loeb päringu, täidab selle ja kirjutab vastuse.
    /// Väljumiskood 0 = vastus kirjutatud, 4 = vanem on kadunud, 9 = ootamatu viga.</summary>
    public static int RunChild(string requestPath, int parentProcess)
    {
        try
        {
            StartParentWatch(parentProcess);
            var request = JsonSerializer.Deserialize<SorterRequest>(File.ReadAllText(requestPath), Json) ?? throw new InvalidDataException("Tühi päring.");
            var response = Execute(request);
            File.WriteAllText(request.ResultPath, JsonSerializer.Serialize(response, Json));
            return 0;
        }
        catch (Exception) { return 9; }
    }

    /// <summary>Täidab päringu selles protsessis. Ei viska: lugemise ja salvestamise vead on vastuses.</summary>
    public static SorterResponse Execute(SorterRequest request)
    {
        var response = new SorterResponse { Engine = EngineVersion };
        var drawing = OpenDrawing(request.Source, request.Workspace, response);
        if (drawing == null) return response;
        try
        {
            response.Failed.AddRange(ReplayChoices(drawing, request.Choices));
            if (request.Op == SorterRequest.ExportOp) Export(drawing, request, response);
            else Describe(drawing, response);
            response.Warnings.AddRange(drawing.Warnings);
        }
        catch (Exception ex)
        {
            response.Status = SorterFileStatus.Unreadable;
            response.Error = ex is InvalidDataException or FileNotFoundException or IOException or ArgumentException ? ex.Message : ex.GetType().Name + ": " + ex.Message;
            response.Details = ex.ToString();
        }
        return response;
    }

    /// <summary>Loeb joonise (DWG teisendatakse ajutiseks DXF-iks, mis kustutatakse kohe pärast lugemist). Null = ei saanud lugeda, olek ja põhjus on
    /// <paramref name="response"/>-s; muidu on olek <see cref="SorterFileStatus.Labelled"/>.</summary>
    internal static Drawing? OpenDrawing(string source, string workspace, SorterResponse response)
    {
        string? converted = null;
        try
        {
            if (!File.Exists(source)) throw new FileNotFoundException("Joonist ei leitud: " + source);
            string input = source;
            if (Drawing.IsDwgFile(source))
            {
                Directory.CreateDirectory(workspace);
                converted = Path.Combine(workspace, "dwg-" + Guid.NewGuid().ToString("N")[..8] + ".dxf");
                string reason = "", skipped = "", skippedGeometry = "";
                if (!NativeDwgConversion.TryConvertForExtraction(source, converted, ref reason, ref skipped, ref skippedGeometry))
                {
                    response.Status = SorterFileStatus.Unreadable;
                    response.Error = string.IsNullOrWhiteSpace(reason) ? "DWG-joonist ei saanud lugeda." : reason;
                    return null;
                }
                response.DwgSkipped = NativeDwgConversion.DescribeSkipped(skipped, skippedGeometry);
                response.DwgSkippedGeometry = skippedGeometry != null;
                input = converted;
            }
            Drawing drawing;
            try { drawing = new Drawing(input); }
            catch (InvalidDataException ex) when (ex.Message.StartsWith("Ei leitud ", StringComparison.Ordinal))
            {
                response.Status = SorterFileStatus.NoLabels;
                response.Error = ex.Message;
                return null;
            }
            response.Status = SorterFileStatus.Labelled;
            return drawing;
        }
        catch (Exception ex)
        {
            response.Status = SorterFileStatus.Unreadable;
            response.Error = ex is InvalidDataException or FileNotFoundException or IOException or ArgumentException ? ex.Message : ex.GetType().Name + ": " + ex.Message;
            response.Details = ex.ToString();
            return null;
        }
        finally
        {
            if (converted != null) try { File.Delete(converted); } catch (Exception) { }
        }
    }

    internal static void DescribeWithChoices(Drawing drawing, IEnumerable<SorterContourChoice> choices, SorterResponse response)
    {
        response.Failed.AddRange(ReplayChoices(drawing, choices));
        Describe(drawing, response);
        response.Warnings.AddRange(drawing.Warnings);
    }

    /// <summary>S2 sessiooni lapsprotsess (<c>--sorter-host --session &lt;vanem&gt;</c>): üks JSON-rida sisse, üks rida <see cref="SessionPrefix"/>-iga välja,
    /// kuni <c>quit</c> või sisendi lõpp. Muu väljund (kui seda peaks tekkima) läheb tühja.</summary>
    public static int RunSession(int parentProcess)
    {
        try
        {
            StartParentWatch(parentProcess);
            using var input = new StreamReader(Console.OpenStandardInput(), new System.Text.UTF8Encoding(false));
            using var output = new StreamWriter(Console.OpenStandardOutput(), new System.Text.UTF8Encoding(false)) { AutoFlush = true };
            Console.SetOut(TextWriter.Null);
            var engine = new SorterSessionEngine();
            while (input.ReadLine() is { } line)
            {
                var request = JsonSerializer.Deserialize<SorterSessionRequest>(line, Json);
                if (request == null || request.Op == SorterSessionRequest.QuitOp) break;
                output.WriteLine(SessionPrefix + JsonSerializer.Serialize(engine.Handle(request), Json));
            }
            return 0;
        }
        catch (Exception) { return 9; }
    }

    public const string SessionSwitch = "--session", SessionPrefix = "@sorter ";

    internal static JsonSerializerOptions JsonOptions => Json;

    private static void Describe(Drawing drawing, SorterResponse response)
    {
        for (int i = 0; i < drawing.Parts.Count; i++) response.Parts.Add(PartInfo(drawing, i));
    }

    internal static SorterPartInfo PartInfo(Drawing drawing, int i)
    {
        var p = drawing.Parts[i];
        return new SorterPartInfo
        {
            Index = i, Name = p.Name ?? "", OriginalName = p.OriginalName ?? p.Name ?? "", Quantity = p.Quantity, Thickness = p.Thickness,
            Status = p.Status ?? "", Ready = p.IsReady, NeedsChoice = p.NeedsContourChoice, Note = p.Note, Entities = p.EntityCount,
            NameProblemOnly = (p.Status ?? "").StartsWith("Nimi ei sobi", StringComparison.Ordinal),
            Width = p.Bounds != null && double.IsFinite(p.Bounds.MaxX - p.Bounds.MinX) ? p.Bounds.MaxX - p.Bounds.MinX : 0,
            Height = p.Bounds != null && double.IsFinite(p.Bounds.MaxY - p.Bounds.MinY) ? p.Bounds.MaxY - p.Bounds.MinY : 0,
            ChosenManually = p.ContourChosenManually,
            LabelX = double.IsFinite(p.LabelX) ? p.LabelX : null, LabelY = double.IsFinite(p.LabelY) ? p.LabelY : null,
            Material = string.IsNullOrWhiteSpace(p.Material) ? null : p.Material, MaterialGrade = string.IsNullOrWhiteSpace(p.MaterialGrade) ? null : p.MaterialGrade,
            MaterialOrigin = string.IsNullOrWhiteSpace(p.Material) ? null : p.MaterialOrigin
        };
    }

    /// <summary>S2: operaatori kontuurivalikud (dialoogis klõpsuga) samas järjekorras uuesti Core'i <see cref="Drawing.ChooseContourAt"/> kaudu.
    /// Core on deterministlik: sama punkt annab sama kontuuri, nii jõuab valik ka eksporti, mis loeb joonise uuesti. Valiku ajal kehtib
    /// dialoogi nimi, kui see sobib (Core kontrollib nime enne valikut).</summary>
    private static List<SorterExportFailure> ReplayChoices(Drawing drawing, IEnumerable<SorterContourChoice> choices)
    {
        var failed = new List<SorterExportFailure>();
        foreach (var choice in choices)
        {
            var result = ChooseAt(drawing, choice.Index, choice.X, choice.Y, choice.Name);
            if (!result.Success) failed.Add(new SorterExportFailure { Index = choice.Index, Reason = result.Message });
        }
        return failed;
    }

    internal static ContourChoiceResult ChooseAt(Drawing drawing, int index, double x, double y, string? name)
    {
        if (index < 0 || index >= drawing.Parts.Count) return drawing.ChooseContourAt(null!, x, y);
        var part = drawing.Parts[index];
        if (!string.IsNullOrWhiteSpace(name))
        {
            string clean = Drawing.CleanName(name.Trim());
            if (Drawing.NameProblem(clean) == null) part.Name = clean;
        }
        return drawing.ChooseContourAt(part, x, y);
    }

    internal static List<SorterShape> ShapesOf(IEnumerable<DrawingShape> shapes) => shapes.Select(s => new SorterShape
    {
        Kind = (int)s.Kind, X1 = s.X1, Y1 = s.Y1, X2 = s.X2, Y2 = s.Y2, CenterX = s.CenterX, CenterY = s.CenterY, Radius = s.Radius,
        StartAngle = s.StartAngle, EndAngle = s.EndAngle, Closed = s.Closed,
        Vertices = s.Vertices.Count == 0 ? null : s.Vertices.SelectMany(v => new[] { v.X, v.Y, v.Bulge }).ToArray()
    }).ToList();

    /// <summary>Ainult päringus olevad detailid, päringu nimedega; ainult nimeprobleemiga detail saab parandatud nimega uuesti valmis
    /// olekut (nime kontroll on Core'i oma <see cref="Drawing.NameProblem"/>). Muud detailid jäetakse ekspordist välja.</summary>
    private static void Export(Drawing drawing, SorterRequest request, SorterResponse response)
    {
        var wanted = request.Parts.ToDictionary(x => x.Index);
        var byPart = new Dictionary<Part, int>();
        for (int i = 0; i < drawing.Parts.Count; i++)
        {
            var p = drawing.Parts[i];
            if (!wanted.TryGetValue(i, out var choice))
            {
                if (p.IsReady) p.Status = "Ei valitud";
                continue;
            }
            bool nameOnly = (p.Status ?? "").StartsWith("Nimi ei sobi", StringComparison.Ordinal);
            string name = Drawing.CleanName(choice.Name.Trim());
            string? problem = Drawing.NameProblem(name);
            if (problem != null)
            {
                response.Failed.Add(new SorterExportFailure { Index = i, Reason = "Nimi ei sobi: " + problem });
                if (p.IsReady) p.Status = "Nimi ei sobi: " + problem;
                continue;
            }
            if (!p.IsReady && !nameOnly)
            {
                response.Failed.Add(new SorterExportFailure { Index = i, Reason = p.Status ?? "" });
                continue;
            }
            p.Name = name;
            if (nameOnly) p.Status = Part.ReadyStatus;
            byPart[p] = i;
        }
        if (byPart.Count == 0) return;
        Directory.CreateDirectory(request.OutputFolder);
        var written = drawing.Export(request.OutputFolder, "", includeLabels: false, includeQuantity: false);
        var byStem = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string file in written)
            byStem[RelativeFolder(request.OutputFolder, file) + "|" + Path.GetFileNameWithoutExtension(file)] = file;
        foreach (var (part, index) in byPart)
        {
            // Korrastaja kaustapuu: [materjal/]paksus. Materjal tuleb Core'ist (Part.Material = kausta nimi), nii leitakse fail üles ka siis,
            // kui kaks materjali kasutavad sama nime ja paksust.
            string folder = part.Thickness == null ? Drawing.NoThicknessFolder : part.Thickness + "mm";
            if (!string.IsNullOrWhiteSpace(part.Material)) folder = part.Material + "/" + folder;
            if (part.IsReady && byStem.TryGetValue(folder + "|" + part.Name, out string? path))
                response.Files.Add(new SorterExportFile { Index = index, Path = path });
            else
                response.Failed.Add(new SorterExportFailure { Index = index, Reason = part.Status ?? "" });
        }
    }

    /// <summary>Faili kausta tee väljundkausta suhtes, kaldkriipsudega (<c>Corten/8mm</c>, <c>5mm</c>).</summary>
    private static string RelativeFolder(string root, string file)
        => Path.GetRelativePath(root, Path.GetDirectoryName(file) ?? root).Replace('\\', '/');

    /// <summary>Korrastaja nimereegel (12 märki, reserveeritud nimi, lõpu punkt/tühik); null = sobib. Puhas staatiline funktsioon, ei loe joonist.</summary>
    public static string? NameProblem(string name) => Drawing.NameProblem(name);

    /// <summary>Korrastaja failinime puhastus („/” ja „\” → „-”, muud keelatud märgid → „_”).</summary>
    public static string CleanName(string name) => Drawing.CleanName(name);

    /// <summary>Mootori versioon (SourceMeta „sorter_engine”, logi).</summary>
    public static string EngineVersion => "DxfSorter.Core " + SorterSource.Commit;

    private static void StartParentWatch(int parentProcess)
    {
        if (parentProcess <= 0) return;
        var thread = new Thread(() =>
        {
            try
            {
                using var parent = Process.GetProcessById(parentProcess);
                parent.WaitForExit();
            }
            catch (Exception) { }
            Environment.Exit(4);
        }) { IsBackground = true, Name = "sorter-host parent watch" };
        thread.Start();
    }

    /// <summary>Täidab päringu lapsprotsessis (<paramref name="executable"/> = Calculaator.exe) või, kui see on null (testid), selles protsessis.
    /// Lapsprotsess tapetakse tühistamisel, mälupiiri või ajapiiri ületamisel; siis on vastuse olek <see cref="SorterFileStatus.Failed"/> põhjusega.</summary>
    public static async Task<SorterResponse> RunAsync(string? executable, SorterRequest request, long memoryLimitBytes, TimeSpan timeout, CancellationToken ct)
    {
        Directory.CreateDirectory(request.Workspace);
        if (executable == null)
            return await Task.Run(() => Execute(request), ct).ConfigureAwait(false);
        string requestPath = Path.Combine(request.Workspace, "sorter-request-" + Guid.NewGuid().ToString("N")[..8] + ".json");
        request.ResultPath = Path.ChangeExtension(requestPath, ".result.json");
        File.WriteAllText(requestPath, JsonSerializer.Serialize(request, Json));
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            WorkingDirectory = Path.GetDirectoryName(executable) ?? request.Workspace
        };
        foreach (var argument in new[] { Switch, requestPath, Environment.ProcessId.ToString(CultureInfo.InvariantCulture) }) start.ArgumentList.Add(argument);
        Process process;
        try { process = Process.Start(start) ?? throw new InvalidOperationException("Sorteerija protsess ei käivitunud."); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return new SorterResponse { Status = SorterFileStatus.Failed, Error = SorterTexts.Fmt(SorterTexts.HostStartFailed, ex.Message), Details = ex.ToString() };
        }
        using var owner = process;
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        void Kill() { try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch (Exception) { } }
        using var registration = ct.Register(Kill);
        var clock = Stopwatch.StartNew();
        long peak = 0;
        try
        {
            while (!process.HasExited)
            {
                ct.ThrowIfCancellationRequested();
                try { process.Refresh(); peak = Math.Max(peak, process.PrivateMemorySize64); } catch (Exception) { }
                if (peak > memoryLimitBytes)
                {
                    Kill();
                    return new SorterResponse { Status = SorterFileStatus.Failed, Error = SorterTexts.Fmt(SorterTexts.HostMemory, memoryLimitBytes / 1_048_576) };
                }
                if (clock.Elapsed > timeout)
                {
                    Kill();
                    return new SorterResponse { Status = SorterFileStatus.Failed, Error = SorterTexts.Fmt(SorterTexts.HostTimeout, (int)timeout.TotalSeconds) };
                }
                try { await Task.WhenAny(process.WaitForExitAsync(ct), Task.Delay(100, ct)).ConfigureAwait(false); }
                catch (OperationCanceledException) { Kill(); throw; }
            }
            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            try { await Task.WhenAll(output, errors).WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false); } catch (Exception) { }
            SorterResponse? response = null;
            try { if (File.Exists(request.ResultPath)) response = JsonSerializer.Deserialize<SorterResponse>(File.ReadAllText(request.ResultPath), Json); }
            catch (Exception ex) when (ex is JsonException or IOException) { }
            if (response != null) return response;
            return new SorterResponse { Status = SorterFileStatus.Failed, Error = SorterTexts.Fmt(SorterTexts.HostCrashed, process.ExitCode.ToString("X", CultureInfo.InvariantCulture)) };
        }
        finally
        {
            try { File.Delete(requestPath); } catch (Exception) { }
            try { File.Delete(request.ResultPath); } catch (Exception) { }
        }
    }
}

/// <summary>Sorteerija S2: üks joonis mälus dialoogi „Joonise detailid” eelvaate ja kontuuri valiku jaoks (<see cref="SorterSession"/> kas
/// lapsprotsessis <c>Calculaator.exe --sorter-host --session &lt;vanem&gt;</c> või testides selles protsessis). Käsud: <c>open</c> (loeb joonise,
/// kordab varasemad valikud, vastus = analüüs), <c>shapes</c> (kogu joonis, piirkast ja sildi punktid), <c>part-shapes</c>, <c>contour-at</c>
/// (Core'i <c>ContourShapesAt</c>, hõljutus) ja <c>choose</c> (Core'i <c>ChooseContourAt</c>). Ei viska.</summary>
public sealed class SorterSessionEngine
{
    private Drawing? _drawing;

    public SorterSessionResponse Handle(SorterSessionRequest request)
    {
        try
        {
            if (request.Op == SorterSessionRequest.OpenOp)
            {
                var analysis = new SorterResponse { Engine = SorterHostChild.EngineVersion };
                _drawing = SorterHostChild.OpenDrawing(request.Source, request.Workspace, analysis);
                if (_drawing != null) SorterHostChild.DescribeWithChoices(_drawing, request.Choices, analysis);
                return new SorterSessionResponse { Ok = _drawing != null, Error = analysis.Error, Analysis = analysis };
            }
            if (_drawing == null) return new SorterSessionResponse { Error = "Joonis ei ole avatud." };
            var drawing = _drawing;
            bool known = request.Index >= 0 && request.Index < drawing.Parts.Count;
            switch (request.Op)
            {
                case SorterSessionRequest.ShapesOp:
                    var e = drawing.Extent;
                    return new SorterSessionResponse
                    {
                        Ok = true, Shapes = SorterHostChild.ShapesOf(drawing.Shapes()), Extent = new[] { e.MinX, e.MinY, e.MaxX, e.MaxY },
                        SupportsChoice = drawing.SupportsContourChoice,
                        Labels = drawing.Parts.Select((p, i) => new SorterLabelPoint { Index = i, X = p.LabelX, Y = p.LabelY })
                            .Where(l => double.IsFinite(l.X) && double.IsFinite(l.Y)).ToList()
                    };
                case SorterSessionRequest.PartShapesOp:
                    return known ? new SorterSessionResponse { Ok = true, Shapes = SorterHostChild.ShapesOf(drawing.PartShapes(drawing.Parts[request.Index])) }
                        : new SorterSessionResponse { Error = "Detaili ei leitud sellest joonisest." };
                case SorterSessionRequest.ContourAtOp:
                    return new SorterSessionResponse { Ok = true, Shapes = SorterHostChild.ShapesOf(drawing.ContourShapesAt(request.X, request.Y)) };
                case SorterSessionRequest.ChooseOp:
                    var result = SorterHostChild.ChooseAt(drawing, request.Index, request.X, request.Y, request.Name);
                    return new SorterSessionResponse
                    {
                        Ok = result.Success, Message = result.Message, Part = known ? SorterHostChild.PartInfo(drawing, request.Index) : null,
                        Warnings = drawing.Warnings.ToList()
                    };
                default:
                    return new SorterSessionResponse { Error = "Tundmatu käsk: " + request.Op };
            }
        }
        catch (Exception ex)
        {
            return new SorterSessionResponse { Error = ex.GetType().Name + ": " + ex.Message };
        }
    }
}

public enum SorterFileStatus { Labelled, NoLabels, Unreadable, Failed }

public sealed class SorterRequest
{
    public const string AnalyzeOp = "analyze", ExportOp = "export";
    public string Op { get; set; } = AnalyzeOp;
    public string Source { get; set; } = "";
    public string Workspace { get; set; } = "";
    public string OutputFolder { get; set; } = "";
    public string ResultPath { get; set; } = "";
    public List<SorterExportChoice> Parts { get; set; } = new();
    /// <summary>S2: dialoogis klõpsuga valitud kontuurid, korratakse enne analüüsi või eksporti.</summary>
    public List<SorterContourChoice> Choices { get; set; } = new();
}

public sealed class SorterExportChoice
{
    public int Index { get; set; }
    public string Name { get; set; } = "";
}

/// <summary>Kontuuri valik: detail (indeks), klõpsu punkt joonise koordinaatides ja nimi valiku ajal.</summary>
public sealed class SorterContourChoice
{
    public int Index { get; set; }
    public double X { get; set; }
    public double Y { get; set; }
    public string? Name { get; set; }
}

public sealed class SorterSessionRequest
{
    public const string OpenOp = "open", ShapesOp = "shapes", PartShapesOp = "part-shapes", ContourAtOp = "contour-at", ChooseOp = "choose", QuitOp = "quit";
    public string Op { get; set; } = OpenOp;
    public string Source { get; set; } = "";
    public string Workspace { get; set; } = "";
    public int Index { get; set; } = -1;
    public double X { get; set; }
    public double Y { get; set; }
    public string? Name { get; set; }
    public List<SorterContourChoice> Choices { get; set; } = new();
}

public sealed class SorterSessionResponse
{
    public bool Ok { get; set; }
    public string? Error { get; set; }
    /// <summary><c>choose</c>: Core'i selgitus (edu korral hoiatus, muidu põhjus, miks valik ei õnnestunud).</summary>
    public string? Message { get; set; }
    public SorterResponse? Analysis { get; set; }
    public List<SorterShape> Shapes { get; set; } = new();
    /// <summary>MinX, MinY, MaxX, MaxY (joonis ja sildid).</summary>
    public double[]? Extent { get; set; }
    public List<SorterLabelPoint> Labels { get; set; } = new();
    public bool SupportsChoice { get; set; }
    public SorterPartInfo? Part { get; set; }
    public List<string> Warnings { get; set; } = new();
}

/// <summary>Core'i <c>DrawingShape</c> kuvamiseks. Kind: 0 LINE, 1 ARC (nurgad kraadides vastupäeva), 2 CIRCLE, 3 polüjoon; Vertices = x, y, bulge järjest.</summary>
public sealed class SorterShape
{
    public int Kind { get; set; }
    public double X1 { get; set; }
    public double Y1 { get; set; }
    public double X2 { get; set; }
    public double Y2 { get; set; }
    public double CenterX { get; set; }
    public double CenterY { get; set; }
    public double Radius { get; set; }
    public double StartAngle { get; set; }
    public double EndAngle { get; set; }
    public bool Closed { get; set; }
    public double[]? Vertices { get; set; }
}

public sealed class SorterLabelPoint
{
    public int Index { get; set; }
    public double X { get; set; }
    public double Y { get; set; }
}

public sealed class SorterResponse
{
    public SorterFileStatus Status { get; set; } = SorterFileStatus.Failed;
    public string? Error { get; set; }
    public string? Details { get; set; }
    public string Engine { get; set; } = "";
    public string? DwgSkipped { get; set; }
    public bool DwgSkippedGeometry { get; set; }
    public List<SorterPartInfo> Parts { get; set; } = new();
    public List<string> Warnings { get; set; } = new();
    public List<SorterExportFile> Files { get; set; } = new();
    public List<SorterExportFailure> Failed { get; set; } = new();
}

public sealed class SorterPartInfo
{
    public int Index { get; set; }
    public string Name { get; set; } = "";
    public string OriginalName { get; set; } = "";
    public int Quantity { get; set; }
    /// <summary>Paksus sildilt nagu Core selle kirjutab (invariant, nt „5” või „5.5”); null = sildil paksust pole.</summary>
    public string? Thickness { get; set; }
    public string Status { get; set; } = "";
    public bool Ready { get; set; }
    public bool NeedsChoice { get; set; }
    public bool NameProblemOnly { get; set; }
    public string? Note { get; set; }
    public int Entities { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
    public bool ChosenManually { get; set; }
    public double? LabelX { get; set; }
    public double? LabelY { get; set; }
    /// <summary>Korrastaja tuvastatud materjalikaust (Roostevaba, Corten, Must S355 …); null = materjal teadmata.</summary>
    public string? Material { get; set; }
    /// <summary>Täpsem mark, kui tekstist selgus (1.4301, S355J2); muidu null.</summary>
    public string? MaterialGrade { get; set; }
    /// <summary>„label” (detaili enda infotekst) või „drawing” (muu joonise tekst).</summary>
    public string? MaterialOrigin { get; set; }
}

public sealed class SorterExportFile
{
    public int Index { get; set; }
    public string Path { get; set; } = "";
}

public sealed class SorterExportFailure
{
    public int Index { get; set; }
    public string Reason { get; set; } = "";
}
