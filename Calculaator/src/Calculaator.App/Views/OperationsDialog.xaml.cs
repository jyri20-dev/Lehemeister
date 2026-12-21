using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace FinestSteelCalculator.App.Wpf.Views;

public partial class OperationsDialog : Window
{
    public List<PartOperation> Result { get; private set; } = new();

    private readonly List<OperationTemplate> _catalog = new();
    private readonly List<PartOperationRow> _ops = new();

    public OperationsDialog(string partName, List<PartOperation> existing)
    {
        InitializeComponent();

        var isAllTarget = string.Equals(partName, "Lisatöö kõigile", StringComparison.OrdinalIgnoreCase);
        Title = isAllTarget ? "Lisatööd kõigile" : "Lisatööd";
        TxtPartTitle.Text = isAllTarget ? partName : $"Detail: {partName}";

        LoadCatalog();

        // Lae olemasolevad tööd
        foreach (var op in existing)
            _ops.Add(new PartOperationRow(op));

        OpsGrid.ItemsSource = _ops;
        RefreshTotals();
    }

    // ── Kataloogi laadimine part_operations.json failist ─────────────────────

    private void LoadCatalog()
    {
        try
        {
            var path = Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "ConfigData", "part_operations.json");

            if (!File.Exists(path))
            {
                AddDefaultCatalog();
                CatalogList.ItemsSource = _catalog;   // enne jäi faili puudumisel kataloog tühjaks (ItemsSource määramata)
                return;
            }

            var items = JsonSerializer.Deserialize<List<JsonElement>>(
                File.ReadAllText(path)) ?? new();

            foreach (var item in items)
            {
                string code = item.TryGetProperty("code", out var c) ? c.GetString() ?? "" : "";
                string name = item.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                // Kiri v2 (Jüri 08.11): vana tarnitud WELD/PAINT – Monitoris neid töökeskusi pole; kasutaja oma kirjed jäävad.
                if (OperationCatalogRules.IsRetiredDefault(code, name)) continue;
                _catalog.Add(new OperationTemplate
                {
                    Code = code,
                    Name = name,
                    Unit = item.TryGetProperty("unit", out var u) ? u.GetString() ?? "" : "",
                    SetupMin = item.TryGetProperty("setup_min", out var s) && s.TryGetDouble(out var sv) ? sv : 0,
                    RunMin = item.TryGetProperty("run_min", out var r) && r.TryGetDouble(out var rv) ? rv : 0,
                });
            }
        }
        catch
        {
            _catalog.Clear();
            AddDefaultCatalog();
        }

        CatalogList.ItemsSource = _catalog;
    }

    /// <summary>Vaikekataloog (part_operations.json puudub või on vigane). WELD ja PAINT eemaldatud (kiri v2): Monitoris neid töökeskusi pole.</summary>
    private void AddDefaultCatalog()
    {
        _catalog.AddRange(new[]
        {
            new OperationTemplate { Code="PAINDE1",  Name="Painutus 1",       Unit="painet",  SetupMin=15, RunMin=0.35 },
            new OperationTemplate { Code="PAINDE2",  Name="Painutus 2",       Unit="painet",  SetupMin=15, RunMin=0.35 },
            new OperationTemplate { Code="KEERE",    Name="Keermestamine",    Unit="ava",     SetupMin=15, RunMin=0.25 },
            new OperationTemplate { Code="LIHV",     Name="Lihvimine",        Unit="tk",      SetupMin=15, RunMin=0.35 },
            new OperationTemplate { Code="KOMPL",    Name="Komplekteerimine", Unit="tk",      SetupMin=9,  RunMin=0.0  },
            new OperationTemplate { Code="ALLHANGE", Name="Allhange",         Unit="tk",      SetupMin=0,  RunMin=0.0  },
            new OperationTemplate { Code="LISATOO",  Name="Muu lisatöö",      Unit="tk",      SetupMin=15, RunMin=0.5  },
        });
    }

    // ── Lisa / eemalda ────────────────────────────────────────────────────────

    private void CatalogList_SelectionChanged(object s, SelectionChangedEventArgs e) { }

    private void BtnAdd_Click(object s, RoutedEventArgs e)
    {
        if (CatalogList.SelectedItem is not OperationTemplate tmpl) return;

        // Iga lisatöö on ühel detailil ühekordne toiming; detaili kogus määratakse kalkulatsioonis.
        var existing = _ops.FirstOrDefault(o => o.Code == tmpl.Code);
        if (existing != null)
        {
            OpsGrid.SelectedItem = existing;
            OpsGrid.Items.Refresh();
        }
        else
        {
            _ops.Add(new PartOperationRow
            {
                Code = tmpl.Code,
                Name = tmpl.Name,
                Unit = tmpl.Unit,
                Quantity = 1,
                UnitPrice = 0,
                RunMin = tmpl.RunMin,
                SetupMin = tmpl.SetupMin,
            });
            OpsGrid.Items.Refresh();
        }

        RefreshTotals();
    }

    private void BtnRemove_Click(object s, RoutedEventArgs e)
    {
        if (OpsGrid.SelectedItem is PartOperationRow row)
        {
            _ops.Remove(row);
            OpsGrid.Items.Refresh();
            RefreshTotals();
        }
    }

    private void RefreshTotals()
    {
        // Vana projekti lisatöö kogus (≠ 1) korrutab hinda ja aega nähtamatult: näita seda ainult siis, kui seda on.
        ColQuantity.Visibility = _ops.Any(o => o.Quantity != 1) ? Visibility.Visible : Visibility.Collapsed;
        double total = _ops.Sum(o => o.TotalPrice);
        double time = _ops.Sum(o => o.RunMin * o.Quantity + o.SetupMin);
        TxtOpsTotal.Text = $"{total:0.00} EUR";
        TxtOpsTime.Text = $"{time:0.0} min";
    }

    // ── Salvesta / tühista ────────────────────────────────────────────────────

    private void BtnSave_Click(object s, RoutedEventArgs e)
    {
        Result = _ops.Select(o => new PartOperation
        {
            Code = o.Code,
            Name = o.Name,
            Unit = o.Unit,
            Quantity = o.Quantity,
            UnitPrice = o.UnitPrice,
            SetupMin = o.SetupMin,
            RunMin = o.RunMin,
        }).ToList();
        DialogResult = true;
        Close();
    }

    private void BtnCancel_Click(object s, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}

// ── Andmeklassid ──────────────────────────────────────────────────────────────

public class OperationTemplate
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string Unit { get; set; } = "";
    public double SetupMin { get; set; }
    public double RunMin { get; set; }
}

public class PartOperationRow
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string Unit { get; set; } = "";
    public int Quantity { get; set; } = 1;
    public double UnitPrice { get; set; }
    public double RunMin { get; set; }
    public double SetupMin { get; set; }

    public double TotalPrice => UnitPrice * Quantity;
    public string TotalPriceStr => $"{TotalPrice:0.00}";

    public PartOperationRow() { }
    public PartOperationRow(PartOperation op)
    {
        Code = op.Code; Name = op.Name; Unit = op.Unit;
        Quantity = op.Quantity; UnitPrice = op.UnitPrice;
        RunMin = op.RunMin; SetupMin = op.SetupMin;
    }
}
