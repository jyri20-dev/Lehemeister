using FinestSteelCalculator.App.Wpf.Common;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace FinestSteelCalculator.App.Wpf.Views.Settings;

/// <summary>
/// Seadete vahekaart „Jõudlus” (2.7.17): nesting-mootori mälupiir, tuumad ja prioriteet, akna joonistamise režiim, nestingu
/// vahetulemuste ümberjoonistus ja logi – settings.json võtmed <c>perf_*</c>.
/// <list type="bullet">
/// <item>Väljad täidab <see cref="ShowSettings"/> (vahemikku surutud väärtustega) ja loeb <see cref="TryReadSettings"/>; muutus tõstab
///   <see cref="SettingsFieldChanged"/> ja SettingsPage salvestab automaatselt (1,5 s, kontroll enne) nagu teistel vahekaartidel.</item>
/// <item>Read „Praegu lubatud: …” ja „Mootor kasutab kuni N tuuma” arvutab <see cref="PerformanceSettings"/> ekraanil olevatest
///   väärtustest ja arvuti andmetest (<see cref="SystemInfoSource"/>) – muutuvad kohe, enne salvestust.</item>
/// <item>Graafikakaart ei kiirenda nestingut ega lõikeaja arvutust (mootor on protsessoriprogramm): see on lehel kirjas ja
///   renderdusrežiimi muudatus rakendub järgmisel käivitusel (<see cref="PerformanceApplier.ApplyRenderMode"/>).</item>
/// <item>Režiimi juurde kuuluv arvuväli (protsent, MB, reserv, tuumade arv) kontrollitakse ainult siis, kui tema režiim on valitud.
///   Valimata režiimi väli on hall: vigane sisu selles ei takista lehe salvestust (halli välja ei saa parandada) – režiimi vahetusel
///   pannakse väljale tagasi viimane kehtiv väärtus ja punane märge kustub.</item>
/// </list>
/// Konstruktor ei loe faile ega arvuti andmeid (Ui.Smoke); andmed tulevad <see cref="ShowSettings"/>-iga.
/// </summary>
public partial class PerformanceTab : UserControl
{
    /// <summary>Vahekaardi päis SettingsPage TabControl-is.</summary>
    public const string TabHeader = "Jõudlus";

    private AppSettings? _settings;
    /// <summary>&gt; 0 = väljade täitmine käib: muutuse sündmusi (automaatsalvestus) ei tõsteta.</summary>
    private int _loading;
    private SystemInfo _info = new(0, 0, 0, Array.Empty<string>(), 0, string.Empty);
    private bool _gpuRequested;
    /// <summary>Iga arvuvälja viimane kehtiv tekst (täitmisel ja igal kehtival lugemisel): halliks muutuv vigane väli saab selle tagasi.</summary>
    private readonly Dictionary<TextBox, string> _lastValid = new();

    /// <summary>Täisarvuvälja nimi teates, vahemik ja ühik.</summary>
    private readonly record struct IntField(string Label, int Min, int Max, string Unit)
    {
        public string[] Units => Unit.Length == 0 ? Array.Empty<string>() : new[] { Unit };
    }

    private static readonly IntField MemPctField = new("Mälu protsent", PerformanceSettings.MemoryPctMin, PerformanceSettings.MemoryPctMax, "%");
    private static readonly IntField MemMbField = new("Mälu maht", PerformanceSettings.MemoryMbMin, PerformanceSettings.MemoryMbMax, "MB");
    private static readonly IntField CpuReserveField = new("Arvutile jäetavate tuumade arv", PerformanceSettings.CpuReserveMin, PerformanceSettings.CpuReserveMax, "");
    private static readonly IntField CpuCountField = new("Loogiliste tuumade arv", PerformanceSettings.CpuCountMin, PerformanceSettings.CpuCountMax, "");
    private static readonly IntField RedrawField = new("Ümberjoonistuste vahe", PerformanceSettings.RedrawMsMin, PerformanceSettings.RedrawMsMax, "ms");
    private static readonly IntField KeepField = new("Alles hoitavate kaustade arv", PerformanceSettings.FailedRunsMin, PerformanceSettings.FailedRunsMax, "");

