namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>
/// 2.7.17 viimistlus: nestingu lehe valmis-olekurea lõpp (<c>SharedState.GetSheetPriorityLabel</c>; <c>NestPage</c> tõlgib selle
/// <see cref="UiLanguage.Translate"/>-iga) – inglise keeles lõppes rida eestikeelse „Kasuta valitud järjekorda”-ga. UiLanguage leiab
/// välja English2717NestRun peegeldusega (UiLanguage.cs lõpp) – sama register mis Perf2717-l.
/// </summary>
public static partial class UiLanguage
{
    private static readonly Dictionary<string, string> English2717NestRun = new(StringComparer.Ordinal)
    {
        ["Kasuta valitud järjekorda"] = "Use the selected order",
        ["Eelista väiksemat lehte"] = "Prefer the smaller sheet",
        ["Eelista suuremat lehte"] = "Prefer the larger sheet",
    };
}
