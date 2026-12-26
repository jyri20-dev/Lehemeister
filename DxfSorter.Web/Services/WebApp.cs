using System.Globalization;
using System.IO.Compression;
using DxfSorter.Bending;

namespace DxfSorter.Web.Services;

/// <summary>Veebiversiooni ühised seaded.</summary>
public static class WebApp
{
    /// <summary>Veebiversiooni number projektist (DxfSorter.Web.csproj Version, sama mis Windowsi programmil).</summary>
    public static readonly string Version = typeof(WebApp).Assembly.GetName().Version?.ToString(3) ?? "";
    /// <summary>1.44.7 (kasutaja 26.12.2026): peaserveris (kodu) näeb administraator kollase nupu asemel vaikset linki "Lae alla (GitHub)"
    /// hoidlasse. Hoidla on privaatne: link avaneb ainult omaniku GitHubi kontoga, seepärast teistele seda ei näidata.</summary>
    public const string SourceUrl = "https://github.com/jyri20-dev/DXF_korrastaja";
    /// <summary>Brauseri mälus olev kaust (WebAssembly failisüsteem): failid ei lahku brauserist.</summary>
    public const string WorkRoot = "/tmp/lehemeister";

    public static string NewFolder(string kind)
    {
        var folder = Path.Combine(WorkRoot, kind, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        return folder;
    }

    public static string Ext(string file) => Path.GetExtension(file).ToLowerInvariant();

    /// <summary>Kausta failid ZIP-iks (alamkaustad, nt 12mm/, jäävad alles).</summary>
    public static byte[] Zip(string folder, IEnumerable<string> files)
    {
        using var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, true))
        {
            foreach (var file in files)
            {
                var name = Path.GetRelativePath(folder, file).Replace('\\', '/');
                var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
                using var target = entry.Open();
                using var source = File.OpenRead(file);
                source.CopyTo(target);
            }
        }
        return memory.ToArray();
    }
}

/// <summary>1.31.0: Painutuse lehest jäi haldusele (Andmebaas) ainult arvu ja failinime vormistus.</summary>
public static class BendWork
{
    public static string Fmt(double value) =>
        double.IsFinite(value) ? value.ToString("0.##", CultureInfo.CurrentCulture) : "";

    public static string SafeName(string name)
    {
        var raw = string.IsNullOrWhiteSpace(name) ? "detail" : name.Trim();
        return string.Join("_", raw.Split(Path.GetInvalidFileNameChars()));
    }
}

/// <summary>Veebis Painutust enam ei ole: seadistust ei valita.</summary>
public static class BendPage
{
    public static readonly BendSetup LastSetup = null;
}
