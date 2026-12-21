using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.App.Wpf.Services;
using Microsoft.Web.WebView2.Core;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;

using MessageBox = FinestSteelCalculator.App.Wpf.Services.LocalizedMessageBox;

namespace FinestSteelCalculator.App.Wpf.Views;

public partial class SvgNestWindow : Window
{
    private const string SvgNestHost = "svgnest.local";
    private string? _assetRoot;
    private bool _pageReady;

    public SvgNestWindow()
    {
        InitializeComponent();
        Loaded += SvgNestWindow_Loaded;
        Closed += SvgNestWindow_Closed;
    }

    private async void SvgNestWindow_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            _assetRoot = FindAssetRoot();

            await SvgNestBrowser.EnsureCoreWebView2Async();
            SvgNestBrowser.CoreWebView2.NavigationCompleted += CoreWebView2_NavigationCompleted;
            SvgNestBrowser.CoreWebView2.SetVirtualHostNameToFolderMapping(
                SvgNestHost,
                _assetRoot,
                CoreWebView2HostResourceAccessKind.Allow);
            SvgNestBrowser.Source = new Uri($"https://{SvgNestHost}/index.html");
            TxtInfo.Text = "SVGnest laadib...";
        }
        catch (Exception ex)
        {
            TxtInfo.Text = "SVGnesti käivitamine ebaõnnestus";
            MessageBox.Show(this,
                "SVGnesti akent ei saanud käivitada.\n\n" + ex.Message,
                "SVGnest", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async void CoreWebView2_NavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        _pageReady = e.IsSuccess;
        if (!_pageReady)
        {
            TxtInfo.Text = "SVGnesti leht ei avanenud";
            return;
        }

        TxtInfo.Text = "SVGnest valmis";
        await LoadCurrentPartsIntoSvgNestAsync(autoStart: false);
    }

    private async Task LoadCurrentPartsIntoSvgNestAsync(bool autoStart)
    {
        if (!_pageReady || SvgNestBrowser.CoreWebView2 == null)
            return;

        if (SharedState.CalcRows.Count == 0)
        {
            TxtInfo.Text = "Detailid puuduvad";
            return;
        }

        var (binWidth, binHeight) = SharedState.TryParseSheetSize(SharedState.PrimarySheetSizeText, out var w, out var h)
            ? (w, h)
            : (3000d, 1500d);

        string svg = SvgNestProjectSvgBuilder.BuildSvg(SharedState.CalcRows, binWidth, binHeight);

        int rotationStep = Math.Max(1, SharedState.Settings?.RotationStepDeg ?? 90);
        int rotations = Math.Max(2, 360 / rotationStep);
        var config = new
        {
            // 2.7.29: the web nester knows one spacing only: the beam width when TwinLine is on and every part may use TwinLine, otherwise the ordinary minimum spacing.
            spacing = SharedState.NestTwinLine && SharedState.CalcRows.All(r => r.TwinLine)
                ? PartSpacingPolicy.NormalizeBeamMm(SharedState.Settings?.TwinLineBeamMm ?? PartSpacingPolicy.DefaultTwinLineBeamMm)
                : PartSpacingPolicy.OrdinaryFloorMm(SharedState.Settings?.MinPartSpacing ?? 5,
                    SharedState.CalcRows.Count > 0 ? SharedState.CalcRows.Max(r => r.Thickness) : SharedState.SelectedThicknessMm ?? 0),
            curveTolerance = 0.3,
            rotations,
            populationSize = 10,
            mutationRate = 10,
            useHoles = SharedState.Settings?.UseHoleNesting ?? true,
            exploreConcave = true
        };

        string configJson = JsonSerializer.Serialize(config);
        string svgJson = JsonSerializer.Serialize(svg);
        await SvgNestBrowser.CoreWebView2.ExecuteScriptAsync($"window.finestSvgNestHost.applyConfig({configJson});");
        await SvgNestBrowser.CoreWebView2.ExecuteScriptAsync($"window.finestSvgNestHost.loadSvgText({svgJson}, {(autoStart ? "true" : "false")});");

        TxtInfo.Text = $"Laetud {SharedState.CalcRows.Sum(r => Math.Max(1, r.Quantity))} detaili SVGnesti";
    }

    private async void BtnLoadCurrent_Click(object sender, RoutedEventArgs e)
        => await LoadCurrentPartsIntoSvgNestAsync(autoStart: false);

    private async void BtnRunNest_Click(object sender, RoutedEventArgs e)
    {
        if (!_pageReady)
            return;

        await LoadCurrentPartsIntoSvgNestAsync(autoStart: false);
        await SvgNestBrowser.CoreWebView2.ExecuteScriptAsync("window.finestSvgNestHost.startNest();");
        TxtInfo.Text = "SVGnest töötab...";
    }

    private void BtnRefresh_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(_assetRoot))
        {
            SvgNestBrowser.Source = new Uri($"https://{SvgNestHost}/index.html");
            TxtInfo.Text = "SVGnest värskendatud";
        }
    }

    private void BtnOpenFolder_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_assetRoot) || !Directory.Exists(_assetRoot))
            return;

        Process.Start(new ProcessStartInfo
        {
            FileName = _assetRoot,
            UseShellExecute = true
        });
    }

    private static string FindAssetRoot()
    {
        string baseDir = AppContext.BaseDirectory;
        string[] candidates =
        {
            Path.Combine(baseDir, "Assets", "SVGnest"),
            Path.Combine(baseDir, "SVGnest"),
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Assets", "SVGnest")
        };

        foreach (string candidate in candidates)
        {
            if (Directory.Exists(candidate) && File.Exists(Path.Combine(candidate, "index.html")))
                return candidate;
        }

        throw new DirectoryNotFoundException("Assets/SVGnest/index.html puudub väljundkaustas.");
    }

    private void SvgNestWindow_Closed(object? sender, EventArgs e)
    {
        try
        {
            if (SvgNestBrowser.CoreWebView2 != null)
                SvgNestBrowser.CoreWebView2.NavigationCompleted -= CoreWebView2_NavigationCompleted;
        }
        catch { }

    }
}
