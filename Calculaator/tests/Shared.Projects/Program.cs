// Ühised tööd ja pakkumised serveris (SharedProjectsClient):
//   dotnet run -c Release --project tests\Shared.Projects
// Võltsitud HttpMessageHandler: kontrollitakse päringu kuju (meetod, tee, X-FS-User, JSON-keha) ja vastuste tõlgendust
// (200, 409 konflikt, 423 lukk, 401/403/404 eestikeelsed vead, ühenduse viga).
using System.Net;
using System.Text;
using System.Text.Json;
using FinestSteelCalculator.Infrastructure.Feedback;
using FinestSteelCalculator.Infrastructure.Persistence;

Environment.SetEnvironmentVariable("CALCULAATOR_SERVER_JSON", Path.Combine(Path.GetTempPath(), $"calculaator-test-{Guid.NewGuid():N}", "server.json"));
Console.OutputEncoding = Encoding.UTF8;

int passed = 0;
void Check(bool condition, string name) { if (!condition) throw new Exception("FAIL: " + name); Console.WriteLine("PASS: " + name); passed++; }

var handler = new FakeHandler();
SharedProjectsClient NewClient() => new(new HttpClient(handler) { BaseAddress = new Uri("https://nas.test:5089/") }, "mari", "PC-7");
using var client = NewClient();

// ── Jüri 10.11: jäägiladu (RemnantStockTests.cs; ei vaja serveri seadistust) ──
await RemnantStockTests.RunAsync(Check);

const string item = """{"id":"11111111-2222-3333-4444-555555555555","name":"Kast","client":"ACME","summary":"3 mm S355","author":"jaan","createdAt":"2026-10-27T08:00:00Z","modifiedBy":"jaan","modifiedAt":"2026-10-27T09:30:00Z","revision":4,"sizeBytes":1234,"lock":{"user":"jaan","machine":"PC-1","until":"2099-01-01T00:00:00Z"}}""";

// ── loend ──
handler.Respond(HttpStatusCode.OK, "[" + item + """,{"id":"a","name":"B","revision":1,"lock":null}]""");
var list = await client.ListAsync();
Check(handler.Last!.Method == HttpMethod.Get && handler.Last.Path == "/api/v1/projects", "loend: GET api/v1/projects");
Check(handler.LastUser == "mari", "X-FS-User = seadistatud kasutaja");
Check(list.Count == 2 && list[0].Name == "Kast" && list[0].Revision == 4 && list[0].Lock?.Machine == "PC-1" && list[1].Lock == null, "loend: väljad ja lukk loetud (camelCase)");
Check(list[0].ModifiedAt == new DateTimeOffset(2026, 10, 27, 9, 30, 0, TimeSpan.Zero), "loend: aeg UTC-na");
Check(list[0].IsLockedByOther("mari", DateTimeOffset.UtcNow) && !list[0].IsLockedByOther("JAAN", DateTimeOffset.UtcNow), "lukk: teise kasutaja oma, enda oma (tõstutundetu) ei ole");

// ── allalaadimine ──
handler.Respond(HttpStatusCode.OK, "{\"Rows\":[]}", ("X-Revision", "7"));
var download = await client.DownloadAsync("abc");
Check(handler.Last!.Path == "/api/v1/projects/abc/file" && download.Revision == 7 && Encoding.UTF8.GetString(download.Content) == "{\"Rows\":[]}", "allalaadimine: baidid ja X-Revision");

// ── salvestus ──
handler.Respond(HttpStatusCode.OK, """{"id":"abc","revision":5}""");
var saved = await client.SaveAsync("abc", " Kast ", "ACME", "kokkuvõte", 4, new byte[] { 1, 2, 3 });
using (var body = JsonDocument.Parse(handler.LastBody!))
{
    Check(handler.Last!.Method == HttpMethod.Put && handler.Last.Path == "/api/v1/projects/abc", "salvestus: PUT api/v1/projects/{id}");
    Check(body.RootElement.GetProperty("name").GetString() == "Kast" && body.RootElement.GetProperty("revision").GetInt64() == 4
          && body.RootElement.GetProperty("contentBase64").GetString() == Convert.ToBase64String(new byte[] { 1, 2, 3 })
          && body.RootElement.GetProperty("client").GetString() == "ACME", "salvestus: keha camelCase, nimi kärbitud, sisu base64");
}
Check(saved.Status == SharedProjectSaveStatus.Saved && saved.Revision == 5, "salvestus: uus versioon");

handler.Respond(HttpStatusCode.Conflict, item);
var conflict = await client.SaveAsync("abc", "Kast", "", "", 3, new byte[] { 1 });
Check(conflict.Status == SharedProjectSaveStatus.Conflict && conflict.Current?.ModifiedBy == "jaan" && conflict.Current.Revision == 4, "409: konflikt koos serveri kirjega");

handler.Respond((HttpStatusCode)423, item);
var locked = await client.SaveAsync("abc", "Kast", "", "", 4, new byte[] { 1 });
Check(locked.Status == SharedProjectSaveStatus.Locked && locked.Current?.Lock?.User == "jaan", "423: lukus koos luku omanikuga");

handler.Respond(HttpStatusCode.Conflict, "not json");
var conflictNoBody = await client.SaveAsync("abc", "Kast", "", "", 3, new byte[] { 1 });
Check(conflictNoBody.Status == SharedProjectSaveStatus.Conflict && conflictNoBody.Current == null, "409 loetamatu kehaga: konflikt ilma kirjeta");

// 409, aga server on meie enda varasema salvestuse võrra ees (vastus kadus): sama fail → salvestatud, muu sisu → konflikt.
const string own = """{"id":"abc","name":"Kast","author":"mari","modifiedBy":"MARI","revision":5,"sizeBytes":3,"lock":null}""";
handler.Respond(HttpStatusCode.Conflict, own);
handler.Then(HttpStatusCode.OK, "\u0001\u0002\u0003", ("X-Revision", "5"));
var ownSave = await client.SaveAsync("abc", "Kast", "", "", 4, new byte[] { 1, 2, 3 });
Check(ownSave.Status == SharedProjectSaveStatus.Saved && ownSave.Revision == 5 && handler.Last!.Path == "/api/v1/projects/abc/file",
    "409 oma kadunud vastusega salvestus (muutja meie, versioon +1, fail sama): salvestatud");
handler.Respond(HttpStatusCode.Conflict, own);
handler.Then(HttpStatusCode.OK, "\u0001\u0002\u0009", ("X-Revision", "5"));
Check((await client.SaveAsync("abc", "Kast", "", "", 4, new byte[] { 1, 2, 3 })).Status == SharedProjectSaveStatus.Conflict,
    "409 sama kasutaja, aga fail erineb: konflikt");
