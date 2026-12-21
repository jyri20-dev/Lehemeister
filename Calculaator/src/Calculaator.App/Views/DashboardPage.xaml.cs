using System.Windows.Controls;

namespace FinestSteelCalculator.App.Wpf.Views;

public partial class DashboardPage : Page
{
    private void OpenSection_Click(object sender, System.Windows.RoutedEventArgs e)
    {
        if (sender is Button { Tag: string section } && System.Windows.Window.GetWindow(this) is MainWindow window)
            window.OpenDashboardSection(section);
    }
    public DashboardPage()
    {
        InitializeComponent();
        // Versioonisilt tuleb samast allikast kui MainWindow ja AboutWindow (assembly versioon), mitte XAML-i kõvakodeeritud tekstist.
        TxtVersionBadge.Text = $"v{AboutWindow.Version}";
        // Reload live stats every time page is shown
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) UpdateLiveStats();
        };
        Loaded += (_, _) => UpdateLiveStats();
    }

    private void UpdateLiveStats()
    {
        // Update live stats if the XAML elements exist
        try
        {
            BrandTitle.Text = string.IsNullOrWhiteSpace(SharedState.Settings.CompanyName)
                ? "Calculaator" : SharedState.Settings.CompanyName;
            int rows   = SharedState.CalcRows.Count;
            int sheets = SharedState.NestSheets.Count;
            int mats   = SharedState.Materials.Count;
            int mach   = SharedState.Machines.Count;

            // Try to find stat elements by name and update them
            // (Elements defined in XAML with x:Name)
            if (FindName("TxtLiveRows")   is System.Windows.Controls.TextBlock tr) tr.Text = rows.ToString();
            if (FindName("TxtLiveSheets") is System.Windows.Controls.TextBlock ts) ts.Text = sheets.ToString();
            if (FindName("TxtLiveMats")   is System.Windows.Controls.TextBlock tm) tm.Text = mats.ToString();
            if (FindName("TxtLiveMach")   is System.Windows.Controls.TextBlock tc) tc.Text = mach.ToString();
        }
        catch { /* ignore if elements not present */ }
    }
}
