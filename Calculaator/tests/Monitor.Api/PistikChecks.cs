// 2.7.36 Pistik (Integrations/Pistik.cs, PistikSender.cs, MonitorErpClient.Pistik.cs): arvutus käsitsi arvutatud näitega, eelkontroll ja
// saatmise järjekord võltsserveriga. Päris Monitori ei kasutata. Näited on välja mõeldud (kliendi andmeid siin ei ole).
using FinestSteelCalculator.Infrastructure.Integrations;
using System.Net;
using System.Text.Json;

static class PistikChecks
{
    const string Steel = "3,0 EN1.4301 2B";

    static PistikInput Example()
    {
        var input = new PistikInput();
        input.Groups.Add(new PistikGroup("FIBER1", Steel, 30, 1));
        input.Groups.Add(new PistikGroup("FIBER1", Steel, 20, 3));
        void Part(string name, double kg, double qty, double unit, params string[] extra)
        {
            input.Rows.Add(new PistikRow(name, 10, "JOONEST", 0, Steel, kg, qty));
            input.Rows.Add(new PistikRow(name, 20, "FIBER1", unit, Steel, kg, qty));
            int no = 30;
            foreach (string e in extra) { input.Rows.Add(new PistikRow(name, no, e, 0, Steel, kg, qty)); no += 10; }
            input.Rows.Add(new PistikRow(name, no, "KOMPL", 0, Steel, kg, qty));
        }
        Part("PLAAT-A", 1.07, 28, 0.35);
        Part("NURK-B", 0.99, 4, 0.32, "PAINDE1");
        return input;
    }

    static bool Near(double a, double b) => Math.Abs(a - b) < 1e-9;

