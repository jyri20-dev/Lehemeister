// Monitor ERP API klient (Integrations/MonitorErpClient.cs): dotnet run -c Release --project tests/Monitor.Api
// Päris Monitori serverit ei kasutata: HTTP vastused annab võlts-käsitleja. Kontrollitakse URL-e, OData literaale, sertifikaadi
// kinnitamist, ridade reegleid, sisselogimise päist, uuesti sisselogimist ning artikli + pakkumise loomise järjekorda.
using FinestSteelCalculator.Infrastructure.Integrations;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;

Console.OutputEncoding = Encoding.UTF8;
int passed = 0;
void Check(bool condition, string name) { if (!condition) throw new Exception("FAIL: " + name); Console.WriteLine("PASS: " + name); passed++; }
T Throws<T>(Action action, string name) where T : Exception
{
    try { action(); }
    catch (T ex) { Console.WriteLine("PASS: " + name); passed++; return ex; }
    throw new Exception("FAIL: " + name + " (erindit ei visatud)");
}
async Task<T> ThrowsAsync<T>(Func<Task> action, string name) where T : Exception
{
    try { await action(); }
    catch (T ex) { Console.WriteLine("PASS: " + name); passed++; return ex; }
    throw new Exception("FAIL: " + name + " (erindit ei visatud)");
}

MonitorErpSettings Settings(Action<MonitorErpSettings>? change = null)
{
    var s = new MonitorErpSettings { Host = "erp.example", Port = 8001, Language = "EN", CompanyNumber = "004.1", Username = "API", Password = "salajane-parool" };
    change?.Invoke(s);
    return s;
}

// ── URL-id ja päringu osad ───────────────────────────────────────────────────
var s0 = Settings();
Check(MonitorErpUrls.CompanyRoot(s0).ToString() == "https://erp.example:8001/en/004.1/", "ettevõtte juur: https://host:8001/keel/ettevõte/");
Check(MonitorErpUrls.Login(s0).ToString() == "https://erp.example:8001/en/004.1/login", "login URL");
Check(MonitorErpUrls.Api(s0, "Sales/Quotes/Create").ToString() == "https://erp.example:8001/en/004.1/api/v1/Sales/Quotes/Create", "API URL");
Check(MonitorErpUrls.NormalizeHost("https://erp.example:8001/") == "erp.example", "serveri nimest eemaldatakse skeem, port ja kaldkriips");
Check(MonitorErpUrls.NormalizeHost("::1") == "::1" && MonitorErpUrls.NormalizeHost("[::1]") == "::1", "IPv6 aadress jääb alles");
Check(MonitorErpUrls.ODataString("O'Neil") == "'O''Neil'", "OData literaal: ülakoma kahekordseks");
Check(MonitorErpUrls.Query(("$filter", "PartNumber eq 'A&B #1'"), ("$select", null), ("$top", "2")) == "$filter=PartNumber%20eq%20%27A%26B%20%231%27&$top=2",
    "päringu väärtused URL-kodeeritakse, null jäetakse välja");
Check(MonitorErpUrls.SplitCompany("004.1") == ("004", 1L), "ettevõtte number: andmebaas + id");
Throws<ArgumentException>(() => MonitorErpUrls.Validate(Settings(s => s.CompanyNumber = "4")), "vigane ettevõtte number peatub");
Throws<ArgumentException>(() => MonitorErpUrls.Validate(Settings(s => s.Language = "est")), "keel peab olema kahetäheline");
Throws<ArgumentException>(() => MonitorErpUrls.Validate(Settings(s => s.Host = "erp example")), "tühikuga serveri nimi peatub");
Throws<ArgumentException>(() => MonitorErpUrls.Validate(Settings(s => s.CertificateFingerprint = "ABC")), "lühike sõrmejälg peatub");
MonitorErpUrls.Validate(Settings(s => s.Password = ""), requireCredentials: false);
Check(true, "salvestus ilma paroolita on lubatud");

