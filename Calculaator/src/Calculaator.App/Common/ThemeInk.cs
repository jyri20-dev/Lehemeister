using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace FinestSteelCalculator.App.Wpf.Common;

/// <summary>
/// Jüri 03.11 (tume ja hele teema loetavaks): koodis loodud elementide värvid teema võtmetest. Ressursiviide
/// (<see cref="FrameworkElement.SetResourceReference"/>) vahetub koos teemaga (☀ nupp, <see cref="Services.ThemeService"/>); koodis loodud
/// pintsel (<c>Brushes.Crimson</c>, <c>new SolidColorBrush(...)</c>) jääb vanaks ja oli tumedas teemas tumedal pinnal tume või heledal hele.
/// Joonistel (<c>OnRender</c>) valib <see cref="IsDark(Brush?)"/> joone värvi selle pinna järgi, millele joonistatakse.
/// </summary>
public static class ThemeInk
{
    /// <summary>Teksti värv teema võtmest (TextBlock, Control, TextElement – sama omadus <see cref="TextElement.ForegroundProperty"/>).</summary>
    public static T Fg<T>(this T element, string key) where T : FrameworkElement
    {
        element.SetResourceReference(TextElement.ForegroundProperty, key);
        return element;
    }

    /// <summary>Stiili setter, mis viitab teema võtmele (DynamicResource) – koodis loodud stiilid ja päästikud.</summary>
    public static Setter Setter(DependencyProperty property, string key) => new(property, new DynamicResourceExtension(key));

    /// <summary>Kas pind on tume (suhteline heledus alla 0,25; läbipaistev pind loetakse heledaks paberiks).</summary>
    public static bool IsDark(Brush? surface) => surface is SolidColorBrush { Color.A: > 0 } solid && Luminance(solid.Color) < 0.25;

    /// <summary>WCAG suhteline heledus 0…1.</summary>
    public static double Luminance(Color color)
    {
        static double Channel(byte value)
        {
            double c = value / 255.0;
            return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Channel(color.R) + 0.7152 * Channel(color.G) + 0.0722 * Channel(color.B);
    }

    /// <summary>WCAG kontrastisuhe 1…21 (tekst vähemalt 4,5, suur tekst ja jooned vähemalt 3).</summary>
    public static double Contrast(Color a, Color b)
    {
        double la = Luminance(a), lb = Luminance(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    /// <summary>Külmutatud pintsel joonistele (heleda ja tumeda pinna värvipaar valitakse <see cref="IsDark(Brush?)"/> järgi).</summary>
    public static SolidColorBrush Frozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}
