using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.Core.Services;

/// <summary>
/// Lõppkontrolli staatiline värav (2.7.16, ptk 5.4). Core ei tea aknast midagi: rakendus (w2-check-ui, MainWindow.FinalCheck.cs)
/// registreerib <see cref="Gate"/> ja <see cref="ManualOpen"/>. Nii saavad teised osad (nt pakkumise salvestus, w2-total-ui)
/// kutsuda väravat ilma kompileerimissõltuvuseta aknast. Registreerimata värav laseb alati edasi (testid, Ui.Smoke, server).
/// </summary>
public static class FinalCheckHooks
{
    /// <summary>Päästik → kas jätkata (true = kinnitatud või aken ei pidanud avanema; false = kasutaja läks tagasi).</summary>
    public static Func<FinalCheckTrigger, bool>? Gate { get; set; }

    /// <summary>Menüü „Töö → Lõppkontroll…” ja kaardi „KOGUAEG” klõps: avab akna päästikuga Manual.</summary>
    public static Action? ManualOpen { get; set; }

    /// <summary>Küsi väravalt luba jätkata; registreerimata värav → true.</summary>
    public static bool Ensure(FinalCheckTrigger trigger) => Gate?.Invoke(trigger) ?? true;

    /// <summary>Ava lõppkontroll käsitsi; registreerimata → ei tee midagi.</summary>
    public static void ShowManual() => ManualOpen?.Invoke();
}