// ── Sertifikaadi kinnitamine ────────────────────────────────────────────────
using (var key = RSA.Create(2048))
{
    var request = new CertificateRequest("CN=monitor-test", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
    using var cert = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
    string fp = MonitorCertificatePinning.Fingerprint(cert.RawData);
    Check(fp.Length == 64 && MonitorCertificatePinning.IsValid(fp), "SHA-256 sõrmejälg on 64 kuueteistkümnendmärki");
    string formatted = MonitorCertificatePinning.Format(fp).ToLowerInvariant();
    Check(formatted.Contains(':') && MonitorCertificatePinning.Normalize(formatted) == fp, "koolonitega väiketähtedes sõrmejälg normaliseerub");
    Check(MonitorCertificatePinning.Check(cert, formatted, DateTime.UtcNow) == MonitorCertificatePinning.Result.Ok, "kinnitatud sertifikaat sobib");
    Check(MonitorCertificatePinning.Check(cert, new string('A', 64), DateTime.UtcNow) == MonitorCertificatePinning.Result.Mismatch, "teine sõrmejälg ei sobi");
    Check(MonitorCertificatePinning.Check(cert, fp, DateTime.UtcNow.AddDays(60)) == MonitorCertificatePinning.Result.Expired, "aegunud sertifikaat ei sobi");
    Check(MonitorCertificatePinning.Check(cert, fp, DateTime.UtcNow.AddDays(-5)) == MonitorCertificatePinning.Result.NotYetValid, "veel kehtimatu sertifikaat ei sobi");
    Check(MonitorCertificatePinning.Check((X509Certificate2?)null, fp, DateTime.UtcNow) == MonitorCertificatePinning.Result.NoCertificate, "sertifikaadita ei sobi");
}

// ── Ridade reeglid ──────────────────────────────────────────────────────────
var line = MonitorQuotePlanner.Line("  MF01051911 ", "2,0 AW5754 H22", 0, 0.2345, 12.345);
Check(line.PartNumber == "MF01051911" && line.Quantity == 1 && line.WeightPerUnit == 0.23m && line.Price == 12.35m, "rida: kood trimmitud, kogus ≥ 1, kaal ja hind 2 kohta");
Check(MonitorQuotePlanner.Line("A", "", 3, 0, 0).Price == null && MonitorQuotePlanner.Line("A", "", 3, 0, 0).WeightPerUnit == null, "hind ja kaal 0 → null (Monitor arvutab)");

List<MonitorQuoteLine> Lines() => new()
{
    MonitorQuotePlanner.Line("OLEMAS", "2,0 DC01", 5, 1.5, 10),
    MonitorQuotePlanner.Line("UUS-1", "3,0 S355", 2, 2.5, 20),
    MonitorQuotePlanner.Line("UUS-1", "3,0 S355", 4, 2.5, 20, "Partii 2"),
    MonitorQuotePlanner.Line("VÄGA-PIKK-DETAILI-NIMI-123", "3,0 S355", 1, 1, 5),
};
var found = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase) { ["olemas"] = 77 };

var create = Lines();
MonitorQuotePlanner.Resolve(create, found, Settings(s => { s.UnknownPartMode = MonitorUnknownPartMode.CreatePart; s.StandardUnitId = 3; }));
Check(create[0].Action == MonitorRowAction.ExistingPart && create[0].PartId == 77, "leitud kood → olemasolev artikkel (tõstutundetult)");
Check(create[1].Action == MonitorRowAction.CreatePart && create[2].Action == MonitorRowAction.CreatePart, "puuduv kood → uus artikkel");
Check(create[3].Action == MonitorRowAction.Blocked && create[3].Problem.Contains("20"), "üle 20 märgi pikk kood peatab");
Check(MonitorQuotePlanner.BlockingSummary(create) is { } summary && summary.Contains("VÄGA-PIKK"), "peatav rida on kokkuvõttes nimega");

