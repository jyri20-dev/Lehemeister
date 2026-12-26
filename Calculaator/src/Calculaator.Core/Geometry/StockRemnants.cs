using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.Core.Geometry;

/// <summary>
/// Jüri 10.11 (jäägiladu, „Mahalõiked võiks saada veel eraldi lehtedele panna”): lehelt äralõigatava kasutatava jäägi ristkülikud,
/// paigutuse sõrmejälg korduva salvestuse vastu, jäägi number, kaal ja valik nestingusse. Puhas loogika (testid/Workspace).
/// </summary>
public static class StockRemnants
{
    /// <summary>Ladu ei võta kitsamat tükki kui see (mm), ka siis, kui Seadete jäägi miinimum laius on 0.</summary>
    public const double FloorMm = 50;

    /// <summary>Ühe lehe jäägist salvestatakse kõige rohkem nii mitu ristkülikut.</summary>
    public const int MaxPiecesPerSheet = 4;

    /// <summary>Lao tüki väikseim külg: jäägi miinimum laius (Seaded → Nesting), vähemalt <see cref="FloorMm"/>.</summary>
    public static double MinSideMm(double minRemnantMm) => Math.Max(FloorMm, double.IsFinite(minRemnantMm) ? minRemnantMm : 0);

    /// <summary>
    /// Lehelt lattu pandavad jäägid (lehe koordinaatides, Y üles): valitud jäägi äralõike kasutatav jääk
    /// (<see cref="SheetConsumption.RemnantRects"/>) jagatakse suurimateks ristkülikuteks, mille mõlemad küljed on ≥ <see cref="MinSideMm"/>.
    /// Üks lõige = üks riba; kaks lõiget (L-kujuline jääk) ja astmeline (trepp) = suurim ristkülik ja siis ülejäänust järgmine suurim
    /// (kumbki eraldi laokirje). „Ei eraldata” ja tühi leht → mitte midagi (tühja lehe saab ise lattu tagasi panna).
    /// </summary>
    public static List<(double X, double Y, double Width, double Height)> ReusableRects(NestSheet sheet, double gap, TrimMode mode,
        double minRemnantMm, int max = MaxPiecesPerSheet)
    {
        if (mode == TrimMode.NoRemainder || sheet.PlacedParts.Count == 0 || sheet.Width <= 0 || sheet.Height <= 0) return new();
        var region = SheetConsumption.RemnantRects(sheet, gap, mode, minRemnantMm);
        return LargestRects(region, MinSideMm(minRemnantMm), max);
    }

    /// <summary>Kas lehelt saab jäägi lattu panna (sama reegel mis <see cref="ReusableRects"/>).</summary>
    public static bool HasReusable(NestSheet sheet, double gap, TrimMode mode, double minRemnantMm)
        => ReusableRects(sheet, gap, mode, minRemnantMm, 1).Count > 0;

