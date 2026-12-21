using System.Collections.Immutable;
using System.IO;
using System.Security.Cryptography;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.App.Wpf.Views;

public sealed partial class DocumentPreparationWindow
{
    sealed record Pending(long Generation,CancellationTokenSource Stop);
    readonly Dictionary<string,Pending> pending=new();
    long generation,openGeneration;
    int runningAnalyses;
    CancellationTokenSource? inspecting;
    internal TimeProvider AnalysisClock {get;set;}=TimeProvider.System;
    internal Func<string,CancellationToken,Task<Stream>> OpenAnalysisSource {get;set;}=(path,ct)=>
        Task.Run<Stream>(()=>new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,8192,true),ct);
    readonly string workspace=Path.Combine(Path.GetTempPath(),"FinestSteelDocuments",Guid.NewGuid().ToString("N"));

    public async Task OpenDocumentAsync(string path)
    {
        if(closed||string.IsNullOrWhiteSpace(path))return;
        long current=++openGeneration;inspecting?.Cancel();CancelPending();
        using var stop=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);inspecting=stop;
        try
        {
            if(!int.TryParse(pageNumber.Text,out int page)||page<1)throw new ArgumentException("Page must be positive.");
            var result=await importer.InspectAsync(path,page,workspace,stop.Token);
            if(closed||stop.IsCancellationRequested||current!=openGeneration)return;
            if(result.Bounds.Width<=0||result.Bounds.Height<=0||string.IsNullOrEmpty(result.Id))
            {Problem("Dokumendi avamine ei õnnestunud. Vali toetatud fail või paigalda impordimootor.",string.Join("; ",result.Issues));return;}
            LoadPage(result,path);
            status.Text=T("Vali fail, seejärel lisa detail ja määra selle tööala.");
            AddDetail();
        }
        catch(OperationCanceledException){}
        catch(Exception ex){if(!closed)Problem("Dokumendi avamine ei õnnestunud. Vali toetatud fail või paigalda impordimootor.",ex.Message);}
        finally{if(ReferenceEquals(inspecting,stop))inspecting=null;CleanupWhenClosed();}
    }
    public async Task AnalyzeActiveAsync()
    {
        if(closed||Session==null||Active is not {} draft)return;
        var session=Session;var page=session.Page;string path=file.Text;
        if(pending.Remove(draft.Id,out var earlier))earlier.Stop.Cancel();
        var stop=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        var operation=new Pending(++generation,stop);pending[draft.Id]=operation;
        runningAnalyses++;
        var deadline=new DocumentDeadline(AnalysisClock,TimeSpan.FromSeconds(90));
        var request=new DocumentAnalysisRequest{RequestId=Guid.NewGuid().ToString("N"),SourceId=page.SourceId,
            PartId=draft.Id,Revision=draft.Revision,InputPath=path,PageNumber=page.PageNumber,SourceSha256=page.SourceSha256,
            WorkArea=draft.WorkArea,SeedPoint=draft.SeedPoint,ThresholdMode=automatic.IsChecked==true?DocumentThresholdMode.Auto:DocumentThresholdMode.Manual,
            // Zero preserves every traced boundary; no source/native conversion or smoothing promise is needed.
            SimplificationSourceUnits=0};
        try
        {
            if(automatic.IsChecked!=true)
            {if(!int.TryParse(threshold.Text,out int value)||value<1||value>254)throw new ArgumentException("Threshold must be 1–254.");request=request with{Threshold=value};}
            session.RegisterAnalysisRequest(request);UpdateButtons();status.Text=T("Analüüsin valitud detaili…");
            if(!await SourceMatches(path,page.SourceSha256,deadline,stop.Token))
            {Problem("Dokument muutus kettal. Ava fail uuesti.");return;}
            var result=await importer.AnalyzeAsync(request,workspace,deadline,stop.Token);
            if(!Correlated(request,result))return;
            if(result.Tile is {} tile&&deadline.Remaining>TimeSpan.Zero&&!stop.IsCancellationRequested)
            {
                var read=await ocr.ReadAsync(tile,deadline,stop.Token);
                if(Correlated(request,read))
                {
                    result=result with{TextSpans=result.TextSpans.Concat(read.TextSpans).GroupBy(t=>t.Id).Select(g=>g.Last()).ToImmutableArray(),
                        Issues=result.Issues.AddRange(read.Available?[]:read.Reasons.Add("OCR_UNAVAILABLE"))};
                }
                else result=result with{Issues=result.Issues.Add("OCR_CORRELATION_MISMATCH")};
                // Candidate drafts never enter the editor. They only bound the union of numeric control reads.
                var candidates=CandidateTokens(draft,page,result).ToArray();
                if(candidates.Length>12)result=result with{Issues=result.Issues.Add("OCR_VERIFICATION_LIMIT")};
                var verified=result.TextSpans.ToDictionary(t=>t.Id);
                foreach(var token in candidates.Take(12))
                {
                    if(deadline.Remaining<=TimeSpan.Zero||stop.IsCancellationRequested)break;
                    var verification=await ocr.VerifyNumberAsync(tile,token,deadline,stop.Token);
                    // Keep original N: applying the finished result advances the editor to N+1 later.
                    if(Correlated(request,verification))verified[token.Id]=token with{Verification=verification};
                }
                result=result with{TextSpans=verified.Values.ToImmutableArray()};
                if(deadline.Remaining<=TimeSpan.Zero)result=result with{Issues=result.Issues.Add("OCR_DEADLINE_EXCEEDED")};
            }
            else if(result.Tile!=null)result=result with{Issues=result.Issues.Add("OCR_DEADLINE_EXCEEDED")};
            if(!IsCurrent(session,request,operation)||!await SourceMatches(path,page.SourceSha256,deadline,stop.Token))
            {if(!closed&&!stop.IsCancellationRequested)Problem("Vananenud analüüs jäeti kõrvale. Käivita tuvastus uuesti.");return;}
            // Hash completion can queue behind cancel/close/session replacement on this dispatcher.
            // No await may separate this final check from the synchronous aggregate application.
            if(deadline.Remaining<=TimeSpan.Zero)throw new TimeoutException();
            if(!IsCurrent(session,request,operation))return;
            refreshing=true;
            try
            {
                // Only this single, fully correlated aggregate enters the immutable review session.
                if(!session.ApplyAnalysis(draft.Id,request.Revision,result))return;
                manualAnchors.Remove(draft.Id);redoGroups.Remove(draft.Id);Reassociate(draft.Id);
            }
            finally{refreshing=false;Refresh();}
            status.Text=T(result.ContourProposals.IsEmpty?"Kontuurituvastus ei õnnestunud. Märgi tööala ja joonista välispiir käsitsi.":"Vali kontuuriettepanek või jätka käsitsi.");
            if(result.Issues.Any(r=>r.Contains("OCR",StringComparison.Ordinal)))status.Text+=" "+T("OCR puudub või jäi ajapiiri tõttu vahele. Kontrolli välju ja sisesta puuduv käsitsi.");
        }
        catch(TimeoutException){if(!closed)status.Text=T("Analüüsi 90 sekundi ajapiir täitus. Senine töö säilib; proovi uuesti või jätka käsitsi.");}
        catch(OperationCanceledException){if(!closed)status.Text=T("Analüüs peatatud; senine töö säilib.");}
        catch(Exception ex){if(!closed)Problem("Kontuurituvastus ei õnnestunud. Märgi tööala ja joonista välispiir käsitsi.",ex.Message);}
        finally
        {
            if(pending.TryGetValue(draft.Id,out var active)&&active.Generation==operation.Generation)pending.Remove(draft.Id);
            runningAnalyses--;stop.Dispose();if(!closed)UpdateButtons();CleanupWhenClosed();
        }
    }
    IEnumerable<DocumentTextSpan> CandidateTokens(DocumentPartDraft initial,DocumentPage page,DocumentAnalysisResult result)
    {
        var text=page.TextSpans.Concat(result.TextSpans).GroupBy(t=>t.Id).Select(g=>g.Last()).ToArray();
        var geometry=page.ReferencePrimitives.Concat(result.ReferencePrimitives).GroupBy(t=>t.Id).Select(g=>g.Last()).ToArray();
        var candidates=new List<DocumentPartDraft>{initial};
        foreach(var proposal in result.ContourProposals)
        {
            var outers=proposal.Rings.Where(r=>r.Role==DocumentRingRole.Outer||r.Reasons.Contains("OUTER_ROLE_SUGGESTED")).ToArray();
            if(outers.Length!=1)continue;
            candidates.Add(initial with{Outer=outers[0] with{Role=DocumentRingRole.Outer},HoleCandidates=proposal.Rings.Where(r=>r.Id!=outers[0].Id).ToImmutableArray(),SelectedProposalId=proposal.Id});
        }
        var ids=new HashSet<string>(StringComparer.Ordinal);
        foreach(var candidate in candidates)
        {
            var correlated=candidate with{SourceId=result.SourceId,AnalysisRequestId=result.RequestId,AnalysisRevision=result.Revision};
            foreach(var item in association.Associate(correlated,page,text,geometry))
                if(item.Kind==DocumentDimensionKind.Linear&&!item.RejectionReasons.Any(r=>r is "METADATA_LABEL_OWNS_NUMBER" or "TEXT_OUTSIDE_SELECTED_VIEW" or "TEXT_VIEW_AMBIGUOUS" or "SELECTED_CONTOUR_REQUIRED"))
                    foreach(string id in item.TextSpanIds)ids.Add(id);
        }
        // Only OCR tokens need control rereads; native PDF text retains its actual provenance and confidence.
        return result.TextSpans.Where(t=>t.Origin==DocumentOrigin.Ocr&&ids.Contains(t.Id));
    }
    bool IsCurrent(DocumentReviewSession session,DocumentAnalysisRequest request,Pending operation)
        =>!closed&&!operation.Stop.IsCancellationRequested&&ReferenceEquals(Session,session)&&
          pending.TryGetValue(request.PartId,out var current)&&current.Generation==operation.Generation&&
          session.Page.SourceId==request.SourceId&&session.Page.SourceSha256==request.SourceSha256&&session.Page.PageNumber==request.PageNumber&&
          session.GetDraft(request.PartId).Revision==request.Revision;
    static bool Correlated(DocumentAnalysisRequest a,DocumentAnalysisResult b)
        =>a.RequestId==b.RequestId&&a.SourceId==b.SourceId&&a.PartId==b.PartId&&a.Revision==b.Revision&&a.SourceSha256==b.SourceSha256&&
        (b.Tile==null||(a.RequestId==b.Tile.RequestId&&a.SourceId==b.Tile.SourceId&&a.PartId==b.Tile.PartId&&a.Revision==b.Tile.Revision&&a.SourceSha256==b.Tile.SourceSha256));
    static bool Correlated(DocumentAnalysisRequest a,DocumentOcrResult b)
        =>a.RequestId==b.RequestId&&a.SourceId==b.SourceId&&a.PartId==b.PartId&&a.Revision==b.Revision&&a.SourceSha256==b.SourceSha256;
    static bool Correlated(DocumentAnalysisRequest a,DocumentTextVerification b)
        =>a.RequestId==b.RequestId&&a.SourceId==b.SourceId&&a.PartId==b.PartId&&a.Revision==b.Revision&&a.SourceSha256==b.SourceSha256;
    async Task<bool> SourceMatches(string path,string expected,DocumentDeadline deadline,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var remaining=deadline.Remaining;if(remaining<=TimeSpan.Zero)throw new TimeoutException();
        using var budget=new CancellationTokenSource(remaining,deadline.Clock);
        using var stop=CancellationTokenSource.CreateLinkedTokenSource(ct,budget.Token);
        try
        {
            // WaitAsync also bounds a stalled open/read which does not promptly honor cancellation.
            // The operation still owns/disposes any stream delivered after this wait expires.
            bool matches=await HashSource(path,expected,stop.Token).WaitAsync(stop.Token);
            if(deadline.Remaining<=TimeSpan.Zero)throw new TimeoutException();
            return matches;
        }
        catch(OperationCanceledException) when(!ct.IsCancellationRequested&&budget.IsCancellationRequested)
        {throw new TimeoutException();}
    }
    async Task<bool> HashSource(string path,string expected,CancellationToken ct)
    {
        using var stream=await OpenAnalysisSource(path,ct);
        ct.ThrowIfCancellationRequested();
        if(stream.Length>256L*1024*1024)return false;
        return string.Equals(Convert.ToHexString(await SHA256.HashDataAsync(stream,ct)),expected,StringComparison.OrdinalIgnoreCase);
    }
    void CancelAnalysis()
    {
        if(Active is {} draft&&pending.Remove(draft.Id,out var item))item.Stop.Cancel();
        status.Text=T("Analüüs peatatud; senine töö säilib.");UpdateButtons();
    }
    void CancelPending(){foreach(var item in pending.Values)item.Stop.Cancel();pending.Clear();}
    void CleanupWhenClosed()
    {
        if(!closed||runningAnalyses>0||inspecting!=null||exporting)return;
        // This exact directory is generated once for this window under the fixed temporary root.
        var root=Path.GetFullPath(Path.Combine(Path.GetTempPath(),"FinestSteelDocuments"))+Path.DirectorySeparatorChar;
        if(!Path.GetFullPath(workspace).StartsWith(root,StringComparison.OrdinalIgnoreCase))return;
        try{if(Directory.Exists(workspace))Directory.Delete(workspace,true);}catch(IOException){}catch(UnauthorizedAccessException){}
    }
}