handler.Respond(HttpStatusCode.Conflict, own);
Check((await client.SaveAsync("abc", "Kast", "", "", 3, new byte[] { 1, 2, 3 })).Status == SharedProjectSaveStatus.Conflict,
    "409 server rohkem kui ühe versiooni ees: konflikt (faili ei laadita)");

// Salvestuse aegumine: teade ütleb, et salvestus võis serverisse jõuda.
using (var slow = new SharedProjectsClient(new HttpClient(new FakeHandler { Delay = TimeSpan.FromSeconds(5) })
           { BaseAddress = new Uri("https://nas.test:5089/"), Timeout = TimeSpan.FromMilliseconds(200) }, "mari", "PC-7"))
{
    var timedOut = await Throws(() => slow.SaveAsync("abc", "Kast", "", "", 4, new byte[] { 1 }));
    Check(timedOut?.Message.Contains("võis siiski serverisse jõuda") == true && timedOut.StatusCode == null, "salvestuse aegumine: hoiatus, et salvestus võis jõuda");
    Check((await Throws(() => slow.ListAsync()))?.Message.Contains("õigel ajal") == true, "loendi aegumine: tavaline teade");
}

bool badName = false;
try { await client.SaveAsync("abc", "  ", "", "", 0, new byte[] { 1 }); } catch (SharedProjectsException) { badName = true; }
Check(badName, "tühi nimi: viga enne päringut");

handler.Respond(HttpStatusCode.BadRequest, """{"error":"Nimi on liiga pikk."}""");
var badRequest = await Throws(() => client.SaveAsync("abc", "Kast", "", "", 0, new byte[] { 1 }));
Check(badRequest?.Message.Contains("Nimi on liiga pikk.") == true && badRequest.StatusCode == HttpStatusCode.BadRequest, "400: serveri veateade näha");

// ── lukk ──
handler.Respond(HttpStatusCode.OK, item);
var lockOk = await client.LockAsync("abc");
using (var body = JsonDocument.Parse(handler.LastBody!))
    Check(handler.Last!.Method == HttpMethod.Post && handler.Last.Path == "/api/v1/projects/abc/lock" && body.RootElement.GetProperty("machine").GetString() == "PC-7" && lockOk.Acquired,
        "lukk: POST lock arvuti nimega");
handler.Respond((HttpStatusCode)423, item);
var lockBusy = await client.LockAsync("abc");
Check(!lockBusy.Acquired && lockBusy.Current?.Lock?.User == "jaan", "lukk 423: teine kasutaja");
handler.Respond(HttpStatusCode.OK, "");
await client.UnlockAsync("abc");
Check(handler.Last!.Path == "/api/v1/projects/abc/unlock", "unlock: POST unlock");
handler.Respond(HttpStatusCode.NotFound, "");
await client.UnlockAsync("abc");
Check(true, "unlock 404: ei viska");

// ── vead ──
handler.Respond(HttpStatusCode.Unauthorized, "");
Check((await Throws(() => client.ListAsync()))?.Message.Contains("401") == true, "401: eestikeelne teade");
handler.Respond(HttpStatusCode.Forbidden, "");
Check((await Throws(() => client.ListAsync()))?.Message.Contains("õigust") == true, "403: õiguse teade");
handler.Respond(HttpStatusCode.NotFound, "");
Check((await Throws(() => client.ListAsync()))?.Message.Contains("ei toeta") == true, "404 loendil: vana server");
handler.Fail = new HttpRequestException("Connection refused");
Check((await Throws(() => client.ListAsync()))?.Message.Contains("Serveriga ei saa ühendust") == true, "ühenduse viga: teade");
handler.Fail = null;

// ── pakkumised ──
const string quote = """{"id":"q1","quoteNumber":"FSC-0042","clientName":"ACME","machineId":"m1","materialKey":"S355_3","status":"sent","totalEur":120.5,"totalKg":8.2,"totalMin":3.4,"author":"jaan","createdAt":"2026-10-27T08:00:00Z","modifiedBy":"jaan","modifiedAt":"2026-10-27T09:00:00Z","revision":2,"projectId":null}""";
handler.Respond(HttpStatusCode.OK, "[" + quote + "]");
var quotes = await client.ListQuotesAsync("acme", "sent");
Check(handler.Last!.Path == "/api/v1/quotes" && handler.Last.Query == "?search=acme&status=sent", "pakkumised: GET filtritega");
Check(quotes.Single().QuoteNumber == "FSC-0042" && quotes[0].TotalEur == 120.5 && quotes[0].ProjectId == null && quotes[0].Author == "jaan", "pakkumised: väljad loetud");
handler.Respond(HttpStatusCode.OK, quote[..^1] + ""","rowsJson":"[{\"Name\":\"A\"}]","notes":"märkus","machineMin":5.5,"humanMin":null,"jobMin":7,"cutTimeModel":"2.7.16"}""");
var detail = await client.GetQuoteAsync("q1");
Check(detail.RowsJson.Contains("\"A\"") && detail.MachineMin == 5.5 && detail.HumanMin == null && detail.JobMin == 7 && detail.Notes == "märkus", "pakkumine: read ja ajad");
handler.Respond(HttpStatusCode.OK, """{"quoteNumber":"FSC-0043"}""");
Check(await client.NextQuoteNumberAsync() == "FSC-0043" && handler.Last!.Method == HttpMethod.Post && handler.Last.Path == "/api/v1/quotes/next-number", "pakkumisnumber serverist");
var update = new SharedQuoteUpdate("FSC-0043", "ACME", "m1", "S355_3", "draft", "[]", 1, 2, 3, "", null, null, null, null, null, "p-9", 0);
handler.Respond(HttpStatusCode.OK, """{"id":"q2","revision":1}""");
var quoteSaved = await client.SaveQuoteAsync("q2", update);
using (var body = JsonDocument.Parse(handler.LastBody!))
    Check(quoteSaved.Saved && quoteSaved.Revision == 1 && handler.Last!.Method == HttpMethod.Put && body.RootElement.GetProperty("projectId").GetString() == "p-9"
          && body.RootElement.GetProperty("revision").GetInt64() == 0 && body.RootElement.GetProperty("quoteNumber").GetString() == "FSC-0043", "pakkumise salvestus: PUT camelCase, projectId");
handler.Respond(HttpStatusCode.Conflict, quote);
var quoteConflict = await client.SaveQuoteAsync("q1", update with { Revision = 1 });
Check(!quoteConflict.Saved && quoteConflict.Current?.ModifiedBy == "jaan" && quoteConflict.Current.Revision == 2, "pakkumise 409: kes muutis");
handler.Respond(HttpStatusCode.Forbidden, "");
Check((await Throws(() => client.DeleteQuoteAsync("q1")))?.Message.Contains("administraator") == true, "pakkumise kustutamine 403: ainult administraator");

