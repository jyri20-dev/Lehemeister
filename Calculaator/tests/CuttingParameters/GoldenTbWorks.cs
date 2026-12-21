using System.Globalization;
using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Infrastructure.Persistence;
using FinestSteelCalculator.Infrastructure.Services;

namespace CuttingParameters;

/// <summary>
/// Lokaalne kuldtest 20 TB Works detailiga (AlMg3 2 mm, STAR12 = TC30 8 kW) TruTops Calculate'i aegade vastu. Käivitub ainult,
/// kui keskkonnamuutuja JYRI_LTT_GOLDEN_DIR osutab kausta, kus on <c>dxf\*.DXF</c> ja TruTopsi xlsx („Table p. 1”: STAR12 rida,
/// C = minutid G tüki kohta kokku, I = detaili nimi); päris LTT tabel <c>loikeparameetrid.rpt</c> samast kaustast, selle ülemkaustast
/// või muutujast JYRI_LTT_RPT; reeglistik <c>trutops_rules.json</c> samast kaustast või ConfigData-st (valikuline).
/// Andmed on TRUMPFi/FinEsti omad ja ei ole repos – CI-s jäetakse test vahele.
/// Kriteeriumid (analüüs A1/spetsifikatsioon ptk 2.8): mudel A (stop, a = 1,8) Σ mudel / Σ TruTops 0,99…1,01, |viga| mediaan ≤ 1,2 %,
/// max ≤ 13 %; mudel B (cycle, a = LTT rea kiirendus, tsükkel 0,09 s) |viga| mediaan ≤ 1,2 %; reeglistikuga klassid pindala järgi =
/// varureegel 5×t/15×t (0 erinevust) ja sama aeg.
/// </summary>
public static class GoldenTbWorks
{
    public static void Run(Action<bool, string> check)
    {
        string? dir = Environment.GetEnvironmentVariable("JYRI_LTT_GOLDEN_DIR");
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
        {
            Console.WriteLine("PASS: kuldtest 20 TB Works detailiga jäetakse vahele (JYRI_LTT_GOLDEN_DIR puudub)");
            return;
        }
        var ci = CultureInfo.InvariantCulture;
        string dxfDir = Path.Combine(dir, "dxf");
        string? rpt = new[] { Environment.GetEnvironmentVariable("JYRI_LTT_RPT") ?? "", Path.Combine(dir, "loikeparameetrid.rpt"), Path.Combine(dir, "..", "loikeparameetrid.rpt") }
            .FirstOrDefault(p => p.Length > 0 && File.Exists(p));
        string? xlsx = Directory.Exists(dir) ? Directory.GetFiles(dir, "*.xlsx").OrderByDescending(f => Path.GetFileName(f).Contains("Trutops", StringComparison.OrdinalIgnoreCase)).FirstOrDefault() : null;
        check(rpt != null && xlsx != null && Directory.Exists(dxfDir), $"kuld: sisendid olemas (rpt {rpt ?? "puudub"}, xlsx {xlsx ?? "puudub"}, {dxfDir})");
        if (rpt == null || xlsx == null || !Directory.Exists(dxfDir)) return;

        var table = CuttingParameterFile.ParseFile(rpt);
        var machine = new MachineConfig { Id = "star12", Name = "Star 12", LttGroup = "TC30", LttPowerW = 8000, LttEnabled = true };
        var mat = new MaterialConfig { Key = "al2", Group = "alumiinium", Mark = "AW5754 H22", ThicknessMm = 2, Density = 2.7 };
        var lookup = LttCutTimeModel.Lookup(table, machine, mat, 2, "");
        check(lookup.Usable, $"kuld: LTT rida leitud ({(lookup.Usable ? lookup.Match!.Description : lookup.Reason)})");
        if (!lookup.Usable) return;
        var match = lookup.Match!;

        // TruTopsi ajad xlsx-ist (otse XML-ist: stiilide viga takistab teeke): STAR12 read, C minutid / G tk → s tüki kohta.
        var truTops = ReadTruTopsSeconds(xlsx);
        var files = Directory.GetFiles(dxfDir, "*.DXF").OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
        check(files.Count >= 20 && truTops.Count >= 20, $"kuld: {files.Count} DXF-i, {truTops.Count} TruTopsi aega");

        TruTopsRules? rules = null;
        foreach (var candidate in new[] { Path.Combine(dir, SettingsRepository.TruTopsRulesFileName), Path.Combine(AppContext.BaseDirectory, "ConfigData", SettingsRepository.TruTopsRulesFileName) })
        {
            if (!File.Exists(candidate)) continue;
            rules = new SettingsRepository(Path.GetDirectoryName(candidate)!).LoadTruTopsRulesAsync().GetAwaiter().GetResult();
            if (rules != null) { Console.WriteLine($"kuld: reeglistik {candidate}: {rules.RuleCount} reeglit"); break; }
        }
        var rule = rules?.Select(match.RowLo.Id, machine.LttOptionPcs);
        if (rules != null) check(rule != null && rules.LttNameMatches(match.RowLo.Id, match.RowLo.Name), $"kuld: LTT real {match.RowLo.Id} on reeglistik ({rule?.Label ?? "puudub"}) ja rea nimi vastab failile");

        var optA = LttTimeOptions.Default;
        var optB = LttTimeOptions.Default with { CornerModel = LttCornerModels.Cycle, CornerCycleS = 0.09 };
        var optRule = LttTimeOptions.Default with { Rule = rule };
        double sumT = 0, sumA = 0, sumB = 0, sumR = 0;
        var errA = new List<double>(); var errB = new List<double>();
        int classDiff = 0, contours = 0;
        Console.WriteLine("detail           TruTops   A stop   B cycle   viga A   viga B  klassid");
        foreach (var f in files)
        {
            string name = Path.GetFileNameWithoutExtension(f);
            if (!truTops.TryGetValue(name, out double tt)) { Console.WriteLine($"{name,-16} TruTopsi aeg puudub xlsx-is"); continue; }
            var part = DxfImportService.Parse(f).Part;
            var a = LttCutTimeModel.PartTime(match, part.Contours, 2, optA);
            var b = LttCutTimeModel.PartTime(match, part.Contours, 2, optB);
            var r = LttCutTimeModel.PartTime(match, part.Contours, 2, optRule);
            foreach (var c in part.Contours)
            {
                contours++;
                if (LttCutTimeModel.Classify(c, rule, 2, optA.KkFactor, optA.MkFactor) != LttCutTimeModel.Classify(c, 2, optA.KkFactor, optA.MkFactor)) classDiff++;
            }
            sumT += tt; sumA += a.TotalS; sumB += b.TotalS; sumR += r.TotalS;
            double ea = (a.TotalS - tt) / tt * 100, eb = (b.TotalS - tt) / tt * 100;
            errA.Add(Math.Abs(ea)); errB.Add(Math.Abs(eb));
            Console.WriteLine($"{name,-16} {tt,7:0.00} {a.TotalS,8:0.00} {b.TotalS,9:0.00} {ea,8:+0.0;-0.0} {eb,8:+0.0;-0.0}  {a.ClassSummary}");
        }
        double Median(List<double> v) { var s = v.OrderBy(x => x).ToList(); return s.Count == 0 ? double.NaN : s.Count % 2 == 1 ? s[s.Count / 2] : (s[s.Count / 2 - 1] + s[s.Count / 2]) / 2; }
        double ratioA = sumA / sumT, ratioB = sumB / sumT;
        Console.WriteLine($"Σ TruTops {sumT:0.0} s, mudel A {sumA:0.0} s ({ratioA:0.000}), mudel B {sumB:0.0} s ({ratioB:0.000}); |viga| mediaan A {Median(errA):0.00} % B {Median(errB):0.00} %, max A {errA.Max():0.0} % B {errB.Max():0.0} %");
        check(errA.Count >= 20, $"kuld: {errA.Count} detaili võrreldud");
        check(ratioA is >= 0.99 and <= 1.01, $"kuld A (stop, a 1,8): Σ mudel / Σ TruTops = {ratioA.ToString("0.000", ci)} ∈ 0,99…1,01");
        check(Median(errA) <= 1.2, $"kuld A: |viga| mediaan {Median(errA).ToString("0.00", ci)} % ≤ 1,2 %");
        check(errA.Max() <= 13, $"kuld A: |viga| max {errA.Max().ToString("0.0", ci)} % ≤ 13 %");
        check(Median(errB) <= 1.2, $"kuld B (cycle, a = LTT rida {match.RowLo.AccelMs2}/{match.RowLo.AccelRedMs2} m/s², tsükkel 0,09 s): |viga| mediaan {Median(errB).ToString("0.00", ci)} % ≤ 1,2 %");
        if (rule != null)
            check(classDiff == 0 && Math.Abs(sumR - sumA) < 1e-6, $"kuld: reeglistiku {rule.Label} pindalaklassid = varureegel 5×t/15×t ({contours} kontuuri, {classDiff} erinevat), Σ aeg sama ({sumR:0.000} s)");
        else
            Console.WriteLine("PASS: kuld: reeglistikufail puudub, klasside võrdlus jäetakse vahele");
    }

