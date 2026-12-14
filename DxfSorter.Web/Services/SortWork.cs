using System.Globalization;
using System.IO.Compression;

namespace DxfSorter.Web.Services;

/// <summary>Veebiversiooni ühised seaded.</summary>
public static class WebApp
{
    /// <summary>Veebiversiooni number projektist (DxfSorter.Web.csproj Version, sama mis Windowsi programmil).</summary>
    public static readonly string Version = typeof(WebApp).Assembly.GetName().Version?.ToString(3) ?? "";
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

/// <summary>Detailide eraldaja tulemus: tavaline eraldaja (PART_NAME, positsioonitabel, sildita) ja/või viidetega plaadid.</summary>
public sealed class SortJob
{
    public string Original = "";
    public string Prepared = "";
    public Drawing Drawing;
    public LeaderPlateDrawing Plates;
    public List<string> Notes = new();
    public string Error;
}

/// <summary>
/// Sama tee mis Windowsi peaaknas "Ava CAD-fail…": DWG teisendatakse ilma välise mootorita DXF-iks, DXF valmistatakse ette
/// (NativeDxfPreparation, muidu DxfNormalization), siis Drawing.FromSource. Lisaks loetakse viidetega plaadid (LeaderPlateDrawing).
/// </summary>
public static class SortWork
{
    public static SortJob Read(string file, double boltClearance)
    {
        var job = new SortJob { Original = file };
        try
        {
            job.Plates = LeaderPlateDrawing.TryRead(file, boltClearance);
        }
        catch (Exception ex)
        {
            job.Notes.Add("Viidetega plaate ei saanud lugeda: " + ex.Message);
        }

        try
        {
            var source = file;
            string originalFile = null;
            if (WebApp.Ext(file) == ".dwg")
            {
                var converted = Path.Combine(WebApp.NewFolder("dwg"), Path.GetFileNameWithoutExtension(file) + ".dxf");
                string reason = null, skipped = null, skippedGeometry = null;
                if (!NativeDwgConversion.TryConvertForExtraction(file, converted, ref reason, ref skipped, ref skippedGeometry))
                    throw new InvalidDataException("DWG-d ei saanud DXF-iks teisendada: " + reason);
                if (skipped != null || skippedGeometry != null) job.Notes.Add(NativeDwgConversion.DescribeSkipped(skipped, skippedGeometry));
                source = converted;
                originalFile = file;
            }
            if (DxfPreparation.NeedsPreparationForExtraction(source))
            {
                var output = Path.Combine(WebApp.NewFolder("prepared"), Path.GetFileNameWithoutExtension(file) + "_ettevalmistatud.dxf");
                if (!NativeDxfPreparation.TryPrepareFlatNormals(source, output))
                {
                    var result = DxfNormalization.Normalize(source, output);
                    job.Notes.AddRange(result.Warnings);
                }
                originalFile ??= file;
                source = output;
            }
            job.Prepared = source;
            job.Drawing = Drawing.FromSource(source, originalFile);
        }
        catch (Exception ex)
        {
            job.Error = ex.Message;
        }
        return job;
    }

    public static string ModeName(Drawing drawing) => drawing.Mode switch
    {
        DrawingMode.PartName => "infotekstid PART_NAME / QUANTITY / THICKNESS",
        DrawingMode.PositionTable => "positsioonitabel",
        DrawingMode.Unlabelled => "sildita joonis: kinnita nimi, kogus ja paksus",
        _ => drawing.Mode.ToString()
    };

    public static (string Name, byte[] Data) ExportParts(SortJob job, string prefix, bool labels, bool quantity)
    {
        var folder = WebApp.NewFolder("export");
        var files = job.Drawing.Export(folder, prefix ?? "", labels, quantity);
        if (files.Count == 0) throw new InvalidOperationException("Salvestamiseks valmis detaile ei ole.");
        return (Stem(job) + "_detailid.zip", WebApp.Zip(folder, files));
    }

    public static (string Name, byte[] Data) ExportPlates(SortJob job, string prefix, bool quantity)
    {
        var folder = WebApp.NewFolder("plates");
        var files = job.Plates.Export(folder, prefix ?? "", quantity);
        if (files.Count == 0) throw new InvalidOperationException("Ühtegi plaati pole valitud.");
        return (Stem(job) + "_plaadid.zip", WebApp.Zip(folder, files));
    }

    public static string Stem(SortJob job) => Path.GetFileNameWithoutExtension(job.Original);

    public static string Fmt(double value) => double.IsFinite(value) ? value.ToString("0.##", CultureInfo.CurrentCulture) : "";
}

/// <summary>Joonise puhastaja (DrawingCleaner): sama kontroll ja väljund mis Windowsi programmis.</summary>
public sealed class CleanJob
{
    public string File = "";
    public CleaningPlan Plan;
    public string Error;
}

public static class CleanWork
{
    public static CleanJob Analyze(string file, CleaningOptions options)
    {
        var job = new CleanJob { File = file };
        try { job.Plan = DrawingCleaner.Analyze(file, options); }
        catch (Exception ex) { job.Error = ex.Message; }
        return job;
    }

    public static (string Name, byte[] Data) Export(CleanJob job)
    {
        var target = Path.Combine(WebApp.NewFolder("clean"), Path.GetFileNameWithoutExtension(job.File) + "_puhastatud.dxf");
        job.Plan.Export(target);
        return (Path.GetFileName(target), File.ReadAllBytes(target));
    }

    public static (string Name, byte[] Data) ExportAll(IEnumerable<CleanJob> jobs)
    {
        var folder = WebApp.NewFolder("clean");
        var files = new List<string>();
        foreach (var job in jobs.Where(j => j.Plan != null && j.Plan.KeptCount > 0))
        {
            var target = Path.Combine(folder, Path.GetFileNameWithoutExtension(job.File) + "_puhastatud.dxf");
            job.Plan.Export(target);
            files.Add(target);
        }
        if (files.Count == 0) throw new InvalidOperationException("Puhastatud jooniseid ei ole.");
        return ("puhastatud_joonised.zip", WebApp.Zip(folder, files));
    }
}
