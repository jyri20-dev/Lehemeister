using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace FinestSteelCalculator.App.Wpf.Views;

/// <summary>Akna tekstid: DXF-i vaikimisi eestikeelsed, STEP-i import annab oma. <c>Reading</c>: {0} = faili järjekorranumber,
/// {1} = faile kokku, {2} = praegune fail.</summary>
public sealed record DxfImportProgressTexts(string Title, string Header, string Cancel, string Cancelling, string Reading)
{
    /// <summary>DXF-i impordi tekstid (vaikimisi).</summary>
    public static readonly DxfImportProgressTexts Dxf = new("DXF import", "DXF-failide lugemine", "Katkesta",
        "Katkestan… (pooleli olev fail lõpetatakse esimesel võimalusel)", "Loen faili {0} / {1}: {2}");
}

/// <summary>
/// Väike edenemisaken DXF-importi ajaks: näitab, mitmendat faili loetakse, ja „Katkesta” tühistab
/// <see cref="Token"/>. Aken avaneb alles siis, kui import kestab üle poole sekundi, et kiire import ei vilguks.
/// Akna sulgemine ristist katkestab samuti.
/// </summary>
public sealed class DxfImportProgress : IDisposable
{
    private readonly CancellationTokenSource _cts = new();
    private readonly Window? _owner;
    private readonly int _total;
    private readonly DxfImportProgressTexts _texts;
    private readonly DispatcherTimer _timer;
    private Window? _window;
    private TextBlock? _text;
    private ProgressBar? _bar;
    private string _current = "";
    private int _index;
    private bool _done;

    public DxfImportProgress(Window? owner, int total, DxfImportProgressTexts? texts = null)
    {
        _texts = texts ?? DxfImportProgressTexts.Dxf;
        _owner = owner;
        _total = Math.Max(1, total);
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _timer.Tick += (_, _) => { _timer.Stop(); Open(); };
        _timer.Start();
    }

    public CancellationToken Token => _cts.Token;

    /// <summary>Faili järjekorranumber (alates 1) ja tee.</summary>
    public void Report(int index, string file)
    {
        _index = index;
        _current = Path.GetFileName(file);
        Update();
    }

    private void Open()
    {
        if (_done || _cts.IsCancellationRequested) return;
        _text = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) };
        _text.SetResourceReference(TextBlock.ForegroundProperty, "Theme.Foreground.1E293B");
        _bar = new ProgressBar { Height = 6, Minimum = 0, Maximum = _total, Margin = new Thickness(0, 0, 0, 14) };
        var cancel = new Button { Content = _texts.Cancel, Width = 100, Padding = new Thickness(8, 4, 8, 4), HorizontalAlignment = HorizontalAlignment.Right };
        cancel.Click += (_, _) =>
        {
            _cts.Cancel();
            cancel.IsEnabled = false;
            if (_text != null) _text.Text = _texts.Cancelling;
        };
        var panel = new StackPanel { Margin = new Thickness(20) };
        panel.Children.Add(new TextBlock { Text = _texts.Header, FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 8) });
        panel.Children.Add(_text);
        panel.Children.Add(_bar);
        panel.Children.Add(cancel);
        _window = new Window
        {
            Title = _texts.Title,
            Content = panel,
            Width = 420,
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            WindowStartupLocation = _owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
        };
        // Jüri 03.11: aken järgib teemat nagu teised dialoogid (enne alati hele aken koodis loodud värvidega keset tumedat programmi).
        _window.SetResourceReference(Window.BackgroundProperty, "Theme.Background.F4F6FA");
        _window.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "Theme.Named.TextBrush");
        if (_owner != null && _owner.IsLoaded) _window.Owner = _owner;
        _window.Closing += (_, _) => { if (!_done) _cts.Cancel(); };
        Update();
        _window.Show();
    }

    private void Update()
    {
        if (_text == null || _bar == null || _cts.IsCancellationRequested) return;
        _text.Text = string.Format(System.Globalization.CultureInfo.InvariantCulture, _texts.Reading, _index, _total, _current);
        _bar.Value = Math.Max(0, _index - 1);
    }

    public void Dispose()
    {
        _done = true;
        _timer.Stop();
        _window?.Close();
        _cts.Dispose();
    }
}
