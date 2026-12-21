using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.Core.Services;

/// <summary>
/// Lõppkontrolli akna avamise ja kinnitamise poliitika (2.7.16, ptk 5.4). Puhas funktsioon: otsus sõltub ainult režiimist,
/// sisendist (päästik, sõrmejälg, vaigistuse võti, nesti lehed), leidudest ja salvestatud olekust.
/// <para>
/// <see cref="ShouldOpen"/> otsustab järjekorras:
/// <list type="number">
/// <item><see cref="FinalCheckTrigger.Manual"/> → alati avaneb;</item>
/// <item>leidude hulgas on viga → avaneb (vigu vaigistada ei saa);</item>
/// <item>väljundpäästik (<see cref="IsOutputTrigger"/>) – režiimist sõltumata, <b>ka <see cref="FinalCheckMode.Always"/>
///   korral</b>: oleku puudumisel avaneb; vaigistus (sama masin|materjal|paksus) → ei avane; muidu avaneb ainult siis, kui
///   sõrmejälg muutus või nesti lehtede arv erineb kinnitamise hetkest. Alus: spetsifikatsiooni ptk 5.1 tabel (väljundid
///   „ainult kui sõrmejälg muutus pärast kinnitust, on vigu või nest muutus”, teised päästikud „režiimi järgi”) ja ptk 5.4
///   („Väljundpäästikud … avanevad ainult muutuse, vea või nesti muutuse korral”); <c>always</c> kehtib Arvuta / → Nesting /
///   Arvuta nesting päästikutel;</item>
/// <item><see cref="FinalCheckMode.Always"/> → avaneb;</item>
/// <item><see cref="FinalCheckMode.WarningsOnly"/> → vaigistus → ei avane; muidu avaneb, kui on hoiatusi, mille koodi pole
///   kinnitatud (oleku puudumisel on kõik hoiatused kinnitamata; ainult Info → ei avane);</item>
/// <item>oleku puudumisel avaneb; vaigistus → ei avane;</item>
/// <item><see cref="FinalCheckMode.OnChange"/> → avaneb, kui sõrmejälg ≠ kinnitatud sõrmejälg.</item>
/// </list>
/// </para>
/// </summary>
public static class FinalCheckPolicy
{
    /// <summary>Väljundpäästikud: XLSX (Monitor), Kalkulatsiooni Excel (Monitori leht „Table p. 1”), PDF, DXF, XML, pakkumise salvestus.</summary>
    public static bool IsOutputTrigger(FinalCheckTrigger trigger) => trigger is FinalCheckTrigger.ExportXlsx or FinalCheckTrigger.ExportExcel
        or FinalCheckTrigger.ExportPdf or FinalCheckTrigger.ExportDxf or FinalCheckTrigger.ExportXml or FinalCheckTrigger.QuoteSave;

    /// <summary>Kas leidude hulgas on viga (blokeerib kinnituse).</summary>
    public static bool HasErrors(IReadOnlyList<FinalCheckIssue>? issues)
        => issues != null && issues.Any(i => i != null && i.Level == FinalCheckLevel.Error);

    /// <summary>Kas kasutaja vaigistas akna („Ära näita … kuni materjal, paksus või masin muutub”) ja võti on sama.</summary>
    public static bool IsSuppressed(FinalCheckInput input, FinalCheckState? state)
    {
        ArgumentNullException.ThrowIfNull(input);
        return state is { SuppressUntilChange: true }
            && string.Equals(state.SuppressKey ?? "", FinalCheck.SuppressKey(input), StringComparison.Ordinal);
    }

    /// <summary>Kas lõppkontrolli aken tuleb avada (järjekord vt klassi kirjeldust).</summary>
    public static bool ShouldOpen(FinalCheckMode mode, FinalCheckInput input, IReadOnlyList<FinalCheckIssue> issues, FinalCheckState? state)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.Trigger == FinalCheckTrigger.Manual) return true;
        if (HasErrors(issues)) return true;

        if (IsOutputTrigger(input.Trigger))
        {
            if (state == null) return true;
            if (IsSuppressed(input, state)) return false;
            if (!string.Equals(state.Fingerprint ?? "", FinalCheck.Fingerprint(input), StringComparison.Ordinal)) return true;
            return (input.Nest?.PhysicalSheets ?? -1) != state.NestSheetsAtConfirm;
        }

        switch (mode)
        {
            case FinalCheckMode.Always:
                return true;
            case FinalCheckMode.WarningsOnly:
                if (IsSuppressed(input, state)) return false;
                var acknowledged = state?.AcknowledgedWarnings ?? new List<string>();
                return (issues ?? Array.Empty<FinalCheckIssue>())
                    .Any(i => i != null && i.Level == FinalCheckLevel.Warning && !acknowledged.Contains(i.Code, StringComparer.OrdinalIgnoreCase));
            default:
                if (state == null) return true;
                if (IsSuppressed(input, state)) return false;
                return !string.Equals(state.Fingerprint ?? "", FinalCheck.Fingerprint(input), StringComparison.Ordinal);
        }
    }

    /// <summary>„Kinnita” on lubatud: vigu pole ja kõigi hoiatuste koodid on kinnitatud (linnuke „Olen kontrollinud”).</summary>
    public static bool CanConfirm(IReadOnlyList<FinalCheckIssue> issues, IReadOnlyCollection<string> acknowledgedWarningCodes)
    {
        var list = (issues ?? Array.Empty<FinalCheckIssue>()).Where(i => i != null).ToList();
        if (list.Any(i => i.Level == FinalCheckLevel.Error)) return false;
        var acknowledged = new HashSet<string>(acknowledgedWarningCodes ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
        return list.Where(i => i.Level == FinalCheckLevel.Warning).All(i => acknowledged.Contains(i.Code));
    }

    /// <summary>
    /// Kinnituse järgne uus olek: sõrmejälg, aeg, kinnitatud hoiatuste koodid (sorteeritud, kordusteta), vaigistus ja selle võti,
    /// nesti lehtede arv (-1 = nestimata). Vigu ei kontrollita – see on <see cref="CanConfirm"/> ülesanne (H9 põhjendusega
    /// ülekirjutus kinnitab ka vea korral, aga viga avab akna edaspidi uuesti).
    /// </summary>
    public static FinalCheckState Confirm(FinalCheckInput input, IReadOnlyList<FinalCheckIssue> issues, bool suppressUntilChange, DateTime now)
    {
        ArgumentNullException.ThrowIfNull(input);
        return new FinalCheckState
        {
            Fingerprint = FinalCheck.Fingerprint(input),
            ConfirmedAt = now,
            AcknowledgedWarnings = (issues ?? Array.Empty<FinalCheckIssue>())
                .Where(i => i != null && i.Level == FinalCheckLevel.Warning)
                .Select(i => i.Code)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(c => FinalCheck.CodeRank(c))
                .ThenBy(c => c, StringComparer.Ordinal)
                .ToList(),
            SuppressUntilChange = suppressUntilChange,
            SuppressKey = FinalCheck.SuppressKey(input),
            NestSheetsAtConfirm = input.Nest?.PhysicalSheets ?? -1,
        };
    }
}
