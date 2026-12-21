using FinestSteelCalculator.Infrastructure.Feedback;
using FinestSteelCalculator.Infrastructure.Persistence;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>
/// Jüri 28.10: kasutusandmed programmi parandamiseks (Seaded → Kasutusandmed). Kogub mällu avatud lehed ja nende aja, vajutatud nupud
/// ja menüüd (x:Name või staatiline silt), toimingute kestuse (nesting, import) ja veatüübid koos kohaga (ilma veateateta); saadab need iga 60 s
/// ja programmi sulgemisel (kuni ~2 s) ettevõtte serverisse (POST api/v1/usage). Saatmata sündmused jäävad faili usage_queue.json.
/// <para>Enne nõusolekut (<see cref="LocalSettings.UsageDataEnabled"/> = true) ja ilma serveriühenduseta ei koguta midagi. Ükski meetod ei
/// viska kasutajaliidesesse ega oota UI-lõimel võrku. Käivitub ainult rakenduse enda protsessis (App.OnStartup) – testides on kõik no-op.</para>
/// </summary>
public static class UsageTelemetry
{
    private static readonly object Sync = new();
    private static readonly string SessionId = Guid.NewGuid().ToString();
    private static readonly Stopwatch SessionWatch = new();
    private static UsageQueue? _queue;
    private static SharedProjectsClient? _client;
    private static Timer? _timer;
    private static bool _started, _enabled, _anonymous, _sessionStartRecorded;
    private static string _clientId = "";
    private static string _serverProblem = "";
    private static string? _currentPage;
    private static long _pageStartedMs;
    private static int _ticking;
    private static string? _lastLoggedError;

    public static readonly TimeSpan FlushInterval = TimeSpan.FromSeconds(60);
    public static readonly TimeSpan ExitFlushLimit = TimeSpan.FromSeconds(2);

    public static string QueuePath => Path.Combine(App.AppDataDir, "usage_queue.json");
    public static string OutboxPath => Path.Combine(App.AppDataDir, "suggestions_outbox.json");

    private static SuggestionOutbox? _outbox;
    /// <summary>Saatmata ettepanekud (SuggestionsWindow ja perioodiline saatmine kasutavad sama faili).</summary>
    public static SuggestionOutbox Outbox => _outbox ??= new SuggestionOutbox(OutboxPath);

    public static string AppVersion => Views.AboutWindow.Version;

    /// <summary>Viimati avatud leht (ettepaneku „leht” väli). Peetakse meeles ka ilma nõusolekuta – serverisse see siis ei lähe.</summary>
    public static string? CurrentPage { get { lock (Sync) return _currentPage; } }
    public static bool IsStarted => _started;
    /// <summary>Kogumine käib: nõusolek antud ja serveriühendus seadistatud.</summary>
    public static bool IsEnabled => _enabled;
    public static bool ServerConfigured { get; private set; }
    /// <summary>Miks serveriühendust pole (tühi = on olemas).</summary>
    public static string ServerProblem => _serverProblem;
    public static int PendingCount => _queue?.Count ?? 0;
    public static DateTimeOffset? LastSentAt => _queue?.LastSentAt;
    public static string? LastError => _queue?.LastError;
    public static string PendingJson => _queue?.SnapshotJson() ?? "[]";

    // ── Käivitus ja seaded ───────────────────────────────────────────────────

    /// <summary>App.OnStartup (ainult rakenduse protsess): järjekord, seaded, nupu- ja menüüklõpsu käsitlejad, 60 s taimer.</summary>
    public static void Start()
    {
        if (_started) return;
        _started = true;
        try
        {
            SessionWatch.Start();
            _queue = new UsageQueue(QueuePath);
            Reload();
            if (_enabled) _queue.LoadPersisted(DateTimeOffset.UtcNow);
            EventManager.RegisterClassHandler(typeof(ButtonBase), ButtonBase.ClickEvent, new RoutedEventHandler(OnClick), true);
            EventManager.RegisterClassHandler(typeof(MenuItem), MenuItem.ClickEvent, new RoutedEventHandler(OnClick), true);
            _timer = new Timer(_ => _ = TickAsync(), null, FlushInterval, FlushInterval);
        }
        catch (Exception ex) { AppLogger.LogException("Kasutusandmed", ex, "Käivitus"); }
    }

