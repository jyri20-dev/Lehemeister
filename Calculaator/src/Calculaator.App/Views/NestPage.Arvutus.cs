using FinestSteelCalculator.App.Wpf.Common;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

using NestRunCause = FinestSteelCalculator.App.Wpf.Services.NestRunCause;
using NestRunStatus = FinestSteelCalculator.App.Wpf.Services.NestRunStatus;
using NestShortcut = FinestSteelCalculator.App.Wpf.Services.NestShortcut;
using NestStaleKind = FinestSteelCalculator.App.Wpf.Services.NestStaleKind;

namespace FinestSteelCalculator.App.Wpf.Views;

/// <summary>
/// Jüri 02.11 (nestingu töövoog; logi 02.11 read 655–813: ebaõnnestunud arvutuse järel sai uuesti arvutada ainult kogust 143 → 1 → 143
/// muutes ja lehe mõõdu muutmiseks vajutati Stopp):
/// <list type="bullet">
/// <item>lõuendi märk „Nesting ei ole ajakohane – põhjus” on klõpsatav: nupud „Arvuta uuesti” (F5, esimese nestingu režiim seadetest) ja
///   „Täpsem nesting” (Ctrl+F5 / Shift+F5, sama käsitleja mis paremal: <see cref="BtnPreciseNest_Click"/>);</item>
/// <item>kui viimane arvutus ei andnud paigutust või lõppes veaga, on samad nupud ka olekupaneelis (Tulemus) teate all;</item>
/// <item>Esc peatab arvutuse (sama mis „Katkesta” / „Kasuta parimat”), aga mitte tekstiväljal ega avatud menüüs – seal jääb Esc-i tavaline töö;</item>
/// <item>F5 püütakse alati kinni: muidu värskendaks MainWindow Frame lehte.</item>
/// </list>
/// Otsused ja tekstid on puhtad funktsioonid (<see cref="NestRunStatus"/>, tests/Workspace).
/// </summary>
public partial class NestPage
{
    /// <summary>Jooksva arvutuse ebaõnnestumise liik (BuildNestAsync seab; null = paigutus tuli või põhjus selgub olekust).</summary>
    private NestStaleKind? _runFailure;
    /// <summary>Viimase lõppenud arvutuse ebaõnnestumise liik (lõuendi märgi põhjus); null = ei ebaõnnestunud või sisend muutus pärast seda.</summary>
    private NestStaleKind? _lastRunFailure;
    /// <summary>Viimane arvutus ei andnud paigutust või lõppes veaga (ka osaline paigutus): olekupaneelis „Arvuta uuesti”.</summary>
    private bool _lastRunError;

    /// <summary>Ridu on ja ekraanil olev nesting ei ole arvutatud praeguse sisendiga (märgi tekst ja nupud, kui arvutus ei käi ega oota).</summary>
    private bool NestStaleIdle => SharedState.CalcRows.Count > 0 && _builtGeneration != _inputGeneration;

    /// <summary>Sisend muutus või uus projekt: viimase arvutuse viga ei ole enam märgi põhjus.</summary>
    private void ForgetLastRunFailure()
    {
        _lastRunFailure = null;
        _lastRunError = false;
    }

    /// <summary>Arvutuse lõpus (RunNestForCurrentInputAsync): automaatne uus arvutus (sisend muutus) ei ole viga; muidu jääb meelde, kas
    /// paigutust ei tulnud (ajalimiit, Stopp) või oli viga (ka eelkontroll, nt paksus teadmata – olek Error ilma paigutuseta).
    /// <paramref name="inputChangedSince"/>: sisend muutus arvutuse ajal – märgi põhjus on „andmed muutusid”, mitte selle (vana) arvutuse tulemus.</summary>
    private void RememberRunFailure(bool inputChangedSince)
    {
        if (inputChangedSince || NestRunStatus.CauseOf(_stopPressed, _inputChangedStop) == NestRunCause.InputChanged)
        {
            ForgetLastRunFailure();
            return;
        }
        _lastRunFailure = _runFailure ?? (!_runProducedLayout && _statusKind == StatusKind.Error ? NestStaleKind.Error : null);
        _lastRunError = _lastRunFailure != null || _statusKind == StatusKind.Error;
    }

    /// <summary>„Arvuta uuesti” / „Täpsem nesting” märgil (nesting ei ole ajakohane) ja olekupaneelis (viimane arvutus ebaõnnestus) –
    /// ainult siis, kui arvutus ei käi ega oota taimerit.</summary>
    private void UpdateRecalcActions()
    {
        bool idle = !_isBusy && _autoTimer?.IsEnabled != true && !_autoPending && SharedState.CalcRows.Count > 0;
        if (AutoNestBadgeActions != null) AutoNestBadgeActions.Visibility = idle && NestStaleIdle ? Visibility.Visible : Visibility.Collapsed;
        if (StatusRecalcActions != null) StatusRecalcActions.Visibility = idle && _lastRunError ? Visibility.Visible : Visibility.Collapsed;
    }

    private void BtnRecalcNow_Click(object sender, RoutedEventArgs e) => RecalculateNow(precise: false);

    /// <summary>Arvutab kohe praeguse sisendiga: <paramref name="precise"/> = false – esimese nestingu režiim seadetest (vaikimisi kiire),
    /// true – „Täpsem nesting” (täis otsing). Arvutuse ajal ei tee midagi (muudatus käivitab ise uue arvutuse).</summary>
    private async void RecalculateNow(bool precise)
    {
        if (_isBusy || SharedState.CalcRows.Count == 0) return;
        try { await RunNestForCurrentInputAsync(automatic: false, precise: precise); }
        catch (Exception ex) { AppLogger.LogException("Nesting", ex, precise ? "Precise nesting failed" : "Recalculate failed"); }
    }

    /// <summary>Kas klaviatuur on avatud menüüs, rippmenüüs või „Nestingu loogika” hüpikaknas (seal sulgeb Esc selle, mitte arvutust).</summary>
    private bool MenuOrDropDownOpen()
        => NestLogicPopup?.IsOpen == true
           || Keyboard.FocusedElement is MenuItem or System.Windows.Controls.ContextMenu or ComboBoxItem
           || Keyboard.FocusedElement is ComboBox { IsDropDownOpen: true };

    /// <summary>Page_PreviewKeyDown: F5 / Ctrl+F5 / Shift+F5 / Esc. True = klahv käsitleti (e.Handled).</summary>
    private bool HandleNestShortcut(KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is not (Key.F5 or Key.Escape)) return false;
        var modifiers = Keyboard.Modifiers;
        bool typing = InputKeys.IsTypingText(e.OriginalSource) || InputKeys.IsTypingText(Keyboard.FocusedElement);
        var shortcut = NestRunStatus.ShortcutFor(key == Key.F5, key == Key.Escape, modifiers.HasFlag(ModifierKeys.Control),
            modifiers.HasFlag(ModifierKeys.Shift), modifiers.HasFlag(ModifierKeys.Alt), _isBusy, typing, MenuOrDropDownOpen());
        if (shortcut == NestShortcut.None) return false;
        ExecuteNestShortcut(shortcut);
        e.Handled = true;
        return true;
    }

    /// <summary>Kiirklahvi toiming (ka Ui.Smoke kutsub otse).</summary>
    private void ExecuteNestShortcut(NestShortcut shortcut)
    {
        switch (shortcut)
        {
            case NestShortcut.Recalculate: RecalculateNow(precise: false); break;
            case NestShortcut.Precise: RecalculateNow(precise: true); break;
            case NestShortcut.Stop: RequestUserStop(); break;
        }
    }
}
