using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.Core.Models;

static class DocumentGeometryChecks
{
    public static void Run(Action<bool,string> check)
    {
        var service = new DocumentPartGeometry();
        var draft = Confirm(Base());
        check(service.Validate(draft).Count==0,"confirmed calibrated single outer with one hole validates");
        var part=service.MakeConfirmedPart(draft);
        check(part.Name=="ÕÄÖÜ деталь без усечения" && part.ThicknessMm==3.5 && part.MaterialKey=="","bridge preserves full Unicode name thickness and absent machine material");
        check(part.WidthMm==200 && part.HeightMm==160 && part.Outlines.Count==2 && part.PierceCount==2,"bridge uses canonical X span times scale for outer and hole");
        check(part.Outlines.Count==2 && part.Outlines[0].Contains(new Point2D(0,160)) && part.Outlines[0].Contains(new Point2D(200,120)) && part.Outlines[1].Contains(new Point2D(20,140)),"bridge flips source Y exactly once and keeps asymmetric hole placement");
        check(part.SourceMeta.TryGetValue("quantity_was_provided",out var provided) && provided is false && part.Quantity==1 && draft.Metadata.Quantity is null,"technical Part quantity 1 does not replace missing document quantity");
        check(part.SourceMeta.TryGetValue("document_part_id",out var id) && Equals(id,"a") && part.SourceMeta.ContainsKey("document_state_fingerprint") && part.SourceMeta.ContainsKey("document_calibration"),"bridge stores draft and calibration provenance");
        check(part.SourceMeta.TryGetValue("net_area_mm2",out var area) && Math.Abs(Convert.ToDouble(area)-27600)<1e-7,"bridge scales net area without losing hole");
        void Reject(DocumentPartDraft changed,string name)
        {
            var current=Confirm(changed);
            check(service.Validate(current).Count>0 && Throws(()=>service.MakeConfirmedPart(current)),name);
        }
        check(service.Validate(draft with {Confirmation=null}).Count>0 && Throws(()=>service.MakeConfirmedPart(draft with {Confirmation=null})),"missing final confirmation blocks construction");
        check(service.Validate(draft with {Revision=8}).Count>0,"final confirmation cannot cross revisions");
        check(service.Validate(draft with {Metadata=draft.Metadata with {Quantity=2}}).Count>0,"same revision metadata edit invalidates final confirmation");
        Reject(Base() with {Outer=Base().Outer! with {Closed=false}},"open outer cannot be silently closed by legacy geometry");
        Reject(Base() with {Outer=Ring("bow",DocumentRingRole.Outer,[new(0,0),new(100,100),new(100,0),new(0,100)])},"bow tie outer is refused");
        Reject(Base() with {Outer=Ring("zero",DocumentRingRole.Outer,[new(0,0),new(50,0),new(100,0)])},"zero area outer is refused");
        Reject(Base() with {HoleCandidates=[Base().HoleCandidates[0] with {Closed=false}]},"open hole cannot become implicit closed cut");
        Reject(Base() with {HoleCandidates=[Ring("lost",DocumentRingRole.Hole,[new(20,20),new(20,20),new(20,20)])]},"degenerate hole cannot silently disappear in MakeParts");
        Reject(Base() with {HoleCandidates=[Ring("outside",DocumentRingRole.Hole,[new(200,20),new(210,20),new(210,30),new(200,30)])]},"hole outside outer is refused");
        Reject(Base() with {HoleCandidates=[Base().HoleCandidates[0] with {Role=DocumentRingRole.Unresolved}]},"unresolved hole role blocks export");
        Reject(Base() with {HoleCandidates=[Base().HoleCandidates[0] with {Role=DocumentRingRole.Outer}]},"second outer role is refused");
        Reject(Base() with {HoleCandidates=[Base().HoleCandidates[0],Ring("island",DocumentRingRole.Hole,[new(22,32),new(24,32),new(24,34),new(22,34)])]},"nested hole would create second material island and is refused");
        Reject(Base() with {Outer=Base().Outer! with {Role=DocumentRingRole.Hole}},"outer slot requires outer role");
        foreach(var constraint in Enum.GetValues<DocumentViewConstraint>())
            Reject(Base() with {Constraints=[constraint]},"blocking view constraint "+constraint+" survives manual calibration");
        var excluded=Confirm(Base() with {HoleCandidates=[Base().HoleCandidates[0],Ring("exclude",DocumentRingRole.Exclude,[new(999,999)])]});
        check(service.Validate(excluded).Count==0 && service.MakeConfirmedPart(excluded).Outlines.Count==2,"explicitly excluded candidate does not enter cut geometry");
        Reject(Base() with {Metadata=Base().Metadata with {ThicknessMm=null}},"missing thickness blocks confirmed part");
        var stale=draft with {Calibration=draft.Calibration! with {EvidenceFingerprint="old"}};
        stale=Final(stale);
        check(service.Validate(stale).Count>0,"fresh final confirmation cannot hide stale calibration input fingerprint");
        var unapproved=Final(draft with {Calibration=draft.Calibration! with {OperatorConfirmed=false}});
        check(service.Validate(unapproved).Count>0,"final confirmation cannot replace calibration operator approval");
        foreach(double scale in new[] {0.0,-1,double.NaN,double.PositiveInfinity})
        {
            // Invalid JSON numbers cannot be fingerprinted; validation must reject before fingerprinting them.
            var invalid=draft with {Calibration=draft.Calibration! with {Decision=draft.Calibration.Decision with {MmPerSourceUnit=scale}}};
            check(service.Validate(invalid).Count>0,"invalid scale refused without fingerprint exception: "+scale);
        }
        var blocked=Final(draft with {Calibration=draft.Calibration! with {Decision=draft.Calibration.Decision with {Status=DocumentScaleStatus.Blocked}}});
        check(service.Validate(blocked).Count>0,"blocked calibration decision cannot be exported");
        var qty=Confirm(Base() with {Metadata=Base().Metadata with {Quantity=7,Material="unknown alloy"}});
        var qtyPart=service.MakeConfirmedPart(qty);
        check(qtyPart.Quantity==7 && qtyPart.MaterialKey=="" && Equals(qtyPart.SourceMeta.GetValueOrDefault("document_quantity"),7) && Equals(qtyPart.SourceMeta.GetValueOrDefault("quantity_was_provided"),true),"provided quantity and literal material provenance survive without machine material guess");
    }

