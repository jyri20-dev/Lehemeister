using System.Windows;
using System.Windows.Media;

namespace FinestSteelCalculator.App.Wpf.Views;

/// <summary>
/// NestPage — helper meetodid:
///   • DeleteSelectedPart  (kutsutakse Del/Back klahvilt OnKeyDown-s; 27.10 disain: nupp „Eemalda” asendus lõuendi parema menüüga)
/// </summary>
public partial class NestPage
{
    // ─── Valitud detaili kustutamine ────────────────────────────────────

    /// <summary>
    /// Eemaldab hetkel valitud detaili aktiivselt lehelt.
    /// Tagastab true kui kustutamine õnnestus.
    /// </summary>
    private bool DeleteSelectedPart()
    {
        if (_isBusy) return false;
        if (_selected == null)
            return false;

        if (_currentSheetIdx < 0 || _currentSheetIdx >= _sheets.Count)
            return false;

        RemovePartFromSheet(_selected);
        return true;
    }
}
