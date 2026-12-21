using System.Globalization;
using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Infrastructure.Persistence;

namespace FinestSteelCalculator.Infrastructure.Services;

/// <summary>
/// BySofti PAR-vahemälu import (2.7.16, spetsifikatsioon ptk 8.2): loeb masina PAR-kausta (*.PAR = UTF-8 XML
/// <c>&lt;ParameterValues&gt;&lt;Parameter Name Idx Val/&gt;</c>, Idx 0–7 = tehnoloogiakomplekt S0…S7) ja lõikereeglistikud
/// (ByFiber_N2.box, ByFiber_O2.box = gzip + XML). AINULT LUGEMINE: allikakaustu (NAS) ei muudeta.
/// Failinimi: <c>&lt;Masin&gt;_&lt;Pea&gt;_&lt;Võimsus&gt;_&lt;materjal&gt;_&lt;paksus&gt;[_&lt;fookus&gt;]_&lt;gaas&gt;[_variant].PAR</c>
/// (FIBER1 failides on paksuse ja gaasi vahel fookuse väli 200). Kaustast võetakse enim esinev masin × pea × võimsus.
/// Variandi eelistus alus → _Quality → _Speed; _Plastic Foil, _BEAMSH, _Strenx700 ja tundmatud variandid jäetakse vahele.
/// Iga Idx kohta Speed (mm/min) ja torge = Σ Pierce1Time…Pierce6Time (s).
/// KOMPILEERIMISE PIIRANG: fail on lingitud tests\CutTime.Calibration-isse (importija testid) – see tohib sõltuda ainult
/// Calculaator.Core-ist, BCL-ist ja ConfigFileExchange-ist (samuti lingitud). Muu Infrastructure'i sõltuvus murrab selle testiprojekti.
/// </summary>
public static class BySoftParImporter
{
    /// <summary>BySofti materjalikood → kalibreerimisperekond (sama mis cut_time_calibration.json bysoft_material_map). Järjekord
    /// on eelistus, kui kaks koodi annavad sama perekonna × gaasi × paksuse (nt tsingitud DX51D enne DC01+ZE).</summary>
    public static readonly IReadOnlyList<(string Code, string Family)> MaterialFamilies = new[]
    {
        ("DD11", "must_teras"), ("DC01", "must_teras"), ("RuukkiLaser250C", "must_teras"), ("S235JR", "must_teras"),
        ("1.4301", "roostevaba"),
        ("AW5754", "alumiinium"), ("AW5083", "alumiinium"), ("AW6082", "alumiinium"),
        ("DX51D", "tsingitud"), ("DC01+ZE", "tsingitud"),
        ("CuZn37", "messing"), ("CuZn39", "messing"),
        ("OF-Cu", "vask"),
    };

    /// <summary>Variandid, mis jäetakse teadlikult vahele (kile, kiirekuju, eriteras).</summary>
    public static readonly IReadOnlyList<string> SkippedVariants = new[] { "Plastic Foil", "BEAMSH", "Strenx700" };

    /// <summary>Kasutatavad variandid eelistuse järjekorras ("" = alus).</summary>
    public static readonly IReadOnlyList<string> VariantPreference = new[] { "", "Quality", "Speed" };

