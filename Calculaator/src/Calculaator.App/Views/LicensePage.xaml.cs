using System.Windows;
using System.IO;
using Microsoft.Win32;
using System.Windows.Controls;
using FinestSteelCalculator.Infrastructure.Licensing;
using FinestSteelCalculator.App.Wpf.Services;
namespace FinestSteelCalculator.App.Wpf.Views;
public partial class LicensePage : Page
{
    bool nasBusy;
    public LicensePage() { InitializeComponent(); try { Device.Text=LicenseStore.DeviceId; Token.Text=LicenseStore.Read(); Email.Text=LicenseStore.ReadEmail(); Status.Text=LicenseStore.Status().Message;var pending=NasLicenseClient.Read();if(pending!=null){NasServer.Text=pending.Server;if(string.IsNullOrWhiteSpace(Email.Text))Email.Text=pending.Email;} } catch(Exception e) { Status.Text=e.Message; } }
    async void NasRequest_Click(object sender,RoutedEventArgs e){
        if(nasBusy)return;nasBusy=true;
        try{await NasLicenseClient.Request(NasServer.Text,Email.Text);Status.Text="Taotlus saadetud NAS-i. Haldur kinnitab selle veebihalduses. Seejärel vajuta „Kontrolli NAS-i vastust“.";}
        catch(Exception ex){Status.Text=ex.Message;}finally{nasBusy=false;}
    }
    async void NasCheck_Click(object sender,RoutedEventArgs e){
        if(nasBusy)return;nasBusy=true;
        try{var result=await NasLicenseClient.Check(NasServer.Text);Status.Text=result.Message;if(result.Token!=null){Token.Text=result.Token;Email.Text=result.Email;_=NasLicenseClient.Heartbeat(UsageTelemetry.AppVersion);}}
        catch(Exception ex){Status.Text=ex.Message;}finally{nasBusy=false;}
    }
    void NasOpen_Click(object sender,RoutedEventArgs e){
        try{var uri=NasLicenseClient.Endpoint(NasServer.Text,"/");System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(uri.AbsoluteUri){UseShellExecute=true});}
        catch(Exception ex){Status.Text=ex.Message;}
    }
    void Import_Click(object sender,RoutedEventArgs e)
    {
        try{var dialog=new OpenFileDialog{Filter="Calculaatori litsents (*.callicense)|*.callicense"};if(dialog.ShowDialog()!=true)return;
            if(new FileInfo(dialog.FileName).Length>65536)throw new ArgumentException("Litsentsifail on liiga suur.");
            var file=LicenseActivationFile.Read(File.ReadAllText(dialog.FileName));Email.Text=file.Email;Token.Text=file.Token;
            LicenseStore.Save(file.Token,file.Email);Status.Text=LicenseStore.Status().Message;
            Connected();
        }catch(Exception ex){Status.Text=ex.Message;}
    }
    void Save_Click(object sender,RoutedEventArgs e) { try { LicenseStore.Save(Token.Text,Email.Text); Status.Text=LicenseStore.Status().Message; Connected(); } catch(Exception ex) { Status.Text=ex.Message; } }
    /// <summary>Jüri 09.11: pärast litsentsi salvestamist jäetakse NAS-i aadress meelde ja saadetakse kohe teade (taustal, vaikselt).</summary>
    void Connected() { NasLicenseClient.RememberServer(NasServer.Text); _=NasLicenseClient.Heartbeat(UsageTelemetry.AppVersion); }
}
