using System.IO;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.App.Wpf.Views;

public sealed partial class DocumentPreparationWindow
{
    public async Task<DocumentExportReport?> SaveDxfAsync()
    {
        if(closed||exporting)return null;
        var confirmed=Session?.Drafts.Where(d=>d.HasValidConfirmation).ToArray()??[];
        if(confirmed.Length==0){Problem("Vali vähemalt üks kinnitatud detail.");return null;}
        // Folder cancellation is before planning/reservation. Merely reviewing or adding never writes DXFs.
        if(!outputFolder.EnsureSelected(this))return null;
        exporting=true;UpdateButtons();status.Text=T("Salvestan ja kontrollin DXF-faile…");
        try
        {
            var plan=exportService.Plan(OutputDirectory,confirmed,QuantityInFileName);ShowExportPlan(plan);
            if(!plan.IsValid){Problem("Paranda failinime eelvaates näidatud vead, rakenda väljad ja kinnita detail uuesti.");return null;}
            LastExportReport=await exportService.ExportAsync(plan,lifetime.Token);
            ShowExportResults(LastExportReport);
            if(!closed)status.Text=T(LastExportReport.Completed?"DXF-id salvestatud ja kontrollitud.":"Mõne DXF-i salvestamine ebaõnnestus. Kinnitatud detailid säilivad; vali kaust ja proovi uuesti.")+
                (LastExportReport.SessionDirectory is {} path?Environment.NewLine+path:"");
            return LastExportReport;
        }
        catch(Exception ex){if(!closed){exportResults.Text=T("Salvestamine ebaõnnestus. Kontrolli kausta ligipääsu ja vaba ruumi, seejärel proovi uuesti.")+Environment.NewLine+ex.Message;Problem("Mõne DXF-i salvestamine ebaõnnestus. Kinnitatud detailid säilivad; vali kaust ja proovi uuesti.",ex.Message);}return null;}
        finally{exporting=false;if(!closed)UpdateButtons();CleanupWhenClosed();}
    }
    /// <summary>Jüri 12: kogus failinimesse (_2TK) ainult linnukesega, vaikimisi väljas; puuduv kogus ei saa kunagi _1TK.</summary>
    public bool QuantityInFileName {get=>quantityInName.IsChecked==true;set=>quantityInName.IsChecked=value;}
    void RefreshExportPreview()
    {
        var drafts=Session?.Drafts??[];
        if(drafts.Count==0){exportPreview.Text=T("DXF-failide eelvaade")+": "+T("Vali vähemalt üks kinnitatud detail.");return;}
        // Show current edits immediately; typing still revokes the final approval.
        var preview=drafts.Select(d=>pendingFields.TryGetValue(d.Id,out var fields)?d with{Metadata=d.Metadata with{Name=fields.Name}}:d).ToArray();
        ShowExportPlan(exportService.Plan(OutputDirectory,preview,QuantityInFileName));
    }
    void ShowExportPlan(DocumentExportPlan plan)
    {
        var lines=new List<string>{T("DXF-failide eelvaade")+" · "+T("Nimi → suhteline failitee")};
        foreach(var target in plan.Targets)
        {
            lines.Add($"{target.VisibleName} [{target.Draft.Id}] → {target.RelativePath}");
            lines.AddRange(target.Errors.Select(ExportError).Distinct().Select(e=>"  "+e));
        }
        lines.AddRange(plan.Errors.Where(e=>!plan.Targets.Any(t=>e.StartsWith(t.Draft.Id+": ",StringComparison.Ordinal))).Select(ExportError));
        lines.Add(T("Paranda nime detaili väljal, rakenda muudatus ja kinnita uuesti."));
        exportPreview.Text=string.Join(Environment.NewLine,lines);
    }
    void ShowExportResults(DocumentExportReport report)
    {
        var lines=new List<string>{T("DXF-i salvestamise tulemused")};
        foreach(var result in report.Results)
        {
            var state=result.Status switch{DocumentExportPartStatus.Verified=>"DXF kontrollitud",DocumentExportPartStatus.Cancelled=>"Katkestatud",_=>"Ebaõnnestus"};
            lines.Add($"{result.Draft.Metadata.Name} [{result.Draft.Id}] → {result.FilePath}: {T(state)}");
            if(result.Error is {} error)lines.Add(ExportError(error));
        }
        lines.AddRange(report.Errors.Select(ExportError));
        exportResults.Text=string.Join(Environment.NewLine,lines);
    }
    static string ExportError(string error)
    {
        string? localized=error switch
        {
            "Case-insensitive filename collision; correct the mapping."=>"Failinimed langevad kokku. Muuda ühe detaili nime.",
            "Filename is a reserved Windows device name; correct the mapping."=>"Failinimi on Windowsi seadmenimi. Muuda detaili nime.",
            "Filename ends in a space or dot; correct the mapping."=>"Eemalda detaili nime lõpust tühik või punkt.",
            "Filename is empty."=>"Sisesta detaili nimi.",
            "Name contains invalid Unicode."=>"Sisesta detaili nimi uuesti: tekst sisaldab vigast märki.",
            "Final file path exceeds 240 UTF-16 units; correct the mapping."=>"Failitee on liiga pikk. Lühenda detaili nime või vali lühem kaustatee.",
            "The session/report path exceeds 240 UTF-16 units; choose a shorter destination."=>"Kaustatee on liiga pikk. Vali lühem salvestuskaust.",
            "Export destination is an existing file."=>"Vali salvestamiseks olemasolev kaust.",
            "Duplicate document part identity."=>"Detaili tunnus kordub. Ava dokument uuesti.",
            "No document parts selected for export."=>"Vali vähemalt üks kinnitatud detail.",
            _=>null
        };
        if(localized!=null)return T(localized);
        if(error.StartsWith(DocumentExportService.NameRuleError,StringComparison.Ordinal))
            return T("Nimi ei sobi")+": "+SorterNaming.Localize(error[DocumentExportService.NameRuleError.Length..])+". "+T("Lühenda nime ise; programm nime ei lühenda.");
        if(error.StartsWith("Invalid export destination",StringComparison.Ordinal))return T("Vali salvestamiseks olemasolev kaust.");
        if(error.Contains("confirmation",StringComparison.OrdinalIgnoreCase)||error.Contains("calibration",StringComparison.OrdinalIgnoreCase))
            return T("Kontrolli kontuuri, ava rolle, metaandmeid ja kinnita mõõtkava uuesti.");
        return T("Salvestamine ebaõnnestus. Kontrolli kausta ligipääsu ja vaba ruumi, seejärel proovi uuesti.")+Environment.NewLine+error;
    }
    void AddToCalculation()
    {
        if(closed||exporting)return;
        var drafts=Session?.Drafts.Where(d=>d.HasValidConfirmation).ToArray()??[];
        if(drafts.Length==0){Problem("Vali vähemalt üks kinnitatud detail.");return;}
        // Jüri 11: paksuseta detaili võib salvestada kausta „Paksuseta”, kuid kalkulatsioon nõuab paksust.
        var missing=drafts.Where(d=>d.Metadata.ThicknessMm is null).Select(d=>d.Metadata.Name).ToArray();
        if(missing.Length>0){Problem(T("Määra paksus enne kalkulatsiooni")+": "+string.Join(", ",missing));return;}
        ResultParts=drafts.Select(d=>new DocumentPartGeometry().MakeConfirmedPart(d)).ToList();
        if(IsVisible)DialogResult=true;
    }
}