var noUnit = Lines();
MonitorQuotePlanner.Resolve(noUnit, found, Settings(s => s.UnknownPartMode = MonitorUnknownPartMode.CreatePart));
Check(noUnit[1].Action == MonitorRowAction.Blocked && noUnit[1].Problem.Contains("ühik"), "uue artikli ühikuta ei looda");

var additional = Lines();
MonitorQuotePlanner.Resolve(additional, found, Settings(s => { s.UnknownPartMode = MonitorUnknownPartMode.AdditionalRow; s.StandardUnitId = 9; }));
var addRow = MonitorQuotePlanner.ToAddRow(additional[1], Settings(s => s.StandardUnitId = 9));
Check(additional[1].Action == MonitorRowAction.AdditionalRow && addRow.OrderRowType == MonitorOrderRowTypes.Additional
      && addRow.AdditionalPartCode == "UUS-1" && addRow.PartDescription == "3,0 S355" && addRow.PartId == null && addRow.UnitId == 9
      && addRow.OrderedQuantity == 2 && addRow.Price == 20m && addRow.WeightPerUnit == 2.5m, "lisarida: tüüp 2, kood, kirjeldus, ühik, kogus, hind, kaal");
var partRow = MonitorQuotePlanner.ToAddRow(additional[0], Settings());
Check(partRow.OrderRowType == MonitorOrderRowTypes.Part && partRow.PartId == 77 && partRow.PartDescription == null && partRow.AdditionalPartCode == null,
    "artikli rida: tüüp 1, PartId, kirjeldus jääb Monitori artikli omaks");

var abort = Lines();
MonitorQuotePlanner.Resolve(abort, found, Settings(s => s.UnknownPartMode = MonitorUnknownPartMode.Abort));
Check(abort[0].Action == MonitorRowAction.ExistingPart && abort.Skip(1).All(l => l.Action == MonitorRowAction.Blocked), "katkesta: ainult olemasolevad artiklid");
Throws<InvalidOperationException>(() => MonitorQuotePlanner.ToAddRow(abort[1], Settings()), "peatatud rida ei lähe Monitori");
Check(MonitorQuotePlanner.Truncate(new string('x', 90), MonitorQuotePlanner.RowDescriptionMax).Length == 80, "kirjeldus lühendatakse 80 märgini");

// ── JSON ────────────────────────────────────────────────────────────────────
Check(MonitorErpJson.ErrorText("\"User login failed\"") == "User login failed", "JSON-sõne veateade");
Check(MonitorErpJson.Items("{\"$id\":\"1\",\"$values\":[{\"Id\":1},{\"Id\":2}]}").Count == 2, "$values ümbris");
var cfg = MonitorErpJson.ParseConfiguration("{\"Databases\":[{\"Number\":\"004\",\"Companies\":[{\"Identifier\":1,\"Name\":\"Test Metall AS\"}]},{\"Number\":\"001\",\"Companies\":[]}]}", "004.1");
Check(cfg.CompanyName == "Test Metall AS" && cfg.DatabaseCount == 2, "GetMonitorConfiguration: ettevõtte nimi andmebaasi ja id järgi");
Check(MonitorErpJson.EntityId("{\"CommandName\":\"Create\",\"RootEntityId\":5,\"EntityId\":6,\"Data\":null}", preferRoot: true) == 5
      && MonitorErpJson.EntityId("{\"RootEntityId\":0,\"EntityId\":6}", preferRoot: true) == 6, "EntityCommandResponse id");

