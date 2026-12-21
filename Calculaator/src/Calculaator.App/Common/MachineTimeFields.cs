using FinestSteelCalculator.Core.Common;
using FinestSteelCalculator.Core.Models;
using System.Globalization;
using System.Windows.Controls;

namespace FinestSteelCalculator.App.Wpf.Common;

/// <summary>
/// Masina lõikeaja väljade lugemine ja kontroll (2.7.16 spetsifikatsioon ptk 1.3.4 ja 4.2): ühine Masinad lehele ja Seadete
/// vahekaardile „Lõikeaeg ja inimfaktor”. Arvud loetakse lokaadist sõltumatult (<see cref="NumberInput"/>: „1,5” = „1.5”), piirid
/// on siin ühes kohas. Vigane väli märgitakse punaseks (<see cref="InputFeedback"/>) ja lugemine annab false – kutsuja ei salvesta.
/// Väli võib olla <see cref="TextBox"/> või (redigeeritav) <see cref="ComboBox"/>.
/// </summary>
public static class MachineTimeFields
{
    // ── Piirid (ptk 4.2 plokk 3; boost ptk 1.3.4 = LttBoostParams.NumberRanges) ──────────────────────
    public const int LttPowerMaxW = 100_000;
    public const double LensMinInch = 1, LensMaxInch = 20;
    public const double CornerAccelMin = 0.1, CornerAccelMax = 100;
    public const double ContourOverheadMax = 5;
    public const double CornerCycleMax = 2;
    public const int ActivityFactorMin = 0, ActivityFactorMax = 100;
    /// <summary>LTT aja korrektsioon: ≤ 0 on viga, väljaspool 10…300 % hoiatus (ptk 4.2).</summary>
    public const double TimeCorrectionWarnMin = 10, TimeCorrectionWarnMax = 300;
    public const double VariantScoreMin = -100, VariantScoreMax = 100;
    public const double ThicknessMaxMm = 999;
    /// <summary>LTT materjalid, millel võib rea kiirendus piirata (ptk 4.2 „Rea kiirendusega materjalid”).</summary>
    public static readonly IReadOnlyList<string> RowAccelMaterials = new[] { "1.0038", "1.4301", "AlMg3", "Cu", "CuZn", "Ti" };

    /// <summary>Välja tekst (TextBox, ComboBox – redigeeritava tekst või valitud rea tekst).</summary>
    public static string TextOf(Control? control) => control switch
    {
        TextBox t => t.Text ?? string.Empty,
        ComboBox c => c.Text ?? string.Empty,
        _ => string.Empty,
    };

    /// <summary>Arv (lokaadist sõltumatult) vahemikus [<paramref name="min"/>, <paramref name="max"/>]; tekst või väljaspool = false.</summary>
    public static bool TryParseInRange(string? text, double min, double max, out double value, params string[] units)
        => NumberInput.TryParse(text, out value, units) && value >= min - 1e-12 && value <= max + 1e-12;

    /// <summary>Täisarv vahemikus.</summary>
    public static bool TryParseIntInRange(string? text, int min, int max, out int value, params string[] units)
        => NumberInput.TryParseInt(text, out value, units) && value >= min && value <= max;

    /// <summary>Arvu väli vahemikus; vigane märgitakse teatega „<paramref name="label"/> peab olema arv min…max unit”.</summary>
    public static bool Range(Control? box, string label, double min, double max, string unit, out double value)
    {
        bool ok = TryParseInRange(TextOf(box), min, max, out value, UnitsOf(unit));
        InputFeedback.Show(box, ok, RangeMessage(label, min, max, unit));
        return ok;
    }

    /// <summary>Arvu väli ≥ <paramref name="min"/> (ülemise piirita).</summary>
    public static bool AtLeast(Control? box, string label, double min, string unit, out double value)
    {
        bool ok = NumberInput.TryParse(TextOf(box), out value, UnitsOf(unit)) && value >= min;
        InputFeedback.Show(box, ok, $"{label} peab olema arv ≥ {Fmt(min)}{UnitSuffix(unit)} (nt 0,5 või 0.5).");
        return ok;
    }

