using System.Text.Json;
using FinestSteelCalculator.Infrastructure.Licensing;

namespace Calculaator.OwnerServer;

/// <summary>Calculaatori „elusolekuteade” (POST /licenses/heartbeat). Kõik väljad tulevad võõralt arvutilt – kontrollitakse enne salvestamist.</summary>
public sealed record HeartbeatRequest(string? License,string? Device,string? Computer,string? User,string? AppVersion);
/// <summary>Üks arvuti, mis on oma kehtiva allkirjaga litsentsiga NAS-ile teada andnud. Võti on arvuti tunnus.</summary>
public sealed record ConnectedDevice(string Device,string Computer,string User,string AppVersion,string LicenseId,string Email,string LicenseType,
    DateTimeOffset LicenseExpires,DateTimeOffset FirstSeen,DateTimeOffset LastSeen);
/// <summary>Halduri vaade: lisaks „võrgus” = viimati nähtud kuni 24 h tagasi.</summary>
public sealed record ConnectedDeviceView(string Device,string Computer,string User,string AppVersion,string LicenseId,string Email,string LicenseType,
    DateTimeOffset LicenseExpires,DateTimeOffset FirstSeen,DateTimeOffset LastSeen,bool Online);
public enum HeartbeatResult { Recorded, Throttled, InvalidInput, Unverifiable, BadSignature, DeviceMismatch }

public sealed class DeviceRegistry
{
    public const int DefaultMaxRecords=2000;
    public static readonly TimeSpan OnlineWindow=TimeSpan.FromHours(24);
    /// <summary>Sama arvuti teadet salvestatakse kõige rohkem kord minutis (kaitse kettakirjutuste üleujutuse eest).</summary>
    public static readonly TimeSpan DeviceThrottle=TimeSpan.FromMinutes(1);
    readonly string path;
    readonly object sync=new();
    readonly TimeProvider clock;
    readonly int maxRecords;
    readonly Dictionary<string,ConnectedDevice> devices=new(StringComparer.Ordinal);

    public DeviceRegistry(string directory,TimeProvider? clock=null,int maxRecords=DefaultMaxRecords)
    {
        Directory.CreateDirectory(directory);
        path=Path.Combine(directory,"devices.json");
        this.clock=clock??TimeProvider.System;
        this.maxRecords=Math.Max(1,maxRecords);
        if(!File.Exists(path))return;
        try
        {
            foreach(var item in JsonSerializer.Deserialize<ConnectedDevice[]>(File.ReadAllText(path))??[])
                if(item?.Device is { Length:64 })devices[item.Device]=item;
        }
        catch(JsonException)
        {
            // Rikutud fail jäetakse alles (uurimiseks) ja alustatakse tühjalt – arvutid ilmuvad järgmise teatega tagasi.
            File.Move(path,path+".rikutud-"+DateTime.UtcNow.ToString("yyyyMMddHHmmss"),true);
        }
    }

    public int Count{get{lock(sync)return devices.Count;}}

