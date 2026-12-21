namespace FinestSteelCalculator.Core.Models;

/// <summary>
/// Lõikeaja allika lüliti (AppSettings.CutTimeSource, settings.json võti "cut_time_source"): millist allikat
/// PricingService detaili lõikeaja jaoks kasutab. Jüri 25.09: seadetest saab ümber lülitada, kas „Calculaatori
/// andmebaas” (TruTops LTT tabel) või genereeritud LTT lõikefailidest (BySofti kalibreering).
/// 2.7.16: „auto” = masina oma järjekord (AppSettings.CutTimeSourceByMachine, <see cref="Order"/>); „ltt” ja „calibration”
/// jäävad kõigi masinate ülekirjutuseks nagu 2.7.15-s.
/// </summary>
public static class CutTimeSources
{
    /// <summary>Masina järjekord (<see cref="AppSettings.CutTimeSourceByMachine"/>); masinal ilma võtmeta 2.7.15 järjekord
    /// TruTops LTT → BySofti kalibreering → tehnoloogiareeglid.</summary>
    public const string Auto = "auto";
    /// <summary>Ainult TruTops LTT tabel: rea puudumisel (või sidumata masinal) tehnoloogiareeglid, kalibreeringut ei kasutata.</summary>
    public const string Ltt = "ltt";
    /// <summary>LTT jäetakse vahele: BySofti lõikefailidest genereeritud kalibreering → tehnoloogiareeglid.</summary>
    public const string Calibration = "calibration";
    /// <summary>BySofti PAR-mudel (ainult masina järjekorras; vajab kohalikku PAR-vahemälu bysoft_par.json).</summary>
    public const string BySoftPar = "bysoft_par";
    /// <summary>Tehnoloogiareeglid või baastabel; alati kaudselt viimane.</summary>
    public const string Rules = "rules";

    /// <summary>Masina järjekorra lubatud sõned.</summary>
    public static readonly IReadOnlyList<string> Known = new[] { Ltt, Calibration, BySoftPar, Rules };

    /// <summary>2.7.15 „auto” järjekord (ja masin, mida cut_time_source_by_machine-is pole).</summary>
    public static readonly IReadOnlyList<string> LegacyAutoOrder = new[] { Ltt, Calibration, Rules };

    /// <summary>Tundmatu, tühi või teisiti kirjutatud väärtus = automaatne.</summary>
    public static string Normalize(string? value) => (value ?? string.Empty).Trim().ToLowerInvariant() switch
    {
        Ltt => Ltt,
        Calibration => Calibration,
        _ => Auto,
    };

    /// <summary>Üks masina järjekorra sõne normaliseeritult ("LTT " → "ltt"); tundmatu → tühi.</summary>
    public static string NormalizeSource(string? value)
    {
        var v = (value ?? string.Empty).Trim().ToLowerInvariant();
        return Known.Contains(v) ? v : string.Empty;
    }

    /// <summary>Masina oma loend settings.json-ist (id tõstutundetult); null, kui masinal võtit pole.</summary>
    public static List<string>? MachineList(AppSettings? settings, string? machineId)
    {
        var map = settings?.CutTimeSourceByMachine;
        if (map == null || map.Count == 0 || string.IsNullOrWhiteSpace(machineId)) return null;
        string id = machineId.Trim();
        if (map.TryGetValue(id, out var list)) return list ?? new List<string>();
        foreach (var kv in map)
            if (string.Equals(kv.Key?.Trim(), id, StringComparison.OrdinalIgnoreCase))
                return kv.Value ?? new List<string>();
        return null;
    }

    /// <summary>Kas masinal on oma järjekord (võti cut_time_source_by_machine-is).</summary>
    public static bool HasMachineOrder(AppSettings? settings, string? machineId) => MachineList(settings, machineId) != null;

    /// <summary>Kas masina oma loendis on <paramref name="source"/> (normaliseeritult); false, kui võtit pole.</summary>
    public static bool MachineListContains(AppSettings? settings, string? machineId, string source)
        => MachineList(settings, machineId) is { } list && list.Any(s => NormalizeSource(s) == source);

    /// <summary>
    /// Masina lõikeaja allikate järjekord: üldine „ltt” → ["ltt","rules"]; üldine „calibration” → ["calibration","rules"];
    /// „auto” → masina loend (normaliseeritud, tundmatud ja kordused välja, „rules” lõppu) või selle puudumisel
    /// ["ltt","calibration","rules"] (2.7.15).
    /// </summary>
    public static IReadOnlyList<string> Order(AppSettings? settings, MachineConfig? machine)
    {
        string general = Normalize(settings?.CutTimeSource);
        if (general == Ltt) return new[] { Ltt, Rules };
        if (general == Calibration) return new[] { Calibration, Rules };
        var list = MachineList(settings, machine?.Id);
        if (list == null) return LegacyAutoOrder.ToArray();
        return NormalizeOrder(list);
    }

    /// <summary>Loend normaliseeritult: tundmatud ja kordused välja, „rules” alati viimane.</summary>
    public static IReadOnlyList<string> NormalizeOrder(IEnumerable<string?>? list)
    {
        var result = new List<string>();
        foreach (var s in list ?? Array.Empty<string?>())
        {
            var n = NormalizeSource(s);
            if (n.Length == 0 || n == Rules || result.Contains(n)) continue;
            result.Add(n);
        }
        result.Add(Rules);
        return result;
    }

    /// <summary>Tundmatud sõned masina loendis (validaatori hoiatus).</summary>
    public static IEnumerable<string> UnknownSources(IEnumerable<string?>? list)
        => (list ?? Array.Empty<string?>()).Where(s => NormalizeSource(s).Length == 0).Select(s => s ?? "null");
}

/// <summary>CalcResult.CutTimeSourceKind väärtused: millisest allikast detaili lõikeaeg tuli.</summary>
public static class CutTimeSourceKinds
{
    public const string Ltt = "ltt";
    public const string Calibration = "calibration";
    /// <summary>Kalibreeringu lähim kiht (kuni 1 mm väljaspool kalibreeritud paksusi), märgitud kalibreerimata.</summary>
    public const string NearestLayer = "nearest_layer";
    public const string BySoftPar = "bysoft_par";
    public const string Rules = "rules";
}
