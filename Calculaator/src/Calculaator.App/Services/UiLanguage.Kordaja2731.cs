namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>
/// Jüri 28.10: masina „Aja kordaja” (machines.json time_multiplier) staatilised tekstid inglise keeles – Masinad lehe veerg ja väli,
/// Seadete vahekaardi „Lõikeaeg ja inimfaktor” väli; aja muutus %, selgitus ja kalkulaator. UiLanguage leiab välja English27* peegeldusega (UiLanguage.cs lõpp).
/// </summary>
public static partial class UiLanguage
{
    private static readonly Dictionary<string, string> English2731Kordaja = new(StringComparer.Ordinal)
    {
        ["Aja kordaja"] = "Time multiplier",
        ["Lõikeaja kordaja selle masina kõigile aegadele (nt 1,38 = 38 % pikem), et aeg vastaks TruTopsile/tegelikkusele."] =
            "Cutting time multiplier for all times of this machine (e.g. 1.38 = 38 % longer), so that the time matches TruTops/reality.",
        ["Lõikeaja kordaja selle masina kõigile aegadele (nt 1,38 = 38 % pikem), et aeg vastaks TruTopsile/tegelikkusele. 1,00 = muutmata; lubatud 0,2…5,0."] =
            "Cutting time multiplier for all times of this machine (e.g. 1.38 = 38 % longer), so that the time matches TruTops/reality. 1.00 = unchanged; allowed 0.2…5.0.",
        ["Kordaja = õige aeg / Calculaatori aeg (nt FIBER1 0,40 / 0,29 ≈ 1,38). Mõjub Monitori aegadele, nestingu koguajale ja detaili ajale."] =
            "Multiplier = correct time / Calculaator time (e.g. FIBER1 0.40 / 0.29 ≈ 1.38). Applies to the Monitor times, the nesting total time and the part time.",
        ["Lõikeaja kordaja selle masina kõigile aegadele (nt 1,38 = 38 % pikem), et aeg vastaks TruTopsile/tegelikkusele. Kordaja = õige aeg / Calculaatori aeg; 1,00 = muutmata, lubatud 0,2…5,0."] =
            "Cutting time multiplier for all times of this machine (e.g. 1.38 = 38 % longer), so that the time matches TruTops/reality. Multiplier = correct time / Calculaator time; 1.00 = unchanged, allowed 0.2…5.0.",
        // Jüri 28.10: aja muutus % ja kordaja seotud väljad, selgitus ja kalkulaator (Masinad leht, Seaded → Lõikeaeg ja inimfaktor)
        ["Aja kordaja / %"] =
            "Time multiplier / %",
        ["Lõikeaja kordaja selle masina kõigile aegadele ja sama protsendina: 1,38 (+38 %) = aeg 38 % pikem, 0,90 (−10 %) = 10 % lühem, 1,00 (0 %) = parandust pole. Kordaja = õige aeg / Calculaatori aeg; masinaaeg × kordaja."] =
            "Cutting time multiplier for all times of this machine and the same as a percentage: 1.38 (+38 %) = time 38 % longer, 0.90 (−10 %) = 10 % shorter, 1.00 (0 %) = no correction. Multiplier = correct time / Calculaator time; machine time × multiplier.",
        ["AJA KORDAJA (kõik lõikeajad)"] =
            "TIME MULTIPLIER (all cutting times)",
        ["Aja kordaja: parandus selle masina kõigile lõikeaegadele. Masinaaeg × kordaja; kordaja = 1 + % / 100. +38 % = 1,38 (aeg 38 % pikem), −10 % = 0,90 (10 % lühem), 0 % = 1,00 (parandust pole). Kordaja = õige aeg / Calculaatori aeg. Lubatud −80 … +400 % (kordaja 0,2…5,0)."] =
            "Time multiplier: a correction for all cutting times of this machine. Machine time × multiplier; multiplier = 1 + % / 100. +38 % = 1.38 (time 38 % longer), −10 % = 0.90 (10 % shorter), 0 % = 1.00 (no correction). Multiplier = correct time / Calculaator time. Allowed −80 … +400 % (multiplier 0.2…5.0).",
        ["Aja muutus %"] =
            "Time change %",
        ["Kordaja"] =
            "Multiplier",
        ["Mitu protsenti on aeg pikem (+) või lühem (−): nt +38, −10 või 0. „+” ja „%” võib kirjutada, koma või punkt. Kordaja täitub ise (1 + % / 100). Lubatud −80 … +400 %."] =
            "How many percent the time is longer (+) or shorter (−): e.g. +38, −10 or 0. You may type “+” and “%”, comma or dot. The multiplier is filled in automatically (1 + % / 100). Allowed −80 … +400 %.",
        ["Lõikeaja kordaja selle masina kõigile aegadele (nt 1,38 = 38 % pikem), et aeg vastaks TruTopsile/tegelikkusele. 1,00 = muutmata; lubatud 0,2…5,0. Protsent täitub ise."] =
            "Cutting time multiplier for all times of this machine (e.g. 1.38 = 38 % longer), so that the time matches TruTops/reality. 1.00 = unchanged; allowed 0.2…5.0. The percentage is filled in automatically.",
        ["Mis see on?"] =
            "What is it?",
        ["Parandus selle masina kõigile lõikeaegadele (LTT tabel, BySofti kalibreering, arvutuslik aeg), et Calculaatori aeg vastaks TruTopsile või tegelikule ajale. Sisesta protsent või kordaja – teine täitub ise."] =
            "A correction for all cutting times of this machine (LTT table, BySoft calibration, calculated time), so that the Calculaator time matches TruTops or the real time. Enter the percentage or the multiplier – the other is filled in automatically.",
        ["Kuidas mõjub?"] =
            "What does it affect?",
        ["Masinaaeg × kordaja. +38 % (kordaja 1,38) teeb aja 38 % pikemaks, −10 % (0,90) 10 % lühemaks. Mõjub Monitori ekspordi aegadele (veerud C ja D), nestingu koguajale, detaili ajale ja hinnale (kui hinnad on sees). LTT aja korrektsioon (ainult LTT ajad) rakendub enne seda."] =
            "Machine time × multiplier. +38 % (multiplier 1.38) makes the time 38 % longer, −10 % (0.90) 10 % shorter. Affects the Monitor export times (columns C and D), the nesting total time, the part time and the price (when prices are shown). The LTT time correction (LTT times only) is applied before it.",
        ["Kuidas arvutada?"] =
            "How to calculate it?",
        ["Õige aeg / Calculaatori aeg. Nt TruTops 0,40 min, Calculaator 0,29 min → 0,40 / 0,29 = 1,38 → +38 %. Võta mitme detaili koguaeg, mitte üks ümardatud aeg."] =
            "Correct time / Calculaator time. E.g. TruTops 0.40 min, Calculaator 0.29 min → 0.40 / 0.29 = 1.38 → +38 %. Use the total time of several parts, not one rounded time.",
        ["0 % / kordaja 1,00 = parandust pole."] =
            "0 % / multiplier 1.00 = no correction.",
        ["Õige aeg (min)"] =
            "Correct time (min)",
        ["TruTopsi või tegelikult mõõdetud aeg minutites (parem mitme detaili koguaeg)."] =
            "TruTops time or the really measured time in minutes (better the total of several parts).",
        ["Calculaatori aeg (min)"] =
            "Calculaator time (min)",
        ["Calculaatori aeg samadele detailidele minutites, kui kordaja on 1,00 (parandus pole veel sees)."] =
            "Calculaator time for the same parts in minutes with multiplier 1.00 (correction not yet included).",
        ["Arvuta kordaja"] =
            "Calculate multiplier",
        ["Kordaja = õige aeg / Calculaatori aeg (ümardatud 2 kohani); täidab protsendi ja kordaja välja."] =
            "Multiplier = correct time / Calculaator time (rounded to 2 decimals); fills in the percentage and multiplier fields.",
        ["Mis see on: parandus selle masina kõigile lõikeaegadele (LTT tabel, BySofti kalibreering, arvutuslik aeg), et Calculaatori aeg vastaks TruTopsile või tegelikule ajale."] =
            "What it is: a correction for all cutting times of this machine (LTT table, BySoft calibration, calculated time), so that the Calculaator time matches TruTops or the real time.",
        ["Kuidas mõjub: masinaaeg × kordaja. +38 % (kordaja 1,38) teeb aja 38 % pikemaks, −10 % (0,90) 10 % lühemaks. Mõjub Monitori ekspordi aegadele (veerud C ja D), nestingu koguajale, detaili ajale ja hinnale (kui hinnad on sees). LTT aja korrektsioon (ainult LTT ajad) rakendub enne seda."] =
            "How it works: machine time × multiplier. +38 % (multiplier 1.38) makes the time 38 % longer, −10 % (0.90) 10 % shorter. Affects the Monitor export times (columns C and D), the nesting total time, the part time and the price (when prices are shown). The LTT time correction (LTT times only) is applied before it.",
        ["Kuidas arvutada: õige aeg / Calculaatori aeg. Nt TruTops 0,40 min, Calculaator 0,29 min → 0,40 / 0,29 = 1,38 → +38 %. Võta mitme detaili koguaeg, mitte üks ümardatud aeg."] =
            "How to calculate: correct time / Calculaator time. E.g. TruTops 0.40 min, Calculaator 0.29 min → 0.40 / 0.29 = 1.38 → +38 %. Use the total time of several parts, not one rounded time.",
    };
}
