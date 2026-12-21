using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;
namespace FinestSteelCalculator.Infrastructure.Licensing;

public sealed record TrialState(DateTimeOffset StartedUtc, DateTimeOffset LastSeenUtc, string DeviceId);
public static class TrialPolicy
{
    public const int Days = 30;
    public const string Contact = "Võta ühendust administraatoriga või kirjuta jyri.vahter@hotmail.com.";
    public static LicenseStatus Evaluate(TrialState state,string deviceId,DateTimeOffset now)
    {
        if(state.DeviceId!=deviceId || state.LastSeenUtc<state.StartedUtc || now<state.LastSeenUtc.AddMinutes(-5))
            return new(true,false,deviceId,"Prooviperioodi andmed või arvuti kell vajavad kontrollimist. "+Contact);
        var effectiveNow=now>state.LastSeenUtc?now:state.LastSeenUtc;
        var end=state.StartedUtc.AddDays(Days);
        if(effectiveNow>=end)return new(true,false,deviceId,"30-päevane prooviperiood on lõppenud. Sisesta litsentsivõti. "+Contact);
        int days=(int)Math.Ceiling((end-effectiveNow).TotalDays);
        return new(true,true,deviceId,$"Prooviperiood: alles {days} päeva; lõpeb {end.ToLocalTime():dd.MM.yyyy HH:mm}. "+Contact);
    }
}

/// <summary>Protected trial timestamps outside the application/configuration folder. A second witness
/// survives deletion of the primary file. This is local tamper resistance, not a substitute for online activation.</summary>
public static class TrialStore
{
    public static LicenseStatus Status(string directory,string deviceId,bool machineScope=false)
    {
        // DPAPI ja registri API-d on ainult Windowsis. Mujal ei saa prooviaega turvaliselt kontrollida, seega jääb see lukku (ei kuku erandiga).
        if(!OperatingSystem.IsWindows())
            return new(true,false,deviceId,"Prooviperioodi andmeid saab kontrollida ainult Windowsis. Sisesta litsentsivõti. "+TrialPolicy.Contact);
        try
        {
            // Serialize first-start creation and clock updates across parallel launches.
            string name="CalculaatorTrial_"+Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(directory))));
            using var gate=new Mutex(false,name);
            bool acquired=false;
            try
            {
                try{acquired=gate.WaitOne(TimeSpan.FromSeconds(5));}catch(AbandonedMutexException){acquired=true;}
                if(!acquired)throw new IOException("Prooviperioodi andmed on kasutusel.");
                Directory.CreateDirectory(directory);
                var scope=machineScope?DataProtectionScope.LocalMachine:DataProtectionScope.CurrentUser;
                var main=Path.Combine(directory,"trial.dat");
                var witness=Path.Combine(directory,"trial.witness.dat");
                var states=new List<TrialState>();
                [SupportedOSPlatform("windows")] void Read(byte[] bytes)=>states.Add(JsonSerializer.Deserialize<TrialState>(ProtectedData.Unprotect(bytes,null,scope))??throw new InvalidDataException("Tühi prooviperiood."));
                if(File.Exists(main))Read(File.ReadAllBytes(main));
                if(File.Exists(witness))Read(File.ReadAllBytes(witness));
                using var registry=machineScope?null:Registry.CurrentUser.CreateSubKey(@"Software\Calculaator\Trial");
                if(registry?.GetValue("State") is string backup)Read(Convert.FromBase64String(backup));
                var now=DateTimeOffset.UtcNow;
                // Keep the earliest start and latest observation. Reinstalling settings cannot restart the trial.
                var state=states.Count==0?new TrialState(now,now,deviceId):new TrialState(states.Min(s=>s.StartedUtc),states.Max(s=>s.LastSeenUtc),deviceId);
                if(states.Any(s=>s.DeviceId!=deviceId || s.LastSeenUtc<s.StartedUtc))throw new InvalidDataException("Vigased prooviperioodi andmed.");
                var result=TrialPolicy.Evaluate(state,deviceId,now);
                if(!result.Valid)return result;
                state=state with {LastSeenUtc=now>state.LastSeenUtc?now:state.LastSeenUtc};
                var encoded=ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(state),null,scope);
                void Write(string path){var temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";try{File.WriteAllBytes(temp,encoded);File.Move(temp,path,true);}finally{if(File.Exists(temp))File.Delete(temp);}}
                Write(main);Write(witness);registry?.SetValue("State",Convert.ToBase64String(encoded),RegistryValueKind.String);
                return result;
            }
            finally{if(acquired)gate.ReleaseMutex();}
        }
        catch(Exception e) when(e is CryptographicException or JsonException or IOException or UnauthorizedAccessException or FormatException or ArgumentException or System.Security.SecurityException)
        {return new(true,false,deviceId,"Prooviperioodi andmeid ei saanud kontrollida. Sisesta litsentsivõti. "+TrialPolicy.Contact);}
    }
}
