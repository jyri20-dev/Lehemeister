using System.Collections.Concurrent;
using System.Diagnostics;
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Services;

namespace Calculaator.Server;

public sealed record WebSheet(double Width, double Height);
public sealed record WebWork(List<Part> Parts, string MachineId, string MaterialKey, List<WebSheet> Sheets,
    double Gap = 5, double Margin = 5, int RotationStepDeg = 90, bool UseHoles = false, double TimeLimitSeconds = 60, string ClientName = "",
    bool TwinLine = false,
    // 2.7.32 (Lehe kiri p 3.1–3.3, sama mis töölaual): ladumise suund Auto | X | Y, pikem külg piki lehte, jäägi arvestus (TrimMode nimi).
    string LayingDirection = "Auto", bool LongSideAlong = false, string Trim = "OneCommonCut")
{
    public NestLayingDirection DirectionValue => Enum.TryParse<NestLayingDirection>(LayingDirection, true, out var d) ? d : NestLayingDirection.Auto;
    public TrimMode TrimValue => Enum.TryParse<TrimMode>(Trim, true, out var t) ? t : TrimMode.OneCommonCut;
}
public sealed record WebRow(string Id, string Name, int Quantity, double WidthMm, double HeightMm, double UnitPrice,
    double TotalPrice, double CutTimeMin, double WeightKg, string Source, double TotalTimeMin);
public sealed record WebPlacement(string PartId, string Name, List<List<Point2D>> Rings, double X, double Y, double Width, double Height);
public sealed record WebLayout(int Index, double Width, double Height, int RepeatCount, double UtilPct, List<WebPlacement> PlacedParts,
    double RemnantWidth, double RemnantHeight,
    // 2.7.32: jäägi arvestus valitud viisil (SheetConsumption.Of): kulu, jääk ja praak mm², kasutatud ulatus X/Y, ühe lõike suund.
    double ConsumedArea = 0, double RemnantArea = 0, double ScrapArea = 0, double UsedX = 0, double UsedY = 0, bool? CutAlongX = null);
public sealed record WebResult(List<WebRow> Rows, double TotalPrice, double CutTimeMin, double MachineMin, double HumanMin,
    double TotalMin, bool Estimated, List<string> Warnings, List<WebLayout> Sheets, bool Complete, double ComputeSeconds,
    string MachineName, string MaterialName, double ThicknessMm, string ClientName, string CompanyName, double Gap, double Margin,
    bool TwinLine = false);

