using System.Security.Cryptography;
using System.Text;

namespace Calculaator.OwnerServer;

public sealed record OwnerChallenge(string Id,string Email,string Code,DateTimeOffset Expires);
public sealed class OwnerSession : IDisposable
{
    public required string Email {get;init;}
    public required DateTimeOffset Expires {get;init;}
    public ECDsa? Issuer {get;set;}
    public object Sync {get;}=new();
    public bool Revoked {get;private set;}
    public void Dispose(){lock(Sync){Revoked=true;Issuer?.Dispose();Issuer=null;}}
}
public sealed class OwnerAuthentication : IDisposable
{
    public static readonly string[] AllowedEmails={"jyri.vahter@hotmail.com","info@katevolu.ee"};
    private sealed record Pending(string Email,byte[] Hash,DateTimeOffset Expires,int Attempts);
    private readonly Dictionary<string,Pending> pending=new();
    private readonly Dictionary<string,OwnerSession> sessions=new();
    private readonly Dictionary<string,DateTimeOffset> sent=new();
    private readonly object sync=new();
    private readonly TimeProvider clock;
    private readonly ITimer cleanupTimer;
    public OwnerAuthentication(TimeProvider? clock=null)
    {
        this.clock=clock??TimeProvider.System;
        cleanupTimer=this.clock.CreateTimer(_=>{lock(sync)Cleanup();},null,TimeSpan.FromMinutes(1),TimeSpan.FromMinutes(1));
    }
    public OwnerChallenge Begin(string email)
    {
        email=(email??"").Trim().ToLowerInvariant();
        if(!AllowedEmails.Contains(email))throw new ArgumentException("See aadress ei ole litsentsihaldurina lubatud.");
        lock(sync)
        {
            Cleanup();var now=clock.GetUtcNow();
            if(sent.TryGetValue(email,out var last)&&now-last<TimeSpan.FromMinutes(1))throw new InvalidOperationException("Uue koodi tellimiseks oota vähemalt minut.");
            foreach(var id in pending.Where(p=>p.Value.Email==email).Select(p=>p.Key).ToArray())pending.Remove(id);
            string idNew=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            string code=RandomNumberGenerator.GetInt32(10_000_000,100_000_000).ToString(System.Globalization.CultureInfo.InvariantCulture);
            var expiry=now.AddMinutes(5); pending[idNew]=new(email,Digest(idNew,code),expiry,0);sent[email]=now;
            return new(idNew,email,code,expiry);
        }
    }
    public void Abort(string id) {lock(sync)pending.Remove(id);}
    public (string Token,OwnerSession Session)? Verify(string id,string code)
    {
        if(id.Length!=64||code.Length!=8||!code.All(char.IsAsciiDigit))return null;
        lock(sync)
        {
            Cleanup();
            if(!pending.TryGetValue(id,out var item))return null;
            if(!CryptographicOperations.FixedTimeEquals(Digest(id,code),item.Hash))
            {
                if(item.Attempts+1>=5)pending.Remove(id);else pending[id]=item with {Attempts=item.Attempts+1};
                return null;
            }
            pending.Remove(id);
            string token=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            foreach(var old in sessions.Where(s=>s.Value.Email==item.Email).Select(s=>s.Key).ToArray()){sessions[old].Dispose();sessions.Remove(old);}
            var session=new OwnerSession {Email=item.Email,Expires=clock.GetUtcNow().AddMinutes(30)};sessions[token]=session;
            return(token,session);
        }
    }
    /// <summary>1.4.1: tavaline 30-minutiline halduriseanss DSM-i administraatorile (silt „DSM: kasutaja”), ilma meilikoodita.
    /// Kutsub ainult /owner/dsm pärast <see cref="DsmBridge"/> kontrolli. Sama sildi varasem seanss lõpetatakse.</summary>
    public (string Token,OwnerSession Session) CreateTrustedSession(string label)
    {
        if(string.IsNullOrWhiteSpace(label)||label.Length>80)throw new ArgumentException("Vigane seansi silt.");
        lock(sync)
        {
            Cleanup();
            string token=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            foreach(var old in sessions.Where(s=>s.Value.Email==label).Select(s=>s.Key).ToArray()){sessions[old].Dispose();sessions.Remove(old);}
            var session=new OwnerSession {Email=label,Expires=clock.GetUtcNow().AddMinutes(30)};sessions[token]=session;
            return(token,session);
        }
    }
    public OwnerSession? Get(string token){lock(sync){Cleanup();return sessions.GetValueOrDefault(token);}}
    public void Logout(string token){lock(sync){if(sessions.Remove(token,out var session))session.Dispose();}}
    private void Cleanup()
    {
        var now=clock.GetUtcNow();
        foreach(var id in pending.Where(p=>p.Value.Expires<=now).Select(p=>p.Key).ToArray())pending.Remove(id);
        foreach(var id in sessions.Where(p=>p.Value.Expires<=now).Select(p=>p.Key).ToArray()){sessions[id].Dispose();sessions.Remove(id);}
    }
    private static byte[] Digest(string id,string code)=>SHA256.HashData(Encoding.UTF8.GetBytes(id+":"+code));
    public void Dispose(){cleanupTimer.Dispose();lock(sync){foreach(var session in sessions.Values)session.Dispose();sessions.Clear();pending.Clear();}}
}
