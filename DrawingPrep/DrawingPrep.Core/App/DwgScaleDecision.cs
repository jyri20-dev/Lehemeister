using System.Globalization;
using FinestSteelCalculator.Infrastructure.Services;

namespace FinestSteelCalculator.App.Wpf.Services;

public enum DwgScaleState
{
    /// <summary>At least three dimensions of the view agree and nothing speaks against it: a suggestion for the operator to confirm.</summary>
    Ok,
    /// <summary>A suggestion with a reason to look twice (few dimensions, one stray dimension, DIMLFAC or mass check disagree).</summary>
    Check,
    /// <summary>No dimension evidence, but the file declares millimetres: ×1 by the file's unit, size shown for checking.</summary>
    Assumed,
    /// <summary>The dimensions of the view disagree: no scale is suggested.</summary>
    Conflict,
    /// <summary>No evidence and no declared unit: the operator must enter the real size.</summary>
    Unknown
}

/// <summary>Scale of the selected contours: what the drawing's dimensions say, how far to trust it and what to tell the operator.</summary>
public sealed class DwgScaleDecision
{
    public DwgScaleState State { get; init; }
    /// <summary>Suggested scale (real size ÷ drawn size); null for Conflict, Unknown and Assumed.</summary>
    public double? Scale { get; init; }
    /// <summary>The factor to apply by default: the suggestion, 1 when assumed, otherwise 0 (operator must enter it).</summary>
    public double EffectiveScale => Scale ?? (State == DwgScaleState.Assumed ? 1 : 0);
    public int Evidence { get; init; }
    public string Message { get; init; } = "";
    /// <summary>Reasons that downgrade a suggestion to Check (or explain a blocked one); shown to the operator.</summary>
    public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();
    /// <summary>Information that does not change the state (sheet factor, assumed unit).</summary>
    public IReadOnlyList<string> Notes { get; init; } = Array.Empty<string>();
    public double? SheetFactor { get; init; }
    public double? MassKg { get; init; }
    public double? ImpliedThicknessMm { get; init; }
    public bool UnitsAssumedMm { get; init; }
    /// <summary>The real width can be filled in from the scale: the unit is millimetres (declared or assumed) or the evidence is typed real sizes.</summary>
    public bool FillsRealSize { get; init; }
    public double DrawnWidth { get; init; }
    public double DrawnHeight { get; init; }
    /// <summary>Conflict and Unknown rows are never ticked by "Märgi kõik kasutatavad".</summary>
    public bool Blocks => State is DwgScaleState.Conflict or DwgScaleState.Unknown;

    public readonly record struct Box(double MinX, double MinY, double MaxX, double MaxY)
    {
        public double Width => MaxX - MinX;
        public double Height => MaxY - MinY;
    }

