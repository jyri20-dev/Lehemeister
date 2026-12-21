// Jüri 03.11: "kuidas sa loed musta teksti mustal või valget valgel" – teema kontrastikontroll ilma WPF-ita.
//  1. Heleda ja tumeda paleti (Themes/Theme.Palette.*.xaml) võtmed on samad ja värvid loetavad.
//  2. Määratud teksti/tausta võtmepaarid on mõlemas teemas vähemalt WCAG AA: tavaline tekst 4,5:1, keelatud tekst ja
//     ikoonid/nooled 3:1. Samuti SystemColors'i asendused, millest WPF vaikemallid (ListView, TreeViewItem, valik, link) värvi võtavad.
//  3. App.xaml stiilid ja mallid: iga stiili Foreground oma (või ümbritseva paneeli) taustal ning iga triggeri olek
//     (hover, valitud, vajutatud, keelatud) – triggeri tekst triggeri või baasstiili taustal.
//  4. Teema pintslid on App.xaml-is, MainWindow.xaml-is ja vaadetes DynamicResource'iga (StaticResource ei vahetu ☀ nupuga),
//     App.xaml-is pole püsivärve ja iga viidatud Theme.* võti on mõlemas paletis olemas.
using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;

int passed = 0, failed = 0;
void Check(bool ok, string text) { Console.WriteLine((ok ? "PASS: " : "FAIL: ") + text); if (ok) passed++; else failed++; }

// Optional argument: repository root (default: the folder above the test that holds Calculaator.sln).
string root = args.Length > 0 ? Path.GetFullPath(args[0]) : AppContext.BaseDirectory;
while (!File.Exists(Path.Combine(root, "Calculaator.sln"))) root = Path.GetDirectoryName(root) ?? throw new Exception("Calculaator.sln not found above " + AppContext.BaseDirectory);
string app = Path.Combine(root, "src", "Calculaator.App");
XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";

Dictionary<string, string> LoadPalette(string theme)
{
    var doc = XDocument.Load(Path.Combine(app, "Themes", $"Theme.Palette.{theme}.xaml"));
    var result = new Dictionary<string, string>();
    foreach (var brush in doc.Root!.Elements().Where(e => e.Name.LocalName == "SolidColorBrush"))
    {
        string key = NormalizeKey(brush.Attribute(x + "Key")?.Value ?? "");
        if (result.ContainsKey(key)) throw new Exception($"{theme}: duplicate key {key}");
        result[key] = brush.Attribute("Color")?.Value ?? "";
    }
    return result;
}
static string NormalizeKey(string key)
{
    var m = Regex.Match(key, @"^\{x:Static\s+(SystemColors\.\w+)\}$");
    return m.Success ? m.Groups[1].Value : key;
}

var palettes = new Dictionary<string, Dictionary<string, string>> { ["light"] = LoadPalette("Light"), ["dark"] = LoadPalette("Dark") };
var light = palettes["light"]; var dark = palettes["dark"];
var onlyOne = light.Keys.Except(dark.Keys).Concat(dark.Keys.Except(light.Keys)).ToList();
Check(light.Count > 150 && onlyOne.Count == 0, $"both palettes define the same {light.Count} keys" + (onlyOne.Count == 0 ? "" : ": only in one " + string.Join(", ", onlyOne)));
var badColours = palettes.SelectMany(p => p.Value.Where(kv => !Regex.IsMatch(kv.Value, "^#[0-9A-Fa-f]{6}$")).Select(kv => $"{p.Key} {kv.Key}={kv.Value}")).ToList();
Check(badColours.Count == 0, "every palette colour is an opaque #RRGGBB" + (badColours.Count == 0 ? "" : ": " + string.Join(", ", badColours)));

// ── 2. Token pairs ──────────────────────────────────────────────────────────────────────────────────────────────────────
const double Text = 4.5, Weak = 3.0;   // Weak: disabled text, icons, arrows and check marks (WCAG 1.4.3 / 1.4.11)
string[] surfaces = { "Theme.Named.BgBrush", "Theme.Named.PanelBrush", "Theme.Named.Panel2Brush", "Theme.Named.SidebarBrush",
    "Theme.Named.RowAltBrush", "Theme.Background.FFFFFF", "Theme.Background.F4F7FB", "Theme.Background.F4F6FA", "Theme.TableHoverBrush",
    "Theme.Named.SidebarHoverBrush", "Theme.ToolButton.HoverBackground", "Theme.NavButton.HoverBackground", "Theme.Tab.HoverBackground" };
