using FinestSteelCalculator.App.Wpf.Models;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.App.Wpf.Views;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Services;
using System.Windows;

using MessageBox = FinestSteelCalculator.App.Wpf.Services.LocalizedMessageBox;

namespace FinestSteelCalculator.App.Wpf
{
    /// <summary>
    /// Mitu paksust korraga (Jüri 27.10): aktiivses partiis on detailid erinevate paksustega (nt Tabelisse imporditud segakaust või „Automaatne”
    /// paksus). Üks partii on üks paksus (leht, nesting, hind), seega jagatakse detailid paksuste kaupa partiideks, igale partiile valitakse
    /// materjalide tabelist selle paksuse materjal, küsitakse lehe mõõdud ühes aknas ja kõik partiid nestitakse. Partiid on päise all
    /// vasakus detailide nimekirjas (Jüri 08.11, kiri v2; varem päise all vahekaartidena).
    /// </summary>
    public partial class MainWindow
    {
        private bool _splitPromptOpen;

        /// <summary>Kalkulatsioonis valiti paksuseks „Automaatne”: kui detailidel on mitu paksust, pakutakse partiideks jagamist.</summary>
        private void OnAutoThicknessChosen()
        {
            if (_splitPromptOpen || ThicknessGroups(SharedState.CalcRows).Count < 2) return;
            _splitPromptOpen = true;
            try { SplitBatchByThickness(ask: true); }
            catch (Exception ex) { AppLogger.LogException("Partiid", ex, "Partiideks jagamine ebaõnnestus"); }
            finally { _splitPromptOpen = false; }
        }

        private void BtnBatchSplit_Click(object sender, RoutedEventArgs e)
        {
            try { SplitBatchByThickness(ask: false); }
            catch (Exception ex) { AppLogger.LogException("Partiid", ex, "Partiideks jagamine ebaõnnestus"); }
        }

        /// <summary>Rea korrastaja materjal (SourceMeta „sorter_material”, „sorter_material_grade”); tühi = materjal teadmata.</summary>
        private static (string Material, string Grade) RowSorterMaterial(CalcRowItem row)
            => (row.SourceMeta.TryGetValue("sorter_material", out var m) ? m?.ToString() ?? "" : "",
                row.SourceMeta.TryGetValue("sorter_material_grade", out var g) ? g?.ToString() ?? "" : "");

        private sealed record BatchKey(string Material, string Grade, double Thickness);

