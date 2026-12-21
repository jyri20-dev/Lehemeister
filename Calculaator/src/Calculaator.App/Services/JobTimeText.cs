using System.Globalization;
using System.Text.RegularExpressions;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;

namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>
/// Töö koguaja tekstid kuvamiskohtadele (2.7.16 spetsifikatsioon ptk 3, w2-total-ui): Jüri valemi liikmed tema järjekorras ja
/// siltidega (masina lõikeaeg → lehe otsimine ja ettevalmistus → lehe peale panemine → lehe mahavõtt → restvõre → laua ja lehe
/// koristamine → detailide käsitsemine sh abivahend), vihjetekst kaartidele ja statistikale, hinnangu märge ning arvude vorming
/// „12,3 min” lokaadist sõltumata. Legacy-režiimis (masina plokk <c>mode: legacy</c>) ja 2.7.15 fassaadis (<c>human_factor.json</c>
/// laadimata) jäävad tegevusread nii, nagu <see cref="JobTime"/> need annab (kaks 2.7.15 rida). Ainult tekst, olekut ei muuda.
/// </summary>
public static class JobTimeText
{
    /// <summary>Jüri valemi liige: silt, minutid, ühikud ja märkus (nt <c>pick_on_pallet</c> vihje lehe mahavõtul).</summary>
    public sealed record Group(string Key, string Label, double Minutes, double Units, string UnitLabel, string Note);

    public const string MachineKey = "machine";
    public const string SheetLoadingKey = "sheet_loading";
    public const string SheetLoadKey = HumanFactorActivities.SheetLoadKey;
    public const string SheetUnloadKey = HumanFactorActivities.SheetUnloadKey;
    public const string SkeletonKey = HumanFactorActivities.SkeletonRemoveKey;
    public const string TableCleanKey = HumanFactorActivities.TableCleanKey;
    public const string PartsKey = "parts";

    /// <summary>Kaalupõhine kuvamine (uued read ja Jüri jaotus): <c>human_factor.json</c> on laetud, masin ei ole legacy-režiimis ja tal on
    /// failis plokk (<see cref="HumanFactorConfig.BlockFor"/>). Plokita masin (failile tundmatu, nt testimasin või käsitsi lisatud id)
    /// kuvatakse 2.7.15 kujul (masina <c>handling_*</c>), nagu ka <c>cfg == null</c>; <see cref="JobTime"/> ise arvutaks talle globaalsete
    /// vaikeväärtustega (aruande kõrvalekalle 2). Põhjus on kontrollitud: Ui.Smoke jaotis „human factor (inimfaktor)” (Program.cs,
    /// mitte selle rühma fail) jookseb ConfigData <c>human_factor.json</c>-iga, mille varasemate jaotiste <c>MainWindow</c>
    /// (<c>LoadSharedConfigAsync</c>) laadis, ja ootab plokita masinal <c>plain</c> statistikas „—” ja PDF-is inimfaktori rea puudumist –
    /// ilma selle reeglita kukuvad need kaks kontrolli läbi. Ühtlustamine JobTime'iga on integraatori/spetsifikatsiooni omaniku otsus.</summary>
    public static bool IsWeighted(HumanFactorConfig? cfg, MachineConfig? machine)
        => cfg != null && machine != null && !cfg.IsLegacyFor(machine) && cfg.BlockFor(machine.Id) != null;

    /// <summary>JobTime'i inimfaktor on masina oma (kaalupõhine plokiga või legacy-režiim): koguaeg = masinaaeg + inimfaktor. Muidu
    /// (seadistus laadimata või plokita masin) on koguaeg = masinaaeg (2.7.15).</summary>
    public static bool HasHumanFactor(HumanFactorConfig? cfg, MachineConfig? machine)
        => cfg != null && machine != null && (cfg.IsLegacyFor(machine) || cfg.BlockFor(machine.Id) != null);