string[] pressed = { "Theme.ToolButton.PressedBackground", "Theme.NavButton.PressedBackground", "Theme.TableHeaderHoverBrush" };
var pairs = new List<(string Fg, string Bg, double Min, string Where)>();
foreach (var bg in surfaces.Concat(pressed))
{
    pairs.Add(("Theme.Named.TextBrush", bg, Text, "body text"));
    pairs.Add(("Theme.Named.Text2Brush", bg, Text, "secondary text"));
    pairs.Add(("Theme.Foreground.111827", bg, Text, "input/table text"));
    // Muted text (hints, menu shortcuts) sits on resting and hover surfaces; a pressed button is a momentary state.
    if (!pressed.Contains(bg)) pairs.Add(("Theme.Named.MutedBrush", bg, Text, "muted text, menu shortcut"));
}
foreach (var bg in new[] { "Theme.Named.AccentLightBrush", "Theme.Named.SidebarActiveBrush", "Theme.TableSelectedBrush" })
{
    pairs.Add(("Theme.Named.TextBrush", bg, Text, "text on selection"));
    pairs.Add(("Theme.AccentTextBrush", bg, Text, "active navigation"));
    pairs.Add(("Theme.Named.MutedBrush", bg, Text, "muted text on selection"));
}
pairs.AddRange(new (string, string, double, string)[]
{
    ("Theme.Named.AccentBrush", "Theme.Named.AccentLightBrush", Text, "checked toggle (accent on accent tint)"),
    ("Theme.Named.AccentBrush", "Theme.Named.PanelBrush", Text, "link hover, accent text"),
    ("Theme.AccentTextBrush", "Theme.Named.PanelBrush", Text, "link, accent text"),
    ("Theme.TableHeaderTextBrush", "Theme.TableHeaderBrush", Text, "table header"),
    ("Theme.TableHeaderTextBrush", "Theme.TableHeaderHoverBrush", Text, "table header hover/pressed"),
    ("Theme.TableSelectedTextBrush", "Theme.TableSelectedBrush", Text, "selected row"),
    ("Theme.Foreground.FFFFFF", "Theme.Background.1570C8", Text, "primary button"),
    ("Theme.Foreground.FFFFFF", "Theme.Background.0D5BA3", Text, "primary button hover"),
    ("Theme.Foreground.FFFFFF", "Theme.Named.Accent2Brush", Text, "checked theme toggle"),
    ("Theme.Named.DangerBrush", "Theme.Named.DangerBgBrush", Text, "danger button / message"),
    ("Theme.Named.WarningBrush", "Theme.Named.WarningBgBrush", Text, "warning message"),
    ("Theme.Named.SuccessBrush", "Theme.Named.SuccessBgBrush", Text, "success message"),
    ("Theme.Foreground.16A34A", "Theme.Background.DCFCE7", Text, "success button"),
    ("Theme.Named.AttentionBrush", "Theme.Named.AttentionBgBrush", Text, "attention badge"),
    ("Theme.Foreground.D97706", "Theme.Background.FFFFFF", Text, "warning text on card"),
    ("Theme.Foreground.0078D4", "Theme.Background.FFFFFF", Text, "blue text on card"),
    ("Theme.Foreground.0078D4", "Theme.Background.EBF4FF", Text, "blue text on blue tint"),
    ("Theme.Named.MutedBrush", "Theme.Named.Panel2Brush", Weak, "disabled button"),
    ("Theme.Named.TextBrush", "Theme.ScrollBar.ThumbBrush", Weak, "scroll arrow pressed"),
    ("Theme.Named.MutedBrush", "Theme.ScrollBar.TrackBrush", Weak, "scroll arrow"),
    ("Theme.ScrollBar.ThumbBrush", "Theme.ScrollBar.TrackBrush", 1.3, "scroll thumb visible on track"),
    // WPF default templates read these SystemColors keys (palette overrides switch them with the theme)
    ("SystemColors.WindowTextBrushKey", "SystemColors.WindowBrushKey", Text, "window default text"),
    ("SystemColors.WindowTextBrushKey", "Theme.Named.BgBrush", Text, "dialog default text on dialog background"),
    ("SystemColors.ControlTextBrushKey", "SystemColors.ControlBrushKey", Text, "control default text"),
    ("SystemColors.ControlTextBrushKey", "SystemColors.WindowBrushKey", Text, "ListView/TreeView default text"),
    ("SystemColors.ControlTextBrushKey", "Theme.Named.PanelBrush", Text, "ListView default text on panel"),
    ("SystemColors.HighlightTextBrushKey", "SystemColors.HighlightBrushKey", Text, "focused selection"),
    ("SystemColors.InactiveSelectionHighlightTextBrushKey", "SystemColors.InactiveSelectionHighlightBrushKey", Text, "unfocused selection"),
    ("SystemColors.MenuTextBrushKey", "SystemColors.MenuBrushKey", Text, "menu default"),
    ("SystemColors.InfoTextBrushKey", "SystemColors.InfoBrushKey", Text, "tooltip default"),
    ("SystemColors.HotTrackBrushKey", "SystemColors.WindowBrushKey", Text, "hyperlink default"),
    ("SystemColors.GrayTextBrushKey", "SystemColors.WindowBrushKey", Weak, "disabled default text"),
    ("SystemColors.GrayTextBrushKey", "SystemColors.ControlBrushKey", Weak, "disabled default text on control"),
});

