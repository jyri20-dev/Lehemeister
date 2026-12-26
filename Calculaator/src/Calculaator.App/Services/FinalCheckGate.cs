using System.Windows;
using FinestSteelCalculator.App.Wpf.Views;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;

namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>
/// Lõppkontrolli värav (2.7.16, D7, spetsifikatsiooni ptk 5.1 ja 5.4; w2-check-ui). <see cref="Ensure"/> koostab sisendi
/// (<see cref="InputBuilder"/> – Kalkulatsiooni lehe combod, registreerib <c>MainWindow.FinalCheck.cs</c>; puudumisel
/// <see cref="FinalCheckInputBuilder.SelectionFromSharedState"/>), hindab reeglid (<c>FinestSteelCalculator.Core.Services.FinalCheck</c>),
/// küsib poliitikalt (<see cref="FinalCheckPolicy.ShouldOpen"/>), avab vajadusel <see cref="FinalCheckWindow"/> ja salvestab kinnituse
/// <see cref="SharedState.FinalCheck"/>-i.
/// <list type="bullet">
/// <item>Ilma nähtava aknata (Ui.Smoke, testid: kutsuja aken puudub või pole laetud) tagastab <c>true</c> kohe ilma aknata, kui
///   <see cref="TestDecision"/> pole seatud (<see cref="LastEnsure"/> = null, midagi ei kinnitata). Leht annab omanikuks oma akna
///   (<c>Window.GetWindow</c>), peaakna käsitlejad peaakna.</item>
/// <item><see cref="TestDecision"/> (testid) asendab akna: <c>true</c> = „Kinnita” (vigade korral keeldutakse nagu aknas), <c>false</c> =
///   „Tagasi”, <c>null</c> = jätka ilma kinnituseta.</item>
/// <item><see cref="ConfirmedForCurrentInput"/> ütleb kutsujale, kas viimati kontrollitud sisend on kinnitatud sõrmejäljega – siis jäävad
///   vanad hüpikud (LTT katvus, blokeeritud impordiread, osaline nest) ära (ptk 5.1).</item>
/// </list>
/// Registreerimine: <c>FinalCheckHooks.Gate = t =&gt; Ensure(Application.Current.MainWindow, t)</c>, <c>ManualOpen = () =&gt; Ensure(…, Manual)</c>.
/// </summary>
public static class FinalCheckGate
{
    /// <summary>Sisendi koostaja (päästik, töö koguaeg) → sisend; null → <see cref="FinalCheckInputBuilder.SelectionFromSharedState"/>.</summary>
    public static Func<FinalCheckTrigger, JobTimeBreakdown?, FinalCheckInput>? InputBuilder { get; set; }

    /// <summary>Testiliides akna asemel: (sisend, leiud) → true = kinnita, false = tagasi, null = jätka kinnitamata.</summary>
    public static Func<FinalCheckInput, IReadOnlyList<FinalCheckIssue>, bool?>? TestDecision { get; set; }

    /// <summary>Viimase <see cref="Ensure"/> kokkuvõte; null = viimane kutse ei hinnanud sisendit (aknata režiim ilma testiotsuseta,
    /// sisendi koostamise viga) – siis on <see cref="ConfirmedForCurrentInput"/> false ja kutsujate vanad hüpikud jäävad alles.</summary>
    public static FinalCheckEnsureInfo? LastEnsure { get; private set; }

    /// <summary>2.7.33: kasutaja kinnitas praeguse sisendi lõppkontrolli aknas. Erineb <see cref="ConfirmedForCurrentInput"/>-ist seade
    /// „Ära küsi … kinnitust” korral: osalise nesti küsimus Monitori faili ees jääb siis alles (kogused läheksid muidu küsimata valesti).</summary>
    public static bool ConfirmedInWindow
        => LastEnsure is { } last && SharedState.FinalCheck is { } state && string.Equals(state.Fingerprint, last.Fingerprint, StringComparison.Ordinal);

    /// <summary>Viimati kontrollitud sisend on kinnitatud (sõrmejälg = <see cref="SharedState.FinalCheck"/> oma): aken kattis senised hüpikud.</summary>
    public static bool ConfirmedForCurrentInput
        => SharedState.Settings.SkipFinalCheckPrompt || ConfirmedInWindow;

