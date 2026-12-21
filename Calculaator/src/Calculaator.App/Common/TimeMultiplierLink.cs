using FinestSteelCalculator.Core.Common;
using FinestSteelCalculator.Core.Models;
using System.Windows.Controls;

namespace FinestSteelCalculator.App.Wpf.Common;

/// <summary>
/// Jüri 28.10: masina aja kordaja kaks seotud välja – „Aja muutus %” ja „Kordaja” (Masinad leht, Seaded → Lõikeaeg ja inimfaktor).
/// Ühe muutmine kirjutab teise (kordaja = 1 + % / 100); salvestub ainult kordaja. <see cref="_syncing"/> hoiab ära
/// TextChanged-tsükli. Pooleli tekst („+”, „-”) ei muuda teist välja ega märgi punaseks; väljaspool vahemikku arv märgitakse kohe.
/// Lisaks väike kalkulaator: õige aeg / Calculaatori aeg → kordaja.
/// </summary>
public sealed class TimeMultiplierLink
{
    private readonly TextBox _percent;
    private readonly TextBox _factor;
    private bool _syncing;

    public TimeMultiplierLink(TextBox percent, TextBox factor)
    {
        _percent = percent;
        _factor = factor;
        _percent.TextChanged += (_, _) => OnPercentChanged();
        _factor.TextChanged += (_, _) => OnFactorChanged();
    }

    /// <summary>Näitab masina kordajat mõlemal väljal ja kustutab punased märgid.</summary>
    public void Show(double multiplier)
    {
        SetBoth(multiplier);
        InputFeedback.Clear(_percent);
        InputFeedback.Clear(_factor);
    }

    /// <summary>Salvestamiseks: kordaja 0,2…5,0 ja protsendiväli korras (vt <see cref="MachineTimeFields.TryReadTimeChange"/>).</summary>
    public bool TryRead(out double multiplier) => MachineTimeFields.TryReadTimeChange(_percent, _factor, out multiplier);

    /// <summary>Kalkulaator: kordaja = õige aeg / Calculaatori aeg (ümardatud 2 kohani) mõlemale väljale.
    /// Tagastab olekurea teksti; vigane sisend märgitakse ja väljad jäävad muutmata.</summary>
    public string Calculate(TextBox correctBox, TextBox calculatedBox, bool english)
    {
        bool okCorrect = NumberInput.TryParse(correctBox.Text, out double correct, "min") && correct > 0;
        bool okCalculated = NumberInput.TryParse(calculatedBox.Text, out double calculated, "min") && calculated > 0;
        string needPositive = english ? "Enter a time > 0 min (e.g. 0.40)." : "Sisesta aeg > 0 min (nt 0,40).";
        InputFeedback.Show(correctBox, okCorrect, needPositive);
        InputFeedback.Show(calculatedBox, okCalculated, needPositive);
        if (!okCorrect || !okCalculated)
            return english ? "Enter both times in minutes (> 0)." : "Sisesta mõlemad ajad minutites (> 0).";
        if (!TimeMultiplierText.TryFromTimes(correct, calculated, out double factor))
            return english
                ? $"{Num(correct, true)} / {Num(calculated, true)} = {TimeMultiplierText.Factor(correct / calculated, true)} – outside 0.20…5.00 (−80 % … +400 %). Check the times."
                : $"{Num(correct, false)} / {Num(calculated, false)} = {TimeMultiplierText.Factor(correct / calculated)} – väljaspool 0,20…5,00 (−80 % … +400 %). Kontrolli aegu.";
        Show(factor);
        return english
            ? $"{Num(correct, true)} / {Num(calculated, true)} → multiplier {TimeMultiplierText.Label(factor, true)}. Save the machine to apply it."
            : $"{Num(correct, false)} / {Num(calculated, false)} → kordaja {TimeMultiplierText.Label(factor)}. Rakendub pärast „Salvesta”.";
    }

    private void OnPercentChanged()
    {
        if (_syncing) return;
        if (!NumberInput.TryParse(_percent.Text, out double percent, "%"))
        {
            InputFeedback.Clear(_percent); // pooleli („+”, „-”) või tühi – kontroll salvestamisel
            return;
        }
        bool ok = TimeMultiplierText.InPercentRange(percent);
        InputFeedback.Show(_percent, ok, MachineTimeFields.TimePercentMessage);
        if (!ok) return;
        Set(_factor, TimeMultiplierText.FactorField(TimeMultiplierText.FromPercent(percent)));
        InputFeedback.Clear(_factor);
    }

    private void OnFactorChanged()
    {
        if (_syncing) return;
        if (!NumberInput.TryParse(_factor.Text, out double factor))
        {
            InputFeedback.Clear(_factor);
            return;
        }
        bool ok = TimeMultiplierText.InFactorRange(factor);
        // „0” ja „0.” on tavaliselt pooleli („0.9”) – alla 0,2 märgitakse alles salvestamisel, üle 5,0 kohe.
        InputFeedback.Show(_factor, ok || factor < MachineConfig.TimeMultiplierMin, MachineTimeFields.TimeMultiplierMessage);
        if (!ok) return;
        Set(_percent, TimeMultiplierText.PercentField(factor));
        InputFeedback.Clear(_percent);
    }

    private void SetBoth(double multiplier)
    {
        _syncing = true;
        try
        {
            _factor.Text = TimeMultiplierText.FactorField(multiplier);
            _percent.Text = TimeMultiplierText.PercentField(multiplier);
        }
        finally { _syncing = false; }
    }

    private void Set(TextBox box, string text)
    {
        if (box.Text == text) return;
        _syncing = true;
        try { box.Text = text; }
        finally { _syncing = false; }
    }

    private static string Num(double value, bool english)
    {
        string s = value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        return english ? s : s.Replace('.', ',');
    }
}
