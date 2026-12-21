using System.Text.Json;
using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.Core.Services;

public static class CutTimeAdjustmentPolicy
{
    public const string Key = "cut_time_adjustments";
    public const double ThicknessToleranceMm = 0.000001;

    public static bool IsValid(CutTimeAdjustment? row) => row != null
        && !string.IsNullOrWhiteSpace(row.MaterialGroup)
        && double.IsFinite(row.ThicknessMm) && row.ThicknessMm > 0
        && double.IsFinite(row.Percent) && row.Percent >= 0
        && double.IsFinite(row.MinutesPerPart) && row.MinutesPerPart >= 0;

    public static bool TryValidate(IEnumerable<CutTimeAdjustment>? rows, out string error)
    {
        error = string.Empty;
        var seen = new List<CutTimeAdjustment>();
        foreach (var row in rows ?? Array.Empty<CutTimeAdjustment>())
        {
            if (!IsValid(row))
            {
                error = "Materjalirühm peab olema täidetud, paksus positiivne ning ajalisandid mittenegatiivsed lõplikud arvud.";
                return false;
            }
            if (seen.Any(other => string.Equals(other.MaterialGroup.Trim(), row.MaterialGroup.Trim(), StringComparison.OrdinalIgnoreCase)
                && Math.Abs(other.ThicknessMm - row.ThicknessMm) <= ThicknessToleranceMm))
            {
                error = "Sama materjalirühma ja paksuse kohta võib olla ainult üks ajalisandi rida.";
                return false;
            }
            seen.Add(row);
        }
        return true;
    }

    public static bool TryParse(JsonElement value, out List<CutTimeAdjustment> rows, out string error)
    {
        rows = new();
        error = string.Empty;
        if (value.ValueKind == JsonValueKind.Null) return true;
        if (value.ValueKind != JsonValueKind.Array)
        {
            error = "Ajalisandite tabel peab olema massiiv.";
            return false;
        }
        try
        {
            var parsed = JsonSerializer.Deserialize<List<CutTimeAdjustment>>(value.GetRawText()) ?? new();
            if (!TryValidate(parsed, out error)) return false;
            foreach (var row in parsed) row.MaterialGroup = row.MaterialGroup.Trim().ToLowerInvariant();
            rows = parsed;
            return true;
        }
        catch (JsonException)
        {
            error = "Ajalisandi rea materjalirühm peab olema tekst ning paksus ja ajalisandid arvud.";
            return false;
        }
    }

    public static CutTimeAdjustment? Find(IEnumerable<CutTimeAdjustment>? rows, string? materialGroup, double thicknessMm)
    {
        if (rows == null || string.IsNullOrWhiteSpace(materialGroup) || !double.IsFinite(thicknessMm)) return null;
        var matches = rows.Where(row => IsValid(row)
            && string.Equals(row.MaterialGroup.Trim(), materialGroup.Trim(), StringComparison.OrdinalIgnoreCase)
            && Math.Abs(row.ThicknessMm - thicknessMm) <= ThicknessToleranceMm).Take(2).ToList();
        // Never compound ambiguous rules, including programmatically supplied invalid tables.
        return matches.Count == 1 ? matches[0] : null;
    }
}
