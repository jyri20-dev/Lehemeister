using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

/// <summary>
/// Testide konfiguratsioonikaustad ajutises kaustas:
/// <list type="bullet">
/// <item>2.7.15 kasutaja ConfigData = c5c875e repo failid (<c>Fixtures\c5c875e</c>) + käsitsi muudatused (disc hourly_rate 123,
///   star12 ltt_corner_accel 2,2, disc handling_sheet_load_min 1,5, operator_hourly_rate 25, laser1 ltt_corner_cycle_s 0,09,
///   fiiber ltt_corner_cycle_s 0,1, star12 esimese kalibreeringukihi kiirus 25 000, tundmatu masin <c>oma1</c>);</item>
/// <item>sünteetiline 2.7.16 ConfigDefaults: samad failid + uued võtmed spetsifikatsiooni ptk 1.3.1, 1.3.4 ja 1.4.1 järgi,
///   <c>config_version</c> „2.7.16”, fiiberi kalibreeringukihid ja uued kalibreerimistabeli tipptaseme võtmed.</item>
/// </list>
/// Settings.Package kasutab sama klassi (link).
/// </summary>
static class Fixture
{
    public static readonly string[] MachineIds = { "laser1", "disc", "fiiber", "star12", "gaas" };
    public const int FiberLayers = 3;

    public static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static string SourceDir => Path.Combine(AppContext.BaseDirectory, "Fixtures", "c5c875e");

    public static JsonNode Load(string file) => JsonNode.Parse(File.ReadAllText(Path.Combine(SourceDir, file)))!;

    public static JsonNode Read(string dir, string file) => JsonNode.Parse(File.ReadAllText(Path.Combine(dir, file)))!;

    public static void Write(string dir, string file, JsonNode node)
        => File.WriteAllText(Path.Combine(dir, file), node.ToJsonString(WriteOptions), new UTF8Encoding(false));

    public static JsonObject Machine(JsonNode machines, string id)
        => machines.AsArray().OfType<JsonObject>().Single(m => (string?)m["id"] == id);

    public static double Num(JsonNode? node) => node!.GetValue<double>();

    /// <summary>Kõik c5c875e fikstuurifailid kausta <paramref name="dir"/> (baitidena).</summary>
    public static string CopySource(string dir)
    {
        Directory.CreateDirectory(dir);
        foreach (var f in Directory.GetFiles(SourceDir, "*.json"))
            File.Copy(f, Path.Combine(dir, Path.GetFileName(f)), overwrite: true);
        return dir;
    }

    /// <summary>Sünteetiline 2.7.16 ConfigDefaults.</summary>
    public static string CreateDefaults(string dir)
    {
        CopySource(dir);
        var settings = Load("settings.json").AsObject();
        settings["config_version"] = "2.7.16";
        settings["cut_time_source_by_machine"] = new JsonObject
        {
            ["laser1"] = Order("ltt", "calibration", "rules"),
            ["disc"] = Order("ltt", "calibration", "rules"),
            ["fiiber"] = Order("calibration", "bysoft_par", "rules"),
            ["star12"] = Order("calibration", "bysoft_par", "rules"),
            ["gaas"] = Order("ltt", "calibration", "rules"),
        };
        settings["low_accuracy_mdape_pct"] = 25.0;
        settings["bysoft_par_folders"] = new JsonObject { ["star12"] = @"\\server\BySoft7\Parameter\star12", ["fiiber"] = @"\\server\BySoft7\Parameter\fiiber" };
        settings["bysoft_rule_folder"] = @"\\server\BySoft7\System\CuttingRuleSets";
        settings["bysoft_par_cache_path"] = "";
        settings["lst_import_folders"] = new JsonObject { ["disc"] = @"\\server\TruTopsFiiber", ["laser1"] = @"\\server\Laser1" };
        settings["total_time_in_price"] = false;
        Write(dir, "settings.json", settings);

        var machines = Load("machines.json");
        foreach (var id in MachineIds)
        {
            var m = Machine(machines, id);
            bool boost = id is "disc" or "laser1" or "gaas";
            m["ltt_model"] = boost ? "boost" : "calculate";
            m["ltt_class_mode"] = boost ? "size" : "rules_area";
            m["ltt_table_source"] = id == "laser1" ? "lst" : "rpt";
            m["ltt_variant_rules"] = id is "disc" or "laser1"
                ? new JsonArray(new JsonObject { ["match"] = "^(ST|SS|AL)", ["gas"] = "", ["min_mm"] = 0, ["max_mm"] = 999, ["score"] = 10, ["note"] = "TruTopsi eelistus" })
                : new JsonArray();
            m["ltt_boost"] = Boost(id switch { "disc" => 16.6, "laser1" => 27.2, "gaas" => 3.0, _ => 12.0 },
                                   id switch { "disc" => 0.41, "laser1" => 0.39, "gaas" => 0.18, _ => 0.4 });
            m["ltt_corner_cycle_s"] = id switch { "disc" or "fiiber" => 0.138, "gaas" => 0.147, _ => 0.09 };
        }
        Write(dir, "machines.json", machines);

        var calibration = Load("cut_time_calibration.json").AsObject();
        var entries = calibration["entries"]!.AsArray();
        for (int i = 0; i < FiberLayers; i++)
            entries.Add(new JsonObject
            {
                ["machine_id"] = "fiiber", ["family"] = "must_teras", ["gas"] = "N2", ["thickness_mm"] = 1.0 + i,
                ["cut_speed_mm_min"] = 20000 - 3000 * i, ["pierce_time_s"] = 0.2 + 0.1 * i, ["part_time_s"] = 0.3, ["n"] = 40 + i,
            });
        calibration["sheet_time_s"] = new JsonObject { ["fiiber"] = 52 };
        calibration["par_model"] = new JsonObject
        {
            ["star12"] = new JsonObject { ["k_v"] = 1.0, ["a_corner"] = 4.28, ["a_start"] = 4.28, ["c_pierce"] = 0.18, ["c_contour"] = 0.30, ["c_part"] = 0.57 },
            ["fiiber"] = new JsonObject { ["k_v"] = 0.856, ["a_corner"] = 12.1, ["a_start"] = 2.4, ["c_pierce"] = 0.289, ["c_contour"] = 0.0, ["c_part"] = 0.151 },
        };
        calibration["par_accuracy"] = new JsonArray();
        calibration["provenance_by_machine"] = new JsonObject { ["fiiber"] = new JsonObject { ["source"] = "sünteetiline test" } };
        Write(dir, "cut_time_calibration.json", calibration);
        return dir;
    }

