using FinestSteelCalculator.App.Wpf.Common;
using FinestSteelCalculator.Core.Models;
using System.Windows;

using MessageBox = FinestSteelCalculator.App.Wpf.Services.LocalizedMessageBox;

namespace FinestSteelCalculator.App.Wpf.Views;

/// <summary>
/// Dialoog käsitsi detaili lisamiseks nestingusse (või kalkulatsiooni).
/// Kasutamine:
///   var dlg = new AddManualPartDialog { Owner = this };
///   if (dlg.ShowDialog() == true)
///       var part = dlg.ResultPart;
/// </summary>
public partial class AddManualPartDialog : Window
{
    public Part? ResultPart { get; private set; }

    /// <param name="selectedThicknessMm">Kalkulatsioonis operaatori valitud paksus (eeltäide); puudumisel jääb väli tühjaks – 2.7.28:
    /// programm ei paku paksust ise (varem „3”).</param>
    public AddManualPartDialog(double? selectedThicknessMm = null)
    {
        InitializeComponent();
        if (selectedThicknessMm is > 0)
            TxtThickness.Text = selectedThicknessMm.Value.ToString("0.###", System.Globalization.CultureInfo.CurrentCulture);
        Loaded += (_, _) => TxtName.Focus();
    }

    private void BtnOk_Click(object sender, RoutedEventArgs e)
    {
        if (!TryBuild(out var part, out var error))
        {
            MessageBox.Show(error, "Sisestamisviga",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        ResultPart = part;
        DialogResult = true;
    }

    private void BtnCancel_Click(object sender, RoutedEventArgs e)
        => DialogResult = false;

    private bool TryBuild(out Part? part, out string error)
    {
        part = null; error = string.Empty;
        // Arvud loetakse Windowsi keelest sõltumata ("2,5" = "2.5"); vigane väli märgitakse punaseks.
        if (!InputFeedback.Number(TxtWidth, out double w, "Laius peab olema positiivne arv.", v => v > 0, "mm"))
        { error = "Laius peab olema positiivne arv."; return false; }
        if (!InputFeedback.Number(TxtHeight, out double h, "Kõrgus peab olema positiivne arv.", v => v > 0, "mm"))
        { error = "Kõrgus peab olema positiivne arv."; return false; }
        if (!InputFeedback.Number(TxtThickness, out double t, "Paksus peab olema positiivne arv.", v => v > 0, "mm"))
        { error = "Paksus peab olema positiivne arv."; return false; }
        if (!InputFeedback.Integer(TxtQuantity, out int qty, "Kogus peab olema positiivne täisarv.", n => n > 0))
        { error = "Kogus peab olema positiivne täisarv."; return false; }

        // Tühi läbistuste arv = 1; vigane arv on viga (varem asendati vaikselt 1-ga).
        int pierces = 1;
        if (string.IsNullOrWhiteSpace(TxtPierces.Text))
            InputFeedback.Clear(TxtPierces);
        else if (!InputFeedback.Integer(TxtPierces, out pierces, "Läbistuste arv peab olema täisarv ≥ 0; tühi = 1.", n => n >= 0))
        { error = "Läbistuste arv peab olema täisarv ≥ 0 (tühi = 1)."; return false; }

        // Tühi või 0 = ristküliku perimeeter; vigane arv on viga (varem asendati see vaikselt, mõjutab lõikeaega).
        double perim = 0;
        if (string.IsNullOrWhiteSpace(TxtPerimeter.Text))
            InputFeedback.Clear(TxtPerimeter);
        else if (!InputFeedback.Number(TxtPerimeter, out perim, "Perimeeter peab olema arv ≥ 0 mm; tühi või 0 = automaatne.", v => v >= 0, "mm"))
        { error = "Perimeeter peab olema arv ≥ 0 mm (tühi või 0 = arvutatakse ristkülikust)."; return false; }
        if (perim <= 0)
            perim = 2 * (w + h); // Riskülikust automaatne perimeetreet

        part = new Part
        {
            Id = Guid.NewGuid().ToString("N")[..8],
            Name = string.IsNullOrWhiteSpace(TxtName.Text)
                          ? "Detail" : TxtName.Text.Trim(),
            WidthMm = Math.Round(w, 2),
            HeightMm = Math.Round(h, 2),
            ThicknessMm = Math.Round(t, 2),
            Quantity = qty,
            PerimeterMm = Math.Round(perim, 2),
            PierceCount = Math.Max(1, pierces),
            SourceType = "Manual",
        };
        part.SourceMeta["note"] = TxtNote.Text.Trim();

        // Loo lihtne ristkülikukujuline outline (4 punkti)
        part.Outlines.Add(new List<Point2D>
        {
            new(0, 0),
            new(w, 0),
            new(w, h),
            new(0, h),
            new(0, 0),
        });

        return true;
    }
}
