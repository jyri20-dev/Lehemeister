namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>2.7.36 Pistik: Ekspordi menüü kirje staatilised tekstid inglise keeles (akna tekstid tulevad L(et, en) kaudu).</summary>
public static partial class UiLanguage
{
    private static readonly Dictionary<string, string> English2736Pistik = new(StringComparer.Ordinal)
    {
        ["Pistik: artiklid ja operatsioonid Monitori…"] = "Pistik: parts and operations to Monitor…",
        ["Loob Monitoris iga detaili artikli koos operatsioonide, aegade, materjalirea ja joonistega ning pakkumise (endise pistiku töö ühes aknas). Enne saatmist näitab eelkontrolli."] =
            "Creates a Monitor part for every part with operations, times, material row and drawings, plus the quote (the former connector's work in one window). Shows a pre-check before sending.",
        ["Pistik: ava Monitori xlsx…"] = "Pistik: open a Monitor xlsx…",
        ["Avab valmis Monitori xlsx-i (TruTops Calculate'i või Calculaatori fail, leht Table p. 1) Pistiku aknas: eelkontroll ja saatmine ilma paigutuseta."] =
            "Opens a ready Monitor xlsx (a TruTops Calculate or Calculaator file, sheet Table p. 1) in the Pistik window: pre-check and sending without a nesting.",
    };
}
