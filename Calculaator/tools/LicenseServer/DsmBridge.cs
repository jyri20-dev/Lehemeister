using System.Security.Cryptography;
using System.Text;

namespace Calculaator.OwnerServer;

public enum DsmBridgeResult { Ok, NotConfigured, Unauthorized, BadUser, RateLimited }

/// <summary>Jüri 09.11 (1.4.1): DSM-i sees kinnitatud administraator saab halduri seansi ilma meilikoodita.
/// Päringu teeb ainult paketi api.cgi (pärast DSM-i administraatori kontrolli) ja tõendab end NAS-i paketikaustas oleva
/// juhusliku saladusega (var/secrets/dsm_bridge.txt, konteineris /config/secrets/dsm_bridge.txt). IP-aadressi ei usaldata:
/// konteineris on saatja Dockeri lüüs. Saladus ei lähe brauserisse ega paketti.</summary>
public sealed class DsmBridge
{
    public const int MaxPerWindow=20;
    public static readonly TimeSpan Window=TimeSpan.FromMinutes(10);
    readonly Func<string?> readSecret;
    readonly TimeProvider clock;
    readonly Queue<DateTimeOffset> recent=new();
    readonly object sync=new();

    public DsmBridge(Func<string?> readSecret,TimeProvider? clock=null){this.readSecret=readSecret;this.clock=clock??TimeProvider.System;}

    /// <summary>Lubatud DSM-i kasutajanimi (sama märgistik nagu api.cgi-s): tähed, numbrid, . _ @ \ tühik -, mitte alguses „-”.</summary>
    public static bool ValidUser(string? user)
        => user is { Length: >0 and <=64 } && user[0]!='-' && user.Trim()==user &&
           user.All(c=>char.IsLetterOrDigit(c)||c is '.' or '_' or '@' or '\\' or ' ' or '-');

    public DsmBridgeResult Authorize(string? presentedSecret,string? user)
    {
        lock(sync)
        {
            // Kiiruspiirang loeb kõiki katseid (ka valesid), et saladust ei saaks arvata.
            var now=clock.GetUtcNow();
            while(recent.Count>0&&now-recent.Peek()>=Window)recent.Dequeue();
            if(recent.Count>=MaxPerWindow)return DsmBridgeResult.RateLimited;
            recent.Enqueue(now);
        }
        string expected=(readSecret()??"").Trim();
        if(expected.Length!=64||!expected.All(Uri.IsHexDigit))return DsmBridgeResult.NotConfigured;
        string presented=(presentedSecret??"").Trim();
        if(!CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.ASCII.GetBytes(expected.ToUpperInvariant())),
                                                    SHA256.HashData(Encoding.ASCII.GetBytes(presented.ToUpperInvariant()))))
            return DsmBridgeResult.Unauthorized;
        return ValidUser(user)?DsmBridgeResult.Ok:DsmBridgeResult.BadUser;
    }
}
