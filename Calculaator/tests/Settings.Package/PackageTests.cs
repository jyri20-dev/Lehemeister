using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using FinestSteelCalculator.Infrastructure.Persistence;

/// <summary>Seadete pakett (spetsifikatsioon ptk 4.3, D6): testid (a)–(j) rühma ülesandest ja registri/tehingu lisakontrollid.</summary>
static class PackageTests
{
    const string Secret = "Salajane-Parool-42";
    const string SecretUser = "monitor-kasutaja-7";
    const string SecretKey = "abc-api-key-99";
    const string SecretToken = "tok-nested-5";

    /// <summary>Lähtekaust: c5c875e fikstuur + sünteetilised materials, human_factor, clients, cutting_parameters, server.json ja
    /// saladused settings.json-is (ka pesastatud võti ja <c>my_api_key</c>).</summary>
    static string CreateSource(string dir, Action<JsonObject, JsonArray>? tweak = null)
    {
        Fixture.CopySource(dir);
        var settings = Fixture.Load("settings.json").AsObject();
        settings["monitor_api_password"] = Secret;
        settings["monitor_api_username"] = SecretUser;
        settings["my_api_key"] = SecretKey;
        settings["integration"] = new JsonObject { ["endpoint"] = "https://example.invalid", ["auth_token"] = SecretToken };
        settings["company_name"] = "FinEst Steel Test OÜ";
        var machines = Fixture.Load("machines.json").AsArray();
        tweak?.Invoke(settings, machines);
        Fixture.Write(dir, "settings.json", settings);
        Fixture.Write(dir, "machines.json", machines);
        File.WriteAllText(Path.Combine(dir, "materials.json"), """
            {
              "al_2": { "key": "al_2", "name": "2 AW5754", "group": "alumiinium", "thickness_mm": 2.0, "price_per_kg": 3.5, "price_per_m2": 0.0 },
              "rv_3": { "key": "rv_3", "name": "3 1.4301", "group": "roostevaba", "thickness_mm": 3.0, "price_per_kg": 4.2, "price_per_m2": 0.0 },
              "mt_5": { "key": "mt_5", "name": "5 S355", "group": "must", "thickness_mm": 5.0, "price_per_kg": 1.1, "price_per_m2": 0.0 }
            }
            """, new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(dir, "human_factor.json"), """
            {
              "schema": "finest.human_factor", "version": 1,
              "activities": { "sheet_search": { "enabled": true, "min_per_sheet_type": 5.0 } },
              "sheet_classes": [ { "id": "S0", "max_kg": 25, "min": 1.0 }, { "id": "S1", "max_kg": null, "min": 1.5 } ]
            }
            """, new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(dir, "clients.json"), "[ { \"name\": \"Klient OÜ\" } ]", new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(dir, "cutting_parameters.json"), """
            { "schema_version": 1, "provenance": { "source_file": "synteetiline.rpt", "fingerprint": "abc123def456", "row_count": 2 },
              "columns": [ "id", "name" ], "widths": [ 5, 10 ], "rows": [ [ "1", "ST-N2S0" ], [ "2", "SS-N2H0" ] ] }
            """, new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(dir, "server.json"), "{ \"mode\": \"server\", \"url\": \"https://server.invalid/\", \"key\": \"" + Secret + "\" }", new UTF8Encoding(false));
        return dir;
    }

    static SettingsPackageOptions Opts(string root, string name, bool? upgrade = false) => new()
    {
        BackupsDir = Path.Combine(root, name + "-backups"),
        AssetsDir = Path.Combine(root, name + "-assets"),
        StateFile = Path.Combine(root, name + "-state", "upgrade_state.json"),
        DefaultsDir = Path.Combine(root, "defaults"),
        RunUpgrade = upgrade,
    };

    static Dictionary<string, byte[]> ZipEntries(string zip)
    {
        var d = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        using var z = ZipFile.OpenRead(zip);
        foreach (var e in z.Entries)
        {
            using var s = e.Open();
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            d[e.FullName] = ms.ToArray();
        }
        return d;
    }

    static void WriteZip(string zip, Dictionary<string, byte[]> entries)
    {
        if (File.Exists(zip)) File.Delete(zip);
        using var z = ZipFile.Open(zip, ZipArchiveMode.Create);
        foreach (var (name, bytes) in entries)
        {
            using var s = z.CreateEntry(name).Open();
            s.Write(bytes);
        }
    }

