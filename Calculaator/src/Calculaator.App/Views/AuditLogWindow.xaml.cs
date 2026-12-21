using System.Text.Json;
using System.Windows;

namespace FinestSteelCalculator.App.Wpf.Views;

public partial class AuditLogWindow : Window
{
    private readonly object _logData;

    public AuditLogWindow(string partName, string metaLine, List<AuditStep> steps, object logData)
    {
        InitializeComponent();
        _logData = logData;
        TxtPartName.Text = partName;
        TxtMeta.Text     = metaLine;
        StepsGrid.ItemsSource = steps;

        // Summary in footer
        var total = steps.LastOrDefault();
        TxtSummary.Text = total != null
            ? $"Koguhind: {total.Result}  ·  {steps.Count} sammu"
            : $"{steps.Count} sammu";
    }

    private void BtnClose_Click(object s, RoutedEventArgs e) => Close();
}

public class AuditStep
{
    public int    Nr       { get; set; }
    public string Label    { get; set; } = "";
    public string Rule     { get; set; } = "";
    public string Result   { get; set; } = "";
    public bool   IsTotal  { get; set; }
}
