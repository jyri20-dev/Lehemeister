using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.Core.Geometry;

/// <summary>Production rules a final nest must satisfy.</summary>
/// <param name="Gap">Ordinary spacing between parts (mm): the rule for every pair of parts except two TwinLine parts while the TwinLine
/// switch is on (see <see cref="PairGap"/>). 2.7.29 (Jüri 14.10): 0 mm is no longer a spacing; the page only allows the minimum by thickness
/// and more, zero spacing exists only as the TwinLine beam of two TwinLine parts on Laser 1 / Star 12.</param>
/// <param name="Margin">Minimum distance from the sheet edge (mm).</param>
/// <param name="UseHoles">Job-level permission to nest parts inside holes (a part can still forbid it).</param>
/// <param name="DefaultAngles">Allowed angles for parts without their own <see cref="Part.AllowedAngles"/>.</param>
/// <param name="ToleranceMm">Numerical slack accepted under Gap/Margin; exact contact at the gap is valid. The spacing slack between two TwinLine parts is at most <see cref="PartSpacingPolicy.TwinLineToleranceMm"/> (<see cref="PairToleranceMm"/>).</param>
/// <param name="AllowMirror">Job-level permission to mirror every part; a part can also allow it itself.</param>
/// <param name="TwinLine">TwinLine (common cut) switch of the job: between two parts that both have <see cref="Part.TwinLineAllowed"/> the spacing is
/// the beam width, between every other pair <see cref="Gap"/>. The switch is only on for a machine that allows TwinLine (Laser 1, Star 12).</param>
/// <param name="TwinLineBeamMm">Beam width (settings.json <c>twinline_beam_mm</c>, default 0.125): the spacing between two TwinLine parts.</param>
/// <param name="AutomaticGapByThickness">2.7.30 (Jüri, answer 9): the spacing field is blank (automatic), so every thickness is nested with its own
/// automatic spacing (<see cref="PartSpacingPolicy.AutomaticMm"/> of that thickness); <see cref="Gap"/> is then the spacing of the largest thickness
/// (the largest any pair needs). Off: <see cref="Gap"/> for every part (a spacing typed by the operator, older layouts).</param>
/// <param name="StartCorner">Jüri 28.10: alguse nurk – iga valmis lehe detailid lükatakse sellesse nurka (<see cref="NestCompaction.ToCorner"/>); vaikimisi alt vasak.
/// Valideerimise osa ei ole.</param>
public sealed record NestRules(double Gap, double Margin, bool TrueShape = true, bool UseHoles = true,
    IReadOnlyList<AngleRange>? DefaultAngles = null, double ToleranceMm = 0.01, bool AllowMirror = false,
    bool TwinLine = false, double TwinLineBeamMm = PartSpacingPolicy.DefaultTwinLineBeamMm, bool AutomaticGapByThickness = false,
    NestLayingDirection LayingDirection = NestLayingDirection.Auto, bool LongSideAlongSheet = false, bool SheetLongAxisX = true,
    NestStartCorner StartCorner = NestStartCorner.BottomLeft)
{
    /// <summary>2.7.31 (kiri p 3.2): <see cref="LongSideAlongSheet"/> sees – detail pööratakse nii, et selle pikem külg on piki lehe pikka
    /// külge (<see cref="SheetLongAxisX"/>: lehe pikk külg on X-teljel). Lubatud on ainult need kaks nurka (0/180 või 90/270), mis jäävad ka
    /// kasutaja nurgavahemikku; kui ükski ei jää, kehtib kasutaja vahemik. Ruudukujuline detail (külgede vahe alla 1 %) jääb vabaks.</summary>
    private IReadOnlyList<AngleRange> LongSideAngles(Part part, IReadOnlyList<AngleRange> user)
    {
        if (!LongSideAlongSheet || !(part.WidthMm > 0) || !(part.HeightMm > 0)) return user;
        double w = part.WidthMm, h = part.HeightMm;
        if (Math.Abs(w - h) <= 0.01 * Math.Max(w, h)) return user;
        bool partLongX = w > h;
        int first = partLongX == SheetLongAxisX ? 0 : 90;
        var keep = new[] { first, first + 180 }.Where(a => AngleRanges.Contains(user, a)).Select(a => new AngleRange(a, a)).ToList();
        return keep.Count > 0 ? keep : user;
    }

    /// <summary>The ordinary spacing of one part: its own thickness' automatic spacing when <see cref="AutomaticGapByThickness"/> is on, else <see cref="Gap"/>.</summary>
    public double GapFor(Part part) => AutomaticGapByThickness && double.IsFinite(part.ThicknessMm) && part.ThicknessMm > 0
        ? PartSpacingPolicy.AutomaticMm(part.ThicknessMm) : Gap;

    /// <summary>The rules of one thickness group (the engines nest every thickness separately): its own automatic spacing when
    /// <see cref="AutomaticGapByThickness"/> is on (then off in the result: one spacing for the group), otherwise unchanged.</summary>
    public NestRules ForThickness(double thicknessMm) => AutomaticGapByThickness && double.IsFinite(thicknessMm) && thicknessMm > 0
        ? this with { Gap = PartSpacingPolicy.AutomaticMm(thicknessMm), AutomaticGapByThickness = false } : this;

    /// <summary>The spacing the engines run with when they do not know about TwinLine pairs, and the largest spacing any pair needs:
    /// the ordinary <see cref="Gap"/>. Two TwinLine parts need less (<see cref="PairGap"/>), never more.</summary>
    public double EffectiveGap => Gap;

    /// <summary>True when the TwinLine switch of the job is on (some pairs of parts may be closer than <see cref="Gap"/>).</summary>
    public bool IsTwinLine => TwinLine;

    /// <summary>The beam width as used (a damaged setting is corrected).</summary>
    public double BeamMm => PartSpacingPolicy.NormalizeBeamMm(TwinLineBeamMm);

    /// <summary>True when the pair is a TwinLine pair: the switch is on and both parts have TwinLine on.</summary>
    public bool IsTwinLinePair(Part a, Part b) => TwinLine && a.TwinLineAllowed && b.TwinLineAllowed;

    /// <summary>The minimum Euclidean distance between two parts' real edges: the beam width for two TwinLine parts (never more than
    /// <see cref="Gap"/>), the ordinary <see cref="Gap"/> for every other pair – never less than the pair needs.</summary>
    public double PairGap(Part a, Part b)
    {
        double ordinary = AutomaticGapByThickness ? Math.Max(GapFor(a), GapFor(b)) : Gap;
        return IsTwinLinePair(a, b) ? Math.Min(BeamMm, ordinary) : ordinary;
    }

    /// <summary>Numerical slack accepted under <see cref="PairGap"/>: <see cref="ToleranceMm"/> for the ordinary spacing, but between two
    /// TwinLine parts at most <see cref="PartSpacingPolicy.TwinLineToleranceMm"/> – 0.01 mm would be 8 % of a 0.125 mm beam.</summary>
    public double PairToleranceMm(Part a, Part b) => IsTwinLinePair(a, b) ? Math.Min(ToleranceMm, PartSpacingPolicy.TwinLineToleranceMm) : ToleranceMm;

    /// <summary>The gap a conflict test uses for the pair (the pair's spacing minus its slack, at least 0).</summary>
    public double PairTestGap(Part a, Part b) => Math.Max(0, PairGap(a, b) - PairToleranceMm(a, b));

    /// <summary>True when the TwinLine switch is on and every part of the list may use TwinLine: then every pair is a TwinLine pair and
    /// the whole group can be nested with the beam as one global spacing.</summary>
    public bool AllTwinLine(IEnumerable<Part> parts) => TwinLine && parts.Any() && parts.All(p => p.TwinLineAllowed);

    /// <summary>The rules a solver that knows only one spacing runs a material group with: the beam for a group of TwinLine parts only
    /// (every pair is a TwinLine pair), otherwise the ordinary <see cref="Gap"/>. The switch is off in the result (one spacing for all pairs).</summary>
    public NestRules ForGroup(IEnumerable<Part> parts)
        => AllTwinLine(parts) ? this with { Gap = Math.Min(BeamMm, Gap), TwinLine = false, ToleranceMm = Math.Min(ToleranceMm, PartSpacingPolicy.TwinLineToleranceMm) }
            : this with { TwinLine = false };

    /// <summary>A mirrored part is a different part, so mirroring needs explicit permission.</summary>
    public bool MirrorAllowed(Part part) => AllowMirror || part.Mirrorable;

    public IReadOnlyList<AngleRange> AnglesFor(Part part)
        => LongSideAngles(part, string.IsNullOrWhiteSpace(part.AllowedAngles) ? DefaultAngles ?? AngleRange.All : AngleRanges.ParseOrAll(part.AllowedAngles));

    /// <summary>Collision shape: holes open only if the job and the part allow it.</summary>
    public NestGeometry.Shape ShapeOf(PlacedPart pp)
        => PartPlacement.Shape(pp, TrueShape, PartPlacement.HolesOpen(pp.Part, UseHoles));
}

