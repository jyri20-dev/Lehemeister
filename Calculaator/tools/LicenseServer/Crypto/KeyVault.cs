using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using FinestSteelCalculator.Infrastructure.Licensing;
namespace Calculaator.LicenseGenerator;

public static class KeyVault
{
    public const int Iterations=600000;
    private sealed record Envelope(int Version,int Iterations,string Salt,string Nonce,string Tag,string Cipher);
    public static string DefaultPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"CalculaatorLicenseGenerator","issuer.keyvault");
    public static byte[] Encrypt(ECDsa issuer,string password)
    {
        if(password.Length is < 12 or > 500)throw new ArgumentException("Võtmehoidla parool peab olema 12–500 märki.");
        var salt=RandomNumberGenerator.GetBytes(32);var nonce=RandomNumberGenerator.GetBytes(12);
        var key=Rfc2898DeriveBytes.Pbkdf2(password,salt,Iterations,HashAlgorithmName.SHA256,32);
        var secret=issuer.ExportPkcs8PrivateKey();var cipher=new byte[secret.Length];var tag=new byte[16];
        try { using var aes=new AesGcm(key,16);aes.Encrypt(nonce,secret,cipher,tag,"CalculaatorIssuer/1"u8);
            return JsonSerializer.SerializeToUtf8Bytes(new Envelope(1,Iterations,Convert.ToBase64String(salt),Convert.ToBase64String(nonce),Convert.ToBase64String(tag),Convert.ToBase64String(cipher))); }
        finally { CryptographicOperations.ZeroMemory(key);CryptographicOperations.ZeroMemory(secret); }
    }
    public static ECDsa Unlock(byte[] data,string password)
    {
        if(data.Length>16000 || password.Length>500)throw new ArgumentException("Vigane võtmehoidla.");
        var e=JsonSerializer.Deserialize<Envelope>(data)??throw new ArgumentException("Võtmehoidla on tühi.");
        if(e.Version!=1 || e.Iterations!=Iterations)throw new ArgumentException("Võtmehoidla versioon ei sobi.");
        var salt=Convert.FromBase64String(e.Salt);var nonce=Convert.FromBase64String(e.Nonce);var tag=Convert.FromBase64String(e.Tag);var cipher=Convert.FromBase64String(e.Cipher);
        if(salt.Length!=32 || nonce.Length!=12 || tag.Length!=16 || cipher.Length>8192)throw new ArgumentException("Vigane võtmehoidla.");
        var key=Rfc2898DeriveBytes.Pbkdf2(password,salt,Iterations,HashAlgorithmName.SHA256,32);var secret=new byte[cipher.Length];
        ECDsa? issuer=null;
        try { using var aes=new AesGcm(key,16);aes.Decrypt(nonce,cipher,tag,secret,"CalculaatorIssuer/1"u8);
            issuer=ECDsa.Create();issuer.ImportPkcs8PrivateKey(secret,out var read);
            if(read!=secret.Length || issuer.KeySize!=256)throw new CryptographicException("Võtmehoidla võti ei sobi.");return issuer; }
        catch { issuer?.Dispose();throw; }
        finally { CryptographicOperations.ZeroMemory(key);CryptographicOperations.ZeroMemory(secret); }
    }
    public static string Issue(ECDsa issuer,string email,string? deviceId,DateTimeOffset expires)
    {
        var normalized=LicenseProtocol.NormalizeEmail(email);
        var device=(deviceId??"").Trim().ToUpperInvariant();
        if(deviceId!=null && (device.Length!=64 || !device.All(Uri.IsHexDigit)))throw new ArgumentException("Arvuti tunnus peab olema 64 märki.");
        if(expires<=DateTimeOffset.UtcNow)throw new ArgumentException("Vali tulevikus olev kehtivusaeg.");
        var claims=new LicenseClaims("Calculaator",Guid.NewGuid().ToString("N"),normalized,device,expires,normalized,device.Length==0?"email":"device");
        var payload=JsonSerializer.SerializeToUtf8Bytes(claims);
        return "CALC1."+LicenseProtocol.Encode(payload)+"."+LicenseProtocol.Encode(issuer.SignData(payload,HashAlgorithmName.SHA256,DSASignatureFormat.IeeeP1363FixedFieldConcatenation));
    }
}
