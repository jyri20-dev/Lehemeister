using FinestSteelCalculator.Infrastructure.Persistence;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>Optional bounded v2 document worker. Errors are evidence issues, never a reason to discard manual drafts.</summary>
public sealed class DocumentImportEngine
{
    private readonly DocumentProcessRunner runner;
    private readonly string? python;
    private readonly string worker;
    private readonly TimeProvider clock;
    private static readonly SemaphoreSlim serial=new(1,1);
    public DocumentImportEngine(DocumentProcessRunner? runner=null,string? pythonPath=null,string? workerPath=null,TimeProvider? clock=null)
    {this.runner=runner??new();python=pythonPath??PythonImportEngine.Find();worker=Path.GetFullPath(workerPath??Path.Combine(WorkspacePaths.Assets,"ImportTools","worker.py"));this.clock=clock??TimeProvider.System;}

    public async Task<DocumentPage> InspectAsync(string input,int page,string workspace,CancellationToken ct)
    {
        var deadline=new DocumentDeadline(clock,TimeSpan.FromSeconds(20));string requestId=Guid.NewGuid().ToString("N"),sourceId=Guid.NewGuid().ToString("N");
        try
        {
            var request=new {version=2,operation="document.inspect",request_id=requestId,source_id=sourceId,input_path=Path.GetFullPath(input),page_number=page};
            var response=await Invoke(request,workspace,TimeSpan.FromSeconds(20),deadline,ct).ConfigureAwait(false);
            CheckEnvelope(response,requestId,sourceId,"document.inspect");
            var result=response.GetProperty("page").Deserialize<DocumentPage>(DocumentJson.Options)??throw new JsonException("Empty document page");
            if(result.SourceId!=sourceId||result.PageNumber!=page||result.PageCount<page||result.SourceSha256.Length!=64)throw new JsonException("Document page correlation mismatch");
            if(result.TextSpans.Length>10000||result.ReferencePrimitives.Sum(p=>Math.Max(0,p.Points.Length-1))>150000||result.RasterPlacements.Length>256)throw new JsonException("Document page resource limit: choose a smaller area");
            return result with {PreviewPath=Resolve(workspace,result.PreviewPath),RasterPlacements=[..result.RasterPlacements.Select(p=>p with {ImagePath=Resolve(workspace,p.ImagePath)})]};
        }
        catch(Exception ex) when(IsHostError(ex))
        {return new(){SourceId=sourceId,PageNumber=page,Issues=[Reason(ex)]};}
    }
    public async Task<DocumentAnalysisResult> AnalyzeAsync(DocumentAnalysisRequest request,string workspace,DocumentDeadline deadline,CancellationToken ct)
    {
        DocumentAnalysisResult Empty(string reason)=>new(){RequestId=request.RequestId,SourceId=request.SourceId,PartId=request.PartId,Revision=request.Revision,SourceSha256=request.SourceSha256,Issues=[reason]};
        try
        {
            var body=JsonSerializer.SerializeToNode(request,DocumentJson.Options)!.AsObject();body["version"]=2;body["operation"]="document.analyze";
            var response=await Invoke(body,workspace,TimeSpan.FromSeconds(75),deadline,ct).ConfigureAwait(false);
            CheckEnvelope(response,request.RequestId,request.SourceId,"document.analyze");
            if(!response.TryGetProperty("revision",out var revision)||revision.ValueKind!=JsonValueKind.Number||!revision.TryGetInt64(out long revisionValue))throw new JsonException("Invalid document revision");
            if(response.GetProperty("part_id").GetString()!=request.PartId||revisionValue!=request.Revision||response.GetProperty("source_sha256").GetString()!=request.SourceSha256)throw new JsonException("Stale document response");
            var result=response.GetProperty("result").Deserialize<DocumentAnalysisResult>(DocumentJson.Options)??throw new JsonException("Empty document result");
            if(!Matches(request,result))throw new JsonException("Stale document result");
            if(result.TextSpans.Length>10000||result.ContourProposals.Sum(p=>p.Rings.Length)>2000||result.ContourProposals.Sum(p=>p.Rings.Sum(r=>r.Points.Length))>150000)throw new JsonException("Document result resource limit: choose a smaller area");
            if(result.Tile is { } tile)
            {
                if(tile.RequestId!=request.RequestId||tile.SourceId!=request.SourceId||tile.PartId!=request.PartId||tile.Revision!=request.Revision||tile.SourceSha256!=request.SourceSha256)throw new JsonException("Stale analysis tile");
                if(tile.NativeWidth<=0||tile.NativeHeight<=0||tile.NativeWidth>16384||tile.NativeHeight>16384||(long)tile.NativeWidth*tile.NativeHeight>16777216)throw new JsonException("ROI_PIXEL_LIMIT: choose a smaller area");
                result=result with{Tile=tile with{ImagePath=Resolve(workspace,tile.ImagePath)??throw new JsonException("Missing tile path")}};
            }
            return result;
        }
        catch(Exception ex) when(IsHostError(ex)){return Empty(Reason(ex));}
    }

