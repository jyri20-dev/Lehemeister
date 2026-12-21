namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>
/// Jüri 08.11 (kiri v2: „zoomiks kursori asukohale”): nestingu lõuendi suum hiire kohale. Lõuend on kerimisvaates (ScrollViewer); joonis
/// on lõuendil kohas <c>c = origin + maailm × mõõtkava</c> ja vaates kohas <c>v = c − kerimisnihe</c>. Suumi järel valitakse uus kerimisnihe nii,
/// et hiire all olnud lehe punkt jääb hiire alla. Ühe telje kaupa (Y-telg on lõuendil ümberpööratud, kuid samuti lineaarne mõõtkavas).
/// WPF-ist sõltumatu (test: tests/Workspace).
/// </summary>
public static class CanvasZoom
{
    /// <summary>Uus kerimisnihe ühel teljel. <paramref name="canvasPoint"/> = hiire koht lõuendil enne suumi, <paramref name="viewportPoint"/> = hiire
    /// koht vaates (kerimisvaate nurgast), <paramref name="origin"/> = lehe nurk lõuendil (joonlaua laius + vahe), mõõtkavad enne ja pärast.
    /// Vigase sisendi korral jääb punkt sinna, kus see oli (nihe = lõuendi punkt − vaate punkt).</summary>
    public static double OffsetToKeepPoint(double canvasPoint, double viewportPoint, double origin, double oldScale, double newScale)
    {
        if (!(oldScale > 0) || !(newScale > 0) || !double.IsFinite(oldScale) || !double.IsFinite(newScale)
            || !double.IsFinite(canvasPoint) || !double.IsFinite(viewportPoint) || !double.IsFinite(origin))
            return Math.Max(0, canvasPoint - viewportPoint);
        double world = (canvasPoint - origin) / oldScale;
        return origin + world * newScale - viewportPoint;
    }

    /// <summary>Kerimisnihe lubatud vahemikku (0 … sisu − vaade); kui sisu mahub vaatesse, siis 0.</summary>
    public static double Clamp(double offset, double extent, double viewport)
        => double.IsFinite(offset) ? Math.Clamp(offset, 0, Math.Max(0, extent - viewport)) : 0;

    /// <summary>Järgmine suumitegur: tegur × samm, piiratud vahemikku [<paramref name="min"/>, <paramref name="max"/>].</summary>
    public static double NextZoom(double zoom, double factor, double min, double max)
        => Math.Clamp(double.IsFinite(zoom * factor) && zoom * factor > 0 ? zoom * factor : zoom, min, max);
}
