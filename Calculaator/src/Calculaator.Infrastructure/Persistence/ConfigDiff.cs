using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace FinestSteelCalculator.Infrastructure.Persistence;

/// <summary>Faili olek impordi eelvaates.</summary>
public enum ConfigFileState { New, Changed, Same }

/// <summary>Ühe väärtuse muutus.</summary>
public enum ConfigChangeKind { Added, Removed, Changed, Info }

/// <param name="Path">võti punktinimega (<c>ltt_boost.corner_accel</c>, <c>sheet_classes[0].min</c>)</param>
/// <param name="Important">punasega (nt Monitori koodi muutus)</param>
public sealed record ConfigDiffItem(string Path, ConfigChangeKind Kind, string? OldValue, string? NewValue, bool Important = false)
{
    /// <summary>„võti: vana → uus”.</summary>
    public string Text => Kind switch
    {
        ConfigChangeKind.Added => $"{Path}: + {NewValue}",
        ConfigChangeKind.Removed => $"{Path}: − {OldValue} (eemaldub)",
        ConfigChangeKind.Info => NewValue is { Length: > 0 } ? $"{Path}: {NewValue}" : Path,
        _ => $"{Path}: {OldValue} → {NewValue}",
    };

    public override string ToString() => Text;
}

/// <summary>Muutuste rühm (masin, human_factor sektsioon, materjalide lisandumine …).</summary>
public sealed class ConfigDiffGroup
{
    public string Title { get; init; } = string.Empty;
    public List<ConfigDiffItem> Items { get; } = new();
    public bool Important { get; set; }
    public override string ToString() => Title;
}

/// <summary>Ühe faili võrdlus (<see cref="ConfigDiff.Compare"/>).</summary>
public sealed class ConfigFileDiff
{
    public string FileName { get; init; } = string.Empty;
    public ConfigFileState State { get; init; }
    /// <summary>Üherealine kokkuvõte eelvaate loendisse.</summary>
    public string Summary { get; set; } = string.Empty;
    public List<ConfigDiffGroup> Groups { get; } = new();
    /// <summary>machines.json: mõne masina Monitori kood muutub (märgitakse punasega).</summary>
    public bool MonitorCodeChanged { get; set; }
    public long OldBytes { get; init; }
    public long NewBytes { get; init; }
    public int ChangeCount => Groups.Sum(g => g.Items.Count(i => i.Kind != ConfigChangeKind.Info));
    public override string ToString() => $"{FileName}: {Summary}";
}

/// <summary>
/// Seadete paketi ja kaustaimpordi eelvaate võrdlus (spetsifikatsioon ptk 4.3): settings võtmete kaupa <c>vana → uus</c>;
/// machines masina ja välja kaupa (pesastatud võtmed punktinimega, Monitori koodi muutus eraldi lipuga); human_factor
/// sektsioonide kaupa; LTT/reeglistiku/PAR-tabelite puhul ridade arv ja sõrmejälg; materials lisandub / kaob / hind muutub;
/// muud failid baitide kaupa sama/erinev. Saladuste väärtusi ei näidata.
/// </summary>
public static class ConfigDiff
{
    /// <summary>Rühma kohta näidatakse kuni nii mitu rida (ülejäänud: „… ja veel N”).</summary>
    public const int MaxItemsPerGroup = 200;

    /// <summary>Saladuse võti: <c>/password|secret|token|api_key/i</c> ja <c>monitor_api_username</c>.</summary>
    public static readonly Regex SecretKeyPattern = new("password|secret|token|api_key", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static bool IsSecretKey(string key)
        => SecretKeyPattern.IsMatch(key) || string.Equals(key, "monitor_api_username", StringComparison.OrdinalIgnoreCase);

    /// <summary>Tehnoloogiatabelid (proprietaarne): võrreldakse ridade arvu ja sõrmejälge.</summary>
    public static readonly IReadOnlyList<string> TableFiles = new[] { "cutting_parameters.json", "trutops_rules.json", "ltt_lst.json", "bysoft_par.json" };

    /// <summary>SHA-256 esimesed 12 hex-märki.</summary>
    public static string Fingerprint(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes))[..12].ToLowerInvariant();

