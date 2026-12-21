using System.IO;
using System.Text;

namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>
/// 27.10 ekspordi kaust (Jüri): Monitori failide nimi ja unikaalne tee selle arvuti ekspordi kaustas. WPF-ist sõltumatu (test: tests/Workspace).
/// Nimi: <c>&lt;Klient&gt;_&lt;yyyy-MM-dd_HHmm&gt;[_lisa].xlsx</c>; olemasoleva faili korral <c> (2)</c>, <c> (3)</c> … – üle ei kirjutata kunagi.
/// </summary>
public static class ExportFileNames
{
    // Windowsi keelatud märgid (fikseeritud, et nimi oleks igas OS-is sama; Path.GetInvalidFileNameChars on Linuxis lühem).
    private const string InvalidChars = "<>:\"/\\|?*";
    private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };
    /// <summary>Kliendi osa pikkuse piir (kogu tee jääb MAX_PATH piiresse ka sügavas kaustas).</summary>
    public const int MaxClientLength = 80;

    /// <summary>Kliendi nimi failinimeks: keelatud ja juhtmärgid → „_”, järjestikused tühikud/„_” üheks, otstest tühikud, punktid ja „_” ära,
    /// kuni <see cref="MaxClientLength"/> märki, Windowsi reserveeritud nimi (CON, NUL …) saab eesliite „_”. Tühi = nimi puudub.</summary>
    public static string SanitizeClient(string? client)
    {
        if (string.IsNullOrWhiteSpace(client)) return string.Empty;
        var sb = new StringBuilder(client.Length);
        foreach (char c in client.Trim())
        {
            char next = InvalidChars.Contains(c) || char.IsControl(c) ? '_' : char.IsWhiteSpace(c) ? ' ' : c;
            if ((next == ' ' || next == '_') && sb.Length > 0 && sb[^1] == next) continue;
            sb.Append(next);
        }
        string safe = sb.ToString().Trim(' ', '.', '_');
        if (safe.Length > MaxClientLength) safe = safe[..MaxClientLength].TrimEnd(' ', '.', '_');
        if (safe.Length == 0) return string.Empty;
        string stem = safe.Split('.')[0].TrimEnd(' ');
        return ReservedNames.Contains(stem) ? "_" + safe : safe;
    }

    /// <summary>Automaatse salvestuse nimi <c>&lt;Klient&gt;_&lt;yyyy-MM-dd_HHmm&gt;[_lisa].&lt;laiend&gt;</c>; null, kui kliendi nimest ei jää midagi järele
    /// (siis kasutab kutsuja senist vaikenime).</summary>
    public static string? AutoName(string? client, DateTime when, string? suffix, string extension)
    {
        string safe = SanitizeClient(client);
        if (safe.Length == 0) return null;
        string tail = string.IsNullOrWhiteSpace(suffix) ? string.Empty : "_" + suffix.Trim().TrimStart('_');
        return $"{safe}_{when:yyyy-MM-dd_HHmm}{tail}.{extension.TrimStart('.')}";
    }

    /// <summary>Esimene vaba tee kaustas: <c>nimi.xlsx</c>, siis <c>nimi (2).xlsx</c>, <c>nimi (3).xlsx</c> …
    /// <paramref name="exists"/> ütleb, kas tee on võetud (fail või kaust); testid annavad oma.</summary>
    public static string UniquePath(string folder, string fileName, Func<string, bool> exists)
    {
        string first = Path.Combine(folder, fileName);
        if (!exists(first)) return first;
        string stem = Path.GetFileNameWithoutExtension(fileName);
        string ext = Path.GetExtension(fileName);
        for (int n = 2; n < 10_000; n++)
        {
            string candidate = Path.Combine(folder, $"{stem} ({n}){ext}");
            if (!exists(candidate)) return candidate;
        }
        throw new IOException($"Kaustas {folder} on liiga palju sama nimega faile: {fileName}");
    }

    /// <summary>Kiri p 1.1: mitme partiiga töö fail partii kohta (DXF): <c>&lt;algus&gt;_P&lt;N&gt;[_&lt;partii nimi&gt;].&lt;laiend&gt;</c>. Partii nimest jääb
    /// „Partii N · ” ära, ülejäänu („15 mm S355 · Gaas”) puhastatakse nagu kliendi nimi, tühikud → „_” (kuni 60 märki).</summary>
    public static string BatchFileName(string stem, int number, string? label, string extension)
    {
        string rest = label ?? string.Empty;
        int cut = rest.IndexOf(" · ", StringComparison.Ordinal);
        rest = cut >= 0 ? rest[(cut + 3)..] : string.Empty;
        string safe = SanitizeClient(rest.Replace(" · ", " ")).Replace(' ', '_');
        if (safe.Length > 60) safe = safe[..60].TrimEnd('_', '.', ' ');
        return $"{stem}_P{number}" + (safe.Length > 0 ? "_" + safe : string.Empty) + "." + extension.TrimStart('.');
    }

    /// <summary>Lähim olemasolev kaust (tee ise või selle ülemkaust); null = ükski ei ole kättesaadav (nt lahti ühendatud ketas).</summary>
    public static string? NearestExistingFolder(string? path, Func<string, bool> directoryExists)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        string? current;
        try { current = Path.GetFullPath(path.Trim()); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or System.Security.SecurityException) { return null; }
        while (!string.IsNullOrEmpty(current))
        {
            if (directoryExists(current)) return current;
            current = Path.GetDirectoryName(current);
        }
        return null;
    }

    /// <summary>Kirjutab faili sihtkausta peidetud ajutisse alamkausta (<c>.~fsc-…</c>, sama köide) ja nimetab selle kausta esimese vaba nime alla
    /// (<see cref="UniquePath"/>). Sama köite sees on ümbernimetamine aatomiline: kaustas pole kunagi poolikut faili (%TEMP%-ist teisele kettale
    /// teisaldus kopeeriks lõppnime alla). Laiend jääb alles (ClosedXML vajab .xlsx-i) ja alamkaust hoiab faili kausta jälgija (Monitor) eest.
    /// Teisaldus ei kirjuta üle: kui teine arvuti jõudis sama nimega ette, võetakse järgmine number. Ajutine kaust kustutatakse alati.</summary>
    public static (string Path, T Result) SaveUnique<T>(string folder, string fileName, Func<string, T> write)
    {
        string tempDir = Path.Combine(folder, $".~fsc-{Guid.NewGuid():N}");
        string temp = Path.Combine(tempDir, "export" + Path.GetExtension(fileName));
        try
        {
            var dir = Directory.CreateDirectory(tempDir);
            try { dir.Attributes |= FileAttributes.Hidden; } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException) { }
            T result = write(temp);
            for (int attempt = 0; attempt < 20; attempt++)
            {
                string target = UniquePath(folder, fileName, p => File.Exists(p) || Directory.Exists(p));
                try
                {
                    File.Move(temp, target, overwrite: false);
                    return (target, result);
                }
                catch (IOException) when (File.Exists(target) && File.Exists(temp)) { /* nimi võeti vahepeal – järgmine */ }
            }
            throw new IOException($"Faili ei saanud kausta {folder} salvestada: vaba nime ei leitud.");
        }
        finally
        {
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
