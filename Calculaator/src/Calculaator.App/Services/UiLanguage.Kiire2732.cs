namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>
/// Jüri 02.11: kiire nesting ja „Täpsem nesting” – nupp parempoolses paneelis ja Reeglite „Esimene nesting” inglise keeles
/// (UiLanguage leiab välja English27* peegeldusega). Kaardi pealkirjad tulevad koodist (NestPage.xaml.cs, L).
/// </summary>
public static partial class UiLanguage
{
    private static readonly Dictionary<string, string> English2732Kiire = new(StringComparer.Ordinal)
    {
        ["Täpsem nesting"] = "Precise nesting",
        ["Arvutab paigutuse uuesti täis otsinguga: sinu pööramine ja reeglid, kõik lubatud nurgad, täpsem kontuur.\nVõib kesta kuni „Arvutusaja” (Reeglid → Täpsem) lõpuni – automaatne kuni 5 min.\nPraegune paigutus jääb ekraanile; uus asendab selle ainult siis, kui see on vähemalt sama hea. „Kasuta parimat” jätab parima seni leitud.\nKiirklahv: Ctrl+F5 või Shift+F5 (F5 arvutab uuesti, Esc peatab)."] =
            "Calculates the layout again with the full search: your rotation and rules, every allowed angle, a finer outline.\nIt can take up to the “Calculation time” (Rules → Advanced) – automatic up to 5 min.\nThe current layout stays on screen; the new one replaces it only when it is at least as good. “Use best” keeps the best found so far.\nShortcut: Ctrl+F5 or Shift+F5 (F5 recalculates, Esc stops).",
        ["Esimene nesting"] = "First nesting",
        ["Kiire (soovitatud)"] = "Quick (recommended)",
        ["Täpne"] = "Precise",
        ["Kiire: esimene paigutus umbes 10 sekundiga (nurgad 0° ja 180°, ühe detaili paljud eksemplarid mustrina). Täpsema paigutuse annab nupp „Täpsem nesting”.\nTäpne: alati täis otsing „Arvutusaja” järgi (kuni 5 min)."] =
            "Quick: the first layout in about 10 seconds (angles 0° and 180°, many copies of one part as a pattern). The “Precise nesting” button gives a denser layout.\nPrecise: always the full search by the “Calculation time” (up to 5 min).",
        ["Täpsema nestingu (ja „Esimene nesting: Täpne”) arvutusaeg. Automaatne lõpetab, kui paigutus enam ei parane; pikem aeg annab tihedama paigutuse. Kõige rohkem 5 minutit, vahetulemused on kohe näha.\nKiire nesting võtab umbes 10 s."] =
            "Calculation time of precise nesting (and of “First nesting: Precise”). Automatic stops when the layout no longer improves; a longer time gives a denser layout. At most 5 minutes, intermediate results are shown at once.\nQuick nesting takes about 10 s.",
    };
}
