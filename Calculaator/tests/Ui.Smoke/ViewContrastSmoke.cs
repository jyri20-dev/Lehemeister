using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using FinestSteelCalculator.App.Wpf;
using FinestSteelCalculator.App.Wpf.Common;
using FinestSteelCalculator.App.Wpf.Services;

/// <summary>
/// Jüri 03.11 (tume ja hele teema loetavaks): „tumedas teemas on tumedal alal tume tekst või valgel valge”. Iga leht, aken ja kasutajaliidese
/// osa, mis ehitub ilma võrgu ja dialoogideta (sama loend mis „every view loads”: MainWindow, NestPage, CalcPage, SettingsPage, MachinesPage,
/// SuggestionsWindow, koodis loodud dialoogid …), ehitatakse mõlemas teemas ja visuaalpuu iga nähtava teksti (TextBlock ja selle Run'id,
/// TextBox, PasswordBox) tegelik tekstivärv võrreldakse lähima mitteläbipaistva tausta värviga (läbipaistvus ja Opacity arvestatud).
/// Alla 3:1 on viga; aruandes vaate nimi, elemendi nimi või tekst ja värvid. Teema vahetatakse ThemeService'iga nagu ☀ nupp.
/// </summary>
sealed class ViewContrastSmoke : ISmokeSection
{
    private const double MinimumRatio = 3.0;

    public string Title => "view text contrast in the dark and light theme: every page, window and user control (Jüri 03.11)";

    public void Run(SmokeContext ctx)
    {
        var views = typeof(App).Assembly.GetTypes()
            .Where(t => !t.IsAbstract && !t.ContainsGenericParameters
                        && (typeof(Page).IsAssignableFrom(t) || typeof(Window).IsAssignableFrom(t) || typeof(UserControl).IsAssignableFrom(t)))
            .OrderBy(t => t.Name, StringComparer.Ordinal)
            .ToList();
        bool wasDark = ThemeService.IsDark;
        try
        {
            foreach (var theme in new[] { "dark", "light" })
            {
                ThemeService.Apply(theme);
                int built = 0, texts = 0;
                foreach (var type in views)
                {
                    FrameworkElement? view = null;
                    try
                    {
                        try { view = (FrameworkElement?)ctx.Make(type); if (view != null) ctx.Exercise(view); }
                        catch (Exception) { continue; }   // a view that does not build offline is reported by "every view loads"
                        if (view == null) continue;
                        built++;
                        var offenders = new List<string>();
                        foreach (var (text, foreground, background, name) in Texts(view))
                        {
                            texts++;
                            double ratio = ThemeInk.Contrast(foreground, background);
                            if (ratio < MinimumRatio)
                                offenders.Add($"{name} {Hex(foreground)} on {Hex(background)} = {ratio:0.0}:1");
                        }
                        ctx.Check(offenders.Count == 0, $"{theme} theme: {type.Name} – every visible text has at least {MinimumRatio:0}:1 contrast to its background"
                            + (offenders.Count == 0 ? "" : $" ({offenders.Count} below: {string.Join("; ", offenders.Take(12))}{(offenders.Count > 12 ? " …" : "")})"));
                    }
                    finally
                    {
                        if (view is Window window) { try { window.Close(); } catch (InvalidOperationException) { } }
                    }
                }
                ctx.Check(built >= 18 && texts > 200, $"{theme} theme: contrast measured in {built} views, {texts} texts");
            }
        }
        finally { ThemeService.Apply(wasDark ? "dark" : "light"); }
    }

    /// <summary>Visible texts of the visual tree: (text, drawn text colour, drawn background colour, label for the report).</summary>
    private static IEnumerable<(string Text, Color Foreground, Color Background, string Name)> Texts(DependencyObject root)
    {
        foreach (var element in Descendants(root))
        {
            switch (element)
            {
                case TextBlock block when Shown(block):
                {
                    string all = block.Text;
                    if (string.IsNullOrWhiteSpace(all)) break;
                    if (Surface(block, includeSelf: true) is not { } surface) break;
                    if (Ink(block.Foreground, surface.Color, surface.Opacity) is { } ink)
                        yield return (all, ink, surface.Color, Label(block, all));
                    // A Run with its own colour (e.g. a red word inside a sentence) is measured on its own.
                    foreach (var run in block.Inlines.OfType<Run>().Where(r => !string.IsNullOrWhiteSpace(r.Text) && !ReferenceEquals(r.Foreground, block.Foreground)))
                        if (Ink(run.Foreground, surface.Color, surface.Opacity) is { } runInk)
                            yield return (run.Text, runInk, surface.Color, Label(block, run.Text));
                    break;
                }
                case TextBox box when Shown(box) && !string.IsNullOrWhiteSpace(box.Text):
                {
                    if (Surface(box, includeSelf: true) is { } surface && Ink(box.Foreground, surface.Color, surface.Opacity) is { } ink)
                        yield return (box.Text, ink, surface.Color, Label(box, box.Text));
                    break;
                }
                case PasswordBox password when Shown(password):
                {
                    if (Surface(password, includeSelf: true) is { } surface && Ink(password.Foreground, surface.Color, surface.Opacity) is { } ink)
                        yield return ("••••", ink, surface.Color, Label(password, "(parool)"));
                    break;
                }
            }
        }
    }

