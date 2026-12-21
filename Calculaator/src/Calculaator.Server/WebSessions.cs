using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace Calculaator.Server;

public sealed class WebSessions
{
    private readonly UserStore _users;
    public WebSessions(UserStore users) { _users = users; }
    public const string CookieName = "Calculaator.Session";
    private readonly ConcurrentDictionary<string, Session> _sessions = new();
    public sealed record Session(string Id, string User, string Role, long Revision, string Csrf, DateTimeOffset Expires);
    public Session? Find(HttpContext context)
    {
        if (!context.Request.Cookies.TryGetValue(CookieName, out var id) || !_sessions.TryGetValue(id, out var session)) return null;
        var user = _users.Get(session.User);
        if (session.Expires <= DateTimeOffset.UtcNow || user == null || !user.Enabled || user.Revision != session.Revision) { _sessions.TryRemove(id, out _); return null; }
        return session;
    }
    public Session Create(HttpContext context, UserView user)
    {
        foreach (var pair in _sessions.Where(p => p.Value.Expires <= DateTimeOffset.UtcNow)) _sessions.TryRemove(pair.Key, out _);
        if (_sessions.Count >= 128) throw new InvalidOperationException("Serveris on liiga palju avatud seansse.");
        var session = new Session(Convert.ToHexString(RandomNumberGenerator.GetBytes(32)), user.Username, user.Role, user.Revision,
            Convert.ToHexString(RandomNumberGenerator.GetBytes(32)), DateTimeOffset.UtcNow.AddHours(8));
        _sessions[session.Id] = session;
        context.Response.Cookies.Append(CookieName, session.Id, new CookieOptions
        { HttpOnly = true, Secure = context.Request.IsHttps, SameSite = SameSiteMode.Strict, Path = "/", Expires = session.Expires, IsEssential = true });
        return session;
    }
    public void Remove(HttpContext context)
    {
        if (context.Request.Cookies.TryGetValue(CookieName, out var id)) _sessions.TryRemove(id, out _);
        context.Response.Cookies.Delete(CookieName, new CookieOptions { Secure = context.Request.IsHttps, SameSite = SameSiteMode.Strict, Path = "/" });
    }
    public static bool IsSecureConnection(HttpContext context) => context.Request.IsHttps ||
        context.Connection.RemoteIpAddress is { } ip && System.Net.IPAddress.IsLoopback(ip);
    public static bool SameOrigin(HttpContext context)
    {
        var origin = context.Request.Headers.Origin.ToString();
        return Uri.TryCreate(origin, UriKind.Absolute, out var uri) &&
            string.Equals(uri.GetLeftPart(UriPartial.Authority), $"{context.Request.Scheme}://{context.Request.Host}", StringComparison.OrdinalIgnoreCase);
    }
    public bool Authorize(HttpContext context)
    {
        var session = Find(context);
        if (session == null || !IsSecureConnection(context)) return false;
        if (HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method)) return true;
        return SameOrigin(context) && context.Request.Headers["X-Calculaator-CSRF"].ToString() == session.Csrf;
    }
}