    /// <summary>Loeb uuesti local.json-i ja server.json-i (pärast nõusolekut, seadete muutust või serveri seadistust).</summary>
    public static void Reload()
    {
        try
        {
            var local = LocalSettings.Load();
            SharedProjectsClient? client = null;
            string problem = "";
            try
            {
                if (SharedServerClient.ReadConfig().Mode == "local") problem = "Serveriühendus pole seadistatud (Seaded → Server ja failid).";
                else client = SharedProjectsClient.FromUserConfig(out problem);
            }
            catch (Exception ex) { problem = "Serveri seadistust ei saanud lugeda: " + ex.Message; }
            bool wasEnabled;
            SharedProjectsClient? old;
            lock (Sync)
            {
                wasEnabled = _enabled;
                old = _client;
                _client = client;
                ServerConfigured = client != null;
                _serverProblem = client == null ? problem : "";
                _enabled = _started && local.UsageDataEnabled == true && client != null && local.UsageClientId.Length > 0;
                _anonymous = local.UsageDataAnonymous;
                _clientId = local.UsageClientId;
                if (_enabled && !wasEnabled) _pageStartedMs = SessionWatch.ElapsedMilliseconds;   // lehe aeg loetakse nõusolekust
            }
            if (_enabled && !_sessionStartRecorded)
            {
                _sessionStartRecorded = true;
                Record(UsageEvent.KindSession, "start", null, null, null);
            }
            if (local.UsageDataEnabled == false) _queue?.Clear();   // keelatud: ootel andmeid ei saadeta ega hoita
            // Vana ühendus suletakse veidi hiljem: käimasolev saatmine võib seda veel kasutada (selle viga jätab andmed ootele).
            if (old != null && !ReferenceEquals(old, client))
                _ = Task.Delay(TimeSpan.FromSeconds(45)).ContinueWith(_ => { try { old.Dispose(); } catch (Exception) { } }, TaskScheduler.Default);
        }
        catch (Exception ex) { AppLogger.LogException("Kasutusandmed", ex, "Seadete lugemine"); }
    }

    /// <summary>Nõusolek (küsimus või Seaded): salvestab local.json-i (esimesel lubamisel juhuslik arvuti tunnus) ja rakendab kohe.
    /// Tagastab salvestuse vea või null.</summary>
    public static string? SetConsent(bool? enabled, bool anonymous)
    {
        try
        {
            var local = LocalSettings.Load();
            local.UsageDataEnabled = enabled;
            local.UsageDataAnonymous = anonymous;
            if (enabled == true && !Guid.TryParse(local.UsageClientId, out _)) local.UsageClientId = Guid.NewGuid().ToString("N");
            bool saved = local.Save(out string? error);
            Reload();
            AppLogger.Log("Kasutusandmed", enabled == true ? (anonymous ? "Lubatud (anonüümselt)." : "Lubatud.") : enabled == false ? "Keelatud." : "Küsimata.");
            return saved ? null : error;
        }
        catch (Exception ex) { return ex.Message; }
    }

    // ── Sündmused ────────────────────────────────────────────────────────────

    /// <summary>Lehe vahetus (MainWindow.SetActivePage): eelmise lehe sündmus selle lehel oldud ajaga (ms).</summary>
    public static void Page(string? name)
    {
        name = UsagePrivacy.Clip(name, UsagePrivacy.PageMax);
        if (string.IsNullOrEmpty(name)) return;
        string? previous;
        long spent;
        lock (Sync)
        {
            if (string.Equals(name, _currentPage, StringComparison.Ordinal)) return;
            previous = _currentPage;
            long now = SessionWatch.ElapsedMilliseconds;
            spent = now - _pageStartedMs;
            _currentPage = name;
            _pageStartedMs = now;
        }
        if (previous != null) Record(UsageEvent.KindPage, previous, previous, spent, null);
    }