    /// <summary>„Table p. 1”: read, kus veerg B sisaldab STAR12 ja I on detaili nimi: C (min, komaga) × 60 / G (tk) = s tüki kohta.</summary>
    private static Dictionary<string, double> ReadTruTopsSeconds(string xlsx)
    {
        var result = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        using var zip = ZipFile.OpenRead(xlsx);
        XNamespace m = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var shared = new List<string>();
        var ss = zip.GetEntry("xl/sharedStrings.xml");
        if (ss != null)
        {
            using var s = ss.Open();
            shared = XDocument.Load(s).Root!.Elements(m + "si").Select(si => string.Concat(si.Descendants(m + "t").Select(t => t.Value))).ToList();
        }
        var sheet = zip.GetEntry("xl/worksheets/sheet1.xml") ?? throw new InvalidDataException("xlsx: sheet1 puudub");
        using var st = sheet.Open();
        var doc = XDocument.Load(st);
        foreach (var row in doc.Descendants(m + "row"))
        {
            var cells = new Dictionary<string, string>();
            foreach (var c in row.Elements(m + "c"))
            {
                var v = c.Element(m + "v");
                if (v == null) continue;
                string col = Regex.Match(c.Attribute("r")?.Value ?? "", "^[A-Z]+").Value;
                cells[col] = c.Attribute("t")?.Value == "s" ? shared[int.Parse(v.Value, CultureInfo.InvariantCulture)] : v.Value;
            }
            if (!cells.TryGetValue("B", out var b) || !b.Contains("STAR12") || !cells.TryGetValue("I", out var name) || !cells.TryGetValue("C", out var cMin) || !cells.TryGetValue("G", out var qty))
                continue;
            double minutes = double.Parse(cMin.Replace(',', '.'), CultureInfo.InvariantCulture);
            double pieces = double.Parse(qty.Replace(',', '.'), CultureInfo.InvariantCulture);
            if (pieces > 0) result[name.Trim()] = minutes * 60 / pieces;
        }
        return result;
    }
}
