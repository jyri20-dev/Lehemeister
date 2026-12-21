using System.Diagnostics;
using System.Windows;
using FinestSteelCalculator.Infrastructure.Persistence;
namespace FinestSteelCalculator.App.Wpf.Views;
public partial class StartupChoiceWindow : Window
{
    public string SelectedMode { get; private set; }="";
    public StartupChoiceWindow(){InitializeComponent();try{var config=SharedServerClient.ReadConfig();if(config.Mode!="local")ServerUrl.Text=config.Url;else Status.Text="Brauserivaate jaoks seadista peaarvuti või sisesta selle aadress.";}catch(Exception ex){Status.Text=ex.Message;}}
    void Desktop_Click(object sender,RoutedEventArgs e){SelectedMode="desktop";DialogResult=true;}
    void Browser_Click(object sender,RoutedEventArgs e)
    {
        try{if(!Uri.TryCreate(ServerUrl.Text.Trim(),UriKind.Absolute,out var uri)||uri.UserInfo.Length>0||uri.Query.Length>0||uri.Fragment.Length>0||(uri.Scheme!="https" && !(uri.Scheme=="http" && uri.IsLoopback)))throw new ArgumentException("Sisesta HTTPS-aadress, näiteks https://TOOTMINE-PC:5089/.");
            Process.Start(new ProcessStartInfo(uri.GetLeftPart(UriPartial.Authority)+"/"){UseShellExecute=true});SelectedMode="web";DialogResult=true;
        }catch(Exception ex){Status.Text="Brauserit ei saanud avada: "+ex.Message;}
    }
}
