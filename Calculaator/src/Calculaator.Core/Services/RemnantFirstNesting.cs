using System.Diagnostics;
using System.Reflection;
using System.Text.Json.Serialization;
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.Core.Services;

/// <summary>Jüri 10.11 (jäägiladu): Lehe formaatidesse lisatud laojääk – üks leht (kogus 1) oma mõõdu, materjali ja paksusega.</summary>
public sealed record StockRemnantSheet(string Id, string Number, double Width, double Height, string MaterialKey, double ThicknessMm)
{
    /// <summary>Lehe nimi „Jääk J-0012”.</summary>
    public string Label => StockRemnants.SheetLabel(Number);

    /// <summary>Laokirjest; pikem külg on X (nagu Lehe formaatides).</summary>
    public static StockRemnantSheet From(StockRemnant remnant)
        => new(remnant.Id, remnant.Number, Math.Max(remnant.WidthMm, remnant.HeightMm), Math.Min(remnant.WidthMm, remnant.HeightMm),
            remnant.MaterialKey, remnant.ThicknessMm);
}

/// <summary>
/// Jüri 10.11 (jäägiladu): nesting kasutab laojääke ENNE täislehti. Mootoril pole lehtedele koguse piirangut (iga lehemõõtu võib kasutada
/// mitu korda), laojääki on aga täpselt üks – seetõttu eraldi käigud:
/// <list type="number">
/// <item>iga valitud jääk (suurim enne) saab oma käigu ühe lehemõõduga ja <see cref="NestRequest.SingleSheet"/>-iga (mootoris knapsack: üks
/// leht võimalikult täis); kui teenus tagastab siiski mitu lehte, võetakse kõige täisam ja selle kordus on 1;</item>
/// <item>jäägile mahtunud detailid lahutatakse kogustest; ülejäänud detailid nestitakse tavaliselt Lehe formaatide täislehtedele
/// (algne päring, sama reeglid ja lehtede järjekord).</item>
/// </list>
/// Jäägi lehed tulevad tulemuses esimesena, nime „Jääk J-0012” ja tähisega (<see cref="NestSheet.StockRemnantId"/>). Jäägile sobivad ainult
/// sama materjali ja paksusega detailid (teised jäävad täislehtedele). Iga käik on mootori enda kontrollitud paigutus (validaator).
/// </summary>
public static class RemnantFirstNesting
{
    /// <summary>Jäägikäigud kokku võtavad kõige rohkem selle osa töö ajast (ülevaatus 10.11: ajapiir ei tohi minna üle).</summary>
    public const double RemnantShare = 0.4;

    /// <summary>Ühe jäägi käigu pikim aeg (s); lühim 1 s.</summary>
    public const double MaxPassSeconds = 20, MinPassSeconds = 1;

    /// <summary>Kiire nestingu kogu aeg (s) – sama mis mootori kiire nestingu piir; jäägikäigud ja täislehed kokku jäävad sellesse.</summary>
    public const double QuickTotalSeconds = 10;

    /// <summary>Kogu töö ajapiir: kiire nesting <see cref="QuickTotalSeconds"/>, muidu päringu ajapiir.</summary>
    public static double TotalSeconds(NestRequest request)
        => request.Quick ? Math.Min(request.TimeLimitSeconds, QuickTotalSeconds) : request.TimeLimitSeconds;

    /// <summary>Järgmise jäägikäigu aeg: jäägikäikudele jäänud aeg (<see cref="RemnantShare"/> × kogu aeg − juba kulunud) jagatuna allesjäänud
    /// jääkidega, kuni <see cref="MaxPassSeconds"/>; 0 = jäägikäikude aeg on otsas.</summary>
    public static double PassSeconds(double total, double elapsed, int remnantsLeft)
    {
        double left = RemnantShare * total - elapsed;
        if (left < MinPassSeconds || remnantsLeft <= 0) return 0;
        return Math.Clamp(left / remnantsLeft, MinPassSeconds, MaxPassSeconds);
    }

