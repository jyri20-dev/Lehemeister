using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using FinestSteelCalculator.Core.Common;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.App.Wpf.Views;

public sealed partial class DocumentPreparationWindow
{
    readonly Dictionary<string,(string Name,string Thickness,string Quantity,string Material)> pendingFields=new();
    readonly Dictionary<string,string> manualValues=new();
    readonly Dictionary<string,DocumentPartDraft> decidedFor=new();
    readonly Dictionary<string,Stack<int>> redoGroups=new();
    void WireReview()
    {
        parts.SelectionChanged+=(_,_)=>{if(!refreshing&&parts.SelectedItem is ListBoxItem{Tag:string id})Session?.SelectDraft(id);};
        proposals.SelectionChanged+=(_,_)=>{if(!refreshing&&proposals.SelectedItem is ComboBoxItem{Tag:string id})Change(()=>Session!.ApplyEdit(Active!.Id,new DocumentEdit.SelectProposal(id)),true);};
        millimetres.Checked+=(_,_)=>{if(!refreshing)Change(()=>Session!.SetMillimetresConfirmed(Active!.Id,true),true);};
        millimetres.Unchecked+=(_,_)=>{if(!refreshing)Change(()=>Session!.SetMillimetresConfirmed(Active!.Id,false),true);};
        Canvas.WorkAreaSelected+=area=>Change(()=>Session!.ApplyEdit(Active!.Id,new DocumentEdit.SetWorkArea(area)),true);
        Canvas.MaterialSeedPicked+=point=>Change(()=>Session!.ApplyEdit(Active!.Id,new DocumentEdit.SetSeed(point)),true);
        Canvas.RingEdited+=edit=>Change(()=>Session!.ApplyEdit(Active!.Id,edit),true);
        Canvas.CalibrationPointsPicked+=(a,b)=>
        {
            if(Active is not {} draft)return;
            if(draft.Calibration!=null)
            {
                refreshing=true;
                try{Session!.SetEvidence(draft.Id,draft.DimensionEvidence);}
                finally{refreshing=false;}
            }
            manualAnchors[draft.Id]=(a,b);decisions.Remove(draft.Id);
            status.Text=T("Klõpsa mõõdulõigu mõlemal otsal ja sisesta selle tegelik pikkus.");
            Refresh();manualLength.Focus();
        };
        evidence.SelectionChanged+=(_,_)=>{if(!refreshing){if(evidence.SelectedItem!=null)metadataEvidence.SelectedItem=null;DrawEvidence();}};
        manualLength.TextChanged+=(_,_)=>
        {
            if(refreshing||Active is not {} draft)return;
            manualValues[draft.Id]=manualLength.Text;
            decisions.Remove(draft.Id);redoGroups.Remove(draft.Id);
            if(draft.Calibration!=null||draft.Confirmation!=null)
            {
                refreshing=true;
                try{Session!.SetEvidence(draft.Id,draft.DimensionEvidence);}
                finally{refreshing=false;Refresh();}
            }
            status.Text=T("Käsimõõt muutus. Arvuta ja kinnita mõõtkava uuesti.");
            UpdateButtons();
        };
        metadataEvidence.SelectionChanged+=(_,_)=>
        {if(!refreshing){if(metadataEvidence.SelectedItem!=null)evidence.SelectedItem=null;DrawEvidence();}};
        foreach(var field in new[]{partName,thickness,quantity,material})
            field.TextChanged+=(_,_)=>
            {
                if(refreshing||Active is not {} draft)return;
                pendingFields[draft.Id]=(partName.Text,thickness.Text,quantity.Text,material.Text);
                redoGroups.Remove(draft.Id);
                if(draft.Calibration!=null||draft.Confirmation!=null)
                {
                    // Pending text is not valid metadata yet, but must immediately revoke export approval.
                    refreshing=true;
                    try{Session!.SetMetadata(draft.Id,draft.Metadata);Evaluate(draft.Id);}
                    finally{refreshing=false;Refresh();}
                }
                status.Text=T("Muudetud väljad vajavad rakendamist.");UpdateFieldWarning();RefreshExportPreview();UpdateButtons();
            };
    }
    public void LoadPage(DocumentPage page,string? inputPath=null)
    {
        ArgumentNullException.ThrowIfNull(page);
        CancelPending();decisions.Clear();decidedFor.Clear();manualAnchors.Clear();manualValues.Clear();pendingFields.Clear();redoGroups.Clear();ResultParts=[];LastExportReport=null;exportResults.Text="";
        if(Session!=null)Session.Changed-=SessionChanged;
        Session=new(page);Session.Changed+=SessionChanged;
        if(inputPath!=null)file.Text=inputPath;
        Refresh();Canvas.Fit();
    }
    void SessionChanged(object? sender,EventArgs args){if(!refreshing)Refresh();}
    void AddDetail()
    {
        if(Session==null)return;
        string id=Guid.NewGuid().ToString("N");var page=Session.Page;
        refreshing=true;
        try
        {
            Session.AddDraft(new(){Id=id,ViewId=id,WorkArea=page.Bounds});
            Session.SelectDraft(id);
            Reassociate(id);
        }
        finally{refreshing=false;Refresh();}
        SelectMode(DocumentCanvasMode.WorkArea);
    }
    void Change(Action action,bool reassociate)
    {
        if(Active is not {} draft)return;
        refreshing=true;
        try
        {
            action();
            redoGroups.Remove(draft.Id);
            if(reassociate)
            {
                manualAnchors.Remove(draft.Id);Reassociate(draft.Id);
                foreach(var other in Session!.Drafts.Where(d=>d.Id!=draft.Id))Reassociate(other.Id,true,true);
            }
            else Evaluate(draft.Id);
        }
        catch(Exception ex){Problem("Kontrolli kontuuri, ava rolle, metaandmeid ja kinnita mõõtkava uuesti.",ex.Message);}
        finally{refreshing=false;Refresh();}
    }
    IReadOnlyList<DocumentTextSpan> TextFor(string id)
        =>Session!.Page.TextSpans.Concat(Session.GetAnalysis(id)?.TextSpans??[]).GroupBy(t=>t.Id).Select(g=>g.Last()).ToArray();
    IReadOnlyList<DocumentReferencePrimitive> GeometryFor(string id)
        =>Session!.Page.ReferencePrimitives.Concat(Session.GetAnalysis(id)?.ReferencePrimitives??[]).GroupBy(t=>t.Id).Select(g=>g.Last()).ToArray();
    void Reassociate(string id,bool preserveHistory=false,bool keepPending=false)
    {
        var draft=Session!.GetDraft(id);var text=TextFor(id);var before=draft;
        var suggestions=metadataService.Suggest(Session.Page,draft,text);
        if(!preserveHistory||JsonSerializer.Serialize(suggestions,DocumentJson.Options)!=JsonSerializer.Serialize(draft.MetadataSuggestions,DocumentJson.Options))
        {Session.SetMetadataSuggestions(id,suggestions);if(preserveHistory)redoGroups.Remove(id);}
        draft=Session.GetDraft(id);
        // Store every record, including rejected/conflicting evidence, before evaluating this revision.
        var associated=association.Associate(draft,Session.Page,text,GeometryFor(id)).ToImmutableArray();
        if(!preserveHistory||JsonSerializer.Serialize(associated,DocumentJson.Options)!=JsonSerializer.Serialize(draft.DimensionEvidence,DocumentJson.Options))
        {Session.SetEvidence(id,associated);if(preserveHistory)redoGroups.Remove(id);}
        // A pending decision computed for this exact, unchanged draft record of another part is still valid; any new record is evaluated afresh.
        if(!(keepPending&&ReferenceEquals(Session.GetDraft(id),before)&&decisions.ContainsKey(id)&&ReferenceEquals(decidedFor.GetValueOrDefault(id),before)))Evaluate(id);
    }
    static string ReviewState(DocumentPartDraft draft)=>JsonSerializer.Serialize(draft with
    {Revision=0,Calibration=null,Confirmation=null,DimensionEvidence=[],MetadataSuggestions=new()},DocumentJson.Options);
    void RestoreReview(bool redo)
    {
        if(Active is not {} draft)return;
        refreshing=true;
        try
        {
            var state=ReviewState(draft);int count=0;
            if(redo)
            {
                int steps=redoGroups.TryGetValue(draft.Id,out var groups)&&groups.Count>0?groups.Pop():1;
                while(count<steps&&Session!.CanRedo(draft.Id)){Session.Redo(draft.Id);count++;}
            }
            else
            {
                // Association and suggestions are derived commits. A single user Undo crosses those
                // snapshots and the actual edit; remember the exact count for the matching Redo.
                while(Session!.CanUndo(draft.Id))
                {Session.Undo(draft.Id);count++;if(ReviewState(Session.GetDraft(draft.Id))!=state)break;}
                if(count>0){if(!redoGroups.TryGetValue(draft.Id,out var groups))redoGroups[draft.Id]=groups=new();groups.Push(count);}
            }
            manualAnchors.Remove(draft.Id);
            // Re-run real association, but do not add duplicate housekeeping history or clear Redo
            // when the restored snapshot already stores that exact complete result.
            Reassociate(draft.Id,true);
            foreach(var other in Session!.Drafts.Where(d=>d.Id!=draft.Id))Reassociate(other.Id,true,true);
        }
        finally{refreshing=false;Refresh();}
    }
    void Evaluate(string id)
    {var draft=Session!.GetDraft(id);decisions[id]=scaleService.Evaluate(draft,draft.DimensionEvidence,DocumentScalePolicy.V1);decidedFor[id]=draft;}
    bool TryFields(out DocumentPartMetadata metadata)
    {
        metadata=new(partName.Text,null,null,string.IsNullOrWhiteSpace(material.Text)?null:material.Text);
        // Jüri 11: tühi paksus on lubatud (kaust „Paksuseta”, punane hoiatus); vale paksus mitte.
        double? t=null;
        if(!string.IsNullOrWhiteSpace(thickness.Text)){if(!NumberInput.TryParse(thickness.Text,out var value,"mm")||!double.IsFinite(value)||value<=0)return false;t=value;}
        int? q=null;
        if(!string.IsNullOrWhiteSpace(quantity.Text)){if(!NumberInput.TryParseInt(quantity.Text,out int value)||value<=0)return false;q=value;}
        metadata=metadata with {ThicknessMm=t,Quantity=q};
        return metadataService.Validate(metadata,requireThickness:false).Count==0;
    }
    void ApplyMetadata()
    {
        if(Active is not {} draft)return;
        if(NameWarning(partName.Text) is {} bad){Problem(bad);return;}
        if(!TryFields(out var value)){Problem("Kontrolli nime, positiivset paksust ja valikulist täisarvulist kogust.");return;}
        pendingFields.Remove(draft.Id);
        Change(()=>Session!.SetMetadata(draft.Id,value),false);
        status.Text=T("Väljad rakendatud. Kontrolli mõõtkava ja kinnita detail.");
    }
    void UseMetadataSuggestions()
    {
        if(Active is not {} draft)return;
        var values=draft.MetadataSuggestions.Values;
        partName.Text=string.IsNullOrWhiteSpace(values.Name)?partName.Text:values.Name;
        if(values.ThicknessMm.HasValue)thickness.Text=Number(values.ThicknessMm.Value);
        if(values.Quantity.HasValue)quantity.Text=values.Quantity.Value.ToString(CultureInfo.CurrentCulture);
        if(values.Material!=null)material.Text=values.Material;
        ApplyMetadata();
    }
    void SetRole(DocumentRingRole role)
    {
        string? id=(rings.SelectedItem as ListBoxItem)?.Tag as string??Canvas.SelectedRingId;
        if(id!=null)Change(()=>Session!.ApplyEdit(Active!.Id,new DocumentEdit.SetRole(id,role)),true);
    }
    void CloseRing()
    {
        if(rings.SelectedItem is ListBoxItem{Tag:string id})Change(()=>Session!.ApplyEdit(Active!.Id,new DocumentEdit.CloseRing(id)),true);
        else Canvas.CloseSelectedRing();
    }
    void DeleteSelected()
    {
        if(Canvas.Mode==DocumentCanvasMode.Calibration)return;
        if(rings.SelectedItem is ListBoxItem{Tag:string id})Change(()=>Session!.ApplyEdit(Active!.Id,new DocumentEdit.DeleteRing(id)),true);
        else Canvas.DeleteSelection();
    }
    void ExcludeEvidence()
    {
        if(evidence.SelectedItem is ListBoxItem{Tag:string id})
            Change(()=>Session!.ApplyEdit(Active!.Id,new DocumentEdit.ExcludeEvidence(id,excludeReason.Text)),false);
    }
    void MeasureScale()
    {
        if(Active is not {} draft||!manualAnchors.TryGetValue(draft.Id,out var anchors))return;
        if(!NumberInput.TryParse(manualLength.Text,out var length,"mm")||length<=0||!double.IsFinite(length))
        {Problem("Klõpsa mõõdulõigu mõlemal otsal ja sisesta selle tegelik pikkus.");return;}
        decisions[draft.Id]=scaleService.CalibrateTwoPoints(draft,anchors.A,anchors.B,length,DocumentScalePolicy.V1);decidedFor[draft.Id]=draft;
        Refresh();
    }
    void ApproveScale()
    {
        if(Active is not {} draft||ActiveDecision is not {Status:DocumentScaleStatus.Suggested} decision)return;
        if(pendingFields.ContainsKey(draft.Id)){Problem("Muudetud väljad vajavad rakendamist.");return;}
        // This explicit click is also the visible-anchor review for unknown PDF clips. Keep the exact decision reasons.
        refreshing=true;
        try
        {
            Session!.SetCalibration(draft.Id,new(){Decision=decision,OperatorConfirmed=true,EvidenceFingerprint=decision.StateFingerprint});
            status.Text=T("Mõõtkava kinnitatud. Kontrolli kontuuri ja välju ning kinnita detail.");
        }
        finally{refreshing=false;Refresh();}
    }
    void ConfirmPart()
    {
        if(Active is not {} draft)return;
        if(pendingFields.ContainsKey(draft.Id)){Problem("Muudetud väljad vajavad rakendamist.");return;}
        // Jüri 3: nime ei lühendata vaikselt; operaator parandab nime ja kinnitab siis.
        if(NameWarning(draft.Metadata.Name) is {} bad){Problem(bad);return;}
        Session!.Confirm(draft.Id);
        status.Text=T(draft.Metadata.ThicknessMm is null?"Detail kinnitatud ilma paksuseta: DXF läheb kausta „Paksuseta”; enne kalkulatsiooni määra paksus.":"Detail kinnitatud. Võid jätkata järgmise detailiga.");
    }
    /// <summary>Korrastaja nimereegel (<see cref="SorterNames"/>) puhastatud nimele; null = sobib.</summary>
    internal static string? NameWarning(string? name)
    {
        string text=(name??"").Normalize(System.Text.NormalizationForm.FormC);
        string clean=SorterNames.Clean(text);
        if(SorterNaming.Localize(SorterNames.Problem(clean)) is not {} problem)return null;
        return T("Nimi ei sobi")+": "+problem+(clean!=text?" ("+T("failinimi")+" "+clean+")":"")+". "+T("Lühenda nime ise; programm nime ei lühenda.");
    }
    void UpdateFieldWarning()
    {
        var lines=new List<string>();
        bool missingThickness=Active!=null&&string.IsNullOrWhiteSpace(thickness.Text);
        if(Active!=null&&!string.IsNullOrWhiteSpace(partName.Text)&&NameWarning(partName.Text) is {} bad)lines.Add(bad);
        if(missingThickness)lines.Add(T("Paksus puudub: kinnitatud detail salvestub kausta „Paksuseta”. Kalkulatsiooniks ja tootmiseks määra paksus."));
        fieldWarning.Text=string.Join(Environment.NewLine,lines);fieldWarning.Visibility=lines.Count>0?Visibility.Visible:Visibility.Collapsed;
        if(missingThickness)thickness.SetResourceReference(Control.BorderBrushProperty,"Theme.Named.DangerBrush");
        else thickness.ClearValue(Control.BorderBrushProperty);
    }
    void ToggleImage()
    {
        if(Active is not {} draft||images.SelectedItem is not ListBoxItem{Tag:string id})return;
        bool exclude=!draft.ExcludedRasterPlacementIds.Contains(id);
        Change(()=>Session!.ApplyEdit(draft.Id,new DocumentEdit.SetImageExcluded(id,exclude)),true);
        status.Text=T(exclude?"Pilt jäetud välja: see pole kontuuri ega mõõtkava allikas.":"Pilt võetud tagasi.");
    }
    void Refresh()
    {
        if(refreshing)return;refreshing=true;
        try
        {
            var draft=Active;
            parts.Items.Clear();
            if(Session!=null)
                foreach(var item in Session.Drafts)
                {
                    var row=new ListBoxItem{Tag=item.Id,Content=new TextBlock{Text=(string.IsNullOrWhiteSpace(item.Metadata.Name)?T("Detail")+" "+(parts.Items.Count+1):item.Metadata.Name)+"\n"+T(item.HasValidConfirmation?"Kinnitatud":"Ülevaatus")
                        +(item.Metadata.ThicknessMm is null&&!string.IsNullOrWhiteSpace(item.Metadata.Name)?" · "+T("paksuseta"):""),TextWrapping=TextWrapping.Wrap},Padding=new(6)};
                    // Jüri 11: paksuseta detail on nimekirjas punane.
                    if(item.Metadata.ThicknessMm is null&&!string.IsNullOrWhiteSpace(item.Metadata.Name))((TextBlock)row.Content).SetResourceReference(TextBlock.ForegroundProperty,"Theme.Named.DangerBrush");
                    parts.Items.Add(row);if(item.Id==draft?.Id)parts.SelectedItem=row;
                }
            proposals.Items.Clear();proposals.Items.Add(new ComboBoxItem{Content=T("Vali ettepanek")});proposals.SelectedIndex=0;
            rings.Items.Clear();evidence.Items.Clear();metadataEvidence.Items.Clear();images.Items.Clear();
            if(Session!=null)Canvas.SetContext(Session.Page,draft,Canvas.Viewport);
            if(draft!=null)
            {
                ShowMetadataSuggestions(draft);
                foreach(var proposal in draft.Proposals)
                {var item=new ComboBoxItem{Tag=proposal.Id,Content=T("Ettepanek")+" "+(proposals.Items.Count)+(proposal.ThresholdUsed is int t?" · "+t:"")};proposals.Items.Add(item);if(proposal.Id==draft.SelectedProposalId)proposals.SelectedItem=item;}
                if(pendingFields.TryGetValue(draft.Id,out var fields))
                {partName.Text=fields.Name;thickness.Text=fields.Thickness;quantity.Text=fields.Quantity;material.Text=fields.Material;}
                else{partName.Text=draft.Metadata.Name;thickness.Text=draft.Metadata.ThicknessMm is double t?Number(t):"";quantity.Text=draft.Metadata.Quantity?.ToString(CultureInfo.CurrentCulture)??"";material.Text=draft.Metadata.Material??"";}
                foreach(var ring in (draft.Outer is {} outer?new[]{outer}:[]).Concat(draft.HoleCandidates))
                    rings.Items.Add(new ListBoxItem{Tag=ring.Id,Content=T(ring.Role switch{DocumentRingRole.Outer=>"Välispiir",DocumentRingRole.Hole=>"Ava",DocumentRingRole.Exclude=>"Välistatud",_=>"Lahendamata"})+" · "+ring.Points.Length});
                foreach(var item in draft.DimensionEvidence)
                {
                    bool excluded=draft.EvidenceSelections.Any(s=>s.EvidenceId==item.Id&&!s.Included);
                    evidence.Items.Add(new ListBoxItem{Tag=item.Id,Content=new TextBlock{Text=item.OriginalText+"\n"+(excluded?T("Välistatud"):Reason(item.RejectionReasons)),TextWrapping=TextWrapping.Wrap}});
                }
                int imageNumber=0;
                foreach(var image in Session!.ImagesInArea(draft.WorkArea))
                    images.Items.Add(new ListBoxItem{Tag=image.Id,Content=T("Pilt")+" "+(++imageNumber)+" · "+image.NativeWidth+"×"+image.NativeHeight+" px · "+
                        T(draft.ExcludedRasterPlacementIds.Contains(image.Id)?"välja jäetud":"arvestatakse")});
                millimetres.IsChecked=draft.MillimetresConfirmed;
                manualLength.Text=manualValues.GetValueOrDefault(draft.Id,"");
            }
            else{partName.Text=thickness.Text=quantity.Text=material.Text=manualLength.Text="";millimetres.IsChecked=false;}
            var decision=draft?.Calibration?.Decision??ActiveDecision;
            scaleText.Text=ScaleSummary(draft,decision);DrawEvidence();UpdateFieldWarning();RefreshExportPreview();UpdateButtons();
        }
        finally{refreshing=false;}
    }
    void UpdateButtons()
    {
        bool active=Active!=null,dirty=active&&pendingFields.ContainsKey(Active!.Id);
        foreach(string name in new[]{"Analyze","ModeSelect","ModeWorkArea","ModeMaterialSeed","ModeDrawOuter","ModeDrawHole","ModeEditVertices","ModeCalibration","ApplyMetadata","UseMetadata","MeasureScale","ExcludeEvidence","RoleOuter","RoleHole","RoleExclude"})
            ((Button)FindName(name)).IsEnabled=active&&!closed;
        ((Button)FindName("AddDetail")).IsEnabled=Session!=null&&!closed;
        ((Button)FindName("ToggleImage")).IsEnabled=active&&!closed&&images.Items.Count>0&&Session!.Page.SourceUnit==DocumentSourceUnit.PdfPoint;
        ((Button)FindName("ApproveScale")).IsEnabled=!dirty&&ActiveDecision?.Status==DocumentScaleStatus.Suggested&&Active?.Calibration==null;
        ((Button)FindName("ConfirmPart")).IsEnabled=!dirty&&Active?.Calibration?.OperatorConfirmed==true&&!Active.HasValidConfirmation;
        bool confirmed=Session?.Drafts.Any(d=>d.HasValidConfirmation)==true;
        ((Button)FindName("SaveDxf")).IsEnabled=confirmed&&!exporting&&!closed;
        ((Button)FindName("AddCalculation")).IsEnabled=confirmed&&!exporting&&!closed;
        ((Button)FindName("Undo")).IsEnabled=active&&Session!.CanUndo(Active!.Id);
        ((Button)FindName("Redo")).IsEnabled=active&&Session!.CanRedo(Active!.Id);
        ((Button)FindName("CancelAnalysis")).IsEnabled=pending.Count>0;
    }
    static string Number(double value)=>value.ToString("0.###",CultureInfo.CurrentCulture);
    void ShowMetadataSuggestions(DocumentPartDraft draft)
    {
        var suggestions=draft.MetadataSuggestions;var values=suggestions.Values;var spans=TextFor(draft.Id);
        foreach(var (label,value,proof) in new (string,string?,DocumentFieldEvidence)[]
        {
            ("Nimi",values.Name,suggestions.NameEvidence),
            ("Paksus mm",values.ThicknessMm is double t?Number(t):null,suggestions.ThicknessEvidence),
            ("Kogus (valikuline)",values.Quantity?.ToString(CultureInfo.CurrentCulture),suggestions.QuantityEvidence),
            ("Materjal (valikuline)",values.Material,suggestions.MaterialEvidence)
        })
        {
            bool hasValue=!string.IsNullOrWhiteSpace(value);
            string explanation=hasValue?"Ettepanek vajab kontrolli. Vali rida allika esiletõstmiseks.":
                proof.SourceIds.Length>0?"Ebaselge ettepanek. Kontrolli allikaid ja sisesta väärtus käsitsi.":
                "Usaldusväärne ettepanek puudub. Vajadusel sisesta väärtus käsitsi.";
            string source=string.Join("\n",spans.Where(s=>proof.SourceIds.Contains(s.Id)).Select(s=>T("Allikas")+": "+s.OriginalText));
            metadataEvidence.Items.Add(new ListBoxItem{Tag=proof,Content=new TextBlock
            {Text=T(label)+": "+(hasValue?value:T("Puudub"))+"\n"+T(explanation)+(source.Length>0?"\n"+source:""),TextWrapping=TextWrapping.Wrap}});
        }
    }
    static string Reason(IEnumerable<string> codes)
    {
        var reasons=string.Join(" ",codes);
        string label=reasons.Contains("MANUAL_VISIBLE_ANCHORS_REVIEW_REQUIRED")?"PDF-i täpne lõikeala on teadmata. Enne mõõtkava kinnitamist kontrolli, et mõlemad valitud otspunktid kuuluvad nähtaval lähtepildil sellele detailile.":
            reasons.Contains("BELOW_100")?"Mõõdulõik peab katma vähemalt 100 algpildi pikslit. Vali pikem lõik.":
            reasons.Contains("CONFLICT")?"Mõõdud on vastuolus. Vali vale tõend, kirjuta põhjus ja jäta see välja.":
            reasons.Contains("NonUniformScale")||reasons.Contains("Perspective")||reasons.Contains("BrokenView")||reasons.Contains("MissingGeometry")?"Vaade ei ole sobiv tasapinnaline lõikedetail. Vali täielik moonutusteta vaade.":
            reasons.Contains("MAPPING")?"Pildi seos on ebaselge. Vali mõlemad punktid ühe nähtava lähtepildi sees või jäta segav pilt (logo, tempel) loendis „Pildid tööalas” välja.":
            reasons.Contains("OUTER_CONTOUR")||reasons.Contains("SELECTED_CONTOUR")?"Vali suletud välispiir või joonista see käsitsi.":
            reasons.Contains("OPERATOR_CONFIRMATION_REQUIRED")?"Kontrolli esiletõstetud mõõtu ja detaili laiust/kõrgust, seejärel kinnita mõõtkava.":
            reasons.Length==0?"Ettepanek":"Kontrolli valitud tõendit või sisesta käsimõõt.";
        return T(label);
    }
    static string ScaleSummary(DocumentPartDraft? draft,DocumentScaleDecision? decision)
    {
        if(draft==null)return "";
        if(decision==null)return T("Puudub usaldusväärne automaatmõõt. Vali kaks punkti ja sisesta käsimõõt.");
        string summary=Reason(decision.Reasons);
        if(decision.MmPerSourceUnit is double scale&&draft.Outer is {} outer)
        {
            summary+="\n"+T("Skaala")+": "+Number(scale);
            summary+="\n"+T("Laius × kõrgus")+": "+Number((outer.Points.Max(p=>p.X)-outer.Points.Min(p=>p.X))*scale)+" × "+Number((outer.Points.Max(p=>p.Y)-outer.Points.Min(p=>p.Y))*scale)+" mm";
            if(decision.MinScale is double lo&&decision.MaxScale is double hi)summary+="\n"+T("Vahemik")+": "+Number(lo)+"–"+Number(hi);
        }
        return summary;
    }
    void DrawEvidence()
    {
        evidenceOverlay.Children.Clear();if(Active is not {} draft)return;
        if(metadataEvidence.SelectedItem is ListBoxItem{Tag:DocumentFieldEvidence proof})
        {
            foreach(var span in TextFor(draft.Id).Where(s=>proof.SourceIds.Contains(s.Id)&&s.Quad.Length>0))
                Box(new(span.Quad.Min(p=>p.X),span.Quad.Min(p=>p.Y),span.Quad.Max(p=>p.X),span.Quad.Max(p=>p.Y)));
            return;
        }
        var decision=draft.Calibration?.Decision??ActiveDecision;
        string? selected=(evidence.SelectedItem as ListBoxItem)?.Tag as string;
        var highlighted=draft.DimensionEvidence.Where(e=>e.Id==selected||(selected==null&&decision?.EvidenceIds.Contains(e.Id)==true));
        foreach(var item in highlighted)
        {
            Box(item.TextBounds);
            if(item.StartAnchor is {} start&&item.EndAnchor is {} end)Segment(start,end);
        }
        if(decision?.ManualStart is {} ma&&decision.ManualEnd is {} mb)Segment(ma,mb);
        else if(manualAnchors.TryGetValue(draft.Id,out var anchors))Segment(anchors.A,anchors.B);
        void Box(DocumentRect box)
        {
            var a=Canvas.SourceToViewport(new(box.X0,box.Y0));var b=Canvas.SourceToViewport(new(box.X1,box.Y1));
            var rect=new Rectangle{Width=Math.Abs(b.X-a.X),Height=Math.Abs(b.Y-a.Y),Stroke=Brushes.DarkOrange,StrokeThickness=2,Fill=new SolidColorBrush(Color.FromArgb(40,255,165,0))};
            System.Windows.Controls.Canvas.SetLeft(rect,Math.Min(a.X,b.X));System.Windows.Controls.Canvas.SetTop(rect,Math.Min(a.Y,b.Y));evidenceOverlay.Children.Add(rect);
        }
        void Segment(Point2D start,Point2D end)
        {
            var a=Canvas.SourceToViewport(start);var b=Canvas.SourceToViewport(end);
            evidenceOverlay.Children.Add(new Line{X1=a.X,Y1=a.Y,X2=b.X,Y2=b.Y,Stroke=Brushes.DarkOrange,StrokeThickness=3,StrokeDashArray=[3,2]});
            foreach(var p in new[]{a,b}){var dot=new Ellipse{Width=9,Height=9,Fill=Brushes.White,Stroke=Brushes.DarkOrange,StrokeThickness=2};System.Windows.Controls.Canvas.SetLeft(dot,p.X-4.5);System.Windows.Controls.Canvas.SetTop(dot,p.Y-4.5);evidenceOverlay.Children.Add(dot);}
        }
    }
}