public static class WebCalculation
{
    public static (MachineConfig Machine, MaterialConfig Material) Validate(WebWork work, WebData.Snapshot data)
    {
        var machine = data.Machines.FirstOrDefault(m => m.Id == work.MachineId) ?? throw new ArgumentException("Vali masin.");
        var material = data.Materials.FirstOrDefault(m => m.Key == work.MaterialKey) ?? throw new ArgumentException("Vali materjal ja paksus.");
        if (work.Parts == null || work.Parts.Count is < 1 or > 500 || work.Parts.Any(p => p == null)) throw new ArgumentException("Lisa 1–500 detailirida.");
        if (work.Parts.Sum(p => (long)p.Quantity) > 10_000) throw new ArgumentException("Ühe veebitöö kogus võib olla kuni 10 000 detaili.");
        if (work.Parts.Select(p => p.Id).Distinct().Count() != work.Parts.Count) throw new ArgumentException("Detailide tunnused peavad olema unikaalsed.");
        int points = 0;
        foreach (var p in work.Parts)
        {
            if (string.IsNullOrWhiteSpace(p.Id) || p.Id.Length > 80 || string.IsNullOrWhiteSpace(p.Name) || p.Name.Length > 300 || p.Quantity is < 1 or > 10_000 ||
                !double.IsFinite(p.WidthMm) || !double.IsFinite(p.HeightMm) || p.WidthMm <= 0 || p.HeightMm <= 0 || p.WidthMm > 12_000 || p.HeightMm > 12_000)
                throw new ArgumentException("Detaili nimi, mõõt või kogus on vigane.");
            if (p.Outlines == null || p.Contours == null || p.SourceMeta == null || p.Outlines.Any(r => r == null)) throw new ArgumentException("Vigane detaili geomeetria.");
            points += p.Outlines.Sum(r => r.Count);
            if (points > 100_000 || p.Outlines.Any(r => r.Count is < 3 or > 20_000 || r.Any(pt => pt == null || !double.IsFinite(pt.X) || !double.IsFinite(pt.Y) || Math.Abs(pt.X) > 1_000_000 || Math.Abs(pt.Y) > 1_000_000)))
                throw new ArgumentException("Detaili kontuur on vigane või liiga mahukas.");
            if (p.Contours.Count > 2000 || p.Contours.Any(c => c == null || !double.IsFinite(c.LengthMm) || c.LengthMm < 0 ||
                !double.IsFinite(c.BBoxWMm) || c.BBoxWMm < 0 || !double.IsFinite(c.BBoxHMm) || c.BBoxHMm < 0 ||
                !double.IsFinite(c.AreaMm2) || c.AreaMm2 < 0 || c.CornerCount is < 0 or > 100000))
                throw new ArgumentException(p.Name + ": vigased kontuuri lõikeandmed.");
            if (p.IsEstimateOnly) throw new ArgumentException(p.Name + ": hinnangulist mõõtumudelit ei saa kasutada lõikepaigutusena.");
            p.SourceMeta.Clear(); // Recalculate areas from geometry; do not trust project-file area overrides.
            p.MaterialKey = material.Key; p.ThicknessMm = material.ThicknessMm; p.FilePath = "";
            if (p.Outlines.Count == 0) p.PerimeterMm = 2 * (p.WidthMm + p.HeightMm);
            if (!double.IsFinite(p.PerimeterMm) || p.PerimeterMm <= 0 || p.PierceCount is < 1 or > 100_000) throw new ArgumentException(p.Name + ": vigased lõikeandmed.");
        }
        if (!double.IsFinite(work.Gap) || !double.IsFinite(work.Margin) || work.Gap < 0 || work.Margin < 0 || work.Gap > 100 || work.Margin > 100)
            throw new ArgumentException("Vahe ja servavaru peavad olema 0–100 mm.");
        // 2.7.29 (Jüri 14.10): 0 mm ei ole enam vahe; väikseim vahe on paksuse järgi. Kiire laiune vahe on ainult TwinLine'iga kahe TwinLine-detaili vahel (Laser 1, Star 12).
        if (work.Gap < PartSpacingPolicy.MinimumMm(material.ThicknessMm))
            throw new ArgumentException($"Detailide vahe peab olema vähemalt {PartSpacingPolicy.MinimumMm(material.ThicknessMm):0.##} mm (paksus {material.ThicknessMm:0.##} mm). 0 mm ei ole lubatud: väiksem vahe on ainult TwinLine'iga masinal Laser 1 või Star 12.");
        if (work.RotationStepDeg is not (90 or 180 or 360) || !double.IsFinite(work.TimeLimitSeconds) || work.TimeLimitSeconds is < 5 or > 300)
            throw new ArgumentException("Vali lubatud pööramine ja arvutusaeg 5–300 sekundit.");
        if (!Enum.TryParse<NestLayingDirection>(work.LayingDirection ?? "", true, out _)) throw new ArgumentException("Ladumise suund peab olema Auto, X või Y.");
        if (!Enum.TryParse<TrimMode>(work.Trim ?? "", true, out _)) throw new ArgumentException("Jäägi arvestus peab olema OneCommonCut, TwoCommonCuts, Graded või NoRemainder.");
        if (work.Sheets == null || work.Sheets.Count is < 1 or > 5) throw new ArgumentException("Lisa 1–5 leheformaati.");
        foreach (var sheet in work.Sheets)
        {
            if (sheet == null || !double.IsFinite(sheet.Width) || !double.IsFinite(sheet.Height) || sheet.Width <= 2 * work.Margin || sheet.Height <= 2 * work.Margin ||
                !((sheet.Width <= machine.BedWidthMm && sheet.Height <= machine.BedHeightMm) || (sheet.Width <= machine.BedHeightMm && sheet.Height <= machine.BedWidthMm)))
                throw new ArgumentException($"Leht ei mahu masina {machine.Name} töölauale ({machine.BedWidthMm:0} × {machine.BedHeightMm:0} mm). Kontrolli lehemõõtu ja servavaru.");
        }
        foreach (var part in work.Parts)
        {
            bool fits = work.Sheets.Any(s => (part.WidthMm <= s.Width-2*work.Margin && part.HeightMm <= s.Height-2*work.Margin) ||
                (work.RotationStepDeg == 90 && part.HeightMm <= s.Width-2*work.Margin && part.WidthMm <= s.Height-2*work.Margin));
            if (!fits) throw new ArgumentException($"{part.Name} ({part.WidthMm:0.##} × {part.HeightMm:0.##} mm) ei mahu valitud lehtedele koos servavaruga. Vajalik leht vähemalt {part.WidthMm+2*work.Margin:0.##} × {part.HeightMm+2*work.Margin:0.##} mm; arvesta masina töölaua mõõtu.");
        }
        if ((work.ClientName ?? "").Length > 300) throw new ArgumentException("Kliendi nimi on liiga pikk.");
        return (machine, material);
    }

