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
 // Mitu eraldi välispiiri: need võivad olla ühe detaili vaated (pealt- ja külgvaade), mitte eraldi detailid. Kahtlus on siis, kui joonisel on
 // mõõte (joonis, mitte lõikefail) või üks kontuur on teise projektsiooni kohal: auguta õhuke kuju, mille ulatus ühel teljel jääb teise
 // kontuuri ulatuse sisse. Tekstid üksi („2 tk 3 mm“) ei ole kahtlus – need on lõikefailil tavalised (2.7.35).
 var outers=Outers(drawing);
 if(outers.Count>1&&((drawing.Hints?.DimensionCount??0)>0||HasProjectedView(outers)))return false;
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
/// <summary>Valitud kontuurid, mis ei ole ühegi teise valitud kontuuri sees (eraldi välispiirid), koos kasti ja pindalaga. Üle 400 kontuuri:
/// tühi loend (suur lõikefail, vaadete kontrolli ei tehta).</summary>
private static List<(double MinX,double MinY,double MaxX,double MaxY,double Area,bool Holes)> Outers(PreparedDrawing drawing) {
 var result=new List<(double,double,double,double,double,bool)>();
 var rings=drawing.Contours.Where(c=>c.Selected&&c.Points.Count>=3).OrderByDescending(c=>c.Area).ToList();
 if(rings.Count>400)return result;
 var outer=new List<PreparedContour>();
 foreach(var ring in rings){
  var p=ring.Points[0];
  var parent=outer.FirstOrDefault(o=>FinestSteelCalculator.Core.Geometry.NestGeometry.Contains(o.Points,p));
  if(parent==null){outer.Add(ring);result.Add((ring.Points.Min(q=>q.X),ring.Points.Min(q=>q.Y),ring.Points.Max(q=>q.X),ring.Points.Max(q=>q.Y),ring.Area,false));}
  else{int i=outer.IndexOf(parent);var o=result[i];result[i]=(o.Item1,o.Item2,o.Item3,o.Item4,o.Item5,true);}
 }
 return result;
}
/// <summary>Kas mõni välispiir on teise projektsioon (plaadi külg- või lõikevaade pealtvaate all või kõrval): auguta õhuke kuju (keskmine
/// paksus = pindala ÷ pikem külg kuni 30 mm – ka painutatud serva L-kujuline külgvaade), mille ulatus ühel teljel langeb teise kontuuri ulatusega
/// kokku või jääb selle sisse (lubatud vahe 2 mm või 1 %) ja mis on sellest teisel teljel eraldi.</summary>
private static bool HasProjectedView(List<(double MinX,double MinY,double MaxX,double MaxY,double Area,bool Holes)> outers) {
 foreach(var view in outers){
  double w=view.MaxX-view.MinX,h=view.MaxY-view.MinY;
  if(view.Holes||w<=0||h<=0||view.Area/Math.Max(w,h)>30)continue;
  foreach(var main in outers){
   if(main.Equals(view))continue;
   // sama suurusega kuju ei ole projektsioon, vaid sama detaili teine eksemplar (latid, ribad üksteise all)
   if(Math.Abs((main.MaxX-main.MinX)-w)<=0.5&&Math.Abs((main.MaxY-main.MinY)-h)<=0.5)continue;
   double tolX=Math.Max(2,0.01*(main.MaxX-main.MinX)),tolY=Math.Max(2,0.01*(main.MaxY-main.MinY));
   bool withinX=view.MinX>=main.MinX-tolX&&view.MaxX<=main.MaxX+tolX&&(view.MinY>=main.MaxY||view.MaxY<=main.MinY);
   bool withinY=view.MinY>=main.MinY-tolY&&view.MaxY<=main.MaxY+tolY&&(view.MinX>=main.MaxX||view.MaxX<=main.MinX);
   // projektsioon on joonistatud piki seda telge, millel ulatused kokku langevad: vaate pikem külg on sellel teljel
   if(withinX&&w>=h||withinY&&h>=w)return true;
  }
 }
 return false;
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