    /// <summary>Kas jätkata (true) või läks kasutaja tagasi (false). Aken avaneb poliitika järgi; Manual alati.
    /// <paramref name="owner"/> = kutsuja enda aken: lehel <c>Window.GetWindow(this)</c> (null, kui leht pole aknas – Ui.Smoke,
    /// Nesting.Quality), peaakna käsitlejatel <c>Application.Current.MainWindow</c>. Peaakent lehe eest varuks ei võeta: testis võib
    /// peaaken olla avatud (Nesting.Quality), samal ajal kui leht ise on aknata – siis ei tohi modaalset akent avada.</summary>
    public static bool Ensure(Window? owner, FinalCheckTrigger trigger)
    {
        // 2.7.33: „Ära küsi … kinnitust” jätab ära kinnituse, mitte vead. Varem jäi siis kogu kontroll tegemata ja puuduv materjal või paksus,
        // kinnitamata ühik ja lahtine kontuur läksid küsimata Monitori faili (vigu vaigistada ei saa, FinalCheckPolicy.ShouldOpen).
        bool quiet = SharedState.Settings.SkipFinalCheckPrompt && trigger != FinalCheckTrigger.Manual;
        bool headless = owner is not { IsLoaded: true };
        if (headless && TestDecision == null) { LastEnsure = null; return true; }

        FinalCheckInput input;
        IReadOnlyList<FinalCheckIssue> issues;
        JobTimeBreakdown? job;
        try
        {
            job = JobTimeService.Current();
            input = InputBuilder != null ? InputBuilder(trigger, job)
                : FinalCheckInputBuilder.Build(trigger, FinalCheckInputBuilder.SelectionFromSharedState(), job);
            issues = FinestSteelCalculator.Core.Services.FinalCheck.Evaluate(input);
        }
        catch (Exception ex)
        {
            // Kontroll ei tohi tööd blokeerida oma vea tõttu: logi ja lase edasi. Praegust sisendit ei hinnatud, seega eelmine
            // kinnitus ei kehti (ConfirmedForCurrentInput = false → kutsuja vanad küsimused jäävad alles).
            AppLogger.LogException("FinalCheck", ex, $"Lõppkontrolli sisendi koostamine ({trigger})");
            LastEnsure = null;
            if (!headless)
                MessageBox.Show(owner!, "Kalkulatsiooni kontroll ebaõnnestus. Jätkamine on peatatud. Vaata programmi logi.", "Kontrolli viga", MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }

        var mode = FinalCheckInputBuilder.ModeFor(input.MachineId);
        var state = SharedState.FinalCheck;
        string fingerprint = FinestSteelCalculator.Core.Services.FinalCheck.Fingerprint(input);
        bool open = quiet ? FinalCheckPolicy.HasErrors(issues) : FinalCheckPolicy.ShouldOpen(mode, input, issues, state);
        if (quiet && !open && issues.Any(i => i.Level == FinalCheckLevel.Warning))
            AppLogger.Log("FinalCheck", $"Lõppkontroll küsimata ({trigger}): hoiatused {string.Join(", ", issues.Where(i => i.Level == FinalCheckLevel.Warning).Select(i => i.Code))}");
        if (!open)
        {
            LastEnsure = new FinalCheckEnsureInfo(trigger, fingerprint, Opened: false, Continued: true, Confirmed: false);
            return true;
        }

        if (TestDecision != null)
        {
            bool? decision = TestDecision(input, issues);
            if (decision == null)
            {
                LastEnsure = new FinalCheckEnsureInfo(trigger, fingerprint, Opened: true, Continued: true, Confirmed: false);
                return true;
            }
            if (decision == false || FinalCheckPolicy.HasErrors(issues))
            {
                LastEnsure = new FinalCheckEnsureInfo(trigger, fingerprint, Opened: true, Continued: false, Confirmed: false);
                return false;
            }
            SharedState.FinalCheck = FinalCheckPolicy.Confirm(input, issues, suppressUntilChange: false, DateTime.Now);
            LastEnsure = new FinalCheckEnsureInfo(trigger, fingerprint, Opened: true, Continued: true, Confirmed: true);
            return true;
        }

        if (headless) { LastEnsure = null; return true; }

        var content = FinalCheckContent.Create(input, issues, state, mode, job, SharedState.ProjectCutTimeChange);
        var window = new FinalCheckWindow { Owner = owner };
        window.SetContent(content);
        AppLogger.Log("FinalCheck", $"Lõppkontroll avatud ({trigger}, režiim {FinalCheckModes.ToKey(mode)}, sõrmejälg {fingerprint}): "
            + (issues.Count == 0 ? "leide pole" : string.Join(", ", issues.Select(i => $"{i.Code}:{i.Level}"))));
        window.ShowDialog();
        if (window.Decision is not { } result)
        {
            AppLogger.Log("FinalCheck", $"Lõppkontroll: tagasi ({trigger})");
            LastEnsure = new FinalCheckEnsureInfo(trigger, fingerprint, Opened: true, Continued: false, Confirmed: false);
            return false;
        }
        SharedState.FinalCheck = FinalCheckPolicy.Confirm(input, issues, result.SuppressUntilChange, DateTime.Now);
        if (!string.IsNullOrWhiteSpace(result.OverrideReason))
        {
            var blocked = input.Rows.Where(r => r.ImportBlocked).Select(r => string.IsNullOrWhiteSpace(r.Name) ? r.RowId : r.Name).ToList();
            AppLogger.Log("FinalCheck", $"H9 blokeeriv impordiviga kirjutati üle põhjendusega „{result.OverrideReason.Trim()}” ({trigger}; "
                + $"{blocked.Count} rida: {string.Join(", ", blocked.Take(10))}{(blocked.Count > 10 ? " …" : string.Empty)})");
        }
        AppLogger.Log("FinalCheck", $"Lõppkontroll kinnitatud ({trigger}, sõrmejälg {fingerprint}"
            + (result.AcknowledgedCodes.Count > 0 ? $", kontrollitud hoiatused {string.Join(", ", result.AcknowledgedCodes)}" : string.Empty)
            + (result.SuppressUntilChange ? ", ei näidata kuni materjal, paksus või masin muutub" : string.Empty) + ")");
        LastEnsure = new FinalCheckEnsureInfo(trigger, fingerprint, Opened: true, Continued: true, Confirmed: true);
        return true;
    }
}

/// <summary>Viimase värava kutse kokkuvõte: päästik, sisendi sõrmejälg, kas aken (või testiotsus) avanes, kas jätkati, kas kinnitati.</summary>
public sealed record FinalCheckEnsureInfo(FinalCheckTrigger Trigger, string Fingerprint, bool Opened, bool Continued, bool Confirmed);