    public static async Task<NestOutcome> NestAsync(IAnytimeNestingService inner, NestRequest request, IReadOnlyList<StockRemnantSheet> remnants,
        IProgress<NestProgress>? progress, CancellationToken stop, CancellationToken cancel)
    {
        if (remnants.Count == 0) return await inner.NestAsync(request, progress, stop, cancel).ConfigureAwait(false);
        var clock = Stopwatch.StartNew();
        double total = TotalSeconds(request);
        int required = request.Parts.Sum(p => Math.Max(0, p.Quantity));
        var remaining = request.Parts.Select(p => new Left(p, Math.Max(0, p.Quantity))).ToList();
        var done = new List<NestSheet>();
        var stages = new List<string>();
        var notices = new List<string>();
        string engine = string.Empty;
        void Say(string line) { try { request.Diagnostics?.Invoke("remnant-first: " + line); } catch { } }

        var order = remnants.Where(r => r.Width > 0 && r.Height > 0).GroupBy(r => r.Id).Select(g => g.First())
            .OrderByDescending(r => r.Width * r.Height).ToList();
        for (int k = 0; k < order.Count; k++)
        {
            var remnant = order[k];
            cancel.ThrowIfCancellationRequested();
            if (stop.IsCancellationRequested) break;
            var eligible = remaining.Where(x => x.Count > 0 && Suits(x.Part, remnant)).Select(x => WithQuantity(x.Part, x.Count)).ToList();
            if (eligible.Count == 0) { Say($"{remnant.Number}: no part of its material and thickness left"); continue; }
            double seconds = PassSeconds(total, clock.Elapsed.TotalSeconds, order.Count - k);
            if (seconds <= 0) { notices.Add($"{remnant.Label}: jäägikäikude aeg sai otsa, jääk jäi kasutamata."); Say($"{remnant.Number}: no time left for remnant passes"); continue; }
            var pass = request with
            {
                Parts = eligible, Sheets = new[] { (remnant.Width, remnant.Height, remnant.Label) },
                TimeLimitSeconds = seconds, UseFullTime = false, SingleSheet = true, KeepSheetOrder = true,
            };
            NestOutcome outcome;
            try { outcome = await inner.NestAsync(pass, Relay(progress, done, required, clock, remnant), stop, cancel).ConfigureAwait(false); }
            catch (ArgumentException ex) { Say($"{remnant.Number}: not used ({ex.Message})"); notices.Add($"{remnant.Label}: ei kasutatud ({ex.Message})"); continue; }
            engine = outcome.EngineName;
            // Mälupiir, mootori viga või loetamatu tulemus jäägikäigus: tulemuse hoiatusse (jääk võis jääda kasutamata).
            if (outcome.EndReason is NestEndReason.MemoryLimit or NestEndReason.EngineExit or NestEndReason.CertificateUnreadable)
                notices.Add($"{remnant.Label}: {(outcome.EndReasonText.Length > 0 ? outcome.EndReasonText : outcome.EndReason.ToString())}");
            var best = Fullest(outcome.Sheets);
            if (best == null) { Say($"{remnant.Number}: no part fits"); continue; }
            Mark(best, remnant);
            foreach (var placed in best.PlacedParts)
            {
                var entry = remaining.FirstOrDefault(x => x.Count > 0 && x.Part.Id == placed.Part.Id);
                if (entry != null) entry.Count--;
            }
            done.Add(best);
            stages.Add($"{remnant.Label}: {best.PlacedParts.Count} detaili");
            Say(FormattableString.Invariant($"{remnant.Number} {remnant.Width:0.###}x{remnant.Height:0.###}: {best.PlacedParts.Count} parts, util {best.UtilPct:0.#} %, {seconds:0.#} s"));
        }

        var rest = remaining.Where(x => x.Count > 0).Select(x => WithQuantity(x.Part, x.Count)).ToList();
        NestOutcome final;
        if (rest.Count == 0)
            final = new NestOutcome(Array.Empty<NestSheet>(), Array.Empty<NestViolation>(), false, TimeSpan.Zero, engine) { Rules = request.Rules };
        else if (stop.IsCancellationRequested)
        {
            // Stopp jäägikäigu ajal: täislehti enam ei arvutata – ülejäänud detailid on „peatatud” (mitte ajalimiit), jäägilehed jäävad.
            Say($"stopped during the remnant passes: {rest.Sum(p => p.Quantity)} copies not nested");
            final = new NestOutcome(Array.Empty<NestSheet>(), Array.Empty<NestViolation>(), true, TimeSpan.Zero, engine)
            {
                Rules = request.Rules, EndReason = NestEndReason.UserStop,
                EndReasonText = done.Count > 0 ? "Arvutus peatati enne, kui kõik detailid olid paigutatud." : "Arvutus peatati enne esimest paigutust.",
                Skipped = rest.Select(p => new NestSkippedPart(p, p.Quantity, NestSkipReason.TimeBudget, "arvutus peatati (laojäägi käigu ajal)")).ToList(),
            };
        }
        else
        {
            // Täislehed saavad kogu ülejäänud aja (jäägikäigud võtsid kõige rohkem RemnantShare-i); vähemalt 1 s, et mootor saaks alustada.
            double left = Math.Max(1, total - clock.Elapsed.TotalSeconds);
            final = await inner.NestAsync(request with { Parts = rest, TimeLimitSeconds = left }, Relay(progress, done, required, clock, null), stop, cancel)
                .ConfigureAwait(false);
        }
        var sheets = done.Concat(final.Sheets).ToList();
        for (int i = 0; i < sheets.Count; i++) sheets[i].Index = i;
        if (!string.IsNullOrEmpty(final.Stage)) stages.Add(final.Stage);
        return final with
        {
            Sheets = sheets, Elapsed = clock.Elapsed, Rules = final.Rules ?? request.Rules, Stage = string.Join("; ", stages),
            EngineName = string.IsNullOrEmpty(final.EngineName) ? engine : final.EngineName,
            Stopped = final.Stopped || stop.IsCancellationRequested,
            Notices = notices.Concat(final.Notices).ToList(),
        };
    }