    /// <summary>
    /// Ristkülikute ühendist (ei kattu) ahnelt suurima pinnaga ristkülikud, mille mõlemad küljed on ≥ <paramref name="minSide"/>; iga valitud
    /// ristkülik eemaldatakse ühendist enne järgmist. Võrk ristkülikute servade koordinaatidest (üks lõige 1 lahter, kaks lõiget 2,
    /// astmeline ≤ kaks lahtrit detaili kohta).
    /// </summary>
    public static List<(double X, double Y, double Width, double Height)> LargestRects(IReadOnlyList<(double X, double Y, double Width, double Height)> region,
        double minSide, int max)
    {
        var result = new List<(double X, double Y, double Width, double Height)>();
        var parts = region.Where(r => r.Width > 1e-6 && r.Height > 1e-6).ToList();
        if (parts.Count == 0 || max <= 0) return result;
        var xs = Coordinates(parts.SelectMany(r => new[] { r.X, r.X + r.Width }));
        var ys = Coordinates(parts.SelectMany(r => new[] { r.Y, r.Y + r.Height }));
        int nx = xs.Count - 1, ny = ys.Count - 1;
        if (nx <= 0 || ny <= 0) return result;
        var filled = new bool[nx, ny];
        for (int i = 0; i < nx; i++)
            for (int j = 0; j < ny; j++)
            {
                double cx = (xs[i] + xs[i + 1]) / 2, cy = (ys[j] + ys[j + 1]) / 2;
                filled[i, j] = parts.Any(r => cx > r.X && cx < r.X + r.Width && cy > r.Y && cy < r.Y + r.Height);
            }
        const double eps = 1e-6;
        var full = new bool[nx];
        while (result.Count < max)
        {
            // Iga ridade vahemiku (j0…j1) jaoks veerud, mis on kogu vahemikus täis; nende järjestikuste veergude laiim jada annab selle kõrgusega
            // suurima ristküliku. O(ny² · nx) – ka astmelise trepi paarisaja riba korral kiire.
            (int I0, int I1, int J0, int J1, double Area)? best = null;
            for (int j0 = 0; j0 < ny; j0++)
            {
                Array.Fill(full, true);
                for (int j1 = j0; j1 < ny; j1++)
                {
                    bool any = false;
                    for (int i = 0; i < nx; i++) { full[i] &= filled[i, j1]; any |= full[i]; }
                    if (!any) break;   // kõrgemad vahemikud sama j0-ga ei ole kuskil täis
                    double h = ys[j1 + 1] - ys[j0];
                    if (h < minSide - eps) continue;
                    int run = -1;
                    for (int i = 0; i < nx; i++)
                    {
                        if (!full[i]) { run = -1; continue; }
                        if (run < 0) run = i;
                        double w = xs[i + 1] - xs[run];
                        if (w < minSide - eps) continue;
                        double area = w * h;
                        if (best == null || area > best.Value.Area + eps) best = (run, i, j0, j1, area);
                    }
                }
            }
            if (best is not { } b) break;
            result.Add((xs[b.I0], ys[b.J0], xs[b.I1 + 1] - xs[b.I0], ys[b.J1 + 1] - ys[b.J0]));
            for (int i = b.I0; i <= b.I1; i++)
                for (int j = b.J0; j <= b.J1; j++) filled[i, j] = false;
        }
        return result;
    }

    private static List<double> Coordinates(IEnumerable<double> values)
    {
        var list = new List<double>();
        foreach (var v in values.OrderBy(v => v))
            if (list.Count == 0 || v - list[^1] > 1e-6) list.Add(v);
        return list;
    }