    /// <summary>Arvuti andmete allikas (vaikimisi <see cref="SystemInfoProvider.Read"/>; testid ja renderdusharness annavad kindlad arvud).</summary>
    public Func<SystemInfo> SystemInfoSource { get; set; } = () => SystemInfoProvider.Read();

    /// <summary>Graafikakaartide nimed taustal, kui <see cref="SystemInfoSource"/> neid veel ei andnud (WMI kuni 1 s); null = ei küsita.</summary>
    public Func<Task<IReadOnlyList<string>>>? GpuNamesSource { get; set; } = SystemInfoProvider.GpuNamesAsync;

    /// <summary>settings.json väli muutus – SettingsPage käivitab automaatsalvestuse.</summary>
    public event EventHandler? SettingsFieldChanged;

    /// <summary>Viimati loetud arvuti andmed (testid).</summary>
    public SystemInfo CurrentInfo => _info;

    public PerformanceTab()
    {
        InitializeComponent();
        // Raadionuppude rühmad on selle vahekaardi omad: sama GroupName-iga nupud teises PerformanceTab-is (teine Seadete lehe
        // eksemplar samas aknas) ei tohi siinset valikut maha võtta.
        string scope = Guid.NewGuid().ToString("N");
        foreach (var radio in new[] { RbMemAuto, RbMemPercent, RbMemMb, RbCpuAuto, RbCpuCount })
            radio.GroupName += "_" + scope;
        // Vahekaardi avamisel loetakse arvuti andmed uuesti (vaba mälu muutub töö käigus) ja koodi kirjutatud read tehakse
        // uuesti praeguses keeles (keelt muudetakse teisel vahekaardil). Väljade väärtusi see ei puuduta ega tõsta muutuse sündmust.
        IsVisibleChanged += (_, e) =>
        {
            if (e.NewValue is true && _settings != null) RefreshSystemInfo();
        };
    }

    private string Lang => _settings?.Language ?? SharedState.Settings?.Language ?? "et";
    private bool English => string.Equals(Lang, "en", StringComparison.OrdinalIgnoreCase);
    private string T(string text) => UiLanguage.Translate(text, Lang);

    // ── Väljade täitmine ─────────────────────────────────────────────────────

    /// <summary>Täidab väljad seadetest (vahemikust väljas väärtus näidatakse lähima lubatuna – see on ka see, mida arvutus
    /// kasutab), loeb arvuti andmed ja arvutab selgitavad read.</summary>
    public void ShowSettings(AppSettings s)
    {
        ArgumentNullException.ThrowIfNull(s);
        _settings = s;
        _loading++;
        try
        {
            TxtAppMemoryGb.Text=Field(Math.Clamp(s.PerfAppMemoryLimitGb,0,256));
            string memory = PerformanceSettings.NestMemoryMode(s);
            RbMemAuto.IsChecked = memory == PerformanceSettings.MemoryAuto;
            RbMemPercent.IsChecked = memory == PerformanceSettings.MemoryPercent;
            RbMemMb.IsChecked = memory == PerformanceSettings.MemoryMb;
            TxtMemPct.Text = Field(PerformanceSettings.NestMemoryPct(s));
            TxtMemMb.Text = Field(PerformanceSettings.NestMemoryMb(s));

            string cpu = PerformanceSettings.NestCpuMode(s);
            RbCpuAuto.IsChecked = cpu == PerformanceSettings.CpuAuto;
            RbCpuCount.IsChecked = cpu == PerformanceSettings.CpuCount;
            TxtCpuReserve.Text = Field(PerformanceSettings.NestCpuReserve(s));
            TxtCpuCount.Text = Field(Math.Clamp(s.PerfNestCpuCount, PerformanceSettings.CpuCountMin, PerformanceSettings.CpuCountMax));
            SelectByTag(CbPriority, PerformanceSettings.NestPriority(s));

            SelectByTag(CbRenderMode, PerformanceSettings.RenderMode(s));
            TxtRedrawMs.Text = Field(PerformanceSettings.RedrawMinIntervalMs(s));
            TxtHeartbeat.Text = Field(PerformanceSettings.LogHeartbeatSeconds(s));
            TxtFailedRuns.Text = Field(PerformanceSettings.FailedRunsKeep(s));

            foreach (var box in NumberBoxes)
            {
                InputFeedback.Clear(box);
                _lastValid[box] = box.Text;          // täidetud väärtused on vahemikku surutud, seega kehtivad
            }
            TxtPerfStatus.Text = string.Empty;
            EnableByMode();
        }
        finally { _loading--; }
        RefreshSystemInfo();
    }

