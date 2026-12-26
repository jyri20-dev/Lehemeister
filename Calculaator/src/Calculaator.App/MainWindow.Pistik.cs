using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.App.Wpf.Views;
using FinestSteelCalculator.Infrastructure.Integrations;
using FinestSteelCalculator.Infrastructure.Services;
using System.IO;
using System.Security.Cryptography;
using System.Windows;

using MessageBox = FinestSteelCalculator.App.Wpf.Services.LocalizedMessageBox;

namespace FinestSteelCalculator.App.Wpf
{
    /// <summary>
    /// 2.7.36 Pistik: Ekspordi menüü „Pistik: artiklid ja operatsioonid Monitori…”. Sisend on sama töö, millest tehakse Monitori XLSX
    /// (NestPage.PrepareMonitorErpExport → MonitorSheetWriter.ToPistikInput); ühendus on Seadete vahekaardilt „Monitor ERP”.
    /// </summary>
    public partial class MainWindow
    {
        private async void MenuPistik_Click(object sender, RoutedEventArgs e)
        {
            string caption = "Pistik";
            MonitorErpSettings monitor;
            PistikSettings pistik;
            try
            {
                monitor = MonitorErpSettingsStore.Read();
                pistik = PistikSettingsStore.Read();
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or CryptographicException
                                           or FormatException or PlatformNotSupportedException)
            {
                MessageBox.Show(this, Tr("Monitori või Pistiku seadeid ei saanud lugeda: ", "Could not read the Monitor or Pistik settings: ") + ex.Message,
                    caption, MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            if (!monitor.IsConfigured)
            {
                MessageBox.Show(this, Tr("Monitori ühendus on seadistamata. Sisesta Seadetes server, ettevõtte number (testkeskkond nt 001_1.1), kasutaja ja parool ning vajuta „Testi ühendust”.",
                        "The Monitor connection is not set up. Enter the server, company number (test environment e.g. 001_1.1), user and password in Settings and press „Test connection”."),
                    caption, MessageBoxButton.OK, MessageBoxImage.Information);
                await OpenMonitorErpSettingsAsync();
                return;
            }

            var export = _nestPage.PrepareMonitorErpExport();
            if (export == null) return;
            var input = MonitorSheetWriter.ToPistikInput(export.Jobs);
            input.Notes.InsertRange(0, export.Warnings);
            string client = string.IsNullOrWhiteSpace(CbClientNav.Text) ? SharedState.SelectedClientName : CbClientNav.Text;

            var closedView = PistikDialog.Show(this, monitor, pistik, input, client.Trim());
            var outcome = closedView.Sent;
            // Katkenud saatmised jätsid Monitori pakkumise ja võib-olla artikleid: sellest peab jääma jälg ka põhiaknasse – ka siis, kui hilisem katse õnnestus.
            string left = "";
            var leftBehind = closedView.Failures.Where(f => f.QuoteId > 0).ToList();
            if (leftBehind.Count > 0)
            {
                string quotes = string.Join(", ", leftBehind.Select(f => "id " + f.QuoteId));
                var articles = leftBehind.SelectMany(f => f.CreatedArticles).ToList();
                left = Tr($"Katkenud saatmisest jäi Monitori pakkumine {quotes}" + (articles.Count > 0 ? $" ja artiklid {string.Join(", ", articles)}" : "") + " – vaata need Monitoris üle.",
                    $"An interrupted send left quote {quotes}" + (articles.Count > 0 ? $" and parts {string.Join(", ", articles)}" : "") + " in Monitor – check them there.");
                AppLogger.Log("Pistik", left);
            }
            if (left.Length == 0 && closedView.Failures.Any(f => f.Uncertain))
            {
                left = Tr("Katkenud saatmisel Monitor ei vastanud: ei ole teada, kas pakkumine loodi – kontrolli Monitorist.",
                    "During an interrupted send Monitor did not answer: it is not known whether the quote was created – check in Monitor.");
                AppLogger.Log("Pistik", left);
            }
            if (outcome == null)
            {
                TxtStatus.Text = left.Length > 0 ? "Pistik: " + left : Tr("Pistik: Monitori ei saadetud.", "Pistik: nothing was sent to Monitor.");
                return;
            }
            string number = outcome.Result.QuoteNumber ?? $"id {outcome.Result.QuoteId}";
            TxtStatus.Text = Tr($"Pistik: pakkumine {number} loodud, {outcome.PartCount} artiklit ({outcome.Customer.Label}, ettevõte {monitor.CompanyNumber}).",
                $"Pistik: quote {number} created, {outcome.PartCount} parts ({outcome.Customer.Label}, company {monitor.CompanyNumber}).") + (left.Length > 0 ? " " + left : "");
            // Testkeskkonda saatmine on proov: päris jäägiladu ei puututa.
            if (!MonitorErpUrls.IsCopyDatabase(monitor.CompanyNumber))
                _nestPage.OfferConsumeStockRemnants(export.Jobs.SelectMany(j => j.Sheets));
        }
    }
}