public enum NestViolationKind { InvalidGeometry, OutsideSheet, TooClose, AngleNotAllowed, MirrorNotAllowed }

public sealed record NestViolation(NestViolationKind Kind, int SheetIndex, PlacedPart Part, PlacedPart? Other, string Message);

/// <summary>Independent check of a nest against <see cref="NestRules"/>. Never throws for rule violations.</summary>
public static class NestValidator
{
    public static List<NestViolation> Validate(IReadOnlyList<NestSheet> sheets, NestRules rules, CancellationToken ct = default)
    {
        var result = new List<NestViolation>();
        for (int s = 0; s < sheets.Count; s++)
            result.AddRange(ValidateSheet(sheets[s], s, rules, ct));
        return result;
    }

    public static List<NestViolation> ValidateSheet(NestSheet sheet, int sheetIndex, NestRules rules, CancellationToken ct = default)
    {
        var result = new List<NestViolation>();
        var parts = sheet.PlacedParts;
        var shapes = new NestGeometry.Shape?[parts.Count];
        double margin = Math.Max(0, rules.Margin - rules.ToleranceMm);
        for (int i = 0; i < parts.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var p = parts[i];
            try { shapes[i] = rules.ShapeOf(p); }
            catch (ArgumentException ex)
            {
                result.Add(new(NestViolationKind.InvalidGeometry, sheetIndex, p, null, ex.Message));
                continue;
            }
            if (!NestGeometry.Fits(shapes[i]!, p.X, p.Y, sheet.Width, sheet.Height, margin))
                result.Add(new(NestViolationKind.OutsideSheet, sheetIndex, p, null,
                    $"{p.Part.Name} ületab lehe serva või {rules.Margin:0.##} mm servavaru."));
            if (!AngleRanges.Contains(rules.AnglesFor(p.Part), p.AngleDegrees))
                result.Add(new(NestViolationKind.AngleNotAllowed, sheetIndex, p, null,
                    $"{p.Part.Name}: nurk {p.AngleDegrees:0.#}° pole lubatud ({AngleRanges.Format(rules.AnglesFor(p.Part))})."));
            if ((p.MirrorX || p.MirrorY) && !rules.MirrorAllowed(p.Part))
                result.Add(new(NestViolationKind.MirrorNotAllowed, sheetIndex, p, null,
                    $"{p.Part.Name} on peegeldatud, kuid peegeldamine pole lubatud."));
        }
        // Sort by X so each part is only compared with neighbours whose footprints can come within the gap.
        var order = Enumerable.Range(0, parts.Count).Where(i => shapes[i] != null).OrderBy(i => parts[i].X).ToArray();
        // no pair needs more than the ordinary spacing, so it bounds the neighbour search (by thickness: the largest part spacing)
        double reach = Math.Max(0, rules.AutomaticGapByThickness && parts.Count > 0 ? Math.Max(rules.Gap, parts.Max(p => rules.GapFor(p.Part))) : rules.Gap);
        for (int oi = 0; oi < order.Length; oi++)
        {
            int i = order[oi];
            var a = parts[i];
            for (int oj = oi + 1; oj < order.Length; oj++)
            {
                int j = order[oj];
                var b = parts[j];
                if (b.X > a.X + shapes[i]!.Width + reach) break;
                ct.ThrowIfCancellationRequested();
                if (NestGeometry.Conflicts(shapes[i]!, a.X, a.Y, shapes[j]!, b.X, b.Y, rules.PairTestGap(a.Part, b.Part), ct))
                    result.Add(new(NestViolationKind.TooClose, sheetIndex, a, b,
                        $"{a.Part.Name} ja {b.Part.Name} kattuvad või vahe on alla {rules.PairGap(a.Part, b.Part):0.###} mm"
                        + (rules.IsTwinLinePair(a.Part, b.Part) ? " (TwinLine: kahe TwinLine-detaili vahe on kiire laius)." : ".")));
            }
        }
        return result;
    }

    /// <summary>Removes the fewest parts (greedy by number of conflicts) so the remaining nest is valid.
    /// Returns the removed parts with the reason. Sheets left empty are dropped.</summary>
    public static List<NestViolation> RemoveInvalid(List<NestSheet> sheets, NestRules rules, CancellationToken ct = default)
    {
        var removed = new List<NestViolation>();
        for (int s = 0; s < sheets.Count; s++)
        {
            var sheet = sheets[s];
            while (true)
            {
                var v = ValidateSheet(sheet, s, rules, ct);
                if (v.Count == 0) break;
                // Remove the part involved in most violations; ties: the later-placed (usually smaller) part.
                var worst = v.SelectMany(x => x.Other == null ? new[] { x.Part } : new[] { x.Part, x.Other })
                    .GroupBy(p => p).OrderByDescending(g => g.Count())
                    .ThenByDescending(g => sheet.PlacedParts.IndexOf(g.Key)).First().Key;
                removed.Add(v.First(x => x.Part == worst || x.Other == worst) with { Part = worst });
                sheet.PlacedParts.Remove(worst);
            }
        }
        sheets.RemoveAll(sh => sh.PlacedParts.Count == 0);
        return removed;
    }
}