    /// <summary>Täisarvu väli vahemikus.</summary>
    public static bool IntRange(Control? box, string label, int min, int max, string unit, out int value)
    {
        bool ok = TryParseIntInRange(TextOf(box), min, max, out value, UnitsOf(unit));
        InputFeedback.Show(box, ok, $"{label} peab olema täisarv {min}…{max}{UnitSuffix(unit)}.");
        return ok;
    }

    /// <summary>Valikuline arv: tühi = null, muidu vahemikus.</summary>
    public static bool OptionalRange(Control? box, string label, double min, double max, string unit, out double? value)
    {
        value = null;
        string text = TextOf(box).Trim();
        if (text.Length == 0)
        {
            InputFeedback.Clear(box);
            return true;
        }
        bool ok = TryParseInRange(text, min, max, out double v, UnitsOf(unit));
        if (ok) value = v;
        InputFeedback.Show(box, ok, RangeMessage(label, min, max, unit) + " Tühi = puudub.");
        return ok;
    }

    public static string RangeMessage(string label, double min, double max, string unit)
        => $"{label} peab olema arv {Fmt(min)}…{Fmt(max)}{UnitSuffix(unit)} (nt {Fmt(Math.Clamp(1.5, min, max))}; koma või punkt).";

    // ── Masinad lehe plokid (Ui.Smoke kutsub MachinesPage meetodeid peegeldusega; need delegeerivad siia) ───────

    /// <summary>LTT seos ja calculate-mudeli väljad: grupp (suurtähed; grupile on vaja võimsust), võimsus 1…100 000 W või tühi,
    /// objektiiv 1…20 tolli või tühi, nurga kiirendus 0,1…100 m/s², kontuuri lisaaeg 0…5 s.</summary>
    public static bool TryReadLtt(Control group, Control power, Control lens, Control accel, Control overhead,
        out string groupValue, out int powerW, out double? lensInch, out double accelValue, out double overheadValue)
    {
        groupValue = TextOf(group).Trim().ToUpperInvariant();
        string powerText = TextOf(power).Trim();
        powerW = 0;
        bool okPower = powerText.Length == 0 || TryParseIntInRange(powerText, 1, LttPowerMaxW, out powerW, "W");
        if (!okPower) powerW = 0;
        InputFeedback.Show(power, okPower, $"LTT võimsus peab olema positiivne täisarv vattides kuni {LttPowerMaxW.ToString("N0", CultureInfo.GetCultureInfo("et-EE"))} (nt 6000) või tühi.");
        string lensText = TextOf(lens).Trim();
        lensInch = null;
        double lensValue = 0;
        bool okLens = lensText.Length == 0 || TryParseInRange(lensText, LensMinInch, LensMaxInch, out lensValue, "\"", "″");
        if (okLens && lensText.Length > 0) lensInch = lensValue;
        InputFeedback.Show(lens, okLens, "Objektiiv peab olema arv 1…20 tolli (nt 7,9) või tühi.");
        bool okAccel = Range(accel, "Nurga kiirendus", CornerAccelMin, CornerAccelMax, "m/s²", out accelValue);
        bool okOverhead = Range(overhead, "Kontuuri lisaaeg", 0, ContourOverheadMax, "s", out overheadValue);
        bool okGroup = groupValue.Length == 0 || powerW > 0;
        InputFeedback.Show(group, okGroup, "LTT grupile on vaja ka võimsust (W).");
        return okPower && okLens && okAccel && okOverhead && okGroup;
    }

    /// <summary>TruTops Calculate: aktiivsusfaktor täisarv 0…100 %, LTT aja korrektsioon arv &gt; 0 % (väljaspool 10…300 % hoiatus,
    /// vt <see cref="TimeCorrectionWarning"/>).</summary>
    public static bool TryReadTruTopsCalculate(Control activity, Control correction, out int activityPct, out double correctionPct)
    {
        bool okActivity = IntRange(activity, "Aktiivsusfaktor", ActivityFactorMin, ActivityFactorMax, "%", out activityPct);
        if (!okActivity)
            InputFeedback.Show(activity, false, "Aktiivsusfaktor peab olema täisarv 0…100 % (TruTopsis STAR12/FIBER1 50, teised 100).");
        bool okCorrection = NumberInput.TryParse(TextOf(correction), out correctionPct, "%") && correctionPct > 0;
        InputFeedback.Show(correction, okCorrection, "LTT aja korrektsioon peab olema arv > 0 % (100 = TruTopsi aeg; 10…300 %).");
        return okActivity && okCorrection;
    }

