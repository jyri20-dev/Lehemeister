using FinestSteelCalculator.App.Wpf.Views;
using System.Windows;
using System.Windows.Controls;

namespace FinestSteelCalculator.App.Wpf
{
    /// <summary>
    /// Jüri 28.10: Abi → „Ettepanekud ja soovid…” (SuggestionsWindow) ja Seadete vahekaart „Kasutusandmed” (UsageDataTab). Lehtede vahetus
    /// läheb kasutusandmetesse SetActivePage kaudu (UsageTelemetry.Page).
    /// </summary>
    public partial class MainWindow
    {
        private void MenuSuggestions_Click(object sender, RoutedEventArgs e) => SuggestionsWindow.ShowFor(this);

        private async void UsageDataSettings_Click(object sender, RoutedEventArgs e) => await OpenUsageDataSettingsAsync();

        /// <summary>Seaded → vahekaart „Kasutusandmed” (valitakse sisu järgi, mitte indeksi järgi).</summary>
        private async Task OpenUsageDataSettingsAsync()
        {
            EnterSettingsMode();
            var page = _settingsEditor ??= new SettingsPage(_settingsRepo);
            await page.FlushSettingsAsync();
            var tab = page.SettingsTabs.Items.OfType<TabItem>().FirstOrDefault(t => t.Content is Views.Settings.UsageDataTab);
            if (tab != null) page.SettingsTabs.SelectedItem = tab;
            SetActivePage(null, Views.Settings.UsageDataTab.TabHeader, page);
        }
    }
}
