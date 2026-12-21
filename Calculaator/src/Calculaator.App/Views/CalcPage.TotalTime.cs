using FinestSteelCalculator.App.Wpf.Models;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Services;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace FinestSteelCalculator.App.Wpf.Views
{
    /// <summary>
    /// 2.7.16 (w2-total-ui, spetsifikatsioon ptk 3): töö koguaeg Kalkulatsiooni lehel.
    /// <list type="bullet">
    /// <item>kaardid „MASINA AEG” (<see cref="JobTimeBreakdown.MachineMin"/>) ja „KOGUAEG” (<see cref="JobTimeBreakdown.TotalMin"/>)
    ///   <see cref="JobTimeService.Current"/>-ist, vihjes Jüri jaotus (<see cref="JobTimeText"/>), klõps avab lõppkontrolli;
    ///   <c>SharedState.HumanFactor == null</c> → KOGUAEG = MASINA AEG ja vihje „inimfaktor laadimata”;</item>
    /// <item>iga rea <see cref="CalcRowItem.HumanMinPerPiece"/> / <see cref="CalcRowItem.MachineExtraMinPerPiece"/> /
    ///   <see cref="CalcRowItem.TotalMinPerPiece"/> (<see cref="JobTimeBreakdown.PerPartShare"/>) pärast RecalcAll-i;</item>
    /// <item>hinnajaotuse plokk „AEG TÜKI KOHTA”;</item>
    /// <item>hind: lüliti <see cref="AppSettings.TotalTimeInPrice"/> sees → teine käik <see cref="PricingService.ApplyQuantityCosts"/>
    ///   lisaminutitega (masina lisad ilma seadistuseta, mis on hinnas juba; inimminutid), väljas → hind täpselt 2.7.15. Käik on
    ///   <c>RefreshSummary</c>-s (iga RecalcRow-i kutsuja lõpetab sellega; import ja RecalcAll teevad selle ühe korra), sama
    ///   <see cref="JobTimeService.Current"/> tulemusega, mida kaardid näitavad.</item>
    /// </list>
    /// </summary>
    public partial class CalcPage
    {
        /// <summary>Viimane töö koguaeg (RefreshSummary); null = masin valimata või ridu pole.</summary>
        private JobTimeBreakdown? _jobTime;

        private static bool English => SharedState.Settings?.Language == "en";

        // ── Kaardid ──────────────────────────────────────────────────────────

        /// <summary>UniformGrid veergude arv: kuue kaardiga on õige 6 / 4 (ApplyPricingVisibility seab sama; laine 2 ühendamisel muudeti
        /// 2.7.15 rida 5 / 3 → 6 / 4). Kuulaja jääb kaitseks ja hoiab arvu õigena iga muutuse järel (ka Loaded ja seadete muutus).</summary>
        private void SummaryCardsGrid_Initialized(object? sender, EventArgs e)
        {
            if (sender is not UniformGrid grid) return;
            DependencyPropertyDescriptor.FromProperty(UniformGrid.ColumnsProperty, typeof(UniformGrid))
                .AddValueChanged(grid, (_, _) => FixSummaryColumns());
            FixSummaryColumns();
        }

        private void FixSummaryColumns()
        {
            if (SummaryCardsGrid == null || CardUnitPrice == null) return;
            int want = CardUnitPrice.Visibility == Visibility.Visible ? 6 : 4;
            if (SummaryCardsGrid.Columns != want) SummaryCardsGrid.Columns = want;
        }

        /// <summary>Kaardid „MASINA AEG” ja „KOGUAEG” ning ridade aeg tüki kohta (RefreshSummary kutsub sama <paramref name="job"/>-iga,
        /// millega hinna teine käik tehti).</summary>
        private void RefreshTotalTimeCards(JobTimeBreakdown? job)
        {
            bool en = English;
            _jobTime = job;
            FillRowShares(job);
            if (job == null)
            {
                // Masin valimata / ridu pole: masina aeg nagu 2.7.15 „LÕIKEAEG” (Σ lõikeaeg × kogus), koguaega pole.
                double cut = _rows.Sum(r => r.CutTimeMin * r.Quantity);
                TxtCutTime.Text = cut > 0 ? $"{cut:0.0} min" : "—";
                TxtTotalTime.Text = "—";
                string hint = _rows.Count == 0
                    ? (en ? "Import parts first." : "Impordi esmalt detailid.")
                    : (en ? "Select a machine: the total time is computed for the selected machine." : "Vali masin: koguaeg arvutatakse valitud masina järgi.");
                CardMachineTime.ToolTip = CardTotalTime.ToolTip = hint;
                return;
            }
            // Inimfaktor on masina oma (kaalupõhine plokiga või legacy): KOGUAEG = TotalMin; laadimata või plokita masin → = MASINA AEG.
            var machine = SharedState.Machines.FirstOrDefault(m => m.Id == SharedState.SelectedMachineId);
            bool hasHuman = JobTimeText.HasHumanFactor(SharedState.HumanFactor, machine);
            double total = hasHuman ? job.TotalMin : job.MachineMin;
            TxtCutTime.Text = job.MachineMin > 0 ? JobTimeText.Min(job.MachineMin, en) : "—";
            TxtTotalTime.Text = total > 0 ? JobTimeText.Min(total, en) : "—";
            string click = en ? "Click: final check with the total time breakdown." : "Klõps: lõppkontroll koguaja jaotusega.";
            CardMachineTime.ToolTip = MachineHint(job, en) + "\n" + click;
            string totalHint = hasHuman ? JobTimeText.Hint(job, en) : NotLoadedHint(job, en);
            if (hasHuman && !JobTimeText.IsWeighted(SharedState.HumanFactor, machine)) totalHint += "\n" + JobTimeText.NotWeightedNote(SharedState.HumanFactor, machine, en);
            CardTotalTime.ToolTip = totalHint + "\n" + click;
        }

        /// <summary>Masina aja vihje: 4 masina rida ja hinnangu märge.</summary>
        private static string MachineHint(JobTimeBreakdown job, bool en)
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine((en ? "Machine time: " : "Masina aeg: ") + JobTimeText.Min(job.MachineMin, en));
            foreach (var l in job.MachineLines)
            {
                sb.Append("    ").Append(JobTime.MachineLineLabel(l.Key, en)).Append(": ").Append(JobTimeText.Min(l.Minutes, en));
                if (l.Units > 0) sb.Append(" (").Append(JobTimeText.Num(l.Units)).Append(' ').Append(JobTimeText.UnitLabel(l.UnitLabel, en)).Append(')');
                string note = JobTimeText.NoteText(l.Note, en);
                if (note.Length > 0) sb.Append(" – ").Append(note);
                sb.AppendLine();
            }
            string estimate = JobTimeText.EstimateNote(job, en);
            if (estimate.Length > 0) sb.AppendLine(estimate);
            return sb.ToString().TrimEnd();
        }

        /// <summary><c>human_factor.json</c> laadimata (või plokita masin): KOGUAEG = MASINA AEG, vihje ütleb miks (2.7.15 inimfaktor masina
        /// handling_* järgi).</summary>
        private static string NotLoadedHint(JobTimeBreakdown job, bool en)
        {
            var machine = SharedState.Machines.FirstOrDefault(m => m.Id == SharedState.SelectedMachineId);
            string why = SharedState.HumanFactor == null ? JobTimeText.NotLoadedNote(en) : JobTimeText.NotWeightedNote(SharedState.HumanFactor, machine, en);
            return (en ? "Total time = machine time: " : "Koguaeg = masina aeg: ") + why
                   + (job.HumanMin > 0 ? "\n" + (en ? "Human factor (2.7.15, machine handling times): " : "Inimfaktor (2.7.15, masina käsitsemisajad): ") + JobTimeText.Min(job.HumanMin, en) : "");
        }

        /// <summary>Kaardi klõps → lõppkontroll (registreerimata värav ei tee midagi; Ui.Smoke).</summary>
        private void CardTotalTime_Click(object sender, MouseButtonEventArgs e) => FinalCheckHooks.ShowManual();

        /// <summary>Ridade aeg tüki kohta <see cref="JobTimeBreakdown.PerPartShare"/>-ist; ilma tööta nullid („—”).</summary>
        private void FillRowShares(JobTimeBreakdown? job)
        {
            foreach (var row in _rows)
            {
                var share = job?.PerPartShare(row.Id);
                bool has = share != null && share.Quantity > 0;
                double human = has ? share!.HumanMinPerPiece : 0.0;
                double extra = has ? share!.MachineExtraMinPerPiece : 0.0;
                double total = has ? row.CutTimeMin + extra + human : 0.0;
                if (row.HumanMinPerPiece != human) row.HumanMinPerPiece = human;
                if (row.MachineExtraMinPerPiece != extra) row.MachineExtraMinPerPiece = extra;
                if (row.TotalMinPerPiece != total) row.TotalMinPerPiece = total;
            }
        }

        // ── Hinnajaotus: AEG TÜKI KOHTA ───────────────────────────────────────

        /// <summary>Plokk „AEG TÜKI KOHTA” valitud reale: puhas lõikeaeg (<see cref="CalcResult.CutTimeMin"/>), masina lisad/tk,
        /// inimfaktor/tk, koguaeg/tk. Vihjes hinnangu ja laadimise märked.</summary>
        private void ShowPerPieceTimes(CalcRowItem row, CalcResult res)
        {
            bool en = English;
            var job = _jobTime ?? JobTimeService.Current();
            var share = job?.PerPartShare(row.Id);
            // Jüri 28.10: masina aja kordaja on lõikeaja sees – vihjes nähtav koos protsendiga („× 1,38 (+38 %)”).
            string multiplierNote = res.TimeMultiplier != 1.0
                ? (en ? $"cutting time includes the machine time multiplier × {FinestSteelCalculator.Core.Common.TimeMultiplierText.Label(res.TimeMultiplier, true)} (Settings → Machines)"
                      : $"lõikeaeg sisaldab masina aja kordajat × {FinestSteelCalculator.Core.Common.TimeMultiplierText.Label(res.TimeMultiplier)} (Seaded → Masinad)")
                : string.Empty;
            if (job == null || share == null || share.Quantity <= 0)
            {
                ClearPerPieceTimes();
                TxtBreakCutTimePiece.Text = $"{res.CutTimeMin:0.00} min";
                if (multiplierNote.Length > 0) PerPieceTimePanel.ToolTip = multiplierNote;
                return;
            }
            double total = res.CutTimeMin + share.MachineExtraMinPerPiece + share.HumanMinPerPiece;
            TxtBreakCutTimePiece.Text = $"{res.CutTimeMin:0.00} min";
            TxtBreakMachineExtraPiece.Text = $"{share.MachineExtraMinPerPiece:0.00} min";
            TxtBreakHumanPiece.Text = $"{share.HumanMinPerPiece:0.00} min";
            TxtBreakTotalPiece.Text = $"{total:0.00} min";
            var notes = new List<string>();
            if (multiplierNote.Length > 0) notes.Add(multiplierNote);
            string estimate = JobTimeText.EstimateNote(job, en);
            if (estimate.Length > 0) notes.Add(estimate);
            string notWeighted = JobTimeText.NotWeightedNote(SharedState.HumanFactor, GetSelectedMachine(), en);
            if (notWeighted.Length > 0) notes.Add(notWeighted);
            else if (!job.Confirmed && job.Mode == HumanFactorConfig.ModeWeighted) notes.Add(JobTimeText.UnconfirmedNote(en));
            notes.Add((en ? "person minutes/pc " : "inimminutid/tk ") + $"{share.PersonMinPerPiece:0.00} min"
                      + (share.BlockingMinPerPiece > 0 ? (en ? ", blocks the machine " : ", blokeerib masinat ") + $"{share.BlockingMinPerPiece:0.00} min" : ""));
            PerPieceTimePanel.ToolTip = string.Join("\n", notes);
        }

        private void ClearPerPieceTimes()
        {
            TxtBreakCutTimePiece.Text = TxtBreakMachineExtraPiece.Text = TxtBreakHumanPiece.Text = TxtBreakTotalPiece.Text = "—";
            PerPieceTimePanel.ToolTip = null;
        }

        // ── Hind: total_time_in_price ─────────────────────────────────────────

        /// <summary>Rea hind tulemusest (2.7.15 RecalcRow tehted): ühikuhind = lõikamise hind, lisatööd eraldi, kokku × kogus.</summary>
        private static void ApplyPriceToRow(CalcRowItem row, CalcResult res)
        {
            // F-02: Ops (lisatööd) kulu peab jääma külge ka pärast ümberarvutust.
            // UnitPrice = lõikamise hind; OpsPrice = lisatööd; TotalPrice = mõlemad × kogus.
            double opsPerUnit = row.Operations.Count > 0
                ? row.Operations.Sum(op => op.UnitPrice * op.Quantity)
                : row.OpsPrice; // Säilita viimane teadaolev väärtus
            row.UnitPrice = res.TotalPriceEur;
            row.OpsPrice = opsPerUnit;
            row.TotalPrice = (res.TotalPriceEur + opsPerUnit) * row.Quantity;
            row.LastResult = res;
        }

        /// <summary>Lisaminutid tüki kohta hinna teiseks käiguks (spetsifikatsioon ptk 3 „Hind”): masina lisad =
        /// <c>MachineExtraMinPerPiece</c> ILMA seadistuse osata (seadistus on hinnas juba <c>SetupTimeMin / kogus</c>, muidu läheks
        /// topelt) + <c>blocking_to_machine_rate</c> korral blokeeriv inimaeg; inimminutid = <c>PersonMinPerPiece</c>. false = lüliti
        /// väljas, masin valimata või töö puudub → hind täpselt 2.7.15.</summary>
        internal static bool TryGetPriceExtras(CalcRowItem row, MachineConfig? machine, JobTimeBreakdown? job,
            out double extraMachine, out double extraPerson, out double operatorFactorPct, out double extraBlocking)
        {
            extraMachine = extraPerson = extraBlocking = 0;
            operatorFactorPct = 100;
            if (SharedState.Settings?.TotalTimeInPrice != true || machine == null || job == null) return false;
            var share = job.PerPartShare(row.Id);
            if (share.Quantity <= 0) return false;
            var pricing = SharedState.HumanFactor?.EffectiveFor(machine.Id).Pricing ?? new HumanFactorPricing();
            double setupShare = machine.SetupTimeMin > 0 && double.IsFinite(machine.SetupTimeMin) ? machine.SetupTimeMin / Math.Max(1, row.Quantity) : 0.0;
            extraBlocking = pricing.BlockingToMachineRate ? Math.Max(0, share.BlockingMinPerPiece) : 0.0;
            extraMachine = Math.Max(0, share.MachineExtraMinPerPiece - setupShare) + extraBlocking;
            extraPerson = Math.Max(0, share.PersonMinPerPiece);
            operatorFactorPct = pricing.OperatorFactorPct;
            return true;
        }

        /// <summary>Hinna teine käik kõigile ridadele (lüliti sees): ApplyQuantityCosts sama tulemuse peale lisaminutitega
        /// (idempotentne, loeb ainult lõikeaega, inimfaktorit ja materjali kulu). Lüliti väljas → ei muuda midagi (RecalcRow hind =
        /// 2.7.15). Ühe rea muutus muudab lehtede hinnangut ja seega kõigi ridade osasid, seepärast alati kõik read; kutsub
        /// RefreshSummary ühe korra sama <paramref name="job"/>-iga, mida kaardid näitavad (mitte iga RecalcRow).</summary>
        private void ApplyTotalTimeInPrice(JobTimeBreakdown? job)
        {
            if (SharedState.Settings?.TotalTimeInPrice != true || job == null) return;
            var machine = GetSelectedMachine();
            if (machine == null) return;
            foreach (var row in _rows)
            {
                if (row.LastResult == null) continue;
                if (!TryGetPriceExtras(row, machine, job, out double em, out double ep, out double factor, out double blocking)) continue;
                var res = PricingService.ApplyQuantityCosts(row.LastResult, row.Quantity, machine, SharedState.Settings, em, ep, factor, blocking);
                ApplyPriceToRow(row, res);
            }
        }

        /// <summary>Hinnajaotuse tulemus lüliti järgi: sees → sama teine käik nagu real (paneel ja tabel näitavad sama hinda).</summary>
        private CalcResult WithTotalTimeInPrice(CalcRowItem row, MachineConfig machine, CalcResult res)
        {
            var job = _jobTime ?? JobTimeService.Current();
            return TryGetPriceExtras(row, machine, job, out double em, out double ep, out double factor, out double blocking)
                ? PricingService.ApplyQuantityCosts(res, row.Quantity, machine, SharedState.Settings, em, ep, factor, blocking)
                : res;
        }

        /// <summary>Operaatori kulu vihje: 2.7.15 valem või lülitiga sees uus valem (<see cref="PricingService.OperatorCostWithPerson"/>:
        /// (masinaaeg = lõikeaeg + seadistus/kogus, + masina lisad) × aktiivsus % + inimminutid × operaatori tegur %) × tunnihind; iga
        /// liige oma arvuga, et valem annaks kuvatud kulu. <c>blocking_to_machine_rate</c> korral on blokeeriv inimaeg masina lisades,
        /// aga mitte operaatori masinaosas (see on inimminutites) – vihje ütleb seda.</summary>
        private static string OperatorHint(CalcResult res, MachineConfig machine)
        {
            bool en = English;
            if (res.ExtraMachineMin <= 0 && res.ExtraPersonMin <= 0)
                return en
                    ? $"(machine time + human factor {res.HumanFactorMin:0.###} min) × {res.OperatorHourlyRate:0.00} €/h × activity factor {res.ActivityFactorPct} %"
                    : $"(masinaaeg + inimfaktor {res.HumanFactorMin:0.###} min) × {res.OperatorHourlyRate:0.00} €/h × aktiivsusfaktor {res.ActivityFactorPct} %";
            var pricing = SharedState.HumanFactor?.EffectiveFor(machine.Id).Pricing;
            double factor = pricing?.OperatorFactorPct ?? 100;
            double machineMin = res.CutTimeMin + res.SetupTimeMin;
            string blocking = pricing?.BlockingToMachineRate == true
                ? (en ? "; the blocking person time is in the machine extras, not in the operator's machine part" : "; blokeeriv inimaeg on masina lisades, mitte operaatori masinaosas")
                : "";
            return en
                ? $"total time in price: ((machine time {machineMin:0.###} + machine extras {res.ExtraMachineMin:0.###} min/pc) × activity factor {res.ActivityFactorPct} % + person minutes {res.ExtraPersonMin:0.###} min/pc × operator factor {factor:0.#} %) × {res.OperatorHourlyRate:0.00} €/h{blocking}"
                : $"koguaeg hinnas: ((masinaaeg {machineMin:0.###} + masina lisad {res.ExtraMachineMin:0.###} min/tk) × aktiivsusfaktor {res.ActivityFactorPct} % + inimminutid {res.ExtraPersonMin:0.###} min/tk × operaatori tegur {factor:0.#} %) × {res.OperatorHourlyRate:0.00} €/h{blocking}";
        }
    }
}
