using FinestSteelCalculator.Core.Common;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace FinestSteelCalculator.App.Wpf.Views.Settings;

/// <summary>Plokk 9: näidisarvutus <see cref="JobTime.Compute"/> kaudu elavalt (ei salvestu): sisend masin, materjal (tihedus),
/// paksus, W × H, kogus, leht; väljund kaal/tk, klassid, iga tegevuse minutid, masinaaeg, koguaeg. Nupud „Jüri näide 1” (T1 → 9,3 min)
/// ja „Jüri näide 2” (T2 → 53,0 min) panevad lehe 3000×1500.</summary>
public partial class CutTimeHumanFactorTab
{
    private readonly ObservableCollection<SampleLine> _sampleLines = new();
    private readonly ObservableCollection<SampleMaterial> _sampleMaterials = new();

    /// <summary>Näidise materjal: perekond (materials.json group) ja tihedus.</summary>
    public sealed record SampleMaterial(string Label, string Family, double Density);

    /// <summary>Näidisarvutuse rida (tekstid näitamiseks).</summary>
    public sealed record SampleLine(string Label, string Units, string ClassId, string Minutes, string PersonMinutes, string Note);

    private void FillSampleMaterials()
    {
        var keep = CbSampleMaterial.SelectedItem as SampleMaterial;
        _sampleMaterials.Clear();
        _sampleMaterials.Add(new SampleMaterial("AlMg3 – alumiinium (2,70 g/cm³)", "alumiinium", 2.7));
        _sampleMaterials.Add(new SampleMaterial("Must teras S235 (7,85 g/cm³)", "must_teras", 7.85));
        _sampleMaterials.Add(new SampleMaterial("Roostevaba 1.4301 (7,90 g/cm³)", "roostevaba", 7.9));
        foreach (var g in SharedState.Materials.Where(m => m != null && m.Density > 0 && !string.IsNullOrWhiteSpace(m.Group))
                     .GroupBy(m => (Group: m.Group.Trim(), Density: Math.Round(m.Density, 2))).OrderBy(g => g.Key.Group, StringComparer.Ordinal).ThenBy(g => g.Key.Density))
        {
            if (_sampleMaterials.Any(s => string.Equals(s.Family, g.Key.Group, StringComparison.OrdinalIgnoreCase) && Math.Abs(s.Density - g.Key.Density) < 0.005)) continue;
            _sampleMaterials.Add(new SampleMaterial($"{g.Key.Group} ({Fmt(g.Key.Density)} g/cm³)", g.Key.Group, g.Key.Density));
        }
        CbSampleMaterial.SelectedItem = keep != null ? _sampleMaterials.FirstOrDefault(s => s.Label == keep.Label) ?? _sampleMaterials[0] : _sampleMaterials[0];
    }

    private void ShowSampleDefaults() => SetSample(0, 2, 100, 100, 10, "3000x1500");

    private void SetSample(int materialIndex, double thickness, double w, double h, int qty, string sheet)
    {
        _loading++;
        try
        {
            CbSampleMaterial.SelectedIndex = materialIndex;
            TxtSampleThickness.Text = Field(thickness);
            TxtSampleW.Text = Field(w);
            TxtSampleH.Text = Field(h);
            TxtSampleQty.Text = qty.ToString(CultureInfo.InvariantCulture);
            TxtSampleSheet.Text = sheet;
        }
        finally { _loading--; }
    }

    /// <summary>„Jüri näide 1”: 10 × 100×100×2 mm AlMg3, leht 3000×1500 → τ 9,3 min.</summary>
    private void BtnExample1_Click(object sender, RoutedEventArgs e) => ShowExample(1);
    /// <summary>„Jüri näide 2”: 10 × 1000×1000×10 mm must teras, leht 3000×1500 → τ 53,0 min.</summary>
    private void BtnExample2_Click(object sender, RoutedEventArgs e) => ShowExample(2);
    private void BtnSampleRecalc_Click(object sender, RoutedEventArgs e) => RecalculateSample();

