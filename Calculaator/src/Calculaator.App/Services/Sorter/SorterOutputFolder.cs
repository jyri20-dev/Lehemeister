using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;

namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>Üks DXF-fail DXF korrastaja väljundkaustast: detaili nimi ja kogus failinimest, paksus kaustast (null = paksuseta).</summary>
/// <param name="Quantity">Failinime koguse tähis <c>_NTK</c>; null = failinimes kogust ei ole (korrastaja vaikimisi kogust ei lisa).</param>
/// <param name="ThicknessMm">Paksuse kaust <c>5mm</c> / <c>5.5mm</c>; null = kaust <c>Paksuseta</c> või paksuse kaustata fail.</param>
/// <param name="Notes">Mida operaator peaks enne kasutamist vaatama (kogus puudub, nimi pikem kui 12 märki, tundmatu kaust).</param>
/// <param name="Material">Korrastaja materjali kaust (<c>Must S355</c>, <c>Corten</c>, <c>Roostevaba</c> …) või faili andmefaili <c>part.material</c>; null = materjal teadmata.</param>
/// <param name="MaterialGrade">Täpsem mark faili andmefailist (<c>1.4301</c>, <c>S355J2</c>); null = mark teadmata.</param>
public sealed record SorterOutputEntry(string FilePath, string Name, int? Quantity, double? ThicknessMm, IReadOnlyList<ImportDiagnostic> Notes,
    string? Material = null, string? MaterialGrade = null);

/// <summary>
/// S0: DXF korrastaja (jyri20-dev/DXF_korrastaja, DxfSorter.Core <c>Drawing.Export</c>) väljundkausta lugeja. Korrastaja salvestab detailid
/// <c>&lt;kaust&gt;\&lt;T&gt;mm\&lt;eesliide&gt;&lt;nimi&gt;[_&lt;N&gt;TK][_joonis&lt;n&gt;].dxf</c>, paksuseta detailid kausta <c>Paksuseta</c>. Alates 27.10 tuvastab korrastaja
/// ka materjali: <c>&lt;kaust&gt;\&lt;materjal&gt;\&lt;T&gt;mm\…</c> (<c>Must S355</c>, <c>Corten</c>, <c>Roostevaba</c> …); materjalita detailid jäävad paksuse kausta otse väljundkausta alla.
/// Siin ei korrata ühtegi korrastaja sildi- ega kontuurireeglit: loetakse ainult kausta- ja failinime leping. Valida võib väljundkausta enda
/// või ühe selle paksuse kausta. Nime ei lühendata (12 märgi piir, Jüri 21.10 vastus 3: nimi ja failinime põhiosa ilma laiendi ja
/// koguse tähiseta) – pikem nimi saab märke. Ühtegi paksust ei valita: paksuseta failid jäävad paksuseta.
/// </summary>
public static class SorterOutputFolder
{
    /// <summary>Korrastaja paksuseta detailide kaust (DxfSorter.Core <c>Drawing.NoThicknessFolder</c>).</summary>
    public const string NoThicknessFolder = "Paksuseta";
    /// <summary>Detaili nime ja failinime põhiosa pikim pikkus (DxfSorter.Core <c>Drawing.MaxPartNameLength</c>).</summary>
    public const int MaxNameLength = 12;