// ── kasutusandmed (Jüri 28.10): paketid ≤ 500, JSON-i kuju, anonüümsus, võrguta järjekord failis ja kordus ──
UsageEvent Ev(int i, string kind = UsageEvent.KindAction, DateTimeOffset? at = null, bool anonymous = false) => new()
{
    Anonymous = anonymous,
    At = UsageEvent.FormatTime(at ?? new DateTimeOffset(2026, 10, 28, 9, 10, 0, 123, TimeSpan.Zero)), Session = "s-1", Kind = kind,
    Name = "Btn" + i, Page = "Calculaator", Value = kind == UsageEvent.KindTiming ? 1234.5 : null,
};
Check(UsageEvent.FormatTime(new DateTimeOffset(2026, 10, 28, 12, 10, 0, 5, TimeSpan.FromHours(3))) == "2026-10-28T09:10:00.005Z", "kasutusandmed: aeg UTC ISO kujul (…fffZ)");

string usageDir = Path.Combine(Path.GetTempPath(), $"calculaator-usage-test-{Guid.NewGuid():N}");
Directory.CreateDirectory(usageDir);
try
{
    string usageFile = Path.Combine(usageDir, "usage_queue.json");
    var queue = new UsageQueue(usageFile);
    for (int i = 0; i < 1200; i++) queue.Add(Ev(i, i == 0 ? UsageEvent.KindTiming : UsageEvent.KindAction));
    handler.Respond(HttpStatusCode.OK, """{"accepted":500,"rejected":2}""");
    handler.All.Clear();
    var flushed = await queue.FlushAsync((batch, anon, ct) => client.PostUsageAsync("client-1", "2.7.32", anon, batch, ct));
    Check(handler.All.Count == 3 && handler.All.All(r => r.Request.Method == HttpMethod.Post && r.Request.Path == "/api/v1/usage"), "kasutusandmed: 1200 sündmust = 3 POST api/v1/usage päringut");
    var sizes = handler.All.Select(r => JsonDocument.Parse(r.Body!).RootElement.GetProperty("events").GetArrayLength()).ToList();
    Check(sizes.SequenceEqual(new[] { 500, 500, 200 }), $"kasutusandmed: paketid ≤ 500 ({string.Join("/", sizes)})");
    using (var body = JsonDocument.Parse(handler.All[0].Body!))
    {
        var r = body.RootElement;
        var first = r.GetProperty("events")[0];
        var second = r.GetProperty("events")[1];
        Check(r.GetProperty("clientId").GetString() == "client-1" && r.GetProperty("appVersion").GetString() == "2.7.32" && !r.GetProperty("anonymous").GetBoolean(),
            "kasutusandmed: keha clientId, appVersion, anonymous (camelCase)");
        Check(first.GetProperty("at").GetString() == "2026-10-28T09:10:00.123Z" && first.GetProperty("session").GetString() == "s-1"
              && first.GetProperty("kind").GetString() == "timing" && first.GetProperty("name").GetString() == "Btn0"
              && first.GetProperty("page").GetString() == "Calculaator" && first.GetProperty("value").GetDouble() == 1234.5,
            "kasutusandmed: sündmuse väljad at/session/kind/name/page/value");
        Check(!second.TryGetProperty("value", out _) && !second.TryGetProperty("detail", out _), "kasutusandmed: puuduvad valikulised väljad jäetakse välja (mitte null)");
    }
    Check(flushed.Sent == 1200 && flushed.Rejected == 6 && flushed.Error == null && queue.Count == 0 && !File.Exists(usageFile) && queue.LastSentAt != null,
        "kasutusandmed: kõik saadetud, serveri vahele jäetud loetud, järjekord ja fail tühjad");

    handler.Respond(HttpStatusCode.OK, """{"accepted":1,"rejected":0}""");
    await client.PostUsageAsync("client-1", "2.7.32", true, new[] { Ev(1) });
    using (var body = JsonDocument.Parse(handler.LastBody!))
        Check(body.RootElement.GetProperty("anonymous").GetBoolean(), "kasutusandmed: anonüümne lipp läheb kehasse");
    bool tooMany = false;
    try { await client.PostUsageAsync("c", "v", false, Enumerable.Range(0, 501).Select(i => Ev(i)).ToList()); }
    catch (ArgumentException) { tooMany = true; }
    Check(tooMany, "kasutusandmed: üle 500 sündmuse ühes päringus – viga enne saatmist");

    // Ühenduse viga: midagi ei kao, järjekord läheb faili; järgmine käivitus loeb selle ja saadab.
    for (int i = 0; i < 30; i++) queue.Add(Ev(i));
    handler.Fail = new HttpRequestException("Connection refused");
    var offline = await queue.FlushAsync((batch, anon, ct) => client.PostUsageAsync("client-1", "2.7.32", anon, batch, ct));
    handler.Fail = null;
    Check(offline.Error?.Contains("Serveriga ei saa ühendust") == true && offline.Remaining == 30 && queue.Count == 30 && File.Exists(usageFile),
        "kasutusandmed: server maas – sündmused jäävad järjekorda ja faili");
    var restarted = new UsageQueue(usageFile);
    Check(restarted.LoadPersisted(new DateTimeOffset(2026, 10, 29, 0, 0, 0, TimeSpan.Zero)) == 30 && restarted.Count == 30 && restarted.Snapshot()[0].Name == "Btn0",
        "kasutusandmed: järgmine käivitus loeb ootel sündmused failist (järjekord säilib)");
    handler.Respond(HttpStatusCode.OK, """{"accepted":30,"rejected":0}""");
    var resent = await restarted.FlushAsync((batch, anon, ct) => client.PostUsageAsync("client-1", "2.7.32", anon, batch, ct));
    Check(resent.Sent == 30 && restarted.Count == 0 && !File.Exists(usageFile), "kasutusandmed: kordus saadab ja kustutab faili");

    // Teine pakett ebaõnnestub: esimene on serveris ja järjekorrast läinud, ülejäänu ootab failis.
    var partial = new UsageQueue(usageFile);
    for (int i = 0; i < 700; i++) partial.Add(Ev(i));
    handler.Respond(HttpStatusCode.OK, """{"accepted":500,"rejected":0}""");
    handler.Then(HttpStatusCode.InternalServerError, """{"error":"Andmebaas lukus"}""");
    var half = await partial.FlushAsync((batch, anon, ct) => client.PostUsageAsync("client-1", "2.7.32", anon, batch, ct));
    Check(half.Sent == 500 && half.Remaining == 200 && partial.Snapshot()[0].Name == "Btn500" && half.Error?.Contains("Andmebaas lukus") == true && File.Exists(usageFile),
        "kasutusandmed: teise paketi viga – esimene saadetud, 200 ootel failis");

    // ── läbivaatuse parandused: anonüümsus sündmuse kohta, tunnus, keha suurus, 400/413 poolitus, samaaegne saatmine ──
    var mixedAnon = new UsageQueue(null);
    for (int i = 0; i < 3; i++) mixedAnon.Add(Ev(i, anonymous: true));
    for (int i = 3; i < 5; i++) mixedAnon.Add(Ev(i, anonymous: false));
    mixedAnon.Add(Ev(5, anonymous: true));
    handler.Respond(HttpStatusCode.OK, """{"accepted":1,"rejected":0}""");
    handler.All.Clear();
    var anonFlush = await mixedAnon.FlushAsync((batch, anon, ct) => client.PostUsageAsync("client-1", "2.7.32", anon, batch, ct));
    var posts = handler.All.Select(r => JsonDocument.Parse(r.Body!).RootElement).ToList();
    Check(anonFlush.Sent == 6 && posts.Count == 3
          && posts.Select(p => p.GetProperty("anonymous").GetBoolean()).SequenceEqual(new[] { true, false, true })
          && posts.Select(p => p.GetProperty("events").GetArrayLength()).SequenceEqual(new[] { 3, 2, 1 })
          && posts[1].GetProperty("events").EnumerateArray().All(e => e.GetProperty("name").GetString() is "Btn3" or "Btn4"),
        "anonüümsus: salvestamise hetke valik sündmuse küljes; anonüümsed ja nimega sündmused eri pakkides (seade saatmisel ei loe)");
    var firstEvent = posts[0].GetProperty("events")[0];
    Check(firstEvent.TryGetProperty("id", out var idProp) && Guid.TryParse(idProp.GetString(), out _) && !firstEvent.TryGetProperty("anonymous", out _),
        "tunnus: igal sündmusel on GUID id; anonüümsus on paki, mitte sündmuse väli");

    // Vanem järjekorrafail: tunnus ja anonüümsus puuduvad → tunnus antakse, teadmata anonüümsus = anonüümne.
    File.WriteAllText(usageFile, """[{"at":"2026-10-28T09:10:00.000Z","session":"s","kind":"action","name":"BtnVana","page":"Calculaator"}]""");
    var legacy = new UsageQueue(usageFile);
    legacy.LoadPersisted(new DateTimeOffset(2026, 10, 29, 0, 0, 0, TimeSpan.Zero));
    var legacyEvent = legacy.Snapshot().Single();
    string legacyId = legacyEvent.Id;
    legacy.Persist();
    var legacyAgain = new UsageQueue(usageFile);
    legacyAgain.LoadPersisted(new DateTimeOffset(2026, 10, 29, 0, 0, 0, TimeSpan.Zero));
    Check(legacyId.Length == 32 && legacyEvent.Anonymous == true && legacyAgain.Snapshot().Single().Id == legacyId,
        "tunnus: vanem fail saab laadimisel tunnuse (püsib järgmisel laadimisel), teadmata anonüümsus = anonüümne");
    legacyAgain.Clear();

    // Keha suurus: täpitähtedega pikad nimed (\uXXXX paojadad) → pakid jagatakse, iga keha < 512 KB.
    var wide = new UsageQueue(null);
    for (int i = 0; i < 500; i++)
        wide.Add(new UsageEvent { At = UsageEvent.FormatTime(DateTimeOffset.UtcNow), Session = "s", Kind = UsageEvent.KindError, Name = new string('õ', 120),
            Page = new string('ä', 60), Detail = new string('ü', 200), Anonymous = false });
    handler.Respond(HttpStatusCode.OK, """{"accepted":1,"rejected":0}""");
    handler.All.Clear();
    var wideFlush = await wide.FlushAsync((batch, anon, ct) => client.PostUsageAsync("client-1", "2.7.32", anon, batch, ct));
    var sizes2 = handler.All.Select(r => Encoding.UTF8.GetByteCount(r.Body!)).ToList();
    Check(wideFlush.Sent == 500 && handler.All.Count >= 3 && sizes2.All(n => n < 512 * 1024) && sizes2.Max() > 300 * 1024,
        $"keha suurus: 500 suurt sündmust jagati {handler.All.Count} pakiks, suurim {sizes2.Max() / 1024} KB < 512 KB");

    // 400/413 poolitab paki; üksik sündmus, mida server ikka ei võta, visatakse ära – järjekord ei jää kinni.
    var poison = new UsageQueue(null);
    for (int i = 0; i < 40; i++) poison.Add(Ev(i, anonymous: false));
    poison.Snapshot()[17].Name = "BtnMürk";
    handler.All.Clear();
    handler.Responder = body => body != null && body.Contains("BtnM") ? (HttpStatusCode.BadRequest, """{"error":"Vigane sündmus."}""")
        : (HttpStatusCode.OK, """{"accepted":1,"rejected":0}""");
    var poisonFlush = await poison.FlushAsync((batch, anon, ct) => client.PostUsageAsync("client-1", "2.7.32", anon, batch, ct));
    var sentNames = handler.All.Where(r => r.Body != null && !r.Body.Contains("BtnM"))
        .SelectMany(r => JsonDocument.Parse(r.Body!).RootElement.GetProperty("events").EnumerateArray().Select(e => e.GetProperty("name").GetString())).ToList();
    Check(poisonFlush.Sent == 39 && poisonFlush.Dropped == 1 && poison.Count == 0 && poisonFlush.Error == null && sentNames.Count == 39 && !sentNames.Contains("BtnMürk")
          && poison.LastError?.Contains("BtnMürk") == true,
        $"400: pakk poolitati ({handler.All.Count} päringut), 39 saadeti, üks tagasi lükatud sündmus visati ära ja logiti");
    var tooLarge = new UsageQueue(null);
    for (int i = 0; i < 8; i++) tooLarge.Add(Ev(i, anonymous: false));
    handler.All.Clear();
    handler.Responder = body => JsonDocument.Parse(body!).RootElement.GetProperty("events").GetArrayLength() > 2
        ? ((HttpStatusCode)413, "") : (HttpStatusCode.OK, """{"accepted":2,"rejected":0}""");
    var largeFlush = await tooLarge.FlushAsync((batch, anon, ct) => client.PostUsageAsync("client-1", "2.7.32", anon, batch, ct));
    Check(largeFlush.Sent == 8 && largeFlush.Dropped == 0 && tooLarge.Count == 0, $"413: pakk poolitati, kõik 8 saadeti väiksemate pakkidena ({handler.All.Count} päringut)");
    handler.Responder = _ => (HttpStatusCode.ServiceUnavailable, "");
    tooLarge.Add(Ev(1, anonymous: false));
    var unavailable = await tooLarge.FlushAsync((batch, anon, ct) => client.PostUsageAsync("client-1", "2.7.32", anon, batch, ct));
    Check(unavailable.Sent == 0 && unavailable.Dropped == 0 && tooLarge.Count == 1 && unavailable.Error != null, "5xx: ajutine – sündmus jääb ootele, midagi ei visata");
    handler.Responder = null;

    // Teine saatmine samal ajal: ootamata → Busy (mitte „saadetud 0”); ootamisega → saadab pärast esimest.
    var gate = new TaskCompletionSource();
    var busyQueue = new UsageQueue(null);
    busyQueue.Add(Ev(1, anonymous: false));
    var running = busyQueue.FlushAsync(async (batch, anon, ct) => { await gate.Task; return new UsagePostResult(batch.Count, 0); });
    var busy = await busyQueue.FlushAsync((batch, anon, ct) => Task.FromResult(new UsagePostResult(batch.Count, 0)));
    busyQueue.Add(Ev(2, anonymous: false));
    var waiting = busyQueue.FlushAsync((batch, anon, ct) => Task.FromResult(new UsagePostResult(batch.Count, 0)), waitForRunning: TimeSpan.FromSeconds(10));
    gate.SetResult();
    var firstRun = await running; var secondRun = await waiting;
    Check(busy.Busy && busy.Sent == 0 && firstRun.Sent >= 1 && firstRun.Sent + secondRun.Sent == 2 && !secondRun.Busy && busyQueue.Count == 0,
        "samaaegne saatmine: ootamata Busy; ootamisega saadetakse pärast käimasolevat");

    // Ettepanekud: mitte-JSON vastus 200 (nt proksi HTML) → tavaline viga, mitte NotSupportedException.
    handler.ContentType = "text/html";
    handler.Respond(HttpStatusCode.OK, "<html>login</html>");
    Check((await Throws(() => client.ListSuggestionsAsync()))?.Message.Contains("ei ole loetav") == true, "mitte-JSON vastus: eestikeelne viga (ReadJsonAsync)");
    handler.ContentType = "application/json";
    handler.Respond((HttpStatusCode)429, """{"error":"Liiga palju uusi ettepanekuid (kuni 20 tunnis)."}""");
    var limited = await Throws(() => client.CreateSuggestionAsync(new SuggestionCreate("g-5", "Pealkiri", "", "bug", null, null)));
    Check(limited?.StatusCode == (HttpStatusCode)429 && limited.Message.Contains("Liiga palju uusi ettepanekuid"), "ettepanek 429: serveri piiri teade");

    // Saatmata ettepanek: muudatus saatmise ajal ei kao (saadetakse järgmisel korral PUT-iga); kustutus saatmise ajal kustutab ka serverist.
    var box = new SuggestionOutbox(Path.Combine(usageDir, "outbox2.json"));
    var edited = new PendingSuggestion { Id = "e-1", Title = "Algne", Text = "a", Category = "ui", CreatedAt = DateTimeOffset.UtcNow };
    box.Save(edited, out _);
    string Created(string title, string text) => JsonSerializer.Serialize(new { id = "e-1", number = 7, title, text, category = "ui", status = "new", author = "mari", votes = 1, votedByMe = true });
    handler.All.Clear();
    handler.Responder = body =>
    {
        if (handler.All.Count == 1)   // esimese saatmise ajal muudab kasutaja ettepanekut
        {
            var item = box.Load().Single(); item.Title = "Muudetud"; item.Text = "b"; box.Save(item, out _);
        }
        return (HttpStatusCode.OK, Created("Algne", "a"));
    };
    var round1 = await box.SendPendingAsync(client);
    Check(round1.Sent == 0 && round1.Remaining == 1 && box.Load().Single().Title == "Muudetud", "saatmata: saatmise ajal tehtud muudatus jääb alles");
    handler.All.Clear();
    handler.Responder = body => (HttpStatusCode.OK, handler.All.Last().Request.Method == HttpMethod.Put ? Created("Muudetud", "b") : Created("Algne", "a"));
    var round2 = await box.SendPendingAsync(client);
    var put = handler.All.FirstOrDefault(r => r.Request.Method == HttpMethod.Put);
    Check(round2.Sent == 1 && box.Load().Count == 0 && put.Body != null && put.Request.Path == "/api/v1/suggestions/e-1"
          && JsonDocument.Parse(put.Body).RootElement.GetProperty("title").GetString() == "Muudetud",
        "saatmata: järgmisel korral olemasolev (sama id) uuendatakse PUT-iga ja eemaldatakse");
    box.Save(new PendingSuggestion { Id = "d-1", Title = "Kustutan", CreatedAt = DateTimeOffset.UtcNow }, out _);
    handler.All.Clear();
    handler.Responder = body =>
    {
        if (handler.All.Count == 1) box.Remove("d-1", out _);   // kasutaja kustutab saatmise ajal
        return (HttpStatusCode.OK, JsonSerializer.Serialize(new { id = "d-1", number = 8, title = "Kustutan", text = "", category = "other", status = "new" }));
    };
    var round3 = await box.SendPendingAsync(client);
    Check(handler.All.Any(r => r.Request.Method == HttpMethod.Delete && r.Request.Path == "/api/v1/suggestions/d-1") && box.Load().Count == 0,
        "saatmata: saatmise ajal kustutatud ettepanek kustutatakse ka serverist");
    box.Save(new PendingSuggestion { Id = "x-1", Title = "Ootamatu", CreatedAt = DateTimeOffset.UtcNow }, out _);
    handler.Responder = null;
    handler.Fail = new InvalidOperationException("ootamatu");
    SuggestionOutboxResult? never = null; Exception? thrown = null;
    try { never = await box.SendPendingAsync(client); } catch (Exception ex) { thrown = ex; }
    handler.Fail = null;
    Check(thrown == null && never?.Error?.Contains("ootamatu") == true && never.Remaining == 1, "saatmata: ootamatu viga ei viska – tulemuses, ettepanek jääb alles");

    // Piir 5000: vanimad visatakse; üle 90 päeva vanad jäetakse failist lugedes välja.
    var capped = new UsageQueue(null);
    for (int i = 0; i < 5100; i++) capped.Add(Ev(i));
    Check(capped.Count == UsageQueue.MaxStored && capped.Dropped == 100 && capped.Snapshot()[0].Name == "Btn100", "kasutusandmed: kuni 5000 sündmust, vanimad visatakse");
    var mixed = new UsageQueue(usageFile);
    mixed.Add(Ev(1, at: new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero)));
    mixed.Add(Ev(2, at: new DateTimeOffset(2026, 10, 27, 0, 0, 0, TimeSpan.Zero)));
    mixed.Persist();
    var reloaded = new UsageQueue(usageFile);
    Check(reloaded.LoadPersisted(new DateTimeOffset(2026, 10, 28, 0, 0, 0, TimeSpan.Zero)) == 1 && reloaded.Snapshot().Single().Name == "Btn2",
        "kasutusandmed: üle 90 päeva vanu sündmusi ei laadita (server lükkaks tagasi)");
    reloaded.Clear();
    Check(reloaded.Count == 0 && !File.Exists(usageFile), "kasutusandmed: „Kustuta ootel andmed” tühjendab mälu ja faili");
    File.WriteAllText(usageFile, "{ vigane");
    var broken = new UsageQueue(usageFile);
    Check(broken.LoadPersisted(DateTimeOffset.UtcNow) == 0 && broken.LastError != null, "kasutusandmed: vigane fail ei viska");

    handler.Respond(HttpStatusCode.NotFound, "");
    Check((await Throws(() => client.PostUsageAsync("c", "v", false, new[] { Ev(1) })))?.Message.Contains("ei toeta kasutusandmeid") == true, "kasutusandmed 404: vana server");

    // ── ettepanekud ──
    const string sug = """{"id":"g-1","number":12,"title":"Suurem nupp","text":"Rida 1\nRida 2","category":"ui","status":"new","author":"mari","createdAt":"2026-10-28T09:00:00.000Z","modifiedAt":"2026-10-28T09:00:00.000Z","page":"Calculaator","appVersion":"2.7.32","votes":3,"votedByMe":true,"adminReply":null,"repliedBy":null,"repliedAt":null}""";
    handler.Respond(HttpStatusCode.OK, "[" + sug + """,{"id":"g-2","number":3,"title":"Tehtud","category":"bug","status":"done","author":"jaan","votes":1,"votedByMe":false,"adminReply":"Parandatud 2.7.31","repliedBy":"jyri","repliedAt":"2026-10-20T10:00:00.000Z"}]""");
    var suggestions = await client.ListSuggestionsAsync("new", mine: true);
    Check(handler.Last!.Method == HttpMethod.Get && handler.Last.Path == "/api/v1/suggestions" && handler.Last.Query == "?status=new&mine=true", "ettepanekud: GET filtritega");
    Check(suggestions.Count == 2 && suggestions[0].Number == 12 && suggestions[0].Text.Contains('\n') && suggestions[0].VotedByMe && suggestions[0].RepliedAt == null
          && suggestions[1].AdminReply == "Parandatud 2.7.31" && suggestions[1].RepliedAt == new DateTimeOffset(2026, 10, 20, 10, 0, 0, TimeSpan.Zero),
        "ettepanekud: väljad loetud (number, mitu rida, hääl, vastus)");
    Check(suggestions[0].IsOpen && !suggestions[1].IsOpen && suggestions[0].CanAuthorEdit("MARI") && !suggestions[0].CanAuthorEdit("jaan") && !suggestions[1].CanAuthorEdit("jaan"),
        "ettepanekud: lahtine/suletud ja autori muutmisõigus (ainult staatuses „Uus”)");
    handler.Respond(HttpStatusCode.OK, "[]");
    await client.ListSuggestionsAsync();
    Check(handler.Last!.Query == "", "ettepanekud: ilma filtriteta päringuparameetreid pole");
    Check(SuggestionCodes.StatusLabel("in_progress") == "Töös" && SuggestionCodes.StatusLabel("rejected") == "Ei tee" && SuggestionCodes.StatusLabel("planned", true) == "Planned"
          && SuggestionCodes.CategoryLabel("feature") == "Uus võimalus" && SuggestionCodes.CategoryLabel("ui") == "Kasutajaliides" && SuggestionCodes.CategoryLabel("x") == "Muu",
        "ettepanekud: staatuste ja kategooriate sildid");

    handler.Respond(HttpStatusCode.OK, sug);
    var created = await client.CreateSuggestionAsync(new SuggestionCreate("g-1", "  Suurem nupp  ", "Rida 1\nRida 2", "kummaline", "Calculaator", "2.7.32"));
    using (var body = JsonDocument.Parse(handler.LastBody!))
    {
        var r = body.RootElement;
        Check(handler.Last!.Method == HttpMethod.Post && handler.Last.Path == "/api/v1/suggestions" && r.GetProperty("id").GetString() == "g-1"
              && r.GetProperty("title").GetString() == "Suurem nupp" && r.GetProperty("category").GetString() == "other"
              && r.GetProperty("page").GetString() == "Calculaator" && r.GetProperty("appVersion").GetString() == "2.7.32" && r.GetProperty("text").GetString() == "Rida 1\nRida 2",
            "ettepanek: POST kliendi id-ga, pealkiri kärbitud, tundmatu kategooria → other, leht ja versioon");
    }
    Check(created.Number == 12 && created.Votes == 3, "ettepanek: vastus loetud");
    handler.Respond(HttpStatusCode.OK, sug);
    var again = await client.CreateSuggestionAsync(new SuggestionCreate("g-1", "Suurem nupp", "", "ui", null, null));
    Check(again.Id == "g-1", "ettepanek: sama id uuesti (idempotentne) – olemasolev tagasi");
    handler.Respond(HttpStatusCode.Conflict, """{"error":"Sama id teisel autoril."}""");
    var conflictSug = await Throws(() => client.CreateSuggestionAsync(new SuggestionCreate("g-1", "Suurem nupp", "", "ui", null, null)));
    Check(conflictSug?.StatusCode == HttpStatusCode.Conflict && conflictSug.Message.Contains("teise kasutaja"), "ettepanek 409: sama id teisel autoril");
    handler.All.Clear();
    var shortTitle = await Throws(() => client.CreateSuggestionAsync(new SuggestionCreate("g-9", " ab ", "", "bug", null, null)));
    Check(shortTitle?.Message.Contains("vähemalt 3") == true && handler.All.Count == 0, "ettepanek: liiga lühike pealkiri – viga enne päringut");
    handler.Respond(HttpStatusCode.BadRequest, """{"error":"Kirjeldus on liiga pikk."}""");
    Check((await Throws(() => client.CreateSuggestionAsync(new SuggestionCreate("g-9", "Pealkiri", "", "bug", null, null))))?.Message.Contains("Kirjeldus on liiga pikk.") == true,
        "ettepanek 400: serveri teade näha");

    handler.Respond(HttpStatusCode.OK, sug);
    await client.UpdateSuggestionAsync("g-1", new SuggestionUpdate(Title: "Uus pealkiri", Category: "bug"));
    using (var body = JsonDocument.Parse(handler.LastBody!))
    {
        var r = body.RootElement;
        Check(handler.Last!.Method == HttpMethod.Put && handler.Last.Path == "/api/v1/suggestions/g-1" && r.GetProperty("title").GetString() == "Uus pealkiri"
              && r.GetProperty("category").GetString() == "bug" && !r.TryGetProperty("text", out _) && !r.TryGetProperty("status", out _) && !r.TryGetProperty("adminReply", out _),
            "ettepanek: PUT saadab ainult muudetud väljad (puuduv = muutmata)");
    }
    handler.Respond(HttpStatusCode.Forbidden, "");
    Check((await Throws(() => client.UpdateSuggestionAsync("g-1", new SuggestionUpdate(Text: "x"))))?.Message.Contains("autor") == true, "ettepanek 403: ainult autor staatuses „Uus” või administraator");
    handler.Respond(HttpStatusCode.NotFound, "");
    Check((await Throws(() => client.UpdateSuggestionAsync("g-1", new SuggestionUpdate(Text: "x"))))?.StatusCode == HttpStatusCode.NotFound, "ettepanek 404: kustutatud");

    handler.Respond(HttpStatusCode.OK, """{"votes":4,"votedByMe":true}""");
    var voted = await client.VoteSuggestionAsync("g/1", true);
    using (var body = JsonDocument.Parse(handler.LastBody!))
        Check(handler.Last!.Method == HttpMethod.Post && handler.Last.Path == "/api/v1/suggestions/g%2F1/vote" && body.RootElement.GetProperty("vote").GetBoolean()
              && voted.Votes == 4 && voted.VotedByMe, "ettepanek: hääl POST …/vote, id kodeeritud");
    handler.Respond(HttpStatusCode.OK, """{"votes":3,"votedByMe":false}""");
    var unvoted = await client.VoteSuggestionAsync("g-1", false);
    using (var body = JsonDocument.Parse(handler.LastBody!))
        Check(!body.RootElement.GetProperty("vote").GetBoolean() && unvoted.Votes == 3 && !unvoted.VotedByMe, "ettepanek: hääle tagasivõtmine");

    handler.Respond(HttpStatusCode.OK, "{}");
    await client.DeleteSuggestionAsync("g-1");
    Check(handler.Last!.Method == HttpMethod.Delete && handler.Last.Path == "/api/v1/suggestions/g-1", "ettepanek: DELETE");
    handler.Respond(HttpStatusCode.NotFound, "");
    await client.DeleteSuggestionAsync("g-1");
    Check(true, "ettepanek: kustutamine 404 – ei viska");
    handler.Respond(HttpStatusCode.Forbidden, "");
    Check((await Throws(() => client.DeleteSuggestionAsync("g-1")))?.StatusCode == HttpStatusCode.Forbidden, "ettepanek: kustutamine 403 viskab");
    handler.Respond(HttpStatusCode.NotFound, "");
    Check((await Throws(() => client.ListSuggestionsAsync()))?.Message.Contains("ei toeta ettepanekuid") == true, "ettepanekud 404 loendil: vana server");

    // ── saatmata ettepanekud (server maas / seadistamata) ──
    var outbox = new SuggestionOutbox(Path.Combine(usageDir, "suggestions_outbox.json"));
    var p1 = new PendingSuggestion { Id = "p-1", Title = "Esimene", Text = "a", Category = "bug", Page = "Seaded", AppVersion = "2.7.32", CreatedAt = DateTimeOffset.UtcNow };
    var p2 = new PendingSuggestion { Id = "p-2", Title = "Teine", Category = "feature", CreatedAt = DateTimeOffset.UtcNow };
    Check(outbox.Save(p1, out _) && outbox.Save(p2, out _) && outbox.Load().Count == 2, "saatmata: kaks ettepanekut failis");
    p1.Title = "Esimene (muudetud)";
    outbox.Save(p1, out _);
    Check(outbox.Load().Count == 2 && outbox.Load()[0].Title == "Esimene (muudetud)", "saatmata: sama id asendab (muutmine)");
    var asRow = p1.ToSuggestion("mari");
    Check(asRow.Status == "new" && asRow.Author == "mari" && asRow.Number == 0 && asRow.CanAuthorEdit("mari"), "saatmata: loendi rida staatuses „Uus”");
    handler.Fail = new HttpRequestException("Connection refused");
    var down = await outbox.SendPendingAsync(client);
    handler.Fail = null;
    Check(down.Sent == 0 && down.Remaining == 2 && down.Error?.Contains("Serveriga ei saa ühendust") == true, "saatmata: server maas – kõik jääb alles");
    handler.All.Clear();
    handler.Respond(HttpStatusCode.OK, sug);
    var up = await outbox.SendPendingAsync(client);
    var ids = handler.All.Where(r => r.Request.Method == HttpMethod.Post).Select(r => JsonDocument.Parse(r.Body!).RootElement.GetProperty("id").GetString()).ToList();
    Check(up.Sent == 2 && up.Remaining == 0 && outbox.Load().Count == 0 && !File.Exists(outbox.Path) && ids.SequenceEqual(new[] { "p-1", "p-2" }),
        "saatmata: kordus saadab kliendi id-ga (idempotentne) ja tühjendab faili");
    outbox.Save(p1, out _);
    handler.Respond(HttpStatusCode.BadRequest, """{"error":"Vigane kategooria."}""");
    var refused = await outbox.SendPendingAsync(client);
    Check(refused.Sent == 0 && refused.Remaining == 0 && refused.Dropped.Single().Contains("Vigane kategooria."), "saatmata: serveri püsiv keeldumine (400) – eemaldatakse ja nimetatakse");
    outbox.Remove("puudub", out _);
    Check(outbox.Load().Count == 0, "saatmata: olematu eemaldamine ei viska");
}
finally { try { Directory.Delete(usageDir, true); } catch (IOException) { } }