    /// <summary>Näide 1 või 2 sisendisse ja arvutus (testid).</summary>
    public void ShowExample(int number)
    {
        if (number == 2) SetSample(1, 10, 1000, 1000, 10, "3000x1500");
        else SetSample(0, 2, 100, 100, 10, "3000x1500");
        RecalculateSample();
    }

    private void OnSampleChanged(object sender, RoutedEventArgs e)
    {
        if (_loading > 0) return;
        RecalculateSample();
    }

    /// <summary>Näidise sisend väljadelt; null + põhjus, kui mõni väli on vigane.</summary>
    internal JobInput? BuildSampleInput(out string error)
    {
        error = string.Empty;
        if (CbSampleMaterial.SelectedItem is not SampleMaterial material) { error = "materjal valimata"; return null; }
        if (!NumberInput.TryParse(TxtSampleThickness.Text, out double t, "mm") || t <= 0) { error = "paksus peab olema arv > 0 mm"; return null; }
        if (!NumberInput.TryParse(TxtSampleW.Text, out double w, "mm") || w <= 0) { error = "laius peab olema arv > 0 mm"; return null; }
        if (!NumberInput.TryParse(TxtSampleH.Text, out double h, "mm") || h <= 0) { error = "kõrgus peab olema arv > 0 mm"; return null; }
        if (!NumberInput.TryParseInt(TxtSampleQty.Text, out int q, "tk") || q <= 0) { error = "kogus peab olema täisarv > 0"; return null; }
        double? sheetW = null, sheetH = null;
        string sheetText = TxtSampleSheet.Text.Trim();
        if (sheetText.Length > 0)
        {
            if (!JobTime.TryParseSheet(sheetText, out double sw, out double sh)) { error = "leht peab olema kujul laius x kõrgus (nt 3000x1500) või tühi"; return null; }
            sheetW = sw;
            sheetH = sh;
        }
        return new JobInput
        {
            Parts =
            {
                new JobPartInput
                {
                    Id = "naide", Name = "Näidisdetail", Quantity = q, WidthMm = w, HeightMm = h, AreaMm2 = w * h, ThicknessMm = t,
                    DensityGCm3 = material.Density, MaterialFamily = material.Family, MaterialKey = $"{material.Family}__naide_{Field(t)}",
                    CutTimeMinPerPiece = 0,
                },
            },
            EstimateSheetWidthMm = sheetW,
            EstimateSheetHeightMm = sheetH,
        };
    }

    /// <summary>Elav arvutus: plokkide 5–8 salvestamata väärtused (vigase välja korral salvestatud seis + märge).</summary>
    public void RecalculateSample()
    {
        if (!_initialized) return;
        var note = new List<string>();
        var input = BuildSampleInput(out string inputError);
        if (_machine == null || input == null)
        {
            ShowSampleResult(null, _machine == null ? "Masin valimata." : "Sisend: " + inputError);
            return;
        }
        HumanFactorConfig? cfg;
        if (_hf == null)
        {
            cfg = null;
            note.Add("human_factor.json laadimata – 2.7.15 fassaad (masina handling_*).");
        }
        else if (TryBuildHumanFactor(mark: false, out var edited, out var errors))
            cfg = edited;
        else
        {
            cfg = _hf;
            note.Add("Väljal on viga (" + errors.FirstOrDefault() + ") – näidis kasutab salvestatud seadistust.");
        }
        try
        {
            var result = JobTime.Compute(input, _machine, cfg);
            ShowSampleResult(result, string.Join(" ", note));
        }
        catch (Exception ex)
        {
            ShowSampleResult(null, "Arvutus ebaõnnestus: " + ex.Message);
        }
    }

