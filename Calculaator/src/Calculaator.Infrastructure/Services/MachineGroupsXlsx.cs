using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using ClosedXML.Excel;
using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.Infrastructure.Services;

/// <summary>
/// Jüri „Masinagruppid.xlsx” (veerud Nimi | Nimetus1 | Nimetus2 | Id | Gruppi id): iga rida seob Monitori masina
/// TruTopsi masinaga (nimetus, laseriallikas, id) ja LTT grupiga. Import UUENDAB olemasolevaid masinaid (Masinad leht):
/// masin leitakse Nimi järgi (tõstutundetult) Monitori koodi, id, nime või nimest tuletatud koodi kaudu; LTT võimsus
/// tuleb laseriallika tekstist ("TruDisk 8000" → 8000 W, "TruFlow 5000" → 5000 W, "TruDisk 6000 (L68)" → 6000 W; mitmeti
/// mõistetav tekst = vigane rida). Ridu, millele masinat ei leitud, ei looda vaikselt – need on plaanis eraldi loendis.
/// </summary>
public static class MachineGroupsXlsx
{
    /// <summary>Üks andmerida failist; <paramref name="RowNumber"/> on Exceli rea number teate jaoks.</summary>
    public sealed record Row(int RowNumber, string Name, string Machine, string Laser, string MachineId, string Group);

    private static readonly string[] RequiredColumns = { "nimi", "nimetus1", "nimetus2", "id", "gruppiid" };

    /// <summary>Loeb read esimeselt lehelt, kus on päis Nimi/Nimetus1/Nimetus2/Id/Gruppi id (päist otsitakse 10 esimeselt realt,
    /// veerunimed tõstu- ja tühikutundetult). Tühja nimega read jäetakse vahele.</summary>
    public static List<Row> Read(string path)
    {
        using var wb = new XLWorkbook(path);
        foreach (var ws in wb.Worksheets)
        {
            int lastCol = ws.LastColumnUsed()?.ColumnNumber() ?? 0;
            int lastRow = ws.LastRowUsed()?.RowNumber() ?? 0;
            for (int headerRow = 1; headerRow <= Math.Min(10, lastRow); headerRow++)
            {
                var cols = new Dictionary<string, int>();
                for (int c = 1; c <= lastCol; c++)
                {
                    string key = Normalize(CellText(ws.Cell(headerRow, c)));
                    if (key is "grupiid" or "grupp" or "ltt" or "lttgrupp") key = "gruppiid"; // sama veerg teise kirjapildiga
                    if (key.Length > 0 && !cols.ContainsKey(key)) cols[key] = c;
                }
                if (!RequiredColumns.All(cols.ContainsKey)) continue;

                var rows = new List<Row>();
                for (int r = headerRow + 1; r <= lastRow; r++)
                {
                    string name = CellText(ws.Cell(r, cols["nimi"])).Trim();
                    if (name.Length == 0) continue;
                    rows.Add(new Row(r, name,
                        CellText(ws.Cell(r, cols["nimetus1"])).Trim(),
                        CellText(ws.Cell(r, cols["nimetus2"])).Trim(),
                        CellText(ws.Cell(r, cols["id"])).Trim(),
                        CellText(ws.Cell(r, cols["gruppiid"])).Trim()));
                }
                return rows;
            }
        }
        throw new InvalidDataException("Failis ei ole lehte päisega Nimi | Nimetus1 | Nimetus2 | Id | Gruppi id.");
    }

    public const int MinPowerW = 750;
    public const int MaxPowerW = 30000;