    public static void Run(Action<bool, string> check, string root)
    {
        Directory.CreateDirectory(root);
        Fixture.CreateDefaults(Path.Combine(root, "defaults"));
        string src = CreateSource(Path.Combine(root, "src"));
        var srcBytes = Fixture.Snapshot(src);
        string zip = Path.Combine(root, "out", SettingsPackage.DefaultFileName("TEST-PC", new DateTime(2026, 9, 29, 14, 5, 0)));
        var export = SettingsPackage.Export(src, new SettingsPackageExportOptions { AppVersion = "2.7.16", Source = "TEST-PC" }, zip);
        check(Path.GetFileName(zip) == "Calculaator_seaded_TEST-PC_20260929_1405.zip" && File.Exists(zip) && !File.Exists(zip + ".tmp"),
            "eksport: fail Calculaator_seaded_<arvuti>_<yyyyMMdd_HHmm>.zip, ajutist faili ei jää");
        var entries = ZipEntries(zip);
        var manifest = JsonNode.Parse(entries["manifest.json"])!.AsObject();
        check((string?)manifest["format"] == "calculaator-settings-package" && (int)manifest["schema"]! == 1 && (string?)manifest["app_version"] == "2.7.16"
              && (string?)manifest["source"] == "TEST-PC" && ((string?)manifest["created_at"])?.StartsWith("20") == true,
            "manifest: format, schema 1, app_version, source, created_at");
        var files = manifest["files"]!.AsArray();
        check(files.All(f => entries.TryGetValue((string)f!["path"]!, out var b) && b.LongLength == (long)f!["bytes"]!
                             && SettingsPackage.Sha256(b) == (string?)f!["sha256"]) && files.Count == entries.Count - 1,
            $"manifest: {files.Count} faili, igaühel path, kind, sha256 ja bytes, mis klapivad");
        check(files.All(f => ((string)f!["path"]!).StartsWith("config/")) && (string?)files.First(f => (string?)f!["path"] == "config/machines.json")!["kind"] == "machines",
            "failid kaustas config/, kind (machines.json → machines)");

        // (b) saladused
        string all = string.Join("\n", entries.Values.Select(b => Encoding.UTF8.GetString(b)));
        string configFiles = string.Join("\n", entries.Where(kv => kv.Key.StartsWith("config/")).Select(kv => Encoding.UTF8.GetString(kv.Value)));
        check(!all.Contains(Secret) && !all.Contains(SecretUser) && !all.Contains(SecretKey) && !all.Contains(SecretToken)
              && !configFiles.Contains("monitor_api_password") && !configFiles.Contains("monitor_api_username") && !configFiles.Contains("my_api_key")
              && !configFiles.Contains("auth_token") && !configFiles.Contains("server.invalid"),
            "(b) paketis ei ole saladusi: väärtusi pole üheski failis, võtmeid (monitor_api_password, monitor_api_username, my_api_key, pesastatud auth_token) pole config/ failides");
        var excluded = manifest["excluded"]!.AsArray().Select(e => (string)e!).ToList();
        check(new[] { "settings.json:monitor_api_password", "settings.json:monitor_api_username", "settings.json:my_api_key", "settings.json:integration.auth_token", "server.json" }
                .All(excluded.Contains) && !entries.Keys.Any(k => k.EndsWith("server.json")),
            "(b) excluded[] loetleb saladused ja server.json; server.json paketis ei ole: " + string.Join(", ", excluded));

        // (h) tehnoloogiatabelid ja kliendid vaikimisi väljas, hoiatus
        check(!entries.ContainsKey("config/cutting_parameters.json") && excluded.Contains("cutting_parameters.json")
              && export.Warnings.Any(w => w.Contains("Tehnoloogiatabelid") && w.Contains("lõikeajad")) && manifest["warnings"]!.AsArray().Count > 0,
            "(h) „Tehnoloogiatabelid” väljas → cutting_parameters.json pakis puudub, hoiatus (teises arvutis erinevad lõikeajad)");
        check(!entries.ContainsKey("config/clients.json") && excluded.Contains("clients.json") && entries.ContainsKey("config/materials.json"),
            "vaikimisi: kliendid väljas, materjalid ja hinnad sees");
        string zipAll = Path.Combine(root, "out", "koik.zip");
        var exportAll = SettingsPackage.Export(src, new SettingsPackageExportOptions { IncludeTechnologyTables = true, IncludeClients = true, IncludeMaterials = false }, zipAll);
        var entriesAll = ZipEntries(zipAll);
        check(entriesAll.ContainsKey("config/cutting_parameters.json") && entriesAll.ContainsKey("config/clients.json") && !entriesAll.ContainsKey("config/materials.json")
              && !exportAll.Warnings.Any(w => w.Contains("Tehnoloogiatabelid"))
              && Fixture.SameBytes(entriesAll["config/cutting_parameters.json"], srcBytes["cutting_parameters.json"]),
            "linnukesed: tehnoloogiatabelid ja kliendid sees, materjalid väljas");

        // (a) eksport → import ajutisse ConfigData-sse → baitidena identne (v.a eemaldatud saladused)
        {
            string target = Path.Combine(root, "target-a");
            Directory.CreateDirectory(target);
            var preview = SettingsPackage.Open(zip, target, Opts(root, "a"));
            check(preview.IsValid && !preview.IsFolder && preview.Files.All(f => f.State == ConfigFileState.New && f.DefaultSelected),
                "(a) eelvaade tühja kausta vastu: kõik failid „uus” ja vaikimisi valitud");
            var applied = SettingsPackage.Apply(preview, preview.DefaultSelection, target, Opts(root, "a"));
            var got = Fixture.Snapshot(target);
            var sameBytes = got.Keys.Where(k => k != "settings.json").ToList();
            check(sameBytes.Count == export.IncludedFiles.Count - 1 && sameBytes.All(k => Fixture.SameBytes(got[k], srcBytes[k])),
                $"(a) edasi-tagasi: {sameBytes.Count} faili baitidena identsed ({string.Join(", ", sameBytes)})");
            var expected = JsonNode.Parse(srcBytes["settings.json"])!.AsObject();
            foreach (var k in new[] { "monitor_api_password", "monitor_api_username", "my_api_key" }) expected.Remove(k);
            expected["integration"]!.AsObject().Remove("auth_token");
            check(Fixture.JsonEquals(JsonNode.Parse(got["settings.json"]), expected),
                "(a) settings.json = lähtefail ilma saladusteta");
            check(applied.BackupZip != null && File.Exists(applied.BackupZip) && applied.BackupZip.Contains("_pre-import") && applied.Upgrade == null,
                "(a) varukoopia pre-import tehtud; RunUpgrade=false → uuendust ei käivitatud");
        }

        // Selle arvuti saladused jäävad importimisel alles (paketis neid pole).
        {
            string target = Path.Combine(root, "target-secret");
            Fixture.CopySource(target);
            var ts = Fixture.Read(target, "settings.json").AsObject();
            ts["monitor_api_password"] = "kohalik-parool";
            ts["monitor_api_username"] = "kohalik-kasutaja";
            Fixture.Write(target, "settings.json", ts);
            var preview = SettingsPackage.Open(zip, target, Opts(root, "secret"));
            SettingsPackage.Apply(preview, new[] { "settings.json" }, target, Opts(root, "secret"));
            var after = Fixture.Read(target, "settings.json");
            check((string?)after["monitor_api_password"] == "kohalik-parool" && (string?)after["monitor_api_username"] == "kohalik-kasutaja"
                  && (string?)after["company_name"] == "FinEst Steel Test OÜ" && preview["settings.json"]!.PreservedSecrets.Count == 2,
                "import: selle arvuti Monitori API kasutaja ja parool jäävad alles, muud seaded tulevad paketist");
        }

        // (c) vigane pakett lükatakse tagasi
        {
            string target = Path.Combine(root, "target-c");
            Fixture.CopySource(target);
            var before = Fixture.Snapshot(target);
            var e1 = ZipEntries(zip);
            e1["config/machines.json"] = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(e1["config/machines.json"]).Replace("\"hourly_rate\": 95.0", "\"hourly_rate\": 9.5"));
            string bad = Path.Combine(root, "out", "sha.zip");
            WriteZip(bad, e1);
            var p1 = SettingsPackage.Open(bad, target, Opts(root, "c"));
            bool threw = false;
            try { SettingsPackage.Apply(p1, new[] { "machines.json" }, target, Opts(root, "c")); } catch (InvalidOperationException) { threw = true; }
            check(!p1.IsValid && p1.Errors.Any(e => e.Contains("Kontrollsumma") && e.Contains("machines.json")) && p1.Files.Count == 0 && threw
                  && Fixture.Snapshot(target).All(kv => Fixture.SameBytes(kv.Value, before[kv.Key])),
                "(c) muudetud fail (sha ei klapi) → pakett lükatakse tagasi, Apply keeldub, midagi ei muutu");

            var e2 = ZipEntries(zip);
            var m2 = JsonNode.Parse(e2["manifest.json"])!.AsObject();
            m2["schema"] = 2;
            e2["manifest.json"] = Encoding.UTF8.GetBytes(m2.ToJsonString());
            string schema2 = Path.Combine(root, "out", "schema2.zip");
            WriteZip(schema2, e2);
            var p2 = SettingsPackage.Open(schema2, target, Opts(root, "c"));
            check(!p2.IsValid && p2.Errors.Any(e => e.Contains("skeem 2")), "(c) schema 2 → keeldumine („uuemast versioonist, skeem 2”)");

            var e3 = ZipEntries(zip);
            var m3 = JsonNode.Parse(e3["manifest.json"])!.AsObject();
            m3["format"] = "muu-pakett";
            e3["manifest.json"] = Encoding.UTF8.GetBytes(m3.ToJsonString());
            string fmt = Path.Combine(root, "out", "format.zip");
            WriteZip(fmt, e3);
            var p3 = SettingsPackage.Open(fmt, target, Opts(root, "c"));
            check(!p3.IsValid && p3.Errors.Any(e => e.Contains("vorming")), "(c) vale format → keeldumine");

            var e4 = ZipEntries(zip);
            e4.Remove("manifest.json");
            string noManifest = Path.Combine(root, "out", "nomanifest.zip");
            WriteZip(noManifest, e4);
            string notZip = Path.Combine(root, "out", "notzip.zip");
            File.WriteAllText(notZip, "see ei ole zip");
            var p4 = SettingsPackage.Open(noManifest, target, Opts(root, "c"));
            var p5 = SettingsPackage.Open(notZip, target, Opts(root, "c"));
            check(!p4.IsValid && p4.Errors.Any(e => e.Contains("manifest.json puudub")) && !p5.IsValid && p5.Errors.Any(e => e.Contains("zip")),
                "(c) manifest puudub / fail pole zip → keeldumine");

            var e6 = ZipEntries(zip);
            var m6 = JsonNode.Parse(e6["manifest.json"])!.AsObject();
            m6["files"]!.AsArray().Add(new JsonObject { ["path"] = "config/../evil.json", ["kind"] = "config", ["sha256"] = "00", ["bytes"] = 1 });
            e6["manifest.json"] = Encoding.UTF8.GetBytes(m6.ToJsonString());
            string evil = Path.Combine(root, "out", "evil.zip");
            WriteZip(evil, e6);
            var p6 = SettingsPackage.Open(evil, target, Opts(root, "c"));
            check(!p6.IsValid && p6.Errors.Any(e => e.Contains("lubamatu failitee")), "(c) failitee „config/../evil.json” → keeldumine");
        }

