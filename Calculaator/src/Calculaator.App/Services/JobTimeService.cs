using FinestSteelCalculator.App.Wpf.Models;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;

namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>
/// Töö koguaeg rakenduse olekust (2.7.16 ptk 2.4.4, 3): ehitab <see cref="JobInput"/>-i Kalkulatsiooni ridadest
/// (<see cref="CalcRowItem.ToPart"/> + <see cref="CalcRowItem.Area"/>, sest Part'il pindala pole), nestist (kui nest on tehtud ja
/// detailid klapivad) ning valitud masinast ja kutsub <see cref="JobTime.Compute"/> seadistusega <see cref="SharedState.HumanFactor"/>
/// (null → 2.7.15 fassaad). Laine 2 kasutab seda kaartidel (MASINA AEG / KOGUAEG), statistikas, PDF-is ja lõppkontrollis.
/// Ei muuda olekut ega kirjuta faile.
/// </summary>
public static class JobTimeService
{
    /// <summary>Praegune töö: Kalkulatsiooni read, <see cref="SharedState.NestSheets"/> (ainult kui <see cref="NestMatches"/>, muidu
    /// lehtede hinnang) ja valitud masin. Masin valimata või arvutatavaid ridu pole → null.</summary>
    public static JobTimeBreakdown? Current()
    {
        var machine = SharedState.Machines.FirstOrDefault(m => m.Id == SharedState.SelectedMachineId);
        var rows = SharedState.CalcRows.ToList();
        var sheets = SharedState.NestSheets;
        return For(NestMatches(sheets, rows) ? sheets : null, rows, machine);
    }

    /// <summary>Antud lehtede (null/tühi = hinnang enne nestingut), ridade ja masinaga. Masin null → null; ridu ega nesti pole → null.
    /// BOX-read ja kogusega ≤ 0 read jäetakse välja (hinda neil pole).</summary>
    public static JobTimeBreakdown? For(IReadOnlyList<NestSheet>? sheets, IEnumerable<CalcRowItem> rows, MachineConfig? m)
    {
        if (m == null) return null;
        var list = Calculable(rows).ToList();
        var parts = list.Select(r => r.ToPart()).ToList();
        var areas = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var row in list)
            if (!areas.ContainsKey(row.Id)) areas[row.Id] = row.Area;
        bool nest = sheets != null && sheets.Any(s => s.PlacedParts.Count > 0);
        if (!nest && parts.Count == 0) return null;
        var input = nest
            ? JobInput.FromNest(sheets!, parts, SharedState.Materials, areas)
            : JobInput.FromParts(parts, SharedState.Materials, areas);
        return JobTime.Compute(input, m, SharedState.HumanFactor);
    }

    /// <summary>Nest klapib ridadega: igal (arvutataval) real on nestis toodetud täpselt rea kogus (PlacedParts × RepeatCount) ja
    /// nestis pole detaili, mida ridades ei ole. Muidu (osaline või vana nest) kasutab <see cref="Current"/> lehtede hinnangut.</summary>
    public static bool NestMatches(IReadOnlyList<NestSheet>? sheets, IEnumerable<CalcRowItem> rows)
    {
        if (sheets == null || !sheets.Any(s => s.PlacedParts.Count > 0)) return false;
        var produced = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var sheet in sheets)
        {
            int repeat = Math.Max(1, sheet.RepeatCount);
            foreach (var placed in sheet.PlacedParts)
                produced[placed.Part.Id] = produced.GetValueOrDefault(placed.Part.Id) + repeat;
        }
        var expected = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var row in Calculable(rows))
            expected[row.Id] = expected.GetValueOrDefault(row.Id) + row.Quantity;
        return expected.Count > 0 && expected.Count == produced.Count
               && expected.All(e => produced.TryGetValue(e.Key, out int n) && n == e.Value);
    }

    private static IEnumerable<CalcRowItem> Calculable(IEnumerable<CalcRowItem> rows)
        => (rows ?? Array.Empty<CalcRowItem>()).Where(r => r != null && r.Quantity > 0
            && !string.Equals(r.SourceType, "BOX", StringComparison.OrdinalIgnoreCase));
}