    /// <summary>Laseriallika nimi + võimsus: "TruDisk 8000", "TruFlow 5000", "TruDisk 6 kW"; masinapered (TruLaser 5030,
    /// TruMatic …) ei ole allikad ja nende numbrid ei loe.</summary>
    private static readonly Regex NamedPowerRx = new(
        @"\bTru(?!Laser|Matic|Punch|Bend|Print|Tool|Tops)[A-Za-z]+\s*[:\-]?\s*(\d+(?:[.,]\d+)?)\s*(kW|W)?(?!\w)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>Iseseisev arv (mitte tähe või teise arvu jätk: "(L68)" ja "v2" ei loe) valikulise ühikuga.</summary>
    private static readonly Regex BarePowerRx = new(
        @"(?<![\w.,])(\d+(?:[.,]\d+)?)\s*(kW|W)?(?!\w)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>Võimsus vattides laseriallika tekstist. Loeb laseriallika nimele järgneva arvu ("TruDisk 8000" → 8000,
    /// "TruFlow 5000" → 5000, "TruDisk 6000 (L68)" → 6000, "TruDisk 8000 v2" → 8000, "TruDisk 6 kW" → 6000); ilma nimeta
    /// ainsa arvu vahemikus 750–30 000 W või kilovattides ("6 kW" → 6000; arv alla 100 ilma ühikuta on kW). Sufiks ei loe
    /// kunagi. False, kui arvu ei ole või tekstis on mitu erinevat sobivat arvu (mitmeti mõistetav – ei arvata);
    /// <paramref name="error"/> ütleb põhjuse.</summary>
    public static bool TryParsePowerW(string? laserText, out int powerW, out string error)
    {
        powerW = 0;
        error = string.Empty;
        string text = (laserText ?? string.Empty).Trim();
        var named = PowerCandidates(NamedPowerRx.Matches(text));
        var candidates = named.Count > 0 ? named : PowerCandidates(BarePowerRx.Matches(text));
        if (candidates.Count == 1)
        {
            powerW = candidates[0];
            return true;
        }
        error = candidates.Count == 0
            ? $"laseriallikast „{text}” ei saa võimsust lugeda (oodatud nt „TruDisk 8000” või „6 kW”)"
            : $"laseriallikas „{text}” on mitmeti mõistetav ({string.Join(" või ", candidates.Select(w => $"{w} W"))}) – kirjuta võimsus laseri nime järele (nt „TruDisk {candidates[0]}”)";
        return false;
    }

    public static bool TryParsePowerW(string? laserText, out int powerW) => TryParsePowerW(laserText, out powerW, out _);

    /// <summary>Erinevad võimsused (W) regulaaravaldise vastetest: rühm 1 arv, rühm 2 ühik; vahemikust väljas jäetakse kõrvale.</summary>
    private static List<int> PowerCandidates(MatchCollection matches)
    {
        var list = new List<int>();
        foreach (Match m in matches)
            if (TryPowerValue(m.Groups[1].Value, m.Groups[2].Value, out int w) && !list.Contains(w))
                list.Add(w);
        return list;
    }

    private static bool TryPowerValue(string number, string unit, out int powerW)
    {
        powerW = 0;
        if (!double.TryParse(number.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) || v <= 0)
            return false;
        bool kilowatts = unit.Equals("kW", StringComparison.OrdinalIgnoreCase) || (unit.Length == 0 && v < 100);
        double w = kilowatts ? v * 1000 : v;
        if (w < MinPowerW || w > MaxPowerW) return false;
        powerW = (int)Math.Round(w);
        return true;
    }

    /// <summary>Plaan: iga rida kas leiab masina (muudatused loetletakse; ka „muutusteta”), jääb sobitamata või on vigane
    /// (võimsust ei saa lugeda, grupp tühi). Masinaid ei muudeta enne <see cref="Plan.Apply"/>.</summary>
    public static Plan Match(IReadOnlyList<Row> rows, IReadOnlyList<MachineConfig> machines)
    {
        var plan = new Plan();
        var taken = new Dictionary<MachineConfig, Row>();
        foreach (var row in rows)
        {
            var machine = Find(row.Name, machines);
            if (machine == null)
            {
                plan.Unmatched.Add(row);
                continue;
            }
            if (!TryParsePowerW(row.Laser, out int powerW, out string powerError))
            {
                plan.Invalid.Add((row, powerError));
                continue;
            }
            string group = row.Group.Trim().ToUpperInvariant();
            if (group.Length == 0)
            {
                plan.Invalid.Add((row, "Gruppi id on tühi"));
                continue;
            }
            if (taken.TryGetValue(machine, out var earlier))
                plan.Invalid.Add((row, $"masin {machine.Id} on juba rea {earlier.RowNumber} („{earlier.Name}”) oma"));
            else
            {
                taken[machine] = row;
                int.TryParse(row.MachineId, NumberStyles.Integer, CultureInfo.InvariantCulture, out int machineId);
                plan.Items.Add(new PlanItem(row, machine, group, powerW, row.Machine, row.Laser, machineId));
            }
        }
        return plan;
    }

    /// <summary>Masin nime järgi: Monitori kood (seadistatud või nimest), id, nimi või nimest tuletatud id – tõstutundetult,
    /// tühikute ja sidekriipsudeta ("Fiber1" → FIBER1 → fiiber; "Star12" → star12; "DISC1" → DISC1).</summary>
    public static MachineConfig? Find(string name, IReadOnlyList<MachineConfig> machines)
    {
        string key = MachineConfig.DefaultMonitorCode(name);
        if (key.Length == 0) return null;
        var exact = machines.FirstOrDefault(m => string.Equals(m.MonitorCodeOrDefault, key, StringComparison.OrdinalIgnoreCase))
            ?? machines.FirstOrDefault(m => string.Equals(MachineConfig.DefaultMonitorCode(m.Id), key, StringComparison.OrdinalIgnoreCase))
            ?? machines.FirstOrDefault(m => string.Equals(MachineConfig.DefaultMonitorCode(m.Name), key, StringComparison.OrdinalIgnoreCase));
        if (exact != null) return exact;
        // Vana kood ilma lõpunumbrita (DISC ↔ DISC1): sobib ainult siis, kui täpselt üks masin klapib – muidu jääb rida sobitamata.
        string loose = key.TrimEnd("0123456789".ToCharArray());
        if (loose.Length == 0 || loose == key) return null;
        var candidates = machines.Where(m => Loose(m.MonitorCodeOrDefault) == loose || Loose(MachineConfig.DefaultMonitorCode(m.Id)) == loose).Distinct().ToList();
        return candidates.Count == 1 ? candidates[0] : null;
    }

    private static string Loose(string code) => code.TrimEnd("0123456789".ToCharArray());

    public sealed class Plan
    {
        public List<PlanItem> Items { get; } = new();
        public List<Row> Unmatched { get; } = new();
        public List<(Row Row, string Reason)> Invalid { get; } = new();
        public int ChangedCount => Items.Count(i => i.Changed);

        /// <summary>Kirjutab uue seose masinatesse (LTT grupp ja võimsus, TruTopsi masin, laser, id). Tagastab muudetud masinate arvu.</summary>
        public int Apply()
        {
            int n = 0;
            foreach (var item in Items)
            {
                if (item.Changed) n++;
                var m = item.Machine;
                m.LttGroup = item.Group;
                m.LttPowerW = item.PowerW;
                m.TruTopsMachine = item.Machine1;
                m.TruTopsLaser = item.Laser;
                m.TruTopsMachineId = item.MachineId;
            }
            return n;
        }

        /// <summary>Kokkuvõte kinnitusdialoogi: muudatused rea kaupa, muutusteta read, sobitamata ja vigased read.</summary>
        public string Describe()
        {
            var lines = new List<string>();
            foreach (var i in Items)
                lines.Add(i.Changed ? $"• {i.Row.Name} → {i.Machine.Name} ({i.Machine.Id}): {i.Description}"
                                    : $"• {i.Row.Name} → {i.Machine.Name} ({i.Machine.Id}): muutusteta ({i.Group} {i.PowerW} W)");
            foreach (var r in Unmatched)
                lines.Add($"• {r.Name} (rida {r.RowNumber}): masinat ei leitud – ei looda");
            foreach (var (r, reason) in Invalid)
                lines.Add($"• {r.Name} (rida {r.RowNumber}): {reason}");
            return string.Join("\n", lines);
        }
    }

    public sealed record PlanItem(Row Row, MachineConfig Machine, string Group, int PowerW, string Machine1, string Laser, int MachineId)
    {
        public bool Changed =>
            !string.Equals(Machine.LttGroup, Group, StringComparison.OrdinalIgnoreCase) || Machine.LttPowerW != PowerW
            || Machine.TruTopsMachine != Machine1 || Machine.TruTopsLaser != Laser || Machine.TruTopsMachineId != MachineId;

        /// <summary>Nt "LTT TC41 6000 W → TC30 8000 W; TruTops: TruLaser 3060 (L66) …, TruDisk 8000, id 10053".</summary>
        public string Description
        {
            get
            {
                var parts = new List<string>();
                if (!string.Equals(Machine.LttGroup, Group, StringComparison.OrdinalIgnoreCase) || Machine.LttPowerW != PowerW)
                    parts.Add($"LTT {Label(Machine.LttGroup, Machine.LttPowerW)} → {Label(Group, PowerW)}");
                if (Machine.TruTopsMachine != Machine1 || Machine.TruTopsLaser != Laser || Machine.TruTopsMachineId != MachineId)
                    parts.Add($"TruTops: {Machine1}, {Laser}, id {MachineId}");
                return string.Join("; ", parts);
            }
        }

        private static string Label(string group, int powerW) => group.Length == 0 ? "seos puudub" : $"{group} {powerW} W";
    }

    private static string Normalize(string s)
        => new string(s.ToLowerInvariant().Where(c => !char.IsWhiteSpace(c) && c != '_' && c != '-').ToArray());

    private static string CellText(IXLCell cell)
    {
        if (cell.DataType == XLDataType.Number)
            return cell.GetDouble().ToString("0.############", CultureInfo.InvariantCulture);
        return cell.GetString();
    }
}
