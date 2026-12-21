using System.Windows;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;

namespace FinestSteelCalculator.App.Wpf
{
    /// <summary>
    /// 2.7.16 lõppkontroll (D7, spetsifikatsiooni ptk 5.1 ja 5.4; w2-check-ui): värava registreerimine (<see cref="FinalCheckHooks"/>),
    /// menüü „Töö → Lõppkontroll…” ja LTT tabeli laadimise märkuse logi (laine 2 lisamärkus p 4).
    /// </summary>
    public partial class MainWindow
    {
        private string _lastLttLoadNote = string.Empty;

        /// <summary>Konstruktorist: <c>FinalCheckHooks.Gate</c> ja <c>ManualOpen</c> → <see cref="FinalCheckGate.Ensure"/> peaakna omanikuga; sisendi
        /// koostab Kalkulatsiooni leht oma combodest. Pakkumise salvestus (w2-total-ui) ja kaart „KOGUAEG” kutsuvad konkse Core'i kaudu.</summary>
        private void RegisterFinalCheckGate()
        {
            var calc = _calcPage;
            FinalCheckGate.InputBuilder = (trigger, job) => calc.BuildFinalCheckInput(trigger, job);
            FinalCheckHooks.Gate = trigger => FinalCheckGate.Ensure(Application.Current?.MainWindow, trigger);
            FinalCheckHooks.ManualOpen = () => FinalCheckGate.Ensure(Application.Current?.MainWindow, FinalCheckTrigger.Manual);
            SharedState.CuttingParametersChanged += LogCuttingParametersLoadNote;
        }

        /// <summary>Menüü „Töö → Lõppkontroll…”: aken avaneb alati (päästik Manual).</summary>
        private void MenuFinalCheck_Click(object sender, RoutedEventArgs e)
        {
            SetActivePage(BtnKalkulatsioon, "Kalkulatsioon", _calcPage);
            FinalCheckHooks.ShowManual();
        }

        /// <summary>LTT tabel laeti (<c>LoadSharedConfigAsync</c>, konfiguratsiooni uuesti laadimine), aga laadimisel tekkis märkus
        /// (nt „rpt puudub, LST n rida” või vigane ltt_lst.json): <c>LoadSharedConfigAsync</c> logib põhjuse ainult tabelita – siin ka tabeliga.
        /// Sama märkust teist korda ei logita (Lõikeparameetrite lehe import omistab tabeli uuesti).</summary>
        private void LogCuttingParametersLoadNote(Core.Models.CuttingParameterTable? table)
        {
            if (table == null || _settingsRepo == null) return;
            string note = _settingsRepo.LastCuttingParametersError;
            if (note.Length == 0 || string.Equals(note, _lastLttLoadNote, StringComparison.Ordinal)) return;
            _lastLttLoadNote = note;
            AppLogger.Log("System", $"LTT lõikeparameetrid laeti märkusega ({table.RowCount} rida"
                + (table.Lst is { } lst ? $", LST {lst.RowCount} rida" : string.Empty) + $"): {note}");
        }
    }
}
