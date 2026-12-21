namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>
/// Kiri v2 (Jüri 08.11): impordi valikud, mis jäävad selle arvuti ja Windowsi kasutaja juurde (<see cref="LocalSettings"/>, local.json).
/// Väärtus loetakse esimesel kasutusel ja hoitakse mälus, nii et import töötab ka siis, kui faili ei saa kirjutada (valik kehtib siis
/// kuni programmi sulgemiseni ja logisse jääb põhjus).
/// </summary>
public static class ImportPreferences
{
    private static bool? _quantityFromFileName;

    /// <summary>„Võta kogus failinimest”: true = kogus failinimest (<see cref="Core.Services.FileNameQuantity"/>), false = iga fail kogusega 1.</summary>
    public static bool QuantityFromFileName
    {
        get => _quantityFromFileName ??= LocalSettings.Load().QuantityFromFileName;
        set
        {
            _quantityFromFileName = value;
            var local = LocalSettings.Load();
            if (local.QuantityFromFileName == value) return;
            local.QuantityFromFileName = value;
            if (!local.Save(out string? error)) AppLogger.Log("Import", $"Valikut „Võta kogus failinimest” ei saanud salvestada (local.json): {error}");
        }
    }
}