    /// <summary>Aja kordaja vale väärtuse teade (väljal punane raam + see vihje).</summary>
    public const string TimeMultiplierMessage =
        "Kordaja peab olema arv 0,2…5,0 (= aja muutus −80 % … +400 %), nt 1,38 (+38 %) või 0,90 (−10 %); koma või punkt. 1,00 = parandust pole.";
    /// <summary>Aja muutuse % vale väärtuse teade.</summary>
    public const string TimePercentMessage =
        "Aja muutus peab olema −80 … +400 % (= kordaja 0,2…5,0), nt +38, −10 või 0; „+” ja „%” võib kirjutada. 0 % = parandust pole.";

    /// <summary>Jüri 28.10: aja kordaja (machines.json time_multiplier) arv 0,2…5,0; 1,00 = muutmata. Korrutab masina iga lõikeaja.</summary>
    public static bool TryReadTimeMultiplier(Control box, out double multiplier)
    {
        bool ok = TimeMultiplierText.TryParseFactor(TextOf(box), out multiplier);
        InputFeedback.Show(box, ok, TimeMultiplierMessage);
        return ok;
    }

    /// <summary>Jüri 28.10: seotud väljad „Aja muutus %” ja „Kordaja” salvestamisel. Salvestub kordaja (väljad on
    /// <see cref="TimeMultiplierLink"/> kaudu kooskõlas); protsendiväli peab olema tühi või −80…+400 %, muidu ei salvestata.</summary>
    public static bool TryReadTimeChange(Control percentBox, Control factorBox, out double multiplier)
    {
        bool okFactor = TryReadTimeMultiplier(factorBox, out multiplier);
        string percentText = TextOf(percentBox).Trim();
        bool okPercent = percentText.Length == 0 || TimeMultiplierText.TryParsePercent(percentText, out _);
        InputFeedback.Show(percentBox, okPercent, TimePercentMessage);
        return okFactor && okPercent;
    }

    /// <summary>Hoiatus, kui LTT aja korrektsioon on väljaspool 10…300 % (salvestub, aga Monitori ajad erinevad TruTopsist).</summary>
    public static string? TimeCorrectionWarning(double pct)
        => pct < TimeCorrectionWarnMin || pct > TimeCorrectionWarnMax
            ? $"LTT aja korrektsioon {Fmt(pct)} % on väljaspool tavapärast vahemikku 10…300 %."
            : null;

    /// <summary>2.7.15 käsitsemisajad (machines.json handling_*, legacy-väärtused): arv ≥ 0; lehe kohta minutites, detaili kohta s.</summary>
    public static bool TryReadHandling(Control load, Control unload, Control clean, Control pallet, Control perPart,
        out double loadMin, out double unloadMin, out double cleanMin, out double palletMin, out double perPartS)
    {
        const string minutes = "Käsitsemisaeg peab olema arv ≥ 0 minutit lehe kohta (0 = ei arvestata).";
        bool Read(Control c, out double v, string message, string unit)
        {
            bool ok = NumberInput.TryParse(TextOf(c), out v, unit) && v >= 0;
            InputFeedback.Show(c, ok, message);
            return ok;
        }
        return Read(load, out loadMin, minutes, "min")
             & Read(unload, out unloadMin, minutes, "min")
             & Read(clean, out cleanMin, minutes, "min")
             & Read(pallet, out palletMin, minutes, "min")
             & Read(perPart, out perPartS, "Detaili käsitsemine peab olema arv ≥ 0 sekundit tüki kohta (0 = ei arvestata).", "s");
    }

    // ── Boost-mudel (ltt_boost) ────────────────────────────────────────────

