using Microsoft.Data.Sqlite;
using System.Security.Cryptography;
namespace Calculaator.Server;

public sealed record UserView(string Username, string Role, bool Enabled, long Revision);
public sealed record UserUpdate(string Username, string Role, bool Enabled, string? Password, long Revision);
public sealed class UserStore
{
    readonly string _db;
    public UserStore(string db) { _db = db; using var c = Open(); using var q = c.CreateCommand(); q.CommandText = "CREATE TABLE IF NOT EXISTS users(username TEXT PRIMARY KEY COLLATE NOCASE,role TEXT NOT NULL,enabled INTEGER NOT NULL,salt TEXT NOT NULL,hash TEXT NOT NULL,iterations INTEGER NOT NULL,revision INTEGER NOT NULL)"; q.ExecuteNonQuery(); }
    SqliteConnection Open() { var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = _db }.ToString()); c.Open(); return c; }
    public void Bootstrap(string name, string salt, string hash, int iterations)
    {
        if (iterations < 100000) throw new InvalidDataException("Administraatori parooliräsi ei ole sobiv.");
        using var c = Open(); using var q = c.CreateCommand();
        // Bootstrap only once. Changing an administrator in the UI must survive a server restart.
        q.CommandText = "INSERT INTO users(username,role,enabled,salt,hash,iterations,revision) SELECT $name,'admin',1,$salt,$hash,$iterations,1 WHERE NOT EXISTS(SELECT 1 FROM users)";
        q.Parameters.AddWithValue("$name", name); q.Parameters.AddWithValue("$salt", salt); q.Parameters.AddWithValue("$hash", hash); q.Parameters.AddWithValue("$iterations", iterations); q.ExecuteNonQuery();
    }
    public List<UserView> List() { using var c = Open(); using var q = c.CreateCommand(); q.CommandText = "SELECT username,role,enabled,revision FROM users ORDER BY username"; using var r = q.ExecuteReader(); var list = new List<UserView>(); while (r.Read()) list.Add(new(r.GetString(0),r.GetString(1),r.GetInt64(2)!=0,r.GetInt64(3))); return list; }
    public UserView? Get(string name) => List().FirstOrDefault(u => u.Username.Equals(name,StringComparison.OrdinalIgnoreCase));
    public UserView? Authenticate(string name, string password)
    {
        if (name.Length > 80 || password.Length > 500) return null;
        using var c = Open(); using var q = c.CreateCommand(); q.CommandText = "SELECT username,role,enabled,revision,salt,hash,iterations FROM users WHERE username=$name"; q.Parameters.AddWithValue("$name",name); using var r = q.ExecuteReader();
        if (!r.Read() || r.GetInt64(2)==0) return null;
        var hash = Rfc2898DeriveBytes.Pbkdf2(password,Convert.FromBase64String(r.GetString(4)),r.GetInt32(6),HashAlgorithmName.SHA256,32);
        return CryptographicOperations.FixedTimeEquals(hash,Convert.FromBase64String(r.GetString(5))) ? new(r.GetString(0),r.GetString(1),true,r.GetInt64(3)) : null;
    }
    public UserView Save(UserUpdate u)
    {
        var name = u.Username?.Trim() ?? "";
        if (name.Length is < 1 or > 80 || name.Any(c => char.IsControl(c) || c == ':') || u.Role is not ("admin" or "user")) throw new ArgumentException("Kontrolli kasutajanime ja õigusi.");
        if (!string.IsNullOrEmpty(u.Password) && u.Password.Length is < 10 or > 500) throw new ArgumentException("Parool peab olema 10–500 märki.");
        using var c = Open(); using var tx = c.BeginTransaction(); using var q = c.CreateCommand(); q.Transaction = tx;
        q.CommandText = "SELECT revision FROM users WHERE username=$name"; q.Parameters.AddWithValue("$name",name); var value = q.ExecuteScalar(); var revision = value == null ? 0 : Convert.ToInt64(value);
        if (revision != u.Revision) throw new InvalidDataException("Kasutaja on vahepeal muutunud. Laadi nimekiri uuesti.");
        if (revision == 0 && string.IsNullOrEmpty(u.Password)) throw new ArgumentException("Uuele kasutajale on vaja parooli.");
        q.CommandText = "SELECT COUNT(*) FROM users WHERE role='admin' AND enabled=1 AND username<>$name";
        if ((!u.Enabled || u.Role != "admin") && Convert.ToInt64(q.ExecuteScalar()) == 0) throw new ArgumentException("Vähemalt üks aktiivne administraator peab alles jääma.");
        q.CommandText = "SELECT COUNT(*) FROM users"; if (revision == 0 && Convert.ToInt64(q.ExecuteScalar()) >= 200) throw new ArgumentException("Kasutajate piir on 200.");
        if (!string.IsNullOrEmpty(u.Password))
        {
            var salt = RandomNumberGenerator.GetBytes(32); var hash = Rfc2898DeriveBytes.Pbkdf2(u.Password,salt,600000,HashAlgorithmName.SHA256,32);
            q.CommandText = "INSERT INTO users VALUES($name,$role,$enabled,$salt,$hash,600000,$revision) ON CONFLICT(username) DO UPDATE SET role=$role,enabled=$enabled,salt=$salt,hash=$hash,iterations=600000,revision=$revision";
            q.Parameters.AddWithValue("$salt",Convert.ToBase64String(salt)); q.Parameters.AddWithValue("$hash",Convert.ToBase64String(hash));
        }
        else q.CommandText = "UPDATE users SET role=$role,enabled=$enabled,revision=$revision WHERE username=$name";
        q.Parameters.AddWithValue("$role",u.Role); q.Parameters.AddWithValue("$enabled",u.Enabled?1:0); q.Parameters.AddWithValue("$revision",revision+1); q.ExecuteNonQuery(); tx.Commit(); return new(name,u.Role,u.Enabled,revision+1);
    }
    public static void Map(WebApplication app, UserStore store, WebSessions sessions)
    {
        foreach (var prefix in new[]{"/api/web", "/api/v1"})
        {
            bool Admin(HttpContext c) => prefix.EndsWith("web") ? sessions.Find(c)?.Role == "admin" : c.Items["role"] as string == "admin";
            app.MapGet(prefix+"/users", (HttpContext c) => Admin(c) ? Results.Ok(store.List()) : Results.StatusCode(403));
            app.MapPost(prefix+"/users", (HttpContext c, UserUpdate u) => { if (!Admin(c)) return Results.StatusCode(403); try { return Results.Ok(store.Save(u)); } catch(InvalidDataException e) { return Results.Conflict(new{error=e.Message}); } catch(ArgumentException e) { return Results.BadRequest(new{error=e.Message}); } });
        }
        app.MapGet("/api/v1/account", (HttpContext c) => Results.Ok(new{role=c.Items["role"] as string}));
    }
}
