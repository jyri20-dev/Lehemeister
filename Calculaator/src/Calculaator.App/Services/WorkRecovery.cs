using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;

namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>2.7.33: pooleli töö taastefail. Salvestamata töö kirjutatakse kord minutis faili <c>pooleli-PROTSESS-ALGUS.fsp</c> (tavaline projektifail);
/// salvestamine, uus projekt ja kinnitatud sulgemine eemaldavad selle. Kui programm lõpetab ootamatult, jääb fail alles ja järgmine käivitus
/// pakub töö taastamist. Taastamata jäetud töö tõstetakse kausta „varem” (viimased <see cref="KeepOld"/>), kustutatakse ainult kõige vanemad.</summary>
internal sealed class WorkRecovery
{
    internal const int KeepOld = 10;
    private readonly string _dir;
    private readonly string _session;
    private readonly Func<string, bool> _running;

    /// <param name="session">Selle seansi tunnus (<see cref="ThisSession"/>): ainult protsessi number ei kõlba, Windows annab sama numbri uuesti.</param>
    /// <param name="running">Kas selle tunnusega programm praegu töötab (test).</param>
    public WorkRecovery(string dir, string session, Func<string, bool>? running = null)
    {
        _dir = dir;
        _session = session;
        _running = running ?? IsRunning;
    }

    public static string ThisSession()
    {
        using var self = Process.GetCurrentProcess();
        return SessionOf(self);
    }

    private static string SessionOf(Process process) => $"{process.Id}-{process.StartTime.ToUniversalTime():yyyyMMddHHmmss}";

    public string CurrentPath => Path.Combine(_dir, $"pooleli-{_session}.fsp");
    public string OldDir => Path.Combine(_dir, "varem");

    /// <summary>Kirjutab terviklikult: kõigepealt ajutine fail, siis asendus – katkestus kirjutamise ajal ei riku eelmist.</summary>
    public static void WriteAtomic(string path, string text)
    {
        string temp = path + ".tmp";
        using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            var bytes = new UTF8Encoding(false).GetBytes(text);
            stream.Write(bytes, 0, bytes.Length);
            stream.Flush(flushToDisk: true);
        }
        File.Move(temp, path, overwrite: true);
    }

    public void Save(string json)
    {
        Directory.CreateDirectory(_dir);
        WriteAtomic(CurrentPath, json);
    }

    /// <summary>Töö on salvestatud, asendatud või teadlikult suletud: selle seansi taastefaili enam ei ole vaja.</summary>
    public void Clear()
    {
        if (File.Exists(CurrentPath)) File.Delete(CurrentPath);
    }

    /// <summary>Eelmistest seanssidest maha jäänud töö (uusim ees). Teise praegu töötava programmi fail ei ole mahajäänud.</summary>
    public IReadOnlyList<FileInfo> Abandoned()
    {
        if (!Directory.Exists(_dir)) return Array.Empty<FileInfo>();
        return new DirectoryInfo(_dir).GetFiles("pooleli-*.fsp")
            .Where(f => Path.GetFileNameWithoutExtension(f.Name)["pooleli-".Length..] is var session && session != _session && !_running(session))
            .OrderByDescending(f => f.LastWriteTimeUtc).ToList();
    }

    /// <summary>Tõstab mahajäänud faili kausta „varem” ja tagastab uue tee.</summary>
    public string SetAside(FileInfo file)
    {
        Directory.CreateDirectory(OldDir);
        string name = $"{file.LastWriteTime:yyyy-MM-dd_HHmmss}", target = Path.Combine(OldDir, name + ".fsp");
        for (int i = 2; File.Exists(target); i++) target = Path.Combine(OldDir, $"{name}_{i}.fsp");
        File.Move(file.FullName, target);
        foreach (var old in new DirectoryInfo(OldDir).GetFiles("*.fsp").OrderByDescending(f => f.LastWriteTimeUtc).Skip(KeepOld)) old.Delete();
        return target;
    }

    private static bool IsRunning(string session)
    {
        try
        {
            using var other = Process.GetProcessById(int.Parse(session.Split('-')[0], CultureInfo.InvariantCulture));
            return SessionOf(other) == session;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or FormatException or OverflowException) { return false; }
        catch (System.ComponentModel.Win32Exception) { return true; }   // võõra kasutaja protsess: ei tea, seega ei paku
    }
}