    /// <summary>Jäägi lehe tähis ja nimi; kordus alati 1 (jääki on üks).</summary>
    public static NestSheet Mark(NestSheet sheet, StockRemnantSheet remnant)
    {
        sheet.RepeatCount = 1;
        sheet.SheetName = remnant.Label;
        sheet.StockRemnantId = remnant.Id;
        sheet.StockRemnantNumber = remnant.Number;
        return sheet;
    }

    /// <summary>Kõige suurema detailide pinnaga leht (tühjad välja); null = midagi ei mahtunud.</summary>
    public static NestSheet? Fullest(IEnumerable<NestSheet> sheets)
        => sheets.Where(s => s.PlacedParts.Count > 0).OrderByDescending(s => s.UsedArea).ThenBy(s => s.Index).FirstOrDefault();

    /// <summary>Kas detail tohib jäägile: sama paksus (kui mõlemal teada) ja sama materjali võti (tõstutundetult); võtmeta jäägile ainult
    /// võtmeta detailid (ülevaatus 10.11: teise materjali detail ei tohi kunagi jäägile sattuda).</summary>
    public static bool Suits(Part part, StockRemnantSheet remnant)
    {
        if (part.ThicknessMm > 0 && remnant.ThicknessMm > 0 && Math.Abs(part.ThicknessMm - remnant.ThicknessMm) > 0.001) return false;
        return StockRemnants.SameKey(part.MaterialKey, remnant.MaterialKey);
    }

    private sealed class Left(Part part, int count)
    {
        public Part Part { get; } = part;
        public int Count { get; set; } = count;
    }

    // Detaili koopia teise kogusega: kõik kirjutatavad omadused peale arvutatute ([JsonIgnore], nt TwinLineAllowed), nii et uued väljad tulevad kaasa.
    private static readonly PropertyInfo[] PartProperties = typeof(Part).GetProperties(BindingFlags.Public | BindingFlags.Instance)
        .Where(p => p.CanRead && p.CanWrite && p.GetIndexParameters().Length == 0 && p.GetCustomAttribute<JsonIgnoreAttribute>() == null).ToArray();

    public static Part WithQuantity(Part part, int quantity)
    {
        var copy = new Part();
        foreach (var property in PartProperties) property.SetValue(copy, property.GetValue(part));
        copy.Quantity = quantity;
        return copy;
    }

    /// <summary>Vaheseis kasutajale: valmis jäägilehed + käimasoleva käigu paigutus (jäägi käigus selle kõige täisam leht).</summary>
    private static IProgress<NestProgress>? Relay(IProgress<NestProgress>? target, List<NestSheet> done, int required, Stopwatch clock, StockRemnantSheet? remnant)
    {
        if (target == null) return null;
        var fixedSheets = done.ToList();
        return new RelayProgress(p =>
        {
            IEnumerable<NestSheet> current = p.Sheets;
            if (remnant != null)
            {
                var best = Fullest(p.Sheets);
                current = best == null ? Array.Empty<NestSheet>() : new[] { Mark(best, remnant) };
            }
            var sheets = fixedSheets.Concat(current).ToList();
            target.Report(new NestProgress(sheets, sheets.Sum(s => s.ProducedPartCount), required, clock.Elapsed,
                remnant == null ? p.Stage : remnant.Label + ": " + p.Stage, p.LayoutChanged));
        });
    }

    private sealed class RelayProgress(Action<NestProgress> report) : IProgress<NestProgress>
    {
        public void Report(NestProgress value) => report(value);
    }
}
