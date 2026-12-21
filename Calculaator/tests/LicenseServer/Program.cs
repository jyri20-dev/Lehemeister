using Calculaator.OwnerServer;
using Calculaator.LicenseGenerator;
using FinestSteelCalculator.Infrastructure.Licensing;
using System.Security.Cryptography;

int checks=0;
void Check(bool ok,string reason){if(!ok)throw new Exception(reason);checks++;}
var time=new TestClock();
using var auth=new OwnerAuthentication(time);
try{auth.Begin("outsider@example.com");throw new Exception("Unauthorized owner accepted");}catch(ArgumentException){checks++;}
var challenge=auth.Begin("JYRI.VAHTER@HOTMAIL.COM");
Check(challenge.Code.Length==8,"OTP length");
try{auth.Begin(challenge.Email);throw new Exception("Resend throttle absent");}catch(InvalidOperationException){checks++;}
string wrong=challenge.Code=="11111111"?"22222222":"11111111";
for(int i=0;i<5;i++)Check(auth.Verify(challenge.Id,wrong)==null,"Wrong code accepted");
Check(auth.Verify(challenge.Id,challenge.Code)==null,"Attempt limit bypass");
time.Now=time.Now.AddMinutes(1);
challenge=auth.Begin(challenge.Email);
var verified=auth.Verify(challenge.Id,challenge.Code)!.Value;
Check(auth.Verify(challenge.Id,challenge.Code)==null,"Code reused");
Check(auth.Get(verified.Token)!=null,"Session missing");
using var original=ECDsa.Create(ECCurve.NamedCurves.nistP256);
var encrypted=KeyVault.Encrypt(original,"Test only fixture password 987!");
using var restored=KeyVault.Unlock(encrypted,"Test only fixture password 987!");
string license=KeyVault.Issue(restored,"employee@example.com",null,DateTimeOffset.UtcNow.AddDays(1));
Check(LicenseProtocol.Verify(license,original.ExportSubjectPublicKeyInfoPem(),"",DateTimeOffset.UtcNow,"employee@example.com").Valid,"License compatibility");
Check(!LicenseProtocol.Verify(license,original.ExportSubjectPublicKeyInfoPem(),"",DateTimeOffset.UtcNow,"different@example.com").Valid,"Recipient binding");
verified.Session.Issuer=ECDsa.Create(ECCurve.NamedCurves.nistP256);
auth.Logout(verified.Token);
Check(auth.Get(verified.Token)==null&&verified.Session.Revoked&&verified.Session.Issuer==null,"Logout disposal");
time.Now=time.Now.AddMinutes(1);
challenge=auth.Begin("info@katevolu.ee");
time.Now=time.Now.AddMinutes(5);
Check(auth.Verify(challenge.Id,challenge.Code)==null,"Expired OTP accepted");
challenge=auth.Begin("info@katevolu.ee");
verified=auth.Verify(challenge.Id,challenge.Code)!.Value;
time.Now=time.Now.AddMinutes(30);
Check(auth.Get(verified.Token)==null&&verified.Session.Revoked,"Expired session accepted");
var fixture=Path.Combine(Path.GetTempPath(),"calc-license-registry-"+Guid.NewGuid().ToString("N"));
try{
    var registry=new LicenseRegistry(fixture);
    string device=new string('A',64);
    var request=registry.Request("employee@example.com",device,"Fixture request");
    Check(registry.Poll(request.Request.Id,new string('0',64))==null,"Request secret bypass");
    Check(registry.Poll(request.Request.Id,request.PollToken)?.State=="pending","Request not stored");
    var licenseRecord=registry.Approve(request.Request.Id,DateTimeOffset.UtcNow.AddDays(2),"jyri.vahter@hotmail.com",(email,bound,until)=>KeyVault.Issue(original,email,bound,until));
    Check(registry.Poll(request.Request.Id,request.PollToken)?.State=="approved","Approval not delivered");
    Check(LicenseProtocol.Verify(licenseRecord.Token,original.ExportSubjectPublicKeyInfoPem(),device,DateTimeOffset.UtcNow,"employee@example.com").Valid,"Request license not compatible");
    Check(!LicenseProtocol.Verify(licenseRecord.Token,original.ExportSubjectPublicKeyInfoPem(),new string('B',64),DateTimeOffset.UtcNow,"employee@example.com").Valid,"Requested device binding absent");
    Check(registry.Approve(request.Request.Id,DateTimeOffset.UtcNow.AddDays(3),"owner",(a,b,c)=>throw new Exception("Duplicate signature")).Id==licenseRecord.Id,"Approval not idempotent");
    var restarted=new LicenseRegistry(fixture);
    Check(restarted.GetLicense(licenseRecord.Id).Token==licenseRecord.Token,"History not persistent");
    Check(restarted.Poll(request.Request.Id,request.PollToken)?.LicenseId==licenseRecord.Id,"Pending state lost on restart");
    try{restarted.Reject(request.Request.Id,"x");throw new Exception("Approved license rejected as pending");}catch(ArgumentException){checks++;}
    var denied=registry.Request("denied@example.com",device,"");
    registry.Reject(denied.Request.Id,"Fixture rejection");
    Check(registry.Poll(denied.Request.Id,denied.PollToken)?.State=="rejected","Rejection not delivered");
    // Jüri 09.11 „Mis on ühendatud”: elusolekuteade salvestub ainult kehtiva allkirja ja õige arvutiga.
    string pem=original.ExportSubjectPublicKeyInfoPem();
    var beatClock=new TestClock();
    var devices=new DeviceRegistry(Path.Combine(fixture,"devices"),beatClock,maxRecords:2);
    string deviceToken=KeyVault.Issue(original,"employee@example.com",device,DateTimeOffset.UtcNow.AddDays(10));
    HeartbeatRequest Beat(string token,string dev,string computer="TOOJAAM-1")=>new(token,dev,computer,"mari","2.7.32");
    Check(devices.Record(Beat(deviceToken,device),pem)==HeartbeatResult.Recorded,"Valid heartbeat not recorded");
    Check(devices.List() is [{ Computer:"TOOJAAM-1",User:"mari",AppVersion:"2.7.32",Email:"employee@example.com",Online:true }],"Heartbeat record content");
    Check(devices.List()[0].Device==device&&devices.List()[0].LicenseType=="device","Heartbeat device/license type");
    using(var foreign=ECDsa.Create(ECCurve.NamedCurves.nistP256))
        Check(devices.Record(Beat(KeyVault.Issue(foreign,"employee@example.com",device,DateTimeOffset.UtcNow.AddDays(10)),device),pem)==HeartbeatResult.BadSignature,"Foreign signature accepted");
    var parts=deviceToken.Split('.');
    string tampered=parts[0]+"."+LicenseProtocol.Encode(System.Text.Encoding.UTF8.GetBytes(System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(parts[1].Replace('-','+').Replace('_','/').PadRight((parts[1].Length+3)/4*4,'='))).Replace("employee@","intruder@")))+"."+parts[2];
    Check(devices.Record(Beat(tampered,device),pem)==HeartbeatResult.BadSignature,"Tampered payload accepted");
    Check(devices.Record(Beat(deviceToken,new string('B',64)),pem)==HeartbeatResult.DeviceMismatch,"Device mismatch accepted");
    Check(devices.Record(Beat("CALC1.garbage.garbage",device),pem)==HeartbeatResult.BadSignature,"Garbage token accepted");
    Check(devices.Record(Beat(deviceToken,"not-a-device"),pem)==HeartbeatResult.InvalidInput,"Invalid device id accepted");
    Check(devices.Record(null,pem)==HeartbeatResult.InvalidInput,"Empty body accepted");
    Check(devices.Record(Beat(deviceToken,device),pem)==HeartbeatResult.Throttled,"Per-device throttle absent");
    Check(devices.Record(Beat(deviceToken,device),null)==HeartbeatResult.Unverifiable,"Unverifiable license recorded without public key");
    beatClock.Now=beatClock.Now.AddMinutes(2);
    Check(devices.Record(Beat(deviceToken,device),null,t=>t==deviceToken)==HeartbeatResult.Recorded,"Registry-issued token fallback rejected");
    Check(devices.Record(Beat(deviceToken,new string('C',64)),null,t=>t==deviceToken)==HeartbeatResult.DeviceMismatch,"Fallback skips device binding");
    beatClock.Now=beatClock.Now.AddSeconds(5);
    string emailToken=KeyVault.Issue(original,"office@example.com",null,DateTimeOffset.UtcNow.AddDays(10));
    Check(devices.Record(Beat(emailToken,new string('D',64),"KONTOR"),pem)==HeartbeatResult.Recorded,"E-mail license heartbeat rejected");
    Check(devices.Count==2&&devices.List()[0].Computer=="KONTOR","Heartbeat ordering");
    beatClock.Now=beatClock.Now.AddMinutes(2);
    Check(devices.Record(Beat(emailToken,new string('E',64),"KOLMAS"),pem)==HeartbeatResult.Recorded,"Third device rejected");
    Check(devices.Count==2&&devices.List().All(d=>d.Device!=device),"Record cap does not drop the oldest");
    Check(registry.ContainsToken(licenseRecord.Token)&&!registry.ContainsToken(deviceToken),"Issued token lookup");
    var reloaded=new DeviceRegistry(Path.Combine(fixture,"devices"),beatClock,maxRecords:2);
    Check(reloaded.Count==2&&reloaded.List()[0].Computer=="KOLMAS","Heartbeat records not persistent");
    beatClock.Now=beatClock.Now.AddHours(25);
    Check(reloaded.List().All(d=>!d.Online),"Offline after 24 h");
    Check(reloaded.ListFor(null)==null,"Device list without owner session");
    var revoked=new OwnerSession{Email="jyri.vahter@hotmail.com",Expires=beatClock.Now.AddMinutes(30)};revoked.Dispose();
    Check(reloaded.ListFor(revoked)==null,"Device list with revoked session");
    Check(reloaded.ListFor(new OwnerSession{Email="jyri.vahter@hotmail.com",Expires=beatClock.Now.AddMinutes(-1)})==null,"Device list with expired session");
    Check(reloaded.ListFor(new OwnerSession{Email="jyri.vahter@hotmail.com",Expires=beatClock.Now.AddMinutes(30)})?.Count==2,"Device list for owner");
}finally{if(Path.GetFullPath(fixture).StartsWith(Path.GetFullPath(Path.GetTempPath()),StringComparison.OrdinalIgnoreCase)&&Directory.Exists(fixture))Directory.Delete(fixture,true);}
// Jüri 09.11 (1.4.1): DSM-i sild (/owner/dsm) – saladus, kasutajanimi, kiiruspiirang ja tavaline 30-minutiline seanss.
{
    string bridgeSecret=Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
    string? fileContent=bridgeSecret+"\n";
    var bridgeClock=new TestClock();
    var bridge=new DsmBridge(()=>fileContent,bridgeClock);
    Check(bridge.Authorize(bridgeSecret,"jyri")==DsmBridgeResult.Ok,"Bridge rejects valid secret");
    Check(bridge.Authorize(bridgeSecret.ToUpperInvariant(),"DOM\\boss")==DsmBridgeResult.Ok,"Bridge rejects upper-case secret or domain user");
    Check(bridge.Authorize(null,"jyri")==DsmBridgeResult.Unauthorized,"Missing bridge secret accepted");
    Check(bridge.Authorize("","jyri")==DsmBridgeResult.Unauthorized,"Empty bridge secret accepted");
    Check(bridge.Authorize(new string('0',64),"jyri")==DsmBridgeResult.Unauthorized,"Wrong bridge secret accepted");
    Check(bridge.Authorize(bridgeSecret[..63],"jyri")==DsmBridgeResult.Unauthorized,"Truncated bridge secret accepted");
    foreach(var bad in new[]{null,"","-rf","a;id","x\ny"," jyri","jyri ","a\"b",new string('a',65),"ä"})
        Check(bridge.Authorize(bridgeSecret,bad)==DsmBridgeResult.BadUser,"Bad DSM user accepted: "+bad);
    Check(bridge.Authorize(new string('0',64),"a;id")==DsmBridgeResult.Unauthorized,"Bad user checked before secret");
    for(int i=0;i<DsmBridge.MaxPerWindow;i++)bridge.Authorize("x","jyri");
    Check(bridge.Authorize(bridgeSecret,"jyri")==DsmBridgeResult.RateLimited,"Bridge rate limit absent");
    bridgeClock.Now=bridgeClock.Now.Add(DsmBridge.Window);
    Check(bridge.Authorize(bridgeSecret,"jyri")==DsmBridgeResult.Ok,"Bridge rate limit does not reset");
    fileContent=null;
    Check(new DsmBridge(()=>fileContent).Authorize(bridgeSecret,"jyri")==DsmBridgeResult.NotConfigured,"Missing secret file accepted");
    fileContent="short";
    Check(new DsmBridge(()=>fileContent).Authorize("short","jyri")==DsmBridgeResult.NotConfigured,"Weak secret file accepted");
    var dsmClock=new TestClock();
    using var dsmAuth=new OwnerAuthentication(dsmClock);
    var first=dsmAuth.CreateTrustedSession("DSM: jyri");
    Check(first.Token.Length==64&&first.Token.All(Uri.IsHexDigit)&&first.Session.Email=="DSM: jyri","Trusted session token shape");
    Check(first.Session.Expires==dsmClock.Now.AddMinutes(30)&&dsmAuth.Get(first.Token)!=null,"Trusted session is not the normal 30-minute session");
    var second=dsmAuth.CreateTrustedSession("DSM: jyri");
    Check(dsmAuth.Get(first.Token)==null&&first.Session.Revoked&&dsmAuth.Get(second.Token)!=null,"Previous DSM session not replaced");
    dsmClock.Now=dsmClock.Now.AddMinutes(30);
    Check(dsmAuth.Get(second.Token)==null,"Trusted session does not expire");
    try{dsmAuth.CreateTrustedSession("");throw new Exception("Empty label accepted");}catch(ArgumentException){checks++;}
}
Console.WriteLine($"{checks} checks passed. OTP, sessions, signatures, approval, polling secrecy, persistent history, heartbeat validation and DSM bridge.");
sealed class TestClock:TimeProvider
{
    public DateTimeOffset Now=DateTimeOffset.UtcNow;
    public override DateTimeOffset GetUtcNow()=>Now;
}