    /// <summary>Miks kuvatakse 2.7.15 kujul: seadistus laadimata, plokita masin või legacy-režiim; kaalupõhisel tühi.</summary>
    public static string NotWeightedNote(HumanFactorConfig? cfg, MachineConfig? machine, bool english = false)
    {
        if (cfg == null) return NotLoadedNote(english);
        if (machine == null) return string.Empty;
        if (cfg.IsLegacyFor(machine))
            return english ? "machine in the 2.7.15 (legacy) human factor mode: machine handling times" : "masin 2.7.15 (legacy) inimfaktori režiimis: masina käsitsemisajad";
        if (cfg.BlockFor(machine.Id) == null)
            return english ? $"machine „{machine.Name}” has no block in human_factor.json: 2.7.15 model, machine handling times"
                : $"masinal „{machine.Name}” pole human_factor.json-is plokki: 2.7.15 mudel, masina käsitsemisajad";
        return string.Empty;
    }

    /// <summary>Jüri silt liikme võtme järgi (ptk 3 tabel).</summary>
    public static string GroupLabel(string key, bool english = false) => key switch
    {
        MachineKey => english ? "Machine cutting time" : "Masina lõikeaeg",
        SheetLoadingKey => english ? "Sheet search and preparation" : "Lehe otsimine ja ettevalmistus",
        SheetLoadKey => english ? "Sheet loading" : "Lehe peale panemine",
        SheetUnloadKey => english ? "Sheet unloading" : "Lehe mahavõtt",
        SkeletonKey => english ? "Skeleton removal" : "Restvõre eemaldamine",
        TableCleanKey => english ? "Table and sheet cleaning" : "Laua ja lehe koristamine",
        PartsKey => english ? "Part handling (incl. lifting aid)" : "Detailide käsitsemine (sh abivahend)",
        _ => key,
    };

    /// <summary>Liikmed Jüri järjekorras: masina lõikeaeg (4 masina rida kokku) ja inimtegevused rühmitatult. Kaalupõhises režiimis
    /// 7 rida; legacy/fassaadi režiimis masina lõikeaeg + JobTime'i tegevusread muutmata siltidega.</summary>
    public static IReadOnlyList<Group> Groups(JobTimeBreakdown b, bool english = false)
    {
        var result = new List<Group>
        {
            new(MachineKey, GroupLabel(MachineKey, english), b.MachineMin, b.LineUnits(JobTime.CutKey), english ? "pcs" : "tk", string.Empty),
        };
        if (b.Mode != HumanFactorConfig.ModeWeighted)
        {
            foreach (var a in b.HumanActivities)
                result.Add(new Group(a.Key, HumanFactorModel.ActivityLabel(a.Key, english), a.Minutes, a.Units, Unit(a.UnitLabel, english), NoteText(a.Note, english)));
            return result;
        }
        HumanActivityLine? Line(string key) => b.HumanActivities.FirstOrDefault(a => a.Key == key);
        double Min(params string[] keys) => keys.Sum(k => Line(k)?.Minutes ?? 0.0);
        string Notes(params string[] keys) => string.Join("; ", keys.Select(k => NoteText(Line(k)?.Note, english)).Where(n => n.Length > 0).Distinct());
        var load = Line(SheetLoadKey);
        var unload = Line(SheetUnloadKey);
        var skeleton = Line(SkeletonKey);
        var clean = Line(TableCleanKey);
        var handling = Line(HumanFactorActivities.PartHandlingKey);
        // Ühik sama mis JobTime'i leheridadel („leht”), et tabelis ja vihjes ei oleks „4 lehte” kõrvuti „4 leht”-iga.
        result.Add(new Group(SheetLoadingKey, GroupLabel(SheetLoadingKey, english), Min(HumanFactorActivities.SheetSearchKey, HumanFactorActivities.SheetPrepareKey),
            b.SheetsCount, Unit("leht", english), Notes(HumanFactorActivities.SheetSearchKey, HumanFactorActivities.SheetPrepareKey)));
        result.Add(new Group(SheetLoadKey, GroupLabel(SheetLoadKey, english), load?.Minutes ?? 0, load?.Units ?? 0, Unit(load?.UnitLabel, english), NoteText(load?.Note, english)));
        result.Add(new Group(SheetUnloadKey, GroupLabel(SheetUnloadKey, english), unload?.Minutes ?? 0, unload?.Units ?? 0, Unit(unload?.UnitLabel, english), NoteText(unload?.Note, english)));
        result.Add(new Group(SkeletonKey, GroupLabel(SkeletonKey, english), skeleton?.Minutes ?? 0, skeleton?.Units ?? 0, Unit(skeleton?.UnitLabel, english), NoteText(skeleton?.Note, english)));
        result.Add(new Group(TableCleanKey, GroupLabel(TableCleanKey, english), clean?.Minutes ?? 0, clean?.Units ?? 0, Unit(clean?.UnitLabel, english), NoteText(clean?.Note, english)));
        result.Add(new Group(PartsKey, GroupLabel(PartsKey, english),
            Min(HumanFactorActivities.PartHandlingKey, HumanFactorActivities.MicrojointBreakKey, HumanFactorActivities.LiftSetupKey, HumanFactorActivities.PartSortKey),
            handling?.Units ?? 0, Unit(handling?.UnitLabel, english),
            Notes(HumanFactorActivities.PartHandlingKey, HumanFactorActivities.MicrojointBreakKey, HumanFactorActivities.LiftSetupKey)));
        return result;
    }