    /// <summary>ltt_boost arvuvälja vahemik ja koodi vaikeväärtus (<see cref="LttBoostParams.NumberRanges"/>).</summary>
    public static (double Min, double Max, double Default) BoostRange(string key)
    {
        foreach (var (k, min, max, def) in LttBoostParams.NumberRanges)
            if (k == key) return (min, max, def);
        throw new ArgumentException($"tundmatu ltt_boost võti {key}", nameof(key));
    }

    /// <summary>Boost-mudeli arvuväljad JSON-võtme järgi (<paramref name="boxes"/>); kõik korras → väärtused <paramref name="target"/>-isse.</summary>
    public static bool TryReadBoost(IReadOnlyDictionary<string, Control> boxes, IReadOnlyDictionary<string, string> labels, LttBoostParams target)
    {
        bool ok = true;
        var values = new Dictionary<string, double>();
        foreach (var (key, min, max, _) in LttBoostParams.NumberRanges)
        {
            if (!boxes.TryGetValue(key, out var box)) continue;
            string label = labels.TryGetValue(key, out var l) ? l : key;
            if (Range(box, label, min, max, BoostUnit(key), out double v)) values[key] = v;
            else ok = false;
        }
        if (!ok) return false;
        foreach (var (key, value) in values) target.Set(key, value);
        return true;
    }

    /// <summary>ltt_boost välja ühik (teadete jaoks).</summary>
    public static string BoostUnit(string key) => key switch
    {
        "corner_accel" or "start_accel" => "m/s²",
        "corner_s" or "contour_s" => "s",
        "rapid_m_min" => "m/min",
        "kk_size_factor" or "mk_size_factor" => "× t",
        _ => string.Empty,
    };

    // ── Tabelite kontroll (DataGrid read) ──────────────────────────────────

    /// <summary>Variandi reeglite vead: regex kehtiv ja mittetühi, min ≤ max (0…999 mm), score −100…100.</summary>
    public static List<string> VariantRuleErrors(IReadOnlyList<LttVariantRule> rules)
    {
        var errors = new List<string>();
        for (int i = 0; i < rules.Count; i++)
        {
            var r = rules[i];
            string row = $"Variandi reegel {i + 1}";
            if (string.IsNullOrWhiteSpace(r.Match) || LttVariantRule.TryRegex(r.Match) == null)
                errors.Add($"{row}: muster „{r.Match}” ei ole kehtiv regulaaravaldis.");
            if (!InThickness(r.MinMm) || !InThickness(r.MaxMm) || r.MinMm > r.MaxMm)
                errors.Add($"{row}: paksus peab olema 0…999 mm ja min ≤ max.");
            if (!(r.Score >= VariantScoreMin && r.Score <= VariantScoreMax))
                errors.Add($"{row}: skoor peab olema −100…100.");
            if (r.Gas.Trim().Length > 0 && !KnownGas(r.Gas))
                errors.Add($"{row}: gaas peab olema tühi, O2, N2 või AIR.");
        }
        return errors;
    }

    /// <summary>KK tabeli vead: materjal mittetühi, min ≤ max, k 0…10.</summary>
    public static List<string> KkTableErrors(IReadOnlyList<LttKkSizeEntry> rows)
    {
        var errors = new List<string>();
        for (int i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            string row = $"KK tabeli rida {i + 1}";
            if (string.IsNullOrWhiteSpace(r.Material)) errors.Add($"{row}: LTT materjal puudub (nt 1.4301, AlMg3).");
            if (!InThickness(r.MinMm) || !InThickness(r.MaxMm) || r.MinMm > r.MaxMm) errors.Add($"{row}: paksus peab olema 0…999 mm ja min ≤ max.");
            if (!(r.K >= LttBoostParams.KkTableMin && r.K <= LttBoostParams.KkTableMax)) errors.Add($"{row}: k peab olema 0…10 (× t).");
        }
        return errors;
    }

