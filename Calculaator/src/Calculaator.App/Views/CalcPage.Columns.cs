using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using FinestSteelCalculator.App.Wpf.Services;

namespace FinestSteelCalculator.App.Wpf.Views;

public partial class CalcPage
{
    private HashSet<string> hiddenColumns=new(StringComparer.Ordinal);
    private static string ColumnPreferencesPath => Environment.GetEnvironmentVariable("CALCULAATOR_UI_COLUMNS")
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Calculaator","calc-columns.json");
    private string ColumnKey(DataGridColumn c) => c is DataGridBoundColumn bound && bound.Binding is Binding binding
        ? binding.Path?.Path??"column-"+PartsGrid.Columns.IndexOf(c) : "column-"+PartsGrid.Columns.IndexOf(c);
    private void LoadColumnPreferences()
    {
        try { if(File.Exists(ColumnPreferencesPath))hiddenColumns=new(JsonSerializer.Deserialize<string[]>(File.ReadAllText(ColumnPreferencesPath))??Array.Empty<string>(),StringComparer.Ordinal); }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or JsonException) { AppLogger.Log("UI","Veergude valikut ei saanud lugeda: "+ex.Message); }
        ApplyColumnPreferences();
    }
    private void ApplyColumnPreferences()
    {
        foreach(var c in PartsGrid.Columns)
            c.Visibility=hiddenColumns.Contains(ColumnKey(c))||(!SharedState.Settings.ShowPricing&&(c==ColUnitPrice||c==ColTotalPrice))?Visibility.Collapsed:Visibility.Visible;
    }
    private void SetColumnVisible(DataGridColumn c,bool visible)
    {
        if(visible)hiddenColumns.Remove(ColumnKey(c));else hiddenColumns.Add(ColumnKey(c));
        ApplyColumnPreferences();
        try
        {
            string path=ColumnPreferencesPath;Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path+".tmp",JsonSerializer.Serialize(hiddenColumns));File.Move(path+".tmp",path,true);
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException) { AppLogger.Log("UI","Veergude valikut ei saanud salvestada: "+ex.Message); }
    }
    private void BtnColumns_Click(object sender,RoutedEventArgs e)
    {
        var menu=new ContextMenu { PlacementTarget=BtnColumns,Placement=PlacementMode.Bottom };
        foreach(var column in PartsGrid.Columns)
        {
            var c=column;
            var item=new MenuItem { Header=Convert.ToString(c.Header),IsCheckable=true,IsChecked=c.Visibility==Visibility.Visible,
                StaysOpenOnClick=true,IsEnabled=SharedState.Settings.ShowPricing||(c!=ColUnitPrice&&c!=ColTotalPrice) };
            item.Click+=(_,_)=>SetColumnVisible(c,item.IsChecked);menu.Items.Add(item);
        }
        BtnColumns.ContextMenu=menu;menu.IsOpen=true;
    }
}
