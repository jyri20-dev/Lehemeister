// Jüri 10.11 (jäägiladu): selle arvuti ladu (remnants.json) ja ühise serveri klient koos võrguta järjekorraga (remnants_outbox.json).
using System.Net;
using System.Text.Json;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Persistence;

static class RemnantStockTests
{
    public static async Task RunAsync(Action<bool, string> check)
    {
        string root = Path.Combine(Path.GetTempPath(), "calculaator-remnants-" + Guid.NewGuid().ToString("N"));
        try
        {
            await LocalAsync(check, Path.Combine(root, "local"));
            await SharedAsync(check, Path.Combine(root, "shared"));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    private static StockRemnant New(double w = 1500, double h = 800, string location = "riiul 3") => new()
    {
        MaterialKey = "S355-5", MaterialName = "5,0 S355", ThicknessMm = 5, WidthMm = w, HeightMm = h, WeightKg = 47.1,
        SourceProject = "Kärcher", SourceSheet = 2, SourceKey = "abc", Location = location,
    };

    private static async Task<Exception?> Throws(Func<Task> action)
    {
        try { await action(); return null; } catch (Exception ex) { return ex; }
    }

    private static async Task LocalAsync(Action<bool, string> check, string dir)
    {
        string path = Path.Combine(dir, "remnants.json");
        var store = new LocalRemnantStore(path, "mari");
        check(!store.IsShared && (await store.ListAsync()).Count == 0, "jäägiladu (kohalik): faili pole = tühi ladu");
        var a = await store.AddAsync(New());
        check(a.Number == "J-0001" && a.Author == "mari" && a.Status == StockRemnantStatus.InStock && Guid.TryParse(a.Id, out _) && a.Revision == 1
              && a.CreatedAt.EndsWith("Z") && a.Location == "riiul 3", "jäägiladu (kohalik): uus jääk J-0001, autor, staatus laos, GUID, aeg UTC");
        var b = await store.AddAsync(New(600, 400));
        check(b.Number == "J-0002", "jäägiladu (kohalik): järgmine number J-0002");
        var again = await store.AddAsync(New().WithId(a.Id));
        check(again.Number == "J-0001" && (await store.ListAsync()).Count == 2, "jäägiladu (kohalik): sama id teist korda = olemasolev kirje (korduv salvestus ohutu)");
        var reread = new LocalRemnantStore(path, "jaan");
        var list = await reread.ListAsync();
        check(list.Count == 2 && list.Select(r => r.Number).OrderBy(n => n).SequenceEqual(new[] { "J-0001", "J-0002" }) && list.First(r => r.Id == b.Id).WidthMm == 600,
            "jäägiladu (kohalik): fail loetakse uuesti (mõõdud, numbrid)");
        var used = await reread.UpdateAsync(a.Id, new StockRemnantChange(StockRemnantStatus.Used, null, "Uus töö"));
        check(used.Status == StockRemnantStatus.Used && used.UsedProject == "Uus töö" && used.UsedAt.Length > 0 && used.ModifiedBy == "jaan" && used.Revision == 2
              && used.Location == "riiul 3", "jäägiladu (kohalik): kasutatuks (töö, aeg, muutja, versioon), asukoht jääb");
        var back = await reread.UpdateAsync(a.Id, new StockRemnantChange(StockRemnantStatus.InStock));
        check(back.UsedAt == "" && back.UsedProject == "", "jäägiladu (kohalik): tagasi lattu tühjendab kasutamise");
        await reread.DeleteAsync(b.Id);
        var c = await reread.AddAsync(New());
        check((await reread.ListAsync()).Count == 2 && c.Number == "J-0003", "jäägiladu (kohalik): kustutatud jäägi numbrit ei anta uuesti (loendur failis)");
        var bad = await Throws(() => reread.AddAsync(New(0, 100)));
        check(bad is RemnantStoreException { StatusCode: 400 }, "jäägiladu (kohalik): vigane mõõt lükatakse tagasi");
        var badStatus = await Throws(() => reread.UpdateAsync(a.Id, new StockRemnantChange("kadunud")));
        var missing = await Throws(() => reread.UpdateAsync(Guid.NewGuid().ToString("D"), new StockRemnantChange(StockRemnantStatus.Used)));
        check(badStatus is RemnantStoreException { StatusCode: 400 } && missing is RemnantStoreException { StatusCode: 404 }, "jäägiladu (kohalik): tundmatu staatus 400, tundmatu jääk 404");
        // Ülevaatus 10.11: üleminekud ka kohalikus laos (reserveering töö kaupa, kasutatud jääk, oodatud versioon)
        var d = await reread.AddAsync(New(900, 700));
        var reserved = await reread.UpdateAsync(d.Id, new StockRemnantChange(StockRemnantStatus.Reserved, ExpectedRevision: d.Revision, Job: "Töö A #aaaaaa"));
        check(reserved.Status == StockRemnantStatus.Reserved && reserved.ReservedFor == "Töö A #aaaaaa", "jäägiladu (kohalik): reserveerimine töö nimel");
        var stale = await Throws(() => reread.UpdateAsync(d.Id, new StockRemnantChange(Location: "x", ExpectedRevision: d.Revision)));
        var otherReserve = await Throws(() => reread.UpdateAsync(d.Id, new StockRemnantChange(StockRemnantStatus.Reserved, Job: "Töö B #bbbbbb")));
        var otherUse = await Throws(() => reread.UpdateAsync(d.Id, new StockRemnantChange(StockRemnantStatus.Used, null, "B", Job: "Töö B #bbbbbb")));
        var otherRelease = await Throws(() => reread.UpdateAsync(d.Id, new StockRemnantChange(StockRemnantStatus.InStock, Job: "Töö B #bbbbbb")));
        check(stale is RemnantStoreException { StatusCode: 409 } && otherReserve is RemnantStoreException { StatusCode: 409 } && otherUse is RemnantStoreException { StatusCode: 409 }
              && otherRelease is RemnantStoreException { StatusCode: 409 }, "jäägiladu (kohalik): vana versioon ja teise töö reserveering = 409 (reserveerimine, kasutamine, vabastamine)");
        var usedD = await reread.UpdateAsync(d.Id, new StockRemnantChange(StockRemnantStatus.Used, null, "Töö A", Job: "Töö A #aaaaaa"));
        var again2 = await Throws(() => reread.UpdateAsync(d.Id, new StockRemnantChange(StockRemnantStatus.Used, null, "Töö C", Job: "Töö C #cccccc")));
        var reserveUsed = await Throws(() => reread.UpdateAsync(d.Id, new StockRemnantChange(StockRemnantStatus.Reserved, Job: "Töö C #cccccc")));
        check(usedD.Status == StockRemnantStatus.Used && usedD.ReservedFor == "" && again2 is RemnantStoreException { StatusCode: 409 } && reserveUsed is RemnantStoreException { StatusCode: 409 },
            "jäägiladu (kohalik): oma reserveering kasutatuks; kasutatud jääki ei saa uuesti kasutada ega reserveerida");
        // Mitu ladu-objekti (nagu kaks programmi) samal failil: numbrid unikaalsed, lukufail vabaneb
        var s1 = new LocalRemnantStore(path, "a"); var s2 = new LocalRemnantStore(path, "b");
        var many = await Task.WhenAll(Enumerable.Range(0, 10).Select(i => (i % 2 == 0 ? s1 : s2).AddAsync(New(500 + i, 400))));
        check(many.Select(r => r.Number).Distinct().Count() == 10 && (await s1.ListAsync()).Count == 13, "jäägiladu (kohalik): samaaegsed lisamised kahest laost – numbrid unikaalsed");
        using (var held = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            var waiting = s1.ListAsync();
            await Task.Delay(300);
            check(!waiting.IsCompleted, "jäägiladu (kohalik): teise programmi lukk – lugemine ootab");
            held.Dispose();
            check((await waiting).Count == 13, "jäägiladu (kohalik): luku vabanedes jätkub");
        }

        File.WriteAllText(path, "{katki");
        check(await Throws(() => reread.ListAsync()) is RemnantStoreException, "jäägiladu (kohalik): vigane fail annab loetava vea (ei kustuta ladu vaikselt)");
        check(!Directory.EnumerateFiles(dir, "*.tmp").Any(), "jäägiladu (kohalik): ajutisi faile ei jää");

        // Serveri seadistuseta RemnantStock = sama kohalik fail.
        var stock = new RemnantStock(Path.Combine(dir, "facade"), () => null, "mari");
        var viaFacade = await stock.AddAsync(New());
        check(!stock.IsShared && viaFacade.Number == "J-0001" && File.Exists(Path.Combine(dir, "facade", "remnants.json")), "jäägiladu: serverita kasutatakse selle arvuti faili");
    }

    private static StockRemnant WithId(this StockRemnant r, string id) { r.Id = id; return r; }

    private static string Json(StockRemnant r) => JsonSerializer.Serialize(r, new JsonSerializerOptions(JsonSerializerDefaults.Web));

    private static async Task SharedAsync(Action<bool, string> check, string dir)
    {
        var handler = new FakeHandler();
        var stock = new RemnantStock(dir, () => new SharedProjectsClient(new HttpClient(handler, false) { BaseAddress = new Uri("https://nas.test:5089/") }, "mari", "PC-7"), "mari");
        var server = new StockRemnant { Id = "11111111-2222-3333-4444-555555555555", Number = "J-0005", MaterialKey = "S355-5", MaterialName = "5,0 S355", ThicknessMm = 5,
            WidthMm = 2900, HeightMm = 1500, Status = StockRemnantStatus.InStock, Author = "jaan", CreatedAt = "2026-11-10T08:00:00.000Z", Revision = 1, Location = "riiul 1" };
        handler.Respond(HttpStatusCode.OK, "[" + Json(server) + "]");
        var list = await stock.ListAsync();
        check(stock.IsShared && handler.Last!.Method == HttpMethod.Get && handler.Last.Path == "/api/v1/remnants" && handler.LastUser == "mari"
              && list.Count == 1 && list[0].Number == "J-0005" && list[0].WidthMm == 2900 && !list[0].Pending && File.Exists(stock.CachePath),
            "jäägiladu (server): GET api/v1/remnants, X-FS-User, väljad camelCase, koopia vahemällu");

        var created = server.Clone(); created.Id = "22222222-2222-3333-4444-555555555555"; created.Number = "J-0006"; created.Author = "mari";
        handler.Respond(HttpStatusCode.OK, Json(created));
        var request = New(); request.Id = created.Id;
        var added = await stock.AddAsync(request);
        using (var body = JsonDocument.Parse(handler.LastBody!))
            check(handler.Last!.Method == HttpMethod.Post && body.RootElement.GetProperty("id").GetString() == created.Id && body.RootElement.GetProperty("widthMm").GetDouble() == 1500
                  && body.RootElement.GetProperty("location").GetString() == "riiul 3" && body.RootElement.GetProperty("sourceKey").GetString() == "abc" && !body.RootElement.TryGetProperty("number", out _)
                  && added.Number == "J-0006", "jäägiladu (server): POST keha (id, mõõdud, asukoht, sõrmejälg; numbrit annab server)");

        handler.Respond(HttpStatusCode.Forbidden, "{\"error\":\"Jääke saab kustutada ainult administraator.\"}");
        var forbidden = await Throws(() => stock.DeleteAsync(server.Id));
        check(forbidden is RemnantStoreException { StatusCode: 403 } f && f.Message.Contains("administraator"), "jäägiladu (server): kustutamine 403 loetava teatega");

        // Võrguta: uus jääk ja muudatus järjekorda, nimekiri vahemälust + saatmata
        handler.Fail = new HttpRequestException("Connection refused");
        var pending = await stock.AddAsync(New(700, 650, "riiul 9"));
        var changed = await stock.UpdateAsync(server.Id, new StockRemnantChange(StockRemnantStatus.Used, null, "Töö X"));
        check(pending.Pending && pending.Number == "" && Guid.TryParse(pending.Id, out _) && stock.LoadOutbox().Count == 2 && stock.LastNotice.Contains("hiljem")
              && changed.Status == StockRemnantStatus.Used && changed.Pending, "jäägiladu (võrguta): uus jääk ja muudatus jäävad järjekorda (numbrita, saatmata)");
        var offline = await stock.ListAsync();
        check(offline.Count == 2 && offline[0].Id == pending.Id && offline[0].Pending && offline.First(r => r.Id == server.Id).Status == StockRemnantStatus.Used
              && stock.LastNotice.Contains("viimati laetud"), "jäägiladu (võrguta): nimekiri vahemälust + saatmata jääk + saatmata muudatus");

        // Ühendus tagasi: järjekord saadetakse enne nimekirja (POST, PUT, GET), järjekord tühjeneb
        handler.Fail = null;
        handler.All.Clear();
        var sentRemnant = pending.Clone(); sentRemnant.Number = "J-0007"; sentRemnant.Pending = false;
        var usedServer = server.Clone(); usedServer.Status = StockRemnantStatus.Used;
        handler.Responder = body => handler.Last!.Method == HttpMethod.Post ? (HttpStatusCode.OK, Json(sentRemnant))
            : handler.Last.Method == HttpMethod.Put ? (HttpStatusCode.OK, Json(usedServer))
            : (HttpStatusCode.OK, "[" + Json(sentRemnant) + "," + Json(usedServer) + "]");
        var online = await stock.ListAsync();
        check(handler.All.Select(a => a.Request.Method.Method).SequenceEqual(new[] { "POST", "PUT", "GET" }) && handler.All[1].Request.Path == "/api/v1/remnants/" + server.Id
              && JsonDocument.Parse(handler.All[1].Body!).RootElement.GetProperty("status").GetString() == "kasutatud"
              && JsonDocument.Parse(handler.All[1].Body!).RootElement.GetProperty("expectedRevision").GetInt64() == 1
              && !JsonDocument.Parse(handler.All[1].Body!).RootElement.TryGetProperty("location", out _)
              && stock.LoadOutbox().Count == 0 && online.Count == 2 && online.All(r => !r.Pending) && online.Any(r => r.Number == "J-0007"),
            "jäägiladu: saatmata järjekord läheb serverisse järjekorras (sama id), PUT ainult muudetud väljadega, siis nimekiri");

        // Püsiv keeldumine (404) eemaldab kirje järjekorrast, ajutine (500) jätab alles
        handler.Responder = null;
        handler.Fail = new HttpRequestException("Connection refused");
        await stock.UpdateAsync(Guid.NewGuid().ToString("D"), new StockRemnantChange(Location: "riiul 2"));
        handler.Fail = null;
        handler.Respond(HttpStatusCode.InternalServerError, "{}");
        handler.Then(HttpStatusCode.OK, "[]");
        var afterError = await stock.ListAsync();
        check(afterError.Count == 0 && stock.LoadOutbox().Count == 1 && stock.LastNotice.Contains("ei saanud saata"),
            "jäägiladu: serveri viga (500) saatmisel jätab muudatuse järjekorda, nimekiri tuleb ikkagi");
        handler.Respond(HttpStatusCode.NotFound, "{\"error\":\"Jääki ei leitud.\"}");
        handler.Then(HttpStatusCode.OK, "[]");
        var afterDrop = await stock.ListAsync();
        check(stock.LoadOutbox().Count == 0 && stock.LastNotice.Contains("ei võtnud") && afterDrop.Count == 0, "jäägiladu: püsiv keeldumine (404) eemaldab muudatuse järjekorrast ja ütleb seda");

        // Võrguta kaks muudatust samale jäägile: oodatud versioonid järjest (1, 2); server ütleb 409 (keegi muutis vahepeal) → välja, teadega
        handler.Respond(HttpStatusCode.OK, "[" + Json(server) + "]");
        await stock.ListAsync();   // vahemällu versioon 1
        handler.Fail = new HttpRequestException("Connection refused");
        await stock.UpdateAsync(server.Id, new StockRemnantChange(StockRemnantStatus.Reserved, Job: "Töö A #aaaaaa"));
        await stock.UpdateAsync(server.Id, new StockRemnantChange(StockRemnantStatus.Used, null, "Töö A", Job: "Töö A #aaaaaa"));
        var queuedRevisions = stock.LoadOutbox().Select(e => e.Change!.ExpectedRevision).ToList();
        check(queuedRevisions.SequenceEqual(new long?[] { 1, 2 }), $"jäägiladu (võrguta): järjekorra muudatused oodatud versiooniga 1, 2 ({string.Join(",", queuedRevisions)})");
        handler.Fail = null;
        handler.Respond(HttpStatusCode.Conflict, "{\"error\":\"J-0005: jääki muudeti vahepeal (jaan); laadi ladu uuesti.\"}");
        handler.Then(HttpStatusCode.Conflict, "{\"error\":\"J-0005 on teise töö reserveeringus (Töö B #bbbbbb).\"}");
        handler.Then(HttpStatusCode.OK, "[]");
        await stock.ListAsync();
        check(stock.LoadOutbox().Count == 0 && stock.LastNotice.Contains("jäeti välja") && stock.LastNotice.Contains("muudeti vahepeal"),
            "jäägiladu: server 409 (keegi muutis vahepeal) – järjekorra muudatus jäetakse välja ja öeldakse, teise muudatust üle ei kirjutata");

        // Vanem server (404 ilma veatekstita): järjekord jääb alles, teade „uuenda”
        handler.Fail = new HttpRequestException("Connection refused");
        await stock.AddAsync(New(640, 480));
        handler.Fail = null;
        handler.Respond(HttpStatusCode.NotFound, "");
        var old = await Throws(() => stock.ListAsync());
        check(stock.LoadOutbox().Count == 1 && stock.LastNotice.Contains("jäävad selle arvuti järjekorda") && old is RemnantStoreException o && o.Message.Contains("Uuenda"),
            "jäägiladu: vanem server (404 ilma tekstita) – saatmata jääk jääb järjekorda, teade „uuenda peaarvuti programm”");
    }
}
