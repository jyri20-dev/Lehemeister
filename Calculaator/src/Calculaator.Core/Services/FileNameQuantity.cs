using System.Globalization;
using System.Text.RegularExpressions;

namespace FinestSteelCalculator.Core.Services;

/// <summary>
/// Kiri v2 (Jüri 08.11): kogus failinimest impordil, kui impordiaknas on linnuke „Võta kogus failinimest”. Kogust otsitakse kogu nimest,
/// mitte ainult lõpust: „detail_16TK.dxf” → 16, „plaat-4 pcs v2.dxf” → 4, „osa 3шт.dxf” → 3. Ees peab olema eraldaja (tühik, alakriips,
/// sidekriips või sulg), nii et „A2TK” jääb nimeks; tähise järel ei tohi olla tähte („_2tkx” ei ole kogus). Mitme sobituse korral loeb
/// viimane (tavaliselt nime lõpus). Sobituseta või kogus 0 → null (impordil kogus 1). Ülevaatus: üle <see cref="MaxQuantity"/> (nt tellimuse
/// number „_1234567TK”) ei ole kogus – see sobitus ei loe.
/// <para>Mustri aluseks on kirja <c>[ _-]([0-9]+)[ \t]*(?:tk|pcs|шт)(?![A-Za-zА-Яа-я])</c>; lisaks on lubatud senised tähised
/// <c>pce</c>, <c>pc</c> ja sulg <c>(6tk)</c>, mida tavaline CAD-import ja korrastaja kaust juba tundsid; tähise järel ei tohi olla ükski täht
/// (<c>\p{L}</c>, ka „õ”, „ä”), mitte ainult ladina ja kirillitsa.</para>
/// </summary>
public static class FileNameQuantity
{
    public const string Pattern = @"[ _\-(]([0-9]+)[ \t]*(?:tk|pcs|pce|pc|шт)(?!\p{L})";

    /// <summary>Suurim failinimest loetav kogus; suurem arv ei ole kogus (sobitust ei arvestata).</summary>
    public const int MaxQuantity = 99_999;

    private static readonly Regex QuantityRegex = new(Pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Kogus failinimest (tee ja laiend ei loe); null = nimes kogust pole.</summary>
    public static int? Find(string? fileName)
    {
        string stem = Stem(fileName);
        int? result = null;
        foreach (Match m in QuantityRegex.Matches(stem))
            if (int.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int q) && q > 0 && q <= MaxQuantity) result = q;
        return result;
    }

    /// <summary>Impordi kogus: failinimest, kui seal on, muidu 1.</summary>
    public static int QuantityOrOne(string? fileName) => Find(fileName) ?? 1;

    /// <summary>Failinimi ilma kausta ja laiendita (nii Windowsi „\” kui ka „/” tee).</summary>
    private static string Stem(string? fileName)
    {
        string name = fileName ?? string.Empty;
        name = name[(name.LastIndexOfAny(new[] { '\\', '/' }) + 1)..];
        return Path.GetFileNameWithoutExtension(name);
    }
}