    private TextBox[] NumberBoxes => new[] { TxtAppMemoryGb, TxtMemPct, TxtMemMb, TxtCpuReserve, TxtCpuCount, TxtRedrawMs, TxtHeartbeat, TxtFailedRuns };

    private static string Field(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static void SelectByTag(ComboBox combo, string tag)
    {
        foreach (var item in combo.Items.OfType<ComboBoxItem>())
            if (string.Equals(item.Tag as string, tag, StringComparison.Ordinal))
            {
                combo.SelectedItem = item;
                return;
            }
        combo.SelectedIndex = 0;
    }

    private static string TagOf(ComboBox combo, string fallback) => (combo.SelectedItem as ComboBoxItem)?.Tag as string ?? fallback;

    // Režiimi juurde kuuluv väli on kasutusel (lubatud ja kontrollitav) ainult siis, kui tema režiim on valitud.
    private bool MemPctActive => RbMemPercent.IsChecked == true;
    private bool MemMbActive => RbMemMb.IsChecked == true;
    private bool CpuCountActive => RbCpuCount.IsChecked == true;
    private bool CpuReserveActive => !CpuCountActive;

    /// <summary>Režiimi juurde mittekuuluv arvuväli on hall (kehtiv väärtus jääb alles ja salvestub, et režiimi vahetus seda ei kaotaks).</summary>
    private void EnableByMode()
    {
        SetActive(TxtMemPct, MemPctField, MemPctActive);
        SetActive(TxtMemMb, MemMbField, MemMbActive);
        SetActive(TxtCpuReserve, CpuReserveField, CpuReserveActive);
        SetActive(TxtCpuCount, CpuCountField, CpuCountActive);
    }

    /// <summary>Lubab või keelab režiimi välja. Halliks muutuv väli ei tohi jääda vigase sisuga: kasutaja ei saa halli välja parandada
    /// ja punane väli valimata režiimi all eksitab. Vigase sisu asemele pannakse viimane kehtiv väärtus ja märge kustub
    /// (muutuse sündmust see ei tõsta).</summary>
    private void SetActive(TextBox box, IntField field, bool active)
    {
        box.IsEnabled = active;
        if (active) return;
        if (!MachineTimeFields.TryParseIntInRange(box.Text, field.Min, field.Max, out _, field.Units)
            && _lastValid.TryGetValue(box, out string? valid) && box.Text != valid)
        {
            _loading++;
            try { box.Text = valid; }
            finally { _loading--; }
        }
        InputFeedback.Clear(box);
    }

    // ── Väljade lugemine ─────────────────────────────────────────────────────

    /// <summary>Loeb väljad <paramref name="s"/>-i; vigane väli märgitakse punaseks (<see cref="InputFeedback"/>) ja tulemus on
    /// false – SettingsPage ei salvesta. Enne <see cref="ShowSettings"/> kutset (väljad täitmata) ei muuda midagi ja tagastab true.</summary>
    public bool TryReadSettings(AppSettings s)
    {
        ArgumentNullException.ThrowIfNull(s);
        if (_settings == null) return true;
        return Read(s, mark: true);
    }

    private bool Read(AppSettings s, bool mark)
    {
        // „has…” = väljal on kehtiv väärtus (kirjutatakse seadetesse); „ok…” = väli ei takista salvestust. Valimata režiimi väljal
        // on need erinevad: vigane sisu ei takista (ok), kuid seadetesse ei lähe (has = false → salvestatud väärtus jääb).
        bool okApp=Whole(TxtAppMemoryGb,new IntField("Programmi koondmälupiir",0,256,"GB"),true,mark,out int appGb,out _);
        bool okPct = Whole(TxtMemPct, MemPctField, MemPctActive, mark, out int pct, out bool hasPct);
        bool okMb = Whole(TxtMemMb, MemMbField, MemMbActive, mark, out int mb, out bool hasMb);
        bool okReserve = Whole(TxtCpuReserve, CpuReserveField, CpuReserveActive, mark, out int reserve, out bool hasReserve);
        bool okCount = Whole(TxtCpuCount, CpuCountField, CpuCountActive, mark, out int count, out bool hasCount);
        bool okRedraw = Whole(TxtRedrawMs, RedrawField, true, mark, out int redraw, out _);
        bool okHeartbeat = Heartbeat(mark, out int heartbeat);
        bool okKeep = Whole(TxtFailedRuns, KeepField, true, mark, out int keep, out _);

        // Selgitavate ridade jaoks (mark = false) võetakse iga kehtiv väli eraldi; salvestamisel (mark = true) kõik või mitte midagi.
        bool ok = okApp & okPct & okMb & okReserve & okCount & okRedraw & okHeartbeat & okKeep;
        if (mark && !ok) return false;

        if(okApp)s.PerfAppMemoryLimitGb=appGb;
        s.PerfNestMemoryMode = MemPctActive ? PerformanceSettings.MemoryPercent
            : MemMbActive ? PerformanceSettings.MemoryMb : PerformanceSettings.MemoryAuto;
        if (hasPct) s.PerfNestMemoryPct = pct;
        if (hasMb) s.PerfNestMemoryMb = mb;
        s.PerfNestCpuMode = CpuCountActive ? PerformanceSettings.CpuCount : PerformanceSettings.CpuAuto;
        if (hasReserve) s.PerfNestCpuReserve = reserve;
        if (hasCount) s.PerfNestCpuCount = count;
        s.PerfNestPriority = TagOf(CbPriority, PerformanceSettings.PriorityBelowNormal);
        s.PerfRenderMode = TagOf(CbRenderMode, PerformanceSettings.RenderAuto);
        if (okRedraw) s.PerfRedrawMinIntervalMs = redraw;
        if (okHeartbeat) s.PerfLogHeartbeatS = heartbeat;
        if (okKeep) s.PerfFailedRunsKeep = keep;
        return ok;
    }

    /// <summary>Täisarvuväli vahemikus. <paramref name="active"/> = false (valimata režiimi hall väli): tulemus on alati true, välja ei
    /// märgita ja vigase sisu korral on <paramref name="has"/> false. Kasutusel väli: vigane → false (ja <paramref name="mark"/> = true
    /// korral punane märge teatega).</summary>
    private bool Whole(TextBox box, IntField field, bool active, bool mark, out int value, out bool has)
    {
        if (!active)
        {
            has = MachineTimeFields.TryParseIntInRange(box.Text, field.Min, field.Max, out value, field.Units);
            if (mark) InputFeedback.Clear(box);
        }
        else
            has = mark ? MachineTimeFields.IntRange(box, field.Label, field.Min, field.Max, field.Unit, out value)
                       : MachineTimeFields.TryParseIntInRange(box.Text, field.Min, field.Max, out value, field.Units);
        if (has) _lastValid[box] = box.Text;
        return has || !active;
    }

    private bool Heartbeat(bool mark, out int value)
    {
        static bool Accept(int n) => n == PerformanceSettings.HeartbeatOff || (n >= PerformanceSettings.HeartbeatMin && n <= PerformanceSettings.HeartbeatMax);
        bool ok = mark
            ? InputFeedback.Integer(TxtHeartbeat, out value,
                $"Elumärgi vahe peab olema 0 (väljas) või täisarv {PerformanceSettings.HeartbeatMin}…{PerformanceSettings.HeartbeatMax} s.", Accept, "s")
            : Core.Common.NumberInput.TryParseInt(TxtHeartbeat.Text, out value, "s") && Accept(value);
        if (ok) _lastValid[TxtHeartbeat] = TxtHeartbeat.Text;
        return ok;
    }

    /// <summary>Ekraanil olevad väärtused seadetena (kehtivad väljad ekraanilt, vigased viimati laetud seadetest) – selgitavate ridade jaoks.</summary>
    private AppSettings Current()
    {
        var current = new AppSettings { Language = Lang };
        if (_settings is { } s)
        {
            current.PerfAppMemoryLimitGb=s.PerfAppMemoryLimitGb;
            current.PerfNestMemoryPct = s.PerfNestMemoryPct; current.PerfNestMemoryMb = s.PerfNestMemoryMb;
            current.PerfNestCpuCount = s.PerfNestCpuCount; current.PerfNestCpuReserve = s.PerfNestCpuReserve;
            current.PerfRedrawMinIntervalMs = s.PerfRedrawMinIntervalMs; current.PerfLogHeartbeatS = s.PerfLogHeartbeatS;
            current.PerfFailedRunsKeep = s.PerfFailedRunsKeep;
        }
        Read(current, mark: false);
        return current;
    }

    // ── Arvuti andmed ja selgitavad read ─────────────────────────────────────

    /// <summary>Loeb arvuti andmed uuesti (<see cref="SystemInfoSource"/>) ja uuendab ploki „Arvuti” ning selgitavad read.
    /// Graafikakaartide nimed küsitakse taustal üks kord, kui allikas neid kohe ei andnud.</summary>
    public void RefreshSystemInfo()
    {
        SystemInfo info;
        try { info = SystemInfoSource(); }
        catch (Exception ex)
        {
            AppLogger.LogException("Seaded", ex, "Arvuti andmete lugemine (Jõudlus)");
            info = new SystemInfo(0, 0, Environment.ProcessorCount, Array.Empty<string>(), 0, string.Empty);
        }
        if (info.GpuNames.Count == 0 && _info.GpuNames.Count > 0) info = info with { GpuNames = _info.GpuNames };
        _info = info;
        ShowSystemInfo();
        UpdateLive();
        if (_info.GpuNames.Count == 0 && !_gpuRequested && GpuNamesSource is { } source)
        {
            _gpuRequested = true;
            _ = LoadGpuNamesAsync(source);
        }
    }

    private async Task LoadGpuNamesAsync(Func<Task<IReadOnlyList<string>>> source)
    {
        try
        {
            var names = await source();
            if (names.Count > 0) _info = _info with { GpuNames = names };
            ShowSystemInfo();          // tühi tulemus: „loen…” asemele „ei õnnestunud lugeda”
        }
        catch (Exception ex) { AppLogger.LogException("Seaded", ex, "Graafikakaardi nime lugemine (Jõudlus)"); }
    }

    private void ShowSystemInfo()
    {
        string lang = Lang;
        bool en = English;
        TxtSysMemory.Text = _info.PhysicalMemoryBytes <= 0
            ? (en ? "could not be read" : "ei õnnestunud lugeda")
            : en ? $"{PerformanceSettings.FormatBytes(_info.PhysicalMemoryBytes, lang)} in total, {PerformanceSettings.FormatBytes(_info.FreeMemoryBytes, lang)} free"
                 : $"{PerformanceSettings.FormatBytes(_info.PhysicalMemoryBytes, lang)} kokku, {PerformanceSettings.FormatBytes(_info.FreeMemoryBytes, lang)} vaba";
        TxtSysCores.Text = _info.LogicalCores > 0 ? _info.LogicalCores.ToString(CultureInfo.InvariantCulture) : "–";
        TxtSysGpu.Text = _info.GpuNames.Count > 0
            ? string.Join("; ", _info.GpuNames)
            : _gpuRequested || GpuNamesSource == null ? (en ? "could not be read" : "ei õnnestunud lugeda") : (en ? "reading…" : "loen…");
        TxtSysRenderTier.Text = _info.RenderTier switch
        {
            >= 2 => en ? "2 – full hardware acceleration" : "2 – täielik riistvarakiirendus",
            1 => en ? "1 – partial hardware acceleration" : "1 – osaline riistvarakiirendus",
            _ => en ? "0 – no hardware acceleration (WPF draws in software)" : "0 – riistvarakiirendus puudub (WPF joonistab tarkvaraliselt)",
        };
        TxtSysRenderMode.Text = _info.ProcessRenderMode switch
        {
            "SoftwareOnly" => en ? "SoftwareOnly – software (processor)" : "SoftwareOnly – tarkvaraline (protsessor)",
            "Default" => en ? "Default – WPF decides (graphics card when possible)" : "Default – WPF otsustab (graafikakaart, kui võimalik)",
            { Length: > 0 } other => other,
            _ => "–",
        };
    }

    /// <summary>„Praegu lubatud: …”, „Mootor kasutab kuni N tuuma …” ja renderdusrežiimi rida ekraanil olevate väärtuste järgi.</summary>
    private void UseResources_Click(object sender,RoutedEventArgs e)
    {
        // One explicit profile; do not silently replace a user's saved limits on upgrade.
        TxtAppMemoryGb.Text="0";RbMemPercent.IsChecked=true;TxtMemPct.Text="90";
        RbCpuAuto.IsChecked=true;TxtCpuReserve.Text="0";SelectByTag(CbPriority,PerformanceSettings.PriorityNormal);
        TxtRedrawMs.Text="1000";
        OnFieldChanged(sender,e);
    }

    private void UpdateLive()
    {
        if (_settings == null) return;
        var current = Current();
        string lang = Lang;
        TxtMemNow.Text = PerformanceSettings.DescribeMemory(current, _info, lang);
        if(App.AppliedMemoryLimitBytes>0)
        {
            var (total,free,_)=PerformanceApplier.NestMemory();
            var solverLimit=PerformanceSettings.FormatBytes(PerformanceApplier.NestLimits(current).MemoryLimitBytes,lang);
            var aggregate=PerformanceSettings.FormatBytes(App.AppliedMemoryLimitBytes,lang);
            TxtMemNow.Text=English?$"Solver allowed now: {solverLimit}; application and child processes together: {aggregate}."
                :$"Praegu mootorile lubatud: {solverLimit}; programm ja arvutusabiprotsessid kokku: {aggregate}.";
        }
        TxtCpuNow.Text = PerformanceSettings.DescribeCpu(current, _info, lang);
        string chosen = PerformanceSettings.RenderMode(current);
        string running = _info.ProcessRenderMode == "SoftwareOnly" ? PerformanceSettings.RenderSoftware : PerformanceSettings.RenderAuto;
        bool sameNow = (chosen == PerformanceSettings.RenderSoftware) == (running == PerformanceSettings.RenderSoftware);
        TxtRenderNow.Text = PerformanceSettings.DescribeRender(current, _info, lang)
            + (sameNow ? (English ? " – in effect now." : " – kehtib praegu.")
                       : (English ? " – takes effect at the next start (now: " : " – rakendub järgmisel käivitusel (praegu: ")
                         + (running == PerformanceSettings.RenderSoftware ? (English ? "software" : "tarkvaraline") : (English ? "WPF decides" : "WPF otsustab")) + ").");
    }

    // ── Sündmused ────────────────────────────────────────────────────────────

    private void OnFieldChanged(object sender, RoutedEventArgs e)
    {
        if (_loading > 0 || _settings == null) return;
        EnableByMode();
        // Vigane väli punaseks kohe (mitte alles 1,5 s pärast salvestusel); selgitavad read kehtivatest väljadest.
        bool ok = Read(new AppSettings(), mark: true);
        TxtPerfStatus.Text = ok ? string.Empty : T("Paranda punasega märgitud väljad – muudatusi ei salvestata enne.");
        UpdateLive();
        SettingsFieldChanged?.Invoke(this, EventArgs.Empty);
    }

    private void BtnRefreshSystemInfo_Click(object sender, RoutedEventArgs e) => RefreshSystemInfo();

    private void BtnRestoreDefaults_Click(object sender, RoutedEventArgs e) => RestoreDefaults();

    /// <summary>„Taasta vaikeväärtused”: ainult selle vahekaardi 11 seadet koodi vaikeväärtustele; salvestub automaatselt
    /// (dialoogi ei küsita – väärtusi saab kohe tagasi muuta).</summary>
    public void RestoreDefaults()
    {
        if (_settings == null) return;
        var defaults = new AppSettings { Language = Lang };
        var keep = _settings;
        // Väljad vaikeväärtustega, _settings jääb samaks objektiks (SettingsPage loeb väljad sellesse salvestamisel).
        ShowSettings(defaults);
        _settings = keep;
        TxtPerfStatus.Text = T("Vaikeväärtused taastatud – salvestatakse automaatselt.");
        UpdateLive();
        SettingsFieldChanged?.Invoke(this, EventArgs.Empty);
    }
}