    /// <summary>Toiming (nupp, menüü või akna sees nimetatud tegevus). Nimi peab olema programmi oma tekst, mitte kasutaja andmed.</summary>
    public static void Action(string name, string? page = null) => Record(UsageEvent.KindAction, name, page ?? CurrentPage, null, null);

    /// <summary>Toimingu kestus (ms). <paramref name="detail"/> ainult üldine tulemus/arv (nt „done”, „12 faili”), mitte nimed.</summary>
    public static void Timing(string name, double milliseconds, string? detail = null)
        => Record(UsageEvent.KindTiming, name, CurrentPage, milliseconds, detail == null ? null : UsagePrivacy.StripDetail(detail, 60));

    /// <summary>Viga: erindi tüüp ja programmi antud koht (<paramref name="context"/>: „nesting”, „dispatcher”, „import” …). Erindi teadet ei
    /// saadeta – selles võib olla faili-, kliendi- või detailinimesid (<see cref="UsagePrivacy.ErrorParts"/>).</summary>
    public static void Error(Exception exception, string context)
    {
        if (!_enabled) return;
        try
        {
            var (name, detail) = UsagePrivacy.ErrorParts(exception, context);
            Record(UsageEvent.KindError, name, CurrentPage, null, detail.Length > 0 ? detail : null);
        }
        catch (Exception ex) { AppLogger.LogException("Kasutusandmed", ex, "Vea salvestus"); }
    }

    private static void Record(string kind, string name, string? page, double? value, string? detail)
    {
        if (!_enabled || _queue == null) return;
        name = UsagePrivacy.Clip(name, UsagePrivacy.NameMax) ?? "";
        if (name.Length == 0) return;
        bool anonymous;
        lock (Sync) anonymous = _anonymous;
        _queue.Add(new UsageEvent
        {
            Id = UsageEvent.NewId(),
            Anonymous = anonymous,   // valik salvestamise hetkel: hiljem muudetud valik ei nimeta juba kogutud sündmusi ümber
            At = UsageEvent.FormatTime(DateTimeOffset.UtcNow),
            Session = SessionId,
            Kind = kind,
            Name = name,
            Page = string.IsNullOrWhiteSpace(page) ? null : UsagePrivacy.Clip(page, UsagePrivacy.PageMax),
            Value = value is double v && double.IsFinite(v) ? Math.Round(v, 1) : null,
            Detail = string.IsNullOrWhiteSpace(detail) ? null : UsagePrivacy.Clip(detail, UsagePrivacy.DetailMax),
        });
    }

    /// <summary>Iga nupu (ka märkeruut, lüliti) ja menüükirje klõps: nimi <see cref="DescribeControl"/> järgi, muidu jäetakse vahele.</summary>
    private static void OnClick(object sender, RoutedEventArgs e)
    {
        if (!_enabled || !ReferenceEquals(sender, e.OriginalSource)) return;   // ülemmenüü / ümbritsev nupp ei loe sama klõpsu uuesti
        try
        {
            if (sender is FrameworkElement element && DescribeControl(element) is { } name) Action(name);
        }
        catch (Exception ex) { AppLogger.LogException("Kasutusandmed", ex, "Klõpsu salvestus"); }
    }

    /// <summary>Elemendi nimi kasutusandmetes: x:Name või tõlkesõnastikus olev staatiline silt; malli sisemus (kerimisriba, rippmenüü nupp,
    /// andmemalli nupp) ja tekstiväljad ei anna kunagi nime.</summary>
    internal static string? DescribeControl(FrameworkElement element)
    {
        if (element.TemplatedParent != null) return null;
        bool textInput = element is TextBoxBase or PasswordBox || element is ComboBox { IsEditable: true };
        string? label = element switch
        {
            MenuItem menu => menu.Header as string,
            HeaderedContentControl headered => headered.Header as string ?? headered.Content as string,
            ContentControl content => content.Content as string ?? (content.Content as TextBlock)?.Text,
            _ => null,
        };
        return UsagePrivacy.ControlName(element.Name, label, textInput, UiLanguage.StaticLabelKey);
    }

    // ── Saatmine ─────────────────────────────────────────────────────────────

