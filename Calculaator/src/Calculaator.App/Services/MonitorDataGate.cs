using System.Windows;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Infrastructure.Services;

namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>2.7.33: küsimus enne Monitori faili või pakkumise saatmist, kui mõnel real puudub aeg, kaal, kogus või materjal
/// (<see cref="MonitorSheetWriter.DataErrors"/>). Vaikimisi vastus on „Ei”. Ilma nähtava aknata (testid) ei küsita.</summary>
public static class MonitorDataGate
{
    /// <summary>Testiliides akna asemel: vead → kas jätkata.</summary>
    public static Func<IReadOnlyList<string>, bool>? TestDecision { get; set; }

    public static bool Confirm(Window? owner, IEnumerable<MonitorSheetJob> jobs)
        => Confirm(owner, jobs.SelectMany(j => MonitorSheetWriter.DataErrors(j.Parts, j.Materials, j.MachineCode)
            .Select(e => j.BatchLabel.Length > 0 ? $"{j.BatchLabel}: {e}" : e)).ToList());

    public static bool Confirm(Window? owner, IReadOnlyList<string> errors)
    {
        if (errors.Count == 0) return true;
        AppLogger.Log("Monitor", "Puudulikud andmed enne eksporti: " + string.Join("; ", errors));
        if (TestDecision != null) return TestDecision(errors);
        if (owner is not { IsLoaded: true }) return true;
        bool english = SharedState.Settings?.Language == "en";
        return MessageBox.Show(owner,
            (english ? "Monitor would calculate these rows wrongly:" : "Monitor arvestaks need read valesti:") + "\n\n• " + string.Join("\n• ", errors)
            + (english ? "\n\nCreate the file anyway?" : "\n\nKas teen faili ikkagi?"),
            english ? "Monitor data is incomplete" : "Monitori andmed on puudulikud",
            MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;
    }
}