// ── privaatsus: veateate puhastus ja nupu nime reegel ──
string stripped = UsagePrivacy.StripDetail(@"Could not find file 'C:\Users\mari\Joonised\ACME kast.dxf'. Vaata \\nas\jagatud\Klient OÜ\pakkumine.xlsx või https://nas.test:5089/x?y=1, kirjuta mari@firma.ee");
Check(!stripped.Contains("mari") && !stripped.Contains("ACME") && !stripped.Contains(".dxf") && !stripped.Contains("Klient") && !stripped.Contains("nas.test")
      && !stripped.Contains("firma") && stripped.StartsWith("Could not find file") && stripped.Length <= UsagePrivacy.ErrorDetailMax,
    $"privaatsus: teed, UNC, aadress, e-post ja failinimed eemaldatud ({stripped})");
string named = UsagePrivacy.StripDetail("Detail kast_2TK.dxf: kontuur ei sulgu; materjal „S355 Kliendi eri” puudub /home/mari/x/y.step");
Check(!named.Contains("kast_2TK") && !named.Contains("Kliendi") && !named.Contains("mari") && named.Contains("kontuur ei sulgu"), $"privaatsus: üksik failinimi, jutumärgid, unix-tee ({named})");
string spaced = UsagePrivacy.StripDetail(@"Viga: \\nas\a\Big Client Name\x.dxf") + " | " + UsagePrivacy.StripDetail("Viga /home/mari/Suur Klient AS/x.step") + " | " + UsagePrivacy.StripDetail(@"kaust Tellija\joonis puudub");
Check(!spaced.Contains("Client") && !spaced.Contains("Klient") && !spaced.Contains("Tellija") && spaced.StartsWith("Viga"), $"privaatsus: tühikutega teed ja teeosad eemaldatud ({spaced})");
Check(UsagePrivacy.StripDetail(new string('x', 500)).Length == 120 && UsagePrivacy.StripDetail("rida 1\r\n  rida 2") == "rida 1 rida 2" && UsagePrivacy.StripDetail(null) == "",
    "privaatsus: kuni 120 märki, ühel real");
