using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>
/// Päise nupp „DXF korrastaja” (Jüri 27.10): avab Jüri DXF korrastaja (repo <c>jyri20-dev/DXF_korrastaja</c>, „CAD töölaud”, DxfSorter.App.exe) oma
/// aknas. Korrastaja jääb eraldi programmiks (reeglid ühes kohas, oma CAD/STEP mootor), Calculaator ainult leiab ja käivitab selle; kui see juba
/// töötab, tuuakse aken ette. Otsingu järjekord: seade → rakenduse kõrval (<c>DxfKorrastaja\</c>) → DXF_korrastaja repo väljund (artifacts, bin)
/// ülemkaustades → null (kutsuja küsib failivalikuga ja salvestab seadesse).
/// </summary>
public static class KorrastajaLauncher
{
    public const string ExeName = "DxfSorter.App.exe";
    public const string ProcessName = "DxfSorter.App";
    public const string BundledFolder = "DxfKorrastaja";
    private static readonly string[] RepoNames = { "DXF_korrastaja", "DXF_korrastaja-main", "DxfKorrastaja", "DXF-korrastaja" };

    /// <summary>Leitud exe või null. <paramref name="configured"/> = seade (kontrollitakse, et fail on olemas).</summary>
    public static string? Find(string? configured, string? baseDirectory = null)
    {
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured)) return Path.GetFullPath(configured);
        string root = baseDirectory ?? AppContext.BaseDirectory;
        foreach (var candidate in new[] { Path.Combine(root, BundledFolder, ExeName), Path.Combine(root, ExeName) })
            if (File.Exists(candidate)) return candidate;
        // Arendusarvuti: Calculaator ja DXF_korrastaja on sama ülemkausta all (nt Documents\GitHub\…).
        var dir = new DirectoryInfo(root);
        for (int level = 0; level < 7 && dir != null; level++, dir = dir.Parent)
        {
            foreach (string name in RepoNames)
            {
                string repo = Path.Combine(dir.FullName, name);
                if (Directory.Exists(repo) && NewestBuild(repo) is { } exe) return exe;
            }
        }
        return null;
    }

    /// <summary>Repo uusim ehitatud exe: <c>artifacts\Windows-*</c> (Build-Exe.cmd) või <c>DxfSorter.App\bin\…</c> (Visual Studio).</summary>
    internal static string? NewestBuild(string repo)
    {
        var found = new List<FileInfo>();
        foreach (string sub in new[] { "artifacts", Path.Combine("DxfSorter.App", "bin") })
        {
            string folder = Path.Combine(repo, sub);
            if (!Directory.Exists(folder)) continue;
            try { found.AddRange(new DirectoryInfo(folder).EnumerateFiles(ExeName, new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 5, IgnoreInaccessible = true })); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return found.OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault()?.FullName;
    }

    /// <summary>Käivitab (või toob ette juba töötava) korrastaja. Tagastab true, kui aken avati või toodi ette.</summary>
    public static bool Launch(string exe, out string? error)
    {
        error = null;
        try
        {
            string full = Path.GetFullPath(exe);
            foreach (var running in Process.GetProcessesByName(ProcessName))
            {
                using (running)
                {
                    string? path = null;
                    try { path = running.MainModule?.FileName; } catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { }
                    if (path != null && !string.Equals(Path.GetFullPath(path), full, StringComparison.OrdinalIgnoreCase)) continue;
                    IntPtr handle = running.MainWindowHandle;
                    if (handle == IntPtr.Zero) continue;
                    if (IsIconic(handle)) ShowWindow(handle, SwRestore);
                    SetForegroundWindow(handle);
                    return true;
                }
            }
            Process.Start(new ProcessStartInfo(full) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(full) ?? string.Empty })?.Dispose();
            return true;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            error = ex.Message;
            return false;
        }
    }

    private const int SwRestore = 9;
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsIconic(IntPtr hWnd);
}
