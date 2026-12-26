using System.Globalization;
using FinestSteelCalculator.App.Wpf.Models;
using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>
/// Jüri 08.11 (kiri v2): vasaku detailide nimekirja WPF-ist sõltumatu osa (test: tests/Workspace).
/// <list type="bullet">
/// <item>kaks vaadet (<see cref="PartsListViews"/>): hübriid – partii (pink · materjal) on nimekirja päis, detailid selle all, nool peidab;
///   „nagu TruTops” – üks nimekiri, igal real pink ja materjal;</item>
/// <item>Ctrl+Shift+klõps materjalil valib kõik sama materjaliga detailid, pingil kõik sama pingi JA sama materjaliga detailid (TruTopsis
///   valib pingi klõps kõik selle pingi detailid materjalist sõltumata – seda viga ei korrata);</item>
/// <item>valitud detailide materjali või pingi muutmine: iga detaili sihtpartii (pink + materjal), olemasolev partii või uus;</item>
/// <item>detaili kustutamine mitteaktiivsest partiist: read ja nende paigutused partii hetktõmmisest, nesting vananenuks.</item>
/// </list>
/// </summary>
public static class PartsListLogic
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>Nimekirja detail: rea id, partii (0…), partii pink (masina id) ja partii materjali võti (<see cref="MaterialKey"/>).</summary>
    public sealed record Entry(string RowId, int Batch, string MachineId, string MaterialKey);

    /// <summary>Ctrl+Shift+klõpsu lahter: materjal või pink.</summary>
    public enum Cell { Material, Machine }

    /// <summary>Partii materjali võrdluse võti: rühm, mark, seisund ja paksus (tõstutundetu, tühikud kärbitud); paksuseta „?”.
    /// <paramref name="record"/> on materjalide tabeli täpne kirje: S355 JR ja S355 J2 näevad nimekirjas ühesugused välja, aga on eri materjal.</summary>
    public static string MaterialKey(string? group, string? mark, string? temper, double? thicknessMm, string? record = null)
        => string.Join("|", Norm(group), Norm(mark), Norm(temper),
            thicknessMm is double t && t > 0 && double.IsFinite(t) ? Math.Round(t, 3).ToString("0.###", Inv) : "?")
            + (string.IsNullOrWhiteSpace(record) ? "" : "|" + Norm(record));

    private static string Norm(string? s) => (s ?? string.Empty).Trim().ToLowerInvariant();

    /// <summary>Ctrl+Shift+vasak klõps lahtril: <see cref="Cell.Material"/> = kõik sama materjaliga read; <see cref="Cell.Machine"/> = kõik
    /// sama pingi ja sama materjaliga read (mitte kõik sama pingi read). Tagastab ridade id-d nimekirja järjekorras (ankur kaasa arvatud).</summary>
    public static List<string> GroupSelect(IReadOnlyList<Entry> entries, Entry anchor, Cell cell)
        => entries.Where(e => SameMaterial(e, anchor) && (cell == Cell.Material || SameMachine(e, anchor)))
            .Select(e => e.RowId).Distinct(StringComparer.Ordinal).ToList();

    private static bool SameMaterial(Entry a, Entry b) => string.Equals(a.MaterialKey, b.MaterialKey, StringComparison.Ordinal);
    private static bool SameMachine(Entry a, Entry b) => string.Equals(a.MachineId, b.MachineId, StringComparison.OrdinalIgnoreCase);

    /// <summary>Paksus TruTopsi kujul: vähemalt üks koht pärast koma („8,0”, „1,5”, „0,75”).</summary>
    public static string ThicknessText(double mm) => mm.ToString("0.0##", Inv).Replace('.', ',');

    /// <summary>Materjali lahter, nt „8,0 HARDOX450”; paksuseta „? HARDOX450”, ilma margita ainult paksus.</summary>
    public static string MaterialText(double? thicknessMm, string? mark)
    {
        string t = thicknessMm is double v && v > 0 && double.IsFinite(v) ? ThicknessText(v) : "?";
        string m = (mark ?? string.Empty).Trim();
        return m.Length == 0 ? t : t + " " + m;
    }

    /// <summary>Hübriidvaate partii päis, nt „Star 12 · 8,0 HARDOX450” (pink valimata = „pink?” / „machine?”).</summary>
    public static string GroupText(string? machineName, double? thicknessMm, string? mark, bool english = false)
    {
        string machine = string.IsNullOrWhiteSpace(machineName) ? (english ? "machine?" : "pink?") : machineName.Trim();
        return machine + " · " + MaterialText(thicknessMm, mark);
    }

    /// <summary>Sihtpartii võti: pink ja materjal.</summary>
    public sealed record Target(string MachineId, string MaterialKey);

    /// <summary>Üks liigutus: need read lähevad partiisse <paramref name="Target"/> (pink + materjal).</summary>
    public sealed record Move(Target Target, IReadOnlyList<Entry> Entries);

    /// <summary>Valitud ridade materjali (<paramref name="newMaterialKey"/>) ja/või pingi (<paramref name="newMachineId"/>) muutmine; null = jääb
    /// rea praegune. Read rühmitatakse sihtpartii kaupa (esimese esinemise järjekorras); rida, mille pink ja materjal juba vastavad, ei liigu.</summary>
    public static List<Move> PlanChange(IReadOnlyList<Entry> selected, string? newMachineId, string? newMaterialKey)
    {
        var moves = new List<(Target Target, List<Entry> Entries)>();
        foreach (var e in selected.DistinctBy(e => e.RowId, StringComparer.Ordinal))
        {
            var target = new Target(newMachineId ?? e.MachineId, newMaterialKey ?? e.MaterialKey);
            if (string.Equals(target.MachineId, e.MachineId, StringComparison.OrdinalIgnoreCase)
                && string.Equals(target.MaterialKey, e.MaterialKey, StringComparison.Ordinal)) continue;
            int i = moves.FindIndex(m => SameTarget(m.Target, target));
            if (i < 0) moves.Add((target, new List<Entry> { e }));
            else moves[i].Entries.Add(e);
        }
        return moves.Select(m => new Move(m.Target, m.Entries)).ToList();
    }

    /// <summary>Esimene partii, mille pink ja materjal on <paramref name="target"/>; -1 = sellist pole (tehakse uus).</summary>
    public static int FindBatch(IReadOnlyList<Target> batches, Target target)
    {
        for (int i = 0; i < batches.Count; i++)
            if (SameTarget(batches[i], target)) return i;
        return -1;
    }

    private static bool SameTarget(Target a, Target b)
        => string.Equals(a.MachineId, b.MachineId, StringComparison.OrdinalIgnoreCase) && string.Equals(a.MaterialKey, b.MaterialKey, StringComparison.Ordinal);

    /// <summary>Valiku muutus: kas avada teine partii. Ainult üks valitud detail ja see on mitteaktiivses partiis → selle partii number; muidu null
    /// (mitme detaili valik ei vaheta partiid – Ctrl+Shift valik võib olla mitmes partiis).</summary>
    public static int? BatchToOpen(IReadOnlyList<Entry> selected, int activeBatch)
        => selected.Count == 1 && selected[0].Batch != activeBatch ? selected[0].Batch : null;

    /// <summary>Kustutamine küsib kinnitust, kui mõni detail on nestingus paigutatud või kustutatakse mitu detaili korraga.</summary>
    public static bool DeleteNeedsConfirmation(int partCount, int placedCount) => partCount > 1 || placedCount > 0;

    /// <summary>Nimekirja rida: päis (<paramref name="Entry"/> null) või detail.</summary>
    public sealed record Row(int Batch, Entry? Entry)
    {
        public bool IsHeader => Entry == null;
    }

    /// <summary>Nimekirja read: hübriidvaates iga partii päis ja (kui partii pole kokku pandud) selle detailid; TruTopsi vaates ainult detailid
    /// partiide järjekorras. Ka tühi partii saab hübriidvaates päise (sinna saab faile lisada).</summary>
    public static List<Row> Layout(int batchCount, IReadOnlyList<Entry> entries, bool hybrid, ISet<int>? collapsed = null)
    {
        var rows = new List<Row>();
        for (int b = 0; b < batchCount; b++)
        {
            if (hybrid) rows.Add(new Row(b, null));
            if (hybrid && collapsed?.Contains(b) == true) continue;
            rows.AddRange(entries.Where(e => e.Batch == b).Select(e => new Row(b, e)));
        }
        return rows;
    }

    /// <summary>Mitteaktiivse partii hetktõmmisest read <paramref name="rowIds"/> ja nende paigutused (tühjaks jäänud leht kaob, lehed
    /// nummerdatakse uuesti); kui partiil oli nesting, märgitakse see vananenuks (avamisel arvutatakse uuesti, eksport ootab). Tagastab
    /// eemaldatud ridade arvu.</summary>
    public static int RemoveRows(ProjectFile snapshot, IReadOnlySet<string> rowIds)
    {
        int removed = snapshot.Rows?.RemoveAll(r => rowIds.Contains(r.Id)) ?? 0;
        var nesting = snapshot.Nesting;
        if (nesting?.Sheets is { } sheets)
        {
            int placements = 0;
            foreach (var sheet in sheets) placements += sheet.PlacedParts?.RemoveAll(p => rowIds.Contains(p.Id)) ?? 0;
            sheets.RemoveAll(s => s.PlacedParts == null || s.PlacedParts.Count == 0);
            for (int i = 0; i < sheets.Count; i++) sheets[i].Index = i;
            nesting.CurrentSheetIndex = Math.Clamp(nesting.CurrentSheetIndex, 0, Math.Max(0, sheets.Count - 1));
            if (removed > 0 || placements > 0) nesting.NestStale = true;
        }
        return removed;
    }

    /// <summary>Nestingu lehtedelt (elav paigutus) detailide <paramref name="rowIds"/> eksemplarid; tühjaks jäänud lehed jäetakse välja ja
    /// ülejäänud nummerdatakse uuesti. <paramref name="removed"/> = eemaldatud paigutuste arv (lehe kordusi arvestamata).</summary>
    public static List<NestSheet> RemovePlacements(IReadOnlyList<NestSheet> sheets, IReadOnlySet<string> rowIds, out int removed)
    {
        removed = 0;
        var result = new List<NestSheet>();
        foreach (var sheet in sheets)
        {
            removed += sheet.PlacedParts.RemoveAll(p => p.Part != null && rowIds.Contains(p.Part.Id));
            if (sheet.PlacedParts.Count > 0) result.Add(sheet);
        }
        for (int i = 0; i < result.Count; i++)
        {
            result[i].Index = i;
            foreach (var pp in result[i].PlacedParts) pp.SheetIndex = i;
        }
        return result;
    }

    /// <summary>Detaili paigutatud eksemplarid (lehe kordused arvestatud) mitteaktiivse partii lehtedel; null = paigutust pole.</summary>
    public static int? PlacedCount(IReadOnlyList<NestSheet>? sheets, string rowId)
        => sheets is not { Count: > 0 } ? null
            : sheets.Sum(s => s.PlacedParts.Count(p => p.Part != null && string.Equals(p.Part.Id, rowId, StringComparison.Ordinal)) * Math.Max(1, s.RepeatCount));

    /// <summary>Sama hetktõmmise lehtedelt (failist avatud partii, mida pole veel ekraanil olnud).</summary>
    public static int? PlacedCount(ProjectNestingState? nesting, string rowId)
        => nesting?.Sheets is not { Count: > 0 } sheets ? null
            : sheets.Sum(s => (s.PlacedParts?.Count(p => string.Equals(p.Id, rowId, StringComparison.Ordinal)) ?? 0) * Math.Max(1, s.RepeatCount));
}