double Luminance(string hex)
{
    double C(int i) { double c = int.Parse(hex.Substring(i, 2), NumberStyles.HexNumber) / 255.0; return c <= .03928 ? c / 12.92 : Math.Pow((c + .055) / 1.055, 2.4); }
    return .2126 * C(1) + .7152 * C(3) + .0722 * C(5);
}
double Contrast(string a, string b) { double la = Luminance(a), lb = Luminance(b); return (Math.Max(la, lb) + .05) / (Math.Min(la, lb) + .05); }

var results = new List<(double Ratio, double Min, string Theme, string Text)>();
foreach (var (fg, bg, min, where) in pairs)
    foreach (var (theme, palette) in palettes)
    {
        if (!palette.TryGetValue(fg, out var f) || !palette.TryGetValue(bg, out var b)) { Check(false, $"{theme}: pair {fg} on {bg} ({where}) – key missing"); continue; }
        results.Add((Contrast(f, b), min, theme, $"{fg} {f} on {bg} {b} ({where})"));
    }

// ── 3. App.xaml styles and template triggers ────────────────────────────────────────────────────────────────────────────
var appDoc = XDocument.Load(Path.Combine(app, "App.xaml"), LoadOptions.SetLineInfo);
var dictionary = appDoc.Root!.Elements().First(e => e.Name.LocalName == "Application.Resources").Elements().First();
var topStyles = dictionary.Elements().Where(e => e.Name.LocalName == "Style").ToList();
var keyed = topStyles.Where(s => s.Attribute(x + "Key") != null).GroupBy(s => s.Attribute(x + "Key")!.Value).ToDictionary(g => g.Key, g => g.Last());
var implicitStyles = topStyles.Where(s => s.Attribute(x + "Key") == null).ToDictionary(s => Regex.Replace(s.Attribute("TargetType")!.Value, @"\{x:Type\s+(\w+)\}", "$1"));
Dictionary<string, string> BaseSetters(XElement style, int depth = 0)
{
    var props = new Dictionary<string, string>();
    var basedOn = style.Attribute("BasedOn")?.Value;
    if (basedOn != null && depth < 10)
    {
        var m = Regex.Match(basedOn, @"^\{StaticResource\s+(?:\{x:Type\s+(?<type>\w+)\}|(?<key>[^}\s]+))\}$");
        XElement? parent = m.Groups["key"].Success && keyed.TryGetValue(m.Groups["key"].Value, out var k) ? k
            : m.Groups["type"].Success && implicitStyles.TryGetValue(m.Groups["type"].Value, out var t) && t != style ? t : null;
        if (parent != null) foreach (var kv in BaseSetters(parent, depth + 1)) props[kv.Key] = kv.Value;
    }
    foreach (var setter in style.Elements().Where(e => e.Name.LocalName == "Setter" && e.Attribute("TargetName") == null))
        props[setter.Attribute("Property")!.Value] = setter.Attribute("Value")?.Value ?? "";
    return props;
}
string? Key(string? value)
{
    if (value == null) return null;
    var m = Regex.Match(value, @"^\{(?:Dynamic|Static)Resource\s+([^}\s]+)\}$");
    return m.Success ? m.Groups[1].Value : null;
}
string[] contexts = { "Theme.Named.PanelBrush", "Theme.Named.BgBrush" };   // surfaces under a transparent control
int styleChecks = 0;
foreach (var style in topStyles)
{
    string name = style.Attribute(x + "Key")?.Value ?? style.Attribute("TargetType")!.Value;
    int line = ((System.Xml.IXmlLineInfo)style).LineNumber;
    var props = BaseSetters(style);
    string? baseFg = Key(props.GetValueOrDefault("Foreground")), baseBg = Key(props.GetValueOrDefault("Background"));
    void Pair(string? fg, string? bg, double min, string state)
    {
        if (fg == null || !light.ContainsKey(fg)) return;
        foreach (var under in bg != null && light.ContainsKey(bg) ? new[] { bg } : contexts)
            foreach (var (theme, palette) in palettes)
            {
                styleChecks++;
                results.Add((Contrast(palette[fg], palette[under]), min, theme, $"App.xaml:{line} {name} {state}: {fg} {palette[fg]} on {under} {palette[under]}"));
            }
    }
    Pair(baseFg, baseBg, Text, "[base]");
    foreach (var trigger in style.Descendants().Where(e => e.Name.LocalName is "Trigger" or "MultiTrigger" or "DataTrigger" or "MultiDataTrigger"))
    {
        var conditions = trigger.Name.LocalName.StartsWith("Multi")
            ? trigger.Descendants().Where(c => c.Name.LocalName == "Condition").Select(c => $"{c.Attribute("Property")?.Value ?? c.Attribute("Binding")?.Value}={c.Attribute("Value")?.Value}")
            : new[] { $"{trigger.Attribute("Property")?.Value ?? trigger.Attribute("Binding")?.Value}={trigger.Attribute("Value")?.Value}" };
        string state = "[" + string.Join(" & ", conditions) + "]";
        bool disabled = state.Contains("IsEnabled=False");
        var setters = trigger.Elements().Where(e => e.Name.LocalName == "Setter").ToList();
        string? fg = Key(setters.FirstOrDefault(s => s.Attribute("Property")!.Value == "Foreground" && s.Attribute("TargetName") == null)?.Attribute("Value")?.Value);
        string? glyph = Key(setters.FirstOrDefault(s => s.Attribute("Property")!.Value is "Fill" or "Stroke" && s.Attribute("TargetName") != null)?.Attribute("Value")?.Value);
        string? bg = Key(setters.FirstOrDefault(s => s.Attribute("Property")!.Value == "Background")?.Attribute("Value")?.Value);
        if (fg == null && bg == null && glyph == null) continue;
        // A trigger that recolours a glyph (scroll arrow, check mark) paints the content itself: measure the glyph, not the text.
        if (fg != null || glyph == null) Pair(fg ?? baseFg, bg ?? baseBg, disabled ? Weak : Text, state);
        if (glyph != null) Pair(glyph, bg ?? baseBg, Weak, state + " glyph");
    }
}
Check(styleChecks > 200, $"App.xaml: {styleChecks} style/trigger text-background pairings measured in both themes");