    private static async Task TickAsync()
    {
        if (Interlocked.Exchange(ref _ticking, 1) == 1) return;
        try { await FlushAsync(CancellationToken.None, includeSuggestions: true); }
        catch (Exception ex) { AppLogger.LogException("Kasutusandmed", ex, "Perioodiline saatmine"); }
        finally { Interlocked.Exchange(ref _ticking, 0); }
    }

    /// <summary>Saadab saatmata ettepanekud (<paramref name="includeSuggestions"/>) ja kasutusandmed. Kutsu taustalõimel (Task.Run);
    /// null = midagi ei saadetud (server seadistamata või kogumine väljas). <paramref name="waitForRunning"/>: kui teine saatmine käib, oota
    /// seni (muidu tulemus Busy). Ei viska.</summary>
    public static async Task<UsageFlushResult?> FlushAsync(CancellationToken ct, bool includeSuggestions = true, TimeSpan? waitForRunning = null)
    {
        SharedProjectsClient? client;
        lock (Sync) client = _client;
        if (client == null) return null;
        if (includeSuggestions && _started)
        {
            try
            {
                if (Outbox.Load().Count > 0)
                {
                    var sent = await Outbox.SendPendingAsync(client, ct);
                    if (sent.Sent > 0 || sent.Dropped.Count > 0)
                        AppLogger.Log("Ettepanekud", $"Saatmata ettepanekud saadetud: {sent.Sent}, ootel {sent.Remaining}"
                            + (sent.Dropped.Count > 0 ? "; server ei võtnud vastu: " + string.Join("; ", sent.Dropped) : ""));
                }
            }
            catch (Exception ex) { AppLogger.LogException("Ettepanekud", ex, "Saatmata ettepanekute saatmine"); }
        }
        var queue = _queue;
        if (!_enabled || queue == null) return null;
        string clientId, version = AppVersion;
        lock (Sync) clientId = _clientId;
        // Anonüümsus tuleb sündmustest (salvestamise hetke valik), mitte praegusest seadest; pakis on ainult sama valikuga sündmused.
        var result = await queue.FlushAsync((batch, anonymous, token) => client.PostUsageAsync(clientId, version, anonymous, batch, token), ct,
            waitForRunning: waitForRunning);
        if (result.Busy) return result;
        if (result.Error != null && result.Error != _lastLoggedError) AppLogger.Log("Kasutusandmed", $"Saatmine ebaõnnestus ({result.Remaining} ootel): {result.Error}");
        _lastLoggedError = result.Error;
        if (result.Rejected > 0) AppLogger.Log("Kasutusandmed", $"Server jättis vahele {result.Rejected} vigast sündmust.");
        if (result.Dropped > 0) AppLogger.Log("Kasutusandmed", $"Server lükkas püsivalt tagasi ja ära visati {result.Dropped} sündmust: {queue.LastError}");
        return result;
    }

    /// <summary>Kustutab ootel kasutusandmed (mälust ja failist).</summary>
    public static void ClearPending() => _queue?.Clear();

    /// <summary>App.OnExit: lehe aeg ja seansi lõpp, saatmine kuni ~2 s (taustalõimel), ülejäänu faili.</summary>
    public static void Stop()
    {
        if (!_started) return;
        try
        {
            _timer?.Dispose();
            _timer = null;
            if (!_enabled || _queue == null) return;
            string? page;
            long spent;
            lock (Sync) { page = _currentPage; spent = SessionWatch.ElapsedMilliseconds - _pageStartedMs; }
            if (page != null) Record(UsageEvent.KindPage, page, page, spent, null);
            Record(UsageEvent.KindSession, "end", null, SessionWatch.ElapsedMilliseconds, null);
            // Tokenit ei vabastata: aegunud saatmine võib taustal veel lõpetada (protsess sulgub niikuinii).
            var cts = new CancellationTokenSource(ExitFlushLimit);
            var flush = Task.Run(() => FlushAsync(cts.Token, includeSuggestions: false));
            try { flush.Wait(ExitFlushLimit + TimeSpan.FromMilliseconds(300)); }
            catch (AggregateException) { }
            _queue.Persist();
        }
        catch (Exception ex) { AppLogger.LogException("Kasutusandmed", ex, "Sulgemine"); }
    }
}