    public static WebResult Calculate(WebWork work, WebData.Snapshot data, IReadOnlyList<NestSheet>? sheets = null, double elapsed = 0)
    {
        var (machine, material) = Validate(work, data);
        var results = new Dictionary<string, CalcResult>();
        foreach (var p in work.Parts)
        {
            var area = NestGeometry.NetArea(p);
            if (!double.IsFinite(area) || area <= 0) throw new ArgumentException(p.Name + ": detaili pindala on vigane.");
            var result = PricingService.Calculate(p.WidthMm, p.HeightMm, area, p.PerimeterMm, material.ThicknessMm, p.PierceCount, p.Quantity,
                material, machine, data.Settings, data.Technologies, data.Calibration, ltt: data.Ltt, contours: p.Contours, rules: data.Rules);
            results[p.Id] = result; p.CutTimeMin = result.CutTimeMin; p.WeightKg = result.WeightKg;
        }
        var input = sheets?.Count > 0 ? JobInput.FromNest(sheets, work.Parts, data.Materials, null) : JobInput.FromParts(work.Parts, data.Materials, null);
        var time = JobTime.Compute(input, machine, data.HumanFactor);
        var rows = new List<WebRow>();
        foreach (var p in work.Parts)
        {
            var result = results[p.Id]; var share = time.PartShares.FirstOrDefault(s => s.PartId == p.Id);
            if (data.Settings.TotalTimeInPrice && share != null)
                PricingService.ApplyQuantityCosts(result, p.Quantity, machine, data.Settings,
                    share.MachineExtraMinPerPiece + ((data.HumanFactor?.Pricing.BlockingToMachineRate ?? false) ? share.BlockingMinPerPiece : 0),
                    share.PersonMinPerPiece, data.HumanFactor?.Pricing.OperatorFactorPct ?? 100,
                    (data.HumanFactor?.Pricing.BlockingToMachineRate ?? false) ? share.BlockingMinPerPiece : 0);
            p.UnitPrice = result.TotalPriceEur; p.TotalPrice = result.TotalPriceEur * p.Quantity;
            p.CutTimeStatus = result.CutTimeLtt ? (result.LttPierceMissing ? CutTimeStatuses.LttPierceMissing : CutTimeStatuses.Ltt)
                : result.CutTimeCalibrated ? CutTimeStatuses.Calibrated : CutTimeStatuses.Uncalibrated;
            rows.Add(new(p.Id, p.Name, p.Quantity, p.WidthMm, p.HeightMm, p.UnitPrice, p.TotalPrice, p.CutTimeMin, p.WeightKg,
                SourceName(result.CutTimeSourceKind), share?.TotalMinPerPiece ?? result.CutTimeMin));
        }
        var produced = sheets?.SelectMany(s => s.PlacedParts.Select(pp => new { pp.Part.Id, Quantity = s.RepeatCount }))
            .GroupBy(p => p.Id).ToDictionary(g => g.Key, g => g.Sum(p => p.Quantity)) ?? new Dictionary<string, int>();
        bool complete = sheets?.Count > 0 && work.Parts.All(p => produced.GetValueOrDefault(p.Id) == p.Quantity);
        var warnings = new List<string>();
        // 2.7.29: the ordinary spacing is the spacing of every pair except two TwinLine parts; TwinLine (common cut) works on a machine that allows it only.
        double gap = work.Gap;
        bool twinLine = work.TwinLine && machine.TwinLine;
        if (twinLine) warnings.Add($"TwinLine (ühislõige): kahe TwinLine-detaili vahe on kiire laius {PartSpacingPolicy.NormalizeBeamMm(data.Settings.TwinLineBeamMm):0.###} mm, kõigil teistel paaridel {gap:0.###} mm. Kontrolli tootmise sobivust enne kasutamist.");
        else if (work.TwinLine) warnings.Add($"TwinLine ei ole masinaga {machine.Name} lubatud (ainult Laser 1 ja Star 12): detailide vahe on {gap:0.###} mm.");
        if (time.SheetsEstimated) warnings.Add("Lehtede ja lisaaja arvestus on enne nestingut hinnanguline.");
        if (sheets != null && !complete)
            foreach (var p in work.Parts.Where(p => produced.GetValueOrDefault(p.Id) != p.Quantity))
                warnings.Add($"{p.Name}: paigutatud {produced.GetValueOrDefault(p.Id)} / {p.Quantity} tk. Tootmiseksport on blokeeritud.");
        foreach (var p in work.Parts.Where(p => results[p.Id].CutTimeSourceKind is "rules" or "nearest_layer"))
            warnings.Add(p.Name + ": lõikeaeg põhineb " + SourceName(results[p.Id].CutTimeSourceKind).ToLowerInvariant() + ".");
        foreach (var part in work.Parts.Where(p => results[p.Id].LttPierceMissing))
            warnings.Add(part.Name + ": masina lõikeparameetrites puudub torkeaeg; lõikeaeg võib olla liiga väike.");
        var layouts = sheets?.Select((s, index) =>
        {
            var remnant = SheetRemnant.Of(s, gap);
            var c = SheetConsumption.Of(s, gap, work.TrimValue);
            return new WebLayout(index, s.Width, s.Height, s.RepeatCount, s.UtilPct, s.PlacedParts.Select(pp =>
                new WebPlacement(pp.Part.Id, pp.Part.Name, PartPlacement.SheetRings(pp), pp.X, pp.Y, pp.Width, pp.Height)).ToList(), remnant.Width, remnant.Height,
                c.ConsumedArea, c.RemnantArea, c.ScrapArea, c.UsedX, c.UsedY, c.CutAlongX);
        }).ToList() ?? new();
        return new(rows, rows.Sum(r => r.TotalPrice), rows.Sum(r => r.CutTimeMin * r.Quantity), time.MachineMin, time.HumanMin, time.TotalMin,
            time.SheetsEstimated, warnings, layouts, complete, elapsed, machine.Name, material.DisplayName, material.ThicknessMm, work.ClientName ?? "",
            data.Settings.CompanyName, gap, work.Margin, twinLine);
    }
    public static string SourceName(string value) => value switch
    { "ltt" => "Masina lõikeparameetrid", "calibration" => "Lõiketööde kalibreering", "bysoft_par" => "BySofti parameetrimudel", "nearest_layer" => "Kalibreeringu lähim paksus", _ => "Tehnoloogiareeglid / baaskiirused" };
}