var below = results.Where(r => r.Ratio < r.Min).OrderBy(r => r.Ratio).ToList();
Console.WriteLine();
Console.WriteLine("Weakest pairings (contrast, minimum, theme):");
foreach (var r in results.OrderBy(r => r.Ratio / r.Min).Take(12)) Console.WriteLine($"  {r.Ratio,5:0.00}:1  (≥{r.Min:0.0})  {r.Theme,-5}  {r.Text}");
Console.WriteLine();
Check(below.Count == 0, $"all {results.Count} text/background pairings reach 4.5:1 (disabled text and glyphs 3:1) in both themes"
    + (below.Count == 0 ? "" : ":\n    " + string.Join("\n    ", below.Select(r => $"{r.Ratio:0.00}:1 < {r.Min} {r.Theme} {r.Text}"))));

// ── 4. DynamicResource, literal colours, missing keys ───────────────────────────────────────────────────────────────────
var xamlFiles = new[] { Path.Combine(app, "App.xaml"), Path.Combine(app, "MainWindow.xaml") }
    .Concat(Directory.GetFiles(Path.Combine(app, "Views"), "*.xaml", SearchOption.AllDirectories))
    .Concat(Directory.GetFiles(Path.Combine(app, "Themes"), "*.xaml")).ToList();
