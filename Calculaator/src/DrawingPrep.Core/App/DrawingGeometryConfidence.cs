using System.Text.Json;
namespace FinestSteelCalculator.App.Wpf.Services;
/// <summary>Geometry confidence is independent of scale confidence and survives automatic view selection.</summary>
public static class DrawingGeometryConfidence {
public static void MarkBoundaryAmbiguity(PreparedDrawing drawing) {
 drawing.Stats["geometry_review_required"]=JsonSerializer.SerializeToElement(true);
 drawing.Stats["geometry_review_reason"]=JsonSerializer.SerializeToElement("Ava kandidaadid puudutavad üksteise piiri. Kontrolli algjoonisel, kas ava peab olema täisring, poolring või muu kuju.");
 drawing.Stats["geometry_review_reason_en"]=JsonSerializer.SerializeToElement("Hole candidates touch each other's boundary. Check the original drawing to decide whether the hole is a circle, semicircle or another shape.");
}
/// <summary>2.7.34 (Jüri 26.12.2026: laaditud joonised peavad ise puhtaks saama): „puhas detailijoonis“ – joonisel ei ole midagi peale detailide.
/// Kõik leitud suletud kontuurid on valitud (raami, kirjanurka ega teist vaadet ei jäetud kõrvale), lugeja ei visanud ära lahtisi jooni ega
/// leidnud ristuvaid kontuure, 3D-objekte ega vahele jäetud objekte, midagi ei arvatud ja ükski hoiatus ei jäänud üles. Sellist joonist loeb
/// „Lisa CAD“ DXF-ina otse ilma küsimata; DWG-s on see sama joonis teises ümbrises, seega ei peata teda ei raami puudumine ega see, et
/// mõõtkava ×1 tuleb faili ühikust, mitte mõõtudest.</summary>
public static bool IsPlainPartDrawing(PreparedDrawing drawing) {
 bool True(string key)=>drawing.Stats.TryGetValue(key,out var v)&&v.ValueKind==JsonValueKind.True;
 int Number(string key)=>drawing.Stats.TryGetValue(key,out var v)&&v.ValueKind==JsonValueKind.Number&&v.TryGetInt32(out int n)?n:0;
 if(drawing.Contours.Count==0||drawing.Contours.Any(c=>!c.Selected))return false;
 if(drawing.ViewChoiceOpen||drawing.ViewCandidates.Count>1||drawing.Stats.ContainsKey("selection_guess")||True("geometry_review_required")||True("structured_failed"))return false;
 if(True("open_removed")||True("contours_cross")||Number("three_d_objects")>0||Number("skipped_entities")>0||Number("title_blocks_deselected")>0)return false;
 // Ilma lugeja leidudeta (import_findings puudub: PDF, pilt, Pythoni tee) ei ole teada, mis kõrvale jäi.
 if(!drawing.Stats.TryGetValue("import_findings",out var findings)||findings.ValueKind!=JsonValueKind.Array||findings.GetArrayLength()>0)return false;
 // Mitu eraldi välispiiri JA joonisel on mõõte või tekste: need võivad olla ühe detaili vaated (pealt- ja külgvaade kõrvuti), mitte eraldi
 // detailid. Lõikefailis (mitu detaili, ei mõõte ega tekste) seda kahtlust ei ole; ühe välispiiriga mõõdustatud joonisel samuti mitte.
 if(drawing.Hints is {} hints&&(hints.DimensionCount>0||hints.TextAnchors.Count>0)&&OuterCount(drawing)>1)return false;
 if(LooksLikeSheetFrame(drawing))return false;
 return true;
}
/// <summary>Kõige välimine kontuur on telgedega paralleelne ristkülik paberi küljesuhtega (√2 ± 1 %) ja kõik muu on selle sees: see võib olla
/// leheraam, mille sees on auguta detail („raam väljalõikega“). Sellise kujuga päris plaat on haruldane ja läheb lihtsalt kasutaja pilgu alla.</summary>
private static bool LooksLikeSheetFrame(PreparedDrawing drawing) {
 var rings=drawing.Contours.Where(c=>c.Selected&&c.Points.Count>=3).OrderByDescending(c=>c.Area).ToList();
 if(rings.Count<2)return false;
 var outer=rings[0].Points;
 double minX=outer.Min(p=>p.X),maxX=outer.Max(p=>p.X),minY=outer.Min(p=>p.Y),maxY=outer.Max(p=>p.Y),w=maxX-minX,h=maxY-minY;
 if(w<=0||h<=0||Math.Abs(rings[0].Area-w*h)>1e-3*w*h)return false;
 double ratio=Math.Max(w,h)/Math.Min(w,h);
 if(Math.Abs(ratio-Math.Sqrt(2))>0.015)return false;
 return rings.Skip(1).All(r=>r.Points.All(p=>p.X>=minX&&p.X<=maxX&&p.Y>=minY&&p.Y<=maxY));
}
/// <summary>Mitu valitud kontuuri ei ole ühegi teise valitud kontuuri sees (eraldi välispiirid). Üle 400 kontuuri: loetakse mitmeks.</summary>
private static int OuterCount(PreparedDrawing drawing) {
 var rings=drawing.Contours.Where(c=>c.Selected&&c.Points.Count>=3).OrderByDescending(c=>c.Area).ToList();
 if(rings.Count>400)return 2;
 int outers=0;
 for(int i=0;i<rings.Count&&outers<2;i++){
  var p=rings[i].Points[0];bool inside=false;
  for(int j=0;j<i&&!inside;j++)inside=FinestSteelCalculator.Core.Geometry.NestGeometry.Contains(rings[j].Points,p);
  if(!inside)outers++;
 }
 return outers;
}
/// <summary>Puhta detailijoonise mõõtkava ei vaja pilku: ×1 tuleb faili ühikust (mõõte ei ole) või joonise vähesed mõõdud ütlevad sama ×1
/// ja miski ei räägi vastu. Muu mõõtkava kui ×1, vastuolu või hoiatus jääb kasutaja kinnitada.</summary>
public static bool ScaleSettled(PreparedDrawing drawing) {
 if(!IsPlainPartDrawing(drawing)||drawing.Scale is not {} scale)return false;
 // „Eeldatud ×1“ on selge ainult mõõtudeta joonisel: kui joonisel on mõõte, millest tõendit ei saadud (käsitsi tekst, 1:10), vaatab kasutaja.
 return scale.State==DwgScaleState.Ok||scale.State==DwgScaleState.Assumed&&scale.Warnings.Count==0&&(drawing.Hints?.DimensionCount??0)==0
  ||scale.State==DwgScaleState.Check&&scale.Warnings.Count==0&&scale.Scale is double factor&&Math.Abs(factor-1)<1e-9&&scale.FillsRealSize;
}
public static string Reason(PreparedDrawing drawing,int parts,string? language=null) {
 bool en=string.Equals(language??DwgTexts.Language,"en",StringComparison.OrdinalIgnoreCase);
 if(drawing.Stats.TryGetValue("geometry_review_required",out var flag)&&flag.ValueKind==JsonValueKind.True) {
 var key=en?"geometry_review_reason_en":"geometry_review_reason";
 return drawing.Stats.TryGetValue(key,out var reason)&&reason.ValueKind==JsonValueKind.String?reason.GetString()??"":en?"Check the selected contours and holes in the original drawing.":"Kontrolli valitud kontuure ja avasid algjoonisel.";
 }
 if(parts>1&&drawing.Stats.ContainsKey("frame_removed")) return en?"The selected principal view produces several parts. Check for material islands inside holes.":"Valitud põhivaade annab mitu detaili. Kontrolli aukude sisse tekkinud materjalisaari.";
 return "";
}
}