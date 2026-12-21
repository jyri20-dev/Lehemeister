using System.Windows;
using FinestSteelCalculator.Infrastructure.Licensing;
namespace FinestSteelCalculator.App.Wpf.Views;
public partial class LicenseActivationWindow : Window
{
    public LicenseActivationWindow(){InitializeComponent();LicenseFrame.Navigate(new LicensePage());Status.Text=LicenseStore.Status().Message;}
    void Continue_Click(object sender,RoutedEventArgs e){try{var result=LicenseStore.Status();Status.Text=result.Message;if(result.Valid)DialogResult=true;}catch(Exception ex){Status.Text=ex.Message;}}
}