        // (d) osaline import muudab ainult valitud faile
        {
            string target = Path.Combine(root, "target-d");
            Fixture.CopySource(target);
            File.WriteAllText(Path.Combine(target, "materials.json"), "{ \"al_2\": { \"key\": \"al_2\", \"name\": \"2 AW5754\", \"price_per_kg\": 3.0 } }");
            var tm = Fixture.Read(target, "machines.json");
            Fixture.Machine(tm, "disc")["hourly_rate"] = 77.0;
            Fixture.Write(target, "machines.json", tm);
            var before = Fixture.Snapshot(target);
            var preview = SettingsPackage.Open(zip, target, Opts(root, "d"));
            check(preview["machines.json"]!.State == ConfigFileState.Changed && preview["materials.json"]!.State == ConfigFileState.Changed
                  && preview["technologies.json"]!.State == ConfigFileState.Same && !preview["technologies.json"]!.DefaultSelected
                  && preview["human_factor.json"]!.State == ConfigFileState.New,
                "(d) olekud: machines/materials muutub, technologies sama (vaikimisi valimata), human_factor uus");
            var r = SettingsPackage.Apply(preview, new[] { "machines.json" }, target, Opts(root, "d"));
            var after = Fixture.Snapshot(target);
            check(r.AppliedFiles.SequenceEqual(new[] { "machines.json" }) && Fixture.SameBytes(after["machines.json"], srcBytes["machines.json"])
                  && before.Where(kv => kv.Key != "machines.json").All(kv => Fixture.SameBytes(after[kv.Key], kv.Value)) && !after.ContainsKey("human_factor.json"),
                "(d) valitud ainult machines.json → ainult see muutub (teised baitidena samad, uut faili ei teki)");
            check(after.Keys.Any(k => k.StartsWith("machines.json.backup_")), "(d) asendatud fail jätab ka .backup_ koopia (ConfigFileExchange.ReplaceFile)");
        }

