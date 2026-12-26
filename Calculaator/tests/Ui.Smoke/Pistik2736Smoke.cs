using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Windows.Threading;
using FinestSteelCalculator.App.Wpf.Views;
using FinestSteelCalculator.Infrastructure.Integrations;

/// <summary>
/// 2.7.36 Pistik (Jüri 26.12.2026: „lisa need või selle funksioon ka kohe sinna calculaatorisse, oleks eraldi see pistik"): aken „Pistik"
/// võltsserveriga – testkeskkonna silt, kliendi valik, eelkontroll, read ja saatmine; päris ettevõttes küsitakse enne saatmist üle.
/// Päris Monitori ei kasutata. Ainult väljamõeldud andmed.
/// </summary>
sealed class Pistik2736Smoke : ISmokeSection
{
    public string Title => "Pistik 2736: the window checks, shows where it sends and creates parts with operations in Monitor";

    sealed class Fake : HttpMessageHandler
    {
        public List<(string Method, string Api)> Seen { get; } = new();
        long next = 2000;
        public string? FailApi { get; set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string path = request.RequestUri!.AbsolutePath, query = Uri.UnescapeDataString(request.RequestUri.Query);
            HttpResponseMessage Json(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            if (path.EndsWith("/login"))
            {
                var r = Json("{}");
                r.Headers.Add(MonitorErpClient.SessionHeader, "s");
                return Task.FromResult(r);
            }
            string api = path[(path.IndexOf("/api/v1/", StringComparison.Ordinal) + 8)..];
            Seen.Add((request.Method.Method, api));
            if (request.Method == HttpMethod.Get)
                return Task.FromResult(Json(api switch
                {
                    "Sales/Customers" => "[{\"Id\":\"42\",\"Code\":\"K1\",\"Name\":\"Näidis AS\"}]",
                    "Manufacturing/WorkCenters" => "[{\"Id\":\"12\",\"Number\":\"X\"}]",
                    "Inventory/Parts" when query.Contains("PartPlanningInformations") => "[{\"Id\":\"1\",\"PartPlanningInformations\":[{\"Id\":\"71\",\"WarehouseId\":\"1\"}]}]",
                    "Inventory/Parts" => query.Contains("'2,0 DC01'") ? "[{\"Id\":\"500\",\"PartNumber\":\"M\",\"Description\":\"2,0 DC01\"}]" : "[]",
                    "Common/Units" => "[{\"Id\":\"3\",\"Code\":\"Tk\"}]",
                    _ when api.StartsWith("Sales/Quotes/") => "{\"Id\":\"900\",\"OrderNumber\":\"P-77\"}",
                    _ => "[]",
                }));
            if (api == "Common/Commands/GetMonitorConfiguration")
                return Task.FromResult(Json("{\"Databases\":[{\"Number\":\"001_1\",\"Companies\":[{\"Identifier\":1,\"Name\":\"Test company\"}]},{\"Number\":\"001\",\"Companies\":[{\"Identifier\":1,\"Name\":\"Päris\"}]}]}"));
            if (api == FailApi) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = new StringContent("\"Row refused\"", Encoding.UTF8, "application/json") });
            long id = api == "Sales/Quotes/Create" ? 900 : ++next;
            return Task.FromResult(Json("{\"EntityId\":\"" + id + "\",\"RootEntityId\":\"" + id + "\"}"));
        }
    }

    static void Pump(Task task)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (!task.IsCompleted)
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);
            if (!task.IsCompleted) Thread.Sleep(5);
            if (sw.Elapsed.TotalSeconds > 60) throw new TimeoutException("Pistik: async work did not complete in 60 s");
        }
        task.GetAwaiter().GetResult();
    }

    static PistikInput Input()
    {
        var input = new PistikInput();
        input.Groups.Add(new PistikGroup("FIBER1", "2,0 DC01", 25, 2));
        foreach (var (name, kg, qty) in new[] { ("KAAS-1", 2.0, 10.0), ("KAAS-2", 1.0, 20.0) })
        {
            input.Rows.Add(new PistikRow(name, 10, "JOONEST", 0, "2,0 DC01", kg, qty));
            input.Rows.Add(new PistikRow(name, 20, "FIBER1", 0.5, "2,0 DC01", kg, qty));
            input.Rows.Add(new PistikRow(name, 30, "KOMPL", 0, "2,0 DC01", kg, qty));
        }
        return input;
    }

    public void Run(SmokeContext ctx)
    {
        var check = ctx.Check;
        string dir = Path.Combine(Path.GetTempPath(), $"fscc-pistik-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        string? oldJson = Environment.GetEnvironmentVariable("CALCULAATOR_PISTIK_JSON");
        Environment.SetEnvironmentVariable("CALCULAATOR_PISTIK_JSON", Path.Combine(dir, "pistik.json"));
        // Päris programmis on akna lõimel dispetšeri kontekst (await jätkub samal lõimel); testi põhilõimel tuleb see ise seada.
        var oldContext = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        try
        {
            var monitor = new MonitorErpSettings { Host = "erp.example", Port = 8001, Language = "et", CompanyNumber = "001_1.1", Username = "API", Password = "x" };
            var fake = new Fake();
            var view = new PistikDialog(null, monitor, new PistikSettings { Workstation = "C" }, Input(), "Näidis AS", fake) { Today = () => new DateTime(2026, 12, 26) };
            try
            {
                ctx.Exercise((System.Windows.FrameworkElement)view.Window.Content);
                check(view.Banner.Text.StartsWith("TESTKESKKOND") && view.Banner.Text.Contains("001_1.1") && !view.BtnSend.IsEnabled,
                    $"before anything is read the window says it is the test environment and Send is off ({view.Banner.Text})");
                Pump(view.LoadAsync());
                check(view.Banner.Text.Contains("Test company"), $"the company name read from Monitor is in the banner ({view.Banner.Text})");
                check(view.Customers.SelectedItem is MonitorCustomer { Id: 42 }, "the customer found by the job's client name is selected");
                var rows = view.Grid.ItemsSource.Cast<PistikDialog.Row>().ToList();
                check(rows.Count == 2 && rows[0].Article == "NÄID261226C00001" && rows[1].Article == "NÄID261226C00002", $"two rows with part numbers ({string.Join(", ", rows.Select(r => r.Article))})");
                // praak 25 %: 2,00 kg → 2,67 kg; masina seadistus 15 + (2 − 1) × 5 = 20 min, kaalu järgi 10 ja 10.
                check(rows[0].MaterialKg == 2.67.ToString("0.00") && rows[0].Operations.Contains("20 FIBER1 " + 10.0.ToString("0.0#") + " + " + 0.5.ToString("0.00")),
                    $"the row shows the material quantity with scrap and the divided set-up time ({rows[0].MaterialKg}; {rows[0].Operations})");
                check(view.BtnSend.IsEnabled && view.Status.Text.Contains("Kontroll läbitud") && fake.Seen.All(s => s.Method == "GET" || s.Api == "Common/Commands/GetMonitorConfiguration"),
                    $"the check passed, Send is on and nothing was created so far ({view.Status.Text})");
                check(view.Findings.Text.Contains("Jooniste kaust on Pistiku seadetes määramata"), "the findings say that no drawings folder is set");

                Pump(view.SendAsync());
                var posts = fake.Seen.Where(s => s.Method == "POST" && s.Api != "Common/Commands/GetMonitorConfiguration").Select(s => s.Api).ToList();
                check(view.Result is { PartCount: 2 } && view.Result.Result.QuoteNumber == "P-77" && view.Status.Text.Contains("P-77") && !view.BtnSend.IsEnabled,
                    $"after sending the quote number is shown and Send is off ({view.Status.Text})");
                check(posts.Count == 1 + 2 * (1 + 1 + 1 + 3 * 2 + 1 + 1) && posts[0] == "Sales/Quotes/Create" && posts.Count(p => p == "Manufacturing/Preparations/Create") == 2,
                    $"one quote, two parts with three operations each ({posts.Count} POST requests)");
                var saved = PistikSettingsStore.Read();
                check(saved.CounterDate == "261226" && saved.Counter == 2, "the day counter of part numbers is saved, so the next job continues from 3");
                check(view.Findings.Text.Contains("Artikkel NÄID261226C00001 loodud") && view.Findings.Text.Contains("Valmis: 2 artiklit"), "the log lists what was created");
            }
            finally { view.Window.Close(); view.Dispose(); }

            // katkenud saatmine: aken jätab meelde, mis Monitori jäi; uus katse saab uue kontrolli ja uued numbrid
            var badFake = new Fake { FailApi = "Sales/Quotes/AddRow" };
            var bad = new PistikDialog(null, monitor, PistikSettingsStore.Read(), Input(), "Näidis AS", badFake) { Today = () => new DateTime(2026, 12, 26) };
            try
            {
                Pump(bad.LoadAsync());
                var before = bad.Grid.ItemsSource.Cast<PistikDialog.Row>().Select(r => r.Article).ToList();
                Pump(bad.SendAsync());
                check(bad.Result == null && bad.Failed is { QuoteId: 900 } && bad.Failed.CreatedArticles.Count == 1 && !bad.BtnSend.IsEnabled && bad.Findings.Text.Contains("Monitoris on juba"),
                    $"an interrupted send keeps what was left in Monitor and turns Send off until a new check ({bad.Status.Text})");
                badFake.FailApi = null;
                Pump(bad.CheckAsync());
                var after = bad.Grid.ItemsSource.Cast<PistikDialog.Row>().Select(r => r.Article).ToList();
                check(bad.Findings.Text.Contains("Monitoris on juba") && bad.Findings.Text.Contains("Leide ei ole") == false && bad.Failures.Count == 1,
                    "a new check keeps the log of the interrupted send in front of the findings");
                check(before.SequenceEqual(new[] { "NÄID261226C00003", "NÄID261226C00004" }) && after.SequenceEqual(new[] { "NÄID261226C00005", "NÄID261226C00006" }) && bad.BtnSend.IsEnabled,
                    $"the next job continues the day counter and a retry after a failure takes new numbers ({string.Join(", ", before)} -> {string.Join(", ", after)})");
            }
            finally { bad.Window.Close(); bad.Dispose(); }

            // tööjaama täht määramata: aken ütleb, mida teha, ja Monitorist ei kontrollita midagi
            var noLetter = new PistikDialog(null, monitor, new PistikSettings(), Input(), "Näidis AS", new Fake()) { Today = () => new DateTime(2026, 12, 26) };
            try
            {
                Pump(noLetter.LoadAsync());
                check(!noLetter.BtnSend.IsEnabled && noLetter.Findings.Text.Contains("tööjaama täht määramata"), "without a workstation letter nothing can be sent and the findings say what to set");
            }
            finally { noLetter.Window.Close(); noLetter.Dispose(); }

            // päris ettevõte: silt hoiatab ja enne saatmist küsitakse; „Ei” ei saada midagi
            var liveFake = new Fake();
            var live = new PistikDialog(null, new MonitorErpSettings { Host = "erp.example", Port = 8001, Language = "et", CompanyNumber = "001.1", Username = "API", Password = "x" },
                new PistikSettings { Workstation = "C" }, Input(), "Näidis AS", liveFake) { Today = () => new DateTime(2026, 12, 26) };
            try
            {
                string? asked = null;
                live.ConfirmLive = text => { asked = text; return false; };
                Pump(live.LoadAsync());
                check(live.Banner.Text.StartsWith("PÄRIS ETTEVÕTE") && live.Banner.Text.Contains("Päris") && live.BtnSend.IsEnabled, $"a live company is named as such ({live.Banner.Text})");
                Pump(live.SendAsync());
                check(asked != null && asked.Contains("EI OLE testkeskkond") && asked.Contains("001.1") && live.Result == null
                      && !liveFake.Seen.Any(s => s.Method == "POST" && s.Api != "Common/Commands/GetMonitorConfiguration"),
                    "in a live company Send asks first; the answer No creates nothing in Monitor");
            }
            finally { live.Window.Close(); live.Dispose(); }
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(oldContext);
            Environment.SetEnvironmentVariable("CALCULAATOR_PISTIK_JSON", oldJson);
            try { Directory.Delete(dir, true); } catch (IOException) { }
        }
    }
}