var (errName, errDetail) = UsagePrivacy.ErrorParts(new AggregateException(new IOException(@"The process cannot access the file 'D:\Tööd\Kast 3.dxf' because it is being used")), "import");
var (_, badContext) = UsagePrivacy.ErrorParts(new InvalidOperationException("Klient ACME"), "Klient ACME kast.dxf");
Check(errName == "IOException" && errDetail == "import" && badContext == "", $"privaatsus: vea tüüp (AggregateException lahti) ja ainult programmi antud koht – teadet ei saadeta; vigane koht jääb tühjaks");

string? Dict(string text) => text switch { "Salvesta" or "Save" => "Salvesta", "Abi" => "Abi", "Ava C:\\x" => "Ava C:\\x", _ => null };
Check(UsagePrivacy.ControlName("TxtClientName", "ACME", isTextInput: true, Dict) == null, "privaatsus: tekstiväli ei anna kunagi nime (ka x:Name-iga)");
Check(UsagePrivacy.ControlName("BtnNestAuto", "Kast ACME", false, Dict) == "BtnNestAuto", "privaatsus: x:Name eelistatud sildile");
Check(UsagePrivacy.ControlName("", "ACME Ehitus OÜ", false, Dict) == null && UsagePrivacy.ControlName(null, "Kast_2TK", false, Dict) == null,
    "privaatsus: sõnastikus mitteolev silt (kliendi/detaili nimi) ei anna nime");
