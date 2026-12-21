using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FinestSteelCalculator.App.Wpf;
using FinestSteelCalculator.App.Wpf.Models;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;

public static class RoleFingerprintSmoke
{
    public static void Run(Action<bool,string> check)
    {
        const string baselineText="finalcheck.v1\nmachine=\ngas=\nselected_sheets=\nmaterial=\nthickness=null\nsource_mode=auto\nsource_order=\nprofile=2.7.16\nmachine_time_hash=\nhuman_factor_hash=\nnest_sheets=-1\nrow=row|0|1||0\n";
        var baseline=new FinalCheckInput {Rows=new[]{new FinalCheckRow{RowId="row",Quantity=1}}};
        string legacy=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(baselineText)))[..16];
        check(FinalCheck.Fingerprint(baseline)==legacy,"cut-only final-check fingerprints keep the existing byte contract");
        var annotated=JsonSerializer.Deserialize<FinalCheckInput>("{\"Rows\":[{\"RowId\":\"row\",\"Quantity\":1,\"MachiningPathsHash\":\"MARK-A\"}]}")!;
        check(FinalCheck.Fingerprint(annotated)!=legacy,"annotated final-check input invalidates a cut-only confirmation");
        var hashMethod=typeof(PartPathGeometry).GetMethod("Fingerprint",BindingFlags.Static|BindingFlags.Public);
        check(hashMethod!=null,"role paths expose a deterministic approval fingerprint");
        if(hashMethod!=null)
        {
            string Hash(List<PartPath> cuts,List<PartPath> marks)=>(string)hashMethod.Invoke(null,new object[]{cuts,marks})!;
            var a=Path("mark",false,new(1.5,2.25),new(4,5));
            var b=Path("other",true,new(10,10),new(20,10),new(20,20));
            string original=Hash(new(),new(){a,b});
            check(Hash(new(),new())==string.Empty,"no role paths produces no extra final-check hash");
            check(original==Hash(new(),new(){b,a})&&original==Hash(new(),new(){a.Copy(),b.Copy()}),"path hash is stable across copy and list order");
            var culture=CultureInfo.CurrentCulture;try{CultureInfo.CurrentCulture=CultureInfo.GetCultureInfo("et-EE");check(Hash(new(),new(){a,b})==original,"path hash is independent of decimal-comma culture");}finally{CultureInfo.CurrentCulture=culture;}
            void Changed(Action<PartPath> mutate,string reason){var changed=a.Copy();mutate(changed);check(Hash(new(),new(){changed,b})!=original,"path approval changes with "+reason);}
            Changed(p=>p.Id="changed","path identity");
            Changed(p=>p.SourceObjectIds[0]="changed","source identity");
            Changed(p=>p.Points[0]=new(1.6,2.25),"path coordinates");
            Changed(p=>p.Closed=true,"path closure");
            check(Hash(new(){a},new(){b})!=original,"path approval changes when engraving becomes CUT");
        }
        var settings=SharedState.Settings;var rows=SharedState.CalcRows.ToList();var sheets=SharedState.NestSheets;var origin=SharedState.NestOrigin;
        try
        {
            SharedState.Settings=new AppSettings{Language="et"};SharedState.NestSheets=Array.Empty<NestSheet>();SharedState.CalcRows.Clear();
            var row=new CalcRowItem{Id="role-row",Name="marked",Width=100,Height=50,Quantity=1,EngravingPaths=new(){Path("mark",false,new(10,10),new(20,15))}};
            SharedState.CalcRows.Add(row);
            check(row.ImportLevel=="warning"&&row.HasImportDiagnostics&&row.ImportDiagnostics.Contains("graveering",StringComparison.OrdinalIgnoreCase)&&row.ImportDiagnostics.Contains("lõike",StringComparison.OrdinalIgnoreCase),"Estonian import warning exposes separate engraving with time excluded from CUT");
            SharedState.Settings.Language="en";
            check(row.ImportDiagnostics.Contains("engraving",StringComparison.OrdinalIgnoreCase)&&row.ImportDiagnostics.Contains("cutting",StringComparison.OrdinalIgnoreCase)&&!row.ImportDiagnostics.Contains("graveering",StringComparison.OrdinalIgnoreCase),"engraving pricing note follows the English interface");
            row.SourceMeta["import_status"]="blocked";
            check(row.ImportLevel=="blocked","engraving notice cannot downgrade a blocked import");
            row.SourceMeta.Clear();
            var selection=new FinalCheckInputBuilder.Selection(null,"","",null,_=>null,_=>null);
            FinalCheckInput Build()=>FinalCheckInputBuilder.Build(FinalCheckTrigger.ExportDxf,selection,new JobTimeBreakdown());
            var first=Build();
            var prop=typeof(FinalCheckRow).GetProperty("MachiningPathsHash");
            check(prop?.GetValue(first.Rows[0]) is string value&&value.Length>0,"application final-check builder includes the row's role-path hash");
            string before=FinalCheck.Fingerprint(first);
            row.EngravingPaths[0].Points[0]=new(11,10);
            var after=Build();
            check(FinalCheck.Fingerprint(after)!=before,"editing engraving coordinates invalidates application final-check input");
            var state=new FinalCheckState{Fingerprint=before,NestSheetsAtConfirm=-1};
            check(FinalCheckPolicy.ShouldOpen(FinalCheckMode.OnChange,after,Array.Empty<FinalCheckIssue>(),state),"CAD export asks again after an engraving edit with unchanged cutting time");
            row.EngravingPaths.Clear();
            check(row.ImportLevel==string.Empty&&row.ImportDiagnostics==string.Empty,"removing engraving removes its live warning");
        }
        finally{SharedState.Settings=settings;SharedState.CalcRows.Clear();foreach(var row in rows)SharedState.CalcRows.Add(row);SharedState.NestSheets=sheets;SharedState.NestOrigin=origin;}
    }
    private static PartPath Path(string id,bool closed,params Point2D[] points)=>new(){Id=id,Closed=closed,SourceObjectIds=new(){"source-"+id},Points=points.ToList()};
}
