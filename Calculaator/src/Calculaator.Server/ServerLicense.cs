using System.Security.Cryptography;
using System.Text.Json;
using FinestSteelCalculator.Infrastructure.Licensing;
namespace Calculaator.Server;
public sealed class ServerLicense(string dataDir)
{
    public sealed record Activation(string Email,string Token);
    string PathName=>Path.Combine(dataDir,"server.activation.dat");
    public LicenseStatus Status()
    {
        var trial=TrialStore.Status(Path.Combine(dataDir,"Licensing"),LicenseStore.DeviceId,true);
        if(!File.Exists(PathName))return trial;
        try{if(!OperatingSystem.IsWindows())throw new PlatformNotSupportedException("Serveri litsents salvestatakse Windowsi DPAPI-ga.");var bytes=ProtectedData.Unprotect(File.ReadAllBytes(PathName),null,DataProtectionScope.LocalMachine);var activation=JsonSerializer.Deserialize<Activation>(bytes)??throw new InvalidDataException("Tühi litsents.");
            var verified=LicenseProtocol.Verify(activation.Token,LicenseStore.IssuerPublicKeyPem,LicenseStore.DeviceId,DateTimeOffset.UtcNow,activation.Email);
            return verified.Valid?verified:trial;
        }catch(Exception ex) when(ex is CryptographicException or JsonException or IOException or PlatformNotSupportedException){return new(true,false,LicenseStore.DeviceId,"Serveri salvestatud litsentsi ei saanud kontrollida. "+TrialPolicy.Contact);}
    }
    public void Save(Activation activation)
    {
        if(!OperatingSystem.IsWindows())throw new PlatformNotSupportedException("Serveri litsents salvestatakse Windowsi DPAPI-ga.");
        if(string.IsNullOrWhiteSpace(LicenseStore.IssuerPublicKeyPem))throw new ArgumentException("Väljaandja avalik kontrollvõti puudub programmist. "+TrialPolicy.Contact);
        var email=LicenseProtocol.NormalizeEmail(activation.Email);if(activation.Token==null||activation.Token.Length>16000)throw new ArgumentException("Vigane litsentsivõti.");
        if(LicenseStore.Enforced&&!LicenseProtocol.Verify(activation.Token,LicenseStore.IssuerPublicKeyPem,LicenseStore.DeviceId,DateTimeOffset.UtcNow,email).Valid)throw new ArgumentException("Võti ei vasta meiliaadressile või peaarvutile.");
        var bytes=ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(new Activation(email,activation.Token.Trim())),null,DataProtectionScope.LocalMachine);
        var temp=PathName+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{File.WriteAllBytes(temp,bytes);File.Move(temp,PathName,true);}finally{if(File.Exists(temp))File.Delete(temp);}
    }
    public static void Map(WebApplication app,ServerLicense license,WebSessions sessions)
    {
        foreach(var prefix in new[]{"/api/web","/api/v1"})
        {
            app.MapGet(prefix+"/license",()=>Results.Ok(license.Status()));
            app.MapPost(prefix+"/license",(HttpContext c,Activation activation)=>{
                var role=prefix.EndsWith("web")?sessions.Find(c)?.Role:c.Items["role"] as string;
                if(role!="admin")return Results.StatusCode(403);
                try{license.Save(activation);return Results.Ok(license.Status());}catch(ArgumentException e){return Results.BadRequest(new{error=e.Message});}
                // Linuxi konteineris (NAS) DPAPI-t ei ole: vastus selge veateatega, mitte 500.
                catch(PlatformNotSupportedException){return Results.BadRequest(new{error="Serveri litsentsi saab salvestada ainult Windowsi peaarvutis. NAS-i konteineris töötavad ühised andmed, tööd, pakkumised ja kasutajad; veebiarvutus vajab Windowsi serverit."});}
            });
        }
    }
    public static bool IsProductionPath(PathString path)
    {
        var value=path.Value?.ToLowerInvariant().TrimEnd('/')??"";
        if(value.StartsWith("/api/web/"))return value is "/api/web/calculate" or "/api/web/import-dxf" or "/api/web/jobs" || value.StartsWith("/api/web/jobs/") && value.Contains("/export/");
        // Shared data and account/license administration stay available for setup and recovery.
        return false;
    }
}
