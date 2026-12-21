using System.Security.Cryptography;
using System.Text.Json;
using FinestSteelCalculator.Infrastructure.Licensing;

namespace Calculaator.OwnerServer;

public sealed record IssuedLicense(string Id,string Email,string? Device,DateTimeOffset Expires,DateTimeOffset Issued,string Owner,string Token,string? RequestId);
public sealed record ActivationRequest(string Id,string Email,string Device,string Note,DateTimeOffset Created,string PollHash,string State,string? LicenseId,string? Reason);
public sealed class LicenseRegistry
{
    readonly string directory;
    readonly object sync=new();
    public LicenseRegistry(string directory){this.directory=directory;Directory.CreateDirectory(Path.Combine(directory,"issued"));Directory.CreateDirectory(Path.Combine(directory,"requests"));}
    string PathFor(string kind,string id){
        if(id.Length!=32||!id.All(Uri.IsHexDigit))throw new ArgumentException("Vigane tunnus.");
        return Path.Combine(directory,kind,id+".json");
    }
    T Read<T>(string kind,string id)=>JsonSerializer.Deserialize<T>(File.ReadAllText(PathFor(kind,id)))??throw new InvalidDataException();
    void Write<T>(string kind,string id,T value){
        string path=PathFor(kind,id),temporary=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{File.WriteAllText(temporary,JsonSerializer.Serialize(value));File.Move(temporary,path,true);}
        finally{if(File.Exists(temporary))File.Delete(temporary);}
    }
    public (ActivationRequest Request,string PollToken) Request(string email,string device,string? note)
    {
        email=LicenseProtocol.NormalizeEmail(email);device=device.Trim().ToUpperInvariant();
        if(device.Length!=64||!device.All(Uri.IsHexDigit))throw new ArgumentException("Arvuti tunnus peab olema 64 märki.");
        if((note??"").Length>300)throw new ArgumentException("Märkus on liiga pikk.");
        lock(sync){
            if(Directory.EnumerateFiles(Path.Combine(directory,"requests"),"*.json").Count()>=5000)throw new ArgumentException("Taotluste hoidla on täis. Võta ühendust halduriga.");
            string token=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            var request=new ActivationRequest(Guid.NewGuid().ToString("N"),email,device,note??"",DateTimeOffset.UtcNow,Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(token))),"pending",null,null);
            Write("requests",request.Id,request);return(request,token);
        }
    }
    public ActivationRequest? Poll(string id,string secret)
    {
        if(id==null||secret==null||id.Length!=32||!id.All(Uri.IsHexDigit)||secret.Length!=64||!secret.All(Uri.IsHexDigit))return null;
        lock(sync){
            if(!File.Exists(PathFor("requests",id)))return null;
            var request=Read<ActivationRequest>("requests",id);
            return CryptographicOperations.FixedTimeEquals(Convert.FromHexString(request.PollHash),SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(secret)))?request:null;
        }
    }
    public IReadOnlyList<ActivationRequest> Requests(){lock(sync)return Directory.EnumerateFiles(Path.Combine(directory,"requests"),"*.json").Select(p=>JsonSerializer.Deserialize<ActivationRequest>(File.ReadAllText(p))!).OrderBy(r=>r.State=="pending"?0:1).ThenByDescending(r=>r.Created).Take(500).ToArray();}
    public IReadOnlyList<IssuedLicense> History(){lock(sync)return Directory.EnumerateFiles(Path.Combine(directory,"issued"),"*.json").Select(p=>JsonSerializer.Deserialize<IssuedLicense>(File.ReadAllText(p))!).OrderByDescending(r=>r.Issued).Take(500).ToArray();}
    public IssuedLicense GetLicense(string id){lock(sync)return Read<IssuedLicense>("issued",id);}
    /// <summary>Kas täpselt see allkirjastatud võti on selle NAS-i väljastatud (elusolekuteate varukontroll, kui avalik võti pole veel salvestatud).</summary>
    public bool ContainsToken(string token)
    {
        if(string.IsNullOrWhiteSpace(token))return false;
        token=token.Trim();
        lock(sync)return Directory.EnumerateFiles(Path.Combine(directory,"issued"),"*.json")
            .Any(p=>JsonSerializer.Deserialize<IssuedLicense>(File.ReadAllText(p)) is { } l&&string.Equals(l.Token,token,StringComparison.Ordinal));
    }
    public IssuedLicense Issue(string email,string? device,DateTimeOffset expires,string owner,Func<string,string?,DateTimeOffset,string> signer,string? requestId=null)
    {
        lock(sync){
            var license=new IssuedLicense(Guid.NewGuid().ToString("N"),LicenseProtocol.NormalizeEmail(email),device,expires,DateTimeOffset.UtcNow,owner,signer(email,device,expires),requestId);
            Write("issued",license.Id,license);return license;
        }
    }
    public IssuedLicense Approve(string id,DateTimeOffset expires,string owner,Func<string,string?,DateTimeOffset,string> signer)
    {
        lock(sync){
            var request=Read<ActivationRequest>("requests",id);
            if(request.State=="approved"&&request.LicenseId!=null)return Read<IssuedLicense>("issued",request.LicenseId);
            if(request.State!="pending")throw new ArgumentException("Taotlus ei ole ootel.");
            // Recover an issue whose request update was interrupted before commit.
            var recovered=Directory.EnumerateFiles(Path.Combine(directory,"issued"),"*.json").Select(p=>JsonSerializer.Deserialize<IssuedLicense>(File.ReadAllText(p))!).FirstOrDefault(x=>x.RequestId==id);
            var license=recovered??Issue(request.Email,request.Device,expires,owner,signer,id);
            Write("requests",id,request with {State="approved",LicenseId=license.Id});return license;
        }
    }
    public void Reject(string id,string? reason)
    {
        if((reason??"").Length>300)throw new ArgumentException("Põhjus on liiga pikk.");
        lock(sync){var request=Read<ActivationRequest>("requests",id);if(request.State!="pending")throw new ArgumentException("Taotlus ei ole ootel.");Write("requests",id,request with {State="rejected",Reason=reason??"Haldur ei kinnitanud taotlust."});}
    }
}