    /// <summary>Kontrollib litsentsi allkirja (väljaandja avalik võti) ja arvuti seost; alles siis salvestab. Ei viska vigaste andmete peale.</summary>
    /// <param name="issuerPublicKeyPem">NAS-i teada olev väljaandja avalik võti (data/issuer-public-key.pem) või null.</param>
    /// <param name="issuedHere">Varuvariant, kui avalikku võtit veel pole: kas täpselt see võti on selle NAS-i väljastatud (registris).</param>
    public HeartbeatResult Record(HeartbeatRequest? request,string? issuerPublicKeyPem,Func<string,bool>? issuedHere=null)
    {
        if(request==null)return HeartbeatResult.InvalidInput;
        string token=(request.License??"").Trim();
        string device=(request.Device??"").Trim().ToUpperInvariant();
        if(token.Length is < 20 or > 16000||!token.StartsWith("CALC1.",StringComparison.Ordinal))return HeartbeatResult.InvalidInput;
        if(device.Length!=64||!device.All(Uri.IsHexDigit))return HeartbeatResult.InvalidInput;
        string computer=Clean(request.Computer,64),user=Clean(request.User,64),version=Clean(request.AppVersion,32);
        var claims=ReadClaims(token);
        if(claims==null)return HeartbeatResult.BadSignature;
        bool deviceBound=claims.LicenseType=="device";
        if(!string.IsNullOrWhiteSpace(issuerPublicKeyPem))
        {
            // Aegumist siin ei kontrollita (MinValue): ka aegunud litsentsiga arvuti on halduri jaoks oluline info.
            // Allkiri kontrollitakse litsentsi enda arvutiga, et vale allkiri ja vale arvuti oleksid eristatavad.
            if(!LicenseProtocol.Verify(token,issuerPublicKeyPem,deviceBound?claims.DeviceId:device,DateTimeOffset.MinValue).Valid)
                return HeartbeatResult.BadSignature;
        }
        else if(issuedHere==null||!issuedHere(token))return HeartbeatResult.Unverifiable;
        if(deviceBound&&!string.Equals(claims.DeviceId,device,StringComparison.Ordinal))return HeartbeatResult.DeviceMismatch;
        var now=clock.GetUtcNow();
        lock(sync)
        {
            devices.TryGetValue(device,out var old);
            if(old!=null&&now-old.LastSeen<DeviceThrottle&&now>=old.LastSeen)return HeartbeatResult.Throttled;
            devices[device]=new ConnectedDevice(device,computer,user,version,claims.LicenseId,claims.Email??"",claims.LicenseType??"",
                claims.ExpiresUtc,old?.FirstSeen??now,now);
            while(devices.Count>maxRecords)
                devices.Remove(devices.Values.OrderBy(d=>d.LastSeen).First().Device);
            Save();
        }
        return HeartbeatResult.Recorded;
    }

    public IReadOnlyList<ConnectedDeviceView> List()
    {
        var now=clock.GetUtcNow();
        lock(sync)return devices.Values.OrderByDescending(d=>d.LastSeen)
            .Select(d=>new ConnectedDeviceView(d.Device,d.Computer,d.User,d.AppVersion,d.LicenseId,d.Email,d.LicenseType,d.LicenseExpires,d.FirstSeen,d.LastSeen,now-d.LastSeen<=OnlineWindow))
            .ToArray();
    }

    /// <summary>Ainult kehtiva halduriseansiga (GET /licenses/devices); muidu null → 401.</summary>
    public IReadOnlyList<ConnectedDeviceView>? ListFor(OwnerSession? session)
        => session==null||session.Revoked||session.Expires<=clock.GetUtcNow()?null:List();

    void Save()
    {
        string temporary=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{File.WriteAllText(temporary,JsonSerializer.Serialize(devices.Values.OrderByDescending(d=>d.LastSeen).ToArray()));File.Move(temporary,path,true);}
        finally{if(File.Exists(temporary))File.Delete(temporary);}
    }

    static string Clean(string? value,int max)
    {
        var text=new string((value??"").Where(c=>!char.IsControl(c)).ToArray()).Trim();
        return text.Length>max?text[..max]:text;
    }

    static LicenseClaims? ReadClaims(string token)
    {
        try
        {
            var sections=token.Split('.');
            if(sections.Length!=3)return null;
            string value=sections[1].Replace('-','+').Replace('_','/');
            var claims=JsonSerializer.Deserialize<LicenseClaims>(Convert.FromBase64String(value.PadRight((value.Length+3)/4*4,'=')));
            return claims==null||claims.Product!="Calculaator"||string.IsNullOrWhiteSpace(claims.LicenseId)||claims.LicenseId.Length>64?null:claims;
        }
        catch(Exception e) when(e is FormatException or JsonException or ArgumentException){return null;}
    }
}