        /// <summary>Detailid korrastaja materjali ja rea paksuse järgi (materjali järgi tähestikus, siis väikseimast suurimani, paksuseta viimasena).</summary>
        private static List<IGrouping<BatchKey, CalcRowItem>> ThicknessGroups(IEnumerable<CalcRowItem> rows)
            => rows.GroupBy(r =>
                {
                    var (material, grade) = RowSorterMaterial(r);
                    return new BatchKey(material, grade, r.Thickness > 0 && double.IsFinite(r.Thickness) ? Math.Round(r.Thickness, 3) : 0.0);
                })
                .OrderBy(g => g.Key.Material, StringComparer.CurrentCultureIgnoreCase).ThenBy(g => g.Key.Grade, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(g => g.Key.Thickness == 0 ? double.MaxValue : g.Key.Thickness).ToList();

        /// <summary>Aktiivse partii detailid materjali ja paksuse kaupa partiideks, lehe mõõdud ühes aknas ja nesting kõigile partiidele.</summary>
        internal void SplitBatchByThickness(bool ask)
        {
            if (_nestPage.IsBusy || _nestAllRunning || _switchingBatch)
            {
                TxtStatus.Text = Tr("Oota, kuni nesting lõpetab arvutamise.", "Wait until nesting has finished.");
                return;
            }
            var groups = ThicknessGroups(SharedState.CalcRows);
            if (groups.Count < 2)
            {
                TxtStatus.Text = Tr("Kõigil selle partii detailidel on sama materjal ja paksus, jagada pole midagi.", "All parts of this batch have the same material and thickness – nothing to split.");
                return;
            }
            var like = CurrentBatchMaterial();
            var plan = SharedState.WorkPlans.FirstOrDefault(p => string.Equals(p.Name, SharedState.SelectedWorkPlanName, StringComparison.OrdinalIgnoreCase))
                ?? SharedState.WorkPlans.FirstOrDefault(p => string.Equals(p.MachineId, SharedState.SelectedMachineId, StringComparison.OrdinalIgnoreCase));
            if (like == null || plan == null)
            {
                TxtStatus.Text = Tr("Vali enne partiile materjal ja masin (nimekirjas partii päisel topeltklõps või parem klõps → „Muuda pinki / materjali…”).", "Choose the batch material and machine first (double-click the batch header in the list, or right-click → “Change machine / material…”).");
                return;
            }
            string list = string.Join(", ", groups.Select(g => (g.Key.Material.Length > 0 ? g.Key.Material + (g.Key.Grade.Length > 0 ? " " + g.Key.Grade : "") + " " : "")
                + (g.Key.Thickness > 0 ? $"{g.Key.Thickness:0.##} mm ({g.Count()})" : Tr($"paksuseta ({g.Count()})", $"no thickness ({g.Count()})"))));
            if (ask && MessageBox.Show(Tr($"Selles partiis on mitu materjali või paksust: {list}.\n\nJaga detailid materjali ja paksuse kaupa partiideks (iga saab oma lehed ja nestingu) ja nesti kõik?",
                    $"This batch has several materials or thicknesses: {list}.\n\nSplit the parts into one batch per material and thickness (each gets its own sheets and nesting) and nest them all?"),
                    Tr("Mitu materjali või paksust", "Several materials or thicknesses"), MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes) != MessageBoxResult.Yes)
                return;

            var pending = new List<CalcRowItem>(SharedState.CalcRows);   // detailid, mis pole veel ühtegi uude partiisse jõudnud (tõrke korral lähevad tagasi aktiivsesse)
            SharedState.CalcRows.Clear();
            var touched = new List<int>();
            var missing = new List<string>();
            bool failed = false, nestAllStarted = false;
            _nestPage.AutoNestEnabled = false;   // taimer ei tohi lehe mõõtude akna ajal arvutust alustada (ülevaatus 27.10)
            try
            {
                using (_nestPage.SuppressAutoNest())
                {
                    for (int n = 0; n < groups.Count; n++)
                    {
                        var group = groups[n];
                        double? thickness = group.Key.Thickness > 0 ? group.Key.Thickness : null;
                        var material = ResolveBatchMaterial(group.Key.Material, group.Key.Grade, thickness, like, out MaterialConfig batchLike, out bool notInTable);
                        if (notInTable) missing.Add((group.Key.Material.Length > 0 ? group.Key.Material + " " : "") + $"{thickness:0.##} mm");
                        var choice = new ImportPartsDialog.Choice(plan, material ?? batchLike, SharedState.SelectedCutGas);

                        if (n > 0)
                        {
                            int existing = material == null ? -1 : FindBatchFor(plan.MachineId, material);
                            if (existing >= 0) { if (existing != SharedState.ActiveBatchIndex && !ActivateBatch(existing)) { failed = true; break; } }
                            else if (SharedState.CalcRows.Count > 0 && !CreateBatch()) { failed = true; break; }
                        }
                        foreach (var row in group) { SharedState.CalcRows.Add(row); pending.Remove(row); }
                        ApplyBatchSelection(choice, keepThicknessUnset: material == null);
                        if (!touched.Contains(SharedState.ActiveBatchIndex)) touched.Add(SharedState.ActiveBatchIndex);
                    }
                }
            }
            finally
            {
                foreach (var row in pending) SharedState.CalcRows.Add(row);   // ükski detail ei kao
                // Lähtepartiide salvestatud nesting sisaldab veel teiste partiide detaile: märgi vananenuks, et seda ei avataks ega eksporditaks ajakohasena.
                foreach (int i in touched.Where(i => i != SharedState.ActiveBatchIndex && i < SharedState.Batches.Count))
                {
                    var b = SharedState.Batches[i];
                    if (b.Snapshot.Nesting != null) b.Snapshot.Nesting.NestStale = true;
                    b.LiveSheets = Array.Empty<NestSheet>();
                }
                _batchListSignature = string.Empty;
                RefreshBatchList();
                RefreshPartsTree();
                _nestPage.MarkInputChanged();
            }
            string summary = failed ? Tr("Partiideks jagamine katkes, ülejäänud detailid jäid aktiivsesse partiisse.", "Splitting into batches stopped; the remaining parts stayed in the active batch.")
                : Tr($"Detailid jagati {touched.Count} partiiks materjali ja paksuse kaupa", $"Parts split into {touched.Count} batches by material and thickness")
                  + (missing.Count > 0 ? Tr($" · materjalide tabelis puudub: {string.Join(", ", missing)} (rea paksus jäi, lisa materjal)",
                      $" · not in the materials table: {string.Join(", ", missing)} (the row keeps its thickness, add the material)") : "");
            TxtStatus.Text = summary;
            AppLogger.Log("Partiid", summary + ": " + list);
            try
            {
                if (failed || touched.Count < 2) return;
                AskSheetSizesByThickness(touched);
                nestAllStarted = true;
                BtnBatchNestAll_Click(this, new RoutedEventArgs());   // taastab taimeri ise
            }
            finally
            {
                if (!nestAllStarted) { _nestPage.AutoNestEnabled = true; _nestPage.MarkInputChanged(); }
            }
        }
    }
}