        // (e) süstitud viga kolmanda faili järel → kõik failid baitidena nagu enne, varukoopia olemas
        {
            string target = Path.Combine(root, "target-e");
            Fixture.CopySource(target);
            File.WriteAllText(Path.Combine(target, "materials.json"), "{ }");
            var ts = Fixture.Read(target, "settings.json").AsObject();
            ts["margin_pct"] = 11.0;
            Fixture.Write(target, "settings.json", ts);
            var tm = Fixture.Read(target, "machines.json");
            Fixture.Machine(tm, "disc")["hourly_rate"] = 66.0;
            Fixture.Write(target, "machines.json", tm);
            var before = Fixture.Snapshot(target);
            var preview = SettingsPackage.Open(zip, target, Opts(root, "e"));
            var selected = new[] { "settings.json", "machines.json", "materials.json", "human_factor.json", "technologies.json" };
            int n = 0;
            var order = new List<string>();
            var opts = Opts(root, "e");
            opts.FailAfter = name => { order.Add(name); return ++n == 3; };
            bool threw = false;
            try { SettingsPackage.Apply(preview, selected, target, opts); } catch (IOException ex) when (ex.Message.Contains("Süstitud")) { threw = true; }
            var after = Fixture.Snapshot(target);
            check(threw && order.SequenceEqual(new[] { "materials.json", "machines.json", "human_factor.json" }),
                "(e) järjekord materials → machines → human_factor …, viga kolmanda faili järel: " + string.Join(" → ", order));
            check(after.Count == before.Count && before.All(kv => after.TryGetValue(kv.Key, out var b) && Fixture.SameBytes(b, kv.Value)),
                "(e) kõik failid baitidena nagu enne (uus human_factor.json kustutatud, .backup_ faile ei jäänud)");
            check(Directory.GetFiles(Path.Combine(root, "e-backups"), "ConfigData_*_pre-import.zip").Length == 1,
                "(e) varukoopia pre-import on olemas");
            var full = SettingsPackage.Apply(preview, selected, target, Opts(root, "e2"));
            var afterOk = Fixture.Snapshot(target);
            check(full.AppliedFiles.SequenceEqual(new[] { "materials.json", "machines.json", "human_factor.json", "technologies.json", "settings.json" })
                  && Fixture.SameBytes(afterOk["machines.json"], srcBytes["machines.json"]) && Fixture.SameBytes(afterOk["human_factor.json"], srcBytes["human_factor.json"]),
                "(e) ilma veata: asendusjärjekord materials → machines → human_factor → technologies → settings");
        }

