using System.IO;
using System.Windows;
using Microsoft.Win32;

namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>
/// 27.10 (Jüri): Monitori failide (Nestingu XLSX, Kalkulatsiooni Excel) salvestuskoht. Selle arvuti ekspordi kaust (<see cref="LocalSettings"/>)
/// olemas → salvestatakse küsimata unikaalse nimega (<see cref="ExportFileNames"/>); kaust määratud, aga kättesaamatu → SaveFileDialog lähimas
/// olemasolevas kaustas ja hoiatus; kaust määramata → senine dialoog (viimases ekspordi kaustas) ja üks kord vihje Seadete kohta.
/// Kõik ekspordi kontrollid tehakse enne kutsumist.
/// </summary>
internal static class MonitorExportSaver
{
    /// <summary>Valitud koht. <see cref="Automatic"/>: <see cref="Path"/> on kaust + soovitud nimi (lõplik nimi võib saada „ (2)”).</summary>
    internal sealed record Target(string Path, bool Automatic, string? MissingFolder);

    /// <summary>Salvestuse tulemus: lõplik tee, kirjutaja tulemus, kas küsimata, puudunud kaust ja kas näidata ühekordset vihjet.</summary>
    internal sealed record Saved<T>(string Path, T Result, bool Automatic, string? MissingFolder, bool ShowFolderHint);

    private static string L(string et, string en) => SharedState.Settings?.Language == "en" ? en : et;

    /// <summary>Kuhu salvestada. <paramref name="autoFileName"/> on automaatse salvestuse nimi (kliendita kutsuja annab seni kasutatud vaikenime).
    /// null = kasutaja katkestas dialoogi.</summary>
    internal static Target? Choose(SaveFileDialog dialog, string autoFileName, Window? owner = null)
    {
        var local = LocalSettings.Load();
        string folder = local.ExportFolder.Trim();
        if (folder.Length > 0 && Directory.Exists(folder))
            return new Target(System.IO.Path.Combine(folder, autoFileName), true, null);

        string? missing = folder.Length > 0 ? folder : null;
        string? start = ExportFileNames.NearestExistingFolder(missing, Directory.Exists)
                        ?? ExportFileNames.NearestExistingFolder(local.LastExportFolder, Directory.Exists);
        if (start != null) dialog.InitialDirectory = start;
        if (missing != null)
            dialog.Title = L($"Ekspordi kaust ei ole kättesaadav ({missing}) – vali salvestuskoht",
                             $"Export folder not available ({missing}) – choose where to save");
        bool ok = owner != null ? dialog.ShowDialog(owner) == true : dialog.ShowDialog() == true;
        return ok ? new Target(dialog.FileName, false, missing) : null;
    }

    /// <summary>Kirjutab faili valitud kohta. Automaatne: ajutine fail → kausta vaba nime alla (üle ei kirjutata). Dialoog: kasutaja valitud tee
    /// (ülekirjutuse küsib dialoog); jäetakse meelde viimane kaust ja kas vihje on näidatud. Kirjutaja vead lähevad kutsujale.</summary>
    internal static Saved<T> Write<T>(Target target, Func<string, T> write)
    {
        if (target.Automatic)
        {
            string folder = System.IO.Path.GetDirectoryName(target.Path) ?? string.Empty;
            var (path, result) = ExportFileNames.SaveUnique(folder, System.IO.Path.GetFileName(target.Path), write);
            return new Saved<T>(path, result, true, null, false);
        }

        T value = write(target.Path);
        var local = LocalSettings.Load();
        local.LastExportFolder = System.IO.Path.GetDirectoryName(target.Path) ?? string.Empty;
        bool hint = local.ExportFolder.Trim().Length == 0 && !local.ExportFolderHintShown;
        if (hint) local.ExportFolderHintShown = true;
        if (!local.Save(out var error))
            AppLogger.Log("Export", "local.json salvestamine ebaõnnestus: " + error);
        return new Saved<T>(target.Path, value, false, target.MissingFolder, hint);
    }

    /// <summary>Lisa olekureale: kättesaamatu ekspordi kaust (hoiatus) või ühekordne vihje; tühi, kui midagi lisada pole.</summary>
    internal static string Note<T>(Saved<T> saved)
    {
        if (saved.MissingFolder != null)
            return L($" · Ekspordi kaust {saved.MissingFolder} ei olnud kättesaadav – salvestatud valitud kohta.",
                     $" · Export folder {saved.MissingFolder} was not available – saved to the chosen location.");
        if (saved.ShowFolderHint)
            return L(" · Määra Seadetes ekspordi kaust, et salvestada ilma küsimata.",
                     " · Set an export folder in Settings to save without asking.");
        return string.Empty;
    }

    /// <summary>Avab kausta Exploreris (Seadete „Ava kaust”). false = kausta pole või avamine ebaõnnestus.</summary>
    internal static bool OpenFolder(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) return false;
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo { FileName = folder, UseShellExecute = true })?.Dispose();
            return true;
        }
        catch (Exception ex)
        {
            AppLogger.LogException("Export", ex, "Ekspordi kausta avamine");
            return false;
        }
    }
}
