using FinestSteelCalculator.App.Wpf.Common;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Infrastructure.Services;
using System.Windows;
using System.Windows.Controls;

using MessageBox = FinestSteelCalculator.App.Wpf.Services.LocalizedMessageBox;

namespace FinestSteelCalculator.App.Wpf.Views;

public partial class TubeCalculatorPage : Page
{
    private TubeDefinition _tube = new();
    private bool _loading;

    public TubeCalculatorPage()
    {
        _loading = true;
        InitializeComponent();
        _tube.Cuts.Add(new TubeCut { Name = "Lõige 1", LengthMm = 500, Quantity = 4 });
        _tube.Cuts.Add(new TubeCut { Name = "Lõige 2", LengthMm = 300, Quantity = 6 });
        _tube.Cuts.Add(new TubeCut { Name = "Lõige 3", LengthMm = 200, Quantity = 10 });
        CutGrid.ItemsSource = _tube.Cuts;
        Loaded += (_, _) => RecalcAll();
        _loading = false;
    }

    // ─── Profiili vahetus ────────────────────────────────────────────────

    private void CbProfile_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (PanelRound == null) return;
        var tag = (CbProfile.SelectedItem as ComboBoxItem)?.Tag as string ?? "Round";
        PanelRound.Visibility = tag == "Round" ? Visibility.Visible : Visibility.Collapsed;
        PanelRect.Visibility = tag != "Round" ? Visibility.Visible : Visibility.Collapsed;
        _tube.Profile = tag switch
        {
            "Square" => TubeProfile.Square,
            "Rectangular" => TubeProfile.Rectangular,
            _ => TubeProfile.Round
        };
        RecalcAll();
    }

    // ─── Parameetrite muutus ─────────────────────────────────────────────

    private void ParamChanged(object sender, TextChangedEventArgs e)
    {
        if (_loading) return;
        ReadParams();
        RecalcAll();
    }

    private void ReadParams()
    {
        // Vigane väli jääb punaseks; arvutus kasutab siis vaikeväärtust (tulemust ei saadeta edasi).
        static double D(TextBox tb, double def = 0) =>
            InputFeedback.Number(tb, out var v, $"Peab olema positiivne arv mm; praegu arvutatakse väärtusega {def:0.##}.", x => x > 0, "mm") ? v : def;

        _tube.OuterDiameterMm = D(TxtDiameter, 60);
        _tube.WidthMm = D(TxtTubeWidth, 60);
        _tube.HeightMm = D(TxtTubeHeight, 40);
        _tube.WallThicknessMm = Math.Max(0.5, D(TxtWall, 3));
        _tube.LengthMm = Math.Max(100, D(TxtTubeLength, 6000));
    }

    private void RecalcAll()
    {
        if (TxtUnwrapWidth == null) return;
        ReadParams();

        double unwrap = TubeService.ComputeUnwrapWidth(_tube);
        double density = InputFeedback.Number(TxtDensity, out var d,
            "Tihedus peab olema positiivne arv g/cm³ (nt 7,85); praegu arvutatakse väärtusega 7,85.", x => x > 0, "g/cm³") ? d : 7.85;
        double kgPerM = TubeService.ComputeWeightKgPerMeter(_tube, density);
        double totalKg = kgPerM * _tube.LengthMm / 1000.0;

        _tube.UnwrapWidthMm = Math.Round(unwrap, 2);

        TxtUnwrapWidth.Text = $"{unwrap:F2} mm";
        TxtWeightPerMeter.Text = $"{kgPerM:F3} kg/m";
        TxtTotalWeight.Text = $"{totalKg:F2} kg";

        // Ristlõike pindala (ligikaudselt, cm²)
        double outerArea = _tube.Profile == TubeProfile.Round
            ? Math.PI / 4.0 * Math.Pow(_tube.OuterDiameterMm / 10.0, 2)
            : (_tube.WidthMm / 10.0 * _tube.HeightMm / 10.0);
        double innerD = _tube.OuterDiameterMm - 2 * _tube.WallThicknessMm;
        double innerArea = _tube.Profile == TubeProfile.Round
            ? Math.PI / 4.0 * Math.Pow(Math.Max(0, innerD) / 10.0, 2)
            : ((_tube.WidthMm - 2 * _tube.WallThicknessMm) / 10.0 *
               (_tube.HeightMm - 2 * _tube.WallThicknessMm) / 10.0);
        TxtCrossSection.Text = $"{Math.Max(0, outerArea - innerArea):F3} cm²";
    }

    // ─── Cut list ────────────────────────────────────────────────────────

    private void BtnAddCut_Click(object sender, RoutedEventArgs e)
    {
        _tube.Cuts.Add(new TubeCut
        {
            Name = $"Lõige {_tube.Cuts.Count + 1}",
            LengthMm = 200,
            Quantity = 1,
            AngleDeg = 90
        });
        CutGrid.ItemsSource = null;
        CutGrid.ItemsSource = _tube.Cuts;
    }

    private void BtnRemoveCut_Click(object sender, RoutedEventArgs e)
    {
        if (CutGrid.SelectedItem is TubeCut cut)
        {
            _tube.Cuts.Remove(cut);
            CutGrid.ItemsSource = null;
            CutGrid.ItemsSource = _tube.Cuts;
        }
    }

    private void BtnOptimize_Click(object sender, RoutedEventArgs e)
    {
        ReadParams();
        if (_tube.Cuts.Count == 0)
        {
            MessageBox.Show("Lisa esmalt lõigud!", "Toru kalkulaator",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var result = TubeService.OptimizeCutList(_tube, gapMm: 2.0, endCutMm: 5.0);

        TxtResultTubeCount.Text = result.TubeCount.ToString();
        TxtResultUtil.Text = $"{result.UtilizationPct:F1}%";
        TxtResultScrap.Text = $"{result.TotalScrapMm:F0}";
        TxtResultCutCount.Text = _tube.Cuts.Sum(c => c.Quantity).ToString();

        // Näita tulemust
        var remainders = result.BarRemainders.Select((r, i) => $"Toru {i + 1}: {r:F0} mm jääb");
        MessageBox.Show(
            $"Optimeerimistulemus:\n" +
            $"Torude arv: {result.TubeCount}\n" +
            $"Kasutegur: {result.UtilizationPct:F1}%\n" +
            $"Kogujääk: {result.TotalScrapMm:F0} mm\n\n" +
            string.Join("\n", remainders),
            "Cut List Optimiseerimine",
            MessageBoxButton.OK, MessageBoxImage.Information);
    }
}