        // (f) diff: masina hourly_rate 100 → 120, ltt_boost.corner_accel 16,6 → 20, Monitori koodi muutus
        {
            string a = CreateSource(Path.Combine(root, "src-f"), (s, m) =>
            {
                var disc = Fixture.Machine(m, "disc");
                disc["hourly_rate"] = 120.0;
                disc["ltt_boost"] = Fixture.Boost(20.0, 0.41);
                disc["monitor_code"] = "DISCX";
                s["margin_pct"] = 30.0;
            });
            string zf = Path.Combine(root, "out", "diff.zip");
            SettingsPackage.Export(a, new SettingsPackageExportOptions { IncludeTechnologyTables = true }, zf);
            string target = Path.Combine(root, "target-f");
            CreateSource(target, (s, m) =>
            {
                var disc = Fixture.Machine(m, "disc");
                disc["hourly_rate"] = 100.0;
                disc["ltt_boost"] = Fixture.Boost(16.6, 0.41);
            });
            File.WriteAllText(Path.Combine(target, "human_factor.json"), """
                { "schema": "finest.human_factor", "version": 1,
                  "activities": { "sheet_search": { "enabled": true, "min_per_sheet_type": 4.0 } },
                  "sheet_classes": [ { "id": "S0", "max_kg": 25, "min": 1.0 }, { "id": "S1", "max_kg": null, "min": 2.5 } ] }
                """);
            File.WriteAllText(Path.Combine(target, "materials.json"), """
                { "al_2": { "key": "al_2", "name": "2 AW5754", "price_per_kg": 3.0, "price_per_m2": 0.0 },
                  "vana": { "key": "vana", "name": "vana materjal", "price_per_kg": 1.0, "price_per_m2": 0.0 } }
                """);
            File.WriteAllText(Path.Combine(target, "cutting_parameters.json"), """
                { "schema_version": 1, "provenance": { "fingerprint": "000111222333" }, "rows": [ [ "1", "ST-N2S0" ] ] }
                """);
            var preview = SettingsPackage.Open(zf, target, Opts(root, "f"));
            var md = preview["machines.json"]!.Diff;
            var disc = md.Groups.FirstOrDefault(g => g.Title.StartsWith("disc"));
            check(disc != null && disc.Items.Any(i => i.Path == "hourly_rate" && i.OldValue == "100" && i.NewValue == "120")
                  && disc.Items.Any(i => i.Path == "ltt_boost.corner_accel" && i.OldValue == "16.6" && i.NewValue == "20"),
                "(f) machines diff: disc hourly_rate 100 → 120 ja ltt_boost.corner_accel 16.6 → 20 (punktinimi)");
            check(md.MonitorCodeChanged && disc!.Important && disc.Items.Any(i => i.Path == "monitor_code" && i.Important && i.OldValue == "\"DISCL1\"" && i.NewValue == "\"DISCX\"")
                  && md.Summary.Contains("MONITORI KOOD") && md.Groups.Count == 1,
                "(f) Monitori koodi muutus eraldi lipuga (punane), teised masinad samad: " + md.Summary);
            var sd = preview["settings.json"]!.Diff;
            check(sd.Groups.SelectMany(g => g.Items).Any(i => i.Path == "margin_pct" && i.OldValue == "27" && i.NewValue == "30"),
                "(f) settings diff võtmete kaupa: margin_pct 27 → 30");
            var hd = preview["human_factor.json"]!.Diff;
            check(hd.Groups.Any(g => g.Title.StartsWith("activities") && g.Items.Any(i => i.Path == "activities.sheet_search.min_per_sheet_type" && i.OldValue == "4" && i.NewValue == "5"))
                  && hd.Groups.Any(g => g.Title.StartsWith("sheet_classes") && g.Items.Any(i => i.Path == "sheet_classes[1].min")),
                "(f) human_factor diff sektsioonide kaupa (activities, sheet_classes[1].min)");
            var matd = preview["materials.json"]!.Diff;
            check(matd.Summary.StartsWith("lisandub 2, kaob 1, hind muutub 1"), "(f) materials: lisandub / kaob / hind muutub arvudena: " + matd.Summary);
            var cd = preview["cutting_parameters.json"]!.Diff;
            check(cd.Summary == "read 1 → 2; sõrmejälg 000111222333 → abc123def456", "(f) LTT tabel: ridade arv ja sõrmejälg: " + cd.Summary);
            check(preview["technologies.json"]!.State == ConfigFileState.Same && preview["technologies.json"]!.Diff.Summary == "sama",
                "(f) muud failid baitide kaupa: technologies.json sama");
        }

