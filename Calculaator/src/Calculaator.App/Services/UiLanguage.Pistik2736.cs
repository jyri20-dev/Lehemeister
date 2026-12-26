namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>2.7.36 Pistik: Ekspordi menüü kirje staatilised tekstid inglise keeles (akna tekstid tulevad L(et, en) kaudu).</summary>
public static partial class UiLanguage
{
    private static readonly Dictionary<string, string> English2736Pistik = new(StringComparer.Ordinal)
    {
        ["Pistik: artiklid ja operatsioonid Monitori…"] = "Pistik: parts and operations to Monitor…",
        ["Loob Monitoris iga detaili artikli koos operatsioonide, aegade, materjalirea ja joonistega ning pakkumise (endise pistiku töö ühes aknas). Enne saatmist näitab eelkontrolli."] =
            "Creates a Monitor part for every part with operations, times, material row and drawings, plus the quote (the former connector's work in one window). Shows a pre-check before sending.",
    };
}
