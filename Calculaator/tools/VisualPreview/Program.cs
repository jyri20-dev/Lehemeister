using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using FinestSteelCalculator.App.Wpf;
using FinestSteelCalculator.App.Wpf.Views;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        Environment.SetEnvironmentVariable("CALCULAATOR_SERVER_JSON", Path.Combine(Path.GetTempPath(), "calculaator-visual-preview", "server.json"));
        var output = Path.GetFullPath(args.Length > 0 ? args[0] : "visual-preview");
        Directory.CreateDirectory(output);
        var app = new App();
        app.InitializeComponent();
        ServiceLocator.Register(Path.Combine(AppContext.BaseDirectory, "ConfigData"),
            Path.Combine(Path.GetTempPath(), $"calculaator-preview-{Environment.ProcessId}.sqlite"));
        RenderStartup(app, output, "light");
        var batch=new DrawingBatchPreparationWindow();
        var batchRows=(System.Collections.ObjectModel.ObservableCollection<BatchDrawingRow>)typeof(DrawingBatchPreparationWindow).GetField("rows",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.GetValue(batch)!;
        batchRows.Add(new(){FilePath="Näidis_100mm.dxf",SourceWidth=10,RealWidth=100,Status="1 kontuur. Mõõtude järgi soovitus ×10 (2 seotud mõõtu). Kontrolli enne kasutamist."});
        batchRows.Add(new(){FilePath="Erinevad_mõõdud.dxf",SourceWidth=80,RealWidth=0,Status="Mõõdud annavad erineva mõõtkava. Võimalik katkestatud vaade või mitu mõõtkava; automaatne teisendus keelatud."});
        var batchRoot=(FrameworkElement)batch.Content; batch.Content=null;
        var batchSurface=new Border { Background=(Brush)app.FindResource("Theme.Named.BgBrush"),Child=batchRoot };
        Render(batchSurface,Path.Combine(output,"drawing-batch-light.png"));
        var window = new MainWindow();
        var frame = (Frame)window.FindName("MainFrame");
        var parent = (Grid)frame.Parent;
        parent.Children.Remove(frame);
        var host = new Border();
        Grid.SetColumn(host, 1);
        parent.Children.Add(host);
        SetPage(host, new NestPage(ServiceLocator.Get<FinestSteelCalculator.Core.Services.INestingService>()));
        ((FrameworkElement)window.FindName("SettingsNav")).Visibility = Visibility.Collapsed;
        ((FrameworkElement)window.FindName("ProductionNav")).Visibility = Visibility.Visible;
        ((TextBlock)window.FindName("PageTitleText")).Text = "Nesting";
        ((Button)window.FindName("BtnKalkulatsioon")).Style = (Style)app.FindResource("NavButtonStyle");
        ((Button)window.FindName("BtnNesting")).Style = (Style)app.FindResource("NavButtonActiveStyle");
        host.Background = (Brush)app.FindResource("Theme.Named.BgBrush");
        Render((FrameworkElement)window.Content, Path.Combine(output, "nesting-light.png"));
        var palette = app.Resources.MergedDictionaries;
        palette.Clear();
        palette.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Calculaator;component/Themes/Theme.Palette.Dark.xaml") });
        RenderStartup(app, output, "dark");
        Render((FrameworkElement)window.Content, Path.Combine(output, "nesting-dark.png"));
        Console.WriteLine(output);
    }

    private static void RenderStartup(App app, string output, string theme)
    {
        var startup = new StartupChoiceWindow();
        var root = (FrameworkElement)startup.Content;
        startup.Content = null;
        var surface = new Border { Background = (Brush)app.FindResource("Theme.Named.BgBrush"),
            Child = root };
        surface.Measure(new Size(610, double.PositiveInfinity));
        int height = (int)Math.Ceiling(surface.DesiredSize.Height);
        surface.Arrange(new Rect(0, 0, 610, height));
        surface.UpdateLayout();
        var bitmap = new RenderTargetBitmap(1068, (int)Math.Ceiling(height * 1.75), 168, 168, PixelFormats.Pbgra32);
        bitmap.Render(surface);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(Path.Combine(output, $"startup-{theme}-175.png"));
        encoder.Save(stream);
    }

    private static void SetPage(Border host, Page page)
    {
        var content = (FrameworkElement)page.Content;
        page.Content = null;
        host.Child = content;
    }

    private static void Render(FrameworkElement root, string path)
    {
        root.Measure(new Size(1400, 860));
        root.Arrange(new Rect(0, 0, 1400, 860));
        root.UpdateLayout();
        root.UpdateLayout();
        var bitmap = new RenderTargetBitmap(1400, 860, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(root);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }
}