    // Kausta nimi on paksus: „5mm”, „5 mm”, „5.5mm”, aga ka „S355 5mm”, „Paksus 5 mm”, „t=5mm” (Jüri 27.10: oma kaustad lohistusalale).
    private static readonly Regex ThicknessFolderPattern = new(@"(?:^|[\s_\-=(])(\d{1,3}(?:[.,]\d{1,2})?)\s*mm\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex DrawingSuffix = new(@"_joonis\d+$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    /// <summary>Koguse tähis failinime lõpus: <c>_2TK</c>, <c>_2 tk</c>, <c>-3pce</c>, <c>_4pcs</c>, <c>_5PC</c>, <c>(6tk)</c>. Eraldaja (alakriips, kriips, tühik
    /// või sulg) on kohustuslik, et nimi „A2TK” ei muutuks kogusteks.</summary>
    private static readonly Regex QuantitySuffix = new(@"(?:[_\-\s]+|\s*\()(\d+)\s*(?:TK|PCE|PCS|PC)\.?\)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Kausta nimest paksus: <c>5mm</c>, <c>5.5mm</c>, <c>5,5 mm</c> → mm; muu (ka <c>Paksuseta</c>) → null.</summary>
    public static double? ThicknessOfFolder(string? folderName)
    {
        var match = ThicknessFolderPattern.Match(folderName ?? string.Empty);
        if (!match.Success) return null;
        return double.TryParse(match.Groups[1].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double t) && t > 0 && double.IsFinite(t)
            ? Math.Round(t, 3) : null;
    }

    /// <summary>Kas kaust on korrastaja paksuse kaust (<c>5mm</c>) või <c>Paksuseta</c>.</summary>
    public static bool IsSorterFolder(string? folderName)
        => ThicknessOfFolder(folderName) != null || string.Equals(folderName?.Trim(), NoThicknessFolder, StringComparison.OrdinalIgnoreCase);

    /// <summary>Failinimest detaili nimi ja kogus: <c>_joonisN</c> (sama nimi teist korda samas kaustas) ja <c>_NTK</c> eemaldatakse.</summary>
    public static (string Name, int? Quantity) ParseFileName(string fileName)
    {
        string stem = Path.GetFileNameWithoutExtension(fileName ?? string.Empty);
        stem = DrawingSuffix.Replace(stem, string.Empty);
        stem = stem.TrimEnd();
        int? quantity = null;
        var match = QuantitySuffix.Match(stem);
        if (match.Success && int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int q) && q > 0)
        {
            quantity = q;
            stem = stem[..match.Index];
        }
        return (stem, quantity);
    }

    /// <summary>Kas kaust näeb välja nagu korrastaja väljund: sellel on paksuse või <c>Paksuseta</c> alamkaust või see ise on selline kaust.</summary>
    public static bool LooksLikeOutput(string folder)
        => Directory.Exists(folder) && (IsSorterFolder(Path.GetFileName(Path.TrimEndingDirectorySeparator(folder)))
            || Directory.EnumerateDirectories(folder).Any(d => IsSorterFolder(Path.GetFileName(d)) || HasThicknessSubfolders(d)));

    /// <summary>Kas kaustas on korrastaja paksuse kaust: siis on see materjali kaust (<c>Roostevaba\5mm</c>).</summary>
    private static bool HasThicknessSubfolders(string folder)
    {
        try { return Directory.EnumerateDirectories(folder).Any(d => IsSorterFolder(Path.GetFileName(d))); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>Kausta DXF-failid kalkulatsiooni ridadeks (järjestus: materjal, paksus kasvavalt, paksuseta lõpus, siis nimi). Paksuse kaust valitud
    /// kaustana: kõik selle failid saavad selle paksuse (ja materjali, kui selle ülemkaust on korrastaja materjalikaust). Väljundkaust: paksuse kaustade
    /// ja <c>Paksuseta</c> failid, materjali kaustade (<c>Roostevaba\5mm</c>) failid materjaliga; otse kaustas olevad failid ja tundmatud alamkaustad
    /// (ühe taseme võrra) jäävad paksuseta, märkega. Sügavamale ei minda.</summary>
    public static IReadOnlyList<SorterOutputEntry> Read(string folder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        if (!Directory.Exists(folder)) throw new DirectoryNotFoundException("Kausta ei leitud: " + folder);
        var entries = new List<SorterOutputEntry>();
        string own = Path.GetFileName(folder);
        if (IsSorterFolder(own))
        {
            // Paksuse kaust („3mm”, „S355 3mm”, „Roostevaba 2 mm”): paksus ja materjal kausta nimest; korrastaja paigutuses materjal ülemkaustast (Jüri 27.10).
            string? parent = Path.GetFileName(Path.TrimEndingDirectorySeparator(Path.GetDirectoryName(folder) ?? string.Empty));
            var (ownFamily, ownGrade) = FolderMaterial.Parse(own);
            var (parentFamily, parentGrade) = SorterMaterialMap.IsKnownFamily(parent) ? (parent, null) : FolderMaterial.Parse(parent);
            AddFiles(entries, folder, ThicknessOfFolder(own), null, ownFamily ?? parentFamily, ownFamily != null ? ownGrade : parentGrade);
        }
        else
        {
            // Valitud on ise materjali kaust (Roostevaba, Must S355, „Roostevaba tellimus” …): selle failid ja paksuse kaustad kuuluvad sellele materjalile.
            var (rootFamily, rootGrade) = SorterMaterialMap.IsKnownFamily(own) ? (own, null) : FolderMaterial.Parse(own);
            string? rootMaterial = HasThicknessSubfolders(folder) ? rootFamily : null;
            AddFiles(entries, folder, null, ("fail ei ole korrastaja paksuse kaustas: paksus puudub, vali paksus", "the file is not in a thickness folder of the drawing sorter: no thickness, select one"), rootMaterial, rootGrade);
            foreach (var sub in Directory.EnumerateDirectories(folder).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
            {
                string name = Path.GetFileName(sub);
                if (!IsSorterFolder(name) && HasThicknessSubfolders(sub))
                {
                    // Materjali kaust: <materjal>\<paksus>mm\fail.dxf (korrastaja nimi või nimest loetav materjal; muu nimi jääb oma nimega).
                    var (subFamily, subGrade) = SorterMaterialMap.IsKnownFamily(name) ? (name, null) : FolderMaterial.Parse(name);
                    string materialName = subFamily ?? name;
                    AddFiles(entries, sub, null, ($"fail on materjali kaustas '{name}' ilma paksuse kaustata: paksus puudub, vali paksus", $"the file is in the material folder '{name}' without a thickness folder: no thickness, select one"), materialName, subGrade);
                    foreach (var thicknessFolder in Directory.EnumerateDirectories(sub).Where(d => IsSorterFolder(Path.GetFileName(d))).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
                    {
                        var (tf, tg) = FolderMaterial.Parse(Path.GetFileName(thicknessFolder));
                        AddFiles(entries, thicknessFolder, ThicknessOfFolder(Path.GetFileName(thicknessFolder)), null, tf ?? materialName, tf != null ? tg : subGrade);
                    }
                    continue;
                }
                var (nameFamily, nameGrade) = FolderMaterial.Parse(name);
                AddFiles(entries, sub, ThicknessOfFolder(name), IsSorterFolder(name) ? null
                    : ($"kaust '{name}' ei ole korrastaja paksuse kaust: paksus puudub, vali paksus", $"the folder '{name}' is not a thickness folder of the drawing sorter: no thickness, select one"),
                    nameFamily ?? rootMaterial, nameFamily != null ? nameGrade : rootGrade);
            }
        }
        return entries.OrderBy(e => e.Material ?? string.Empty, StringComparer.OrdinalIgnoreCase).ThenBy(e => e.ThicknessMm ?? double.MaxValue).ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(e => e.FilePath, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static void AddFiles(List<SorterOutputEntry> entries, string folder, double? thickness, (string Et, string En)? folderNote, string? folderMaterial = null, string? folderGrade = null)
    {
        foreach (var file in Directory.EnumerateFiles(folder, "*.dxf"))
        {
            if (!string.Equals(Path.GetExtension(file), ".dxf", StringComparison.OrdinalIgnoreCase)) continue;   // *.dxf leiab ka .dxf~ jms
            var (name, quantity) = ParseFileName(file);
            var notes = new List<ImportDiagnostic>();
            if (folderNote is { } fn) notes.Add(new(ImportSeverity.Warning, "SORTER_FOLDER", fn.Et, fn.En));
            else if (thickness == null)
                notes.Add(new(ImportSeverity.Info, "SORTER_NO_THICKNESS", "kaust Paksuseta: paksus puudub, vali paksus", "folder Paksuseta: no thickness, select one"));
            if (quantity == null)
                notes.Add(new(ImportSeverity.Info, "SORTER_NO_QUANTITY", "failinimes ei ole kogust (_NTK, _N tk, _N pce): kogus 1, kontrolli", "the file name has no quantity (_NTK, _N pcs): quantity 1, check it"));
            if (name.Length > MaxNameLength)
                notes.Add(new(ImportSeverity.Warning, "SORTER_NAME_LENGTH", $"nimi on {name.Length} märki, lubatud {MaxNameLength}", $"the name has {name.Length} characters, {MaxNameLength} allowed"));
            var (sidecarMaterial, sidecarGrade) = ReadSidecarMaterial(file);
            // Kausta materjal on peamine; andmefail annab margi (ja materjali, kui faili ei ole materjali kaustas), kui see ei ole kausta materjaliga vastuolus.
            string? material = folderMaterial ?? sidecarMaterial;
            string? grade = string.Equals(material, sidecarMaterial, StringComparison.OrdinalIgnoreCase) ? sidecarGrade : null;
            grade ??= folderMaterial != null ? folderGrade : null;   // mark kausta nimest („S355J2 5mm”, „Hardox 450 10mm”)
            entries.Add(new SorterOutputEntry(file, name.Length == 0 ? Path.GetFileNameWithoutExtension(file) : name, quantity, thickness, notes, material, grade));
        }
    }

    /// <summary>Korrastaja andmefail <c>&lt;fail&gt;.dxf.json</c>: <c>part.material</c> = <c>{value, origin, grade}</c> või null. Ei ole või ei loe: (null, null).</summary>
    internal static (string? Material, string? Grade) ReadSidecarMaterial(string dxfFile)
    {
        try
        {
            string path = dxfFile + ".json";
            var info = new FileInfo(path);
            if (!info.Exists || info.Length > 2_000_000) return (null, null);
            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
            if (!doc.RootElement.TryGetProperty("part", out var part) || !part.TryGetProperty("material", out var material) || material.ValueKind != System.Text.Json.JsonValueKind.Object)
                return (null, null);
            string? value = material.TryGetProperty("value", out var v) && v.ValueKind == System.Text.Json.JsonValueKind.String ? v.GetString() : null;
            string? grade = material.TryGetProperty("grade", out var g) && g.ValueKind == System.Text.Json.JsonValueKind.String ? g.GetString() : null;
            return (string.IsNullOrWhiteSpace(value) ? null : value.Trim(), string.IsNullOrWhiteSpace(grade) ? null : grade.Trim());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException) { return (null, null); }
    }
}
