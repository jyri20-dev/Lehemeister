using System.Net.Mail;
using System.Security.Cryptography;
using System.Text.Json;
namespace FinestSteelCalculator.Infrastructure.Licensing;

public sealed record LicenseClaims(string Product, string LicenseId, string LicensedTo, string DeviceId,
    DateTimeOffset ExpiresUtc, string Email = "", string LicenseType = "device");
public sealed record LicenseStatus(bool Enforced, bool Valid, string DeviceId, string Message);
public static class LicenseProtocol
{
    public static string NormalizeEmail(string email)
    {
        var value = (email ?? "").Trim();
        if (value.Length is < 3 or > 254 || !MailAddress.TryCreate(value, out var address) ||
            !string.Equals(address.Address,value,StringComparison.OrdinalIgnoreCase) || !address.Host.Contains('.'))
            throw new ArgumentException("Sisesta korrektne meiliaadress, näiteks klient@ettevote.ee.");
        return address.Address.ToLowerInvariant();
    }
    public static string Encode(byte[] value) => Convert.ToBase64String(value).TrimEnd('=').Replace('+','-').Replace('/','_');
    public static LicenseStatus Verify(string token, string publicKey, string deviceId, DateTimeOffset now, string? expectedEmail = null)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(token) || token.Length > 16000 || string.IsNullOrWhiteSpace(publicKey)) return Invalid();
            token = token.Trim();
            var sections = token.Split('.'); if (sections.Length != 3 || sections[0] != "CALC1") return Invalid();
            byte[] Decode(string value) { value = value.Replace('-','+').Replace('_','/'); return Convert.FromBase64String(value.PadRight((value.Length+3)/4*4,'=')); }
            var payload=Decode(sections[1]); using var signer=ECDsa.Create(); signer.ImportFromPem(publicKey);
            if (signer.KeySize!=256 || !signer.VerifyData(payload,Decode(sections[2]),HashAlgorithmName.SHA256,DSASignatureFormat.IeeeP1363FixedFieldConcatenation)) return Invalid();
            var c=JsonSerializer.Deserialize<LicenseClaims>(payload);
            if (c==null || c.Product!="Calculaator" || string.IsNullOrWhiteSpace(c.LicenseId) || c.ExpiresUtc<=now) return Invalid();
            if (c.LicenseType=="device") { if (string.IsNullOrWhiteSpace(c.DeviceId) || c.DeviceId!=deviceId) return Invalid(); }
            else if (c.LicenseType=="email") { if (!string.IsNullOrEmpty(c.DeviceId) || NormalizeEmail(c.Email)!=c.Email) return Invalid(); }
            else return Invalid();
            if (expectedEmail != null && (string.IsNullOrWhiteSpace(c.Email) || NormalizeEmail(expectedEmail)!=NormalizeEmail(c.Email))) return Invalid();
            return new(true,true,deviceId,$"Litsents kehtib: {c.LicensedTo}, kuni {c.ExpiresUtc:yyyy-MM-dd}." + (c.LicenseType=="email" ? " Meilipõhine litsents." : " Selle arvuti litsents."));
        }
        catch(Exception e) when(e is FormatException or CryptographicException or JsonException or ArgumentException) { return Invalid(); }
        LicenseStatus Invalid() => new(true,false,deviceId,"Litsents puudub, on aegunud või ei vasta meiliaadressile/arvutile.");
    }
}

public sealed record LicenseActivationFile(string Format,string Email,string Token)
{
    public const string CurrentFormat="CalculaatorLicense/1";
    public static string Write(string email,string token)=>JsonSerializer.Serialize(new LicenseActivationFile(CurrentFormat,LicenseProtocol.NormalizeEmail(email),token),new JsonSerializerOptions{WriteIndented=true});
    public static LicenseActivationFile Read(string text)
    {
        if(text.Length>32768)throw new ArgumentException("Litsentsifail on liiga suur.");
        var file=JsonSerializer.Deserialize<LicenseActivationFile>(text)??throw new ArgumentException("Tühi litsentsifail.");
        if(file.Format!=CurrentFormat || string.IsNullOrWhiteSpace(file.Token) || file.Token.Length>16000)throw new ArgumentException("Vigane litsentsifail.");
        return file with { Email=LicenseProtocol.NormalizeEmail(file.Email) };
    }
}