// ── HTTP voog võlts-käsitlejaga ─────────────────────────────────────────────
{
    var fake = new FakeHandler();
    int logins = 0;
    fake.Respond = (req, body) =>
    {
        string path = req.RequestUri!.AbsolutePath;
        if (path.EndsWith("/login"))
        {
            logins++;
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.GetProperty("Password").GetString() != "salajane-parool") return FakeHandler.Text(HttpStatusCode.Forbidden, "\"User login failed\"");
            var ok = FakeHandler.Text(HttpStatusCode.OK, "{\"$id\":\"1\",\"SessionId\":\"keha-ei-loe\",\"MfaToken\":null}");
            ok.Headers.Add(MonitorErpClient.SessionHeader, "seanss-" + logins);
            return ok;
        }
        if (path.EndsWith("/Common/Commands/GetMonitorConfiguration"))
            return FakeHandler.Text(HttpStatusCode.OK, "{\"Databases\":[{\"Number\":\"004\",\"Companies\":[{\"Identifier\":1,\"Name\":\"Test Metall AS\"}]}]}");
        if (path.EndsWith("/Inventory/Parts"))
        {
            // Esimene artikli päring: seanss aegus (401) → klient logib uuesti sisse ja kordab.
            if (req.Headers.GetValues(MonitorErpClient.SessionHeader).First() == "seanss-1") return FakeHandler.Text(HttpStatusCode.Unauthorized, "");
            return req.RequestUri.Query.Contains("%27OLEMAS%27")
                ? FakeHandler.Text(HttpStatusCode.OK, "[{\"Id\":77,\"PartNumber\":\"OLEMAS\",\"Description\":\"x\"}]")
                : FakeHandler.Text(HttpStatusCode.OK, "[]");
        }
        if (path.EndsWith("/Inventory/Parts/Create")) return FakeHandler.Text(HttpStatusCode.OK, "{\"CommandName\":\"CreatePart\",\"RootEntityId\":501,\"EntityId\":501,\"Data\":null}");
        if (path.EndsWith("/Sales/Quotes/Create")) return FakeHandler.Text(HttpStatusCode.OK, "{\"CommandName\":\"CreateQuote\",\"RootEntityId\":9001,\"EntityId\":9001,\"Data\":null}");
        if (path.EndsWith("/Sales/Quotes/9001")) return FakeHandler.Text(HttpStatusCode.OK, "{\"Id\":9001,\"OrderNumber\":\"P-2026-15 \"}");
        return FakeHandler.Text(HttpStatusCode.NotFound, "\"no route\"");
    };
    var settings = Settings(s => { s.UnknownPartMode = MonitorUnknownPartMode.CreatePart; s.StandardUnitId = 3; s.ForceRelogin = true; });
    using var client = new MonitorErpClient(settings, fake);

    var test = await client.TestAsync();
    Check(test.CompanyName == "Test Metall AS", "ühenduse test: sisselogimine + GetMonitorConfiguration");
    Check(client.SessionId == "seanss-1", "seanss võetakse päisest X-Monitor-SessionId (mitte kehast)");
    var loginBody = JsonDocument.Parse(fake.Requests[0].Body).RootElement;
    Check(fake.Requests[0].Method == "POST" && loginBody.GetProperty("Username").GetString() == "API" && loginBody.GetProperty("ForceRelogin").GetBoolean(),
        "login keha: Username, Password, ForceRelogin");
    Check(fake.Requests[1].Session == "seanss-1" && fake.Requests[1].Body.Contains("\"IncludeLogoImageData\":false"), "käsk saadab seansi päise");

    var lines = new List<MonitorQuoteLine>
    {
        MonitorQuotePlanner.Line("OLEMAS", "2,0 DC01", 5, 1.5, 10),
        MonitorQuotePlanner.Line("UUS-1", "3,0 S355", 2, 2.5, 20),
        MonitorQuotePlanner.Line("UUS-1", "3,0 S355", 4, 2.5, 20, "Partii 2"),
    };
    var partsFound = await client.FindPartsAsync(lines.Select(l => l.PartNumber));
    Check(logins == 2 && client.SessionId == "seanss-2", "401 → üks uus sisselogimine ja päringu kordus");
    Check(partsFound.Count == 1 && partsFound["OLEMAS"] == 77, "artiklid leitakse koodi järgi, sama kood päritakse üks kord");
    Check(fake.Requests.Count(r => r.Path.EndsWith("/Inventory/Parts") && r.Query.Contains("UUS-1")) == 1, "korduv kood päritakse üks kord");
    Check(fake.Requests.Any(r => r.Query.Contains("$filter=PartNumber%20eq%20%27OLEMAS%27")), "artikli filter: PartNumber eq 'kood' kodeeritult");

    MonitorQuotePlanner.Resolve(lines, partsFound, settings);
    var progress = new List<string>();
    var result = await client.SendQuoteAsync(12, lines, new Progress<string>(progress.Add));
    Check(result.QuoteId == 9001 && result.QuoteNumber == "P-2026-15", "pakkumise id (RootEntityId) ja number (OrderNumber)");
    Check(result.CreatedPartNumbers.SequenceEqual(new[] { "UUS-1" }) && fake.Requests.Count(r => r.Path.EndsWith("/Inventory/Parts/Create")) == 1,
        "sama uus kood luuakse üks kord");
    var partBody = JsonDocument.Parse(fake.Requests.First(r => r.Path.EndsWith("/Inventory/Parts/Create")).Body).RootElement;
    Check(partBody.GetProperty("PartNumber").GetString() == "UUS-1" && partBody.GetProperty("Type").GetInt32() == MonitorPartTypes.Manufactured
          && partBody.GetProperty("StandardUnitId").GetInt64() == 3 && partBody.GetProperty("Description").GetString() == "3,0 S355",
        "artikli loomise keha: PartNumber, Description, Type, StandardUnitId");
    var quoteBody = JsonDocument.Parse(fake.Requests.First(r => r.Path.EndsWith("/Sales/Quotes/Create")).Body).RootElement;
    var rows = quoteBody.GetProperty("Rows").EnumerateArray().ToList();
    Check(quoteBody.GetProperty("CustomerId").GetInt64() == 12 && rows.Count == 3, "pakkumise keha: CustomerId ja kõik read");
    Check(rows[0].GetProperty("PartId").GetInt64() == 77 && rows[1].GetProperty("PartId").GetInt64() == 501 && rows[2].GetProperty("PartId").GetInt64() == 501
          && rows.All(r => r.GetProperty("OrderRowType").GetInt32() == 1), "read viitavad olemasolevale ja loodud artiklile (tüüp 1)");
    Check(rows[1].GetProperty("OrderedQuantity").GetDecimal() == 2 && rows[1].GetProperty("Price").GetDecimal() == 20 && rows[1].GetProperty("WeightPerUnit").GetDecimal() == 2.5m,
        "rea kogus, hind ja kaal");
    Check(!rows[0].TryGetProperty("AdditionalPartCode", out _) && !rows[0].TryGetProperty("QuoteId", out _), "null-väljad jäetakse kehast välja");
    Check(fake.Requests.All(r => !r.Path.EndsWith("/login") || r.Session == null) && fake.Requests.Where(r => !r.Path.EndsWith("/login")).All(r => r.Session != null),
        "seansi päis on igal API päringul");
}