Check(UsagePrivacy.ControlName(null, "Salvesta", false, Dict) == "Salvesta" && UsagePrivacy.ControlName(null, "Save", false, Dict) == "Salvesta",
    "privaatsus: staatiline silt → eestikeelne võti (ka inglise kasutajaliideses)");
Check(UsagePrivacy.ControlName(null, "_Abi", false, Dict) == "Abi" && UsagePrivacy.ControlName("Btn-1", "Salvesta", false, Dict) == "Salvesta",
    "privaatsus: menüü kiirklahvi märk eemaldatud; vigane x:Name → silt");
Check(UsagePrivacy.ControlName(null, "Ava C:\\x", false, Dict) == null && UsagePrivacy.ControlName(null, "Salvesta", false, null) == null,
    "privaatsus: teega silt ei anna nime ka sõnastikust; ilma sõnastikuta siltidest nime ei tehta");
Check(UsagePrivacy.OutcomeKind("error – InvalidOperationException: Kast.dxf vigane, 2.0 s") == "error" && UsagePrivacy.OutcomeKind("done – 3 sheets, 12/12 parts") == "done"
      && UsagePrivacy.OutcomeKind("incumbent retained: candidate incomplete") == "incumbent retained" && UsagePrivacy.OutcomeKind("cancelled by user") == "cancelled by user",
    "privaatsus: nestingu tulemuse liik ilma teateta");

