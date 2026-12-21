using System.Windows;
using FinestSteelCalculator.App.Wpf.Models;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;

namespace FinestSteelCalculator.App.Wpf.Views
{
    /// <summary>
    /// 2.7.16 lõppkontroll Kalkulatsiooni lehel (D7, spetsifikatsiooni ptk 5; w2-check-ui): sisendi koostamine lehe combodest
    /// (<c>GetSelectedMachine</c>, <c>GetMaterialForRow</c>, <c>ContoursFor</c>, <c>TryGetSelectedThickness</c>), Kalkulatsiooni Exceli
    /// värav ja LTT katvuse filter <see cref="IsLttFirst"/> (kutsekohtades, staatilised <c>LttCoverageWarning(s)</c> ei muutu).
    /// </summary>
    public partial class CalcPage
    {
        /// <summary>Kas masina lõikeaja allikate järjekorras on „ltt” esimene (<see cref="CutTimeSources.Order"/>): ainult siis hoiatatakse
        /// LTT katvusest (ConfirmLttCoverage, Kalkulatsiooni Excel, Nestingu ekspordi olek); Star 12 ja Fiiber (kalibreering esimene) ei nurise.</summary>
        public static bool IsLttFirst(MachineConfig? machine, AppSettings? settings)
            => machine != null && CutTimeSources.Order(settings ?? new AppSettings(), machine)[0] == CutTimeSources.Ltt;

        /// <summary>Lõppkontrolli sisend lehe combode valikuga (masin, materjaligrupp, mark, paksus) ja rea materjali lahendajaga
        /// <c>GetMaterialForRow</c>; <paramref name="job"/> = töö koguaeg (null → arvutatakse).</summary>
        internal FinalCheckInput BuildFinalCheckInput(FinalCheckTrigger trigger, JobTimeBreakdown? job = null)
        {
            var group = CbMaterialGroup.SelectedItem as string ?? string.Empty;
            var mark = CbMaterialMark.SelectedItem as string ?? string.Empty;
            double? thickness = TryGetSelectedThickness(out var t) ? t : null;
            var selection = new FinalCheckInputBuilder.Selection(GetSelectedMachine(), group, mark, thickness, GetMaterialForRow, ContoursFor);
            return FinalCheckInputBuilder.Build(trigger, selection, job);
        }

        /// <summary>Lehe enda aken (rakenduses peaaken); lehel ilma aknata (Ui.Smoke, Nesting.Quality) null → värav laseb aknata edasi.
        /// Peaakent varuks ei võeta: testis võib peaaken olla avatud, kuigi see leht ei ole selles.</summary>
        private Window? FinalCheckOwner => Window.GetWindow(this) ?? HostWindow;
        /// <summary>2.7.31: peaaken (MainWindow seab). Tabel ei pruugi olla ekraanil (eksport päise menüüst) – lõppkontrolli aken avaneb ikka
        /// peaaknas. Testides null (aknata leht nagu varem).</summary>
        internal Window? HostWindow { get; set; }

        /// <summary>Kalkulatsiooni Exceli (Monitori leht „Table p. 1”) värav: <see cref="FinalCheckGate.Ensure"/> päästikuga
        /// <see cref="FinalCheckTrigger.ExportExcel"/> (H2 ja H7 on siin viga). <c>BtnExportExcel_Click</c> kutsub seda pärast
        /// <c>HasRequiredSelections</c>; testitav ilma dialoogideta (<see cref="FinalCheckGate.TestDecision"/>).</summary>
        internal bool EnsureExcelExportChecked() => FinalCheckGate.Ensure(FinalCheckOwner, FinalCheckTrigger.ExportExcel);

        /// <summary>Projekti avamise järel (<c>OnProjectLoaded</c>): ootel projekti kinnitus → <see cref="SharedState.FinalCheck"/>; salvestatud
        /// lõikeaeg vs uue mudeliga ümber arvutatud (ptk 6.2, üle 5 % → <see cref="SharedState.ProjectCutTimeChange"/>). Uus projekt või
        /// pakkumise avamine (ootel projekti pole) alustab kinnitamata.</summary>
        private static void TakeOverProjectFinalCheck(double savedCutMin, int savedRows)
        {
            var pending = SharedState.PendingProject;
            SharedState.PendingProject = null;
            SharedState.FinalCheck = pending?.FinalCheck;
            SharedState.ProjectCutTimeChange = null;
            if (pending == null) return;
            double newCutMin = SharedState.CalcRows.Sum(r => Math.Max(0, r.Quantity) * Math.Max(0, r.CutTimeMin));
            if (savedCutMin > 0 && newCutMin > 0 && Math.Abs(newCutMin / savedCutMin - 1) > 0.05)
            {
                SharedState.ProjectCutTimeChange = new ProjectCutTimeChange(savedCutMin, newCutMin, savedRows, pending.CutTimeModel ?? string.Empty);
                AppLogger.Log("FinalCheck", $"Projekti lõikeaeg arvutati uue mudeliga ümber: vana {savedCutMin:0.00} → uus {newCutMin:0.00} min "
                    + $"({savedRows} rida, faili mudel „{pending.CutTimeModel}”)");
            }
        }

        /// <summary>Σ kogus × salvestatud lõikeaeg enne ümberarvutust (ainult ootel projekti korral; muidu 0).</summary>
        private static (double CutMin, int Rows) SavedCutTime()
            => SharedState.PendingProject == null ? (0, 0)
                : (SharedState.CalcRows.Sum(r => Math.Max(0, r.Quantity) * Math.Max(0, r.CutTimeMin)), SharedState.CalcRows.Count);

        /// <summary>Impordi lähteandmed lõppkontrolli jaoks (H4, H20): detaili enda paksus ja allika materjal (BOX materjal, PDF-hinnangu
        /// materjal, failinime muster). Kutsutakse enne rea paksuse ülekirjutamist valitud paksusega.</summary>
        private static void StoreFinalCheckSourceMeta(CalcRowItem row, Part part, string? file)
        {
            string material = part.SourceType == "BOX"
                ? FinalCheckInputBuilder.MetaString(part.SourceMeta, "box_material")
                : FinalCheckInputBuilder.MetaString(part.SourceMeta, "suggested_material");
            FinalCheckInputBuilder.StoreSourceMeta(row, part.ThicknessMm, material, file);
        }
    }
}