    /// <summary>Not collapsed or hidden anywhere up the tree and enabled (disabled text is dimmed on purpose).</summary>
    private static bool Shown(UIElement element)
    {
        if (!element.IsEnabled) return false;
        for (DependencyObject? d = element; d != null; d = Parent(d))
            if (d is UIElement { Visibility: not Visibility.Visible }) return false;
        return true;
    }

    /// <summary>The colour the text is drawn on: the nearest background up the tree, semi-transparent layers blended over the ones below,
    /// and the product of the Opacity of the elements between the text and that background. Null = not a plain colour (image, gradient).</summary>
    private static (Color Color, double Opacity)? Surface(DependencyObject start, bool includeSelf)
    {
        var layers = new List<Color>();
        double opacity = 1;
        bool found = false;
        for (DependencyObject? d = start; d != null; d = Parent(d))
        {
            Brush? brush = d switch
            {
                TextBlock t when includeSelf && ReferenceEquals(t, start) => t.Background,
                Control c when includeSelf && ReferenceEquals(c, start) => c.Background,
                Panel p => p.Background,
                Border b => b.Background,
                Page page => page.Background,
                Window window => window.Background,
                _ => null,
            };
            if (brush is SolidColorBrush solid)
            {
                byte alpha = (byte)Math.Round(solid.Color.A * Math.Clamp(solid.Opacity, 0, 1));
                if (alpha > 0)
                {
                    layers.Add(Color.FromArgb(alpha, solid.Color.R, solid.Color.G, solid.Color.B));
                    if (alpha == 255) { found = true; break; }
                }
            }
            else if (brush != null) return null;
            if (layers.Count == 0 && d is UIElement element) opacity *= element.Opacity;   // dims the text, not yet the background
        }
        // Nothing opaque below: a window that is not shown has no background of its own → the system window colour (white).
        var color = found ? layers[^1] : Colors.White;
        for (int i = layers.Count - (found ? 2 : 1); i >= 0; i--) color = Over(layers[i], color);
        return (color, opacity);
    }

    /// <summary>The drawn text colour: the brush colour blended over the background by its own alpha and the element opacity. Null = no plain colour.</summary>
    private static Color? Ink(Brush? foreground, Color background, double opacity)
    {
        if (foreground is not SolidColorBrush solid) return null;
        double alpha = solid.Color.A / 255.0 * Math.Clamp(solid.Opacity, 0, 1) * Math.Clamp(opacity, 0, 1);
        if (alpha <= 0.05) return null;   // invisible on purpose (placeholder, animation start)
        return Over(Color.FromArgb((byte)Math.Round(alpha * 255), solid.Color.R, solid.Color.G, solid.Color.B), background);
    }

    private static Color Over(Color top, Color bottom)
    {
        double a = top.A / 255.0;
        byte Mix(byte t, byte b) => (byte)Math.Round(t * a + b * (1 - a));
        return Color.FromRgb(Mix(top.R, bottom.R), Mix(top.G, bottom.G), Mix(top.B, bottom.B));
    }

    private static DependencyObject? Parent(DependencyObject d)
        => (d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : null) ?? LogicalTreeHelper.GetParent(d);

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        var stack = new Stack<DependencyObject>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var current = stack.Pop();
            yield return current;
            if (current is not (Visual or System.Windows.Media.Media3D.Visual3D)) continue;
            for (int i = VisualTreeHelper.GetChildrenCount(current) - 1; i >= 0; i--)
                stack.Push(VisualTreeHelper.GetChild(current, i));
        }
    }

    private static string Label(FrameworkElement element, string text)
    {
        string shortText = text.Length > 40 ? text[..37] + "…" : text;
        return string.IsNullOrEmpty(element.Name) ? $"'{shortText.Replace('\n', ' ')}'" : $"{element.Name} '{shortText.Replace('\n', ' ')}'";
    }

    private static string Hex(Color color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}";
}
