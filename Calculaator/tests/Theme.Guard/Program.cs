// Jüri 03.11 (tume ja hele teema loetavaks): valvur uute kõvakodeeritud värvide vastu. Programm vahetab teemat jooksvalt (☀ nupp,
// ThemeService), nii et teksti ja tausta värv peab tulema teema paletist (DynamicResource / SetResourceReference). Kontrollid:
//  1. XAML vaated: Foreground/Background (ka Setter ja TextElement.Foreground) ei ole värviliteraal (#hex, nimega värv; Transparent on lubatud).
//  2. XAML vaated: teema pintslit ei loeta StaticResource'iga (ei vahetu jooksvalt).
//  3. Kasutajaliidese kood: ei kasuta Brushes.Black/White ega Colors.Black/White; Foreground/Background ei saa koodis loodud pintslit.
//  4. Iga viidatud teema võti (XAML-is ja koodis "Theme.…") on olemas mõlemas paletis (Theme.Palette.Light/Dark.xaml).
// Teadlikud erandid (eksport valgele paberile, alati tume lõuend, paberi eelvaated) on failis allowlist.txt koos põhjusega; kasutamata erand on viga.
using System.Text.RegularExpressions;

string root = FindRoot();
string app = Path.Combine(root, "src", "Calculaator.App");
string allowPath = Path.Combine(root, "tests", "Theme.Guard", "allowlist.txt");
var allow = File.ReadAllLines(allowPath)
    .Select((line, index) => (line, index))
    .Where(x => x.line.Trim().Length > 0 && !x.line.TrimStart().StartsWith('#'))
    .Select(x =>
    {
        var parts = x.line.Split('|', 3);
        if (parts.Length < 3 || parts[0].Trim().Length == 0 || parts[1].Trim().Length == 0 || parts[2].Trim().Length == 0)
            throw new Exception($"allowlist.txt rida {x.index + 1}: vorm on 'fail | koodi lõik | põhjus'");
        return new Allow(parts[0].Trim().Replace('\\', '/'), parts[1].Trim(), parts[2].Trim(), x.index + 1);
    }).ToList();
var used = new HashSet<Allow>();
var failures = new List<string>();
int checkedFiles = 0;

HashSet<string> Keys(string path) => Regex.Matches(File.ReadAllText(path), "x:Key=\"([^\"]+)\"").Select(m => m.Groups[1].Value).ToHashSet(StringComparer.Ordinal);
var light = Keys(Path.Combine(app, "Themes", "Theme.Palette.Light.xaml"));
var dark = Keys(Path.Combine(app, "Themes", "Theme.Palette.Dark.xaml"));
// Vanad pintslivõtmed App.xaml-is (BgBrush, TextBrush …) on staatilised heledad värvid – XAML peab kasutama Theme.Named.* võtmeid.
var legacyBrushes = Regex.Matches(File.ReadAllText(Path.Combine(app, "App.xaml")), "<SolidColorBrush\\s+x:Key=\"([^\"]+)\"")
    .Select(m => m.Groups[1].Value).ToHashSet(StringComparer.Ordinal);
var themeBrushes = new HashSet<string>(light.Concat(dark).Concat(legacyBrushes), StringComparer.Ordinal);

var literalAttribute = new Regex("(?<![\\w.])(?:TextElement\\.)?(Foreground|Background)=\"([^\"{][^\"]*)\"");
var setterTag = new Regex("<Setter\\b[^>]*>");
var setterProperty = new Regex("Property=\"(?:TextElement\\.)?(Foreground|Background)\"");
var setterValue = new Regex("Value=\"([^\"{][^\"]*)\"");
var staticResource = new Regex("StaticResource\\s+([\\w.]+)\\s*\\}");
var dynamicTheme = new Regex("DynamicResource\\s+(Theme\\.[\\w.]+)\\s*\\}");
var blackWhite = new Regex("\\b(?:Brushes|Colors)\\.(Black|White)\\b");
var codeBrush = new Regex("\\b(Foreground|Background)\\s*=\\s*(?:System\\.Windows\\.Media\\.)?(?:Brushes\\.(?!Transparent\\b)\\w+|new\\s+(?:System\\.Windows\\.Media\\.)?SolidColorBrush\\b)");
var setterBrush = new Regex("Setter\\(\\s*[\\w.]*(Foreground|Background)Property\\s*,\\s*(?:System\\.Windows\\.Media\\.)?(?:Brushes\\.(?!Transparent\\b)\\w+|new\\s+(?:System\\.Windows\\.Media\\.)?SolidColorBrush\\b)");
var themeLiteral = new Regex("\"(Theme\\.[A-Za-z0-9.]*[A-Za-z0-9])\"");