    /// <summary>Torke varuväärtuse vead: gaas tühi/O2/N2/AIR, min ≤ max, s 0…60.</summary>
    public static List<string> PierceFallbackErrors(IReadOnlyList<LttPierceFallbackEntry> rows)
    {
        var errors = new List<string>();
        for (int i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            string row = $"Torke varuväärtuse rida {i + 1}";
            if (r.Gas.Trim().Length > 0 && !KnownGas(r.Gas)) errors.Add($"{row}: gaas peab olema tühi, O2, N2 või AIR.");
            if (!InThickness(r.MinMm) || !InThickness(r.MaxMm) || r.MinMm > r.MaxMm) errors.Add($"{row}: paksus peab olema 0…999 mm ja min ≤ max.");
            if (!(r.S >= LttBoostParams.PierceFallbackMin && r.S <= LttBoostParams.PierceFallbackMax)) errors.Add($"{row}: torkeaeg peab olema 0…60 s.");
        }
        return errors;
    }

    /// <summary>Rea kiirendusega materjalid tekstist („AlMg3, 1.4301”); tundmatu materjal → viga (lubatud <see cref="RowAccelMaterials"/>).</summary>
    public static bool TryParseRowAccelMaterials(string? text, out List<string> materials, out string error)
    {
        materials = new List<string>();
        error = string.Empty;
        foreach (var token in (text ?? string.Empty).Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var known = RowAccelMaterials.FirstOrDefault(m => string.Equals(m, token, StringComparison.OrdinalIgnoreCase));
            if (known == null)
            {
                error = $"Tundmatu LTT materjal „{token}” (lubatud: {string.Join(", ", RowAccelMaterials)}).";
                return false;
            }
            if (!materials.Contains(known, StringComparer.OrdinalIgnoreCase)) materials.Add(known);
        }
        return true;
    }

    private static bool InThickness(double v) => double.IsFinite(v) && v >= 0 && v <= ThicknessMaxMm;
    private static bool KnownGas(string gas) => gas.Trim().ToUpperInvariant() is "O2" or "N2" or "AIR";

    /// <summary>Arv tekstina komaga (eesti kirjaviis, lokaadist sõltumatult).</summary>
    public static string Fmt(double value) => value.ToString("0.####", CultureInfo.InvariantCulture).Replace('.', ',');

    /// <summary>Arv väljale: punkt kümnendmärgina (nagu Masinad leht; „1,5” ja „1.5” loetakse samamoodi).</summary>
    public static string Field(double value) => value.ToString("0.####", CultureInfo.InvariantCulture);

    private static string[] UnitsOf(string unit) => unit.Length == 0 ? Array.Empty<string>() : unit switch
    {
        "m/s²" => new[] { "m/s²", "m/s2" },
        "× t" => new[] { "× t", "x t", "×t", "xt" },
        _ => new[] { unit },
    };

    private static string UnitSuffix(string unit) => unit.Length == 0 ? string.Empty : " " + unit;
}

/// <summary>
/// Masina lõikeaja väljad ühes kohas (Seadete „Salvesta masin”): loetakse väljadelt, kontrollitakse <see cref="MachineTimeFields"/>-iga
/// ja kantakse <see cref="ApplyTo"/>-ga machines.json-ist VÄRSKELT laetud masinale (muud väljad jäävad failis olevaks).
/// </summary>
public sealed class MachineTimeValues
{
    public string LttGroup { get; set; } = string.Empty;
    public int LttPowerW { get; set; }
    public string LttGas { get; set; } = string.Empty;
    public double? LttLensInch { get; set; }
    public bool LttEnabled { get; set; } = true;
    public double LttCornerAccelMs2 { get; set; } = 1.8;
    public double LttContourOverheadS { get; set; }
    public string LttCornerModel { get; set; } = LttCornerModels.Stop;
    public double LttCornerCycleS { get; set; } = 0.09;
    public bool LttLeadIn { get; set; }
    public bool LttOptionPcs { get; set; } = true;
    public int ActivityFactorPct { get; set; } = 100;
    public double LttTimeCorrectionPct { get; set; } = 100;
    /// <summary>Jüri 28.10: aja kordaja kõigile aegadele (machines.json time_multiplier).</summary>
    public double TimeMultiplier { get; set; } = 1.0;
    public double GasHourlyRate { get; set; }
    public double ConsumablesHourlyRate { get; set; }
    public string LttModel { get; set; } = LttModels.Calculate;
    public string LttClassMode { get; set; } = string.Empty;
    public string LttTableSource { get; set; } = LttTableSources.Rpt;
    public List<LttVariantRule> LttVariantRules { get; set; } = new();
    public LttBoostParams LttBoost { get; set; } = new();

