using System.Text.Json;
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Infrastructure.Services;

/// <summary>The certificate reading before the streaming reader (commit 2bcc55d): JsonDocument over the whole file.
/// Returns the placements as plain values so the test can compare them with the new reader.</summary>
static class ReferenceCertificate
{
    public sealed record Placement(int Item, double X, double Y, double Angle, bool Mirror);
    public sealed record Sheet(double Width, double Height, int Copies, List<Placement> Parts);

    public static List<Sheet> Read(string json, List<PackingSolverNestingService.ItemType> items,
        (double Width, double Height, string Name)[] opts)
    {
        using var doc = JsonDocument.Parse(json);
        var sheets = new List<Sheet>();
        if (!doc.RootElement.TryGetProperty("bins", out var bins) || bins.ValueKind != JsonValueKind.Array) return sheets;
        foreach (var bin in bins.EnumerateArray())
        {
            var opt = opts[bin.GetProperty("id").GetInt32()];
            int copies = bin.TryGetProperty("copies", out var c) ? Math.Max(1, c.GetInt32()) : 1;
            var sheet = new Sheet(opt.Width, opt.Height, copies, new());
            foreach (var it in bin.GetProperty("items").EnumerateArray())
            {
                int id = it.GetProperty("id").GetInt32();
                var item = items[id];
                double angle = it.GetProperty("angle").GetDouble();
                bool mirror = it.TryGetProperty("mirror", out var m) && m.ValueKind == JsonValueKind.True;
                double tx = it.GetProperty("x").GetDouble(), ty = it.GetProperty("y").GetDouble();
                double rad = angle * Math.PI / 180, cs = Math.Cos(rad), sn = Math.Sin(rad);
                double minX = double.MaxValue, minY = double.MaxValue;
                foreach (var p in item.Rings.SelectMany(r => r))
                {
                    double x = mirror ? -p.X : p.X, y = p.Y;
                    minX = Math.Min(minX, x * cs - y * sn + tx);
                    minY = Math.Min(minY, x * sn + y * cs + ty);
                }
                sheet.Parts.Add(new(id, minX, minY, AngleRange.Normalize(angle), mirror));
            }
            if (sheet.Parts.Count > 0) sheets.Add(sheet);
        }
        return sheets;
    }
}
