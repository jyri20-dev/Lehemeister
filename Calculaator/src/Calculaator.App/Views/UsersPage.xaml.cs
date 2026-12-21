using System.Windows;
using System.Windows.Controls;
using FinestSteelCalculator.Infrastructure.Persistence;
namespace FinestSteelCalculator.App.Wpf.Views;
public partial class UsersPage : Page
{
    SharedServerClient.UserView? _selected;
    public UsersPage() { InitializeComponent(); Loaded += async (_,_) => await Load(); }
    async Task Load() { try { UsersGrid.ItemsSource = await SharedServerClient.LoadUsersAsync(); Status.Text = "Kasutajad laaditud. Parooliräsisid ei kuvata."; } catch(Exception e) { Status.Text=e.Message; } }
    async void Refresh_Click(object sender,RoutedEventArgs e) => await Load();
    void SelectionChanged(object sender,SelectionChangedEventArgs e) { if (UsersGrid.SelectedItem is not SharedServerClient.UserView user) return; _selected=user; Username.Text=user.Username; Username.IsReadOnly=true; Role.SelectedIndex=user.Role=="admin"?1:0; EnabledUser.IsChecked=user.Enabled; Password.Clear(); }
    void New_Click(object sender,RoutedEventArgs e) { _selected=null; UsersGrid.SelectedItem=null; Username.Clear(); Username.IsReadOnly=false; Role.SelectedIndex=0; EnabledUser.IsChecked=true; Password.Clear(); }
    async void Save_Click(object sender,RoutedEventArgs e) { try { await SharedServerClient.SaveUserAsync(new(Username.Text,((ComboBoxItem)Role.SelectedItem).Tag.ToString()!,EnabledUser.IsChecked==true,Password.Password,_selected?.Revision??0)); Password.Clear(); _selected=null; await Load(); Status.Text="Kasutaja salvestatud. Parooli või õiguste muutmise järel peab kasutaja uuesti sisse logima."; } catch(Exception ex) { Status.Text=ex.Message; } }
}