    public static MachineTimeValues From(MachineConfig m) => new()
    {
        LttGroup = m.LttGroup,
        LttPowerW = m.LttPowerW,
        LttGas = m.LttGas,
        LttLensInch = m.LttLensInch,
        LttEnabled = m.LttEnabled,
        LttCornerAccelMs2 = m.LttCornerAccelMs2,
        LttContourOverheadS = m.LttContourOverheadS,
        LttCornerModel = LttCornerModels.Normalize(m.LttCornerModel),
        LttCornerCycleS = m.LttCornerCycleS,
        LttLeadIn = m.LttLeadIn,
        LttOptionPcs = m.LttOptionPcs,
        ActivityFactorPct = m.ActivityFactorPct,
        LttTimeCorrectionPct = m.LttTimeCorrectionPct,
        TimeMultiplier = m.TimeMultiplier,
        GasHourlyRate = m.GasHourlyRate,
        ConsumablesHourlyRate = m.ConsumablesHourlyRate,
        LttModel = LttModels.Normalize(m.LttModel),
        LttClassMode = m.LttClassMode,
        LttTableSource = LttTableSources.Normalize(m.LttTableSource),
        LttVariantRules = (m.LttVariantRules ?? new()).Where(r => r != null).Select(r => r.Clone()).ToList(),
        LttBoost = (m.LttBoost ?? new LttBoostParams()).Clone(),
    };

    /// <summary>Kannab väärtused masinale (profiili võtmed ka <see cref="MachineConfig.Raw"/>-i, et toorvõtmed ja tüübitud väljad ei
    /// läheks lahku – sama reegel mis <c>CutTimeProfile</c>-il).</summary>
    public void ApplyTo(MachineConfig m)
    {
        m.LttGroup = LttGroup;
        m.LttPowerW = LttPowerW;
        m.LttGas = LttGas;
        m.LttLensInch = LttLensInch;
        m.LttEnabled = LttEnabled;
        m.LttCornerAccelMs2 = LttCornerAccelMs2;
        m.LttContourOverheadS = LttContourOverheadS;
        m.LttCornerModel = LttCornerModels.Normalize(LttCornerModel);
        m.LttCornerCycleS = LttCornerCycleS;
        m.LttLeadIn = LttLeadIn;
        m.LttOptionPcs = LttOptionPcs;
        m.ActivityFactorPct = ActivityFactorPct;
        m.LttTimeCorrectionPct = LttTimeCorrectionPct;
        m.TimeMultiplier = TimeMultiplier;
        m.GasHourlyRate = GasHourlyRate;
        m.ConsumablesHourlyRate = ConsumablesHourlyRate;
        m.LttModel = LttModels.Normalize(LttModel);
        m.LttClassMode = LttClassModes.Normalize(LttClassMode, LttModel);
        m.LttTableSource = LttTableSources.Normalize(LttTableSource);
        m.LttVariantRules = LttVariantRules.Where(r => r != null).Select(r => r.Clone()).ToList();
        m.LttBoost = LttBoost.Clone().Normalize();
        m.Raw ??= new Dictionary<string, object>();
        m.Raw["ltt_model"] = System.Text.Json.JsonSerializer.SerializeToElement(m.LttModel);
        m.Raw["ltt_class_mode"] = System.Text.Json.JsonSerializer.SerializeToElement(m.LttClassMode);
        m.Raw["ltt_table_source"] = System.Text.Json.JsonSerializer.SerializeToElement(m.LttTableSource);
        m.Raw["ltt_boost"] = System.Text.Json.JsonSerializer.SerializeToElement(m.LttBoost.ToJson());
        m.Raw["ltt_variant_rules"] = System.Text.Json.JsonSerializer.SerializeToElement(LttVariantRule.ListToJson(m.LttVariantRules));
    }
}