{
    // Vale parool → selge teade; parooli ei ole teates.
    var fake = new FakeHandler { Respond = (_, _) => FakeHandler.Text(HttpStatusCode.Forbidden, "\"User login failed\"") };
    using var client = new MonitorErpClient(Settings(), fake);
    var ex = await ThrowsAsync<MonitorErpException>(() => client.TestAsync(), "vale parool peatub");
    Check(ex.Message.Contains("vale kasutajanimi või parool") && !ex.Message.Contains("salajane"), "vale parooli teade, parooli ei näidata");
}
{
    var fake = new FakeHandler { Respond = (_, _) => FakeHandler.Text(HttpStatusCode.OK, "{\"SessionId\":\"x\",\"MfaToken\":\"abc\"}") };
    using var client = new MonitorErpClient(Settings(), fake);
    var ex = await ThrowsAsync<MonitorErpException>(() => client.LoginAsync(), "MFA nõudev kasutaja peatub");
    Check(ex.Message.Contains("MFA"), "MFA teade");
}
{
    // Pakkumise loomine ebaõnnestub pärast artikli loomist: teade ütleb, et artikkel on juba Monitoris.
    var fake = new FakeHandler();
    fake.Respond = (req, _) =>
    {
        string path = req.RequestUri!.AbsolutePath;
        if (path.EndsWith("/login")) { var ok = FakeHandler.Text(HttpStatusCode.OK, "{}"); ok.Headers.Add(MonitorErpClient.SessionHeader, "s"); return ok; }
        if (path.EndsWith("/Inventory/Parts/Create")) return FakeHandler.Text(HttpStatusCode.OK, "{\"RootEntityId\":5,\"EntityId\":5}");
        return FakeHandler.Text(HttpStatusCode.BadRequest, "\"Validation failed for command CreateQuote: Customer is blocked\"");
    };
    var settings = Settings(s => { s.UnknownPartMode = MonitorUnknownPartMode.CreatePart; s.StandardUnitId = 1; });
    using var client = new MonitorErpClient(settings, fake);
    var lines = new List<MonitorQuoteLine> { MonitorQuotePlanner.Line("UUS-2", "1,5 DC01", 1, 0.5, 3) };
    MonitorQuotePlanner.Resolve(lines, new Dictionary<string, long>(), settings);
    var ex = await ThrowsAsync<MonitorErpException>(() => client.SendQuoteAsync(1, lines), "pakkumise viga peatub");
    Check(ex.Message.Contains("Customer is blocked") && ex.Message.Contains("UUS-2") && ex.Message.Contains("olemasolevatena"),
        "veateade: Monitori põhjus ja juba loodud artiklid");
    Check(fake.Requests.Count(r => r.Path.EndsWith("/Sales/Quotes/Create")) == 1, "400 korral ei korrata");
    Check(lines[0].Action == MonitorRowAction.ExistingPart && lines[0].PartId == 5, "loodud artikkel märgitakse olemasolevaks");
    await ThrowsAsync<MonitorErpException>(() => client.SendQuoteAsync(1, lines), "uuesti saatmine");
    Check(fake.Requests.Count(r => r.Path.EndsWith("/Inventory/Parts/Create")) == 1, "uuesti saatmisel artiklit teist korda ei looda");
}