// ── seadistus ──
var none = SharedProjectsClient.FromUserConfig(out var configError);
Check(none == null && configError.Length > 0, "server.json puudub: kohalik režiim, klienti pole");

Console.WriteLine($"\nKõik {passed} kontrolli läbitud.");
return 0;

static async Task<SharedProjectsException?> Throws(Func<Task> action)
{
    try { await action(); return null; }
    catch (SharedProjectsException ex) { return ex; }
}

sealed record Seen(HttpMethod Method, string Path, string Query);

sealed class FakeHandler : HttpMessageHandler
{
    private HttpStatusCode _status = HttpStatusCode.OK;
    private string _body = "";
    private (string Name, string Value)[] _headers = Array.Empty<(string, string)>();
    private readonly Queue<(HttpStatusCode Status, string Body, (string Name, string Value)[] Headers)> _next = new();
    public Exception? Fail { get; set; }
    public TimeSpan Delay { get; set; }
    public Seen? Last { get; private set; }
    public string? LastBody { get; private set; }
    public string? LastUser { get; private set; }
    /// <summary>Kõik päringud (tee, keha) – pakettide arvu ja suuruse kontroll; tühjendab test ise.</summary>
    public List<(Seen Request, string? Body)> All { get; } = new();

    /// <summary>Vastus päringu keha järgi (null = Respond/Then).</summary>
    public Func<string?, (HttpStatusCode Status, string Body)>? Responder { get; set; }
    public string ContentType { get; set; } = "application/json";

