namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>
/// 27.10 ekspordi kaust: Seadete „Ekspordi kaust (see arvuti)” staatilised tekstid inglise keeles (English27* register, UiLanguage.cs lõpp);
/// olekuread tulevad koodist (SettingsPage.ExportFolder.cs, MonitorExportSaver).
/// </summary>
public static partial class UiLanguage
{
    private static readonly Dictionary<string, string> English2731Export = new(StringComparer.Ordinal)
    {
        ["EKSPORDI KAUST (SEE ARVUTI)"] = "EXPORT FOLDER (THIS COMPUTER)",
        ["Monitori XLSX ja Kalkulatsiooni Excel salvestatakse siia küsimata. Failinimi on klient ja kuupäev-kellaaeg; olemasolevat faili üle ei kirjutata. Valik kehtib ainult selles arvutis."] =
            "The Monitor XLSX and the Calculation Excel are saved here without asking. The file name is the customer and the date and time; an existing file is never overwritten. The choice applies to this computer only.",
        ["Vali…"] = "Choose…",
        ["Ava kaust"] = "Open folder",
        ["Tühjenda"] = "Clear",
        ["Vali kaust, kuhu Monitori failid salvestatakse (nt C:\\Monitor\\Import)."] =
            "Choose the folder where the Monitor files are saved (e.g. C:\\Monitor\\Import).",
        ["Kaust eemaldatakse: salvestuskohta küsitakse jälle iga kord."] =
            "The folder is removed: you are asked where to save every time again.",
    };
}
