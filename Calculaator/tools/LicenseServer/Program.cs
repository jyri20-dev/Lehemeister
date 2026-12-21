using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.RateLimiting;
using Calculaator.LicenseGenerator;
using Calculaator.OwnerServer;
using MailKit.Security;
using MimeKit;
using Microsoft.AspNetCore.RateLimiting;

if(args.Contains("--initialize-vault"))
{
    string directory=Environment.GetEnvironmentVariable("LICENSE_DATA")??"/data";
    Directory.CreateDirectory(directory);
    string target=Path.Combine(directory,"issuer.keyvault");
    if(File.Exists(target)){Console.Error.WriteLine("Hoidla on olemas. Seda ei kirjutata üle.");return;}
    if(Console.IsInputRedirected){Console.Error.WriteLine("Kasuta interaktiivset terminali (-it).");return;}
    string ReadPassword(string prompt){
        Console.Write(prompt);var value=new System.Text.StringBuilder();
        while(true){var key=Console.ReadKey(true);if(key.Key==ConsoleKey.Enter){Console.WriteLine();return value.ToString();}
            if(key.Key==ConsoleKey.Backspace){if(value.Length>0)value.Length--;}else if(!char.IsControl(key.KeyChar))value.Append(key.KeyChar);}
    }
    var password=ReadPassword("Uue hoidla parool (vähemalt 12 märki): ");
    if(password!=ReadPassword("Korda parooli: ")){Console.Error.WriteLine("Paroolid ei ühti.");return;}
    using var key=ECDsa.Create(ECCurve.NamedCurves.nistP256);
    try{
        var bytes=KeyVault.Encrypt(key,password);
        using(var file=new FileStream(target,FileMode.CreateNew,FileAccess.Write,FileShare.None))file.Write(bytes);
        File.WriteAllText(Path.Combine(directory,"issuer-public-key.pem"),key.ExportSubjectPublicKeyInfoPem());
        Console.WriteLine("Uus hoidla loodud. Lisa avalik võti Calculaatori uue versiooni lähtekoodi ja ehita programm uuesti.");
    }catch(ArgumentException){Console.Error.WriteLine("Parool peab olema 12–500 märki.");}
    return;
}

