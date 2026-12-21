using System.Text.Json;
namespace FinestSteelCalculator.App.Wpf.Services;
/// <summary>Geometry confidence is independent of scale confidence and survives automatic view selection.</summary>
public static class DrawingGeometryConfidence {
public static void MarkBoundaryAmbiguity(PreparedDrawing drawing) {
 drawing.Stats["geometry_review_required"]=JsonSerializer.SerializeToElement(true);
 drawing.Stats["geometry_review_reason"]=JsonSerializer.SerializeToElement("Ava kandidaadid puudutavad üksteise piiri. Kontrolli algjoonisel, kas ava peab olema täisring, poolring või muu kuju.");
 drawing.Stats["geometry_review_reason_en"]=JsonSerializer.SerializeToElement("Hole candidates touch each other's boundary. Check the original drawing to decide whether the hole is a circle, semicircle or another shape.");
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