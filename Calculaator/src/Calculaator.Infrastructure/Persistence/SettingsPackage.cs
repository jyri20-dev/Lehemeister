using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace FinestSteelCalculator.Infrastructure.Persistence;

/// <summary>
/// 2.7.16 seadete pakett (D6, spetsifikatsioon ptk 4.3): kogu seadistuse eksport zip-failina ja import paketist või vana
/// paigalduse <c>ConfigData</c> kaustast – eelvaade (<see cref="Open"/>: olek uus / muutub / sama, <see cref="ConfigDiff"/>,
/// kontroll), varukoopia (<c>pre-import</c>) ja asendus ühe tehinguna (<see cref="Apply"/>: kõik või mitte midagi).
/// Paketis ei ole kunagi saladusi (<c>server.json</c>, <c>monitor_api_password</c>, <c>monitor_api_username</c>, iga võti
/// mustriga <c>/password|secret|token|api_key/i</c>). Tehnoloogiatabelid ja kliendid on valikulised (vaikimisi väljas).
/// Faili kontroll käib validaatorite registri kaudu (<see cref="RegisterValidator"/>; laine 2 registreerib human_factor.json
/// täisvalidaatori).
/// </summary>
public static class SettingsPackage
{
    public const string ConfigFolder = "config/";
    public const string AssetsFolder = "assets/";
    public const string SettingsFile = "settings.json";
    public const string MaterialsFile = "materials.json";
    public const string ClientsFile = "clients.json";
    public const string ServerFile = "server.json";
    public const string HumanFactorFile = "human_factor.json";
    public const string LogoPathKey = "company_logo_path";

    /// <summary>Tehnoloogiatabelid (TRUMPF/Bystronic, proprietaarne): linnuke „Tehnoloogiatabelid”, vaikimisi väljas.</summary>
    public static IReadOnlyList<string> TechnologyTableFiles => ConfigDiff.TableFiles;

    /// <summary>Asenduse järjekord; ülejäänud failid pärast neid tähestiku järgi.</summary>
    public static readonly IReadOnlyList<string> ApplyOrder = new[]
    {
        MaterialsFile, "machines.json", HumanFactorFile, "technologies.json", "cut_time_calibration.json", SettingsFile,
    };

    /// <summary><c>%LOCALAPPDATA%\FinestSteelCalculator\assets</c> (imporditud logo).</summary>
    public static string DefaultAssetsDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FinestSteelCalculator", "assets");

    // ── Validaatorite register ─────────────────────────────────────────────

    private static readonly object ValidatorLock = new();
    private static readonly Dictionary<string, Func<string, IReadOnlyList<ValidationIssue>>> Validators = new(StringComparer.OrdinalIgnoreCase)
    {
        [SettingsFile] = json => ConfigValidator.ValidateSettingsJson(json),
        ["machines.json"] = json => ConfigValidator.ValidateMachinesJson(json),
        [HumanFactorFile] = ValidateHumanFactorSchema,
    };