    private static readonly Regex NamePattern = new(
        @"^(?<machine>[^_]+)_(?<head>[^_]+)_(?<power>\d+)_(?<mat>[^_]+)_(?<t>\d+(?:[.,]\d+)?)(?:_(?<focus>\d+))?_(?<gas>N2|O2|AIR)(?:_(?<variant>.+))?$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex RuleSetPattern = new(@"^ByFiber_(?<gas>N2|O2|AIR)\.box$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>PAR-faili nime osad.</summary>
    public sealed record ParFileName(string FileName, string Machine, string Head, int PowerW, string MaterialCode, double ThicknessMm,
        string Gas, string Variant)
    {
        public string Prefix => $"{Machine}_{Head}_{PowerW.ToString(CultureInfo.InvariantCulture)}";
    }

    /// <summary>Failinime tõlgendus; null + põhjus, kui nimi ei vasta mustrile.</summary>
    public static ParFileName? ParseFileName(string fileName, out string error)
    {
        error = string.Empty;
        string name = Path.GetFileName(fileName);
        if (!name.EndsWith(".par", StringComparison.OrdinalIgnoreCase)) { error = "ei ole .PAR fail"; return null; }
        var m = NamePattern.Match(name[..^4]);
        if (!m.Success) { error = "nimi ei vasta mustrile <masin>_<pea>_<võimsus>_<materjal>_<paksus>_<gaas>[_variant]"; return null; }
        if (!double.TryParse(m.Groups["t"].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var t) || !(t > 0))
        { error = "paksus loetamatu"; return null; }
        return new ParFileName(name, m.Groups["machine"].Value, m.Groups["head"].Value,
            int.Parse(m.Groups["power"].Value, CultureInfo.InvariantCulture), m.Groups["mat"].Value, t,
            m.Groups["gas"].Value.ToUpperInvariant(), m.Groups["variant"].Success ? m.Groups["variant"].Value : string.Empty);
    }

    /// <summary>Materjalikoodi perekond (tõstutundetu); tühi = tundmatu.</summary>
    public static string FamilyOf(string materialCode)
        => MaterialFamilies.FirstOrDefault(x => string.Equals(x.Code, materialCode.Trim(), StringComparison.OrdinalIgnoreCase)).Family ?? string.Empty;

    private static int MaterialRank(string code)
    {
        for (int i = 0; i < MaterialFamilies.Count; i++)
            if (string.Equals(MaterialFamilies[i].Code, code, StringComparison.OrdinalIgnoreCase)) return i;
        return int.MaxValue;
    }

    /// <summary>Variandi järjekoht eelistuses (0 = alus); -1 = vahelejäetav; -2 = tundmatu variant.</summary>
    public static int VariantRank(string variant, out string normalized)
    {
        normalized = variant.Trim();
        for (int i = 0; i < VariantPreference.Count; i++)
            if (string.Equals(VariantPreference[i], normalized, StringComparison.OrdinalIgnoreCase)) { normalized = VariantPreference[i]; return i; }
        foreach (var s in SkippedVariants)
            if (string.Equals(s, normalized, StringComparison.OrdinalIgnoreCase)) return -1;
        return -2;
    }

    /// <summary>
    /// Masina PAR-read ja reeglistik. Viskab DirectoryNotFoundException, kui PAR-kausta pole; puuduv reeglistiku kaust on
    /// hoiatus (siis kasutavad kõik augud S0-d).
    /// </summary>
    public static (BySoftParTable Table, BySoftParImportReport Report) Import(string machineId, string parFolder, string ruleFolder)
    {
        machineId = (machineId ?? string.Empty).Trim();
        if (machineId.Length == 0) throw new ArgumentException("Masina id puudub", nameof(machineId));
        if (!Directory.Exists(parFolder)) throw new DirectoryNotFoundException($"PAR-kausta ei leitud: {parFolder}");
        var report = new BySoftParImportReport { MachineId = machineId, ParFolder = parFolder, RuleFolder = ruleFolder ?? string.Empty };

        // 1. Failinimed
        var candidates = new List<ParFileName>();
        foreach (var path in Directory.EnumerateFiles(parFolder).Where(p => p.EndsWith(".par", StringComparison.OrdinalIgnoreCase))
                     .OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
        {
            report.ParFilesFound++;
            var name = ParseFileName(path, out var error);
            if (name == null) { report.Skip(Path.GetFileName(path), error); continue; }
            candidates.Add(name);
        }
        // 2. Kausta masin × pea × võimsus (enim faile); teised (nt FIBER1 kaustas L605 pea failid) jäetakse vahele.
        string prefix = candidates.GroupBy(c => c.Prefix, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).Select(g => g.Key).FirstOrDefault() ?? string.Empty;
        report.Prefix = prefix;
        var chosen = new Dictionary<(string Family, string Gas, double T), (ParFileName File, int MatRank, int VarRank, string Variant)>();
        foreach (var c in candidates)
        {
            if (!string.Equals(c.Prefix, prefix, StringComparison.OrdinalIgnoreCase)) { report.Skip(c.FileName, $"teine masin/pea/võimsus ({c.Prefix}, kaustas {prefix})"); continue; }
            string family = FamilyOf(c.MaterialCode);
            if (family.Length == 0) { report.Skip(c.FileName, $"tundmatu materjalikood {c.MaterialCode}"); continue; }
            int vr = VariantRank(c.Variant, out var variant);
            if (vr == -1) { report.Skip(c.FileName, $"variant _{c.Variant} jäetakse vahele"); continue; }
            if (vr == -2) { report.Skip(c.FileName, $"tundmatu variant _{c.Variant}"); continue; }
            var key = (family, c.Gas, Math.Round(c.ThicknessMm, 3));
            int mr = MaterialRank(c.MaterialCode);
            if (chosen.TryGetValue(key, out var cur))
            {
                bool better = mr < cur.MatRank || (mr == cur.MatRank && vr < cur.VarRank);
                var loser = better ? cur.File : c;
                report.Skip(loser.FileName, $"sama kiht {family} {c.Gas} {F(c.ThicknessMm)} mm: eelistatud {(better ? c : cur.File).FileName}");
                if (!better) continue;
            }
            chosen[key] = (c, mr, vr, variant);
        }
        // 3. PAR XML → read
        var table = new BySoftParTable { Generated = DateTime.Now.ToString("s", CultureInfo.InvariantCulture) };
        foreach (var ((family, gas, t), (file, _, _, variant)) in chosen.OrderBy(k => k.Key.Family, StringComparer.Ordinal)
                     .ThenBy(k => k.Key.Gas, StringComparer.Ordinal).ThenBy(k => k.Key.T))
        {
            List<(int Set, double Speed, double Pierce)> sets;
            try { sets = ReadPar(Path.Combine(parFolder, file.FileName)); }
            catch (Exception ex) when (ex is XmlException or IOException or UnauthorizedAccessException)
            {
                report.Skip(file.FileName, "PAR XML loetamatu: " + ex.Message);
                continue;
            }
            if (!sets.Any(s => s.Set == 0 && s.Speed > 0)) { report.Skip(file.FileName, "S0 kiirus puudub"); continue; }
            foreach (var (set, speed, pierce) in sets)
                table.Rows.Add(new BySoftParRow
                {
                    MachineId = machineId, Family = family, Gas = gas, ThicknessMm = t, Set = set, SpeedMmMin = speed, PierceS = pierce,
                    File = file.FileName, MaterialCode = file.MaterialCode, Variant = variant,
                });
            report.FilesUsed++;
        }
        // 4. Reeglistikud
        var ruleSets = new List<string>();
        if (!string.IsNullOrWhiteSpace(ruleFolder) && Directory.Exists(ruleFolder))
        {
            foreach (var path in Directory.EnumerateFiles(ruleFolder).OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
            {
                var m = RuleSetPattern.Match(Path.GetFileName(path));
                if (!m.Success) continue;
                try
                {
                    var rules = ReadRuleSet(path, machineId, m.Groups["gas"].Value.ToUpperInvariant());
                    table.Rules.AddRange(rules);
                    ruleSets.Add(Path.GetFileNameWithoutExtension(path));
                }
                catch (Exception ex) when (ex is XmlException or IOException or InvalidDataException or UnauthorizedAccessException)
                {
                    report.Warnings.Add($"{Path.GetFileName(path)} loetamatu: {ex.Message}");
                }
            }
            if (ruleSets.Count == 0) report.Warnings.Add($"reeglistiku kaustas pole ByFiber_N2.box / ByFiber_O2.box faile: {ruleFolder}");
        }
        else
            report.Warnings.Add("reeglistiku kaust puudub – kõik augud arvutatakse komplektiga S0");
        report.RuleSets.AddRange(ruleSets);
        report.RuleCount = table.Rules.Count;
        report.RowCount = table.Rows.Count;
        table.Rows.Sort(BySoftParRow.Compare);
        table.Rules.Sort(BySoftRuleRow.Compare);
        table.Sources.Add(new BySoftParSource
        {
            MachineId = machineId, ParFolder = parFolder, RuleFolder = ruleFolder ?? string.Empty, Prefix = prefix, Imported = table.Generated,
            FilesUsed = report.FilesUsed, FilesSkipped = report.Skipped.Count, RuleSets = ruleSets,
        });
        table.Fingerprint = table.ComputeFingerprint();
        return (table, report);
    }

    /// <summary>PAR-fail → komplektid (Idx 0…7): Speed mm/min ja Σ Pierce1Time…Pierce6Time s. Ainult ühe väärtusega parameeter
    /// on faili üldparameeter (kehtib kõigile komplektidele).</summary>
    public static List<(int Set, double Speed, double Pierce)> ReadPar(string path) => ReadParXml(File.ReadAllText(path));

    public static List<(int Set, double Speed, double Pierce)> ReadParXml(string xml)
    {
        var doc = XDocument.Parse(xml);
        var values = new Dictionary<string, Dictionary<int, double>>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in doc.Descendants().Where(e => e.Name.LocalName == "Parameter"))
        {
            string? name = (string?)p.Attribute("Name");
            if (string.IsNullOrEmpty(name)) continue;
            int idx = int.TryParse((string?)p.Attribute("Idx"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) ? i : 0;
            if (!double.TryParse(((string?)p.Attribute("Val") ?? string.Empty).Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v)
                || !double.IsFinite(v))
                continue;
            if (!values.TryGetValue(name, out var byIdx)) values[name] = byIdx = new Dictionary<int, double>();
            byIdx[idx] = v;
        }
        double? Value(string name, int set)
        {
            if (!values.TryGetValue(name, out var byIdx)) return null;
            if (byIdx.TryGetValue(set, out var v) && byIdx.Count > 1) return v;
            return byIdx.Count == 1 ? byIdx.Values.First() : null;
        }
        var result = new List<(int, double, double)>();
        if (!values.TryGetValue("Speed", out var speeds)) return result;
        foreach (var set in speeds.Keys.Where(s => s is >= 0 and <= 7).OrderBy(s => s))
        {
            double speed = speeds[set];
            double pierce = 0;
            for (int k = 1; k <= 6; k++)
                if (Value($"Pierce{k}Time", set) is { } pt && pt > 0) pierce += pt;
            result.Add((set, speed > 0 ? speed : 0, Math.Round(pierce, 6)));
        }
        return result;
    }

    /// <summary>Reeglistik (.box = gzip + XML; ka lahtipakitud XML): CuttingRuleThickness → ContourCuttingRule.</summary>
    public static List<BySoftRuleRow> ReadRuleSet(string path, string machineId, string gas)
    {
        byte[] bytes = File.ReadAllBytes(path);
        string xml;
        if (bytes.Length > 2 && bytes[0] == 0x1F && bytes[1] == 0x8B)
        {
            using var gz = new GZipStream(new MemoryStream(bytes), CompressionMode.Decompress);
            using var reader = new StreamReader(gz, System.Text.Encoding.UTF8);
            xml = reader.ReadToEnd();
        }
        else
            xml = System.Text.Encoding.UTF8.GetString(bytes);
        return ReadRuleSetXml(xml, machineId, gas, Path.GetFileNameWithoutExtension(path));
    }

    public static List<BySoftRuleRow> ReadRuleSetXml(string xml, string machineId, string gas, string ruleSetName)
    {
        var doc = XDocument.Parse(xml);
        var rows = new List<BySoftRuleRow>();
        foreach (var th in doc.Descendants().Where(e => e.Name.LocalName == "CuttingRuleThickness"))
        {
            if (!TryNum((string?)th.Attribute("Thickness"), out var t)) continue;
            foreach (var r in th.Descendants().Where(e => e.Name.LocalName == "ContourCuttingRule"))
            {
                double from = TryNum((string?)r.Attribute("FromDiameter"), out var f) ? f : 0;
                double? to = TryNum((string?)r.Attribute("ToDiameter"), out var tt) ? tt : null;
                string mode = (string?)r.Attribute("OperationModeL") ?? string.Empty;
                var mm = Regex.Match(mode, @"(\d+)\s*$");
                int opMode = mm.Success ? int.Parse(mm.Groups[1].Value, CultureInfo.InvariantCulture) : 1;
                rows.Add(new BySoftRuleRow
                {
                    MachineId = machineId, Gas = gas, ThicknessMm = t, FromMm = from, ToMm = to, OpMode = opMode,
                    Set = BySoftRuleRow.OpModeToSet(opMode), RuleSet = ruleSetName,
                });
            }
        }
        return rows;
    }

    // ── Vahemälu fail ────────────────────────────────────────────────────────
    /// <summary>Olemasolev vahemälu (null, kui faili pole). Vigane fail viskab (tööriist ei kirjuta seda vaikselt üle).</summary>
    public static BySoftParTable? Load(string path) => File.Exists(path) ? BySoftParJson.Parse(File.ReadAllText(path)) : null;

    /// <summary>Kirjutab vahemälu atomaarselt; olemasolev fail jääb varukoopiaks &lt;fail&gt;.backup_&lt;aeg&gt;. Tagastab varukoopia tee.</summary>
    public static string Save(BySoftParTable table, string path)
    {
        table.Fingerprint = table.ComputeFingerprint();
        return ConfigFileExchange.ReplaceFile(path, BySoftParJson.Serialize(table));
    }

    private static bool TryNum(string? s, out double v)
        => double.TryParse((s ?? string.Empty).Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out v) && double.IsFinite(v);

    private static string F(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);
}

/// <summary>PAR-impordi aruanne (tööriist trükib, Seadete nupp näitab).</summary>
public sealed class BySoftParImportReport
{
    public string MachineId { get; set; } = string.Empty;
    public string ParFolder { get; set; } = string.Empty;
    public string RuleFolder { get; set; } = string.Empty;
    public string Prefix { get; set; } = string.Empty;
    public int ParFilesFound { get; set; }
    public int FilesUsed { get; set; }
    public int RowCount { get; set; }
    public int RuleCount { get; set; }
    public List<string> RuleSets { get; } = new();
    public List<(string File, string Reason)> Skipped { get; } = new();
    public List<string> Warnings { get; } = new();

    public void Skip(string file, string reason) => Skipped.Add((file, reason));

    public string Summary()
        => $"{MachineId}: {ParFilesFound} PAR-faili, kasutatud {FilesUsed} ({Prefix}), vahele jäetud {Skipped.Count}; {RowCount} rida; "
           + $"reeglistik {string.Join(", ", RuleSets)} ({RuleCount} reeglit)" + (Warnings.Count > 0 ? "; hoiatused: " + string.Join("; ", Warnings) : "");
}
