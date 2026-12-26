using FinestSteelCalculator.App.Wpf.Models;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Infrastructure.Services;
using System.Windows;

using MessageBox = FinestSteelCalculator.App.Wpf.Services.LocalizedMessageBox;

namespace FinestSteelCalculator.App.Wpf.Views;

/// <summary>Monitori pakkumise sisend: samad tööd mis Monitori xlsx-is ja kalkulatsiooni tüki hinnad detaili id järgi.</summary>
public sealed record MonitorErpExportData(IReadOnlyList<MonitorSheetJob> Jobs, IReadOnlyDictionary<string, double> UnitPrices, IReadOnlyList<string> Warnings);

/// <summary>Ekspordi menüü „Saada Monitori (pakkumine)…”: XLSX-ekspordi kontrollid ja töö koostamine ilma faili kirjutamata.</summary>
public partial class NestPage
{
    /// <summary>Kontrollib nagu XLSX eksport (klient, nesting valmis, paksus, lõppkontroll, LTT katvus, osaline nest) ja koostab tööd
    /// (NestingXlsxExportService.Prepare, sama mis XLSX-is).
    /// null = katkestatud, põhjus on juba näidatud.</summary>
    public MonitorErpExportData? PrepareMonitorErpExport()
    {
        string caption = L("Monitori saatmine", "Send to Monitor");
        var owner = Window.GetWindow(this);
        if (string.IsNullOrWhiteSpace(SharedState.SelectedClientName))
        {
            MessageBox.Show(owner, L("Vali enne klient (paremal üleval). Selle nime järgi otsitakse Monitori klienti.",
                "Select the customer first (top right). The Monitor customer is searched by this name."), caption, MessageBoxButton.OK, MessageBoxImage.Error);
            return null;
        }

        var jobs = new List<MonitorSheetJob>();
        var rows = new List<CalcRowItem>();
        try
        {
            if (SharedState.HasMultipleBatches)
            {
                var batches = PrepareBatchExport(FinalCheckTrigger.ExportXlsx, caption);
                if (batches == null) return null;
                foreach (var b in batches.Where(b => b.Sheets.Count > 0))
                {
                    var job = NestingXlsxExportService.Prepare(b.Sheets, b.Rows, b.Machine);
                    job.BatchLabel = b.Label;
                    jobs.Add(job);
                    rows.AddRange(b.Rows);
                }
            }
            else
            {
                if (!TryEnsureExportReady(FinalCheckTrigger.ExportXlsx)) return null;
                jobs.Add(NestingXlsxExportService.Prepare(_sheets));
                rows.AddRange(SharedState.CalcRows);
            }
        }
        catch (Exception ex)
        {
            TxtStatus.Text = L($"Monitori saatmise ettevalmistus ebaõnnestus: {ex.Message}", $"Preparing the Monitor quote failed: {ex.Message}");
            SetStatusKind(StatusKind.Error);
            AppLogger.LogException("Monitor", ex, "Monitori pakkumise ettevalmistus");
            return null;
        }
        if (jobs.Count == 0 || jobs.All(j => j.Parts.Count == 0))
        {
            TxtStatus.Text = L("Monitori saatmiseks arvuta enne nesting.", "Run the nesting before sending to Monitor.");
            SetStatusKind(StatusKind.Warn);
            return null;
        }

        // Osaline nest: küsitakse nagu XLSX-ekspordil (ühe partiiga töös kattis küsimuse kinnitatud lõppkontroll).
        var partial = jobs.Where(j => j.IsPartial).ToList();
        bool confirmedByFinalCheck = !SharedState.HasMultipleBatches && FinalCheckGate.ConfirmedInWindow;
        if (partial.Count > 0 && !confirmedByFinalCheck)
        {
            var answer = MessageBox.Show(owner, string.Join("\n\n", partial.Select(j => (j.BatchLabel.Length > 0 ? j.BatchLabel + ": " : "") + j.PartialMessage))
                    + L("\n\nKas saadad ikkagi nesti kogustega?", "\n\nSend with the nested quantities anyway?"),
                L("Osaline nesting", "Partial nesting"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            if (answer != MessageBoxResult.Yes)
            {
                TxtStatus.Text = L("Monitori saatmine katkestatud: nesting on OSALINE.", "Sending to Monitor cancelled: nesting is PARTIAL.");
                SetStatusKind(StatusKind.Warn);
                return null;
            }
        }

        if (!MonitorDataAccepted(jobs)) return null;

        // Tüki hind = lõikamine + lisatööd (nagu Kalkulatsiooni „Tüki hind”); sama id mitmel real → esimene.
        var prices = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var r in rows)
            if (r.UnitPrice > 0) prices.TryAdd(r.Id, r.UnitPrice + r.OpsPrice);
        var warnings = jobs.SelectMany(j => j.Warnings.Select(w => jobs.Count > 1 && j.BatchLabel.Length > 0 ? $"{j.BatchLabel}: {w}" : w)).ToList();
        return new MonitorErpExportData(jobs, prices, warnings);
    }

    /// <summary>2.7.33: puuduv aeg, kaal, kogus või materjal küsitakse enne faili või pakkumise tegemist (<see cref="MonitorDataGate"/>).</summary>
    private bool MonitorDataAccepted(IEnumerable<MonitorSheetJob> jobs)
    {
        if (MonitorDataGate.Confirm(Window.GetWindow(this), jobs)) return true;
        TxtStatus.Text = L("Monitori eksport katkestatud: mõnel real puudub aeg, kaal, kogus või materjal.",
            "Monitor export cancelled: some rows have no time, weight, quantity or material.");
        SetStatusKind(StatusKind.Warn);
        return false;
    }
}