    private async Task<JsonElement> Invoke(object request,string workspace,TimeSpan timeout,DocumentDeadline deadline,CancellationToken ct)
    {
        if(python==null||!Path.IsPathFullyQualified(python)||!File.Exists(python))throw new IOException("DOCUMENT_RUNTIME_MISSING");
        if(!File.Exists(worker))throw new IOException("DOCUMENT_WORKER_MISSING");
        if(deadline.Remaining<=TimeSpan.Zero)throw new TimeoutException("DOCUMENT_DEADLINE_EXCEEDED");
        using var budget=new CancellationTokenSource(deadline.Remaining,deadline.Clock);
        using var stop=CancellationTokenSource.CreateLinkedTokenSource(ct,budget.Token);
        await serial.WaitAsync(stop.Token).ConfigureAwait(false);
        try
        {
            Directory.CreateDirectory(workspace);
            // A distinct invocation directory prevents accidental response reuse across drafts/revisions.
            string invocation=Path.Combine(Path.GetFullPath(workspace),"worker-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(invocation);
            string input=Path.Combine(invocation,"request.json"),output=Path.Combine(invocation,"response.json");
            byte[] bytes=JsonSerializer.SerializeToUtf8Bytes(request,DocumentJson.Options);
            if(bytes.Length>16*1024*1024)throw new IOException("JSON_BYTE_LIMIT");
            await File.WriteAllBytesAsync(input,bytes,stop.Token).ConfigureAwait(false);
            var start=new ProcessStartInfo(python){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=invocation};
            foreach(string arg in new[]{"-I","-X","utf8",worker,input,output})start.ArgumentList.Add(arg);
            start.Environment["PYTHONUTF8"]="1";start.Environment["OMP_NUM_THREADS"]="1";start.Environment["OPENBLAS_NUM_THREADS"]="1";
            var process=await runner.RunAsync(start,new(timeout,1L<<30,64*1024,64*1024),deadline,stop.Token).ConfigureAwait(false);
            if(ct.IsCancellationRequested)throw new OperationCanceledException(ct);
            if(deadline.Remaining<=TimeSpan.Zero||process.TimedOut)throw new TimeoutException("DOCUMENT_DEADLINE_EXCEEDED");
            if(!process.Success)throw new IOException(process.Cancelled?"DOCUMENT_CANCELLED":process.OutputLimitExceeded?"DOCUMENT_OUTPUT_LIMIT":process.InvalidUtf8?"DOCUMENT_INVALID_UTF8":process.Error??$"DOCUMENT_EXIT_{process.ExitCode}: {process.Stderr}");
            using var stream=new FileStream(output,FileMode.Open,FileAccess.Read,FileShare.Read,8192,true);
            if(stream.Length>16*1024*1024)throw new IOException("JSON_BYTE_LIMIT");
            using var limited=new MemoryStream();byte[] buffer=new byte[8192];int read;
            while((read=await stream.ReadAsync(buffer,stop.Token).ConfigureAwait(false))>0){if(limited.Length+read>16*1024*1024)throw new IOException("JSON_BYTE_LIMIT");limited.Write(buffer,0,read);}
            string json=new UTF8Encoding(false,true).GetString(limited.ToArray());
            using var document=JsonDocument.Parse(json);
            if(stop.IsCancellationRequested||deadline.Remaining<=TimeSpan.Zero)throw new TimeoutException("DOCUMENT_DEADLINE_EXCEEDED");
            // Worker artifact paths are relative to the response folder. Normalize once, without permitting an escape.
            var node=System.Text.Json.Nodes.JsonNode.Parse(document.RootElement.GetRawText())!;
            NormalizeArtifacts(node,invocation,Path.GetFullPath(workspace));
            return JsonSerializer.SerializeToElement(node,DocumentJson.Options);
        }
        finally{serial.Release();}
    }
    private static void NormalizeArtifacts(System.Text.Json.Nodes.JsonNode node,string invocation,string workspace)
    {
        if(node is System.Text.Json.Nodes.JsonObject obj)
            foreach(var pair in obj.ToArray())
            {
                if(pair.Key is "preview_path" or "image_path"&&pair.Value is System.Text.Json.Nodes.JsonValue value&&value.TryGetValue<string>(out var path)&&!string.IsNullOrEmpty(path))
                    obj[pair.Key]=Path.GetRelativePath(workspace,Resolve(invocation,path)!);
                else if(pair.Value!=null)NormalizeArtifacts(pair.Value,invocation,workspace);
            }
        else if(node is System.Text.Json.Nodes.JsonArray array)foreach(var item in array)if(item!=null)NormalizeArtifacts(item,invocation,workspace);
    }
    private static string? Resolve(string workspace,string? reference)
    {
        if(string.IsNullOrEmpty(reference))return null;
        if(Path.IsPathFullyQualified(reference)||reference.Contains(':'))throw new IOException("ARTIFACT_PATH");
        string root=Path.GetFullPath(workspace).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
        string path=Path.GetFullPath(Path.Combine(root,reference));
        if(!path.StartsWith(root,StringComparison.OrdinalIgnoreCase)||!File.Exists(path))throw new IOException("ARTIFACT_PATH");
        // Reject directory junction/symlink escapes at every existing path component.
        for(string? cursor=path;cursor!=null&&cursor.Length>=root.Length;cursor=Path.GetDirectoryName(cursor))
            if((File.GetAttributes(cursor)&FileAttributes.ReparsePoint)!=0)throw new IOException("ARTIFACT_PATH");
        return path;
    }
    private static void CheckEnvelope(JsonElement e,string request,string source,string operation)
    {
        if(!e.TryGetProperty("version",out var version)||version.ValueKind!=JsonValueKind.Number||!version.TryGetInt32(out int versionValue)||versionValue!=2)throw new JsonException("Invalid document protocol version");
        if(e.GetProperty("operation").GetString()!=operation||e.GetProperty("request_id").GetString()!=request||e.GetProperty("source_id").GetString()!=source)throw new JsonException("Document protocol/correlation mismatch");
        if(!e.GetProperty("ok").GetBoolean())throw new IOException(e.TryGetProperty("error",out var error)?error.ToString():"DOCUMENT_WORKER_ERROR");
    }
    private static bool Matches(DocumentAnalysisRequest a,DocumentAnalysisResult b)=>a.RequestId==b.RequestId&&a.SourceId==b.SourceId&&a.PartId==b.PartId&&a.Revision==b.Revision&&a.SourceSha256==b.SourceSha256;
    private static bool IsHostError(Exception ex)=>ex is IOException or UnauthorizedAccessException or JsonException or DecoderFallbackException or OperationCanceledException or TimeoutException or ArgumentException or InvalidOperationException or KeyNotFoundException;
    private static string Reason(Exception ex)=>ex is OperationCanceledException?"DOCUMENT_CANCELLED":ex.Message;
}