    /// <summary>
    /// Lehe paigutuse sõrmejälg: lehe mõõt ja iga paigutatud detaili tunnus, asukoht, nurk ja peegeldus (järjekorrast sõltumata). Sama paigutuse
    /// (ka korduva lehe ×N) jääk salvestatakse ühe sõrmejäljega; paigutuse muutus (detail liigutatud, uus nesting) annab uue.
    /// </summary>
    public static string SourceKey(NestSheet sheet)
    {
        var inv = CultureInfo.InvariantCulture;
        var text = new StringBuilder();
        text.Append(sheet.Width.ToString("0.###", inv)).Append('x').Append(sheet.Height.ToString("0.###", inv)).Append('|');
        foreach (var p in sheet.PlacedParts.Select(p => string.Create(inv, $"{p.Part.Id}@{p.X:0.#},{p.Y:0.#},{p.AngleDegrees:0.#},{(p.MirrorX ? 1 : 0)}{(p.MirrorY ? 1 : 0)}"))
                     .OrderBy(s => s, StringComparer.Ordinal))
            text.Append(p).Append(';');
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString()));
        return Convert.ToHexString(hash, 0, 8).ToLowerInvariant();
    }

    /// <summary>Laos juba olevad sama paigutuse jäägid (maha kantud ei loe – need on laost läinud).</summary>
    public static List<StockRemnant> Duplicates(IEnumerable<StockRemnant> stock, string sourceKey)
        => string.IsNullOrWhiteSpace(sourceKey) ? new()
            : stock.Where(r => string.Equals(r.SourceKey, sourceKey, StringComparison.OrdinalIgnoreCase) && r.Status != StockRemnantStatus.WrittenOff).ToList();

    /// <summary>„J-0012”.</summary>
    public static string FormatNumber(long number) => "J-" + Math.Max(0, number).ToString("0000", CultureInfo.InvariantCulture);

    /// <summary>„J-0012” → 12; muu → 0.</summary>
    public static long ParseNumber(string? number)
    {
        var text = (number ?? string.Empty).Trim();
        return text.StartsWith("J-", StringComparison.OrdinalIgnoreCase)
            && long.TryParse(text[2..], NumberStyles.None, CultureInfo.InvariantCulture, out long n) ? n : 0;
    }

    /// <summary>Järgmine vaba number: suurim olemasolev (ka kustutatud kirjete loendur <paramref name="counter"/>) + 1.</summary>
    public static string NextNumber(IEnumerable<StockRemnant> stock, long counter = 0)
        => FormatNumber(Math.Max(counter, stock.Select(r => ParseNumber(r.Number)).DefaultIfEmpty(0).Max()) + 1);

    /// <summary>Jäägi kaal kg (mõõdud × paksus × tihedus g/cm³) – sama valem mis täislehe kaalul (MonitorSheetWriter.SheetWeightKg).</summary>
    public static double WeightKg(double widthMm, double heightMm, double thicknessMm, double densityGCm3)
        => Math.Max(0, widthMm) * Math.Max(0, heightMm) / 1e6 * (Math.Max(0, thicknessMm) / 1000.0) * (Math.Max(0, densityGCm3) * 1000.0);

    /// <summary>Lehe nimi nestingus ja ekspordis: „Jääk J-0012”.</summary>
    public static string SheetLabel(string? number, bool english = false)
        => (english ? "Remnant " : "Jääk ") + (string.IsNullOrWhiteSpace(number) ? "?" : number.Trim());

    /// <summary>Kas jääk sobib partii materjali ja paksusega: sama paksus (kui teada) ja sama materjali võti tõstutundetult; võtmeta jääk sobib
    /// ainult võtmeta partiile (ja vastupidi) – teise materjali jääk ei tohi kunagi töösse sattuda.</summary>
    public static bool Matches(StockRemnant remnant, string? materialKey, double? thicknessMm)
    {
        if (thicknessMm is double t && Math.Abs(remnant.ThicknessMm - t) > 0.001) return false;
        return SameKey(remnant.MaterialKey, materialKey);
    }

    /// <summary>Materjali võtmed on samad (tõstutundetult, tühikud ära); tühi on sama ainult tühjaga.</summary>
    public static bool SameKey(string? a, string? b)
        => string.Equals((a ?? string.Empty).Trim(), (b ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>„+ Jääk laost…” valik: laos olevad (mitte reserveeritud ega saatmata) sobiva materjali ja paksusega jäägid, suurimad ees.</summary>
    public static List<StockRemnant> Pickable(IEnumerable<StockRemnant> stock, string? materialKey, double? thicknessMm, IEnumerable<string>? exclude = null)
    {
        var skip = new HashSet<string>(exclude ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
        return stock.Where(r => r.Status == StockRemnantStatus.InStock && !r.Pending && r.Number.Length > 0 && !skip.Contains(r.Id)
                                && Matches(r, materialKey, thicknessMm))
            .OrderByDescending(r => r.WidthMm * r.HeightMm).ThenBy(r => ParseNumber(r.Number)).ToList();
    }

    /// <summary>Reserveeringu tunnus „Töö nimi #a1b2c3”: töö nimi kasutajale ja juhuslik osa, mis eristab sama nimega töid.</summary>
    public static string ReservationFor(string? job)
    {
        string name = (job ?? string.Empty).Trim();
        if (name.Length == 0) name = "töö";
        if (name.Length > 280) name = name[..280];
        return name + " #" + Guid.NewGuid().ToString("N")[..6];
    }

    /// <summary>Kas töö võib laojääki edasi kasutada: laos, või reserveeritud just selle tööle (sama tunnus).</summary>
    public static bool StillOurs(StockRemnant current, StockRemnant ours)
        => current.Status == StockRemnantStatus.InStock
           || current.Status == StockRemnantStatus.Reserved && ours.ReservedFor.Length > 0 && string.Equals(current.ReservedFor, ours.ReservedFor, StringComparison.Ordinal);

    /// <summary>
    /// Staatuse muutuse reegel (server, kohalik ladu, võrguta järjekord): null = lubatud, muidu teade (409).
    /// <list type="bullet">
    /// <item>oodatud versioon (<see cref="StockRemnantChange.ExpectedRevision"/>) erineb – keegi muutis vahepeal;</item>
    /// <item>kasutatud jääki ei saa uuesti kasutada ega reserveerida;</item>
    /// <item>teise töö reserveeringus jääki ei saa reserveerida, kasutada ega töö nimel lattu tagasi panna (<see cref="StockRemnantChange.Job"/> ≠ reserveerija);</item>
    /// <item>maha kantud jääki ei saa töö nimel reserveerida ega kasutada.</item>
    /// </list>
    /// Käsitsi muutmine (Job puudub, nt veeb) võib panna kasutatud või maha kantud jäägi tagasi lattu (parandus).
    /// </summary>
    public static string? TransitionError(StockRemnant current, StockRemnantChange change, bool english = false)
    {
        if (change.ExpectedRevision is long expected && expected != current.Revision)
            return english ? $"{current.Number}: changed in the meantime (by {current.ModifiedBy}); reload the stock."
                : $"{current.Number}: jääki muudeti vahepeal ({current.ModifiedBy}); laadi ladu uuesti.";
        string? target = change.Status;
        if (target == null || target == current.Status && target is not (StockRemnantStatus.Used or StockRemnantStatus.Reserved)) return null;
        bool otherJob = change.Job != null && current.Status == StockRemnantStatus.Reserved && current.ReservedFor.Length > 0
                        && !string.Equals(current.ReservedFor, change.Job, StringComparison.Ordinal);
        string reservedText = english ? $"{current.Number} is reserved for another job ({current.ReservedFor})." : $"{current.Number} on teise töö reserveeringus ({current.ReservedFor}).";
        switch (target)
        {
            case StockRemnantStatus.Used:
                if (current.Status == StockRemnantStatus.Used)
                    return english ? $"{current.Number} is already used ({current.UsedProject})." : $"{current.Number} on juba kasutatud ({current.UsedProject}).";
                if (current.Status == StockRemnantStatus.WrittenOff && change.Job != null)
                    return english ? $"{current.Number} has been written off." : $"{current.Number} on maha kantud.";
                return otherJob ? reservedText : null;
            case StockRemnantStatus.Reserved:
                if (current.Status == StockRemnantStatus.Used)
                    return english ? $"{current.Number} is already used ({current.UsedProject})." : $"{current.Number} on juba kasutatud ({current.UsedProject}).";
                if (current.Status == StockRemnantStatus.WrittenOff)
                    return english ? $"{current.Number} has been written off." : $"{current.Number} on maha kantud.";
                if (current.Status == StockRemnantStatus.Reserved && change.Job != null && !string.Equals(current.ReservedFor, change.Job, StringComparison.Ordinal))
                    return reservedText;
                return null;
            case StockRemnantStatus.InStock:
                if (change.Job == null) return null;
                if (current.Status is StockRemnantStatus.Used or StockRemnantStatus.WrittenOff)
                    return english ? $"{current.Number} is no longer in stock ({StockRemnantStatus.Label(current.Status, true)})." : $"{current.Number} ei ole enam laos ({StockRemnantStatus.Label(current.Status)}).";
                return otherJob ? reservedText : null;
            default:
                return null;
        }
    }

    /// <summary>Salvestusakna mõõtude kontroll: positiivne, mitte suurem kui leitud jääk (ainult vähendada) ja mõlemad küljed ≥ väikseim külg.
    /// null = korras, muidu teade.</summary>
    public static string? ValidateSize(double width, double height, double maxWidth, double maxHeight, double minSide, bool english = false)
    {
        if (!double.IsFinite(width) || !double.IsFinite(height) || width <= 0 || height <= 0)
            return english ? "Enter the length and width in millimetres." : "Sisesta pikkus ja laius millimeetrites.";
        if (width > maxWidth + 0.5 || height > maxHeight + 0.5)
            return english ? $"The remnant can only be made smaller (at most {maxWidth:0}×{maxHeight:0} mm)."
                : $"Jääki saab ainult vähendada (kuni {maxWidth:0}×{maxHeight:0} mm).";
        if (Math.Min(width, height) < minSide - 0.5)
            return english ? $"Both sides must be at least {minSide:0} mm (minimum remnant width)."
                : $"Mõlemad küljed peavad olema vähemalt {minSide:0} mm (jäägi miinimum laius).";
        return null;
    }

    /// <summary>UTC aeg kujul yyyy-MM-ddTHH:mm:ss.fffZ (sama mis serveris).</summary>
    public static string Iso(DateTime utc) => utc.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
}
