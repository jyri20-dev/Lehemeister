using FinestSteelCalculator.Infrastructure.Persistence;
using System.IO;
using System.Reflection;
using System.Windows;

namespace FinestSteelCalculator.App.Wpf.Views;

public partial class AboutWindow : Window
{
    public static string Version => typeof(AboutWindow).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
        .InformationalVersion.Split('+')[0] ?? "2.7.15";

    public AboutWindow(string? language)
    {
        InitializeComponent();
        bool english = string.Equals(language, "en", StringComparison.OrdinalIgnoreCase);
        VersionText.Text = english ? $"Version {Version}" : $"Versioon {Version}";

        if (english)
        {
            Title = "About Calculaator";
            OverviewTab.Header = "Overview";
            ChangesTab.Header = "Release notes";
            PurposeTitle.Text = "What the program does";
            PurposeText.Text = "Calculaator estimates sheet metal cutting jobs and arranges parts on sheets. " +
                "It manages materials, machines, customers and pricing; imports CAD drawings; estimates material " +
                "use and cutting time; and exports quotes, reports and layouts.";
            WorkflowTitle.Text = "Workflow";
            WorkflowText.Text = "1. Select a material, thickness and machine; import and check part dimensions.\n" +
                "2. Set quantities and calculate a price.\n" +
                "3. Choose sheet sizes, create or edit the nesting layout.\n" +
                "4. Review the result and export XLSX, PDF or production DXF as appropriate.\n\n" +
                "A PDF drawing represented by an estimate-only dimension model is not a production cutting contour.";
            AuthorText.Text = "Author: Jüri Vahter";
            CloseButton.Content = "Close";
        }
        else
        {
            PurposeText.Text = "Calculaator aitab hinnastada lehtmetalli lõiketöid ja paigutada detaile lehtedele. " +
                "Programmis saab hallata materjale, masinaid, kliente ja hindu, importida CAD-jooniseid, " +
                "arvutada materjalikulu ning lõikeaega ja väljastada pakkumisi, aruandeid ja paigutusi.";
            WorkflowText.Text = "1. Vali materjal, paksus ja masin; impordi ja kontrolli detailide mõõdud.\n" +
                "2. Määra kogused ja arvuta hind.\n" +
                "3. Vali lehemõõdud ning arvuta või muuda nestingu paigutust.\n" +
                "4. Kontrolli tulemust ning ekspordi vajaduse järgi XLSX, PDF või tootmise DXF.\n\n" +
                "PDF-ist tehtud hinnanguline mõõdumudel ei ole tootmiseks sobiv lõikekontuur.";
        }

        // STEP-import: kolmanda osapoole märkus valikulise STEP-komponendi kohta (OCCT / OCP litsentsid).
        ThirdPartyText.Text = Services.UiLanguage.Translate(Services.UiLanguage.AboutThirdPartyStep, english ? "en" : "et");

        string changelogPath = Path.Combine(WorkspacePaths.Assets, "MUUDATUSTE_LOGI.md");
        try
        {
            ChangesText.Text = File.Exists(changelogPath)
                ? File.ReadAllText(changelogPath)
                : english ? "Release notes are not included in this installation." : "Muudatuste logi puudub sellest paigaldusest.";
        }
        catch (IOException)
        {
            ChangesText.Text = english ? "Release notes could not be opened." : "Muudatuste logi ei saanud avada.";
        }
        catch (UnauthorizedAccessException)
        {
            ChangesText.Text = english ? "Access to release notes was denied." : "Muudatuste logi avamiseks puudub ligipääs.";
        }
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();
}
