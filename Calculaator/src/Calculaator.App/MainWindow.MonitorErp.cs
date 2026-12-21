using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.App.Wpf.Views;
using FinestSteelCalculator.Infrastructure.Integrations;
using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;

using MessageBox = FinestSteelCalculator.App.Wpf.Services.LocalizedMessageBox;

namespace FinestSteelCalculator.App.Wpf
{
    /// <summary>
    /// Monitor ERP otseühendus: Ekspordi menüü „Saada Monitori (pakkumine)…” ja Seadete vahekaart „Monitor ERP” (MonitorErpTab).
    /// Read tulevad samast tööst mis Monitori XLSX (NestPage.PrepareMonitorErpExport → MonitorErpRowMapping); seadistamata ühenduse
    /// korral avaneb seadete vahekaart.
    /// </summary>
    public partial class MainWindow
    {
        private async void MenuSendToMonitor_Click(object sender, RoutedEventArgs e)
        {
            string caption = Tr("Saada Monitori", "Send to Monitor");
            MonitorErpSettings settings;
            try { settings = MonitorErpSettingsStore.Read(); }
            catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or CryptographicException
                                           or FormatException or PlatformNotSupportedException)
            {
                MessageBox.Show(this, Tr("Monitori ühenduse seadeid ei saanud lugeda: ", "Could not read the Monitor connection settings: ") + ex.Message,
                    caption, MessageBoxButton.OK, MessageBoxImage.Error);
                await OpenMonitorErpSettingsAsync();
                return;
            }
            if (!settings.IsConfigured)
            {
                MessageBox.Show(this, Tr("Monitori ühendus on seadistamata. Sisesta Seadetes server, ettevõtte number, kasutaja ja parool ning vajuta „Testi ühendust”.",
                        "The Monitor connection is not set up. Enter the server, company number, user and password in Settings and press „Test connection”."),
                    caption, MessageBoxButton.OK, MessageBoxImage.Information);
                await OpenMonitorErpSettingsAsync();
                return;
            }

            var export = _nestPage.PrepareMonitorErpExport();
            if (export == null) return;
            var lines = MonitorErpRowMapping.FromJobs(export.Jobs, id => export.UnitPrices.TryGetValue(id, out double price) ? price : 0);
            string client = string.IsNullOrWhiteSpace(CbClientNav.Text) ? SharedState.SelectedClientName : CbClientNav.Text;

            var outcome = MonitorQuoteDialog.Show(this, settings, lines, client.Trim(), export.Warnings);
            if (outcome == null)
            {
                TxtStatus.Text = Tr("Monitori saatmine katkestatud.", "Sending to Monitor cancelled.");
                return;
            }
            var quote = outcome.Quote;
            string number = quote.QuoteNumber ?? Tr($"id {quote.QuoteId}", $"id {quote.QuoteId}");
            string created = quote.CreatedPartNumbers.Count > 0
                ? Tr($", loodi {quote.CreatedPartNumbers.Count} uut artiklit", $", {quote.CreatedPartNumbers.Count} new parts created") : "";
            TxtStatus.Text = Tr($"Monitori pakkumine {number} loodud: {outcome.Customer.Label}, {outcome.RowCount} rida{created}.",
                $"Monitor quote {number} created: {outcome.Customer.Label}, {outcome.RowCount} rows{created}.");
            AppLogger.Log("Monitor", $"Pakkumine loodud: nr {quote.QuoteNumber ?? "?"}, id {quote.QuoteId}, klient {outcome.Customer.Code} ({outcome.Customer.Id}), "
                + $"{outcome.RowCount} rida, uued artiklid: {(quote.CreatedPartNumbers.Count > 0 ? string.Join(", ", quote.CreatedPartNumbers) : "-")}, "
                + $"server {MonitorErpUrls.NormalizeHost(settings.Host)}:{settings.Port}/{settings.CompanyNumber}, kasutaja {settings.Username}");
            MessageBox.Show(this, quote.QuoteNumber != null
                    ? Tr($"Monitori pakkumine nr {quote.QuoteNumber} on loodud (klient {outcome.Customer.Label}, {outcome.RowCount} rida{created}).",
                        $"Monitor quote no. {quote.QuoteNumber} was created (customer {outcome.Customer.Label}, {outcome.RowCount} rows{created}).")
                    : Tr($"Monitori pakkumine on loodud (id {quote.QuoteId}), kuid selle numbrit ei õnnestunud lugeda – vaata Monitoris.",
                        $"The Monitor quote was created (id {quote.QuoteId}), but its number could not be read – check in Monitor."),
                caption, MessageBoxButton.OK, MessageBoxImage.Information);
            _nestPage.OfferConsumeStockRemnants(export.Jobs.SelectMany(j => j.Sheets));   // Jüri 10.11 (jäägiladu): kasutatud laojäägid kasutatuks
        }

        private async void MonitorErpSettings_Click(object sender, RoutedEventArgs e) => await OpenMonitorErpSettingsAsync();

        /// <summary>Seaded → vahekaart „Monitor ERP” (valitakse sisu järgi, mitte indeksi järgi – teised vahekaardid võivad lisanduda).</summary>
        private async Task OpenMonitorErpSettingsAsync()
        {
            EnterSettingsMode();
            var page = _settingsEditor ??= new SettingsPage(_settingsRepo);
            await page.FlushSettingsAsync();
            var tab = page.SettingsTabs.Items.OfType<TabItem>().FirstOrDefault(t => t.Content is Views.Settings.MonitorErpTab);
            if (tab != null) page.SettingsTabs.SelectedItem = tab;
            SetActivePage(null, Views.Settings.MonitorErpTab.TabHeader, page);
        }
    }
}
