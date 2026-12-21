using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using System.Windows;

namespace FinestSteelCalculator.App.Wpf.Views
{
    /// <summary>
    /// 2.7.16 (w2-total-ui, spetsifikatsioon ptk 3): nestingu statistika read „Masinaaeg”, „Inimfaktor”, „Koguaeg”
    /// <see cref="JobTimeService.For"/> järgi (nesti lehed + Kalkulatsiooni read + valitud masin); vihjes tegevuste jaotus Jüri järjekorras ja
    /// läbilaskeaeg. <c>SharedState.HumanFactor == null</c> → uued read peidus ja rida „Inimfaktor” täpselt nagu 2.7.15
    /// (<c>UpdateHumanFactorStat</c> vana haru).
    /// </summary>
    public partial class NestPage
    {
        /// <summary>Töö koguaeg praeguse nesti (<c>_sheets</c>), Kalkulatsiooni ridade ja valitud masinaga; masin puudub → null.</summary>
        private JobTimeBreakdown? CurrentNestJobTime(MachineConfig? machine)
            => machine == null ? null : JobTimeService.For(_sheets, SharedState.CalcRows, machine);

        /// <summary>human_factor.json laetud: read „Masinaaeg” ja „Koguaeg” ning kaalupõhisel masinal ka „Inimfaktor” vihjetega.
        /// <paramref name="keepLegacyHumanRow"/> (legacy-masin): rida „Inimfaktor” jätab kutsuja täpselt 2.7.15 kujule, siin ainult
        /// masinaaeg ja koguaeg. Tagastab false, kui töö puudub (nest tühi ja ridu pole) – siis „—”.</summary>
        private bool ShowTotalTimeStats(MachineConfig machine, JobTimeBreakdown? job, bool keepLegacyHumanRow)
        {
            bool en = SharedState.Settings?.Language == "en";
            SetTotalTimeRowsVisible(true);
            if (job == null)
            {
                TxtStatMachineTime.Text = TxtStatTotalTime.Text = "—";
                TxtStatMachineTime.ToolTip = LblStatMachineTime.ToolTip = TxtStatTotalTime.ToolTip = LblStatTotalTime.ToolTip =
                    en ? "No nest and no calculation rows yet." : "Nesti ega kalkulatsiooni ridu veel pole.";
                if (!keepLegacyHumanRow)
                {
                    TxtStatHumanFactor.Text = "—";
                    TxtStatHumanFactor.ToolTip = LblStatHumanFactor.ToolTip = TxtStatMachineTime.ToolTip;
                }
                return false;
            }
            TxtStatMachineTime.Text = JobTimeText.Min(job.MachineMin, en);
            TxtStatTotalTime.Text = JobTimeText.Min(job.TotalMin, en);
            var machineHint = new System.Text.StringBuilder();
            foreach (var l in job.MachineLines)
            {
                machineHint.Append(JobTime.MachineLineLabel(l.Key, en)).Append(": ").Append(JobTimeText.Min(l.Minutes, en));
                if (l.Units > 0) machineHint.Append(" (").Append(JobTimeText.Num(l.Units)).Append(' ').Append(JobTimeText.UnitLabel(l.UnitLabel, en)).Append(')');
                string note = JobTimeText.NoteText(l.Note, en);
                if (note.Length > 0) machineHint.Append(" – ").Append(note);
                machineHint.AppendLine();
            }
            machineHint.Append(en ? "machine " : "masin ").Append(machine.Name);
            string estimate = JobTimeText.EstimateNote(job, en);
            if (estimate.Length > 0) machineHint.AppendLine().Append(estimate);
            TxtStatMachineTime.ToolTip = LblStatMachineTime.ToolTip = machineHint.ToString();
            // Koguaeg: Jüri liikmed järjekorras + läbilaskeaeg (JobTimeText.Hint).
            TxtStatTotalTime.ToolTip = LblStatTotalTime.ToolTip = JobTimeText.Hint(job, en);
            if (keepLegacyHumanRow) return true;
            // Inimfaktor: tegevused (kaalupõhine 10 rida) koos ühikute, klasside ja märkustega.
            TxtStatHumanFactor.Text = JobTimeText.Min(job.HumanMin, en);
            var humanHint = new System.Text.StringBuilder();
            foreach (var a in job.HumanActivities)
            {
                humanHint.Append(HumanFactorModel.ActivityLabel(a.Key, en)).Append(": ").Append(JobTimeText.Min(a.Minutes, en));
                if (a.Units > 0) humanHint.Append(" (").Append(JobTimeText.Num(a.Units)).Append(' ').Append(JobTimeText.UnitLabel(a.UnitLabel, en)).Append(')');
                if (!string.IsNullOrWhiteSpace(a.ClassId)) humanHint.Append(" · ").Append(a.ClassId);
                string note = JobTimeText.NoteText(a.Note, en);
                if (note.Length > 0) humanHint.Append(" – ").Append(note);
                humanHint.AppendLine();
            }
            humanHint.Append(en ? "person minutes " : "inimminutid ").Append(JobTimeText.Min(job.PersonMin, en));
            if (job.BlockingMin > 0) humanHint.Append(en ? " · blocks the machine " : " · blokeerib masinat ").Append(JobTimeText.Min(job.BlockingMin, en));
            if (job.Mode == HumanFactorConfig.ModeWeighted && !job.Confirmed) humanHint.AppendLine().Append(JobTimeText.UnconfirmedNote(en));
            if (job.Mode == HumanFactorConfig.ModeLegacy) humanHint.AppendLine().Append(en ? "2.7.15 (legacy) model, machine handling times" : "2.7.15 (legacy) mudel, masina käsitsemisajad");
            TxtStatHumanFactor.ToolTip = LblStatHumanFactor.ToolTip = humanHint.ToString();
            return true;
        }

        private void SetTotalTimeRowsVisible(bool visible)
        {
            var v = visible ? Visibility.Visible : Visibility.Collapsed;
            LblStatMachineTime.Visibility = TxtStatMachineTime.Visibility = LblStatTotalTime.Visibility = TxtStatTotalTime.Visibility = v;
        }
    }
}