    public static async Task Run(Action<bool, string> check)
    {
        var day = new DateTime(2026, 12, 26);

        // ── Ettevõtte number: testkeskkond ──────────────────────────────────
        var test = new MonitorErpSettings { Host = "erp.example", Port = 8001, Language = "et", CompanyNumber = "001_1.1", Username = "API", Password = "x" };
        MonitorErpUrls.Validate(test);
        check(MonitorErpUrls.CompanyRoot(test).ToString() == "https://erp.example:8001/et/001_1.1/", "testettevõtte number 001_1.1 on lubatud ja läheb aadressi muutmata");
        check(MonitorErpUrls.IsCopyDatabase("001_1.1") && !MonitorErpUrls.IsCopyDatabase("001.1"), "001_1.1 on andmebaasi koopia (test), 001.1 on põhiandmebaas");
        check(MonitorErpUrls.SplitCompany("001_1.1") == ("001_1", 1L), "testettevõtte number: andmebaas 001_1, ettevõte 1");
        bool threw = false;
        try { MonitorErpUrls.Validate(new MonitorErpSettings { Host = "h", CompanyNumber = "001_.1", Username = "a", Password = "b" }); } catch (ArgumentException) { threw = true; }
        check(threw, "vigane koopia number (001_.1) peatub");

        // ── Arvutus: käsitsi arvutatud näide ────────────────────────────────
        var settings = new PistikSettings { Workstation = "C", CounterDate = "200101", Counter = 55 };
        var plan = PistikCalculator.Calculate(Example(), settings, "Näidis AS", day);
        check(plan.CanSend && plan.Parts.Count == 2, "näide: kaks artiklit, vigu ei ole");
        var a = plan.Parts[0];
        var b = plan.Parts[1];
        check(Near(a.ScrapPercent, 22.5), "praak % = Σ(praak × lehed) / Σ lehed = (30×1 + 20×3) / 4 = 22,5");
        check(a.MaterialQuantityKg == 1.38 && b.MaterialQuantityKg == 1.28, "materjali kogus = netokaal / 0,775, 2 kohta: 1,07 → 1,38 ja 0,99 → 1,28");
        check(a.Operations.Select(o => (o.Number, o.WorkCenter)).SequenceEqual(new[] { (10, "JOONEST"), (20, "FIBER1"), (30, "KOMPL") })
              && b.Operations.Select(o => (o.Number, o.WorkCenter)).SequenceEqual(new[] { (10, "JOONEST"), (20, "FIBER1"), (30, "PAINDE1"), (40, "KOMPL") }),
            "operatsioonid numbri järjekorras");
        // Masina seadistusaeg 15 + (4 − 1) × 5 = 30 min, jagatud kaalu järgi: Σ = 28 × 1,07 + 4 × 0,99 = 33,92.
        check(Near(a.Operations[1].SetupMin, 30 / 33.92 * 29.96) && Near(b.Operations[1].SetupMin, 30 / 33.92 * 3.96), "pingi seadistusaeg jagatakse kaalu järgi (30 min → 26,50 ja 3,50)");
        check(Near(a.Operations[1].SetupMin + b.Operations[1].SetupMin, 30), "jagatud seadistusajad annavad kokku masina seadistusaja");
        check(a.Operations[0].SetupMin == 15 && a.Operations[2].SetupMin == 9 && b.Operations[2].SetupMin == 15, "jagamata töökeskus: käivitusaeg (JOONEST 15, KOMPL 9, PAINDE1 15)");
        check(a.Operations[1].UnitMin == 0.35 && a.Operations[0].UnitMin == 0, "tükiaeg ainult pingi operatsioonil");
        check(a.ArticleNumber == "NÄID261226C00001" && b.ArticleNumber == "NÄID261226C00002" && plan.Counter == 2 && plan.CounterDate == "261226",
            "artiklinumber: kliendi 4 tähte + yymmdd + tööjaam + loendur; uuel päeval algab loendur 1-st");
        var sameDay = PistikCalculator.Calculate(Example(), new PistikSettings { Workstation = "C", CounterDate = "261226", Counter = 7 }, "ab", day);
        check(sameDay.Parts[0].ArticleNumber == "AB261226C00008" && sameDay.Counter == 9, "samal päeval jätkub loendur; lühike kliendinimi sobib");
        check(PistikCalculator.MonitorTicks(15) == 9_000_000_000 && PistikCalculator.MonitorTicks(0.35) == 210_000_000, "Monitori aeg: minutid × 600 000 000");

        // Ilma lehtedeta (paigutus puudub): praak 0, masina seadistusaeg = käivitusaeg.
        var noSheets = Example();
        noSheets.Groups.Clear();
        var plain = PistikCalculator.Calculate(noSheets, new PistikSettings { Workstation = "C" }, "Näidis AS", day);
        check(plain.Parts[0].MaterialQuantityKg == 1.07 && Near(plain.Parts[0].Operations[1].SetupMin + plain.Parts[1].Operations[1].SetupMin, 15), "lehtedeta: materjal = netokaal, seadistusaeg = käivitusaeg jagatult");

        // Vead, mis peatavad.
        var unknown = Example();
        unknown.Rows.Add(new PistikRow("X", 20, "TUNDMATU", 1, Steel, 1, 1));
        check(PistikCalculator.Calculate(unknown, new PistikSettings { Workstation = "C" }, "Näidis AS", day).Errors.Any(e => e.Contains("TUNDMATU")), "seadetes puuduv töökeskus peatab nimega");
        var full = Example();
        full.Groups.Add(new PistikGroup("FIBER1", Steel, 400, 50));
        check(PistikCalculator.Calculate(full, new PistikSettings { Workstation = "C" }, "Näidis AS", day).Errors.Any(e => e.Contains("praak")), "praak üle 100 % peatab (endine pistik oleks saatnud negatiivse koguse)");
        var twice = Example();
        twice.Rows.Add(new PistikRow("PLAAT-A", 50, "LIHV", 0, "1,5 DC01", 2, 1));
        check(PistikCalculator.Calculate(twice, new PistikSettings { Workstation = "C" }, "Näidis AS", day).Errors.Any(e => e.Contains("PLAAT-A")), "sama nimi kahe materjaliga peatab");
        var batches = Example();
        batches.Rows.AddRange(Example().Rows.Where(r => r.PartName == "NURK-B"));
        check(PistikCalculator.Calculate(batches, new PistikSettings { Workstation = "C" }, "Näidis AS", day).Errors.Any(e => e.Contains("NURK-B") && e.Contains("mitu korda") && e.Contains("partiis")),
            "sama detail kahes partiis peatab ja teade ütleb seda (Monitoris on see üks artikkel)");
        var zero = new PistikInput();
        zero.Rows.Add(new PistikRow("NULL", 20, "FIBER1", 1, Steel, 0, 3));
        check(PistikCalculator.Calculate(zero, new PistikSettings { Workstation = "C" }, "Näidis AS", day).Errors.Any(e => e.Contains("kaal")), "kaaluta detail peatab");
        check(PistikCalculator.Calculate(Example(), new PistikSettings { Workstation = "C" }, "", day).Errors.Any(e => e.Contains("Klient")), "kliendita ei nummerdata");
        check(new PistikSettings().Workstation == "" && PistikCalculator.Calculate(Example(), new PistikSettings(), "Näidis AS", day).Errors.Any(e => e.Contains("tööjaama täht")),
            "tööjaama täht on vaikimisi määramata ja ilma selleta ei nummerdata (endine pistik kasutab oma arvutis C-d)");

        // ── Joonised kaustast ───────────────────────────────────────────────
        string root = Path.Combine(Path.GetTempPath(), "pistik-" + Guid.NewGuid().ToString("N"));
        string clientDir = Path.Combine(root, "Näidis AS");
        Directory.CreateDirectory(Path.Combine(clientDir, "2026"));
        File.WriteAllText(Path.Combine(clientDir, "PLAAT-A.pdf"), "");
        File.WriteAllText(Path.Combine(clientDir, "2026", "plaat-a.dxf"), "");
        File.WriteAllText(Path.Combine(clientDir, "PLAAT-A2.pdf"), "");
        File.WriteAllText(Path.Combine(clientDir, "PLAAT-A"), "");
        var files = PistikFiles.Find(root, "Näidis AS", new[] { "PLAAT-A", "NURK-B" });
        check(files.Count == 1 && files["PLAAT-A"].Count == 2, "joonised: nimi + laiend, ka alamkaustast; PLAAT-A2 ja laiendita fail ei sobi");
        check(files["PLAAT-A"].Contains("\\\\Näidis AS\\\\PLAAT-A.pdf"), "Monitori failinimi: \\\\klient\\\\suhteline tee (kahekordsed kaldkriipsud nagu endisel pistikul)");
        check(PistikFiles.Find(root, "Puuduv Klient", new[] { "PLAAT-A" }).Count == 0 && PistikFiles.Find("", "Näidis AS", new[] { "PLAAT-A" }).Count == 0, "puuduv kaust või määramata tee: jooniseid ei ole, viga ei ole");

        // ── Eelkontroll ja saatmine võltsserveriga ──────────────────────────
        var fake = new FakeHandler();
        long next = 1000;
        bool materialMissing = false, failAt = false, numberTaken = false, weightFails = false;
        fake.Respond = (req, body) =>
        {
            string path = req.RequestUri!.AbsolutePath;
            string query = Uri.UnescapeDataString(req.RequestUri.Query);
            if (path.EndsWith("/login"))
            {
                var r = FakeHandler.Text(HttpStatusCode.OK, "{}");
                r.Headers.Add(MonitorErpClient.SessionHeader, "s1");
                return r;
            }
            string api = path[(path.IndexOf("/api/v1/", StringComparison.Ordinal) + 8)..];
            if (req.Method == HttpMethod.Get)
                return FakeHandler.Text(HttpStatusCode.OK, api switch
                {
                    "Manufacturing/WorkCenters" => query.Contains("'JOONEST'") ? "[{\"Id\":\"11\",\"Number\":\"JOONEST\"}]" : query.Contains("'FIBER1'") ? "[{\"Id\":\"12\",\"Number\":\"FIBER1\"}]"
                        : query.Contains("'KOMPL'") ? "[{\"Id\":\"13\",\"Number\":\"KOMPL\"}]" : query.Contains("'PAINDE1'") ? "[{\"Id\":\"14\",\"Number\":\"PAINDE1\"}]" : "[]",
                    "Inventory/Parts" when query.Contains("PartPlanningInformations") => "[{\"Id\":\"1\",\"PartPlanningInformations\":[{\"Id\":\"70\",\"WarehouseId\":\"2\"},{\"Id\":\"71\",\"WarehouseId\":\"1\"}]}]",
                    "Inventory/Parts" => query.Contains("'" + Steel + "'") ? (materialMissing ? "[]" : "[{\"Id\":\"500\",\"PartNumber\":\"M-3\",\"Description\":\"" + Steel + "\"}]")
                        : query.Contains("'NURK-B'") ? "[{\"Id\":\"9\",\"PartNumber\":\"VANA1\",\"Description\":\"NURK-B\"}]"
                        : numberTaken && query.Contains("PartNumber eq 'NÄID261226C00002'") ? "[{\"Id\":\"77\",\"PartNumber\":\"NÄID261226C00002\",\"Description\":\"muu\"}]" : "[]",
                    "Common/Units" => "[{\"Id\":\"3\",\"Code\":\"Tk\"}]",
                    "Common/FilePaths" => "[{\"Id\":\"8\",\"Description\":\"Joonised\"}]",
                    _ when api.StartsWith("Sales/Quotes/") => "{\"Id\":\"900\",\"OrderNumber\":\"P-2041\"}",
                    _ => "[]",
                });
            if (failAt && api == "Manufacturing/Preparations/AddMaterialRow") return FakeHandler.Text(HttpStatusCode.BadRequest, "\"Material is blocked\"");
            if (weightFails && api == "Inventory/Parts/SetProperties") return FakeHandler.Text(HttpStatusCode.BadRequest, "\"Weight not allowed\"");
            long id = api == "Sales/Quotes/Create" ? 900 : ++next;
            return FakeHandler.Text(HttpStatusCode.OK, "{\"EntityId\":\"" + id + "\",\"RootEntityId\":\"" + id + "\"}");
        };

        var send = new PistikSettings { Workstation = "C", FilesPath = root, CounterDate = "200101" };
        using var client = new MonitorErpClient(test, fake);
        var checkPlan = PistikCalculator.Calculate(Example(), send, "Näidis AS", day);
        var result = await PistikSender.CheckAsync(client, checkPlan, send, "Näidis AS");
        check(result.CanSend && result.WorkCenterIds["FIBER1"] == 12 && result.MaterialPartIds[Steel] == 500 && result.UnitId == 3 && result.FilePathId == 8,
            "eelkontroll: töökeskused, materjal, ühik ja failitee leitud");
        check(result.Warnings.Count == 1 && result.Warnings[0].Contains("NURK-B") && checkPlan.Parts[1].Note.Contains("VANA1"), "eelkontroll hoiatab, kui sama kirjeldusega artikkel on juba olemas");
        check(checkPlan.Parts[0].DrawingFiles.Count == 2 && checkPlan.Parts[1].DrawingFiles.Count == 0, "eelkontroll kirjutab leitud joonised plaani");
        check(fake.Requests.All(r => r.Method == "GET" || r.Path.EndsWith("/login")), "eelkontroll ainult loeb (ühtegi POST-i peale sisselogimise)");
        check(fake.Requests.Any(r => r.Query.Contains(Uri.EscapeDataString("Description eq '" + Steel + "'"))), "materjali otsitakse kirjelduse järgi");

        materialMissing = true;
        var missing = await PistikSender.CheckAsync(client, PistikCalculator.Calculate(Example(), send, "Näidis AS", day), send, "Näidis AS");
        check(!missing.CanSend && missing.Errors.Any(e => e.Contains(Steel)), "puuduv materjal peatab saatmise");
        materialMissing = false;
        numberTaken = true;
        var taken = await PistikSender.CheckAsync(client, PistikCalculator.Calculate(Example(), send, "Näidis AS", day), send, "Näidis AS");
        check(!taken.CanSend && taken.Errors.Any(e => e.Contains("NÄID261226C00002") && e.Contains("tööjaama täht")), "Monitoris juba olemas artiklinumber peatab enne, kui midagi luuakse");
        numberTaken = false;

        fake.Requests.Clear();
        var done = await PistikSender.SendAsync(client, checkPlan, result, send, 42);
        var posts = fake.Requests.Where(r => r.Method == "POST").Select(r => r.Path[(r.Path.IndexOf("/api/v1/", StringComparison.Ordinal) + 8)..]).ToList();
        string[] firstPart =
        {
            "Sales/Quotes/Create",
            "Manufacturing/Preparations/Create", "Inventory/Parts/SetProperties", "Inventory/Parts/UpdatePartPlanningInformation",
            "Manufacturing/Preparations/AddOperationRow", "Manufacturing/OperationRows/Update",
            "Manufacturing/Preparations/AddOperationRow", "Manufacturing/OperationRows/Update",
            "Manufacturing/Preparations/AddOperationRow", "Manufacturing/OperationRows/Update",
            "Manufacturing/Preparations/AddMaterialRow", "Sales/Quotes/AddRow",
            "Inventory/Parts/AddRevision", "Common/Commands/CreateComment", "Common/Commands/AddFileToComment", "Common/Commands/AddFileToComment",
        };
        check(done.Failure == null && done.QuoteNumber == "P-2041" && done.CreatedArticles.SequenceEqual(new[] { "NÄID261226C00001", "NÄID261226C00002" }),
            "saatmine: pakkumise number ja loodud artiklid tagasi");
        check(posts.Take(firstPart.Length).SequenceEqual(firstPart), "saatmise järjekord esimesel detailil nagu endisel pistikul (pakkumine, artikkel, kaal, planeerimine, operatsioonid, materjal, pakkumise rida, joonised)");
        check(posts.Count == firstPart.Length + 3 + 8 + 2 && !posts.Skip(firstPart.Length).Contains("Inventory/Parts/AddRevision"), "teine detail: neli operatsiooni, jooniseid ei ole – revisjoni ei looda");

        JsonElement Body(string api, int nth = 0) => JsonDocument.Parse(fake.Requests.Where(r => r.Method == "POST" && r.Path.EndsWith("/api/v1/" + api)).ElementAt(nth).Body).RootElement;
        var create = Body("Manufacturing/Preparations/Create");
        check(create.GetProperty("PartNumber").GetString() == "NÄID261226C00001" && create.GetProperty("PartDescription").GetString() == "PLAAT-A"
              && create.GetProperty("PartType").GetInt32() == 1 && create.GetProperty("UnitId").GetString() == "3", "artikli loomise keha: number, kirjeldus, tüüp 1, ühiku id sõnena");
        var opRow = Body("Manufacturing/Preparations/AddOperationRow", 1);
        check(opRow.GetProperty("OwnerPartId").GetString() == "1001" && opRow.GetProperty("WorkcenterId").GetString() == "12" && opRow.GetProperty("OperationNumber").GetString() == "20",
            "operatsioonirea keha: artikli id, töökeskuse id ja number sõnedena");
        var update = Body("Manufacturing/OperationRows/Update", 1);
        check(update.GetProperty("TimeCode").GetProperty("Value").GetInt32() == 0 && update.GetProperty("TimeUnit").GetProperty("Value").GetInt32() == 1
              && update.GetProperty("SetupTime").GetProperty("Value").GetInt64() == PistikCalculator.MonitorTicks(30 / 33.92 * 29.96)
              && update.GetProperty("UnitTime").GetProperty("Value").GetInt64() == 210_000_000, "aegade keha: TimeCode 0, TimeUnit 1, ajad 100 ns ühikutes");
        var material = Body("Manufacturing/Preparations/AddMaterialRow");
        check(material.GetProperty("PartId").GetString() == "500" && material.GetProperty("ToOperation").GetString() == "10" && material.GetProperty("Quantity").GetDouble() == 1.38,
            "materjalirea keha: materjali artikkel, esimene operatsioon, kogus kg");
        var quoteRow = Body("Sales/Quotes/AddRow");
        check(quoteRow.GetProperty("QuoteId").GetString() == "900" && quoteRow.GetProperty("OrderedQuantity").GetDouble() == 28, "pakkumise rea keha: pakkumine ja kogus");
        check(Body("Sales/Quotes/Create").GetProperty("CustomerId").GetString() == "42", "pakkumine luuakse valitud kliendile");
        check(Body("Inventory/Parts/SetProperties").GetProperty("WeightPerUnit").GetProperty("Value").GetDouble() == 1.07, "artikli kaal = netokaal");
        var planning = Body("Inventory/Parts/UpdatePartPlanningInformation");
        check(planning.GetProperty("PartPlanningInformationId").GetString() == "71" && planning.GetProperty("Eoq").GetProperty("Value").GetDouble() == 28
              && planning.GetProperty("LotSizingRule").GetProperty("Value").GetInt32() == 5, "planeerimisinfo: lao 1 kirje, partii suurus = kogus, reegel 5");
        var comment = Body("Common/Commands/CreateComment");
        check(comment.GetProperty("EntityType").GetString() == "2" && comment.GetProperty("EntityCommentType").GetString() == "0", "kommentaari keha: EntityType „2”, EntityCommentType „0”");
        var file = Body("Common/Commands/AddFileToComment");
        check(file.GetProperty("FilePathId").GetString() == "8" && file.GetProperty("IsDefault").GetBoolean() && !file.GetProperty("AutomaticPrintOut").GetBoolean()
              && file.GetProperty("FileName").GetString()!.StartsWith("\\\\Näidis AS\\\\"), "joonise linkimise keha");
        check(Body("Inventory/Parts/AddRevision").GetProperty("Number").GetString() == "UUS", "revisjoni number seadetest");

        // Kõrvalandme viga (kaal): hoiatus logis, saatmine jätkub.
        weightFails = true;
        var warned = await PistikSender.SendAsync(client, checkPlan, result, send, 42);
        check(warned.Failure == null && warned.Warnings == 2 && warned.CreatedArticles.Count == 2 && warned.Log.Count(l => l.StartsWith("HOIATUS") && l.Contains("kaal")) == 2
              && warned.Log[^1].Contains("Hoiatusi: 2"), "kaalu kirjutamise viga on hoiatus: mõlemad artiklid luuakse ja logi ütleb, mis jäi tegemata");
        weightFails = false;

        // Katkemine poole pealt: tulemus ütleb, mis on juba loodud.
        failAt = true;
        fake.Requests.Clear();
        var broken = await PistikSender.SendAsync(client, checkPlan, result, send, 42);
        check(broken.Failure != null && broken.Failure.Contains("materjalirida") && broken.Failure.Contains("Material is blocked"), "katkemine: samm ja Monitori teade on tulemuses");
        check(broken.CreatedArticles.Count == 1 && broken.Log.Any(l => l.Contains("Monitoris on juba") && l.Contains("NÄID261226C00001")), "katkemine: logi ütleb, mis on Monitoris juba loodud");
        check(!fake.Requests.Any(r => r.Path.EndsWith("Sales/Quotes/AddRow")), "pärast viga edasi ei saadeta");
        failAt = false;

        // Monitor ei vasta pakkumise loomisele (vastus ilma id-ta): ei tohi väita, et midagi ei loodud.
        var silent = new FakeHandler { Respond = (req, _) =>
        {
            if (req.RequestUri!.AbsolutePath.EndsWith("/login")) { var r = FakeHandler.Text(HttpStatusCode.OK, "{}"); r.Headers.Add(MonitorErpClient.SessionHeader, "s2"); return r; }
            return FakeHandler.Text(HttpStatusCode.OK, "{}");
        } };
        using var silentClient = new MonitorErpClient(test, silent);
        var unsure = await PistikSender.SendAsync(silentClient, checkPlan, result, send, 42);
        check(unsure.Failure != null && unsure.Uncertain && unsure.QuoteId == 0 && unsure.Log.Any(l => l.Contains("VÕIB")) && unsure.Log.Any(l => l.Contains("Ei ole teada")) && !unsure.Log.Any(l => l.Contains("ei loodud midagi")),
            "vastuseta pakkumise loomine: logi ütleb, et ei ole teada, kas pakkumine loodi (mitte „ei loodud midagi”)");

        // Seadete fail.
        string json = Path.Combine(root, "pistik.json");
        Environment.SetEnvironmentVariable("CALCULAATOR_PISTIK_JSON", json);
        check(PistikSettingsStore.Read().WorkCenters.Count == 15 && PistikSettingsStore.Read().Find("KOMPL")!.StartupMin == 9, "seaded: faili puudumisel endise pistiku vaikeväärtused (15 töökeskust)");
        var edit = PistikSettingsStore.Read();
        edit.Find("FIBER1")!.CycleExchangeMin = 6;
        edit.CounterDate = "261226";
        edit.Counter = 12;
        PistikSettingsStore.Save(edit);
        var back = PistikSettingsStore.Read();
        check(back.Find("FIBER1")!.CycleExchangeMin == 6 && back.Counter == 12 && back.CounterDate == "261226", "seaded: salvestus ja lugemine (töökeskuse aeg, päeva loendur)");
        Environment.SetEnvironmentVariable("CALCULAATOR_PISTIK_JSON", null);
        Directory.Delete(root, true);
    }
}