    public void Respond(HttpStatusCode status, string body, params (string Name, string Value)[] headers) { _status = status; _body = body; _headers = headers; _next.Clear(); _served = 0; }
    /// <summary>Vastus Respond-ile järgnevale päringule (järjekorras; tühjenenud järjekorra järel kehtib jälle Respond).</summary>
    public void Then(HttpStatusCode status, string body, params (string Name, string Value)[] headers) => _next.Enqueue((status, body, headers));
    private int _served;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Last = new Seen(request.Method, request.RequestUri!.AbsolutePath, request.RequestUri.Query);
        LastBody = request.Content == null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        LastUser = request.Headers.TryGetValues("X-FS-User", out var users) ? users.Single() : null;
        All.Add((Last, LastBody));
        if (Fail != null) throw Fail;
        if (Delay > TimeSpan.Zero) await Task.Delay(Delay, cancellationToken);
        var (status, body, headers) = (_status, _body, _headers);
        if (_served++ > 0 && _next.Count > 0) (status, body, headers) = _next.Dequeue();   // 1. päring = Respond, järgmised = Then
        if (Responder != null) { (status, body) = Responder(LastBody); headers = Array.Empty<(string, string)>(); }
        var response = new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, ContentType), RequestMessage = request };
        foreach (var (name, value) in headers) response.Headers.TryAddWithoutValidation(name, value);
        return response;
    }
}