    private static DocumentPartDraft Base()=>new() {Id="a",PageId="p",ViewId="view",SourceSha256="sha",SourceStateFingerprint="page-state",Revision=3,WorkArea=new(10,20,110,100),
        Metadata=new("ÕÄÖÜ деталь без усечения",3.5,null,null),
        Outer=Ring("outer",DocumentRingRole.Outer,[new(10,20),new(110,40),new(110,100),new(10,100)]),
        HoleCandidates=[Ring("hole",DocumentRingRole.Hole,[new(20,30),new(30,30),new(30,40),new(20,40)])]};
    private static DocumentRing Ring(string id,DocumentRingRole role,Point2D[] points)=>DocumentRing.Create(id,points,true,role,DocumentOrigin.Manual);
    private static DocumentPartDraft Confirm(DocumentPartDraft draft)
    {
        string fingerprint=DocumentStateFingerprint.ComputeCalibrationInputs(draft);
        draft=draft with {Calibration=new() {OperatorConfirmed=true,EvidenceFingerprint=fingerprint,Decision=new() {Status=DocumentScaleStatus.Suggested,MmPerSourceUnit=2,MinScale=1.99,MaxScale=2.01,StateFingerprint=fingerprint}}};
        return Final(draft);
    }
    private static DocumentPartDraft Final(DocumentPartDraft draft)=>draft with {Confirmation=new(draft.Id,draft.Revision,DocumentStateFingerprint.Compute(draft))};
    private static bool Throws(Action action) {try {action();return false;} catch(ArgumentException) {return true;} catch(InvalidOperationException) {return true;} }
}