foreach (var file in SourceFiles(app, "*.xaml").Where(f => !Rel(f).StartsWith("src/Calculaator.App/Themes/", StringComparison.Ordinal)))
{
    checkedFiles++;
    var lines = File.ReadAllLines(file);
    for (int i = 0; i < lines.Length; i++)
    {
        string line = lines[i];
        foreach (Match m in literalAttribute.Matches(line))
            if (!IsTransparent(m.Groups[2].Value))
                Fail(file, i, line, $"{m.Groups[1].Value}=\"{m.Groups[2].Value}\" on kõvakodeeritud värv – kasuta {{DynamicResource Theme.…}}");
        foreach (Match tag in setterTag.Matches(line))
        {
            var property = setterProperty.Match(tag.Value);
            var value = setterValue.Match(tag.Value);
            if (property.Success && value.Success && !IsTransparent(value.Groups[1].Value))
                Fail(file, i, line, $"Setter {property.Groups[1].Value} = \"{value.Groups[1].Value}\" on kõvakodeeritud värv – kasuta {{DynamicResource Theme.…}}");
        }
        foreach (Match m in staticResource.Matches(line))
            if (themeBrushes.Contains(m.Groups[1].Value))
                Fail(file, i, line, $"StaticResource {m.Groups[1].Value} ei vahetu koos teemaga – kasuta DynamicResource (ja Theme.Named.* võtit)");
        foreach (Match m in dynamicTheme.Matches(line))
            MissingKey(file, i, line, m.Groups[1].Value);
    }
}

foreach (var file in SourceFiles(app, "*.cs"))
{
    checkedFiles++;
    var lines = File.ReadAllLines(file);
    for (int i = 0; i < lines.Length; i++)
    {
        string line = lines[i];
        if (line.TrimStart().StartsWith("//", StringComparison.Ordinal)) continue;
        foreach (Match m in blackWhite.Matches(line))
            Fail(file, i, line, $"{m.Value}: kasutajaliideses teema võti (SetResourceReference, StatusBrush, DynamicResourceExtension); joonisel värv pinna järgi (ThemeInk.IsDark)");
        foreach (Match m in codeBrush.Matches(line))
            Fail(file, i, line, $"{m.Groups[1].Value} saab koodis loodud pintsli – kasuta SetResourceReference(…, \"Theme.…\")");
        foreach (Match m in setterBrush.Matches(line))
            Fail(file, i, line, $"stiili {m.Groups[1].Value} saab koodis loodud pintsli – kasuta new DynamicResourceExtension(\"Theme.…\") / ThemeInk.Setter");
        foreach (Match m in themeLiteral.Matches(line))
            MissingKey(file, i, line, m.Groups[1].Value, allowListed: false);
    }
}

foreach (var entry in allow.Where(a => !used.Contains(a)))
    failures.Add($"allowlist.txt rida {entry.Line}: erandit '{entry.File} | {entry.Fragment}' ei kasutata enam – eemalda see");

if (failures.Count > 0)
{
    foreach (var failure in failures) Console.WriteLine("FAIL: " + failure);
    Console.WriteLine($"Teema valvur: {failures.Count} viga ({checkedFiles} faili). Teadliku erandi korral lisa rida tests/Theme.Guard/allowlist.txt (fail | koodi lõik | põhjus).");
    return 1;
}
Console.WriteLine($"PASS: teema valvur – {checkedFiles} faili, kõvakodeeritud teksti/tausta värve ega Brushes.Black/White pole (erandeid {allow.Count}); kõik teema võtmed on mõlemas paletis");
return 0;

void MissingKey(string file, int index, string line, string key, bool allowListed = true)
{
    if (light.Contains(key) && dark.Contains(key)) return;
    string where = light.Contains(key) ? "puudub tumedast paletist" : dark.Contains(key) ? "puudub heledast paletist" : "puudub mõlemast paletist";
    if (allowListed) Fail(file, index, line, $"teema võti {key} {where}");
    else failures.Add($"{Rel(file)}:{index + 1}: teema võti {key} {where}");
}

void Fail(string file, int index, string line, string message)
{
    string rel = Rel(file);
    var entry = allow.FirstOrDefault(a => a.File == rel && line.Contains(a.Fragment, StringComparison.Ordinal));
    if (entry != null) { used.Add(entry); return; }
    failures.Add($"{rel}:{index + 1}: {message}");
}

string Rel(string path) => Path.GetRelativePath(root, path).Replace('\\', '/');

static bool IsTransparent(string value) => value.Trim().Equals("Transparent", StringComparison.OrdinalIgnoreCase) || value.Trim().Equals("{x:Null}", StringComparison.Ordinal);

static IEnumerable<string> SourceFiles(string dir, string pattern) => Directory.EnumerateFiles(dir, pattern, SearchOption.AllDirectories)
    .Where(f => !f.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(part => part is "bin" or "obj"))
    .OrderBy(f => f, StringComparer.Ordinal);

static string FindRoot()
{
    foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "Calculaator.sln"))) return dir.FullName;
    throw new Exception("Calculaator.sln ei leitud (käivita repo kaustast)");
}

sealed record Allow(string File, string Fragment, string Reason, int Line);