    /// <summary>2.7.15 kasutaja ConfigData käsitsi muudatustega; <paramref name="tweak"/> muudab veel (settings, machines, kalibreering).</summary>
    public static string CreateUser2715(string dir, Action<JsonObject, JsonArray, JsonObject>? tweak = null, bool withUnknownMachine = true)
    {
        CopySource(dir);
        var settings = Load("settings.json").AsObject();
        settings["operator_hourly_rate"] = 25.0;
        var machines = Load("machines.json").AsArray();
        Machine(machines, "disc")["hourly_rate"] = 123.0;
        Machine(machines, "disc")["handling_sheet_load_min"] = 1.5;
        Machine(machines, "star12")["ltt_corner_accel"] = 2.2;
        Machine(machines, "laser1")["ltt_corner_cycle_s"] = 0.09;
        Machine(machines, "fiiber")["ltt_corner_cycle_s"] = 0.1;
        if (withUnknownMachine)
        {
            var own = Machine(machines, "star12").DeepClone().AsObject();
            own["id"] = "oma1";
            own["name"] = "Oma masin";
            own["monitor_code"] = "OMA1";
            own["vendor"] = "Muu";
            machines.Add(own);
        }
        var calibration = Load("cut_time_calibration.json").AsObject();
        calibration["entries"]!.AsArray()[0]!["cut_speed_mm_min"] = 25000;   // Jüri enda ümberkalibreeritud kiht
        tweak?.Invoke(settings, machines, calibration);
        Write(dir, "settings.json", settings);
        Write(dir, "machines.json", machines);
        Write(dir, "cut_time_calibration.json", calibration);
        return dir;
    }

    public static JsonArray Order(params string[] sources) => new(sources.Select(s => (JsonNode?)JsonValue.Create(s)).ToArray());

    public static JsonObject Boost(double cornerAccel, double contourS) => new()
    {
        ["corner_accel"] = cornerAccel, ["start_accel"] = 0.0, ["corner_s"] = 0.0, ["contour_s"] = contourS,
        ["feed_factor"] = 1.0, ["pierce_factor"] = 1.0, ["lead_in_factor"] = 0.0, ["rapid_m_min"] = 0.0,
        ["kk_size_factor"] = 1.0, ["mk_size_factor"] = 0.0, ["kk_size_table"] = new JsonArray(), ["pierce_fallback"] = new JsonArray(),
        ["corner_cool_factor"] = 0.0, ["row_accel_materials"] = new JsonArray(),
    };

    /// <summary>Kausta kõik failid baitidena (nimi → sisu).</summary>
    public static Dictionary<string, byte[]> Snapshot(string dir)
        => Directory.GetFiles(dir).ToDictionary(f => Path.GetFileName(f), File.ReadAllBytes, StringComparer.OrdinalIgnoreCase);

    public static bool SameBytes(byte[] a, byte[] b) => a.AsSpan().SequenceEqual(b);

    public static bool JsonEquals(JsonNode? a, JsonNode? b) => JsonNode.DeepEquals(a, b);
}