    private void ShowSampleResult(JobTimeBreakdown? r, string note)
    {
        _sampleLines.Clear();
        if (r == null)
        {
            TxtSampleHumanMin.Text = TxtSampleMachineMin.Text = TxtSampleTotalMin.Text = TxtSamplePersonMin.Text = "–";
            TxtSampleWeight.Text = TxtSampleClasses.Text = string.Empty;
            TxtSampleNote.Text = note;
            return;
        }
        TxtSampleHumanMin.Text = Fmt(r.HumanMin, "0.0") + " min";
        TxtSampleMachineMin.Text = Fmt(r.MachineMin, "0.00") + " min";
        TxtSampleTotalMin.Text = Fmt(r.TotalMin, "0.0") + " min";
        TxtSamplePersonMin.Text = Fmt(r.PersonMin, "0.0") + " min";
        var share = r.PartShares.FirstOrDefault();
        var sheet = r.Sheets.FirstOrDefault();
        var estimate = r.Estimates.FirstOrDefault();
        string partKg = estimate != null || sheet != null ? PartWeightText(r) : string.Empty;
        TxtSampleWeight.Text = string.Join(" · ", new[]
        {
            partKg,
            $"lehti {Fmt(r.SheetsCount, "0.##")}{(r.SheetsEstimated ? " (≈ hinnang, nestimata)" : "")} {r.SheetFormatText}",
            estimate != null ? $"η {Fmt(estimate.Utilization * 100, "0")} %, N_pind {Fmt(estimate.SheetsByArea, "0.00")}, N_bbox {Fmt(estimate.SheetsByBbox, "0.00")}" : string.Empty,
        }.Where(s => s.Length > 0));
        TxtSampleClasses.Text = sheet == null ? $"Režiim {r.Mode}."
            : $"Leht {Fmt(sheet.SheetKg, "0.##")} kg → {sheet.LoadClassId}, restvõre {Fmt(sheet.SkeletonKg, "0.##")} kg → {sheet.SkeletonClassId}"
              + (r.PartClassIds.TryGetValue("naide", out var pc) ? $", detail → {pc}" : string.Empty)
              + $"; režiim {r.Mode}" + (r.HeavyPartsCount > 0 ? $"; raskeid tükke {r.HeavyPartsCount} (+{Fmt(r.HeavyExtraMin, "0.0")} min)" : string.Empty) + ".";
        TxtSampleNote.Text = string.Join(" ", new[] { note }.Concat(r.Warnings).Where(s => !string.IsNullOrWhiteSpace(s)));
        foreach (var line in r.MachineLines)
            _sampleLines.Add(new SampleLine("Masin: " + line.Label, $"{Fmt(line.Units, "0.##")} {line.UnitLabel}", string.Empty, Fmt(line.Minutes, "0.00"), string.Empty, line.Note));
        foreach (var line in r.HumanActivities)
            _sampleLines.Add(new SampleLine(line.Label, $"{Fmt(line.Units, "0.##")} {line.UnitLabel}", line.ClassId, Fmt(line.Minutes, "0.00"), Fmt(line.PersonMinutes, "0.00"),
                (line.BlocksMachine ? "blokeerib masinat" : string.Empty) + (line.Note.Length > 0 ? (line.BlocksMachine ? "; " : "") + line.Note : string.Empty)));
        _sampleLines.Add(new SampleLine("KOKKU: masinaaeg + inimfaktor", string.Empty, string.Empty, Fmt(r.TotalMin, "0.00"), Fmt(r.PersonMin, "0.00"),
            share != null ? $"tüki kohta: masina lisad {Fmt(share.MachineExtraMinPerPiece, "0.000")} min, inimfaktor {Fmt(share.HumanMinPerPiece, "0.000")} min" : string.Empty));
    }

    private string PartWeightText(JobTimeBreakdown r)
    {
        if (BuildSampleInput(out _) is not { } input || input.Parts.Count == 0) return string.Empty;
        var p = input.Parts[0];
        double kg = p.WeightKgPerPiece > 0 ? p.WeightKgPerPiece : p.AreaMm2 * p.ThicknessMm * p.DensityGCm3 / 1e6;
        return $"detail {Fmt(kg, "0.###")} kg/tk × {p.Quantity}";
    }
}