    internal static string Number(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>Mass of a steel sheet part: area (mm²) × thickness (mm) × 7.85 g/cm³.</summary>
    private const double SteelKgPerMm3 = 7.85e-6;
    private const double MinThicknessMm = 0.5, MaxThicknessMm = 30;

    /// <summary>The scale of the view that the selected contours form.</summary>
    /// <param name="box">Bounding box of the selected contours in drawing units.</param>
    /// <param name="netArea">Area of the selected contours with their holes taken out, in drawing units².</param>
    /// <param name="insUnits">$INSUNITS of the file (4 = millimetres, 0 = unitless).</param>
    /// <param name="sheet">Width and height of the paper frame, when the drawing had one.</param>
    public static DwgScaleDecision Evaluate(DrawingHints hints, Box box, double netArea, int insUnits, (double Width, double Height)? sheet)
    {
        double pad = 0.01 * Math.Max(box.Width, box.Height) + 0.5;
        bool Inside(double x, double y) => x >= box.MinX - pad && x <= box.MaxX + pad && y >= box.MinY - pad && y <= box.MaxY + pad;
        // A dimension belongs to the selection when both of its anchor points lie on it: dimensions of other views do not count.
        var owned = hints.Dimensions.Where(d => d.Within(Inside)).ToList();
        var usable = owned.Where(d => d.Geometry > 1e-6 && double.IsFinite(d.Ratio) && d.Ratio is >= .001 and <= 1000).ToList();
        // Displayed numbers are rounded to the style's decimals: small ones carry a large relative error, so they count only when nothing better exists.
        var set = usable.Where(d => d.HasDisplay && d.Shown >= 20).ToList();
        if (set.Count == 0) set = usable.Where(d => d.HasDisplay && d.Shown >= 5).ToList();
        bool styleOnly = false;
        if (set.Count == 0) { set = usable.Where(d => !d.HasDisplay).ToList(); styleOnly = set.Count > 0; }

        var warnings = new List<string>();
        var notes = new List<string>();
        double? sheetFactor = null;
        if (sheet is { } s && s.Width > 0 && s.Height > 0)
        {
            sheetFactor = Math.Max(s.Width, s.Height) / 420.0;
            if (Math.Abs(sheetFactor.Value - 1) > .02)
                notes.Add($"Leht on ×{Number(sheetFactor.Value)} A3 (raam {Number(Math.Max(s.Width, s.Height))} × {Number(Math.Min(s.Width, s.Height))}): see on vihje, mõõtkava tuleb mõõtudest.");
        }
        string drawn = $"{Number(box.Width)} × {Number(box.Height)}";

        if (set.Count == 0)
        {
            string noEvidence = owned.Count > 0 || hints.DimensionCount > 0
                ? $"Joonisel on mõõte ({Math.Max(owned.Count, hints.DimensionCount)}), kuid valitud kontuuriga seotud mõõtudest ei saa mõõtkava tuletada."
                : "Joonisel pole valitud kontuuriga seotud mõõte, millest mõõtkava tuletada.";
            double? t1 = Thickness(hints.MassKg, netArea, 1);
            if (insUnits == 4)
            {
                if (t1 is double thin && (thin < MinThicknessMm || thin > MaxThicknessMm))
                    warnings.Add($"Massikontroll: märge {Number(hints.MassKg!.Value)} kg annab ×1 korral {Number(thin)} mm lehe – kontrolli mõõtkava.");
                return new DwgScaleDecision
                {
                    State = DwgScaleState.Assumed, Evidence = 0, FillsRealSize = true, SheetFactor = sheetFactor, MassKg = hints.MassKg, ImpliedThicknessMm = t1,
                    DrawnWidth = box.Width, DrawnHeight = box.Height, Warnings = warnings, Notes = notes,
                    Message = $"MÕÕTKAVA ×1 EELDATUD (faili ühik mm). {noEvidence} Kontrolli suurust: {drawn} mm."
                };
            }
            return new DwgScaleDecision
            {
                State = DwgScaleState.Unknown, Evidence = 0, SheetFactor = sheetFactor, MassKg = hints.MassKg, ImpliedThicknessMm = t1,
                DrawnWidth = box.Width, DrawnHeight = box.Height, Warnings = warnings, Notes = notes,
                Message = $"MÕÕTKAVA TEADMATA: {noEvidence} Joonistatud suurus {drawn} (ühik määramata). Sisesta mõõtkava × või tegelik laius mm."
            };
        }

        var clusters = Cluster(set);
        var main = clusters[0];
        int others = set.Count - main.Count;
        if (!(others == 0 || (others == 1 && main.Count >= 3)))
        {
            string groups = string.Join(", ", clusters.Take(4).Select(c => $"×{Number(Median(c.Select(d => d.Ratio)))} ({c.Count} mõõtu)"));
            return new DwgScaleDecision
            {
                State = DwgScaleState.Conflict, Evidence = set.Count, SheetFactor = sheetFactor, MassKg = hints.MassKg,
                DrawnWidth = box.Width, DrawnHeight = box.Height, Notes = notes,
                Warnings = new[] { "Valitud vaates annavad mõõdud erineva mõõtkava: " + groups + "." },
                Message = $"MÕÕTKAVA VASTUOLU: valitud vaates annavad mõõdud erineva mõõtkava ({groups}). Võimalik, et valitud on mitu vaadet või mõõt on käsitsi muudetud. Sisesta mõõtkava × või tegelik laius mm."
            };
        }

        double median = Median(main.Select(d => d.Ratio));
        var lfacs = main.Where(d => !d.Override && double.IsFinite(d.Lfac) && d.Lfac > 0).Select(d => d.Lfac).ToList();
        double? lfac = lfacs.Count > 0 ? Median(lfacs) : null;
        bool lfacExact = lfac is double l && Math.Abs(l / median - 1) <= .015 && lfacs.All(v => Math.Abs(v / l - 1) < 1e-9);
        double scale = lfacExact ? lfac!.Value : Significant(median, 4);
        if (others == 1)
        {
            var stray = set.Except(main).First();
            warnings.Add($"1 mõõt lahkub teistest (×{Number(stray.Ratio)}).");
        }
        if (!hints.StylesReadable)
            warnings.Add("DWG mõõdustiil ei olnud loetav; DIMLFAC-i ei kasutatud, mõõtkava tuleb mõõtude kuvatud tekstist.");
        if (lfac is double style && !lfacExact && Math.Abs(style / scale - 1) > .05)
            warnings.Add($"Mõõdustiili DIMLFAC {Number(style)} ei ühti mõõtudest tuletatud ×{Number(scale)}-ga.");
        if (styleOnly)
            warnings.Add("Mõõtude kuvatud teksti ei leitud; mõõtkava tuleb ainult mõõdustiili DIMLFAC-ist.");
        double? implied = Thickness(hints.MassKg, netArea, scale);
        if (implied is double t && (t < MinThicknessMm || t > MaxThicknessMm))
        {
            string alternative = scale != 1 && Thickness(hints.MassKg, netArea, 1) is double t1x ? $" (×1 korral {Number(t1x)} mm)" : "";
            warnings.Add($"Massikontroll: märge {Number(hints.MassKg!.Value)} kg annab {Number(t)} mm lehe{alternative} – kontrolli mõõtkava ja valitud kontuuri.");
        }
        bool assumedUnit = insUnits == 0 && hints.MetricUnits == true && !styleOnly;
        bool allOverrides = main.All(d => d.Override);
        string unitNote = assumedUnit ? " Fail on ühikuta, kuid mõõdud on millimeetrites: ühik eeldatud mm."
            : insUnits is not 4 && !allOverrides ? " Faili ühik ei ole millimeeter: sisesta tegelik laius mm." : "";
        if (assumedUnit) notes.Add("Fail on ühikuta, kuid mõõdud on millimeetrites: ühik eeldatud mm.");

        string basis = allOverrides ? $"{main.Count} käsitsi ülekirjutatud mõõtu" : $"{main.Count} mõõtu" + (lfacExact ? $", DIMLFAC {Number(scale)}" : "");
        string real = $"{Number(box.Width * scale)} × {Number(box.Height * scale)}";
        var state = warnings.Count == 0 && main.Count >= 3 && !styleOnly ? DwgScaleState.Ok : DwgScaleState.Check;
        var reasons = (main.Count < 3 ? new[] { $"ainult {main.Count} sobivat mõõtu." } : Array.Empty<string>()).Concat(warnings).ToList();
        string message = state == DwgScaleState.Ok
            ? $"Mõõtkava ×{Number(scale)} ({basis}) – kinnita. Joonistatud {drawn} → päris {real} mm.{unitNote}"
            : $"Mõõtkava ×{Number(scale)} – KONTROLLI: {string.Join(" ", reasons)} Joonistatud {drawn} → päris {real} mm.{unitNote}";
        return new DwgScaleDecision
        {
            State = state, Scale = scale, Evidence = main.Count, SheetFactor = sheetFactor, MassKg = hints.MassKg, ImpliedThicknessMm = implied,
            UnitsAssumedMm = assumedUnit, FillsRealSize = insUnits == 4 || assumedUnit || allOverrides, DrawnWidth = box.Width, DrawnHeight = box.Height, Warnings = warnings, Notes = notes, Message = message
        };
    }

    private static double? Thickness(double? massKg, double netArea, double scale)
        => massKg is double kg && netArea > 1e-9 && scale > 0 ? kg / (netArea * scale * scale * SteelKgPerMm3) : null;

    /// <summary>Groups ratios that agree within 2 % plus the rounding of the displayed numbers; largest group first.</summary>
    private static List<List<DimensionEvidence>> Cluster(List<DimensionEvidence> set)
    {
        double Slack(DimensionEvidence d) => d.HasDisplay ? 0.5 / Math.Max(d.Shown, 1) : 0;
        var rest = set.OrderBy(d => d.Ratio).ToList();
        var clusters = new List<List<DimensionEvidence>>();
        while (rest.Count > 0)
        {
            List<DimensionEvidence>? best = null;
            foreach (var center in rest)
            {
                var members = rest.Where(m => Math.Abs(m.Ratio / center.Ratio - 1) <= 0.02 + Slack(m) + Slack(center)).ToList();
                if (best == null || members.Count > best.Count) best = members;
            }
            clusters.Add(best!);
            var taken = new HashSet<DimensionEvidence>(best!);
            rest = rest.Where(d => !taken.Contains(d)).ToList();
        }
        return clusters.OrderByDescending(c => c.Count).ToList();
    }

    private static double Median(IEnumerable<double> values)
    {
        var sorted = values.OrderBy(v => v).ToList();
        return sorted.Count % 2 == 1 ? sorted[sorted.Count / 2] : (sorted[sorted.Count / 2 - 1] + sorted[sorted.Count / 2]) / 2;
    }

    private static double Significant(double value, int digits)
    {
        if (value <= 0 || !double.IsFinite(value)) return value;
        int magnitude = (int)Math.Floor(Math.Log10(value)) + 1;
        return Math.Round(value, Math.Clamp(digits - magnitude, 0, 12));
    }
}
