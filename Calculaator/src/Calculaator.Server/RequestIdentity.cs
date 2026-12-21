using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Features;
namespace Calculaator.Server;

// Ühiste tööde ja pakkumiste abi: kes päringu tegi, kas ta on administraator ning ühtne JSON-i lugemine piiriga.
// /api/web = brauseri seanss; /api/v1 = Basic-kasutaja (HTTPS/loopback) või võti, millega töölaud saadab nime päises X-FS-User.
public static class RequestIdentity
{
    public const string Unknown = "tundmatu";
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    static bool IsWeb(HttpContext c) => c.Request.Path.StartsWithSegments("/api/web");
    public static string User(HttpContext c, WebSessions sessions)
    {
        if (IsWeb(c)) return sessions.Find(c)?.User ?? Unknown;
        if (c.Items["user"] is string name && name.Length > 0) return name;
        // Ainult võtmega ühendus: nimi päisest. Täpitähtedega nime võib saata URL-kodeeritult (%C3%BC), sest HTTP päis on ASCII.
        var header = c.Request.Headers["X-FS-User"].ToString().Trim();
        if (header.Contains('%')) try { header = Uri.UnescapeDataString(header).Trim(); } catch (UriFormatException) { return Unknown; }
        return header.Length is > 0 and <= 80 && !header.Any(char.IsControl) ? header : Unknown;
    }
    public static bool IsAdmin(HttpContext c, WebSessions sessions) =>
        IsWeb(c) ? sessions.Find(c)?.Role == "admin" : c.Items["role"] as string == "admin";
    // GUID ühtsel kujul (väiketähed, sidekriipsudega); muu sisend ei jõua kunagi failiteesse.
    public static bool TryId(string? raw, out string id)
    {
        if (Guid.TryParse(raw, out var guid) && guid != Guid.Empty) { id = guid.ToString("D"); return true; }
        id = ""; return false;
    }
    // Sama vorming kõikjal, et ISO-ajad sorteeruks ka tekstina õigesti.
    public static string Iso(DateTime utc) => utc.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
    public static string UtcNow() => Iso(DateTime.UtcNow);
    // Tekstivälja kontroll: kärbitud, pikkus ≤ max, juhtmärgid keelatud (reavahetus/tab lubatud ainult mitmerealisel väljal).
    public static bool Text(string? value, int min, int max, bool multiline, out string clean)
    {
        clean = (value ?? "").Trim();
        if (clean.Length < min || clean.Length > max) return false;
        foreach (var ch in clean) if (char.IsControl(ch) && !(multiline && ch is '\n' or '\r' or '\t')) return false;
        return true;
    }
    public static IResult Error(int status, string message) => Results.Json(new { error = message }, statusCode: status);
    // Loeb JSON-keha; päringu suurusepiir seatakse enne lugemist (Kestreli üldpiir on 32 MB).
    public static async Task<(T? Value, IResult? Error)> ReadJson<T>(HttpContext c, long limit, bool allowEmpty = false) where T : class
    {
        var feature = c.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if (feature is { IsReadOnly: false }) feature.MaxRequestBodySize = limit;
        if (c.Request.ContentLength > limit) return (null, Error(400, "Päring on liiga suur."));
        try
        {
            if (allowEmpty && c.Request.ContentLength == 0) return (null, null);
            var value = await JsonSerializer.DeserializeAsync<T>(c.Request.Body, Json, c.RequestAborted);
            return value == null && !allowEmpty ? (null, Error(400, "Päringu sisu puudub.")) : (value, null);
        }
        catch (JsonException) { return allowEmpty ? (null, null) : (null, Error(400, "Vigane JSON.")); }
        catch (BadHttpRequestException) { return (null, Error(400, "Päring on liiga suur või katkes.")); }
    }
}
