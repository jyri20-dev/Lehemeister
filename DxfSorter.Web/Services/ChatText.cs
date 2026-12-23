using System.Globalization;
using System.Text.RegularExpressions;
using DxfSorter.Chat;

namespace DxfSorter.Web.Services;

/// <summary>Aadresside võrdlus nagu NAS-il (ChatBoard.Fold): e-postita kasutaja võti on nimi, mis võib olla kirillitsas.</summary>
public sealed class FoldComparer : IEqualityComparer<string>
{
    public static readonly FoldComparer Instance = new();
    public bool Equals(string x, string y) => ChatText.Same(x, y);
    public int GetHashCode(string value) => ChatBoard.Fold(value).GetHashCode(StringComparison.Ordinal);
}

/// <summary>Vestluse lehe väikesed ühised vormingud (ajad, olekud, lingid).</summary>
public static class ChatText
{
    /// <summary>Olekud nagu Windowsi programmis: kollane ootel, punane pooleli, roheline lahendatud.</summary>
    public static readonly (string Value, string Name)[] States = { ("waiting", "Ootel"), ("active", "Pooleli"), ("solved", "Lahendatud") };

    public static string StateName(string state) => state == "solved" ? "Lahendatud" : state == "active" ? "Pooleli" : "Ootel";

    public static bool Same(string a, string b) => ChatBoard.Fold(a) == ChatBoard.Fold(b);

    public static string Clock(DateTime time) => time.ToString("HH:mm", CultureInfo.InvariantCulture);

    public static string Full(DateTime time) => time.ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture);

    public static string ListTime(DateTime time)
    {
        var today = DateTime.Today;
        if (time.Date >= today) return Clock(time);
        if (time.Date == today.AddDays(-1)) return "eile";
        return time.ToString(time.Year == today.Year ? "dd.MM" : "dd.MM.yy", CultureInfo.InvariantCulture);
    }

    /// <summary>Painutuse hinnangu värv (sama reegel mis Windowsi postkastis).</summary>
    public static string VerdictTone(string verdict) =>
        verdict.Contains("EI SAA", StringComparison.OrdinalIgnoreCase) || verdict.StartsWith("✖", StringComparison.Ordinal) ? "bad"
        : verdict.Contains("Küsi", StringComparison.OrdinalIgnoreCase) || verdict.StartsWith("⚠", StringComparison.Ordinal) ? "warn" : "good";

    /// <summary>Kindlad pealkirjad, mida tohib tõlkida (kõik muu on kasutaja sisu).</summary>
    public static string Translate(string title) => title is "Mina (märkmed)" or "Rühmavestlus" or "(pealkirjata)" ? "yes" : "no";

    private static readonly Regex Link = new(@"https?://[^\s<>""']+", RegexOptions.IgnoreCase);

    /// <summary>Tekst lõikudeks; Url on lingil täidetud (lause lõpu punkt jääb lingist välja).</summary>
    public static IEnumerable<(string Text, string Url)> Links(string text)
    {
        var at = 0;
        foreach (Match match in Link.Matches(text ?? ""))
        {
            var url = match.Value.TrimEnd('.', ',', ';', ':', '!', '?', ')', ']');
            if (match.Index > at) yield return (text.Substring(at, match.Index - at), null);
            yield return (url, url);
            at = match.Index + url.Length;
        }
        if (at < (text?.Length ?? 0)) yield return (text.Substring(at), null);
    }
}