        // (g) logo tee ümberkirjutus
        {
            string a = CreateSource(Path.Combine(root, "src-g"));
            byte[] logo = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4 };
            string logoPath = Path.Combine(root, "logo-src", "firma logo.PNG");
            Directory.CreateDirectory(Path.GetDirectoryName(logoPath)!);
            File.WriteAllBytes(logoPath, logo);
            var s = Fixture.Read(a, "settings.json").AsObject();
            s["company_logo_path"] = logoPath;
            Fixture.Write(a, "settings.json", s);
            string zg = Path.Combine(root, "out", "logo.zip");
            SettingsPackage.Export(a, null, zg);
            var eg = ZipEntries(zg);
            check(eg.TryGetValue("assets/logo.png", out var packed) && Fixture.SameBytes(packed, logo)
                  && (string?)JsonNode.Parse(eg["config/settings.json"])!["company_logo_path"] == "assets/logo.png"
                  && JsonNode.Parse(eg["manifest.json"])!["files"]!.AsArray().Any(f => (string?)f!["path"] == "assets/logo.png" && (string?)f!["kind"] == "logo"),
                "(g) eksport: logo → assets/logo.png, settings.json company_logo_path = assets/logo.png");
            string target = Path.Combine(root, "target-g");
            Fixture.CopySource(target);
            var opts = Opts(root, "g");
            var preview = SettingsPackage.Open(zg, target, opts);
            var r = SettingsPackage.Apply(preview, new[] { "settings.json" }, target, opts);
            string expectedLogo = Path.Combine(opts.AssetsDir!, "logo.png");
            check((string?)Fixture.Read(target, "settings.json")["company_logo_path"] == expectedLogo && File.Exists(expectedLogo)
                  && Fixture.SameBytes(File.ReadAllBytes(expectedLogo), logo) && r.LogoPath == expectedLogo,
                "(g) import: logo kopeeritakse assets kausta ja company_logo_path kirjutatakse ümber");
        }

        // (i) kaustaimport 2.7.15 fikstuurist → eelvaade, pärast rakendamist config_version = 2.7.16
        {
            string old = Path.Combine(root, "vana-paigaldus");
            string oldConfig = Path.Combine(old, "programm", "ConfigData");
            Fixture.CopySource(oldConfig);
            var os = Fixture.Read(oldConfig, "settings.json").AsObject();
            os["monitor_api_password"] = "vana-parool";
            os["margin_pct"] = 31.0;
            Fixture.Write(oldConfig, "settings.json", os);
            var om = Fixture.Read(oldConfig, "machines.json");
            Fixture.Machine(om, "disc")["hourly_rate"] = 123.0;
            Fixture.Write(oldConfig, "machines.json", om);
            string target = Path.Combine(root, "target-i");
            Directory.CreateDirectory(target);
            foreach (var f in Directory.GetFiles(Path.Combine(root, "defaults"))) File.Copy(f, Path.Combine(target, Path.GetFileName(f)));
            var opts = Opts(root, "i", upgrade: null);
            var preview = SettingsPackage.Open(old, target, opts);
            check(preview.IsValid && preview.IsFolder && preview.IsLegacySource && preview.SourcePath == oldConfig && preview.Files.Count == 8
                  && preview["settings.json"]!.State == ConfigFileState.Changed && preview["settings.json"]!.Secrets.Contains("monitor_api_password")
                  && preview["settings.json"]!.Diff.Groups.SelectMany(g => g.Items).Any(i => i.Path == "monitor_api_password" && i.OldValue == "•••" && i.NewValue == "•••"),
                "(i) kaustaimport: paigalduse juurest leitakse programm\\ConfigData, 8 faili, saladused märgitud ja maskitud");
            var sdiff = preview["settings.json"]!;
            var mdiff = preview["machines.json"]!;
            check(sdiff.UpgradePreview && sdiff.Diff.Summary.Contains("pärast uuendust") && Fixture.SameBytes(sdiff.Content, File.ReadAllBytes(Path.Combine(oldConfig, "settings.json")))
                  && !sdiff.Diff.Groups.SelectMany(g => g.Items).Any(i => i.Kind == ConfigChangeKind.Removed && i.Path.StartsWith("cut_time_source_by_machine"))
                  && sdiff.Diff.Groups.SelectMany(g => g.Items).Any(i => i.Path == "margin_pct" && i.NewValue == "31")
                  && mdiff.Diff.Groups.SelectMany(g => g.Items).Any(i => i.Path == "hourly_rate" && i.NewValue == "123")
                  && !mdiff.Diff.Groups.SelectMany(g => g.Items).Any(i => i.Path.StartsWith("ltt_boost") && i.Kind == ConfigChangeKind.Removed),
                "(i) vana allika eelvaade näitab seisu pärast uuendust (2.7.16 võtmed ei „eemaldu”, kasutaja muudatused näha); kirjutatav sisu on vana fail");
            var r = SettingsPackage.Apply(preview, preview.DefaultSelection, target, opts);
            var ts = Fixture.Read(target, "settings.json").AsObject();
            var tm = Fixture.Read(target, "machines.json");
            check(r.Upgrade != null && r.Upgrade.Applied && (string?)ts["config_version"] == "2.7.16" && Fixture.Num(ts["margin_pct"]) == 31
                  && Fixture.Num(Fixture.Machine(tm, "disc")["hourly_rate"]) == 123 && (string?)Fixture.Machine(tm, "disc")["ltt_model"] == "boost"
                  && (string?)ts["monitor_api_password"] == "vana-parool",
                "(i) pärast rakendamist käivitus uuendus: config_version = 2.7.16, vana paigalduse väärtused alles, uued võtmed lisatud");
            check(r.ProfileChoicePending && ConfigUpgrade.IsProfileChoicePending(opts.StateFile!, target),
                "(i) päris 2.7.15 → 2.7.16 üleminek: profiilivalik ootel (dialoog avaneb)");
            var self = SettingsPackage.Open(target, target, opts);
            check(!self.IsValid && self.Errors.Any(e => e.Contains("enda ConfigData")), "(i) oma ConfigData kausta ei saa importida");
        }

        // (i) kausta valik: programmi kaust (Calculaator.deps.json, .runtimeconfig.json + ConfigData) → ConfigData; ilma seadeteta kaust → viga
        {
            string prog = Path.Combine(root, "vana-programm", "programm");
            string progConfig = Path.Combine(prog, "ConfigData");
            Fixture.CopySource(progConfig);
            File.WriteAllText(Path.Combine(prog, "Calculaator.deps.json"), "{ \"runtimeTarget\": { \"name\": \".NETCoreApp,Version=v8.0\" } }");
            File.WriteAllText(Path.Combine(prog, "Calculaator.runtimeconfig.json"), "{ \"runtimeOptions\": { \"tfm\": \"net8.0\" } }");
            string target = Path.Combine(root, "target-prog");
            Fixture.CopySource(target);
            var pv = SettingsPackage.Open(prog, target, Opts(root, "prog"));
            check(SettingsPackage.ResolveConfigFolder(prog) == progConfig && pv.IsValid && pv.SourcePath == progConfig && pv.Files.Count == 8
                  && !pv.Files.Any(f => f.FileName.Contains(".deps.") || f.FileName.Contains(".runtimeconfig.")),
                "(i) programmi kaust (deps.json + runtimeconfig.json + ConfigData) → ConfigData alamkaust, programmi JSON-faile ei pakuta");
            check(SettingsPackage.ResolveConfigFolder(Path.Combine(root, "vana-programm")) == progConfig && SettingsPackage.ResolveConfigFolder(progConfig) == progConfig,
                "(i) paigalduse juur → programm\\ConfigData; ConfigData ise → ConfigData");

            string noConfig = Path.Combine(root, "ainult-programm");
            Directory.CreateDirectory(noConfig);
            File.WriteAllText(Path.Combine(noConfig, "Calculaator.deps.json"), "{ }");
            File.WriteAllText(Path.Combine(noConfig, "Calculaator.runtimeconfig.json"), "{ }");
            var empty = SettingsPackage.Open(noConfig, target, Opts(root, "prog"));
            check(!empty.IsValid && empty.Files.Count == 0 && empty.Errors.Any(e => e.Contains("Calculaatori seadeid")),
                "(i) kaust ilma seadete failita (ainult deps/runtimeconfig) → viga, midagi ei pakuta");
        }

        // Uuenduse viga pärast lõpetatud importi: Apply ei viska, imporditud failid on kirjas, viga on tulemuses
        {
            string oldConfig = Path.Combine(root, "vana-upg", "ConfigData");
            Fixture.CopySource(oldConfig);
            var os = Fixture.Read(oldConfig, "settings.json").AsObject();
            os["margin_pct"] = 33.0;
            Fixture.Write(oldConfig, "settings.json", os);
            string target = Path.Combine(root, "target-upg");
            Directory.CreateDirectory(target);
            foreach (var f in Directory.GetFiles(Path.Combine(root, "defaults"))) File.Copy(f, Path.Combine(target, Path.GetFileName(f)));
            var opts = Opts(root, "upg", upgrade: null);
            var preview = SettingsPackage.Open(Path.Combine(root, "vana-upg"), target, opts);
            // technologies.json (importimata, uuendus ei loe) lukku pärast esimest asendatud faili: uuenduse varukoopia ebaõnnestub.
            FileStream? locked = null;
            opts.FailAfter = _ =>
            {
                locked ??= new FileStream(Path.Combine(target, "technologies.json"), FileMode.Open, FileAccess.Read, FileShare.None);
                return false;
            };
            SettingsPackageApplyResult? r = null;
            Exception? thrown = null;
            try { r = SettingsPackage.Apply(preview, new[] { "settings.json", "machines.json" }, target, opts); }
            catch (Exception ex) { thrown = ex; }
            finally { locked?.Dispose(); }
            var ts = Fixture.Read(target, "settings.json").AsObject();
            check(thrown == null && r != null && r.UpgradeFailure != null && r.Upgrade == null
                  && r.AppliedFiles.SequenceEqual(new[] { "machines.json", "settings.json" })
                  && Fixture.SameBytes(File.ReadAllBytes(Path.Combine(target, "settings.json")), preview["settings.json"]!.Content)
                  && Fixture.Num(ts["margin_pct"]) == 33 && ts["config_version"] is null,
                "uuenduse viga pärast importi: Apply ei viska, imporditud failid on kirjas, UpgradeFailure täidetud (UI laeb seaded uuesti): "
                + (thrown?.Message ?? r?.UpgradeFailure?.Message));
        }

        // ConfigDiff: sama tekst erineva JSON-põgenemisega ("OÜ" vs "OÜ") ei ole muudatus; tekst näidatakse dekodeeritult
        {
            byte[] escaped = Encoding.UTF8.GetBytes("{ \"company_name\": \"FinEst Steel O\\u00dc\", \"address\": \"J\\u00fcri\" }");
            byte[] relaxed = Encoding.UTF8.GetBytes("{ \"company_name\": \"FinEst Steel OÜ\", \"address\": \"Jüri\" }");
            var same = ConfigDiff.Compare("settings.json", escaped, relaxed);
            check(same.ChangeCount == 0 && same.Groups.Count == 0 && same.Summary == "sama sisu (erinev vorming)",
                "ConfigDiff: erinevalt põgenetud sama tekst (SettingsRepository \\u00dc vs pakett OÜ) → muudatusi pole: " + same.Summary);
            var changed = ConfigDiff.Compare("settings.json", escaped, Encoding.UTF8.GetBytes("{ \"company_name\": \"FinEst Steel AS\", \"address\": \"Jüri\" }"));
            var item = changed.Groups.SelectMany(g => g.Items).SingleOrDefault();
            check(item != null && item.Path == "company_name" && item.OldValue == "\"FinEst Steel OÜ\"" && item.NewValue == "\"FinEst Steel AS\"",
                "ConfigDiff: muutunud tekst näidatakse dekodeeritult (\"FinEst Steel OÜ\" → \"FinEst Steel AS\"): " + item?.Text);
        }

        // (j) Restore taastab baitidena; 20 viimast jääb alles
        {
            string cfg = Path.Combine(root, "restore");
            CreateSource(cfg);
            var backups = new ConfigBackups(Path.Combine(root, "restore-backups"));
            var before = Fixture.Snapshot(cfg);
            string zipPath = backups.Create(cfg, "test käsitsi");
            check(Path.GetFileName(zipPath).StartsWith("ConfigData_") && zipPath.EndsWith("_test-käsitsi.zip") == false && zipPath.EndsWith("_test-k-sitsi.zip"),
                "(j) varukoopia nimi ConfigData_<yyyyMMdd_HHmmss>_<põhjus>.zip (põhjus failinimeks puhastatud)");
            File.WriteAllText(Path.Combine(cfg, "settings.json"), "{ \"muudetud\": true }");
            File.Delete(Path.Combine(cfg, "materials.json"));
            File.WriteAllText(Path.Combine(cfg, "ltt_lst.json"), "{ }");
            var restored = backups.Restore(zipPath, cfg);
            var after = Fixture.Snapshot(cfg);
            check(before.All(kv => after.TryGetValue(kv.Key, out var b) && Fixture.SameBytes(b, kv.Value)) && restored.RestoredFiles.Count == before.Count,
                "(j) Restore taastab kõik failid baitidena (ka kustutatud materials.json)");
            check(File.Exists(restored.PreRestoreBackup) && restored.PreRestoreBackup.Contains("_pre-restore") && restored.KeptFiles.SequenceEqual(new[] { "ltt_lst.json" })
                  && !after.Keys.Any(k => k.Contains(".backup_")),
                "(j) enne taastamist pre-restore varukoopia; varukoopias puuduv kohalik fail jääb alles; .backup_ faile ei jää");
            var list = backups.List();
            check(list.Count == 2 && list[0].Reason == "pre-restore" && list[1].Reason == "test-k-sitsi" && backups.Latest("test käsitsi")?.Path == zipPath,
                "(j) List: uusim enne, põhjus failinimest; Latest põhjuse järgi");
            for (int i = 0; i < 22; i++) backups.Create(cfg, "seeria");
            check(backups.List().Count == ConfigBackups.Keep && Directory.GetFiles(backups.Directory, "*.zip").Length == 20,
                "(j) alles jääb 20 viimast varukoopiat");
        }

        // Validaatorite register ja mitme faili tehing
        {
            string target = Path.Combine(root, "target-v");
            Fixture.CopySource(target);
            string a = Path.Combine(root, "src-v");
            CreateSource(a);
            File.WriteAllText(Path.Combine(a, "human_factor.json"), "{ \"schema\": \"muu\" }");
            File.WriteAllText(Path.Combine(a, "sheet_formats.json"), "[ 1, 2 ");
            var m = Fixture.Read(a, "machines.json");
            Fixture.Machine(m, "disc")["hourly_rate"] = "palju";
            Fixture.Write(a, "machines.json", m);
            var pv = SettingsPackage.Open(a, target, Opts(root, "v"));
            check(!pv["human_factor.json"]!.IsSelectable && !pv["machines.json"]!.IsSelectable && pv["machines.json"]!.Issues.Any(i => i.Message.Contains("hourly_rate"))
                  && !pv["human_factor.json"]!.DefaultSelected && pv["settings.json"]!.IsSelectable,
                "vaikimisi validaatorid: human_factor schema ≠ finest.human_factor ja machines.json tekst-arv = viga, fail ei ole valitav");
            check(pv["sheet_formats.json"] is null || !pv["sheet_formats.json"]!.IsSelectable,
                "muu fail: vigane JSON → ei ole valitav");
            bool threw = false;
            try { SettingsPackage.Apply(pv, new[] { "human_factor.json" }, target, Opts(root, "v")); } catch (InvalidOperationException) { threw = true; }
            check(threw, "vigast faili ei saa rakendada (Apply keeldub)");
            SettingsPackage.RegisterValidator("human_factor.json", json => json.Contains("\"muu\"")
                ? Array.Empty<ValidationIssue>() : new[] { new ValidationIssue(Severity.Error, "human_factor.json", "test") });
            var pv2 = SettingsPackage.Open(a, target, Opts(root, "v"));
            check(pv2["human_factor.json"]!.IsSelectable, "RegisterValidator asendab human_factor.json validaatori (laine 2 täisvalidaator)");
            SettingsPackage.RegisterValidator("human_factor.json", SettingsPackage.ValidateHumanFactorSchema);

            string tx = Path.Combine(root, "tx");
            Directory.CreateDirectory(tx);
            File.WriteAllText(Path.Combine(tx, "a.json"), "A");
            var txBefore = Fixture.Snapshot(tx);
            threw = false;
            try
            {
                ConfigFileExchange.ReplaceFiles(new[]
                {
                    new KeyValuePair<string, byte[]>(Path.Combine(tx, "a.json"), Encoding.UTF8.GetBytes("A2")),
                    new KeyValuePair<string, byte[]>(Path.Combine(tx, "b.json"), Encoding.UTF8.GetBytes("B")),
                }, afterEach: p => { if (p.EndsWith("b.json")) throw new IOException("test"); });
            }
            catch (IOException) { threw = true; }
            var txAfter = Fixture.Snapshot(tx);
            check(threw && txAfter.Count == 1 && Fixture.SameBytes(txAfter["a.json"], txBefore["a.json"]),
                "ConfigFileExchange.ReplaceFiles: viga → asendatud fail taastatud, uus fail kustutatud, .backup_ ei jää");
            var ok = ConfigFileExchange.ReplaceFiles(new[] { new KeyValuePair<string, byte[]>(Path.Combine(tx, "a.json"), Encoding.UTF8.GetBytes("A3")) }, keepBackups: false);
            check(File.ReadAllText(Path.Combine(tx, "a.json")) == "A3" && Directory.GetFiles(tx).Length == 1 && ok.Count == 1,
                "ConfigFileExchange.ReplaceFiles keepBackups=false: .backup_ koopia kustutatakse");
        }
    }
}