var staticTheme = new List<string>();
var missing = new SortedSet<string>();
foreach (var file in xamlFiles)
{
    string text = File.ReadAllText(file), rel = Path.GetRelativePath(app, file);
    foreach (Match m in Regex.Matches(text, @"\{StaticResource\s+([^}\s]+)\}"))
        if (m.Groups[1].Value.StartsWith("Theme.") || light.ContainsKey(m.Groups[1].Value)) staticTheme.Add($"{rel}: {m.Value}");
    foreach (Match m in Regex.Matches(text, @"\{(?:Dynamic|Static)Resource\s+(Theme\.[^}\s]+)\}"))
        if (!light.ContainsKey(m.Groups[1].Value) || !dark.ContainsKey(m.Groups[1].Value)) missing.Add($"{rel}: {m.Groups[1].Value}");
}
Check(staticTheme.Count == 0, "theme brushes are referenced with DynamicResource (StaticResource does not follow the ☀ theme switch)"
    + (staticTheme.Count == 0 ? "" : ": " + string.Join("; ", staticTheme)));
Check(missing.Count == 0, "every Theme.* key referenced by App.xaml, MainWindow.xaml, Views and Themes exists in both palettes"
    + (missing.Count == 0 ? "" : ": " + string.Join("; ", missing)));
string appText = File.ReadAllText(Path.Combine(app, "App.xaml"));
var literals = Regex.Matches(appText, @"(?:\b(?:Foreground|Background|BorderBrush|Fill|Stroke|CaretBrush|SelectionBrush|Color)=""#[0-9A-Fa-f]{3,8}""|<Setter\b[^>]*Value=""#[0-9A-Fa-f]{3,8}"")")
    .Select(m => m.Value).ToList();
Check(literals.Count == 0, "App.xaml holds no literal colours (all colours come from the palettes)" + (literals.Count == 0 ? "" : ": " + string.Join("; ", literals)));

// Every implicit style the app relies on for readable standard controls in the dark theme (WPF default templates paint
// these light or with SystemColors).
string[] themedControls = { "Window", "Menu", "MenuItem", "ContextMenu", "ToolTip", "Separator", "CheckBox", "RadioButton", "ComboBox", "ComboBoxItem",
    "TextBox", "PasswordBox", "ListBox", "ListBoxItem", "ListView", "ListViewItem", "GridViewColumnHeader", "TreeView", "TreeViewItem",
    "DataGrid", "DataGridColumnHeader", "DataGridRow", "DataGridCell", "DataGridRowHeader", "TabControl", "TabItem", "Expander",
    "GroupBox", "ToggleButton", "Button", "ScrollBar", "ProgressBar", "Hyperlink", "Label" };
var lacking = themedControls.Where(c => !implicitStyles.ContainsKey(c)).ToList();
Check(lacking.Count == 0, "App.xaml has an implicit themed style for every standard control in use" + (lacking.Count == 0 ? "" : ": missing " + string.Join(", ", lacking)));
var menuItem = implicitStyles["MenuItem"].ToString();
Check(menuItem.Contains("PART_Popup") && menuItem.Contains("Theme.Named.PanelBrush") && keyed.ContainsKey("{x:Static MenuItem.SeparatorStyleKey}"),
    "MenuItem template has a themed submenu popup (PART_Popup on Theme.Named.PanelBrush) and the menu separator style is themed");
string[] systemKeys = { "WindowBrushKey", "WindowTextBrushKey", "ControlBrushKey", "ControlTextBrushKey", "GrayTextBrushKey", "HighlightBrushKey",
    "HighlightTextBrushKey", "InactiveSelectionHighlightBrushKey", "InactiveSelectionHighlightTextBrushKey", "HotTrackBrushKey", "MenuBrushKey",
    "MenuTextBrushKey", "InfoBrushKey", "InfoTextBrushKey" };
var systemMissing = systemKeys.Where(k => !light.ContainsKey("SystemColors." + k)).ToList();
Check(systemMissing.Count == 0, "both palettes override the SystemColors brushes WPF default templates read" + (systemMissing.Count == 0 ? "" : ": missing " + string.Join(", ", systemMissing)));
string themeService = File.ReadAllText(Path.Combine(app, "Services", "ThemeService.cs"));
Check(themeService.Contains("Theme.Palette.") && themeService.Contains("MergedDictionaries") && themeService.Contains("ThemeChanged"),
    "ThemeService swaps the palette dictionary in Application.Resources and raises ThemeChanged");

Console.WriteLine($"\nTheme.Contrast: {passed} passed, {failed} failed");
return failed == 0 ? 0 : 1;