const string ServiceVersion="1.4.3";
const string HeartbeatPath="/licenses/heartbeat";
var startedAt=DateTimeOffset.UtcNow;
// Reverse proxy (DSM) ühendub 127.0.0.1-lt; ainult siis usaldatakse X-Forwarded-For esimest väärtust kiiruspiirangu võtmena.
static string ClientKey(HttpContext c)
{
    var remote=c.Connection.RemoteIpAddress;
    if(remote!=null&&System.Net.IPAddress.IsLoopback(remote)&&c.Request.Headers.TryGetValue("X-Forwarded-For",out var forwarded))
    {
        var first=forwarded.ToString().Split(',')[0].Trim();
        if(System.Net.IPAddress.TryParse(first,out var parsed))return parsed.ToString();
    }
    return remote?.ToString()??"unknown";
}
var builder=WebApplication.CreateBuilder(new WebApplicationOptions{Args=args,ContentRootPath=AppContext.BaseDirectory});
builder.Logging.ClearProviders(); // SMTP responses, codes, tokens and passwords must not enter logs.
builder.WebHost.ConfigureKestrel(k=>k.Limits.MaxRequestBodySize=32768);
builder.Services.AddRateLimiter(options=>
{
    options.RejectionStatusCode=429;
    options.GlobalLimiter=PartitionedRateLimiter.Create<HttpContext,string>(c=>c.Request.Path=="/health"||!c.Request.Path.StartsWithSegments("/owner")&&!c.Request.Path.StartsWithSegments("/vault")&&!c.Request.Path.StartsWithSegments("/licenses")&&!c.Request.Path.StartsWithSegments("/activation")
        ?RateLimitPartition.GetNoLimiter("assets")
        // Jüri 09.11: arvutite elusolekuteated on oma piiriga IP kaupa, et need ei sööks halduri 90 päringut minutis.
        :c.Request.Path==HeartbeatPath?RateLimitPartition.GetFixedWindowLimiter("heartbeat:"+ClientKey(c),_=>new(){PermitLimit=60,Window=TimeSpan.FromMinutes(10),QueueLimit=0})
        :RateLimitPartition.GetFixedWindowLimiter("global",_=>new(){PermitLimit=90,Window=TimeSpan.FromMinutes(1),QueueLimit=0}));
    options.AddFixedWindowLimiter("activation-create",o=>{o.PermitLimit=20;o.Window=TimeSpan.FromHours(1);o.QueueLimit=0;});
    options.AddFixedWindowLimiter("owner-dsm",o=>{o.PermitLimit=30;o.Window=TimeSpan.FromMinutes(10);o.QueueLimit=0;});
    options.AddFixedWindowLimiter("heartbeat-all",o=>{o.PermitLimit=600;o.Window=TimeSpan.FromMinutes(10);o.QueueLimit=0;});
});
var app=builder.Build();app.UseRateLimiter();
using var auth=new OwnerAuthentication();
string data=Environment.GetEnvironmentVariable("LICENSE_DATA")??"/data";
Directory.CreateDirectory(data);
string vaultPath=Path.Combine(data,"issuer.keyvault");
void WriteVault(byte[] bytes){
    string temporary=vaultPath+"."+Guid.NewGuid().ToString("N")+".tmp";
    try{File.WriteAllBytes(temporary,bytes);File.Move(temporary,vaultPath,false);}
    finally{if(File.Exists(temporary))File.Delete(temporary);}
}
var registry=new LicenseRegistry(data);
var devices=new DeviceRegistry(data);
string publicKeyPath=Path.Combine(data,"issuer-public-key.pem");
// Avalik kontrollvõti (mitte saladus) salvestatakse hoidla avamisel, et elusolekuteadete allkirja saaks kontrollida ka lukus hoidlaga.
void RememberPublicKey(System.Security.Cryptography.ECDsa issuer){
    string pem=issuer.ExportSubjectPublicKeyInfoPem();
    if(File.Exists(publicKeyPath)&&File.ReadAllText(publicKeyPath)==pem)return;
    string temporary=publicKeyPath+"."+Guid.NewGuid().ToString("N")+".tmp";
    try{File.WriteAllText(temporary,pem);File.Move(temporary,publicKeyPath,true);}
    finally{if(File.Exists(temporary))File.Delete(temporary);}
}
string? KnownPublicKey()=>File.Exists(publicKeyPath)?File.ReadAllText(publicKeyPath):null;
string Secret(string name)
{
    var file=Environment.GetEnvironmentVariable(name+"_FILE");
    if(string.IsNullOrWhiteSpace(file))throw new InvalidOperationException("Serveri saladus on seadistamata.");
    return File.ReadAllText(file).TrimEnd('\r','\n');
}
string Token(HttpContext c)=>c.Request.Headers.Authorization.ToString() is string h&&h.StartsWith("Bearer ",StringComparison.Ordinal)?h[7..]:"";
OwnerSession? Session(HttpContext c)=>auth.Get(Token(c));
var sendLock=new SemaphoreSlim(1,1);
var vaultCreateLock=new object();
var auditLock=new object();
app.Use(async(context,next)=>
{
    // Same-origin browser requests only; desktop clients use bearer tokens over HTTPS.
    if(context.Request.Headers.TryGetValue("Origin",out var origin)){
        bool local=context.Connection.RemoteIpAddress!=null&&System.Net.IPAddress.IsLoopback(context.Connection.RemoteIpAddress);
        if(!Uri.TryCreate(origin.ToString(),UriKind.Absolute,out var uri)||uri.UserInfo.Length>0||uri.AbsolutePath!="/"||uri.Query.Length>0||uri.Fragment.Length>0||
            !string.Equals(uri.Authority,context.Request.Host.Value,StringComparison.OrdinalIgnoreCase)||
            (uri.Scheme!="https"&&!(local&&uri.IsLoopback&&uri.Scheme=="http"))){context.Response.StatusCode=403;return;}
    }
    context.Response.Headers.CacheControl="no-store";
    context.Response.Headers["Content-Security-Policy"]="default-src 'self'; script-src 'self'; style-src 'self'; connect-src 'self'; img-src 'self'; base-uri 'none'; frame-ancestors 'none'; form-action 'self'";
    context.Response.Headers["X-Content-Type-Options"]="nosniff";
    context.Response.Headers["Referrer-Policy"]="no-referrer";
    try { await next(); }
    catch(ArgumentException){context.Response.StatusCode=400;await context.Response.WriteAsJsonAsync(new{message="Vigased andmed või vale võtmehoidla parool."});}
    catch(CryptographicException){context.Response.StatusCode=400;await context.Response.WriteAsJsonAsync(new{message="Võtmehoidla parool on vale või hoidla rikutud."});}
    catch(Exception){context.Response.StatusCode=503;await context.Response.WriteAsJsonAsync(new{message="Teenus pole valmis. Kontrolli NAS-i teenuse seadistust."});}
});
app.UseStaticFiles();
app.MapGet("/",()=>Results.Redirect("/index.html"));
app.MapGet("/health",()=>Results.Ok(new{service="Calculaator owner licensing",version=ServiceVersion,vaultExists=File.Exists(vaultPath),smtpConfigured=File.Exists(Environment.GetEnvironmentVariable("SMTP_PASSWORD_FILE"))}));
app.MapPost("/owner/code",async(CodeRequest request,CancellationToken ct)=>
{
    if(!await sendLock.WaitAsync(0,ct))return Results.StatusCode(429);
    OwnerChallenge? challenge=null;
    try
    {
        // Persist the daily send limit across restarts. Only two fixed recipients are permitted.
        string limitPath=Path.Combine(data,"mail-limit.json");
        var limits=File.Exists(limitPath)?JsonSerializer.Deserialize<MailLimit>(File.ReadAllText(limitPath))!:new MailLimit(DateTime.UtcNow.ToString("yyyy-MM-dd"),0);
        string today=DateTime.UtcNow.ToString("yyyy-MM-dd");if(limits.Day!=today)limits=new(today,0);
        if(limits.Count>=20)return Results.StatusCode(429);
        try {challenge=auth.Begin(request.Email);}catch(InvalidOperationException){return Results.StatusCode(429);}
        limits=limits with {Count=limits.Count+1};File.WriteAllText(limitPath+".tmp",JsonSerializer.Serialize(limits));File.Move(limitPath+".tmp",limitPath,true);
        var message=new MimeMessage();message.From.Add(new MailboxAddress("Calculaator litsentsid","licens@portfoolio.eu"));message.To.Add(MailboxAddress.Parse(challenge.Email));
        message.Subject="Calculaatori litsentsihalduri kontrollkood";
        message.Body=new TextPart("plain"){Text=$"Sinu kontrollkood on {challenge.Code}. Kood kehtib 5 minutit ja seda saab kasutada ühe korra. Ära jaga seda teistega. Kui sa koodi ei tellinud, jäta see kiri tähelepanuta.\n\nCalculaatori autor: Jüri Vahter."};
        using var smtp=new MailKit.Net.Smtp.SmtpClient {Timeout=30000};
        await smtp.ConnectAsync("mail.portfoolio.eu",465,SecureSocketOptions.SslOnConnect,ct);
        await smtp.AuthenticateAsync("licens@portfoolio.eu",Secret("SMTP_PASSWORD"),ct);
        await smtp.SendAsync(message,ct);await smtp.DisconnectAsync(true,ct);
        return Results.Ok(new{id=challenge.Id,expires=challenge.Expires});
    }
    catch {if(challenge!=null)auth.Abort(challenge.Id);return Results.Json(new{message="Kontrollkoodi saatmine ebaõnnestus. Kontrolli NAS-is SMTP seadistust."},statusCode:503);}
    finally {sendLock.Release();}
});
app.MapPost("/owner/verify",(VerifyRequest r)=>
{
    var result=auth.Verify(r.Id??"",r.Code??"");
    return result is { } verified?Results.Ok(new{token=verified.Token,email=verified.Session.Email,expires=verified.Session.Expires}):Results.Json(new{message="Kood on vale, aegunud või kasutatud."},statusCode:401);
});
// Jüri 09.11 (1.4.1): DSM-i administraator ilma meilikoodita. Ainult paketi api.cgi teab saladust (X-Calc-Bridge);
// võtmehoidla parool jääb privaatvõtme avamiseks kohustuslikuks.
var dsmBridge=new DsmBridge(()=>Environment.GetEnvironmentVariable("DSM_BRIDGE_FILE") is { Length:>0 } f&&File.Exists(f)?File.ReadAllText(f):null);
app.MapPost("/owner/dsm",(HttpContext c,DsmSessionRequest? r)=>
{
    string user=r?.User??"";
    switch(dsmBridge.Authorize(c.Request.Headers["X-Calc-Bridge"].ToString(),user))
    {
        case DsmBridgeResult.RateLimited:return Results.StatusCode(429);
        case DsmBridgeResult.NotConfigured:return Results.Json(new{message="DSM-i sild on seadistamata (dsm_bridge.txt puudub)."},statusCode:503);
        case DsmBridgeResult.Unauthorized:return Results.Json(new{message="DSM-i silla tunnus ei sobi."},statusCode:401);
        case DsmBridgeResult.BadUser:return Results.Json(new{message="Vigane DSM-i kasutajanimi."},statusCode:400);
    }
    var created=auth.CreateTrustedSession("DSM: "+user);
    lock(auditLock)File.AppendAllText(Path.Combine(data,"owner-login-audit.jsonl"),JsonSerializer.Serialize(new{time=DateTimeOffset.UtcNow,kind="dsm",owner=created.Session.Email})+Environment.NewLine);
    return Results.Ok(new{token=created.Token,email=created.Session.Email,expires=created.Session.Expires});
}).RequireRateLimiting("owner-dsm");
app.MapPost("/owner/logout",(HttpContext c)=>{auth.Logout(Token(c));return Results.Ok(new{loggedOut=true});});
app.MapPost("/vault/lock",(HttpContext c)=>{var session=Session(c);if(session==null)return Results.Unauthorized();lock(session.Sync){session.Issuer?.Dispose();session.Issuer=null;}return Results.Ok(new{locked=true});});
app.MapGet("/vault/public-key",(HttpContext c)=>{
    var session=Session(c);if(session==null)return Results.Unauthorized();
    lock(session.Sync){if(session.Revoked||session.Issuer==null)return Results.Unauthorized();return Results.Text(session.Issuer.ExportSubjectPublicKeyInfoPem(),"application/x-pem-file");}
});
app.MapGet("/vault/backup",(HttpContext c)=>{
    var session=Session(c);if(session==null)return Results.Unauthorized();
    lock(session.Sync){if(session.Revoked||session.Issuer==null)return Results.Unauthorized();return Results.File(File.ReadAllBytes(vaultPath),"application/octet-stream","Calculaator-issuer.keyvault");}
});
app.MapPost("/vault/unlock",(HttpContext c,VaultRequest r)=>
{
    var session=Session(c);if(session==null)return Results.Unauthorized();
    lock(session.Sync)
    {
        if(session.Revoked || session.Expires<=DateTimeOffset.UtcNow)return Results.Unauthorized();
        if(!File.Exists(vaultPath))return Results.Json(new{message="NAS-is puudub olemasoleva väljaandja võtmehoidla."},statusCode:409);
        var issuer=KeyVault.Unlock(File.ReadAllBytes(vaultPath),r.Password);session.Issuer?.Dispose();session.Issuer=issuer;
        RememberPublicKey(issuer);
        return Results.Ok(new{publicKey=issuer.ExportSubjectPublicKeyInfoPem()});
    }
});
app.MapPost("/vault/import",(HttpContext c,ImportRequest r)=>
{
    var session=Session(c);if(session==null)return Results.Unauthorized();
    lock(session.Sync)lock(vaultCreateLock)
    {
        if(session.Revoked||session.Expires<=DateTimeOffset.UtcNow)return Results.Unauthorized();
        if(File.Exists(vaultPath))return Results.Json(new{message="NAS-is on võtmehoidla juba olemas. Seda ei kirjutata üle."},statusCode:409);
        if(string.IsNullOrWhiteSpace(r.Vault)||r.Vault.Length>22000)return Results.BadRequest();
        byte[] bytes;try{bytes=Convert.FromBase64String(r.Vault);}catch(FormatException){return Results.BadRequest();}
        using var issuer=KeyVault.Unlock(bytes,r.Password);
        WriteVault(bytes);
        RememberPublicKey(issuer);
        return Results.Ok(new{publicKey=issuer.ExportSubjectPublicKeyInfoPem()});
    }
});
app.MapPost("/vault/create",(HttpContext c,VaultRequest r)=>
{
    var session=Session(c);if(session==null)return Results.Unauthorized();
    lock(session.Sync)lock(vaultCreateLock)
    {
        if(session.Revoked||session.Expires<=DateTimeOffset.UtcNow)return Results.Unauthorized();
        if(File.Exists(vaultPath))return Results.Json(new{message="Võtmehoidla on juba olemas. Uut võtit ei looda."},statusCode:409);
        using var issuer=ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var bytes=KeyVault.Encrypt(issuer,r.Password);
        WriteVault(bytes);
        session.Issuer?.Dispose();session.Issuer=KeyVault.Unlock(bytes,r.Password);
        RememberPublicKey(issuer);
        return Results.Ok(new{publicKey=issuer.ExportSubjectPublicKeyInfoPem()});
    }
});
app.MapPost("/licenses/issue",(HttpContext c,IssueRequest r)=>
{
    var session=Session(c);if(session==null)return Results.Unauthorized();
    lock(session.Sync)
    {
        if(session.Revoked || session.Expires<=DateTimeOffset.UtcNow)return Results.Unauthorized();
        if(session.Issuer==null)return Results.Json(new{message="Ava esmalt NAS-i võtmehoidla."},statusCode:409);
        var license=registry.Issue(r.Email,r.Device,r.Expires,session.Email,(email,device,expires)=>KeyVault.Issue(session.Issuer,email,device,expires));
        // Audit contains the operator and recipient, never activation codes, passwords or issued tokens.
        lock(auditLock)File.AppendAllText(Path.Combine(data,"issued-audit.jsonl"),JsonSerializer.Serialize(new{time=DateTimeOffset.UtcNow,owner=session.Email,recipient=r.Email,deviceBound=r.Device!=null,expires=r.Expires})+Environment.NewLine);
        return Results.Ok(new{token=license.Token,id=license.Id});
    }
});
app.MapGet("/licenses/history",(HttpContext c)=>Session(c)==null?Results.Unauthorized():Results.Ok(registry.History()));
// Jüri 09.11 „Mis on ühendatud”: Calculaator teatab käivitusel ja iga 6 h järel. Avalik, kuid ainult kehtiva allkirjaga litsents
// ja sellega seotud arvuti salvestatakse. Töölauaprogrammil pole Origin-päist (lubatud); brauseri päritolukontroll jääb samaks.
app.MapPost(HeartbeatPath,async(HttpContext c,CancellationToken ct)=>
{
    const long limit=8192;
    var size=c.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>();
    if(size is { IsReadOnly:false })size.MaxRequestBodySize=limit;
    if(c.Request.ContentLength>limit)return Results.StatusCode(413);
    if(!c.Request.HasJsonContentType())return Results.StatusCode(415);
    HeartbeatRequest? body;
    try{body=await c.Request.ReadFromJsonAsync<HeartbeatRequest>(ct);}
    catch(Exception e) when(e is JsonException or IOException){return Results.BadRequest();}
    return devices.Record(body,KnownPublicKey(),registry.ContainsToken) switch
    {
        HeartbeatResult.Recorded=>Results.NoContent(),
        HeartbeatResult.Throttled=>Results.StatusCode(429),
        HeartbeatResult.Unverifiable=>Results.Json(new{message="NAS ei tunne veel väljaandja avalikku võtit. Haldur peab võtmehoidla korra avama."},statusCode:409),
        HeartbeatResult.InvalidInput=>Results.BadRequest(),
        _=>Results.StatusCode(403)
    };
}).RequireRateLimiting("heartbeat-all");
app.MapGet("/licenses/devices",(HttpContext c)=>devices.ListFor(Session(c)) is { } list?Results.Ok(list):Results.Unauthorized());
// Ülevaate päis: teenuse versioon, tööaeg ja hoidla olek (lukus/avatud selles seansis). Saladusi ei sisalda.
app.MapGet("/owner/status",(HttpContext c)=>{
    var session=Session(c);if(session==null)return Results.Unauthorized();
    bool unlocked;lock(session.Sync)unlocked=!session.Revoked&&session.Issuer!=null;
    var now=DateTimeOffset.UtcNow;
    return Results.Ok(new{version=ServiceVersion,started=startedAt,uptimeSeconds=(long)(now-startedAt).TotalSeconds,now,
        vaultExists=File.Exists(vaultPath),vaultUnlocked=unlocked,publicKeyKnown=File.Exists(publicKeyPath),
        smtpConfigured=File.Exists(Environment.GetEnvironmentVariable("SMTP_PASSWORD_FILE")),deviceCount=devices.Count});
});
app.MapGet("/activation/requests",(HttpContext c)=>Session(c)==null?Results.Unauthorized():Results.Ok(registry.Requests().Select(r=>new{r.Id,r.Email,r.Device,r.Note,r.Created,r.State,r.Reason})));
app.MapPost("/activation/request",(ActivationCreate r)=>{
    var result=registry.Request(r.Email,r.Device,r.Note);return Results.Ok(new{id=result.Request.Id,pollToken=result.PollToken,state=result.Request.State});
}).RequireRateLimiting("activation-create");
app.MapPost("/activation/status",(ActivationPoll r)=>{
    var request=registry.Poll(r.Id,r.PollToken);if(request==null)return Results.NotFound();
    var license=request.LicenseId==null?null:registry.GetLicense(request.LicenseId);
    return Results.Ok(new{state=request.State,reason=request.Reason,email=request.Email,token=license?.Token,expires=license?.Expires});
});
app.MapPost("/activation/approve",(HttpContext c,ActivationApprove r)=>{
    var session=Session(c);if(session==null)return Results.Unauthorized();
    lock(session.Sync){
        if(session.Revoked||session.Issuer==null)return Results.Json(new{message="Ava esmalt võtmehoidla."},statusCode:409);
        var license=registry.Approve(r.Id,r.Expires,session.Email,(email,device,expires)=>KeyVault.Issue(session.Issuer,email,device,expires));
        return Results.Ok(new{id=license.Id,token=license.Token});
    }
});
app.MapPost("/activation/reject",(HttpContext c,ActivationReject r)=>{
    if(Session(c)==null)return Results.Unauthorized();registry.Reject(r.Id,r.Reason);return Results.Ok(new{rejected=true});
});
await app.RunAsync();
record CodeRequest(string Email);
record VerifyRequest(string Id,string Code);
record DsmSessionRequest(string? User);
record VaultRequest(string Password);
record ImportRequest(string Vault,string Password);
record IssueRequest(string Email,string? Device,DateTimeOffset Expires);
record MailLimit(string Day,int Count);
record ActivationCreate(string Email,string Device,string? Note);
record ActivationPoll(string Id,string PollToken);
record ActivationApprove(string Id,DateTimeOffset Expires);
record ActivationReject(string Id,string? Reason);
