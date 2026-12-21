using System.Collections.Immutable;
using System.Text.Json;
using FinestSteelCalculator.Core.Models;

static class DocumentDraftChecks
{
    public static void Run(Action<bool,string> check)
    {
        var points=new[] {new Point2D(0,0),new Point2D(200,0),new Point2D(200,100)};
        var ring=DocumentRing.Create("outer",points,true,DocumentRingRole.Outer,DocumentOrigin.Manual);
        var first=new DocumentPartDraft { Id="part-a",PageId="page",ViewId="view",SourceSha256="abc",Revision=4,WorkArea=new(0,0,200,100),Outer=ring,
            Metadata=new("Äärik 零件 pikk detailinimi",null,null,null),
            DimensionEvidence=[new() {Id="dim",PartId="part-a",ViewId="view",OriginalText="200",ValueMm=200,ResolutionMm=1}],
            EvidenceSelections=[new("dim",false,"wrong view")],
            Proposals=[new() {Id="candidate",ThresholdUsed=127,Rings=[ring]}] };
        var fingerprint=DocumentStateFingerprint.Compute(first);
        points[0]=new Point2D(999,999);
        check(first.Outer!.Points[0].X==0 && DocumentStateFingerprint.Compute(first)==fingerprint, "caller-owned point array cannot mutate draft or fingerprint");
        var unavailableVerification=new DocumentTextVerification {Available=false,RequestId="verify-request",SourceId="source",PartId="part-a",Revision=4,SourceSha256="sha",Reasons=["deadline expired"]};
        var verificationCopy=JsonSerializer.Deserialize<DocumentTextVerification>(JsonSerializer.Serialize(unavailableVerification,DocumentJson.Options),DocumentJson.Options)!;
        check(!verificationCopy.Available && verificationCopy.RequestId=="verify-request" && verificationCopy.SourceId=="source" && verificationCopy.PartId=="part-a" && verificationCopy.Revision==4 && verificationCopy.SourceSha256=="sha" && verificationCopy.Reasons[0]=="deadline expired", "unavailable number verification preserves complete correlation and reason on wire");
        var selfContainedEvidence=new DocumentDimensionEvidence {Id="ocr-dimension",PartId="part-a",Origin=DocumentOrigin.Ocr,Confidence=95,Verification=new() {Available=true,Text="200",Confidence=96},HasExplicitMillimetreUnit=true};
        var evidenceCopy=JsonSerializer.Deserialize<DocumentDimensionEvidence>(JsonSerializer.Serialize(selfContainedEvidence,DocumentJson.Options),DocumentJson.Options)!;
        check(evidenceCopy.Origin==DocumentOrigin.Ocr && evidenceCopy.Confidence==95 && evidenceCopy.Verification!.Confidence==96 && evidenceCopy.HasExplicitMillimetreUnit, "dimension evidence retains OCR verification and explicit millimetre unit without page lookup");
        var manualDecision=new DocumentScaleDecision {Revision=9,Status=DocumentScaleStatus.Suggested,MmPerSourceUnit=2,ManualStart=new(10,20),ManualEnd=new(110,20),ManualLengthMm=200,RasterPlacementId="raster",StateFingerprint="baseline"};
        var decisionCopy=JsonSerializer.Deserialize<DocumentScaleDecision>(JsonSerializer.Serialize(manualDecision,DocumentJson.Options),DocumentJson.Options)!;
        check(decisionCopy.Revision==9 && decisionCopy.ManualStart==new Point2D(10,20) && decisionCopy.ManualEnd==new Point2D(110,20) && decisionCopy.ManualLengthMm==200 && decisionCopy.RasterPlacementId=="raster", "manual scale decision retains editor revision endpoint length and placement provenance on wire");
        var sourceDraft=first with {SourceId="source",AnalysisRequestId="accepted-request",AnalysisRevision=3,SourceUnit=DocumentSourceUnit.ImagePixel,RasterPlacements=[new() {Id="pixels",NativeWidth=400,NativeHeight=200,NativeToSource=new(.5,0,0,.5,0,0)}],SeedPoint=new(20,30),MillimetresConfirmed=true};
        var sourceCopy=JsonSerializer.Deserialize<DocumentPartDraft>(JsonSerializer.Serialize(sourceDraft,DocumentJson.Options),DocumentJson.Options)!;
        check(sourceCopy.SourceUnit==DocumentSourceUnit.ImagePixel && sourceCopy.RasterPlacements[0].NativeToSource.Inverse().Map(new(100,50))==new Point2D(200,100) && sourceCopy.SeedPoint==new Point2D(20,30) && sourceCopy.MillimetresConfirmed, "draft owns native-pixel placement seed and explicit millimetre agreement on wire");
        check(sourceCopy.SourceId=="source" && sourceCopy.AnalysisRequestId=="accepted-request" && sourceCopy.AnalysisRevision==3 && sourceCopy.Revision==4, "accepted analysis revision stays distinct from the editor revision on wire");
        var analysisFingerprint=DocumentStateFingerprint.ComputeCalibrationInputs(sourceDraft);
        check(DocumentStateFingerprint.ComputeCalibrationInputs(sourceDraft with {SourceId="other"})!=analysisFingerprint &&
            DocumentStateFingerprint.ComputeCalibrationInputs(sourceDraft with {AnalysisRequestId="other"})!=analysisFingerprint &&
            DocumentStateFingerprint.ComputeCalibrationInputs(sourceDraft with {AnalysisRevision=4})!=analysisFingerprint &&
            DocumentStateFingerprint.ComputeCalibrationInputs(sourceDraft with {Revision=5})==analysisFingerprint,
            "accepted analysis correlation binds calibration content while editor revision remains a separate freshness gate");
        var sourceHash=DocumentStateFingerprint.Compute(sourceDraft);
        check(DocumentStateFingerprint.Compute(sourceDraft with {SourceUnit=DocumentSourceUnit.PdfPoint})!=sourceHash && DocumentStateFingerprint.Compute(sourceDraft with {MillimetresConfirmed=false})!=sourceHash && DocumentStateFingerprint.Compute(sourceDraft with {SeedPoint=new(21,30)})!=sourceHash, "source unit seed and millimetre agreement bind confirmation fingerprint");
        check(DocumentStateFingerprint.Compute(sourceDraft with {RasterPlacements=[sourceDraft.RasterPlacements[0] with {NativeWidth=401}]})!=sourceHash, "native raster snapshot binds confirmation fingerprint");
        var confirmation=new DocumentConfirmation(first.Id,first.Revision,fingerprint);
        first=first with {Confirmation=confirmation};
        check(first.HasValidConfirmation, "confirmation verifies part revision and complete state");
        var json=JsonSerializer.Serialize(first,DocumentJson.Options);
        using var wire=JsonDocument.Parse(json);
        check(wire.RootElement.GetProperty("metadata").GetProperty("quantity").ValueKind==JsonValueKind.Null, "missing quantity remains explicit null on wire");
        check(wire.RootElement.GetProperty("outer").GetProperty("role").GetString()=="outer", "enum wire uses snake_case strings");
        var copy=JsonSerializer.Deserialize<DocumentPartDraft>(json,DocumentJson.Options)!;
        check(copy.Metadata.Quantity is null && copy.Metadata.Name=="Äärik 零件 pikk detailinimi" && copy.HasValidConfirmation, "Unicode metadata and null quantity round trip with stable fingerprint");
        var second=first with {Id="part-b",Revision=8,Confirmation=null};
        second=second with {Confirmation=new(second.Id,second.Revision,DocumentStateFingerprint.Compute(second))};
        var changed=first with {Revision=5,Outer=ring with {Points=[new(0,0),new(201,0),new(200,100)]}};
        check(!changed.HasValidConfirmation && second.HasValidConfirmation && first.HasValidConfirmation, "part-specific changes preserve other part confirmation and original snapshot");
        check(!(first with {EvidenceSelections=[new("dim",false,"new reason")]}).HasValidConfirmation, "evidence operator reason invalidates confirmation even at same revision");
        check(!(first with {Metadata=first.Metadata with {Quantity=1}}).HasValidConfirmation, "metadata quantity changes invalidate fingerprint");
        check(!(first with {SourceStateFingerprint="changed-page"}).HasValidConfirmation, "page evidence snapshot changes invalidate fingerprint");
        check(!(first with {Constraints=[DocumentViewConstraint.Perspective]}).HasValidConfirmation, "view constraints participate in confirmation");
        check(!(first with {Proposals=[first.Proposals[0] with {ThresholdUsed=128}]}).HasValidConfirmation, "unselected proposal state participates in confirmation");
        var result=new DocumentAnalysisResult {RequestId="request",SourceId="source",PartId="part-a",Revision=4,SourceSha256="abc",ContourProposals=[new() {Id="low",ThresholdUsed=100,Rings=[ring]},new() {Id="high",ThresholdUsed=150,Rings=[ring with {Id="hole",Role=DocumentRingRole.Unresolved}]}]};
        var roundTrip=JsonSerializer.Deserialize<DocumentAnalysisResult>(JsonSerializer.Serialize(result,DocumentJson.Options),DocumentJson.Options)!;
        check(roundTrip.RequestId=="request" && roundTrip.PartId=="part-a" && roundTrip.Revision==4 && roundTrip.ContourProposals.Length==2 && roundTrip.ContourProposals[1].Rings[0].Id=="hole", "analysis correlation and separate threshold proposals survive wire round trip");
        check(!(first with {Confirmation=confirmation with {PartId="other"}}).HasValidConfirmation && !(first with {Revision=6}).HasValidConfirmation, "confirmation cannot transfer to another ID or revision");
        var inputFingerprint=DocumentStateFingerprint.ComputeCalibrationInputs(first);
        var calibrated=first with {Revision=5,Calibration=new() {Decision=new() {Status=DocumentScaleStatus.Suggested,MmPerSourceUnit=1,StateFingerprint=inputFingerprint},EvidenceFingerprint=inputFingerprint,OperatorConfirmed=true}};
        check(calibrated.Calibration!.IsCurrent(calibrated) && !calibrated.HasValidConfirmation, "attaching calibration and new revision preserves calibration inputs and invalidates final confirmation");
        var revisedCalibration=calibrated with {Calibration=calibrated.Calibration with {OperatorConfirmed=false}};
        check(revisedCalibration.Calibration!.IsCurrent(revisedCalibration) && DocumentStateFingerprint.Compute(revisedCalibration)!=DocumentStateFingerprint.Compute(calibrated), "calibration approval is excluded from its own inputs but included in final state");
        var changedEvidence=calibrated with {DimensionEvidence=[calibrated.DimensionEvidence[0] with {ValueMm=201}]};
        check(!changedEvidence.Calibration!.IsCurrent(changedEvidence), "changed dimension invalidates calibration evidence fingerprint");
        check(!(calibrated.Calibration with {Decision=calibrated.Calibration.Decision with {StateFingerprint="old"}}).IsCurrent(calibrated), "calibration checks decision baseline as well as attached evidence fingerprint");
        var request=new DocumentAnalysisRequest {RequestId="req",SourceId="src",PartId="part",Revision=7,InputPath="local.png",SourceSha256="hash",ThresholdMode=DocumentThresholdMode.Manual,Threshold=145,WorkArea=new(1,2,30,40),SeedPoint=new(4,5)};
        var requestCopy=JsonSerializer.Deserialize<DocumentAnalysisRequest>(JsonSerializer.Serialize(request,DocumentJson.Options),DocumentJson.Options)!;
        check(requestCopy.Revision==7 && requestCopy.Threshold==145 && requestCopy.SeedPoint==new Point2D(4,5), "request seed threshold and revision retain source coordinates");
        var ocr=new DocumentOcrResult {RequestId="req",SourceId="src",PartId="part",Revision=7,SourceSha256="hash",Available=false,Reasons=["engine unavailable"]};
        var ocrCopy=JsonSerializer.Deserialize<DocumentOcrResult>(JsonSerializer.Serialize(ocr,DocumentJson.Options),DocumentJson.Options)!;
        check(!ocrCopy.Available && ocrCopy.TextSpans.IsEmpty && ocrCopy.Revision==7 && ocrCopy.Reasons[0]=="engine unavailable", "unavailable OCR retains correlation and reasons without invented text");
        var page=new DocumentPage {Id="page",SourceSha256="abc",PageNumber=1,PageCount=2,SourceUnit=DocumentSourceUnit.PdfPoint,Bounds=new(0,0,300,400),
            RasterPlacements=[new() {Id="raster",NativeWidth=200,NativeHeight=100,NativeToSource=new(-1,0,0,1,200,0),ClipPolygon=ring.Points}],
            TextSpans=[new() {Id="text",OriginalText="200",Quad=ring.Points,Origin=DocumentOrigin.PdfText,Verification=new() {Available=true,Text="200",Confidence=90,VerificationToSource=Affine2D.Identity}}]};
        var pageCopy=JsonSerializer.Deserialize<DocumentPage>(JsonSerializer.Serialize(page,DocumentJson.Options),DocumentJson.Options)!;
        var pageFingerprint=DocumentStateFingerprint.ComputePage(page);
        check(pageFingerprint==DocumentStateFingerprint.ComputePage(pageCopy) && pageFingerprint!=DocumentStateFingerprint.ComputePage(page with {TextSpans=[page.TextSpans[0] with {OriginalText="201"}]}), "page fingerprint is wire stable and binds source evidence");
        check(pageCopy.RasterPlacements[0].NativeToSource.Map(new(5,7)).X==195 && pageCopy.TextSpans[0].Verification!.Text=="200", "page placement and independent verification retain coordinate links");
        var referencePage=page with {ReferencePrimitives=[new() {Id="stroke",Kind=DocumentReferenceKind.Stroke,Origin=DocumentOrigin.RasterTrace,
            Points=[new(10,20),new(200,20)],StartUncertaintyPx=1.25,EndUncertaintyPx=2.75,RasterPlacementId="raster",VisibilityVerified=true}]};
        var referenceCopy=JsonSerializer.Deserialize<DocumentPage>(JsonSerializer.Serialize(referencePage,DocumentJson.Options),DocumentJson.Options)!;
        check(referenceCopy.ReferencePrimitives[0].StartUncertaintyPx==1.25 && referenceCopy.ReferencePrimitives[0].EndUncertaintyPx==2.75 &&
            referenceCopy.ReferencePrimitives[0].RasterPlacementId=="raster" && referenceCopy.ReferencePrimitives[0].VisibilityVerified, "reference endpoint native-pixel uncertainty placement and verified visibility survive wire");
        var referenceHash=DocumentStateFingerprint.ComputePage(referencePage);
        check(referenceHash==DocumentStateFingerprint.ComputePage(referenceCopy) &&
            referenceHash!=DocumentStateFingerprint.ComputePage(referencePage with {ReferencePrimitives=[referencePage.ReferencePrimitives[0] with {EndUncertaintyPx=null}]}),
            "reference uncertainty is bound to stable page evidence fingerprint");
        using var unknownReference=JsonDocument.Parse(JsonSerializer.Serialize(new DocumentReferencePrimitive(),DocumentJson.Options));
        check(unknownReference.RootElement.GetProperty("start_uncertainty_px").ValueKind==JsonValueKind.Null &&
            unknownReference.RootElement.GetProperty("end_uncertainty_px").ValueKind==JsonValueKind.Null &&
            unknownReference.RootElement.GetProperty("raster_placement_id").ValueKind==JsonValueKind.Null &&
            !unknownReference.RootElement.GetProperty("visibility_verified").GetBoolean(),
            "unavailable reference uncertainty stays explicit null and visibility defaults unverified");
    }
}
