using System.Text;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.Core.Models;

static class DocumentMetadataChecks
{
    public static void Run(Action<bool,string> check)
    {
        var service = new DocumentMetadataService();
        var page = new DocumentPage { Id="p", SourceSha256="sha", Bounds=new(0,0,500,500) };
        var draft = new DocumentPartDraft { Id="a",PageId="p",ViewId="a-view",SourceSha256="sha",WorkArea=new(0,0,200,200) };
        var unicode = "O\u0303A\u0308O\u0308U\u0308 очень длинное название детали";
        var result = service.Suggest(page,draft,[Text("name","Nimetus: "+unicode,10,10,180),Text("thick","Paksus: 3,5 mm",10,30),Text("q-label","Kogus:",10,50,40),Text("q-value","2tk",55,50,25),Text("mat","Materjal: X-UNKNOWN",10,70)]);
        check(result.Values.Name == "ÕÄÖÜ очень длинное название детали" && result.Values.Name.IsNormalized(NormalizationForm.FormC),"metadata NFC Unicode and long drawing name remain intact");
        check(result.Values.ThicknessMm == 3.5 && result.Values.Quantity == 2,"metadata comma thickness and split label/value quantity associate spatially");
        check(result.QuantityEvidence.SourceIds.Contains("q-label") && result.QuantityEvidence.SourceIds.Contains("q-value") && result.QuantityEvidence.Reasons.Length>0,"metadata split association retains both source boxes and reason");
        check(result.Values.Material == "X-UNKNOWN" && result.MaterialEvidence.SourceIds.Contains("mat"),"unknown material stays a literal suggestion with provenance");
        check(draft.Metadata.Name == "" && draft.Metadata.Quantity is null && draft.Confirmation is null,"suggestions never mutate or confirm operator metadata");
        var weak = service.Suggest(page,draft,[Text("weak","2fk",10,50),Text("dim","3",10,30)]);
        check(weak.Values.Quantity is null && weak.QuantityEvidence.SourceIds.Contains("weak") && weak.QuantityEvidence.Reasons.Length>0,"ambiguous OCR 2fk is retained for review without asserting 2tk");
        check(weak.Values.ThicknessMm is null && service.Validate(new("valid",null,null,null)).Count>0,"standalone 3 is not thickness and missing thickness needs input");
        var unrelated = service.Suggest(page,draft,[Text("q-label","Kogus:",10,10,40),Text("near-dim","300",55,30,30),Text("far-q","2tk",150,150)]);
        check(unrelated.Values.Quantity is null,"label does not absorb unrelated dimension number or distant quantity");
        var missing = service.Suggest(page,draft,[Text("name","Name: bracket",10,10)]);
        check(missing.Values.Quantity is null && missing.Values.ThicknessMm is null,"missing quantity and thickness remain null");
        var a = service.Suggest(page,draft,[Text("a","Name: Part A",10,10),Text("b","Name: Part B",250,10),Text("total","Total quantity: 9",10,400)]);
        var b = service.Suggest(page,draft with {Id="b",ViewId="b-view",WorkArea=new(240,0,440,200)},[Text("a","Name: Part A",10,10),Text("b","Name: Part B",250,10),Text("total","Total quantity: 9",10,400)]);
        check(a.Values.Name=="Part A" && b.Values.Name=="Part B" && a.Values.Quantity is null && b.Values.Quantity is null,"separate work areas own distinct names and do not inherit sheet total");
        var conflict = service.Suggest(page,draft,[Text("q1","Qty: 2",10,10),Text("q2","Quantity: 4",10,30)]);
        check(conflict.Values.Quantity is null && conflict.QuantityEvidence.SourceIds.Contains("q1") && conflict.QuantityEvidence.SourceIds.Contains("q2"),"conflicting quantities remain ambiguous with all source ids");
        var english = service.Suggest(page,draft,[Text("code","Designation: ABC-77",10,10),Text("thick","Thickness: 2.25 mm",10,30),Text("q","Quantity: 4 pcs",10,50)]);
        check(english.Values.Name=="ABC-77" && english.Values.ThicknessMm==2.25 && english.Values.Quantity==4,"English designation thickness and quantity fields parse");
        var overlapPage = page with {ViewProposals=[new() {Id="a-view",WorkArea=draft.WorkArea},new() {Id="other",WorkArea=new(0,0,200,200)}]};
        var overlap = service.Suggest(overlapPage,draft,[Text("shared","Kogus: 7",10,10)]);
        check(overlap.Values.Quantity is null && overlap.QuantityEvidence.SourceIds.Contains("shared"),"overlapping view ownership cannot assign a shared quantity");
        check(service.Validate(new("Unicode Õ имя",1.2,null,null)).Count==0,"valid metadata allows absent quantity and material");
        check(service.Validate(new(" ",double.NaN,0,null)).Count>=3,"blank name nonfinite thickness and nonpositive provided quantity fail validation");
        check(service.Validate(new("x",-1,-2,null)).Count>=2,"negative thickness and quantity are refused");
        var wrongPage=service.Suggest(page,draft with {PageId="other"},[Text("x","Qty: 3",10,10)]);
        check(wrongPage.Values.Quantity is null,"page mismatch cannot transfer metadata suggestions");
        var competing=service.Suggest(page,draft with {ViewId="v"},[
            Text("thickness-label","Paksus:",10,10,30),Text("quantity-label","Kogus:",10,20,30),Text("value","3",45,15,10)]);
        check(competing.Values.ThicknessMm is null && competing.Values.Quantity is null,"one bare numeric occurrence claimed by thickness and quantity leaves both fields unresolved");
        string[] competingIds=["thickness-label","quantity-label","value"];
        check(competing.ThicknessEvidence.SourceIds.ToHashSet().SetEquals(competingIds) && competing.ThicknessEvidence.Reasons.Any(r=>r.Contains("ownership",StringComparison.OrdinalIgnoreCase)),"ambiguous thickness retains shared value competing label ids and ownership reason");
        check(competing.QuantityEvidence.SourceIds.ToHashSet().SetEquals(competingIds) && competing.QuantityEvidence.Reasons.Any(r=>r.Contains("ownership",StringComparison.OrdinalIgnoreCase)),"ambiguous quantity retains shared value competing label ids and ownership reason");
        foreach(var (combinedText,expectedQuantity) in new[] {("Paksus: 3; Kogus: 3",3),("Paksus: 3 Kogus: 7",7)})
        {
            var labelled=service.Suggest(page,draft,[Text("combined-fields",combinedText,10,10,180)]);
            check(labelled.Values.ThicknessMm==3 && labelled.Values.Quantity==expectedQuantity && labelled.ThicknessEvidence.SourceIds.Contains("combined-fields") && labelled.QuantityEvidence.SourceIds.Contains("combined-fields"),"distinct explicitly labelled numeric occurrences in one source span remain usable: "+combinedText);
        }
        var sharedSourceId=service.Suggest(page,draft,[Text("same-source","Paksus: 3",10,10),Text("same-source","Kogus: 5",10,30)]);
        check(sharedSourceId.Values.ThicknessMm==3 && sharedSourceId.Values.Quantity==5,"source id shared by distinct explicitly labelled boxes does not imply shared numeric occurrence");
    }

    private static DocumentTextSpan Text(string id,string text,double x,double y,double width=110)
        => new() {Id=id,OriginalText=text,Origin=DocumentOrigin.Ocr,Confidence=95,Quad=[new(x,y),new(x+width,y),new(x+width,y+10),new(x,y+10)]};
}
