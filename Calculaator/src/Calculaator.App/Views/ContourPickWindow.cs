using FinestSteelCalculator.App.Wpf.Common;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using FinestSteelCalculator.App.Wpf.Services;

namespace FinestSteelCalculator.App.Wpf.Views;

/// <summary>Sorteerija S2: segase detaili (<c>NeedsContourChoice</c>) kontuuri valik klõpsuga. Hõljutus küsib Core'ilt <c>contour-at</c> (sinine = kontuur,
/// mille klõps valiks), klõps <c>choose</c> (Core'i <c>ChooseContourAt</c>: väikseim punkti sisaldav suletud kontuur koos aukudega). Kui Core keeldub,
/// jääb aken lahti ja näitab põhjust; Esc katkestab. Valik on sessioonis kohe tehtud; dialoog jätab punkti meelde ja eksport kordab seda.
/// Kood-ainult WPF; testid kutsuvad <see cref="HoverAsync"/> ja <see cref="ChooseAsync"/> joonise koordinaatidega.</summary>
public sealed class ContourPickWindow : Window
{
    private readonly SorterSession _session;
    private readonly SorterPartRow _row;
    private readonly ShapeCanvas _canvas = new() { Name = "ContourPickCanvas" };
    // Jüri 03.11: vea- ja hoiatustekst teema võtmest (Crimson/IndianRed olid tumedas teemas tumedal taustal halvasti loetavad).
    private readonly TextBlock _message = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0), FontWeight = FontWeights.SemiBold }.Fg("Theme.Named.DangerBrush");
    private readonly string? _language = SharedState.Settings?.Language;
    private Point? _pendingHover;
    private bool _hovering, _choosing, _modal;

    public ContourPickWindow(SorterSession session, SorterPartRow row, SorterSessionResponse drawing)
    {
        _session = session;
        _row = row;
        Title = SorterTexts.Fmt(SorterTexts.PickTitle, row.Name);
        Width = 1100;
        Height = 760;
        MinWidth = 640;
        MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.CanResizeWithGrip;
        SetResourceReference(BackgroundProperty, "Theme.Background.F4F6FA");
        SetResourceReference(TextElement.ForegroundProperty, "Theme.Named.TextBrush");

        var root = new DockPanel { Margin = new Thickness(14) };
        Content = root;
        var top = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);
        top.Children.Add(new TextBlock { Text = Title, FontSize = 16, FontWeight = FontWeights.SemiBold });
        top.Children.Add(new TextBlock { Text = T(SorterTexts.PickHint), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
        if (!string.IsNullOrWhiteSpace(row.StatusText))
            top.Children.Add(new TextBlock { Text = row.StatusText, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) }.Fg("Theme.Named.DangerBrush"));
        top.Children.Add(_message);

        var bottom = new DockPanel { Margin = new Thickness(0, 10, 0, 0), LastChildFill = false };
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(bottom);
        var cancel = new Button { Content = T(SorterTexts.PickCancel), MinWidth = 140, Padding = new Thickness(10, 6, 10, 6) };
        if (Application.Current?.TryFindResource("ToolButtonStyle") is Style style) cancel.Style = style;
        cancel.Click += (_, _) => Cancel();
        DockPanel.SetDock(cancel, Dock.Right);
        bottom.Children.Add(cancel);

        _canvas.SetResourceReference(ShapeCanvas.BackgroundProperty, "Theme.Background.FFFFFF");
        root.Children.Add(new Border { BorderThickness = new Thickness(1), BorderBrush = Brushes.LightSlateGray, Child = _canvas });
        _canvas.SetDrawing(drawing.Shapes, drawing.Extent, drawing.Labels);
        if (row.LabelPoint is Point label)
        {
            _canvas.SetHighlight(null, label);
            Loaded += (_, _) => _canvas.ZoomAround(label, Math.Max(row.Width, row.Height) * 4);
        }
        if (!drawing.SupportsChoice) _message.Text = T(SorterTexts.PickNotSupported);

        _canvas.MouseMove += (_, e) => { if (!_canvas.IsPanning) QueueHover(_canvas.ScreenToWorld(e.GetPosition(_canvas))); };
        _canvas.MouseLeave += (_, _) => { _pendingHover = null; _canvas.SetHover(null); };
        _canvas.MouseLeftButtonUp += async (_, e) => { e.Handled = true; await ChooseAsync(_canvas.ScreenToWorld(e.GetPosition(_canvas))); };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; Cancel(); } };
        Loaded += (_, _) => UiLanguage.Apply(this, _language);
    }

    /// <summary>Õnnestunud valiku punkt (joonise koordinaadid) ja Core'i vastus (detaili uus olek); null = katkestati.</summary>
    public Point? ChosenAt { get; private set; }
    public SorterSessionResponse? Answer { get; private set; }

    /// <summary>Viimane põhjus, miks valik ei õnnestunud (Core'i tekst); tühi = ei olnud.</summary>
    public string MessageText => _message.Text;

    public ShapeCanvas Canvas => _canvas;

    public new bool? ShowDialog()
    {
        _modal = true;
        return base.ShowDialog();
    }

    /// <summary>Kontuur punktis (Core'i <c>contour-at</c>) siniseks; tühi = punktis pole suletud kontuuri.</summary>
    public async Task<SorterSessionResponse> HoverAsync(Point world)
    {
        var answer = await _session.SendAsync(new SorterSessionRequest { Op = SorterSessionRequest.ContourAtOp, X = world.X, Y = world.Y });
        _canvas.SetHover(answer.Ok ? answer.Shapes : null);
        return answer;
    }

    /// <summary>Valib kontuuri punktis (Core'i <c>choose</c>, nimi = dialoogi nimi). True = valitud (modaalne aken sulgub); false = Core keeldus, põhjus aknas.</summary>
    public async Task<bool> ChooseAsync(Point world)
    {
        if (_choosing || _canvas.IsPanning) return false;
        _choosing = true;
        _message.Text = T(SorterTexts.PickWorking);
        try
        {
            var answer = await _session.SendAsync(new SorterSessionRequest
            {
                Op = SorterSessionRequest.ChooseOp, Index = _row.Index, X = world.X, Y = world.Y, Name = _row.Name.Trim()
            });
            if (!answer.Ok)
            {
                _message.Text = answer.Message ?? answer.Error ?? "";
                return false;
            }
            ChosenAt = world;
            Answer = answer;
            _message.Text = "";
            if (_modal && IsLoaded) DialogResult = true;
            return true;
        }
        finally { _choosing = false; }
    }

    public void Cancel()
    {
        ChosenAt = null;
        Answer = null;
        if (_modal && IsLoaded) DialogResult = false;
    }

    private async void QueueHover(Point world)
    {
        _pendingHover = world;
        if (_hovering) return;
        _hovering = true;
        try
        {
            while (_pendingHover is Point next)
            {
                _pendingHover = null;
                await HoverAsync(next);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException) { }
        finally { _hovering = false; }
    }

    private string T(string text) => UiLanguage.Translate(text, _language);
}