public sealed class WebJobs(WebData data, ILogger<WebJobs> logger)
{
    private readonly ConcurrentDictionary<string, Job> _jobs = new();
    private readonly SemaphoreSlim _submitGate = new(1,1);
    public readonly SemaphoreSlim ComputeGate = new(1, 1);
    public sealed class Job(string owner, WebWork work, WebData.Snapshot snapshot)
    {
        public string Id { get; } = Guid.NewGuid().ToString("N");
        public string Owner { get; } = owner;
        public DateTimeOffset Created { get; } = DateTimeOffset.UtcNow;
        public WebWork Work { get; } = work;
        public WebData.Snapshot Snapshot { get; } = snapshot;
        public CancellationTokenSource Cancel { get; } = new();
        public CancellationTokenSource Stop { get; } = new();
        public object Gate { get; } = new();
        public string State { get; set; } = "queued";
        public string Message { get; set; } = "Ootab peaarvuti arvutusjärjekorras";
        public int Placed { get; set; }
        public WebResult? Result { get; set; }
        public IReadOnlyList<NestSheet>? Sheets { get; set; }
    }
    public Job? Find(string id, string owner) => _jobs.TryGetValue(id, out var job) && job.Owner == owner ? job : null;
    public void CancelOwner(string owner)
    { foreach (var job in _jobs.Values.Where(j => j.Owner == owner)) job.Cancel.Cancel(); }
    public void CancelAll() { foreach (var job in _jobs.Values) job.Cancel.Cancel(); }
    public async Task<Job> StartAsync(string owner, WebWork work, CancellationToken ct)
    {
        await _submitGate.WaitAsync(ct);
        try {
        foreach (var pair in _jobs.Where(p => DateTimeOffset.UtcNow - p.Value.Created > TimeSpan.FromHours(8)))
        { pair.Value.Cancel.Cancel(); _jobs.TryRemove(pair.Key, out _); }
        if (_jobs.Values.Count(j => j.Owner == owner && j.State is "queued" or "running") >= 1)
            throw new ArgumentException("Sul on juba arvutus käimas. Oota tulemust või katkesta see.");
        if (_jobs.Count >= 128) throw new ArgumentException("Serveri tööde loend on täis. Proovi hiljem uuesti.");
        var snapshot = await data.LoadAsync(ct); WebCalculation.Validate(work, snapshot);
        var job = new Job(owner, work, snapshot); _jobs[job.Id] = job;
        _ = RunAsync(job); return job;
        } finally { _submitGate.Release(); }
    }
    private async Task RunAsync(Job job)
    {
        bool entered = false;
        try
        {
            await ComputeGate.WaitAsync(job.Cancel.Token); entered = true;
            lock (job.Gate) { job.State = "running"; job.Message = "Arvutan paigutust"; }
            var timer = Stopwatch.StartNew();
            var solver = new PackingSolverNestingService(new NestingService());
            var progress = new DirectProgress(p => { lock (job.Gate) { job.Placed = p.PlacedCount; job.Message = "Paigutatud " + p.PlacedCount + " / " + p.RequiredCount + " tk"; } });
            var request = new NestRequest(job.Work.Parts, job.Work.Sheets.Select(s => (s.Width, s.Height, $"{s.Width:0} × {s.Height:0} mm")).ToArray(),
                new NestRules(job.Work.Gap, job.Work.Margin, true, job.Work.UseHoles,
                    TwinLine: job.Work.TwinLine && (job.Snapshot.Machines.FirstOrDefault(m => m.Id == job.Work.MachineId)?.TwinLine ?? false),
                    TwinLineBeamMm: job.Snapshot.Settings.TwinLineBeamMm,
                    // 2.7.32: samad reeglid mis töölaual (NestPage): ladumise suund, pikem külg piki lehte (peamise lehe suuna järgi).
                    LayingDirection: job.Work.DirectionValue, LongSideAlongSheet: job.Work.LongSideAlong,
                    SheetLongAxisX: job.Work.Sheets.Count == 0 || job.Work.Sheets[0].Width >= job.Work.Sheets[0].Height),
                job.Work.RotationStepDeg, job.Work.TimeLimitSeconds);
            var limits=PackingSolverNestingService.RuntimeLimits(job.Snapshot.Settings);
            request=request with { SolverMemoryLimitMb=limits.MemoryLimitMb, SolverPriority=limits.PriorityClass, SolverAffinityMask=limits.AffinityMask };
            var outcome = await solver.NestAsync(request, progress, job.Stop.Token, job.Cancel.Token);
            var result = WebCalculation.Calculate(job.Work, job.Snapshot, outcome.Sheets, timer.Elapsed.TotalSeconds);
            lock (job.Gate) { job.Sheets = outcome.Sheets; job.Result = result; job.State = "done"; job.Message = result.Complete ? "Paigutus valmis" : "Paigutus jäi osaliseks"; }
        }
        catch (OperationCanceledException) { lock (job.Gate) { job.State = "cancelled"; job.Message = "Arvutus katkestatud"; } }
        catch (Exception ex)
        { logger.LogError(ex, "Web nesting {JobId} failed", job.Id); lock (job.Gate) { job.State = "failed"; job.Message = ex is ArgumentException ? ex.Message : "Arvutus ebaõnnestus. Kontrolli peaarvuti serverilogi."; } }
        finally { if (entered) ComputeGate.Release(); }
    }
    private sealed class DirectProgress(Action<NestProgress> update) : IProgress<NestProgress>
    { public void Report(NestProgress value) => update(value); }
}
