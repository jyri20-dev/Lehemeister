using System.Security.Cryptography;
using System.Text.Json;
using FinestSteelCalculator.Infrastructure.Licensing;
using var issuer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
var publicKey = issuer.ExportSubjectPublicKeyInfoPem();
var now = DateTimeOffset.UtcNow;
string Encode(byte[] data) => Convert.ToBase64String(data).TrimEnd('=').Replace('+','-').Replace('/','_');
string Issue(LicenseClaims claims) { var payload=JsonSerializer.SerializeToUtf8Bytes(claims); return "CALC1."+Encode(payload)+"."+Encode(issuer.SignData(payload,HashAlgorithmName.SHA256,DSASignatureFormat.IeeeP1363FixedFieldConcatenation)); }
void Check(bool value,string name) { if(!value)throw new Exception(name); Console.WriteLine("PASS: "+name); }
var claims=new LicenseClaims("Calculaator","test-license","Test company","device-1",now.AddDays(30));
var token=Issue(claims);
#if GENERATOR_COMPATIBILITY
var generatorToken = Calculaator.LicenseGenerator.KeyVault.Issue(issuer, " Client@Example.ee ", null, now.AddDays(30));
var generatorFile = LicenseActivationFile.Read(LicenseActivationFile.Write("client@example.ee", generatorToken));
Check(LicenseStore.Verify(generatorFile.Token, publicKey, "other-device", now, generatorFile.Email).Valid,
    "Actual generator output and activation file accepted by Calculaator implementation");
var boundDevice = new string('A', 64);
generatorToken = Calculaator.LicenseGenerator.KeyVault.Issue(issuer, "client@example.ee", boundDevice, now.AddDays(30));
Check(LicenseStore.Verify(generatorToken, publicKey, boundDevice, now, "client@example.ee").Valid
    && !LicenseStore.Verify(generatorToken, publicKey, new string('B', 64), now, "client@example.ee").Valid,
    "Actual generator device license accepted only on its bound device");
#endif
Check(LicenseStore.Verify(token,publicKey,"device-1",now).Valid,"Valid signature and device accepted");
Check(LicenseStore.Verify("\r\n  " + token + "  \r\n", publicKey, "device-1", now).Valid,
    "Copied license with surrounding spaces or line breaks accepted");
Check(!LicenseStore.Verify(token,publicKey,"device-2",now).Valid,"Wrong device rejected");
Check(!LicenseStore.Verify(token,publicKey,"device-1",now.AddDays(31)).Valid,"Expired license rejected");
Check(!LicenseStore.Verify(Issue(claims with {Product="Other"}),publicKey,"device-1",now).Valid,"Wrong product rejected");
var pieces=token.Split('.');pieces[1]=Encode(JsonSerializer.SerializeToUtf8Bytes(claims with {ExpiresUtc=now.AddYears(20)}));
Check(!LicenseStore.Verify(string.Join('.',pieces),publicKey,"device-1",now).Valid,"Edited payload rejected");
using var attacker=ECDsa.Create(ECCurve.NamedCurves.nistP256);
Check(!LicenseStore.Verify(token,attacker.ExportSubjectPublicKeyInfoPem(),"device-1",now).Valid,"Untrusted issuer rejected");
Check(!LicenseStore.Verify("CALC1.bad.bad",publicKey,"device-1",now).Valid,"Malformed token rejected");
// Jüri 09.11: kontroll ainult litsentsiga ehituses (RequireLicense=true); tavaline ehitus on testversioon.
if(LicenseStore.Enforced)Console.WriteLine("Litsentsiga ehitus: kontroll sees");
else Check(LicenseStore.Status() is {Enforced:false,Valid:true} s && s.Message==LicenseStore.TestBuildMessage,"Test build: no license gate, status says so");
if(OperatingSystem.IsWindows())Console.WriteLine("Device ID: "+LicenseStore.DeviceId);

var emailClaims=new LicenseClaims("Calculaator","email-test","client@example.ee","",now.AddDays(30),"client@example.ee","email");
var emailToken=Issue(emailClaims);
Check(LicenseStore.Verify(emailToken,publicKey,"different-device",now,"CLIENT@EXAMPLE.EE").Valid,"Email-only key accepts matching email on any device");
Check(!LicenseStore.Verify(emailToken,publicKey,"different-device",now,"other@example.ee").Valid,"Wrong email rejected");
var deviceEmail=Issue(emailClaims with {LicenseType="device",DeviceId="device-1"});
Check(LicenseStore.Verify(deviceEmail,publicKey,"device-1",now,"client@example.ee").Valid,"Email and bound device accepted");
Check(!LicenseStore.Verify(deviceEmail,publicKey,"device-2",now,"client@example.ee").Valid,"Copied device-bound key rejected");

var start=new DateTimeOffset(2026,10,5,12,0,0,TimeSpan.Zero);
var trial=new TrialState(start,start,"device-1");
Check(TrialPolicy.Evaluate(trial,"device-1",start).Valid,"Trial starts with 30 days");
Check(TrialPolicy.Evaluate(trial,"device-1",start.AddDays(30).AddSeconds(-1)).Valid,"Trial valid immediately before deadline");
Check(!TrialPolicy.Evaluate(trial,"device-1",start.AddDays(30)).Valid,"Trial locks at exact 30-day deadline");
Check(!TrialPolicy.Evaluate(trial,"device-2",start).Valid,"Trial from another device rejected");
Check(!TrialPolicy.Evaluate(trial with { LastSeenUtc=start.AddDays(10) },"device-1",start).Valid,"Clock rollback rejected");
Check(TrialPolicy.Evaluate(trial,"device-1",start.AddDays(31)).Message.Contains("jyri.vahter@hotmail.com"),"Expiry includes administrator contact");

if(OperatingSystem.IsWindows())
{
    string folder=Path.Combine(Path.GetTempPath(),"Calculaator-Trial-Test-"+Guid.NewGuid().ToString("N"));
    // Isolation proof: the trial below runs in machine scope (machineScope=true) in a temporary folder, which never reads or writes the user's
    // HKCU\Software\Calculaator\Trial witness; the real key is only read (before and after) and must be unchanged.
    string? registryBefore; using(var key=Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Calculaator\Trial"))registryBefore=key?.GetValue("State") as string;
    try
    {
        Check(TrialStore.Status(folder,"test-device",true).Valid,"Protected trial starts");
        string main=Path.Combine(folder,"trial.dat");
        File.Delete(main);
        Check(TrialStore.Status(folder,"test-device",true).Valid && File.Exists(main),"Witness restores missing primary trial without a reset");
        var ended=new TrialState(DateTimeOffset.UtcNow.AddDays(-31),DateTimeOffset.UtcNow.AddMinutes(-1),"test-device");
        File.WriteAllBytes(main,ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(ended),null,DataProtectionScope.LocalMachine));
        Check(!TrialStore.Status(folder,"test-device",true).Valid,"Oldest protected start wins over newer witness");
        File.WriteAllBytes(main,new byte[]{1,2,3});
        Check(!TrialStore.Status(folder,"test-device",true).Valid,"Corrupt trial fails closed");
        string? registryAfter; using(var key=Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Calculaator\Trial"))registryAfter=key?.GetValue("State") as string;
        Check(registryAfter==registryBefore,"Temporary-folder trial tests leave the user's HKCU trial witness untouched");
    }
    finally{if(Directory.Exists(folder))Directory.Delete(folder,true);}
}
