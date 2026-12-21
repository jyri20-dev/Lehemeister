using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
namespace FinestSteelCalculator.Infrastructure.Licensing;

public static class LicenseStore
{
    // Jüri 09.11: litsentsikontroll on ainult litsentsiga ehituses (EHITA_LITSENTSIGA_WINDOWS.cmd → -p:RequireLicense=true →
    // CALCULAATOR_LICENSE_REQUIRED): seal on vaja kehtivat allkirjastatud litsentsi või 30-päevast prooviaega. Tavaline ehitus
    // (EHITA_WINDOWS.cmd) on testversioon ilma litsentsikontrollita – ainult enda katsetamiseks, mitte jagamiseks.
#if CALCULAATOR_LICENSE_REQUIRED
    public static bool Enforced => true;
#else
    public static bool Enforced => false;
#endif
    public const string TestBuildMessage =
        "Testversioon: litsentsikontroll on välja lülitatud (ehitatud EHITA_WINDOWS.cmd-ga). Teistele jagamiseks ehita EHITA_LITSENTSIGA_WINDOWS.cmd-ga.";
    public static string IssuerPublicKeyPem
    {
        get { using var stream=typeof(LicenseStore).Assembly.GetManifestResourceStream("Calculaator.LicenseIssuer.PublicKey.pem");
            if(stream==null)return ""; using var reader=new StreamReader(stream); return reader.ReadToEnd(); }
    }
    static string LocalDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FinestSteelCalculator", "Licensing");
    public static string DeviceId
    {
        get
        {
            string? machine = null;
            if (OperatingSystem.IsWindows()) using (var key = Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine, Microsoft.Win32.RegistryView.Registry64).OpenSubKey(@"SOFTWARE\Microsoft\Cryptography")) machine = key?.GetValue("MachineGuid") as string;
            if (string.IsNullOrWhiteSpace(machine)) { Directory.CreateDirectory(LocalDir); var path = Path.Combine(LocalDir,"device.id"); if (!File.Exists(path)) File.WriteAllText(path,Guid.NewGuid().ToString("N")); machine = File.ReadAllText(path); }
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("Calculaator/"+machine)));
        }
    }
    private sealed record Activation(string Token, string Email);
    static Activation Load()
    {
        if(!OperatingSystem.IsWindows())throw new PlatformNotSupportedException("Litsents salvestatakse Windowsi DPAPI-ga.");
        var path=Path.Combine(LocalDir,"activation.dat");
        if(File.Exists(path))return JsonSerializer.Deserialize<Activation>(ProtectedData.Unprotect(File.ReadAllBytes(path),null,DataProtectionScope.CurrentUser)) ?? new("","");
        var old=Path.Combine(LocalDir,"license.dat");
        return new(File.Exists(old)?Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(old),null,DataProtectionScope.CurrentUser)):"","");
    }
    public static string Read() => Load().Token;
    public static string ReadEmail() => Load().Email;
    public static void Save(string token, string email="")
    {
        if(!OperatingSystem.IsWindows())throw new PlatformNotSupportedException("Litsents salvestatakse Windowsi DPAPI-ga.");
        if(token.Length>16000)throw new ArgumentException("Litsentsivõti on liiga pikk.");
        var normalized=string.IsNullOrWhiteSpace(email)?"":LicenseProtocol.NormalizeEmail(email);
        if(string.IsNullOrWhiteSpace(IssuerPublicKeyPem))throw new ArgumentException("Väljaandja avalik kontrollvõti puudub programmist. "+TrialPolicy.Contact);
        if(Enforced && !Verify(token,IssuerPublicKeyPem,DeviceId,DateTimeOffset.UtcNow,normalized).Valid)throw new ArgumentException("Võti ei vasta meiliaadressile või arvutile.");
        Directory.CreateDirectory(LocalDir);var path=Path.Combine(LocalDir,"activation.dat");
        var bytes=ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(new Activation(token.Trim(),normalized)),null,DataProtectionScope.CurrentUser);
        var temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{File.WriteAllBytes(temp,bytes);File.Move(temp,path,true);}finally{if(File.Exists(temp))File.Delete(temp);}
    }
    public static LicenseStatus Status()
    {
        if(!Enforced)return new(false,true,DeviceId,TestBuildMessage);
        Activation activation;
        try{activation=Load();}
        catch(Exception ex) when(ex is CryptographicException or JsonException or IOException or PlatformNotSupportedException)
        {return new(Enforced,false,DeviceId,"Salvestatud litsentsi ei saanud lugeda. Sisesta meiliaadress ja võti uuesti. "+TrialPolicy.Contact);}
        var trial=TrialStore.Status(LocalDir,DeviceId);
        var verified=Verify(activation.Token,IssuerPublicKeyPem,DeviceId,DateTimeOffset.UtcNow,activation.Email);
        if(verified.Valid)return verified;
        // An absent, mistyped or expired token never extends the original trial.
        return trial.Valid?trial:trial with {Message=trial.Message+" "+verified.Message};
    }
    public static LicenseStatus Verify(string token,string publicKey,string deviceId,DateTimeOffset now,string? expectedEmail=null)
        => LicenseProtocol.Verify(token,publicKey,deviceId,now,expectedEmail);
}
