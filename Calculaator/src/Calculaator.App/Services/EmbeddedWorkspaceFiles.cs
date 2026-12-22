using System.IO;
using FinestSteelCalculator.Infrastructure.Persistence;

namespace FinestSteelCalculator.App.Wpf.Services;

internal static class EmbeddedWorkspaceFiles
{
    private const string Prefix = "CalculatorFiles/";

    public static void Prepare()
    {
        var assembly = typeof(EmbeddedWorkspaceFiles).Assembly;
        var appData = App.AppDataDir;
        var assets = Path.Combine(appData, "Lehemeister", "Assets", assembly.ManifestModule.ModuleVersionId.ToString("N"));
        var config = Path.Combine(appData, "Lehemeister", "ConfigData");
        var local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lehemeister", "Calculaator");
        var portable = Path.Combine(AppContext.BaseDirectory, "Calculaator");

        foreach (var name in assembly.GetManifestResourceNames())
        {
            if (!name.StartsWith(Prefix, StringComparison.Ordinal)) continue;
            var relative = name[Prefix.Length..].Replace('\\', '/');
            var target = Path.Combine(assets, relative);
            CopyIfMissing(target, () => assembly.GetManifestResourceStream(name)!);
        }

        // Copy the deployed installation first. The NAS cache is the fallback for existing installs.
        Directory.CreateDirectory(config);
        var migration = Path.Combine(config, ".legacy-imported");
        if (!File.Exists(migration))
        {
            var existing = new[] { Path.Combine(portable, "ConfigData"), Path.Combine(local, "ConfigData") }
                .FirstOrDefault(dir => Directory.Exists(dir) && Directory.EnumerateFiles(dir, "*.json").Any());
            if (existing != null)
                foreach (var file in Directory.EnumerateFiles(existing, "*.json"))
                    CopyIfMissing(Path.Combine(config, Path.GetFileName(file)), () => File.OpenRead(file));
            CopyIfMissing(migration, () => new MemoryStream());
        }
        foreach (var file in Directory.EnumerateFiles(Path.Combine(assets, "ConfigDefaults"), "*.json"))
            CopyIfMissing(Path.Combine(config, Path.GetFileName(file)), () => File.OpenRead(file));

        WorkspacePaths.Assets = assets;
        WorkspacePaths.Config = config;
        WorkspacePaths.ImportRuntime = new[] { portable, local, AppContext.BaseDirectory }
            .Select(root => Path.Combine(root, "import-runtime"))
            .FirstOrDefault(dir => File.Exists(Path.Combine(dir, "Scripts", "python.exe")))
            ?? Path.Combine(assets, "import-runtime");
    }

    private static void CopyIfMissing(string destination, Func<Stream> source)
    {
        if (File.Exists(destination)) return;
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        var temp = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var input = source())
            using (var output = File.Create(temp))
                input.CopyTo(output);
            try { File.Move(temp, destination); }
            catch (IOException) when (File.Exists(destination)) { }
        }
        finally { File.Delete(temp); }
    }
}