    /// <summary>Vihje: Jüri liikmed järjekorras, masina lõikeaja all 4 masina rida, siis inimfaktor, koguaeg ja läbilaskeaeg,
    /// hinnangu ja kinnituse märked. Iga rida „Silt: N min (ühikud) – märkus”.</summary>
    public static string Hint(JobTimeBreakdown b, bool english = false)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var g in Groups(b, english))
        {
            sb.Append(g.Label).Append(": ").Append(Min(g.Minutes, english));
            if (g.Key != MachineKey && g.Units > 0) sb.Append(" (").Append(Num(g.Units)).Append(' ').Append(g.UnitLabel).Append(')');
            if (!string.IsNullOrWhiteSpace(g.Note)) sb.Append(" – ").Append(g.Note);
            sb.AppendLine();
            if (g.Key == MachineKey)
                foreach (var l in b.MachineLines)
                {
                    sb.Append("    ").Append(JobTime.MachineLineLabel(l.Key, english)).Append(": ").Append(Min(l.Minutes, english));
                    if (l.Units > 0) sb.Append(" (").Append(Num(l.Units)).Append(' ').Append(Unit(l.UnitLabel, english)).Append(')');
                    string note = NoteText(l.Note, english);
                    if (note.Length > 0) sb.Append(" – ").Append(note);
                    sb.AppendLine();
                }
        }
        sb.Append(english ? "Human factor: " : "Inimfaktor: ").Append(Min(b.HumanMin, english))
          .Append(english ? " · person minutes " : " · inimminutid ").Append(Min(b.PersonMin, english));
        if (b.BlockingMin > 0) sb.Append(english ? " · blocks the machine " : " · blokeerib masinat ").Append(Min(b.BlockingMin, english));
        sb.AppendLine();
        sb.Append(english ? "Total time: " : "Koguaeg: ").Append(Min(b.TotalMin, english))
          .Append(english ? " · throughput time " : " · läbilaskeaeg ").Append(Min(b.ThroughputMin, english)).AppendLine();
        string estimate = EstimateNote(b, english);
        if (estimate.Length > 0) sb.AppendLine(estimate);
        if (b.ConfigLoaded && !b.Confirmed && b.Mode == HumanFactorConfig.ModeWeighted) sb.AppendLine(UnconfirmedNote(english));
        if (!b.ConfigLoaded) sb.AppendLine(NotLoadedNote(english));
        return sb.ToString().TrimEnd();
    }

    /// <summary>„≈ hinnang, nestimata (3000×1500)” lehtede hinnangu korral (ilma nestita), muidu tühi.</summary>
    public static string EstimateNote(JobTimeBreakdown b, bool english = false)
        => b.SheetsEstimated
            ? (english ? "≈ estimate, not nested" : "≈ hinnang, nestimata") + (string.IsNullOrWhiteSpace(b.SheetFormatText) ? "" : $" ({b.SheetFormatText})")
              + (b.SheetsCount > 0 ? $", {Num(b.SheetsCount)} " + (english ? "sheets" : "lehte") : "")
            : string.Empty;

    /// <summary>Kinnitamata ajad (<c>updated_by</c> tühi): „hinnang, kinnitamata”.</summary>
    public static string UnconfirmedNote(bool english = false) => english ? "estimate, unconfirmed" : "hinnang, kinnitamata";

    /// <summary><c>human_factor.json</c> laadimata: 2.7.15 (masina handling_*).</summary>
    public static string NotLoadedNote(bool english = false)
        => english ? "human factor not loaded (human_factor.json): 2.7.15 model, machine handling times" : "inimfaktor laadimata (human_factor.json): 2.7.15 mudel, masina käsitsemisajad";

    /// <summary>„12,3 min” (üks koht pärast koma, koma kümnendmärgina lokaadist sõltumata).</summary>
    public static string Min(double minutes, bool english = false) => Num1(minutes) + " min";

    /// <summary>„12,3”.</summary>
    public static string Num1(double value) => value.ToString("0.0", CultureInfo.InvariantCulture).Replace('.', ',');

    /// <summary>„3,32” / „4” (kuni kolm kohta).</summary>
    public static string Num(double value) => value.ToString("0.###", CultureInfo.InvariantCulture).Replace('.', ',');

    /// <summary>Rea märkus kuvamiskeeles. <see cref="JobTime"/> ja <see cref="HumanFactorModel"/> (Core) annavad märkused ainult eesti
    /// keeles; inglise keeles tõlgitakse siin nende kindlad kujud („28 s lehe kohta”, „detail klassis P4 (tõsteabivahend)”, laadimise ja
    /// paletivahetaja märked). Tundmatu kuju jääb muutmata; null/tühi → tühi.</summary>
    public static string NoteText(string? note, bool english)
    {
        if (string.IsNullOrWhiteSpace(note)) return string.Empty;
        if (!english) return note;
        switch (note)
        {
            case HumanFactorModel.NotePickOnPallet: return "picked from the pallet: time under Part handling and Skeleton removal";
            case HumanFactorModel.NoteAutoLoader: return "automatic loading, time in the machine time";
            case HumanFactorModel.NoteDisabled: return "off";
            case "human_factor.json laadimata (2.7.15)": return "human_factor.json not loaded (2.7.15)";
            case "paletivahetaja teadmata: käsitsi laadimine": return "pallet changer unknown: manual loading";
            case "paletivahetajat pole: käsitsi laadimine": return "no pallet changer: manual loading";
            case "legacy: paletivahetus on 2.7.15 inimfaktoris (pallet_change_min), topelt ei arvestata":
                return "legacy: the pallet change is in the 2.7.15 human factor (pallet_change_min), not counted twice";
        }
        var m = Regex.Match(note, @"^(?<n>[\d,]+) s lehe kohta$");
        if (m.Success) return $"{m.Groups["n"].Value} s per sheet";
        m = Regex.Match(note, @"^(?<n>[\d,]+) s tüki kohta$");
        if (m.Success) return $"{m.Groups["n"].Value} s per piece";
        m = Regex.Match(note, @"^(?<n>[\d,]+) min detailitüübi kohta$");
        if (m.Success) return $"{m.Groups["n"].Value} min per part type";
        m = Regex.Match(note, @"^detail klassis (?<c>\S+) \(tõsteabivahend\)$");
        if (m.Success) return $"part in class {m.Groups["c"].Value} (lifting aid)";
        return note;
    }

    /// <summary>Ühiku silt inglise keeles (JobTime annab ainult eestikeelse): tk → pcs, leht → sheets, …</summary>
    public static string UnitLabel(string? unitLabel, bool english) => Unit(unitLabel, english);

    private static string Unit(string? unitLabel, bool english) => unitLabel switch
    {
        null or "" => string.Empty,
        "tk" => english ? "pcs" : "tk",
        "leht" => english ? "sheets" : "leht",
        "detail" => english ? "parts" : "detail",
        "lehetüüp" => english ? "sheet types" : "lehetüüp",
        "detailitüüp" => english ? "part types" : "detailitüüp",
        "detailitüüp lehel" => english ? "part types per sheet" : "detailitüüp lehel",
        "töö" => english ? "job" : "töö",
        _ => unitLabel,
    };

    private static double LineUnits(this JobTimeBreakdown b, string key) => b.MachineLines.FirstOrDefault(l => l.Key == key)?.Units ?? 0.0;
}