    /// <summary>Faili validaator impordi eelvaatele (asendab olemasoleva). Error = faili ei saa valida. Vaikimisi:
    /// settings.json → <see cref="ConfigValidator.ValidateSettingsJson"/>, machines.json →
    /// <see cref="ConfigValidator.ValidateMachinesJson"/>, human_factor.json → <c>schema == "finest.human_factor"</c>,
    /// muud failid → JSON-i parsimine.</summary>
    public static void RegisterValidator(string fileName, Func<string, IReadOnlyList<ValidationIssue>> validator)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentNullException.ThrowIfNull(validator);
        lock (ValidatorLock) Validators[fileName.Trim()] = validator;
    }

    /// <summary>Faili kontroll registri järgi (validaatori erind = Error).</summary>
    public static IReadOnlyList<ValidationIssue> Validate(string fileName, string json)
    {
        Func<string, IReadOnlyList<ValidationIssue>>? validator;
        lock (ValidatorLock) Validators.TryGetValue(fileName, out validator);
        try { return validator != null ? validator(json) : ValidateJsonParse(fileName, json); }
        catch (Exception ex) { return new[] { new ValidationIssue(Severity.Error, fileName, $"Kontroll ebaõnnestus: {ex.Message}") }; }
    }

    private static IReadOnlyList<ValidationIssue> ValidateJsonParse(string fileName, string json)
    {
        try
        {
            using var _ = JsonDocument.Parse(json);
            return Array.Empty<ValidationIssue>();
        }
        catch (JsonException ex) { return new[] { new ValidationIssue(Severity.Error, fileName, $"Vigane JSON: {ex.Message}") }; }
    }

    /// <summary>human_factor.json vähim kontroll (täisvalidaatori registreerib laine 2): JSON-objekt ja
    /// <c>schema == "finest.human_factor"</c>.</summary>
    public static IReadOnlyList<ValidationIssue> ValidateHumanFactorSchema(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                return new[] { new ValidationIssue(Severity.Error, HumanFactorFile, "Juur peab olema objekt") };
            if (!doc.RootElement.TryGetProperty("schema", out var s) || s.ValueKind != JsonValueKind.String || s.GetString() != "finest.human_factor")
                return new[] { new ValidationIssue(Severity.Error, HumanFactorFile, "schema peab olema \"finest.human_factor\"") };
            return Array.Empty<ValidationIssue>();
        }
        catch (JsonException ex) { return new[] { new ValidationIssue(Severity.Error, HumanFactorFile, $"Vigane JSON: {ex.Message}") }; }
    }

    // ── Eksport ────────────────────────────────────────────────────────────

    /// <summary>Faili vaikimisi nimi: <c>Calculaator_seaded_&lt;arvuti&gt;_&lt;yyyyMMdd_HHmm&gt;.zip</c>.</summary>
    public static string DefaultFileName(string? computer = null, DateTime? now = null)
    {
        string pc = new string((computer ?? Environment.MachineName).Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '-').ToArray());
        return $"Calculaator_seaded_{(pc.Length == 0 ? "arvuti" : pc)}_{(now ?? DateTime.Now).ToString("yyyyMMdd_HHmm", CultureInfo.InvariantCulture)}.zip";
    }

    public static string KindOf(string fileName) => fileName.ToLowerInvariant() switch
    {
        SettingsFile => "settings",
        "machines.json" => "machines",
        MaterialsFile => "materials",
        HumanFactorFile => "human_factor",
        "technologies.json" => "technologies",
        "cut_time_calibration.json" => "cut_time_calibration",
        ClientsFile => "clients",
        var n when ConfigDiff.TableFiles.Contains(n) => "technology_table",
        _ => "config",
    };

    /// <summary>Pakib <paramref name="configDir"/> kõik <c>*.json</c> failid (valikute järgi) zip-i <paramref name="zipPath"/>:
    /// <c>manifest.json</c>, <c>config\*.json</c>, logo <c>assets\logo.&lt;ext&gt;</c>. Saladused eemaldatakse ja loetletakse
    /// manifesti <c>excluded[]</c>-is; <c>company_logo_path</c> asendub paketi teega. Zip kirjutatakse ajutisse faili ja
    /// nimetatakse ümber (poolikut paketti ei teki).</summary>
    public static SettingsPackageExportResult Export(string configDir, SettingsPackageExportOptions? options, string zipPath)
    {
        options ??= new SettingsPackageExportOptions();
        if (!Directory.Exists(configDir)) throw new DirectoryNotFoundException($"ConfigData kausta ei ole: {configDir}");
        var result = new SettingsPackageExportResult { ZipPath = zipPath };
        var manifest = new SettingsPackageManifest
        {
            AppVersion = options.AppVersion ?? EntryVersion(),
            CreatedAt = (options.Now ?? DateTime.Now).ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture),
            Source = options.Source ?? Environment.MachineName,
            Options = new SettingsPackageManifestOptions
            {
                Materials = options.IncludeMaterials, TechnologyTables = options.IncludeTechnologyTables, Clients = options.IncludeClients,
            },
        };
        var payload = new List<(string Path, byte[] Bytes, string Kind)>();
        var skippedTables = new List<string>();
        foreach (var file in Directory.GetFiles(configDir, "*.json").OrderBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase))
        {
            string name = Path.GetFileName(file);
            string lower = name.ToLowerInvariant();
            if (lower == ServerFile) { manifest.Excluded.Add(ServerFile); continue; }
            if (ConfigDiff.TableFiles.Contains(lower) && !options.IncludeTechnologyTables) { manifest.Excluded.Add(name); skippedTables.Add(name); continue; }
            if (lower == MaterialsFile && !options.IncludeMaterials) { manifest.Excluded.Add(name); continue; }
            if (lower == ClientsFile && !options.IncludeClients) { manifest.Excluded.Add(name); continue; }

            byte[] bytes = File.ReadAllBytes(file);
            JsonNode? node;
            try { node = ConfigJson.Parse(bytes); }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException)
            {
                manifest.Excluded.Add(name);
                result.Warnings.Add($"{name} on vigane JSON ja jäeti paketist välja ({ex.Message})");
                continue;
            }
            bool changed = false;
            if (node != null)
            {
                var removed = RemoveSecrets(node, "");
                foreach (var key in removed) manifest.Excluded.Add($"{name}:{key}");
                changed = removed.Count > 0;
            }
            if (lower == SettingsFile && node is JsonObject settings && ConfigUpgrade.Str(settings, LogoPathKey) is { Length: > 0 } logoPath)
            {
                string? logoFile = ResolveLogo(logoPath, configDir);
                if (logoFile != null)
                {
                    string ext = Path.GetExtension(logoFile).ToLowerInvariant();
                    string packagePath = AssetsFolder + "logo" + ext;
                    payload.Add((packagePath, File.ReadAllBytes(logoFile), "logo"));
                    settings[LogoPathKey] = packagePath;
                    changed = true;
                }
                else result.Warnings.Add($"Firma logo faili ei leitud ({logoPath}) – logo ei ole paketis");
            }
            if (changed && node != null) bytes = ConfigJson.ToBytes(node);
            payload.Add((ConfigFolder + name, bytes, KindOf(name)));
            result.IncludedFiles.Add(name);
        }
        if (skippedTables.Count > 0)
            result.Warnings.Add($"Tehnoloogiatabelid jäid paketist välja ({string.Join(", ", skippedTables)}): teises arvutis on lõikeajad "
                                + "erinevad, kuni need tabelid seal olemas on (LTT import, tools\\LttFromLst, tools\\BySoftParCache).");
        manifest.Warnings.AddRange(result.Warnings);
        foreach (var (path, bytes, kind) in payload)
            manifest.Files.Add(new SettingsPackageManifestFile { Path = path, Kind = kind, Sha256 = Sha256(bytes), Bytes = bytes.LongLength });

        string full = Path.GetFullPath(zipPath);
        Directory.CreateDirectory(Path.GetDirectoryName(full) ?? ".");
        string tmp = full + ".tmp";
        try
        {
            using (var stream = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                WriteEntry(zip, SettingsPackageManifest.FileName, ConfigFileExchange.Utf8NoBom.GetBytes(manifest.ToJson()));
                foreach (var (path, bytes, _) in payload) WriteEntry(zip, path, bytes);
            }
            File.Move(tmp, full, overwrite: true);
        }
        catch
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { /* ajutine fail jääb */ }
            throw;
        }
        result.Manifest = manifest;
        return result;
    }

    private static void WriteEntry(ZipArchive zip, string path, byte[] bytes)
    {
        var entry = zip.CreateEntry(path, CompressionLevel.Optimal);
        using var s = entry.Open();
        s.Write(bytes, 0, bytes.Length);
    }

    /// <summary>Eemaldab saladuste võtmed (igal tasemel); tagastab eemaldatud võtmete teed.</summary>
    public static List<string> RemoveSecrets(JsonNode node, string prefix)
    {
        var removed = new List<string>();
        switch (node)
        {
            case JsonObject o:
                foreach (var key in o.Select(kv => kv.Key).ToList())
                {
                    string path = prefix.Length == 0 ? key : prefix + "." + key;
                    if (ConfigDiff.IsSecretKey(key)) { o.Remove(key); removed.Add(path); }
                    else if (o[key] is { } child) removed.AddRange(RemoveSecrets(child, path));
                }
                break;
            case JsonArray a:
                for (int i = 0; i < a.Count; i++)
                    if (a[i] is { } child) removed.AddRange(RemoveSecrets(child, $"{prefix}[{i}]"));
                break;
        }
        return removed;
    }

    /// <summary>Saladuste võtmete teed (eemaldamata).</summary>
    public static List<string> FindSecrets(JsonNode node) => RemoveSecrets(node.DeepClone(), "");

    private static string? ResolveLogo(string logoPath, string configDir)
    {
        try
        {
            if (Path.IsPathRooted(logoPath)) return File.Exists(logoPath) ? logoPath : null;
            string inConfig = Path.Combine(configDir, logoPath);
            if (File.Exists(inConfig)) return inConfig;
            return File.Exists(logoPath) ? Path.GetFullPath(logoPath) : null;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException) { return null; }
    }

    public static string Sha256(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private static string EntryVersion()
    {
        var asm = Assembly.GetEntryAssembly();
        string? info = asm?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion?.Split('+')[0];
        return !string.IsNullOrWhiteSpace(info) ? info : asm?.GetName().Version?.ToString(3) ?? string.Empty;
    }

    // ── Eelvaade ───────────────────────────────────────────────────────────

    /// <summary>Paketi (<c>.zip</c>) või vana paigalduse kausta (<c>ConfigData</c>; ka paigalduse juurkaust või programmi kaust, kus on
    /// <c>ConfigData</c> või <c>programm\ConfigData</c> – <see cref="ResolveConfigFolder"/>) eelvaade praeguse <paramref name="configDir"/> vastu: iga faili olek
    /// uus / muutub / sama, <see cref="ConfigDiff"/>, kontroll (vigane fail ei ole valitav). Paketil kontrollitakse
    /// manifesti, vormingut, skeemi (uuem → keeldumine) ja SHA-256; vea korral on <see cref="PackagePreview.Errors"/> täis ja
    /// faile ei pakuta. Midagi ei kirjutata.</summary>
    public static PackagePreview Open(string path, string configDir, SettingsPackageOptions? options = null)
    {
        options ??= new SettingsPackageOptions();
        var preview = new PackagePreview { SourcePath = path, Options = options };
        var incoming = new List<(string Name, byte[] Bytes)>();
        if (Directory.Exists(path))
        {
            preview.IsFolder = true;
            preview.IsLegacySource = true;
            string folder = ResolveConfigFolder(path);
            preview.SourcePath = folder;
            if (ConfigUpgrade.SameDir(folder, configDir))
            {
                preview.Errors.Add("Valitud kaust on selle paigalduse enda ConfigData – vali vana paigalduse ConfigData kaust");
                return preview;
            }
            if (!IsConfigFolder(folder))
            {
                preview.Errors.Add($"Kaustas ei ole Calculaatori seadeid ({string.Join(", ", ConfigMarkerFiles)}) ega alamkausta ConfigData / "
                                   + $"programm\\ConfigData: {folder} – vali vana paigalduse kaust, selle programm- või ConfigData kaust");
                return preview;
            }
            var files = Directory.GetFiles(folder, "*.json").Where(f => !IsProgramJson(f))
                .OrderBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase).ToList();
            foreach (var f in files)
            {
                string name = Path.GetFileName(f);
                if (string.Equals(name, ServerFile, StringComparison.OrdinalIgnoreCase)) { preview.Warnings.Add("server.json jäeti välja (serveri seadistus ei kuulu seadete hulka)"); continue; }
                incoming.Add((name, File.ReadAllBytes(f)));
            }
            if (incoming.Count == 0)
            {
                preview.Errors.Add($"Kaustas ei ole ühtegi .json seadete faili: {folder}");
                return preview;
            }
        }
        else if (File.Exists(path))
        {
            if (!ReadPackage(path, preview, incoming)) return preview;
        }
        else
        {
            preview.Errors.Add($"Faili ega kausta ei ole: {path}");
            return preview;
        }

        string assetsDir = options.AssetsDir ?? DefaultAssetsDir;
        foreach (var (name, bytes) in incoming)
        {
            var entry = new PackageFileEntry { FileName = name, Kind = KindOf(name), SourceBytes = bytes, Content = bytes };
            string target = Path.Combine(configDir, name);
            byte[]? current = File.Exists(target) ? File.ReadAllBytes(target) : null;
            JsonNode? node = null;
            try { node = ConfigJson.Parse(bytes); }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException) { /* validaator annab vea */ }
            if (node != null)
            {
                entry.Secrets.AddRange(FindSecrets(node));
                if (string.Equals(name, SettingsFile, StringComparison.OrdinalIgnoreCase) && node is JsonObject settings)
                {
                    bool changed = false;
                    // Paketi logo: company_logo_path "assets/logo.png" → kasutaja profiili assets kaust.
                    if (!preview.IsFolder && preview.Logo != null && ConfigUpgrade.Str(settings, LogoPathKey) is { } lp
                        && lp.StartsWith(AssetsFolder, StringComparison.OrdinalIgnoreCase))
                    {
                        preview.LogoTargetPath = Path.Combine(assetsDir, "logo" + preview.LogoExtension);
                        settings[LogoPathKey] = preview.LogoTargetPath;
                        changed = true;
                    }
                    // Paketis saladusi pole: selle arvuti saladused (Monitori API kasutaja/parool) jäävad alles.
                    if (current != null && TryParseObject(current) is { } currentSettings)
                        foreach (var (key, value) in currentSettings.ToList())
                            if (ConfigDiff.IsSecretKey(key) && !settings.ContainsKey(key))
                            {
                                settings[key] = value?.DeepClone();
                                entry.PreservedSecrets.Add(key);
                                changed = true;
                            }
                    if (changed) entry.Content = ConfigJson.ToBytes(settings);
                    if (preview.IsFolder || ConfigUpgrade.ParseVersion(ConfigUpgrade.Str(settings, ConfigUpgrade.ConfigVersionKey)) is not { } v
                        || v < ConfigUpgrade.ParseVersion(ConfigUpgrade.TargetVersion)!)
                        preview.IsLegacySource = true;
                }
            }
            string text = Encoding.UTF8.GetString(StripBom(entry.Content));
            entry.Issues.AddRange(Validate(name, text));
            entry.Diff = ConfigDiff.Compare(name, current, entry.Content);
            entry.State = entry.Diff.State;
            entry.DefaultSelected = entry.IsSelectable && entry.State != ConfigFileState.Same;
            if (entry.HasErrors) entry.Note = "vigane – ei saa importida";
            else if (entry.Secrets.Count > 0) entry.Note = $"saladused: {string.Join(", ", entry.Secrets)}";
            preview.Files.Add(entry);
        }
        if (!preview.IsFolder && preview.Manifest != null
            && ConfigUpgrade.ParseVersion(preview.Manifest.AppVersion) is { } appVersion && appVersion < ConfigUpgrade.ParseVersion(ConfigUpgrade.TargetVersion)!)
            preview.IsLegacySource = true;
        if (preview.IsLegacySource && (options.RunUpgrade ?? true)) PreviewUpgrade(preview, configDir, options.DefaultsDir ?? ConfigUpgrade.DefaultsDir);
        return preview;
    }

    /// <summary>Vana allika eelvaade näitab lõpptulemust: settings/machines/cut_time_calibration võrreldakse praegusega pärast
    /// konfiguratsiooni uuendust (muidu paistaks 2.7.16 uued võtmed „eemalduvat”, kuigi uuendus lisab need kohe tagasi).
    /// Kirjutatav sisu jääb vana fail – uuendus käib pärast asendust (<see cref="Apply"/>). Simulatsioon ajutises kaustas.</summary>
    private static void PreviewUpgrade(PackagePreview preview, string configDir, string defaultsDir)
    {
        if (!Directory.Exists(defaultsDir)) return;
        var names = new[] { SettingsFile, "machines.json", "cut_time_calibration.json" };
        var entries = names.Select(n => preview[n]).Where(e => e != null && e.IsSelectable).ToList();
        if (entries.Count == 0) return;
        string temp = Path.Combine(Path.GetTempPath(), "calculaator-preview-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(temp);
            foreach (var n in names)
            {
                var e = preview[n];
                if (e != null && e.IsSelectable) File.WriteAllBytes(Path.Combine(temp, n), e.Content);
                else if (File.Exists(Path.Combine(configDir, n))) File.Copy(Path.Combine(configDir, n), Path.Combine(temp, n));
            }
            var plan = ConfigUpgrade.Plan(temp, defaultsDir, force: true);
            foreach (var e in entries)
            {
                string? upgraded = plan.NewText(e!.FileName);
                if (upgraded == null) continue;
                string target = Path.Combine(configDir, e.FileName);
                byte[]? current = File.Exists(target) ? File.ReadAllBytes(target) : null;
                e.Diff = ConfigDiff.Compare(e.FileName, current, ConfigFileExchange.Utf8NoBom.GetBytes(upgraded));
                e.Diff.Summary += " (pärast uuendust 2.7.16)";
                e.State = e.Diff.State;
                e.DefaultSelected = e.IsSelectable && e.State != ConfigFileState.Same;
                e.UpgradePreview = true;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            preview.Warnings.Add($"Uuenduse eelvaadet ei saanud teha ({ex.Message}) – muudatused on näidatud enne uuendust");
        }
        finally
        {
            try { Directory.Delete(temp, recursive: true); } catch { /* ajutine kaust jääb */ }
        }
    }

    /// <summary>Calculaatori seadete failid, mille järgi kaust tunnistatakse <c>ConfigData</c>-ks (vähemalt üks peab olemas olema).</summary>
    public static readonly IReadOnlyList<string> ConfigMarkerFiles = new[] { SettingsFile, "machines.json", MaterialsFile };

    /// <summary>Kas kaustas on Calculaatori seadete fail (<see cref="ConfigMarkerFiles"/>).</summary>
    public static bool IsConfigFolder(string folder)
        => Directory.Exists(folder) && ConfigMarkerFiles.Any(f => File.Exists(Path.Combine(folder, f)));

    /// <summary>Programmi enda JSON-failid (<c>*.deps.json</c>, <c>*.runtimeconfig.json</c>, <c>*.runtimeconfig.dev.json</c>) ei ole
    /// seadete failid.</summary>
    public static bool IsProgramJson(string fileName)
    {
        string n = Path.GetFileName(fileName);
        return n.EndsWith(".deps.json", StringComparison.OrdinalIgnoreCase)
               || n.EndsWith(".runtimeconfig.json", StringComparison.OrdinalIgnoreCase)
               || n.EndsWith(".runtimeconfig.dev.json", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Kaust, kus seadete failid on. Enne vaadatakse alamkaustu <c>ConfigData</c> ja <c>programm\ConfigData</c> (valitud
    /// võib olla paigalduse juur või programmi kaust <c>programm</c>, kus on ka <c>Calculaator.deps.json</c> ja
    /// <c>Calculaator.runtimeconfig.json</c>), siis valitud kausta ennast; arvesse läheb ainult kaust, kus on Calculaatori seadete fail
    /// (<see cref="ConfigMarkerFiles"/>). Leidmata → valitud kaust (<see cref="Open"/> annab vea).</summary>
    public static string ResolveConfigFolder(string folder)
    {
        foreach (var sub in new[] { "ConfigData", Path.Combine("programm", "ConfigData") })
        {
            string candidate = Path.Combine(folder, sub);
            if (IsConfigFolder(candidate)) return candidate;
        }
        return folder;
    }

    private static bool ReadPackage(string zipPath, PackagePreview preview, List<(string Name, byte[] Bytes)> incoming)
    {
        Dictionary<string, byte[]> entries;
        try
        {
            entries = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            using var zip = ZipFile.OpenRead(zipPath);
            foreach (var e in zip.Entries)
            {
                if (e.FullName.EndsWith("/", StringComparison.Ordinal) || e.Name.Length == 0) continue;
                using var s = e.Open();
                using var ms = new MemoryStream();
                s.CopyTo(ms);
                entries[e.FullName.Replace('\\', '/')] = ms.ToArray();
            }
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            preview.Errors.Add($"Faili ei saa lugeda zip-paketina: {ex.Message}");
            return false;
        }
        if (!entries.TryGetValue(SettingsPackageManifest.FileName, out var manifestBytes))
        {
            preview.Errors.Add("manifest.json puudub – see ei ole Calculaatori seadete pakett");
            return false;
        }
        var manifest = SettingsPackageManifest.Parse(Encoding.UTF8.GetString(StripBom(manifestBytes)), preview.Errors);
        preview.Manifest = manifest;
        if (manifest == null || preview.Errors.Count > 0) return false;
        preview.SourceVersion = manifest.AppVersion;

        var listed = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { SettingsPackageManifest.FileName };
        var files = new List<(string Name, byte[] Bytes)>();
        foreach (var f in manifest.Files)
        {
            string p = (f.Path ?? string.Empty).Replace('\\', '/');
            if (!listed.Add(p)) { preview.Errors.Add($"manifest.json: fail kordub ({p})"); continue; }
            bool config = p.StartsWith(ConfigFolder, StringComparison.OrdinalIgnoreCase), asset = p.StartsWith(AssetsFolder, StringComparison.OrdinalIgnoreCase);
            string rest = config ? p[ConfigFolder.Length..] : asset ? p[AssetsFolder.Length..] : string.Empty;
            if ((!config && !asset) || rest.Length == 0 || rest.Contains('/') || rest.Contains("..") || rest.Contains(':'))
            {
                preview.Errors.Add($"manifest.json: lubamatu failitee „{f.Path}”");
                continue;
            }
            if (!entries.TryGetValue(p, out var bytes))
            {
                preview.Errors.Add($"Paketist puudub manifestis nimetatud fail {p}");
                continue;
            }
            if (bytes.LongLength != f.Bytes || !string.Equals(Sha256(bytes), f.Sha256?.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                preview.Errors.Add($"Kontrollsumma ei klapi: {p} – pakett on muudetud või rikutud");
                continue;
            }
            if (config)
            {
                if (string.Equals(rest, ServerFile, StringComparison.OrdinalIgnoreCase)) { preview.Warnings.Add("server.json jäeti välja"); continue; }
                files.Add((rest, bytes));
            }
            else if (rest.StartsWith("logo", StringComparison.OrdinalIgnoreCase))
            {
                preview.Logo = bytes;
                preview.LogoExtension = Path.GetExtension(rest).ToLowerInvariant();
            }
        }
        foreach (var extra in entries.Keys.Where(k => !listed.Contains(k)))
            preview.Warnings.Add($"Paketis on fail, mida manifest ei nimeta – jäeti vahele: {extra}");
        if (preview.Errors.Count > 0) return false;
        incoming.AddRange(files);
        return true;
    }

    // ── Rakendamine ────────────────────────────────────────────────────────

    /// <summary>Kirjutab valitud failid: 1) varukoopia (<c>pre-import</c>); 2) asendus <see cref="ConfigFileExchange"/>-ga
    /// järjekorras materials → machines → human_factor → technologies → cut_time_calibration → settings → muud; 3) vea korral
    /// taastatakse kõik (ka logo); 4) vana paigalduse kausta või vana paketi järel käivitub kohe
    /// <see cref="ConfigUpgrade.RunForced"/>. Vigast faili ei kirjutata (erind). Erind tähendab alati, et seaded jäid muutmata;
    /// uuenduse viga pärast lõpetatud importi ei viska, vaid on <see cref="SettingsPackageApplyResult.UpgradeFailure"/>-is.</summary>
    public static SettingsPackageApplyResult Apply(PackagePreview preview, IEnumerable<string> selectedFiles, string configDir,
        SettingsPackageOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(preview);
        options ??= preview.Options;
        if (!preview.IsValid)
            throw new InvalidOperationException("Paketti ei saa importida: " + string.Join("; ", preview.Errors));
        var selected = new HashSet<string>(selectedFiles ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
        var chosen = preview.Files.Where(f => selected.Contains(f.FileName)).ToList();
        var invalid = chosen.Where(f => !f.IsSelectable).Select(f => f.FileName).ToList();
        if (invalid.Count > 0)
            throw new InvalidOperationException("Vigaseid faile ei saa importida: " + string.Join(", ", invalid));
        var result = new SettingsPackageApplyResult();
        if (chosen.Count == 0) return result;

        Directory.CreateDirectory(configDir);
        result.BackupZip = new ConfigBackups(options.BackupsDir).Create(configDir, "pre-import");

        int Rank(string name)
        {
            int i = ApplyOrder.ToList().FindIndex(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase));
            return i < 0 ? ApplyOrder.Count : i;
        }
        var ordered = chosen.OrderBy(f => Rank(f.FileName)).ThenBy(f => f.FileName, StringComparer.OrdinalIgnoreCase).ToList();

        // Logo enne faile (settings.json viitab sellele); vea korral taastatakse eelmine logo.
        byte[]? previousLogo = null;
        bool logoWritten = false;
        string? logoTarget = null;
        if (preview.Logo != null && preview.LogoTargetPath != null && chosen.Any(f => string.Equals(f.FileName, SettingsFile, StringComparison.OrdinalIgnoreCase)))
        {
            logoTarget = preview.LogoTargetPath;
            previousLogo = File.Exists(logoTarget) ? File.ReadAllBytes(logoTarget) : null;
            Directory.CreateDirectory(Path.GetDirectoryName(logoTarget) ?? ".");
            File.WriteAllBytes(logoTarget, preview.Logo);
            logoWritten = true;
        }
        try
        {
            var files = ordered.Select(f => new KeyValuePair<string, byte[]>(Path.Combine(configDir, f.FileName), f.Content)).ToList();
            ConfigFileExchange.ReplaceFiles(files, keepBackups: true, afterEach: target =>
            {
                string name = Path.GetFileName(target);
                if (options.FailAfter?.Invoke(name) == true)
                    throw new IOException($"Süstitud viga pärast faili {name} (test)");
            });
        }
        catch
        {
            if (logoWritten && logoTarget != null)
            {
                try
                {
                    if (previousLogo != null) File.WriteAllBytes(logoTarget, previousLogo);
                    else File.Delete(logoTarget);
                }
                catch { /* logo jääb, settings.json on taastatud */ }
            }
            throw;
        }
        result.AppliedFiles.AddRange(ordered.Select(f => f.FileName));
        result.LogoPath = logoWritten ? logoTarget : null;

        // Import on siin juba kirjutatud (tehing lõpetatud): uuenduse viga ei tohi paista impordi veana – see läheb tulemusse
        // (UpgradeFailure) ja kutsuja laeb konfiguratsiooni ikkagi uuesti. Uuendus ise on kõik-või-mitte-midagi (varukoopia enne,
        // ReplaceFiles taastab), seega viga jätab imporditud failid alles.
        if (options.RunUpgrade ?? preview.IsLegacySource)
        {
            try { result.Upgrade = ConfigUpgrade.RunForced(configDir, options.DefaultsDir, options.BackupsDir, options.StateFile); }
            catch (Exception ex) { result.UpgradeFailure = ex; }
        }
        return result;
    }

    private static JsonObject? TryParseObject(byte[] bytes)
    {
        try { return ConfigJson.Parse(bytes) as JsonObject; }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException) { return null; }
    }

    private static byte[] StripBom(byte[] bytes)
        => bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? bytes[3..] : bytes;
}

/// <summary>Ekspordi valikud (Seaded → „Server ja failid” linnukesed).</summary>
public sealed class SettingsPackageExportOptions
{
    /// <summary>„Materjalid ja hinnad” (materials.json), vaikimisi sees (hinnad on ärisaladus, K15).</summary>
    public bool IncludeMaterials { get; set; } = true;
    /// <summary>„Tehnoloogiatabelid (TRUMPF/Bystronic, proprietaarne)”: cutting_parameters, trutops_rules, ltt_lst, bysoft_par;
    /// vaikimisi väljas.</summary>
    public bool IncludeTechnologyTables { get; set; }
    /// <summary>„Kliendid” (clients.json), vaikimisi väljas.</summary>
    public bool IncludeClients { get; set; }
    /// <summary>Manifesti <c>app_version</c> (null = käivitatava programmi versioon).</summary>
    public string? AppVersion { get; set; }
    /// <summary>Manifesti <c>source</c> (null = arvuti nimi).</summary>
    public string? Source { get; set; }
    public DateTime? Now { get; set; }
}

public sealed class SettingsPackageExportResult
{
    public string ZipPath { get; init; } = string.Empty;
    public SettingsPackageManifest Manifest { get; set; } = new();
    public List<string> IncludedFiles { get; } = new();
    /// <summary>Hoiatused (tehnoloogiatabelid välja jäetud, logo puudub, vigane fail).</summary>
    public List<string> Warnings { get; } = new();
}

/// <summary>Impordi valikud; kõik kaustad on testides seatavad.</summary>
public sealed class SettingsPackageOptions
{
    /// <summary>Varukoopiate kaust (null = <see cref="ConfigBackups.DefaultDirectory"/>).</summary>
    public string? BackupsDir { get; set; }
    /// <summary>Imporditud logo kaust (null = <see cref="SettingsPackage.DefaultAssetsDir"/>).</summary>
    public string? AssetsDir { get; set; }
    /// <summary>Tarnitud vaikefailid uuenduseks (null = <see cref="ConfigUpgrade.DefaultsDir"/>).</summary>
    public string? DefaultsDir { get; set; }
    /// <summary><c>upgrade_state.json</c> (null = <see cref="ConfigUpgrade.StateFilePath"/>).</summary>
    public string? StateFile { get; set; }
    /// <summary>null = uuendus käivitub vana paigalduse kausta või vana paketi järel; true/false sunnib.</summary>
    public bool? RunUpgrade { get; set; }
    /// <summary>Testi süstitav viga: kutsutakse iga asendatud faili järel (failinimi); true → erind ja kõik taastatakse.</summary>
    public Func<string, bool>? FailAfter { get; set; }
}

/// <summary>Üks fail impordi eelvaates.</summary>
public sealed class PackageFileEntry
{
    public string FileName { get; init; } = string.Empty;
    public string Kind { get; init; } = string.Empty;
    public ConfigFileState State { get; set; }
    /// <summary>Paketi/kausta fail muutmata kujul.</summary>
    public byte[] SourceBytes { get; init; } = Array.Empty<byte>();
    /// <summary>Kirjutatav sisu (settings.json: logo tee ja selle arvuti saladused lisatud).</summary>
    public byte[] Content { get; set; } = Array.Empty<byte>();
    public List<ValidationIssue> Issues { get; } = new();
    public bool HasErrors => Issues.Any(i => i.Severity == Severity.Error);
    /// <summary>Vigane fail ei ole valitav.</summary>
    public bool IsSelectable => !HasErrors;
    public bool DefaultSelected { get; set; }
    public ConfigFileDiff Diff { get; set; } = new();
    /// <summary>Saladuste võtmed failis (kaustaimport: sama arvuti vana paigaldus – võtmed imporditakse, väärtusi ei näidata).</summary>
    public List<string> Secrets { get; } = new();
    /// <summary>Selle arvuti saladused, mis jäid alles, sest paketis neid pole.</summary>
    public List<string> PreservedSecrets { get; } = new();
    /// <summary>Vana allikas: <see cref="Diff"/> ja <see cref="State"/> näitavad seisu pärast konfiguratsiooni uuendust.</summary>
    public bool UpgradePreview { get; set; }
    public string Note { get; set; } = string.Empty;

    public string StateText => State switch { ConfigFileState.New => "uus", ConfigFileState.Changed => "muutub", _ => "sama" };
    public override string ToString() => $"{FileName} ({StateText})";
}

/// <summary>Impordi eelvaade (<see cref="SettingsPackage.Open"/>).</summary>
public sealed class PackagePreview
{
    public string SourcePath { get; set; } = string.Empty;
    public bool IsFolder { get; set; }
    public SettingsPackageManifest? Manifest { get; set; }
    /// <summary>Paketi rakenduse versioon (kaustal tühi).</summary>
    public string SourceVersion { get; set; } = string.Empty;
    public List<PackageFileEntry> Files { get; } = new();
    /// <summary>Paketi vead (manifest, vorming, skeem, kontrollsumma): import keeldub.</summary>
    public List<string> Errors { get; } = new();
    public List<string> Warnings { get; } = new();
    public bool IsValid => Errors.Count == 0;
    /// <summary>Vana paigalduse kaust või 2.7.15 seadetega pakett: pärast importi käivitub konfiguratsiooni uuendus.</summary>
    public bool IsLegacySource { get; set; }
    public byte[]? Logo { get; set; }
    public string? LogoExtension { get; set; }
    /// <summary>Kuhu logo kopeeritakse (settings.json <c>company_logo_path</c> uus väärtus).</summary>
    public string? LogoTargetPath { get; set; }
    public SettingsPackageOptions Options { get; set; } = new();

    public PackageFileEntry? this[string fileName] => Files.FirstOrDefault(f => string.Equals(f.FileName, fileName, StringComparison.OrdinalIgnoreCase));
    public IEnumerable<string> DefaultSelection => Files.Where(f => f.DefaultSelected).Select(f => f.FileName);
}

public sealed class SettingsPackageApplyResult
{
    /// <summary><c>pre-import</c> varukoopia.</summary>
    public string? BackupZip { get; set; }
    public List<string> AppliedFiles { get; } = new();
    public string? LogoPath { get; set; }
    /// <summary>Konfiguratsiooni uuendus (vana paigaldus / vana pakett); null = ei käivitatud või ebaõnnestus
    /// (<see cref="UpgradeFailure"/>).</summary>
    public UpgradeResult? Upgrade { get; set; }
    /// <summary>Uuendus ebaõnnestus pärast lõpetatud importi: imporditud failid on kirjas, uuendus jäi tegemata (Seadetes
    /// „Käivita konfiguratsiooni uuendus uuesti”). null = viga ei olnud.</summary>
    public Exception? UpgradeFailure { get; set; }
    public bool ProfileChoicePending => Upgrade?.ProfileChoicePending == true;
}