    public static ConfigFileDiff Compare(string fileName, byte[]? oldBytes, byte[] newBytes)
    {
        var state = oldBytes == null ? ConfigFileState.New
            : oldBytes.AsSpan().SequenceEqual(newBytes) ? ConfigFileState.Same : ConfigFileState.Changed;
        var diff = new ConfigFileDiff { FileName = fileName, State = state, OldBytes = oldBytes?.LongLength ?? 0, NewBytes = newBytes.LongLength };
        if (state == ConfigFileState.Same)
        {
            diff.Summary = "sama";
            return diff;
        }
        JsonNode? oldNode = null, newNode;
        try
        {
            newNode = ConfigJson.Parse(newBytes);
            if (oldBytes != null) oldNode = ConfigJson.Parse(oldBytes);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            diff.Summary = state == ConfigFileState.New ? $"uus fail ({newBytes.LongLength} baiti)" : $"erinev ({diff.OldBytes} → {diff.NewBytes} baiti; JSON-i ei saanud võrrelda)";
            return diff;
        }
        string name = fileName.ToLowerInvariant();
        try
        {
            if (TableFiles.Contains(name)) CompareTable(diff, oldNode, newNode, oldBytes, newBytes);
            else if (state == ConfigFileState.New) diff.Summary = NewFileSummary(name, newNode, newBytes);
            else switch (name)
            {
                case "settings.json": CompareFlat(diff, oldNode, newNode, "Seaded"); break;
                case "machines.json": CompareMachines(diff, oldNode, newNode); break;
                case "human_factor.json": CompareSections(diff, oldNode, newNode); break;
                case "materials.json": CompareMaterials(diff, oldNode, newNode); break;
                case "cut_time_calibration.json": CompareCalibration(diff, oldNode, newNode); break;
                default: diff.Summary = $"erinev ({diff.OldBytes} → {diff.NewBytes} baiti)"; break;
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or FormatException or JsonException)
        {
            diff.Groups.Clear();
            diff.Summary = $"erinev ({diff.OldBytes} → {diff.NewBytes} baiti)";
        }
        if (diff.Summary.Length == 0) diff.Summary = diff.ChangeCount == 0 ? "sama sisu (erinev vorming)" : $"{diff.ChangeCount} muudatust";
        return diff;
    }

    /// <summary>Kahe JSON-sõlme võrdlus lehtede kaupa (objekt → punktinimi, objektide massiiv → <c>[i]</c>, skalaaride
    /// massiiv → üks väärtus). Arvud võrreldakse väärtusena (100 = 100.0).</summary>
    public static List<ConfigDiffItem> CompareNodes(JsonNode? oldNode, JsonNode? newNode, string prefix = "")
    {
        var a = new Dictionary<string, string>(StringComparer.Ordinal);
        var b = new Dictionary<string, string>(StringComparer.Ordinal);
        var order = new List<string>();
        Flatten(oldNode, prefix, a, order);
        Flatten(newNode, prefix, b, order);
        var items = new List<ConfigDiffItem>();
        foreach (var path in order.Distinct())
        {
            bool inA = a.TryGetValue(path, out var va), inB = b.TryGetValue(path, out var vb);
            bool secret = path.Split('.', '[').Any(IsSecretKey);
            string? Mask(string? v) => secret && v != null ? "•••" : v;
            if (inA && inB)
            {
                if (va != vb) items.Add(new ConfigDiffItem(path, ConfigChangeKind.Changed, Mask(va), Mask(vb)));
            }
            else if (inB) items.Add(new ConfigDiffItem(path, ConfigChangeKind.Added, null, Mask(vb)));
            else if (inA) items.Add(new ConfigDiffItem(path, ConfigChangeKind.Removed, Mask(va), null));
        }
        return items;
    }

    private static void Flatten(JsonNode? node, string prefix, Dictionary<string, string> output, List<string> order)
    {
        void Put(string path, string value)
        {
            string key = path.Length == 0 ? "(juur)" : path;
            if (!output.ContainsKey(key)) order.Add(key);
            output[key] = value;
        }
        switch (node)
        {
            case JsonObject o when o.Count > 0:
                foreach (var (key, value) in o) Flatten(value, prefix.Length == 0 ? key : prefix + "." + key, output, order);
                break;
            case JsonObject:
                Put(prefix, "{}");
                break;
            case JsonArray arr when arr.Any(e => e is JsonObject or JsonArray):
                for (int i = 0; i < arr.Count; i++) Flatten(arr[i], $"{prefix}[{i}]", output, order);
                break;
            default:
                Put(prefix, ValueText(node));
                break;
        }
    }

    /// <summary>Väärtus loetava tekstina: arv invariantse väärtusena (100.0 → 100), tekst dekodeeritult jutumärkides (sama
    /// väärtus erineva JSON-põgenemisega – <c>"OÜ"</c> vs <c>"OÜ"</c> – on sama tekst), massiiv kompaktselt.</summary>
    public static string ValueText(JsonNode? node)
    {
        if (node == null) return "null";
        if (node is JsonValue v)
        {
            if (v.TryGetValue<JsonElement>(out var el))
                return el.ValueKind switch
                {
                    JsonValueKind.Number when el.TryGetDouble(out var d) => d.ToString(CultureInfo.InvariantCulture),
                    JsonValueKind.String => QuoteString(el.GetString()),
                    _ => el.GetRawText(),
                };
            if (v.TryGetValue<double>(out var dd)) return dd.ToString(CultureInfo.InvariantCulture);
            if (v.TryGetValue<string>(out var s)) return QuoteString(s);
        }
        string text = node.ToJsonString(ConfigJson.CompactOptions);
        return text.Length > 120 ? text[..117] + "…" : text;
    }

    /// <summary>Tekst ühtse JSON-kujuga (<see cref="ConfigJson.CompactOptions"/>: eesti tähed tähtedena, jutumärgid ja
    /// reavahetused põgenetud).</summary>
    private static string QuoteString(string? s) => JsonSerializer.Serialize(s ?? string.Empty, ConfigJson.CompactOptions);

    private static void AddCapped(ConfigDiffGroup group, IEnumerable<ConfigDiffItem> items)
    {
        var list = items.ToList();
        group.Items.AddRange(list.Take(MaxItemsPerGroup));
        if (list.Count > MaxItemsPerGroup)
            group.Items.Add(new ConfigDiffItem($"… ja veel {list.Count - MaxItemsPerGroup}", ConfigChangeKind.Info, null, null));
    }

    private static void CompareFlat(ConfigFileDiff diff, JsonNode? oldNode, JsonNode? newNode, string title)
    {
        var group = new ConfigDiffGroup { Title = title };
        AddCapped(group, CompareNodes(oldNode, newNode));
        if (group.Items.Count > 0) diff.Groups.Add(group);
        diff.Summary = diff.ChangeCount == 0 ? "sama sisu (erinev vorming)" : $"{diff.ChangeCount} võtit muutub";
    }

    private static void CompareMachines(ConfigFileDiff diff, JsonNode? oldNode, JsonNode? newNode)
    {
        if (oldNode is not JsonArray oldArr || newNode is not JsonArray newArr)
        {
            CompareFlat(diff, oldNode, newNode, "machines.json");
            return;
        }
        static List<(string Id, JsonObject M)> ById(JsonArray arr)
            => arr.OfType<JsonObject>().Select(m => (Id: ConfigUpgrade.Str(m, "id")?.Trim() ?? "?", M: m)).ToList();
        var olds = ById(oldArr);
        var news = ById(newArr);
        int changed = 0, added = 0, removed = 0;
        foreach (var id in olds.Select(o => o.Id).Concat(news.Select(n => n.Id)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var o = olds.FirstOrDefault(x => string.Equals(x.Id, id, StringComparison.OrdinalIgnoreCase)).M;
            var n = news.FirstOrDefault(x => string.Equals(x.Id, id, StringComparison.OrdinalIgnoreCase)).M;
            string name = ConfigUpgrade.Str(n ?? o, "name") ?? string.Empty;
            string title = name.Length > 0 && !string.Equals(name, id, StringComparison.OrdinalIgnoreCase) ? $"{id} ({name})" : id;
            if (o == null)
            {
                added++;
                diff.Groups.Add(new ConfigDiffGroup { Title = $"{title} – masin lisandub" });
                continue;
            }
            if (n == null)
            {
                removed++;
                diff.Groups.Add(new ConfigDiffGroup { Title = $"{title} – masin kaob" });
                continue;
            }
            var items = CompareNodes(o, n)
                .Select(i => i.Path == "monitor_code" ? i with { Important = true } : i).ToList();
            if (items.Count == 0) continue;
            changed++;
            var group = new ConfigDiffGroup { Title = title, Important = items.Any(i => i.Important) };
            if (group.Important) diff.MonitorCodeChanged = true;
            AddCapped(group, items);
            diff.Groups.Add(group);
        }
        var parts = new List<string>();
        if (changed > 0) parts.Add($"{changed} masinat muutub");
        if (added > 0) parts.Add($"lisandub {added}");
        if (removed > 0) parts.Add($"kaob {removed}");
        if (diff.MonitorCodeChanged) parts.Add("MONITORI KOOD MUUTUB");
        diff.Summary = parts.Count == 0 ? "sama sisu (erinev vorming)" : string.Join(", ", parts);
    }

    private static void CompareSections(ConfigFileDiff diff, JsonNode? oldNode, JsonNode? newNode)
    {
        if (oldNode is not JsonObject o || newNode is not JsonObject n)
        {
            CompareFlat(diff, oldNode, newNode, "human_factor.json");
            return;
        }
        var general = new ConfigDiffGroup { Title = "üldine" };
        int sections = 0;
        foreach (var key in o.Select(kv => kv.Key).Concat(n.Select(kv => kv.Key)).Distinct(StringComparer.Ordinal))
        {
            var ov = o.ContainsKey(key) ? o[key] : null;
            var nv = n.ContainsKey(key) ? n[key] : null;
            if (ov is JsonObject or JsonArray || nv is JsonObject or JsonArray)
            {
                var items = !o.ContainsKey(key) ? new List<ConfigDiffItem> { new(key, ConfigChangeKind.Added, null, "(sektsioon lisandub)") }
                    : !n.ContainsKey(key) ? new List<ConfigDiffItem> { new(key, ConfigChangeKind.Removed, "(sektsioon)", null) }
                    : CompareNodes(ov, nv, key);
                if (items.Count == 0) continue;
                sections++;
                var group = new ConfigDiffGroup { Title = $"{key} ({items.Count} muudatust)" };
                AddCapped(group, items);
                diff.Groups.Add(group);
            }
            else
                general.Items.AddRange(CompareNodes(ov, nv, key).Select(i =>
                    !o.ContainsKey(key) ? i with { Kind = ConfigChangeKind.Added, OldValue = null }
                    : !n.ContainsKey(key) ? i with { Kind = ConfigChangeKind.Removed, NewValue = null } : i));
        }
        if (general.Items.Count > 0) { diff.Groups.Insert(0, general); sections++; }
        diff.Summary = sections == 0 ? "sama sisu (erinev vorming)" : $"{sections} sektsiooni muutub ({diff.ChangeCount} väärtust)";
    }

    private static void CompareMaterials(ConfigFileDiff diff, JsonNode? oldNode, JsonNode? newNode)
    {
        if (oldNode is not JsonObject o || newNode is not JsonObject n)
        {
            diff.Summary = $"erinev ({diff.OldBytes} → {diff.NewBytes} baiti)";
            return;
        }
        static string Name(JsonNode? m, string key) => m is JsonObject mo && ConfigUpgrade.Str(mo, "name") is { Length: > 0 } nm ? $"{key} ({nm})" : key;
        static string Price(JsonNode? m, string field) => m is JsonObject mo && ConfigUpgrade.Num(mo, field) is { } v
            ? v.ToString("0.####", CultureInfo.InvariantCulture) : "–";
        var addedGroup = new ConfigDiffGroup { Title = "Lisandub" };
        var removedGroup = new ConfigDiffGroup { Title = "Kaob" };
        var priceGroup = new ConfigDiffGroup { Title = "Hind muutub" };
        var otherGroup = new ConfigDiffGroup { Title = "Muud väljad muutuvad" };
        var added = n.Where(kv => !o.ContainsKey(kv.Key)).Select(kv => new ConfigDiffItem(Name(kv.Value, kv.Key), ConfigChangeKind.Added, null, "")).ToList();
        var removed = o.Where(kv => !n.ContainsKey(kv.Key)).Select(kv => new ConfigDiffItem(Name(kv.Value, kv.Key), ConfigChangeKind.Removed, "", null)).ToList();
        var price = new List<ConfigDiffItem>();
        var other = new List<ConfigDiffItem>();
        foreach (var (key, nv) in n)
        {
            if (!o.TryGetPropertyValue(key, out var ov)) continue;
            string kgO = Price(ov, "price_per_kg"), kgN = Price(nv, "price_per_kg"), m2O = Price(ov, "price_per_m2"), m2N = Price(nv, "price_per_m2");
            if (kgO != kgN || m2O != m2N)
                price.Add(new ConfigDiffItem(Name(nv, key), ConfigChangeKind.Changed, $"{kgO} €/kg, {m2O} €/m²", $"{kgN} €/kg, {m2N} €/m²"));
            else if (CompareNodes(ov, nv).Count > 0)
                other.Add(new ConfigDiffItem(Name(nv, key), ConfigChangeKind.Changed, null, null));
        }
        foreach (var (g, items) in new[] { (addedGroup, added), (removedGroup, removed), (priceGroup, price), (otherGroup, other) })
        {
            if (items.Count == 0) continue;
            AddCapped(g, items);
            diff.Groups.Add(g);
        }
        diff.Summary = $"lisandub {added.Count}, kaob {removed.Count}, hind muutub {price.Count}"
                       + (other.Count > 0 ? $", muud väljad {other.Count}" : "") + $" (materjale {o.Count} → {n.Count})";
    }

    private static void CompareCalibration(ConfigFileDiff diff, JsonNode? oldNode, JsonNode? newNode)
    {
        if (oldNode is not JsonObject o || newNode is not JsonObject n)
        {
            CompareFlat(diff, oldNode, newNode, "cut_time_calibration.json");
            return;
        }
        static Dictionary<string, List<JsonObject>> ByMachine(JsonObject root)
            => (root["entries"] as JsonArray ?? new JsonArray()).OfType<JsonObject>()
                .GroupBy(e => ConfigUpgrade.Str(e, "machine_id")?.Trim() ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
        static string LayerKey(JsonObject e) => string.Join("|", ConfigUpgrade.Str(e, "family"), ConfigUpgrade.Str(e, "gas"),
            ConfigUpgrade.Num(e, "thickness_mm")?.ToString(CultureInfo.InvariantCulture));
        var om = ByMachine(o);
        var nm = ByMachine(n);
        var layers = new ConfigDiffGroup { Title = "Kalibreeringukihid masina kaupa" };
        foreach (var mid in om.Keys.Concat(nm.Keys).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(k => k, StringComparer.OrdinalIgnoreCase))
        {
            var ol = om.GetValueOrDefault(mid) ?? new();
            var nl = nm.GetValueOrDefault(mid) ?? new();
            var oByKey = ol.GroupBy(LayerKey).ToDictionary(g => g.Key, g => g.First());
            int changedLayers = nl.Count(e => oByKey.TryGetValue(LayerKey(e), out var prev) && CompareNodes(prev, e).Count > 0);
            if (ol.Count == nl.Count && changedLayers == 0 && nl.All(e => oByKey.ContainsKey(LayerKey(e)))) continue;
            layers.Items.Add(new ConfigDiffItem(mid.Length == 0 ? "(masinata)" : mid, ConfigChangeKind.Changed, $"{ol.Count} kihti", $"{nl.Count} kihti"
                + (changedLayers > 0 ? $", {changedLayers} kihi väärtused muutuvad" : "")));
        }
        if (layers.Items.Count > 0) diff.Groups.Add(layers);
        var rest = new ConfigDiffGroup { Title = "Muud võtmed" };
        var oRest = o.DeepClone().AsObject(); oRest.Remove("entries");
        var nRest = n.DeepClone().AsObject(); nRest.Remove("entries");
        AddCapped(rest, CompareNodes(oRest, nRest));
        if (rest.Items.Count > 0) diff.Groups.Add(rest);
        diff.Summary = layers.Items.Count == 0 && rest.Items.Count == 0 ? "sama sisu (erinev vorming)"
            : $"kihte {om.Values.Sum(l => l.Count)} → {nm.Values.Sum(l => l.Count)}" + (rest.Items.Count > 0 ? $", {rest.Items.Count} muud võtit" : "");
    }

    /// <summary>Tehnoloogiatabel: ridade arv (<c>rows</c> / <c>rules</c> / <c>entries</c>) ja sõrmejälg (<c>provenance.fingerprint</c>
    /// või <c>fingerprint</c>, muidu SHA-256).</summary>
    public static (int Rows, string Fingerprint) TableInfo(JsonNode? node, byte[] bytes)
    {
        int rows = node switch
        {
            JsonObject o when o["rows"] is JsonArray a => a.Count,
            JsonObject o when o["rules"] is JsonObject r => r.Count,
            JsonObject o when o["rules"] is JsonArray ra => ra.Count,
            JsonObject o when o["entries"] is JsonArray ea => ea.Count,
            JsonArray arr => arr.Count,
            _ => -1,
        };
        string? fp = null;
        if (node is JsonObject obj)
            fp = (obj["provenance"] as JsonObject is { } p ? ConfigUpgrade.Str(p, "fingerprint") : null) ?? ConfigUpgrade.Str(obj, "fingerprint");
        return (rows, string.IsNullOrWhiteSpace(fp) ? Fingerprint(bytes) : fp!);
    }

    private static void CompareTable(ConfigFileDiff diff, JsonNode? oldNode, JsonNode? newNode, byte[]? oldBytes, byte[] newBytes)
    {
        var (nr, nfp) = TableInfo(newNode, newBytes);
        string Rows(int r) => r < 0 ? "?" : r.ToString("N0", CultureInfo.GetCultureInfo("et-EE"));
        if (oldBytes == null)
        {
            diff.Summary = $"uus tabel: {Rows(nr)} rida, sõrmejälg {nfp}";
            return;
        }
        var (or, ofp) = TableInfo(oldNode, oldBytes);
        diff.Summary = $"read {Rows(or)} → {Rows(nr)}; sõrmejälg {ofp} → {nfp}";
        var group = new ConfigDiffGroup { Title = "Tabel" };
        group.Items.Add(new ConfigDiffItem("ridu", ConfigChangeKind.Changed, Rows(or), Rows(nr)));
        group.Items.Add(new ConfigDiffItem("sõrmejälg", ConfigChangeKind.Changed, ofp, nfp));
        diff.Groups.Add(group);
    }

    private static string NewFileSummary(string name, JsonNode? node, byte[] bytes) => name switch
    {
        "machines.json" when node is JsonArray a => $"uus fail: {a.Count} masinat",
        "materials.json" when node is JsonObject o => $"uus fail: {o.Count} materjali",
        "settings.json" when node is JsonObject s => $"uus fail: {s.Count} võtit",
        "human_factor.json" when node is JsonObject h => $"uus fail: {h.Count} sektsiooni",
        _ => $"uus fail ({bytes.LongLength} baiti)",
    };
}
