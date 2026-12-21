using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Persistence;
using System.Windows;
using System.Windows.Controls;

namespace FinestSteelCalculator.App.Wpf.Views;

/// <summary>
/// Jüri 02.11: „Esimene nesting peaks tulema juba 5–10 sekundiga … kui nesting tehtud, saaks parempoolsest menüüst valida „Täpsem nesting”.”
/// <list type="bullet">
/// <item>Esimene nesting (nupp, automaatne nesting, partiid) on vaikimisi kiire (<see cref="NestRequest.Quick"/>, ~10 s); Reeglid → Täpsem →
///   „Esimene nesting: Täpne” teeb alati täis otsingu (seadetes <c>nest_first_mode</c>).</item>
/// <item>„Täpsem nesting” (paremal, „Nestingu loogika” all, nähtav, kui paigutus on olemas) = senine täis otsing kasutaja pööramise, reeglite
///   ja „Arvutusajaga”. Praegune paigutus jääb jooksu ajaks ekraanile (BuildNestAsync: <c>_incumbentDuringRun</c>) ja asendub ainult siis,
///   kui uus on vähemalt sama hea (<c>LayoutRebuild.CanReplace</c>); „Peata” jätab parima.</item>
/// <item>„Arvuta valitud lehed uuesti” on samuti täis otsing (parema paigutuse katse).</item>
/// </list>
/// </summary>
public partial class NestPage
{
    /// <summary>Praegune jooks on „Täpsem nesting” (või valitud lehtede uus arvutus): täis otsing sõltumata esimese nestingu valikust.</summary>
    private bool _preciseRun;

    private bool _firstModeSync;

    /// <summary>Esimene nesting on kiire (seade <see cref="AppSettings.NestFirstMode"/>, vaikimisi kiire).</summary>
    private static bool FirstNestQuick => NestFirstModes.IsQuick(SharedState.Settings?.NestFirstMode);

    /// <summary>Kas see jooks on kiire nesting: ainult esimene nesting kiire seadega, mitte „Täpsem nesting” ega valitud lehtede uus arvutus.</summary>
    private bool QuickRun => !_preciseRun && _rebuildSelection == null && FirstNestQuick;

    /// <summary>Paremal „Nestingu loogika” all, lõuendi märgil ja olekupaneelis (Jüri 02.11 töövoog) ning Ctrl+F5 / Shift+F5. Töötab ka siis,
    /// kui kiire nesting paigutust ei andnud (ajalimiidi tekst soovitab „Täpsem nesting”) – vaja on ainult detaile.</summary>
    private void BtnPreciseNest_Click(object sender, RoutedEventArgs e) => RecalculateNow(precise: true);

    /// <summary>„Täpsem nesting” on nähtav, kui paigutus on olemas, ja klõpsatav, kui arvutus ei käi.</summary>
    private void UpdatePreciseNestButton()
    {
        if (BtnPreciseNest == null) return;
        BtnPreciseNest.Visibility = _sheets.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        BtnPreciseNest.IsEnabled = !_isBusy && _sheets.Count > 0;
    }

    /// <summary>Reeglite „Esimene nesting” näitab seadet (lehe loomisel ja seadete muutumisel).</summary>
    private void ShowFirstNestMode()
    {
        if (CbFirstNestMode == null) return;
        string tag = NestFirstModes.Normalize(SharedState.Settings?.NestFirstMode);
        _firstModeSync = true;
        try
        {
            foreach (var item in CbFirstNestMode.Items.OfType<ComboBoxItem>())
                if (item.Tag as string == tag) { CbFirstNestMode.SelectedItem = item; break; }
        }
        finally { _firstModeSync = false; }
    }

    private async void CbFirstNestMode_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // (Ainult kasutaja valik: InitializeComponent valib XAML-i vaikeväärtuse enne, kui leht seadet näitab.)
        if (_firstModeSync || !IsLoaded || SharedState.Settings == null || CbFirstNestMode?.SelectedItem is not ComboBoxItem { Tag: string tag }) return;
        string mode = NestFirstModes.Normalize(tag);
        if (SharedState.Settings.NestFirstMode == mode) return;
        SharedState.Settings.NestFirstMode = mode;
        // Seade jääb meelde (settings.json); salvestamise viga ei sega nestingut.
        try
        {
            if (ServiceLocator.TryGet<SettingsRepository>(out var repo) && repo != null)
                await repo.SaveSettingsAsync(SharedState.Settings);
        }
        catch (Exception ex) { AppLogger.LogException("Nesting", ex, "nest_first_mode salvestamine ebaõnnestus"); }
    }
}
