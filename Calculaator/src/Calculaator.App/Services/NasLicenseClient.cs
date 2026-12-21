using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using FinestSteelCalculator.Infrastructure.Licensing;

namespace FinestSteelCalculator.App.Wpf.Services;

public sealed record NasActivation(string Server,string Email,string? Id=null,string? PollToken=null);
public static class NasLicenseClient
{
    static readonly HttpClient client=new(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false}){Timeout=TimeSpan.FromSeconds(30)};
    static string SettingsPath=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"FinestSteelCalculator","Licensing","nas-activation.dat");
    public static Uri Endpoint(string server,string route)
    {
        if(!Uri.TryCreate(server.Trim(),UriKind.Absolute,out var uri)||uri.Scheme!="https"||uri.UserInfo.Length>0||uri.Query.Length>0||uri.Fragment.Length>0||uri.AbsolutePath!="/")
            throw new ArgumentException("Sisesta NAS-i litsentsiteenuse HTTPS-aadress, näiteks https://litsents.sinudomeen.ee.");
        return new Uri(uri,route);
    }
    public static NasActivation? Read()
    {
        if(!File.Exists(SettingsPath))return null;
        return JsonSerializer.Deserialize<NasActivation>(ProtectedData.Unprotect(File.ReadAllBytes(SettingsPath),null,DataProtectionScope.CurrentUser));
    }
    static void Save(NasActivation value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        var bytes=ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(value),null,DataProtectionScope.CurrentUser);
        string temporary=SettingsPath+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{File.WriteAllBytes(temporary,bytes);File.Move(temporary,SettingsPath,true);}finally{if(File.Exists(temporary))File.Delete(temporary);}
    }
    static async Task<JsonElement> Post(string server,string path,object body)
    {
        using var response=await client.PostAsJsonAsync(Endpoint(server,path),body);
        if(response.StatusCode==System.Net.HttpStatusCode.NotFound)throw new KeyNotFoundException("NAS-is ei leitud seda taotlust. Saada uus litsentsitaotlus.");
        if(!response.IsSuccessStatusCode){string message=response.StatusCode==System.Net.HttpStatusCode.TooManyRequests?"NAS-i taotluste limiit on täis. Proovi hiljem.":"NAS ei saanud taotlust töödelda. Kontrolli teenuse aadressi.";
            try{using var error=JsonDocument.Parse(await response.Content.ReadAsStringAsync());if(error.RootElement.TryGetProperty("message",out var m))message=m.GetString()??message;}catch(JsonException){}
            throw new InvalidOperationException(message);}
        using var json=JsonDocument.Parse(await response.Content.ReadAsStringAsync());return json.RootElement.Clone();
    }
    public static async Task Request(string server,string email)
    {
        server=Endpoint(server,"/").GetLeftPart(UriPartial.Authority);
        email=LicenseProtocol.NormalizeEmail(email);
        var old=Read();
        if(old?.Id!=null&&old.Server==server.Trim()&&old.Email==email)throw new ArgumentException("Sellele meiliaadressile on taotlus juba saadetud. Vajuta „Kontrolli NAS-i vastust“.");
        var result=await Post(server,"/activation/request",new{email,device=LicenseStore.DeviceId,note="Calculaatori litsentsivaade"});
        Save(new(server.Trim(),email,result.GetProperty("id").GetString(),result.GetProperty("pollToken").GetString()));
    }
    public static async Task<(string Message,string? Token,string Email)> Check(string server)
    {
        server=Endpoint(server,"/").GetLeftPart(UriPartial.Authority);
        var pending=Read()??throw new ArgumentException("Saada esmalt litsentsitaotlus NAS-i.");
        if(pending.Id==null||pending.PollToken==null||pending.Server!=server.Trim())throw new ArgumentException("Selle NAS-i jaoks pole salvestatud taotlust.");
        JsonElement result;
        try{result=await Post(server,"/activation/status",new{id=pending.Id,pollToken=pending.PollToken});}
        catch(KeyNotFoundException){Save(new(pending.Server,pending.Email));throw;}
        string state=result.GetProperty("state").GetString()??"";
        if(state=="approved"){
            var token=result.GetProperty("token").GetString()??throw new ArgumentException("NAS-i litsentsivõti puudub.");
            // The server cannot replace the program's trusted issuer key.
            LicenseStore.Save(token,pending.Email);
            Save(new(pending.Server,pending.Email));
            return("NAS kinnitas litsentsi. Võti on selles arvutis aktiveeritud.",token,pending.Email);
        }
        if(state=="rejected"){Save(new(pending.Server,pending.Email));return(result.GetProperty("reason").GetString()??"Haldur lükkas taotluse tagasi.",null,pending.Email);}
        return("Taotlus ootab NAS-is halduri kinnitust.",null,pending.Email);
    }

    // Jüri 09.11 „Mis on ühendatud”: programm teatab NAS-i litsentsiteenusele käivitusel ja iga 6 tunni järel arvuti nime,
    // Windowsi kasutaja, versiooni ja oma allkirjastatud litsentsi (server kontrollib allkirja ja arvuti seost).
    // Ainult HTTPS (sama Endpoint-reegel nagu taotlusel), ainult taustalõimel; ei viska, ei teata kasutajale, võrguta vaikib.
    public static readonly TimeSpan HeartbeatInterval=TimeSpan.FromHours(6);
    static System.Threading.Timer? heartbeatTimer;
    static int heartbeatRunning;
    public static void StartHeartbeat(string appVersion)
    {
        if(heartbeatTimer!=null)return;
        // Väike viivitus: käivituse ajal ei konkureerita akna laadimisega.
        heartbeatTimer=new System.Threading.Timer(_=>{_=Heartbeat(appVersion);},null,TimeSpan.FromSeconds(15),HeartbeatInterval);
    }
    public static async Task<bool> Heartbeat(string appVersion)
    {
        if(Interlocked.Exchange(ref heartbeatRunning,1)==1)return false;
        try
        {
            await Task.Yield();
            string? server=Read()?.Server;
            if(string.IsNullOrWhiteSpace(server))return false;
            var endpoint=Endpoint(server,"/licenses/heartbeat");
            string token=LicenseStore.Read();
            if(string.IsNullOrWhiteSpace(token))return false;
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(15));
            using var response=await client.PostAsJsonAsync(endpoint,new{license=token.Trim(),device=LicenseStore.DeviceId,
                computer=Environment.MachineName,user=Environment.UserName,appVersion},timeout.Token).ConfigureAwait(false);
            return response.IsSuccessStatusCode;
        }
        catch(Exception){return false;}
        finally{Volatile.Write(ref heartbeatRunning,0);}
    }
    /// <summary>Jätab litsentsivaates sisestatud NAS-i aadressi meelde (ka failist imporditud litsentsi korral), et teated jõuaksid NAS-i.
    /// Pooleliolevat teise NAS-i taotlust üle ei kirjutata. Ei viska.</summary>
    public static void RememberServer(string server)
    {
        try
        {
            if(string.IsNullOrWhiteSpace(server))return;
            server=Endpoint(server,"/").GetLeftPart(UriPartial.Authority);
            var old=Read();
            if(old?.Server==server||old?.Id!=null)return;
            Save(new(server,old?.Email??""));
        }
        catch(Exception){}
    }
}