{
    // Päris TLS ühendus kohaliku isetehtud sertifikaadiga serveriga: sertifikaadi lugemine ja HttpClienti kinnitamise tagasikutse.
    using var key = RSA.Create(2048);
    var request = new CertificateRequest("CN=127.0.0.1", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
    using var ephemeral = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
#pragma warning disable SYSLIB0057
    using var serverCert = new X509Certificate2(ephemeral.Export(X509ContentType.Pfx));
#pragma warning restore SYSLIB0057
    var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
    listener.Start();
    int port = ((IPEndPoint)listener.LocalEndpoint).Port;
    using var stop = new CancellationTokenSource();
    var serverTask = Task.Run(async () =>
    {
        while (!stop.IsCancellationRequested)
        {
            System.Net.Sockets.TcpClient tcp;
            try { tcp = await listener.AcceptTcpClientAsync(stop.Token); } catch (OperationCanceledException) { break; }
            _ = Task.Run(async () =>
            {
                using (tcp)
                {
                    try
                    {
                        using var ssl = new System.Net.Security.SslStream(tcp.GetStream());
                        await ssl.AuthenticateAsServerAsync(serverCert);
                        var buffer = new byte[8192]; var received = new StringBuilder();
                        while (!received.ToString().Contains("\r\n\r\n"))
                        {
                            int n = await ssl.ReadAsync(buffer); if (n == 0) return;
                            received.Append(Encoding.UTF8.GetString(buffer, 0, n));
                        }
                        string head = received.ToString();
                        int length = head.Split("\r\n").Where(h => h.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                            .Select(h => int.Parse(h[15..].Trim())).FirstOrDefault();
                        int have = Encoding.UTF8.GetByteCount(head[(head.IndexOf("\r\n\r\n", StringComparison.Ordinal) + 4)..]);
                        while (have < length) { int n = await ssl.ReadAsync(buffer); if (n == 0) break; have += n; }
                        byte[] reply = Encoding.UTF8.GetBytes("HTTP/1.1 200 OK\r\nX-Monitor-SessionId: tls-ok\r\nContent-Type: application/json\r\nContent-Length: 2\r\nConnection: close\r\n\r\n{}");
                        await ssl.WriteAsync(reply);
                        await ssl.FlushAsync();
                    }
                    catch (Exception) { /* klient katkestas kätluse (vale sertifikaat) */ }
                }
            });
        }
    });

    var info = await MonitorErpClient.FetchCertificateAsync("127.0.0.1", port);
    Check(info.Fingerprint == MonitorCertificatePinning.Fingerprint(serverCert.RawData) && info.Subject.Contains("127.0.0.1") && !info.TrustedBySystem,
        "serveri sertifikaat loetakse kätlusest (sõrmejälg, subjekt, süsteem ei usalda)");

    using (var pinned = new MonitorErpClient(Settings(s => { s.Host = "127.0.0.1"; s.Port = port; s.CertificateFingerprint = info.Fingerprint; })))
    {
        await pinned.LoginAsync();
        Check(pinned.SessionId == "tls-ok", "kinnitatud sõrmejäljega TLS ühendus ja sisselogimine töötab");
    }
    using (var wrong = new MonitorErpClient(Settings(s => { s.Host = "127.0.0.1"; s.Port = port; s.CertificateFingerprint = new string('B', 64); })))
    {
        var ex = await ThrowsAsync<MonitorErpException>(() => wrong.LoginAsync(), "vale sõrmejäljega ühendust ei looda");
        Check(ex.Message.Contains("ei vasta usaldatud sõrmejäljele"), "vale sõrmejälje teade");
    }
    using (var unpinned = new MonitorErpClient(Settings(s => { s.Host = "127.0.0.1"; s.Port = port; })))
    {
        var ex = await ThrowsAsync<MonitorErpException>(() => unpinned.LoginAsync(), "usaldamata isetehtud sertifikaadiga ühendust ei looda");
        Check(ex.Message.Contains("Usalda sertifikaati"), "usaldamata sertifikaadi teade juhatab „Usalda sertifikaati” juurde");
    }
    stop.Cancel();
    listener.Stop();
    try { await serverTask; } catch (Exception) { }
}

// ── 2.7.36 Pistik ───────────────────────────────────────────────────────────
await PistikChecks.Run(Check);

Console.WriteLine($"\nKõik {passed} kontrolli läbitud.");
return 0;

sealed class FakeHandler : HttpMessageHandler
{
    public sealed record Seen(string Method, string Path, string Query, string? Session, string Body);
    public List<Seen> Requests { get; } = new();
    public Func<HttpRequestMessage, string, HttpResponseMessage> Respond { get; set; } = (_, _) => Text(HttpStatusCode.NotFound, "");

    public static HttpResponseMessage Text(HttpStatusCode status, string body)
        => new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        string body = request.Content == null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
        string? session = request.Headers.TryGetValues(MonitorErpClient.SessionHeader, out var v) ? v.First() : null;
        Requests.Add(new Seen(request.Method.Method, request.RequestUri!.AbsolutePath, request.RequestUri.Query, session, body));
        return Respond(request, body);
    }
}
