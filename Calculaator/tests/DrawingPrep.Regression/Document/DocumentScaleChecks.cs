using System.Collections.Immutable;
using System.Text.Json;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.App.Wpf.Services;

static class DocumentScaleChecks
{
    static readonly DocumentScalePolicy Policy = DocumentScalePolicy.V1;
    static readonly DocumentScaleService Scale = new();
    static readonly DocumentDimensionAssociation Association = new();
    static bool Near(double? actual, double expected) => actual.HasValue && Math.Abs(actual.Value - expected) < 1e-12;
    static bool Refused(Action action) { try { action(); return false; } catch (InvalidOperationException) { return true; } }
    public static void Run(Action<bool, string> check)
    {
        var (draft, page, text, geometry) = Fixture();
        var associated = Association.Associate(draft, page, [text], geometry);
        check(associated.Count == 1 && associated[0].RejectionReasons.IsEmpty && associated[0].StartAnchor == new Point2D(0,0) && associated[0].EndAnchor == new Point2D(500,0), "clean native vector dimension binds stem arrows extensions and selected contour anchors");
        var bound = draft with { DimensionEvidence = associated.ToImmutableArray() };
        var decision = Scale.Evaluate(bound, associated, Policy);
        check(decision.Status == DocumentScaleStatus.Suggested && Near(decision.MmPerSourceUnit,.2), "100.0 mm over associated 500 source units suggests 0.2");
        check(Near(decision.MinScale,.1999)&&Near(decision.MaxScale,.2001), "printed tenth-millimetre rounding produces native interval 0.1999 to 0.2001");
        check(Scale.Evaluate(draft,associated,Policy).Status==DocumentScaleStatus.NeedsManual, "proof records must be installed before evaluation can suggest scale");
        check(Refused(()=>Scale.Confirm(draft,decision)), "decision cannot confirm when its evidence was never installed");
        var calibrated = Scale.Confirm(bound, decision);
        check(calibrated.Calibration is {OperatorConfirmed:true} && calibrated.Calibration.IsCurrent(calibrated) && calibrated.Confirmation is null && calibrated.Revision == bound.Revision + 1, "confirm approves calibration at next revision but leaves final confirmation empty");
        check(Refused(() => Scale.Confirm(bound with {Revision=bound.Revision+1}, decision)), "same-content later revision refuses stale decision after undo");
        check(Refused(() => Scale.Confirm(bound with {Outer=bound.Outer! with {Points=[new(0,0),new(499,0),new(500,200),new(0,200)]}}, decision)), "changed contour refuses old decision");
        foreach(var edited in new[]{
            bound with {Revision=9,Outer=bound.Outer! with {Points=[new(0,0),new(400,0),new(400,200),new(0,200)]}},
            bound with {Revision=9,Outer=null},
            bound with {Revision=9,Outer=bound.Outer! with {Role=DocumentRingRole.Hole}},
            bound with {Revision=9,Outer=bound.Outer! with {Closed=false}},
            bound with {Revision=9,Outer=bound.Outer! with {Points=[new(0,0),new(500,0),new(500,250),new(0,250)]}},
            bound with {Revision=9,AnalysisRequestId="new-analysis"},
            bound with {Revision=9,AnalysisRevision=8},
            bound with {Revision=9,SourceStateFingerprint="new-page"},
            bound with {Revision=9,SourceSha256="new-source"},
            bound with {Revision=9,WorkArea=new(-40,-60,550,550)}
        })
        {
            var reevaluated=Scale.Evaluate(edited,edited.DimensionEvidence,Policy);
            check(reevaluated.Status==DocumentScaleStatus.NeedsManual && Refused(()=>Scale.Confirm(edited,reevaluated)),
                "reevaluation cannot launder retained association after relevant input edit: "+edited.AnalysisRequestId+"/"+edited.SourceStateFingerprint+"/"+edited.Outer?.Role+"/"+edited.Outer?.Points.LastOrDefault());
            check(Scale.CalibrateTwoPoints(edited,new(0,0),new(400,0),80,Policy).Status==DocumentScaleStatus.NeedsManual,
                "manual fallback cannot bypass retained association requiring refresh");
        }
        var supportedEdit=bound with {Revision=9,Outer=bound.Outer! with {Points=[new(0,0),new(500,0),new(500,250),new(0,250)]}};
        var renewed=Association.Associate(supportedEdit,page,[text],geometry).ToImmutableArray();
        var renewedDraft=supportedEdit with {Revision=10,DimensionEvidence=renewed};
        var renewedDecision=Scale.Evaluate(renewedDraft,renewed,Policy);
        check(renewedDecision.Status==DocumentScaleStatus.Suggested && Scale.Confirm(renewedDraft,renewedDecision).Calibration is {OperatorConfirmed:true},
            "actual reassociation after supported geometry edit survives evidence-storage revision and confirms");
        var storedAtLaterRevision=bound with {Revision=20,Metadata=new("Renamed",3,null,null)};
        check(Scale.Evaluate(storedAtLaterRevision,storedAtLaterRevision.DimensionEvidence,Policy).Status==DocumentScaleStatus.Suggested,
            "evidence storage revision and metadata changes do not invalidate geometric association");
        var proofCopy=JsonSerializer.Deserialize<DocumentDimensionEvidence>(JsonSerializer.Serialize(associated[0],DocumentJson.Options),DocumentJson.Options)!;
        check(proofCopy.AssociationFingerprint.Length==64 && proofCopy.AssociationFingerprint==DocumentStateFingerprint.ComputeAssociationInputs(draft),
            "association proof fingerprint survives DTO wire roundtrip and identifies original input snapshot");
        var inputCopy=JsonSerializer.Deserialize<DocumentPartDraft>(JsonSerializer.Serialize(bound,DocumentJson.Options),DocumentJson.Options)!;
        check(DocumentStateFingerprint.ComputeAssociationInputs(inputCopy)==proofCopy.AssociationFingerprint &&
            DocumentStateFingerprint.ComputeAssociationInputs(storedAtLaterRevision)==proofCopy.AssociationFingerprint,
            "association-input hash is wire stable and independent of stored evidence editor revision and metadata");
        var noProof=associated.Select(e=>e with {AssociationFingerprint=""}).ToImmutableArray();
        check(Scale.Evaluate(bound with {DimensionEvidence=noProof},noProof,Policy).Status==DocumentScaleStatus.NeedsManual,
            "legacy or fabricated unstamped evidence cannot suggest automatic scale");
        var displaced=associated.Select(e=>e with {EndAnchor=new(499,199)}).ToImmutableArray();
        check(Scale.Evaluate(bound with {DimensionEvidence=displaced},displaced,Policy).Status==DocumentScaleStatus.NeedsManual,
            "current input fingerprint alone cannot authorize an anchor off the contour");
        var mixed=associated.ToImmutableArray().Add(associated[0] with {Id="stale-second",AssociationFingerprint="old"});
        check(Scale.Evaluate(bound with {DimensionEvidence=mixed},mixed,Policy).Status==DocumentScaleStatus.NeedsManual,
            "current evidence cannot hide another active stale association");
        var bare = Association.Associate(draft,page,[text],[]);
        check(Scale.Evaluate(draft,bare,Policy).Status == DocumentScaleStatus.NeedsManual, "unassociated nearby number cannot suggest scale");
        foreach(var token in new[]{"90°","R100","Ø100","2 pcs","t=3","2026-10-20","Qty 100","Thickness 100"})
            check(!Association.Associate(draft,page,[text with {OriginalText=token}],geometry).Any(e=>e.RejectionReasons.IsEmpty), "nonlinear or metadata number is not a dimension: "+token);
        check(!Association.Associate(draft,page,[text],geometry.Where(g=>g.Id!="arrow-b").ToArray()).Any(e=>e.RejectionReasons.IsEmpty), "missing second arrow cannot bind dimension");
        check(!Association.Associate(draft,page,[text],geometry.Select(g=>g.Id=="stem"?g with {VisibilityVerified=false}:g).ToArray()).Any(e=>e.RejectionReasons.IsEmpty), "hidden native stem cannot bind dimension");
        check(!Association.Associate(draft,page,[text],geometry.Concat([geometry[0] with {Id="ambiguous-stem"}]).ToArray()).Any(e=>e.RejectionReasons.IsEmpty), "two eligible stems never use nearest-number fallback");
        check(!Association.Associate(draft,page,[text,text with {Id="other-number",OriginalText="50.0 mm"}],geometry).Any(e=>e.RejectionReasons.IsEmpty), "two values claiming one stem remain ambiguous");
        check(!Association.Associate(draft,page with {ViewProposals=[new(){Id="other",WorkArea=new(200,-50,300,-10)}]},[text],geometry).Any(e=>e.RejectionReasons.IsEmpty), "other-view text cannot be borrowed");
        check(!Association.Associate(draft with {Outer=draft.Outer! with {Points=[new(0,100),new(500,100),new(500,200),new(0,200)]}},page,[text],geometry).Any(e=>e.RejectionReasons.IsEmpty), "extension cannot invent gap to selected contour");
        var unitless = text with {OriginalText="100.0"};
        check(!Association.Associate(draft,page,[unitless],geometry).Any(e=>e.RejectionReasons.IsEmpty), "unitless dimension needs operator millimetre convention");
        check(Association.Associate(draft with {MillimetresConfirmed=true},page,[unitless],geometry).Any(e=>e.RejectionReasons.IsEmpty), "confirmed millimetre convention admits unitless dimension");
        var (raster,rasterPage,ocr,rasterGeometry)=Fixture(true);
        var rasterEvidence=Association.Associate(raster,rasterPage,[ocr],rasterGeometry);
        check(rasterEvidence.Count==1 && rasterEvidence[0].RejectionReasons.IsEmpty && rasterEvidence[0].StartUncertaintyPx==1 && rasterEvidence[0].RasterPlacementId=="pixels", "clean raster dimension retains conservative original-pixel uncertainty and placement");
        check(Scale.Evaluate(raster with {DimensionEvidence=rasterEvidence.ToImmutableArray()},rasterEvidence,Policy).Status==DocumentScaleStatus.Suggested, "OCR verification revision N survives accepted editor revision N plus one");
        var rasterInterval=Scale.Evaluate(raster with {DimensionEvidence=rasterEvidence.ToImmutableArray()},rasterEvidence,Policy);
        check(Near(rasterInterval.MinScale,99.95/502)&&Near(rasterInterval.MaxScale,100.05/498), "raster interval includes both one-pixel endpoint errors and half printed rounding");
        foreach(var confidence in new[]{Math.BitDecrement(90.0),90,Math.BitIncrement(90.0)})
        {
            var first=Association.Associate(raster,rasterPage,[ocr with {Confidence=confidence}],rasterGeometry);
            var second=Association.Associate(raster,rasterPage,[ocr with {Verification=ocr.Verification! with {Confidence=confidence}}],rasterGeometry);
            check(first.Any(e=>e.RejectionReasons.IsEmpty)==(confidence>=90) && second.Any(e=>e.RejectionReasons.IsEmpty)==(confidence>=90), "both OCR readings meet confidence 90 boundary: "+confidence);
        }
        foreach(var verification in new[]{ocr.Verification! with {Revision=raster.Revision},ocr.Verification! with {RequestId="old"},ocr.Verification! with {SourceId="other"},ocr.Verification! with {PartId="other"},ocr.Verification! with {SourceSha256="other"},ocr.Verification! with {Text="1000 mm"},ocr.Verification! with {Quad=[new(900,900),new(920,900),new(920,910),new(900,910)]}})
            check(!Association.Associate(raster,rasterPage,[ocr with {Verification=verification}],rasterGeometry).Any(e=>e.RejectionReasons.IsEmpty), "stale or mismatched independent OCR verification is rejected: "+verification.RequestId+"/"+verification.Revision+"/"+verification.Text);
        check(!Association.Associate(raster,rasterPage,[ocr],rasterGeometry.Select(g=>g with {StartUncertaintyPx=null}).ToArray()).Any(e=>e.RejectionReasons.IsEmpty), "unknown raster endpoint error does not become zero");
        check(!Association.Associate(raster,rasterPage with {RasterPlacements=[rasterPage.RasterPlacements[0] with {ClipPolygon=[]}]},[ocr],rasterGeometry).Any(e=>e.RejectionReasons.IsEmpty), "unknown clip membership cannot establish automatic raster mapping");
        var notched=rasterPage.RasterPlacements[0] with {ClipPolygon=[new(-100,-100),new(1000,-100),new(1000,1000),new(210,1000),new(210,-25),new(200,-25),new(200,1000),new(-100,1000)]};
        check(!Association.Associate(raster with {RasterPlacements=[notched]},rasterPage with {RasterPlacements=[notched]},[ocr],rasterGeometry).Any(e=>e.RejectionReasons.IsEmpty), "raster stem cannot cross invisible concave clip interior despite visible endpoints");
        check(!Association.Associate(raster with {RasterPlacements=[raster.RasterPlacements[0] with {NativeToSource=new(2,0,0,2,-100,-100)}]},rasterPage,[ocr],rasterGeometry).Any(e=>e.RejectionReasons.IsEmpty), "association rejects a different draft native mapping than its page evidence");
        check(!Association.Associate(draft with {SourceStateFingerprint="stale-page"},page,[text],geometry).Any(e=>e.RejectionReasons.IsEmpty), "association rejects stale immutable page fingerprint");
        check(!Association.Associate(raster,rasterPage,[ocr],rasterGeometry.Select(g=>g.Id=="ext-a"?g with {StartUncertaintyPx=3,EndUncertaintyPx=3}:g).ToArray()).Any(e=>e.RejectionReasons.IsEmpty), "thick extension's own uncertainty cannot be replaced with thin stem uncertainty");
        var duplicateMapping=rasterPage.RasterPlacements[0] with {Id="overlap"};
        check(!Association.Associate(raster,rasterPage with {RasterPlacements=[rasterPage.RasterPlacements[0],duplicateMapping]},[ocr],rasterGeometry).Any(e=>e.RejectionReasons.IsEmpty), "two visible native mappings remain ambiguous even with a preferred placement ID");
        check(!Association.Associate(draft,page,[text,new(){Id="thk-label",OriginalText="Thickness:",Quad=[new(160,-40),new(215,-40),new(215,-30),new(160,-30)]}],geometry).Any(e=>e.RejectionReasons.IsEmpty), "split thickness label prevents nearby numeric value from becoming a dimension");
        foreach(var isRaster in new[]{false,true})
        foreach(var labelText in new[]{"Thickness:","Paksus:","THK:","t:","Quantity:","Qty:","Kogus:","tk:","pcs:"})
        {
            var (labelDraft,labelPage,number,labelGeometry)=Fixture(isRaster);
            labelDraft=labelDraft with {MillimetresConfirmed=true};
            var thickness=labelText is "Thickness:" or "Paksus:" or "THK:" or "t:";
            var literal=thickness?"3.00":"100";
            number=number with {OriginalText=literal,Verification=number.Verification is {} v?v with {Text=literal}:null};
            var noLabel=Association.Associate(labelDraft,labelPage,[number],labelGeometry).ToImmutableArray();
            check(Scale.Evaluate(labelDraft with {DimensionEvidence=noLabel},noLabel,Policy).Status==DocumentScaleStatus.Suggested,
                "metadata adversarial value precision would otherwise pass scale policy: "+labelText+"/"+isRaster);
            var label=new DocumentTextSpan {Id="above-label",OriginalText=labelText,Origin=number.Origin,
                Quad=[new(220,-55),new(280,-55),new(280,-45),new(220,-45)]};
            var texts=new[]{number,label};
            var metadata=new DocumentMetadataService().Suggest(labelPage,labelDraft,texts);
            var owned=Association.Associate(labelDraft,labelPage,texts,labelGeometry).ToImmutableArray();
            check((thickness?metadata.Values.ThicknessMm==3:metadata.Values.Quantity==100) &&
                Scale.Evaluate(labelDraft with {DimensionEvidence=owned},owned,Policy).Status==DocumentScaleStatus.NeedsManual &&
                !owned.Any(e=>e.RejectionReasons.IsEmpty),
                "above-value metadata ownership prevents native or OCR scale association: "+labelText+"/"+isRaster);
        }
        var baseEvidence=Evidence() with {AssociationFingerprint=DocumentStateFingerprint.ComputeAssociationInputs(draft)};
        // Numerical-policy fixtures explicitly construct their supporting contour and proof.
        // Editor/association regressions above always obtain proof from the real Associate call.
        DocumentScaleDecision Evaluate(DocumentDimensionEvidence e, DocumentPartDraft? d=null)
        {
            var input=d??draft;
            if(e.StartAnchor is {} a && e.EndAnchor is {} b && double.IsFinite(a.X)&&double.IsFinite(a.Y)&&double.IsFinite(b.X)&&double.IsFinite(b.Y) &&
                !input.Outer!.Points.Contains(b) && b.Y!=0 && b.X!=0)
                input=input with {Outer=DocumentRing.Create("policy-outer",[a,b,new(b.X+10,b.Y+10),new(a.X+10,a.Y+10)],true,DocumentRingRole.Outer,input.Outer.Origin)};
            e=e with {AssociationFingerprint=DocumentStateFingerprint.ComputeAssociationInputs(input)};
            return Scale.Evaluate(input with {DimensionEvidence=[e]},[e],Policy);
        }
        check(Near(Evaluate(baseEvidence with {StartAnchor=new(0,0),EndAnchor=new(300,400),Axis=DocumentDimensionAxis.Aligned}).MmPerSourceUnit,.2), "aligned 300 by 400 displacement measures 500");
        check(Near(Evaluate(baseEvidence with {StartAnchor=new(0,0),EndAnchor=new(300,400),Axis=DocumentDimensionAxis.X}).MmPerSourceUnit,1.0/3), "X-linear displacement measures projected 300");
        check(Near(Evaluate(baseEvidence with {PartId="second",ViewId="second",ValueMm=250},draft with {Id="second",ViewId="second"}).MmPerSourceUnit,.5), "second detail calibrates independently to 0.5");
        Point2D Shift(Point2D p)=>new(p.X+1000,p.Y);
        var secondDraft=draft with {Id="second",ViewId="second",Outer=draft.Outer! with {Points=draft.Outer.Points.Select(Shift).ToImmutableArray()},WorkArea=new(950,-60,1550,550)};
        var secondText=text with {Id="second-text",OriginalText="250.0 mm",Quad=text.Quad.Select(Shift).ToImmutableArray()};
        var bothGeometry=geometry.Concat(geometry.Select(g=>g with {Id="second-"+g.Id,Points=g.Points.Select(Shift).ToImmutableArray()})).ToArray();
        var firstView=Association.Associate(draft,page,[text,secondText],bothGeometry).ToImmutableArray();
        var secondView=Association.Associate(secondDraft,page,[text,secondText],bothGeometry).ToImmutableArray();
        check(Near(Scale.Evaluate(draft with {DimensionEvidence=firstView},firstView,Policy).MmPerSourceUnit,.2) &&
            Near(Scale.Evaluate(secondDraft with {DimensionEvidence=secondView},secondView,Policy).MmPerSourceUnit,.5),
            "two actual dimension geometries on one page retain independent 0.2 and 0.5 scales");
        var chainGeometry=new[]{geometry[0] with {Id="stem-a",Points=[new(0,-20),new(200,-20)]},
            geometry[0] with {Id="stem-b",Points=[new(200,-20),new(500,-20)]},geometry[1],geometry[2],geometry[3],geometry[4],
            geometry[1] with {Id="joint-left",Points=[new(200,-20),new(194,-23),new(194,-17)]},
            geometry[1] with {Id="joint-right",Points=[new(200,-20),new(206,-23),new(206,-17)]},
            geometry[3] with {Id="joint-extension",Points=[new(200,0),new(200,-25)]}};
        var chainText=new[]{text with {Id="chain-left",OriginalText="40.0 mm",Quad=[new(70,-40),new(130,-40),new(130,-30),new(70,-30)]},
            text with {Id="chain-right",OriginalText="60.0 mm",Quad=[new(320,-40),new(380,-40),new(380,-30),new(320,-30)]}};
        var chainAssociated=Association.Associate(draft,page,chainText,chainGeometry).ToImmutableArray();
        check(chainAssociated.Count(e=>e.RejectionReasons.IsEmpty)==2 &&
            Near(Scale.Evaluate(draft with {DimensionEvidence=chainAssociated},chainAssociated,Policy).MmPerSourceUnit,.2),
            "actual dimension chain uses arrow direction and its shared contour anchor without borrowing the total span");
        var chain=new[]{baseEvidence with {Id="chain-a",ValueMm=40,EndAnchor=new(200,0)},baseEvidence with {Id="chain-b",ValueMm=60,StartAnchor=new(200,0)}};
        check(Scale.Evaluate(draft with {DimensionEvidence=chain.ToImmutableArray()},chain,Policy).Status==DocumentScaleStatus.Suggested, "dimension chain of 40 over 200 and 60 over 300 agrees");
        var conflict=new[]{baseEvidence,baseEvidence with {Id="same-2"},baseEvidence with {Id="same-3"},baseEvidence with {Id="conflict",ValueMm=110}};
        var conflictDraft=draft with {DimensionEvidence=conflict.ToImmutableArray()};
        check(Scale.Evaluate(conflictDraft,conflict,Policy).Status==DocumentScaleStatus.NeedsManual, "three agreeing dimensions cannot hide one active contradiction");
        check(Scale.CalibrateTwoPoints(conflictDraft,new(0,0),new(500,0),100,Policy).Status==DocumentScaleStatus.NeedsManual, "manual length alone cannot erase active contradiction");
        check(Scale.Evaluate(conflictDraft,[baseEvidence],Policy).Status==DocumentScaleStatus.NeedsManual, "passing a subset cannot hide retained contradictory evidence");
        var duplicateConflict=conflictDraft with {DimensionEvidence=[baseEvidence,baseEvidence with {ValueMm=110}]};
        check(Scale.CalibrateTwoPoints(duplicateConflict,new(0,0),new(500,0),100,Policy).Status==DocumentScaleStatus.NeedsManual, "manual input cannot bypass contradictory evidence with duplicated IDs");
        check(Scale.Evaluate(conflictDraft with {EvidenceSelections=[new("conflict",false,"wrong view")]},conflict,Policy).Status==DocumentScaleStatus.Suggested, "reasoned explicit exclusion reassesses remaining dimensions");
        check(Scale.Evaluate(conflictDraft with {EvidenceSelections=[new("conflict",false,"")]},conflict,Policy).Status==DocumentScaleStatus.NeedsManual, "exclusion without reason cannot remove contradictory evidence");
        var axes=new[]{baseEvidence,baseEvidence with {Id="vertical",Axis=DocumentDimensionAxis.Y,EndAnchor=new(0,500),ValueMm=110}};
        var anisotropic=draft with {DimensionEvidence=axes.ToImmutableArray()};
        check(Scale.Evaluate(anisotropic,axes,Policy).Status==DocumentScaleStatus.Blocked && Scale.CalibrateTwoPoints(anisotropic,new(0,0),new(500,0),100,Policy).Status==DocumentScaleStatus.Blocked, "reliable disjoint X Y intervals block automatic and manual scale");
        foreach(var constraint in Enum.GetValues<DocumentViewConstraint>())
            check(Scale.CalibrateTwoPoints(draft with {Constraints=[constraint]},new(0,0),new(500,0),100,Policy).Status==DocumentScaleStatus.Blocked, "manual length preserves blocking constraint: "+constraint);
        foreach(var span in new[]{Math.BitDecrement(100.0),100,Math.BitIncrement(100.0)})
        {
            var e=baseEvidence with {EndAnchor=new(span,0),ValueMm=20,ResolutionMm=.0001,RasterPlacementId="pixels",StartUncertaintyPx=0,EndUncertaintyPx=0};
            check((Evaluate(e,raster).Status==DocumentScaleStatus.Suggested)==(span>=100), "automatic original raster span 100 boundary: "+span);
            check((Scale.CalibrateTwoPoints(raster,new(0,0),new(span,0),20,Policy).Status==DocumentScaleStatus.Suggested)==(span>=100), "manual original raster span 100 boundary: "+span);
        }
        foreach(var error in new[]{Math.BitDecrement(1.0),1,Math.BitIncrement(1.0)})
            check((Evaluate(baseEvidence with {RasterPlacementId="pixels",StartUncertaintyPx=error,EndUncertaintyPx=error},raster).Status==DocumentScaleStatus.Suggested)==(error<=1), "endpoint uncertainty 1 pixel boundary: "+error);
        check(Evaluate(baseEvidence with {RasterPlacementId="pixels",StartUncertaintyPx=0,EndUncertaintyPx=0,EndAnchor=new(99,400),Axis=DocumentDimensionAxis.X},raster).Status==DocumentScaleStatus.NeedsManual, "large perpendicular offset cannot bypass X projected original-pixel span");
        foreach(var relative in new[]{Math.BitDecrement(.01),.01,Math.BitIncrement(.01)})
            check((Evaluate(baseEvidence with {ResolutionMm=200*relative}).Status==DocumentScaleStatus.Suggested)==(relative<=.01), "relative interval half-width 0.01 boundary: "+relative);
        foreach(var low in new[]{99.0001,99,98.9999})
        {
            var spread=new[]{baseEvidence with {ValueMm=low,ResolutionMm=low*.02},baseEvidence with {Id="upper",ValueMm=100,ResolutionMm=2}};
            check((Scale.Evaluate(draft with {DimensionEvidence=spread.ToImmutableArray()},spread,Policy).Status==DocumentScaleStatus.Suggested)==(low>=99), "nominal consensus spread below at above 0.01: "+low);
            var axisSpread=new[]{baseEvidence with {ValueMm=low,ResolutionMm=.0001},baseEvidence with {Id="y-boundary",ValueMm=100,ResolutionMm=.0001,Axis=DocumentDimensionAxis.Y,EndAnchor=new(0,500)}};
            check((Scale.Evaluate(draft with {DimensionEvidence=axisSpread.ToImmutableArray()},axisSpread,Policy).Status==DocumentScaleStatus.Blocked)==(low<99), "disjoint X Y difference below at above 0.01: "+low);
        }
        check(Evaluate(baseEvidence with {EndAnchor=new(10,0)}).Status==DocumentScaleStatus.Suggested, "native PDF vectors have no invented original-pixel minimum");
        var stretched=raster with {RasterPlacements=[raster.RasterPlacements[0] with {NativeToSource=new(2,0,0,3,-100,-100)}]};
        var conservative=Evaluate(baseEvidence with {RasterPlacementId="pixels",StartUncertaintyPx=1,EndUncertaintyPx=1,ResolutionMm=.001},stretched);
        check(conservative.Status==DocumentScaleStatus.NeedsManual, "largest native-to-source scale conservatively converts endpoint uncertainty before interval arithmetic");
        var mirrored=raster with {RasterPlacements=[raster.RasterPlacements[0] with {NativeToSource=new(-1,0,0,1,1000,-100)}]};
        check(Scale.CalibrateTwoPoints(mirrored,new(0,0),new(500,0),100,Policy).Status==DocumentScaleStatus.Suggested, "reflected original raster mapping supports manual calibration");
        foreach(var invalid in new[]{double.NaN,double.PositiveInfinity,-1.0})
        {
            check(Evaluate(baseEvidence with {RasterPlacementId="pixels",StartUncertaintyPx=invalid,EndUncertaintyPx=0},raster).Status==DocumentScaleStatus.NeedsManual, "invalid endpoint uncertainty refuses safely: "+invalid);
            check(Evaluate(baseEvidence with {ResolutionMm=invalid}).Status==DocumentScaleStatus.NeedsManual, "invalid printed resolution refuses safely: "+invalid);
        }
        check(Evaluate(baseEvidence with {RasterPlacementId="pixels",StartUncertaintyPx=null,EndUncertaintyPx=0},raster).Status==DocumentScaleStatus.NeedsManual, "unknown DTO endpoint uncertainty remains ineligible");
        foreach(var value in new[]{0.0,-1,double.NaN,double.PositiveInfinity})
        {
            check(Evaluate(baseEvidence with {ValueMm=value}).Status==DocumentScaleStatus.NeedsManual, "invalid dimension value refuses safely: "+value);
            check(Scale.CalibrateTwoPoints(draft,new(0,0),new(500,0),value,Policy).Status==DocumentScaleStatus.NeedsManual, "invalid manual length refuses safely: "+value);
        }
        check(Evaluate(baseEvidence with {ValueMm=1,ResolutionMm=2}).Status==DocumentScaleStatus.NeedsManual, "value equal to half rounding is ineligible");
        check(Evaluate(baseEvidence with {StartAnchor=new(double.NaN,0)}).Status==DocumentScaleStatus.NeedsManual, "nonfinite anchor refuses without serialization crash");
        check(Scale.CalibrateTwoPoints(draft,new(0,0),new(0,0),100,Policy).Status==DocumentScaleStatus.NeedsManual, "zero manual span refuses division by zero");
        var manualScan=raster with {SourceUnit=DocumentSourceUnit.PdfPoint,Outer=raster.Outer! with {Origin=DocumentOrigin.Manual}};
        check(Scale.CalibrateTwoPoints(manualScan,new(0,0),new(99,0),20,Policy).Status==DocumentScaleStatus.NeedsManual,
            "manually drawn contour on a scanned PDF retains the original-pixel floor");
        check(Scale.CalibrateTwoPoints(manualScan,new(0,0),new(100,0),20,Policy).Status==DocumentScaleStatus.Suggested,
            "manually drawn scanned PDF contour can use uniquely visible original raster mapping");
        var manual=Scale.CalibrateTwoPoints(raster,new(0,0),new(300,400),100,Policy);
        var manualConfirmed=Scale.Confirm(raster,manual);
        check(Near(manual.MmPerSourceUnit,.2) && manualConfirmed.Calibration?.ManualLengthMm==100 && manualConfirmed.Calibration.ManualEnd==new Point2D(300,400) && manualConfirmed.Calibration.RasterPlacementId=="pixels" && manualConfirmed.Confirmation is null, "manual diagonal calibration retains anchors length placement and separate final confirmation");
        UnknownPdfClipChecks(check);
    }
    static void UnknownPdfClipChecks(Action<bool,string> check)
    {
        const string review="MANUAL_VISIBLE_ANCHORS_REVIEW_REQUIRED";
        var transforms=new[]{
            new Affine2D(.2400000063615102,0,0,.24000000492219,0,0),
            new Affine2D(0,.25,-.25,0,620,0),
            new Affine2D(-.25,0,0,.25,864,0),
            new Affine2D(.1767766952966369,.1767766952966369,-.1767766952966369,.1767766952966369,500,0)};
        foreach(var transform in transforms)
        {
            var source=UnknownPdf(transform);
            var a=transform.Map(new(100,100));var b=transform.Map(new(600,100));
            var decision=Scale.CalibrateTwoPoints(source,a,b,100,Policy);
            check(decision.Status==DocumentScaleStatus.Suggested && decision.RasterPlacementId=="pdf-image" &&
                decision.Reasons.Contains(review) && decision.ManualStart==a && decision.ManualEnd==b,
                "manual unknown PDF clip uses unique native mapping with explicit visible-anchor review: "+transform.A+"/"+transform.B);
            var approved=decision.Status==DocumentScaleStatus.Suggested?Scale.Confirm(source,decision):null;
            check(approved?.Calibration is {OperatorConfirmed:true} && approved.Calibration.Decision.Reasons.Contains(review) &&
                approved.Calibration.RasterPlacementId=="pdf-image" && approved.RasterPlacements[0].ClipPolygon.IsEmpty && approved.Confirmation is null,
                "operator approval retains unknown clip and manual review provenance without final confirmation");
            check(Refused(()=>Scale.Confirm(source,decision with {Reasons=[]})),
                "manual review reason cannot be stripped before confirming an unknown-clip mapping");
            check(Refused(()=>Scale.Confirm(source,decision with {Reasons=decision.Reasons.Reverse().ToImmutableArray()})),
                "manual review provenance must match regenerated reason order at approval");
        }
        var pdf=UnknownPdf(new(.25,0,0,.25,0,0));
        foreach(var pixels in new[]{Math.BitDecrement(100.0),100,Math.BitIncrement(100.0)})
            check((Scale.CalibrateTwoPoints(pdf,new(0,0),new(pixels*.25,0),20,Policy).Status==DocumentScaleStatus.Suggested)==(pixels>=100),
                "unknown PDF manual fallback retains exact original 100 pixel boundary: "+pixels);
        var placement=pdf.RasterPlacements[0];
        var start=new Point2D(25,25);var end=new Point2D(150,25);
        foreach(var other in new[]{
            placement with {Id="duplicate"},
            placement with {Id="partial",NativeWidth=200,NativeHeight=200,NativeToSource=new(.25,0,0,.25,140,0)},
            placement with {Id="middle",NativeWidth=100,NativeHeight=200,NativeToSource=new(.25,0,0,.25,75,0)},
            placement with {Id="known-overlap",ClipPolygon=[new(20,20),new(160,20),new(160,40),new(20,40)]}
        })
            check(Scale.CalibrateTwoPoints(pdf with {RasterPlacements=[placement,other]},start,end,100,Policy).Status==DocumentScaleStatus.NeedsManual,
                "unknown PDF mapping refuses overlapping potentially contributing raster: "+other.Id);
        var known=placement with {Id="known",ClipPolygon=[new(0,0),new(200,0),new(200,100),new(0,100)]};
        check(Scale.CalibrateTwoPoints(pdf with {RasterPlacements=[known,placement]},start,end,100,Policy).Status==DocumentScaleStatus.NeedsManual,
            "known visible mapping cannot hide an overlapping unknown-clip raster");
        var away=placement with {Id="away",NativeToSource=new(.25,0,0,.25,1000,0)};
        check(Scale.CalibrateTwoPoints(pdf with {RasterPlacements=[placement,away]},start,end,100,Policy).Status==DocumentScaleStatus.Suggested,
            "disjoint raster mapping does not create false ambiguity");
        var clippedAway=placement with {Id="clipped-away",ClipPolygon=[new(0,100),new(200,100),new(200,200),new(0,200)]};
        check(Scale.CalibrateTwoPoints(pdf with {RasterPlacements=[placement,clippedAway]},start,end,100,Policy).Status==DocumentScaleStatus.Suggested,
            "known clip actually excluding the entire segment is not a competing mapping");
        check(Scale.CalibrateTwoPoints(pdf with {RasterPlacements=[clippedAway]},start,end,100,Policy).Status==DocumentScaleStatus.NeedsManual,
            "manual fallback never ignores a known clip excluding selected anchors");
        check(Scale.CalibrateTwoPoints(pdf with {WorkArea=new(-100,-100,1000,1000)},new(-1,25),end,100,Policy).Status==DocumentScaleStatus.NeedsManual,
            "manual unknown-clip anchor must be inside inverse-mapped native bounds");
        check(Scale.CalibrateTwoPoints(pdf with {RasterPlacements=[placement with {NativeToSource=default}]},start,end,100,Policy).Status==DocumentScaleStatus.NeedsManual,
            "manual unknown-clip mapping rejects a noninvertible transform");
        var narrow=placement with {NativeWidth=1,NativeHeight=2480,NativeToSource=new(.1767766952966369,.1767766952966369,-.1767766952966369,.1767766952966369,500,0)};
        check(Scale.CalibrateTwoPoints(pdf with {RasterPlacements=[narrow]},new(490,20),new(480,200),100,Policy).Status==DocumentScaleStatus.NeedsManual,
            "rotated native envelope is not mistaken for the actual inverse-mapped raster bounds");
        var (raster,rasterPage,text,geometry)=Fixture(true);
        var unknown=raster.RasterPlacements[0] with {ClipPolygon=[]};
        check(!Association.Associate(raster with {SourceUnit=DocumentSourceUnit.PdfPoint,RasterPlacements=[unknown]},
            rasterPage with {SourceUnit=DocumentSourceUnit.PdfPoint,RasterPlacements=[unknown]},[text],geometry).Any(e=>e.RejectionReasons.IsEmpty),
            "unknown PDF clip remains ineligible for automatic association after manual fallback is added");
        foreach(var constraint in Enum.GetValues<DocumentViewConstraint>())
            check(Scale.CalibrateTwoPoints(pdf with {Constraints=[constraint]},start,end,100,Policy).Status==DocumentScaleStatus.Blocked,
                "unknown clip manual path preserves explicit constraint: "+constraint);
        var proof=DocumentStateFingerprint.ComputeAssociationInputs(pdf);
        var conflict=new[]{Evidence() with {AssociationFingerprint=proof},Evidence() with {Id="conflict",ValueMm=110,AssociationFingerprint=proof}};
        check(Scale.CalibrateTwoPoints(pdf with {DimensionEvidence=conflict.ToImmutableArray()},start,end,100,Policy).Status==DocumentScaleStatus.NeedsManual,
            "unknown clip manual path cannot erase active conflicting evidence");
        var nonuniform=new[]{conflict[0],conflict[1] with {Axis=DocumentDimensionAxis.Y,EndAnchor=new(0,500)}};
        check(Scale.CalibrateTwoPoints(pdf with {DimensionEvidence=nonuniform.ToImmutableArray()},start,end,100,Policy).Status==DocumentScaleStatus.Blocked,
            "unknown clip manual path cannot erase active X Y nonuniform evidence");
    }
    static DocumentPartDraft UnknownPdf(Affine2D transform)
    {
        var draft=Fixture().Item1;
        var placement=new DocumentRasterPlacement {Id="pdf-image",NativeWidth=3454,NativeHeight=2480,NativeToSource=transform,ClipPolygon=[]};
        return draft with {SourceUnit=DocumentSourceUnit.PdfPoint,RasterPlacements=[placement],WorkArea=new(-1000,-1000,2000,2000),
            Outer=draft.Outer! with {Origin=DocumentOrigin.Manual}};
    }
    static DocumentDimensionEvidence Evidence() => new() {Id="dim",PartId="part",ViewId="view",OriginalText="100.0 mm",Origin=DocumentOrigin.PdfText,HasExplicitMillimetreUnit=true,ValueMm=100,ResolutionMm=.1,Kind=DocumentDimensionKind.Linear,Axis=DocumentDimensionAxis.X,TextSpanIds=["text"],DimensionPrimitiveIds=["stem"],ExtensionPrimitiveIds=["ext-a","ext-b"],ArrowTipPrimitiveIds=["arrow-a","arrow-b"],StartAnchor=new(0,0),EndAnchor=new(500,0)};
    static (DocumentPartDraft,DocumentPage,DocumentTextSpan,DocumentReferencePrimitive[]) Fixture(bool raster=false)
    {
        ImmutableArray<Point2D> clip=[new(-100,-100),new(1000,-100),new(1000,1000),new(-100,1000)];
        var placement=new DocumentRasterPlacement {Id="pixels",NativeWidth=1200,NativeHeight=1200,NativeToSource=new(1,0,0,1,-100,-100),ClipPolygon=clip};
        var draft=new DocumentPartDraft {Id="part",PageId="page",ViewId="view",SourceId="source",AnalysisRequestId="request",AnalysisRevision=7,Revision=8,SourceSha256="hash",SourceUnit=raster?DocumentSourceUnit.ImagePixel:DocumentSourceUnit.PdfPoint,RasterPlacements=raster?[placement]:[],WorkArea=new(-50,-60,550,550),Outer=DocumentRing.Create("outer",[new(0,0),new(500,0),new(500,500),new(0,500)],true,DocumentRingRole.Outer,raster?DocumentOrigin.RasterTrace:DocumentOrigin.PdfVector)};
        var page=new DocumentPage {Id="page",SourceId="source",SourceSha256="hash",SourceUnit=draft.SourceUnit,RasterPlacements=draft.RasterPlacements};
        ImmutableArray<Point2D> quad=[new(220,-40),new(280,-40),new(280,-30),new(220,-30)];
        var text=new DocumentTextSpan {Id="text",OriginalText="100.0 mm",Quad=quad,Origin=raster?DocumentOrigin.Ocr:DocumentOrigin.PdfText,Confidence=raster?95:null,Verification=raster?new(){Available=true,RequestId="request",SourceId="source",PartId="part",Revision=7,SourceSha256="hash",Text="100.0 mm",Confidence=95,RasterPlacementId="pixels",Quad=quad}:null};
        DocumentReferencePrimitive Ref(string id,DocumentReferenceKind kind,params Point2D[] points) => new(){Id=id,Kind=kind,Points=points.ToImmutableArray(),Origin=raster?DocumentOrigin.RasterTrace:DocumentOrigin.PdfVector,VisibilityVerified=true,RasterPlacementId=raster?"pixels":null,StartUncertaintyPx=raster?1:null,EndUncertaintyPx=raster?1:null};
        var geometry=new[]{Ref("stem",DocumentReferenceKind.Stroke,new(0,-20),new(500,-20)),Ref("arrow-a",DocumentReferenceKind.ArrowTip,new(0,-20),new(6,-23),new(6,-17)),Ref("arrow-b",DocumentReferenceKind.ArrowTip,new(500,-20),new(494,-23),new(494,-17)),Ref("ext-a",DocumentReferenceKind.Extension,new(0,0),new(0,-25)),Ref("ext-b",DocumentReferenceKind.Extension,new(500,0),new(500,-25))};
        return (draft,page,text,geometry);
    }
}
