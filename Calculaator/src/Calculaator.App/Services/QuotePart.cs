using System.IO;
using System.IO.Compression;
using System.Text.Json;
using FinestSteelCalculator.App.Wpf.Models;

namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>Pakkumise rea detail tervikuna (2.7.33): torgete arv, kontuurid, graveering ja operatsioonid samal kujul nagu projektifailis,
/// kokku pakitult rea juures (<see cref="QuoteRowRecord.Part"/>). Ilma selleta avanes pakkumine tühjade ristkülikutena ja hind arvutati
/// ümber ühe torkega.</summary>
public static class QuotePart
{
    /// <summary>Pakendi suurim pikkus märkides; suurema detaili (nt tuhandete avadega perfoleht) kontuurid jäävad pakkumisest välja, sest
    /// loend loeb kõik pakkumised korraga ja serveris on ühe pakkumise read kuni 16 MB. Torgete arv ja kontuuride kokkuvõte jäävad.</summary>
    internal const int MaxChars = 300_000;

    public static string? Pack(ProjectRow row)
    {
        string text = Zip(row);
        if (text.Length <= MaxChars) return text;
        var brief = Brief(row, keepContours: true);
        text = Zip(brief);
        return text.Length <= MaxChars ? text : Zip(Brief(row, keepContours: false));
    }

    /// <summary>Detail pakendist; null = vana pakkumine (väli puudub) või loetamatu pakend.</summary>
    public static ProjectRow? Unpack(string? text)
    {
        if (string.IsNullOrEmpty(text)) return null;
        try
        {
            using var zip = new GZipStream(new MemoryStream(Convert.FromBase64String(text)), CompressionMode.Decompress);
            return JsonSerializer.Deserialize<ProjectRow>(zip);
        }
        catch (Exception ex) when (ex is FormatException or InvalidDataException or JsonException or IOException) { return null; }
    }

    private static string Zip(ProjectRow row)
    {
        using var memory = new MemoryStream();
        using (var zip = new GZipStream(memory, CompressionLevel.Optimal)) JsonSerializer.Serialize(zip, row);
        return Convert.ToBase64String(memory.ToArray());
    }

    private static ProjectRow Brief(ProjectRow r, bool keepContours) => new()
    {
        Id = r.Id, SourceType = r.SourceType, Name = r.Name, Width = r.Width, Height = r.Height, Thickness = r.Thickness, Quantity = r.Quantity, Area = r.Area,
        Perimeter = r.Perimeter, PierceCount = r.PierceCount, MaterialKey = r.MaterialKey, SourceFile = r.SourceFile, UnitPrice = r.UnitPrice, TotalPrice = r.TotalPrice,
        WeightKg = r.WeightKg, CutTimeMin = r.CutTimeMin, OpsPrice = r.OpsPrice, Operations = r.Operations, AllowedAngles = r.AllowedAngles,
        AllowPartsInHoles = r.AllowPartsInHoles, Mirrorable = r.Mirrorable, TwinLine = r.TwinLine, Contours = keepContours ? r.Contours : new(),
    };
}
