using FinestSteelCalculator.App.Wpf.Common;
using FinestSteelCalculator.Core.Common;
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

using MessageBox = FinestSteelCalculator.App.Wpf.Services.LocalizedMessageBox;
using NestRunReport = FinestSteelCalculator.App.Wpf.Services.NestRunReport;
using NestRunStatus = FinestSteelCalculator.App.Wpf.Services.NestRunStatus;
using NestStaleKind = FinestSteelCalculator.App.Wpf.Services.NestStaleKind;

namespace FinestSteelCalculator.App.Wpf.Views
{
    public partial class NestPage : Page
    {
        private readonly INestingService _nestingService;
        private IReadOnlyList<NestSheet> _sheets = Array.Empty<NestSheet>();
        private int _currentSheetIdx = 0;
        private HashSet<int>? _rebuildSelection;
        private IReadOnlyList<NestSheet>? _incumbentDuringRun;
        private bool _ignoreSelChange = false;
        private double _zoomFactor = 1.0;
        private double _scale = 1.0;
        private bool _isBusy = false;
        private double _cachedRotateStep = 45.0;
        private readonly object _nestLogLock = new();
        private CancellationTokenSource? _nestBuildCts;
        private CancellationTokenSource? _nestStopCts;
        private int _intermediateCount;
        // Intermediate layouts can arrive in bursts; the page redraws at most every _minRedrawInterval, newest first.
        // 2.7.17: Seaded → Jõudlus perf_redraw_min_interval_ms (100–5000 ms, vaikimisi 500), loetakse iga nestingu alguses.
        private TimeSpan _minRedrawInterval = TimeSpan.FromMilliseconds(PerformanceSettings.RedrawMsDefault);
        // 2.7.17 (I2): kasutaja vajutas selle jooksu ajal Stopp – ainult siis on tühi/poolik tulemus „peatatud”, muidu ajalimiit vms.
        private bool _stopPressed;
        // Jüri 02.11 (töövoog): selle jooksu peatas automaatne uus arvutus (sisend muutus), mitte kasutaja – vt NestRunStatus.CauseOf.
        private bool _inputChangedStop;
        private NestProgress? _pendingProgress;
        private DispatcherTimer? _progressTimer;
        private readonly Stopwatch _sinceRedraw = new();
        private int _sheetPreviewGeneration;
        private DispatcherTimer? _busyTimer;
        private Stopwatch? _busyStopwatch;
        private string? _activeNestLogFile;
        // Jüri 02.11: ootekaardi edenemisriba ajaeelarve (kiire nesting 10 s, valitud „Arvutusaeg”; automaatse aja korral null = määramata riba)
        // ja kas jooksul on juba paigutus (peatamisnupp „Katkesta” → „Kasuta parimat (x/y tk)”).
        private double? _busyBudgetSeconds;
        private bool _busyHasLayout;
        // Rules the shown layout was built with (gap, margin, angles, holes, mirror). Manual edits check against these, not
        // against whatever the fields say later; the next Arvuta reads the fields again. Null before any nest.
        private NestRules? _layoutRules;
        // Rules of the running nest; its intermediate layouts take them over when they are shown.
        private NestRules? _runningRules;
        private readonly System.Collections.ObjectModel.ObservableCollection<ExtraSheetInput> _extraSheets = new();
        private bool _sheetPresetApplied;
        private string _lastSheetPreset = "";
        public sealed class ExtraSheetInput
        {
            public string Label { get; set; } = "";
            public string WidthText { get; set; } = "3000";
            public string HeightText { get; set; } = "1500";
        }

        /// <summary>2.7.31: reeglid on lehe paremal vahekaardil „Reeglid” (külgmenüüs on detailide nimekiri); jääb ühilduvuse pärast tühjaks.</summary>
        public void MoveOptionsTo(ContentControl host) { }

        private void BtnAddSheetSize_Click(object sender, RoutedEventArgs e)
        {
            AdditionalSheetControls.Visibility = Visibility.Visible;
            if (ChkUseSecondSheet.IsChecked != true) ChkUseSecondSheet.IsChecked = true;
            else if (ChkUseThirdSheet.IsChecked != true) ChkUseThirdSheet.IsChecked = true;
            else _extraSheets.Add(new ExtraSheetInput { Label = $"Leht {_extraSheets.Count + 4}" });
        }
        private void BtnRemoveExtraSheet_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button { Tag: ExtraSheetInput item }) _extraSheets.Remove(item);
            for (int i = 0; i < _extraSheets.Count; i++) _extraSheets[i].Label = $"Leht {i + 4}";
            ExtraSheetList.Items.Refresh();
        }
        private static string L(string et, string en) => SharedState.Settings?.Language == "en" ? en : et;
        /// <summary>Kasutajaliidese keel puhastele tekstifunktsioonidele (NestRunStatus, NestRunReport).</summary>
        private static string? UiLang => SharedState.Settings?.Language;

        // Drag state
        private PlacedPart? _dragging;
        private Point _dragStartMouse;
        private double _dragStartX, _dragStartY;
        private PlacedPart? _selected;

        // Detailide värvid (27.10 disain, värvipimeduse kontrolliga): kuus tooni, mis jäävad eristatavaks ka deuteranoopia/protanoopia korral
        // (CIEDE2000 ≥ 10 iga paari vahel) ja on lehel ≥ 4,4:1. Punane on kattuvuse ja kollane valiku jaoks; oranž on lubatud, sest jääk ja
        // kasutus ei ole lõuendil enam hoiatusvärviga. Seitsmes ja edasised detailid kasutavad sama tooni katkendjoonega serval (teine tunnus).
        private static readonly string[] PartColors =
        {
            "#56B4E9","#E69F00","#2EC4A0","#CC79A7","#3D7FE0","#F4B3D0",
        };

        /// <summary>Detaili nimi → värvi indeks töö järjekorras (külgmenüü nimekiri, <see cref="MainWindow"/> täidab). Nimekiri ja nesting
        /// kasutavad sama värvi; nimed, mida siin pole (nt vana projekti eelvaade enne nimekirja), saavad räsi järgi püsiva värvi.</summary>
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, int> PartColorIndex = new(StringComparer.Ordinal);

        internal static void AssignPartColors(IEnumerable<string?> namesInOrder)
        {
            // Olemasolevad nimed hoiavad oma värvi (rea eemaldamine ei nihuta teiste värve pildil ega eelvaadetes); uued saavad järgmise tooni.
            int next = PartColorIndex.Count;
            foreach (var name in namesInOrder)
            {
                if (string.IsNullOrEmpty(name)) continue;
                if (PartColorIndex.TryAdd(name, next % (PartColors.Length * 2))) next++;
            }
        }

        /// <summary>Uus töö / projekt: värvid algavad otsast (MainWindow kutsub enne nimekirja täitmist).</summary>
        internal static void ResetPartColors() => PartColorIndex.Clear();


        private sealed class SheetCardItem : System.ComponentModel.INotifyPropertyChanged
        {
            private DrawingImage? _previewImage;
            private bool _rebuild;
            public bool Rebuild
            {
                get => _rebuild;
                set { if (_rebuild == value) return; _rebuild = value; PropertyChanged?.Invoke(this, new(nameof(Rebuild))); }
            }
            public string Title { get; init; } = string.Empty;
            public string Meta { get; init; } = string.Empty;
            public string RepeatText { get; init; } = string.Empty;
            public string AreaText { get; init; } = string.Empty;
            /// <summary>Used length along the long side and the remnant strip, e.g. "Kasutatud 1585 mm · Jääk 1415×1500 mm".</summary>
            public string RemnantText { get; init; } = string.Empty;
            public string UtilText { get; init; } = string.Empty;
            /// <summary>Kasutuse aste (<see cref="NestPage.UtilLevel(double)"/>): kaardi XAML valib selle järgi teema võtme (Jüri 03.11).</summary>
            public int UtilLevel { get; init; } = 1;
            public double UtilBarWidth { get; init; }
            /// <summary>Drawn on a worker thread after the list is shown (see <see cref="StartSheetPreviews"/>).</summary>
            public DrawingImage? PreviewImage
            {
                get => _previewImage;
                set { _previewImage = value; PropertyChanged?.Invoke(this, new(nameof(PreviewImage))); }
            }
            public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
        }

        internal static SolidColorBrush GetPartBrush(string? key)
        {
            int idx;
            if (key != null && PartColorIndex.TryGetValue(key, out int mapped)) idx = mapped;
            else
            {
                // Räsi: püsiv ka protsesside vahel (eelvaated, vanad projektid enne nimekirja täitmist).
                uint hash = 2166136261;
                foreach (char c in key ?? string.Empty) hash = unchecked((hash ^ c) * 16777619);
                idx = (int)(hash % (uint)(PartColors.Length * 2));
            }
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(PartColors[idx % PartColors.Length]));
            brush.Freeze();
            return brush;
        }

        /// <summary>Teine värviring (7.–12. detail): sama toon, serv katkendjoonega.</summary>
        internal static bool IsPartDashed(string? key)
        {
            int idx;
            if (key != null && PartColorIndex.TryGetValue(key, out int mapped)) idx = mapped;
            else
            {
                uint hash = 2166136261;
                foreach (char c in key ?? string.Empty) hash = unchecked((hash ^ c) * 16777619);
                idx = (int)(hash % (uint)(PartColors.Length * 2));
            }
            return idx >= PartColors.Length;
        }

        private static bool TryGetOutlineBounds(IEnumerable<List<Point2D>> outlines, out double minX, out double minY, out double maxX, out double maxY)
        {
            minX = double.MaxValue;
            minY = double.MaxValue;
            maxX = double.MinValue;
            maxY = double.MinValue;
            bool has = false;

            foreach (var poly in outlines)
            {
                if (poly == null) continue;
                foreach (var pt in poly)
                {
                    has = true;
                    if (pt.X < minX) minX = pt.X;
                    if (pt.Y < minY) minY = pt.Y;
                    if (pt.X > maxX) maxX = pt.X;
                    if (pt.Y > maxY) maxY = pt.Y;
                }
            }

            return has;
        }


        private static bool TryGetPartBaseBounds(Part part, out double minX, out double minY, out double maxX, out double maxY)
        {
            if (part.Outlines is { Count: > 0 } && TryGetOutlineBounds(part.Outlines, out minX, out minY, out maxX, out maxY))
                return true;

            minX = 0;
            minY = 0;
            maxX = Math.Max(1, part.WidthMm);
            maxY = Math.Max(1, part.HeightMm);
            return maxX > minX && maxY > minY;
        }

        private static (double Width, double Height) GetBasePartSize(Part part)
        {
            if (TryGetPartBaseBounds(part, out double minX, out double minY, out double maxX, out double maxY))
                return (Math.Max(1, maxX - minX), Math.Max(1, maxY - minY));

            return (Math.Max(1, part.WidthMm), Math.Max(1, part.HeightMm));
        }

        private static GeometryGroup? BuildLocalPartGeometry(Part part)
        {
            if (!TryGetPartBaseBounds(part, out double minX, out double minY, out double maxX, out double maxY))
                return null;

            var group = new GeometryGroup { FillRule = FillRule.EvenOdd };

            if (part.Outlines is { Count: > 0 })
            {
                foreach (var outline in part.Outlines)
                {
                    if (outline == null || outline.Count < 2)
                        continue;

                    var fig = new PathFigure { IsClosed = true, IsFilled = true };
                    bool first = true;
                    foreach (var pt in outline)
                    {
                        var p = new Point(pt.X - minX, maxY - pt.Y);
                        if (first)
                        {
                            fig.StartPoint = p;
                            first = false;
                        }
                        else
                        {
                            fig.Segments.Add(new LineSegment(p, true));
                        }
                    }

                    group.Children.Add(new PathGeometry(new[] { fig }));
                }
            }
            else
            {
                group.Children.Add(new RectangleGeometry(new Rect(0, 0, Math.Max(1, maxX - minX), Math.Max(1, maxY - minY))));
            }

            return group.Children.Count > 0 ? group : null;
        }

        private static Geometry BuildPartPreviewGeometry(Part part, double targetWidth, double targetHeight, double offsetX, double offsetY)
        {
            var geo = BuildLocalPartGeometry(part);
            if (geo != null)
            {
                var bounds = geo.Bounds;
                if (bounds.Width > 0 && bounds.Height > 0)
                {
                    double scale = Math.Min(targetWidth / bounds.Width, targetHeight / bounds.Height);
                    double drawW = bounds.Width * scale;
                    double drawH = bounds.Height * scale;
                    double originX = offsetX + (targetWidth - drawW) / 2;
                    double originY = offsetY + (targetHeight - drawH) / 2;

                    var clone = geo.Clone();
                    clone.Transform = new TransformGroup
                    {
                        Children = new TransformCollection
                        {
                            new TranslateTransform(-bounds.X, -bounds.Y),
                            new ScaleTransform(scale, scale),
                            new TranslateTransform(originX, originY)
                        }
                    };
                    return clone;
                }
            }

            double w = Math.Max(8, targetWidth * 0.75);
            double h = Math.Max(8, targetHeight * 0.75);
            return new RectangleGeometry(new Rect(offsetX + (targetWidth - w) / 2, offsetY + (targetHeight - h) / 2, w, h), 2, 2);
        }

        private static DrawingImage BuildPartPreviewImage(Part part, Brush fillBrush, double width = 48, double height = 48)
        {
            var dg = new DrawingGroup();
            var bg = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#0F172A"));
            var border = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#1E3A5F"));
            dg.Children.Add(new GeometryDrawing(bg, new Pen(border, 1), new RectangleGeometry(new Rect(0, 0, width, height), 4, 4)));
            var geo = BuildPartPreviewGeometry(part, Math.Max(1, width - 10), Math.Max(1, height - 10), 5, 5);
            dg.Children.Add(new GeometryDrawing(fillBrush, new Pen(Brushes.White, 1), geo));
            dg.Freeze();
            return new DrawingImage(dg);
        }

        private static DrawingImage BuildSheetPreviewImage(NestSheet sheet, double width = 76, double height = 48)
        {
            var dg = new DrawingGroup();
            var bg = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#0F172A"));
            var border = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#1E3A5F"));
            dg.Children.Add(new GeometryDrawing(bg, new Pen(border, 1), new RectangleGeometry(new Rect(0, 0, width, height), 3, 3)));

            const double pad = 4;
            double availW = Math.Max(1, width - pad * 2);
            double availH = Math.Max(1, height - pad * 2);
            double scale = Math.Min(availW / Math.Max(1, sheet.Width), availH / Math.Max(1, sheet.Height));
            double dx = pad + (availW - sheet.Width * scale) / 2;
            double dy = pad + (availH - sheet.Height * scale) / 2;
            dg.Children.Add(new GeometryDrawing(null, new Pen(new SolidColorBrush((Color)ColorConverter.ConvertFromString("#64748B")), 1), new RectangleGeometry(new Rect(dx, dy, sheet.Width * scale, sheet.Height * scale), 1, 1)));

            // Jüri 18.11: pisipildil ainult nähtavad kontuurid (perforeeritud lehe 21 513 ava ei mahu 76 px pildile ega WPF-i joonistusse).
            int thumbRings = sheet.PlacedParts.Take(200).Sum(p => p.Part.Outlines?.Count ?? 0);
            int thumbVertices = sheet.PlacedParts.Take(200).Sum(p => p.Part.Outlines?.Sum(o => o?.Count ?? 0) ?? 0);
            foreach (var pp in sheet.PlacedParts.Take(200))
            {
                List<List<Point2D>> rings;
                try
                {
                    rings = PartPlacement.SheetRings(pp);
                    var (maxRings, maxVertices) = CanvasDetail.PartBudget(rings.Count, rings.Sum(r => r.Count), thumbRings, thumbVertices,
                        CanvasDetail.MaxThumbnailRings, CanvasDetail.MaxThumbnailVertices);
                    rings = CanvasDetail.Select(rings, scale, maxRings, maxVertices).Rings;
                }
                catch (ArgumentException) { continue; }
                var geo = new StreamGeometry { FillRule = FillRule.EvenOdd };
                using (var ctx = geo.Open())
                    foreach (var ring in rings.Where(r => r.Count >= 3))
                    {
                        ctx.BeginFigure(new Point(dx + ring[0].X * scale, dy + (sheet.Height - ring[0].Y) * scale), true, true);
                        ctx.PolyLineTo(ring.Skip(1).Select(q => new Point(dx + q.X * scale, dy + (sheet.Height - q.Y) * scale)).ToList(), true, false);
                    }
                geo.Freeze();
                var brush = GetPartBrush(pp.Part.Name);
                // Pisipildil täis värv ilma servata – 0,8 px serv tegi 76 px laiusel kõik üheks värvipudruks.
                dg.Children.Add(new GeometryDrawing(new SolidColorBrush(((SolidColorBrush)brush).Color) { Opacity = 0.90 }, null, geo));
            }

            dg.Freeze();
            // Frozen, so an image drawn on a worker thread can be shown on the UI thread.
            var image = new DrawingImage(dg);
            image.Freeze();
            return image;
        }

        public NestPage(INestingService nestingService)
        {
            InitializeComponent();
            ExtraSheetList.ItemsSource = _extraSheets;
            _nestingService = nestingService;
            HookNumberFieldFeedback();
            Loaded += NestPage_Loaded;
            // 2.7.29 (Jüri 14.10): TwinLine on lubatud ainult masinal, mille seadetes see on sees (Laser 1, Star 12).
            SharedState.SelectedMachineChanged += OnTwinLineMachineChanged;
            SharedState.MachinesChanged += OnTwinLineMachineChanged;
            ApplyTwinLineUi();
            InitWorkspace();   // 2.7.31: automaatne nesting, reeglite väljad (NestPage.Workspace.cs)
        }

        private void NestPage_Loaded(object? sender, RoutedEventArgs e)
        {
            ApplySharedSheetPreset();
            SelectRotationStep(SharedState.Settings?.RotationStepDeg ?? 90);
            UpdateRotateStepUi();
            UpdateManualRotateUi();
            TxtZoom.Text = $"{_zoomFactor * 100:0}%";
            RefreshAvailablePartsTray();
            ApplyNestCadImportVisibility();
            // Masin või selle käsitsemisajad võisid vahepeal muutuda (Kalkulatsioon, Masinad leht): statistika rida ajakohaseks.
            UpdateHumanFactorStat();
            RefreshSheetSizeList();
        }

        /// <summary>"Impordi CAD" nupp on vaikimisi peidetud (import käib kalkulatsiooni lehelt);
        /// lülitatakse Masinate lehelt (SharedState.Settings.ShowNestCadImport).</summary>
        private void ApplyNestCadImportVisibility()
        {
            BtnImportDxfToNest.Visibility = SharedState.Settings.ShowNestCadImport ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>Called when user navigates from kalkulatsioon nestingusse.</summary>
        public void TriggerBuildNest()
        {
            ApplySharedSheetPreset();
            SelectRotationStep(SharedState.Settings?.RotationStepDeg ?? 90);
            UpdateRotateStepUi();
            RefreshAvailablePartsTray();
            ApplyNestCadImportVisibility();
        }

        private void ApplySharedSheetPreset()
        {
            var (thickness, _, thicknessLabel) = SpacingPolicyThickness();
            TxtGapPlaceholder.Text = $"Auto ({PartSpacingPolicy.AutomaticMm(thickness):0.##})";   // 27.10 disain: vihje, mitte väärtus
            TxtGapRecommendation.Text = GapRecommendationText(thickness, thicknessLabel);
            ApplyTwinLineMachine(); // 2.7.29: the machine may have changed (Kalkulatsioon, Masinad leht) since the page was last shown
            MigrateLegacySheets();  // lehed 2 ja 3 nimekirja lisalehtedeks (ülevaatus 27.10: muidu nestitakse lehtedel, mida nimekirjas ei näe)
            string snapshot = string.Join("|", SharedState.PrimarySheetSizeText, SharedState.SecondarySheetSizeText,
                SharedState.TertiarySheetSizeText, SharedState.UseSecondarySheet, SharedState.UseTertiarySheet,
                string.Join(";", SharedState.AdditionalSheetSizes));
            if (_sheetPresetApplied && snapshot == _lastSheetPreset) return;
            _sheetPresetApplied = true;
            _lastSheetPreset = snapshot;
            if (SharedState.TryParseSheetSize(SharedState.PrimarySheetSizeText, out var w1, out var h1))
            {
                TxtSheetW.Text = $"{w1:0}";
                TxtSheetH.Text = $"{h1:0}";
            }

            if (SharedState.TryParseSheetSize(SharedState.SecondarySheetSizeText, out var w2, out var h2))
            {
                TxtSheetW2.Text = $"{w2:0}";
                TxtSheetH2.Text = $"{h2:0}";
            }

            if (SharedState.TryParseSheetSize(SharedState.TertiarySheetSizeText, out var w3, out var h3))
            {
                TxtSheetW3.Text = $"{w3:0}";
                TxtSheetH3.Text = $"{h3:0}";
            }

            ChkUseSecondSheet.IsChecked = SharedState.UseSecondarySheet;
            ChkUseThirdSheet.IsChecked = SharedState.UseTertiarySheet;
            AdditionalSheetControls.Visibility = SharedState.UseSecondarySheet || SharedState.UseTertiarySheet
                ? Visibility.Visible : Visibility.Collapsed;
            _extraSheets.Clear();
            foreach (string size in SharedState.AdditionalSheetSizes)
                if (SharedState.TryParseSheetSize(size, out double w, out double h))
                    _extraSheets.Add(new ExtraSheetInput { Label = $"Leht {_extraSheets.Count + 4}", WidthText = $"{w:0.##}", HeightText = $"{h:0.##}" });
            SelectSheetPriorityMode(SharedState.SheetPriorityMode);
            UpdateSheetUiState();
            RefreshSheetSizeList();   // 2.7.31: lehtede nimekiri
        }

        /// <summary>Vanad väljad „Leht 2” ja „Leht 3” (korrastaja impordi lehe mõõdud, vanad projektid) lähevad lisalehtedeks, mida lehtede
        /// nimekiri näitab ja kus neid saab muuta või kustutada; sama mõõt kaks korda ei lisata.</summary>
        private static void MigrateLegacySheets()
        {
            bool migrated = false;
            foreach (var (use, text) in new[] { (SharedState.UseSecondarySheet, SharedState.SecondarySheetSizeText), (SharedState.UseTertiarySheet, SharedState.TertiarySheetSizeText) })
            {
                if (!use || !SharedState.TryParseSheetSize(text, out double w, out double h)) continue;
                bool same(string size) => SharedState.TryParseSheetSize(size, out double ew, out double eh) && Math.Abs(ew - w) < 0.001 && Math.Abs(eh - h) < 0.001;
                if (!same(SharedState.PrimarySheetSizeText) && !SharedState.AdditionalSheetSizes.Any(same))
                    SharedState.AdditionalSheetSizes.Add(SharedState.FormatSheetSize(w, h));
                migrated = true;
            }
            if (migrated) { SharedState.UseSecondarySheet = false; SharedState.UseTertiarySheet = false; }
        }

        public void ReloadSheetSettings()
        {
            _sheetPresetApplied = false;
            ApplySharedSheetPreset();
        }

        private void ChkUseSecondSheet_Changed(object s, RoutedEventArgs e)
        {
            UpdateSheetUiState();
        }

        private void ChkUseThirdSheet_Changed(object s, RoutedEventArgs e)
        {
            UpdateSheetUiState();
        }

        private void CbSheetPriority_SelectionChanged(object s, SelectionChangedEventArgs e)
        {
        }

        private void UpdateSheetUiState()
        {
            bool useSecond = ChkUseSecondSheet.IsChecked == true;
            bool useThird = ChkUseThirdSheet.IsChecked == true;
            TxtSheetW2.IsEnabled = useSecond;
            TxtSheetH2.IsEnabled = useSecond;
            TxtSheetW2.Opacity = useSecond ? 1.0 : 0.55;
            TxtSheetH2.Opacity = useSecond ? 1.0 : 0.55;
            TxtSheetW3.IsEnabled = useThird;
            TxtSheetH3.IsEnabled = useThird;
            TxtSheetW3.Opacity = useThird ? 1.0 : 0.55;
            TxtSheetH3.Opacity = useThird ? 1.0 : 0.55;
            ValidateSheetFields();
        }

        /// <summary>2.7.27 (Jüri L9: "always the larger sheet first, then the smaller"): the order the sheet sizes go to the engine
        /// when nobody chose another. The solver's tree search uses the sizes in the order it gets them; on the 10 mm order × 10
        /// with four sizes the largest first gave 58 sheets / 588 m², the small 3000×1500 first 60 sheets (as an intermediate result
        /// 159 sheets / 715.5 m²). "Peamine esimesena" (the user's own order) and "Väikseim esimesena" stay as explicit choices.</summary>
        internal const string DefaultSheetPriority = "LargestFirst";

        /// <summary>The priority for a stored mode: an explicit choice (PrimaryFirst, SmallestFirst, LargestFirst; SharedState's
        /// older names SmallerFirst/LargerFirst) stays, anything else (empty, unknown) is <see cref="DefaultSheetPriority"/>.</summary>
        internal static string NormalizeSheetPriority(string? mode) => mode?.Trim() switch
        {
            "PrimaryFirst" => "PrimaryFirst",
            "SmallestFirst" or "SmallerFirst" => "SmallestFirst",
            _ => DefaultSheetPriority
        };

        /// <summary>2.7.27 (L9) rule for the sheet order of an opened project file. 2.7.17 and older saved "PrimaryFirst" – their
        /// default – whenever the user did not choose another order, so in such a file "PrimaryFirst" means "never changed" and
        /// opens with the new default (largest first). A file of 2.7.18 or newer (Jüri's versions always write
        /// <c>SelectedMaterialFilm</c>, 2.7.17 never did) keeps "PrimaryFirst" as the user's choice; "SmallestFirst" and
        /// "LargestFirst" are always explicit choices and stay; empty or unknown = the default.</summary>
        internal static string ProjectSheetPriority(string? saved, bool savedBy2717OrOlder)
        {
            string mode = NormalizeSheetPriority(saved);
            return savedBy2717OrOlder && mode == "PrimaryFirst" ? DefaultSheetPriority : mode;
        }

        /// <summary>True when the project JSON was written by 2.7.17 or older: its top level has no <c>SelectedMaterialFilm</c>
        /// (added in 2.7.18 and always written since). Unreadable text counts as new (the saved order is kept).</summary>
        internal static bool ProjectSavedBy2717OrOlder(string json)
        {
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(json);
                return doc.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object
                    && !doc.RootElement.TryGetProperty("SelectedMaterialFilm", out _);
            }
            catch (System.Text.Json.JsonException) { return false; }
        }

        /// <summary>Applies <see cref="ProjectSheetPriority"/> to an opened project (top level and the nesting state, which
        /// <see cref="ImportProjectNestingState"/> reads later) and returns the order for <see cref="SharedState.SheetPriorityMode"/>.</summary>
        internal static string ApplyProjectSheetPriority(FinestSteelCalculator.App.Wpf.Models.ProjectFile data, string json)
        {
            bool old = ProjectSavedBy2717OrOlder(json);
            if (data.Nesting != null)
                data.Nesting.SheetPriorityMode = ProjectSheetPriority(data.Nesting.SheetPriorityMode, old);
            data.SheetPriorityMode = ProjectSheetPriority(data.SheetPriorityMode, old);
            return data.SheetPriorityMode;
        }

        private void SelectSheetPriorityMode(string? mode)
        {
            // 2.7.27: an unknown or empty mode selects the default (largest first), not the first item ("Peamine esimesena").
            string wanted = NormalizeSheetPriority(mode);
            foreach (var item in CbSheetPriority.Items.OfType<ComboBoxItem>())
            {
                if (string.Equals(item.Tag as string, wanted, StringComparison.OrdinalIgnoreCase))
                {
                    CbSheetPriority.SelectedItem = item;
                    return;
                }
            }
        }

        private void SelectRotationStep(int step)
        {
            int normalized = step > 0 ? step : 45;
            _cachedRotateStep = normalized;
            if (CbRotateStep == null)
                return;

            foreach (var item in CbRotateStep.Items.OfType<ComboBoxItem>())
            {
                if (int.TryParse(item.Tag as string, out var value) && value == normalized)
                {
                    CbRotateStep.SelectedItem = item;
                    UpdateManualRotateUi();
                    return;
                }
            }

            CbRotateStep.SelectedItem = CbRotateStep.Items.OfType<ComboBoxItem>().FirstOrDefault(i => string.Equals(i.Tag as string, "manual", StringComparison.OrdinalIgnoreCase));
            if (TxtManualRotateStep != null)
                TxtManualRotateStep.Text = normalized.ToString(CultureInfo.InvariantCulture);
            UpdateManualRotateUi();
        }

        private void UpdateManualRotateUi()
        {
            if (TxtManualRotateStep == null || CbRotateStep == null)
                return;

            bool manual = (CbRotateStep.SelectedItem as ComboBoxItem)?.Tag as string == "manual";
            TxtManualRotateStep.Visibility = manual ? Visibility.Visible : Visibility.Collapsed;
            TryReadManualRotateStep(out _);
        }

        private void CbRotateStep_SelectionChanged(object s, SelectionChangedEventArgs e)
        {
            if (!IsLoaded)
                return;

            UpdateManualRotateUi();
            _cachedRotateStep = GetRotateStepFromUi();

            if (SharedState.Settings != null)
                SharedState.Settings.RotationStepDeg = (int)_cachedRotateStep;

            UpdateRotateStepUi();
        }

        private void UpdateRotateStepUi()
        {
            if (TxtStatRotStep != null)
                TxtStatRotStep.Text = $"{GetRotateStep():0}°";
        }

        private bool TryParsePrimarySheet(out (double Width, double Height, string Name) sheet)
            => TryReadSheet(TxtSheetW, TxtSheetH, out sheet);

        /// <summary>Sheet 2: true with null when not used; false (fields marked) when used but a size is not a positive number.</summary>
        private bool TryParseSecondarySheet(out (double Width, double Height, string Name)? sheet)
            => TryReadOptionalSheet(ChkUseSecondSheet, TxtSheetW2, TxtSheetH2, out sheet);

        /// <summary>Sheet 3: see <see cref="TryParseSecondarySheet"/>.</summary>
        private bool TryParseThirdSheet(out (double Width, double Height, string Name)? sheet)
            => TryReadOptionalSheet(ChkUseThirdSheet, TxtSheetW3, TxtSheetH3, out sheet);

        private static bool TryReadSheet(TextBox width, TextBox height, out (double Width, double Height, string Name) sheet)
        {
            sheet = default;
            const string message = "Lehe mõõt peab olema positiivne arv mm (nt 3000).";
            bool ok = InputFeedback.Number(width, out var w, message, v => v > 0, "mm")
                    & InputFeedback.Number(height, out var h, message, v => v > 0, "mm");
            if (!ok)
                return false;

            sheet = (w, h, $"{w:0}×{h:0} mm");
            return true;
        }

        private static bool TryReadOptionalSheet(CheckBox use, TextBox width, TextBox height, out (double Width, double Height, string Name)? sheet)
        {
            sheet = null;
            if (use.IsChecked != true)
            {
                InputFeedback.Clear(width);
                InputFeedback.Clear(height);
                return true;
            }
            if (!TryReadSheet(width, height, out var used))
                return false;
            sheet = used;
            return true;
        }

        /// <summary>Marks unreadable numbers while they are typed (the values are read again when used).</summary>
        private void HookNumberFieldFeedback()
        {
            TxtGap.TextChanged += (_, _) => TryReadGap(out _);
            TxtMargin.TextChanged += (_, _) => TryReadMargin(out _);
            foreach (var box in new[] { TxtSheetW, TxtSheetH, TxtSheetW2, TxtSheetH2, TxtSheetW3, TxtSheetH3 })
                box.TextChanged += (_, _) => ValidateSheetFields();
            TxtManualRotateStep.TextChanged += (_, _) => TryReadManualRotateStep(out _);
            TxtAllowedAngles.TextChanged += (_, _) =>
                InputFeedback.Show(TxtAllowedAngles, AngleRanges.TryParse(TxtAllowedAngles.Text, out _, out var error), error);
        }

        private void ValidateSheetFields()
        {
            TryParsePrimarySheet(out _);
            TryParseSecondarySheet(out _);
            TryParseThirdSheet(out _);
        }

        private bool IsManualRotateStep()
            => string.Equals((CbRotateStep?.SelectedItem as ComboBoxItem)?.Tag as string, "manual", StringComparison.OrdinalIgnoreCase);

        /// <summary>Manual rotation step 1–360°; checked (and marked) only while "manual" is selected.</summary>
        private bool TryReadManualRotateStep(out double step)
        {
            step = 0;
            if (!IsManualRotateStep())
            {
                InputFeedback.Clear(TxtManualRotateStep);
                return false;
            }
            return InputFeedback.Number(TxtManualRotateStep, out step, "Pööramissamm peab olema arv 1–360° (nt 15).",
                v => v >= 1 && v <= 360, "°");
        }

        // ─── Nesting ────────────────────────────────────────────────────────

        private async void BtnBuildNest_Click(object s, RoutedEventArgs e) => await RunNestForCurrentInputAsync(automatic: false);

        private async void BtnRebuildSelected_Click(object sender, RoutedEventArgs e)
        {
            if (_isBusy) return;
            var chosen = SheetsList.Items.OfType<SheetCardItem>().Select((item, index) => (item, index))
                .Where(x => x.item.Rebuild).Select(x => x.index).ToHashSet();
            if (chosen.Count == 0)
            {
                TxtStatus.Text = L("Märgi lehtede eelvaadetes vähemalt üks leht valikuga „Arvuta uuesti”. Mitme lehe detailid arvutatakse koos.",
                    "Tick Recalculate on at least one sheet preview. Parts from all selected sheets are packed together.");
                return;
            }
            _rebuildSelection = chosen;
            // Jüri 02.11: valitud lehtede uus arvutus on parema paigutuse katse – täis otsing, mitte kiire nesting.
            try { await RunNestForCurrentInputAsync(automatic: false, precise: true); }   // sama lõpuloogika kui automaatsel arvutusel
            finally { _rebuildSelection = null; }
        }

        private async Task BuildNestAsync()
        {
            if (_isBusy)
                return;

            var rows = SharedState.CalcRows;
            if (rows.Count == 0)
            {
                TxtStatus.Text = L("Impordi esmalt detailid Kalkulatsiooni lehelt.", "Import parts from Calculation first.");
                SetStatusKind(StatusKind.Warn);
                return;
            }

            // Masin, materjaligrupp ja mark ei mõjuta paigutust – neid nõuab eksport (TryEnsureExportReady). Nestinguks
            // peab olema teada vaid paksus (ridade paksus või Kalkulatsioonis valitud paksus), millest tuleb detailide vahe.
            if (!SpacingPolicyThickness().Known)
            {
                TxtStatus.Text = L("Detailide paksus on teadmata: vali Kalkulatsioonis paksus.",
                    "Part thickness is unknown: select the thickness in Calculation.");
                SetStatusKind(StatusKind.Error);
                return;
            }

            // 2.7.28: programm ei vali paksust ise, seega rida võib olla paksuseta (0). Lahendaja viskaks selle peale erindi
            // (ArgumentException), mis ei tohi kasutajani jõuda; operaator valib paksuse Kalkulatsioonis.
            if (HasRowsWithoutThickness())
            {
                TxtStatus.Text = RowsWithoutThicknessMessage();
                SetStatusKind(StatusKind.Error);
                return;
            }

            if (!TryParseParams(out double gap, out double margin, out var sheetOptions))
            {
                TxtStatus.Text = _lastParamsError ?? L("Kontrolli lehe parameetreid (punasega märgitud väljad).",
                    "Check the sheet settings (fields marked in red).");
                SetStatusKind(StatusKind.Error);
                return;
            }
            if (IsManualRotateStep() && !TryReadManualRotateStep(out _))
            {
                TxtStatus.Text = L("Pööramissamm peab olema arv 1–360°.", "Rotation step must be a number between 1° and 360°.");
                SetStatusKind(StatusKind.Error);
                return;
            }

            var acceptedSheets = _sheets;
            var selectedSheets = _rebuildSelection == null ? null : acceptedSheets.Where((sheet, index) => _rebuildSelection.Contains(index)).ToList();
            // 2.7.29 kontroll: recalculating chosen sheets runs with the layout's own rules; a TwinLine layout is not rebuilt for a machine that does not allow TwinLine.
            if (selectedSheets != null && StopForTwinLineMachine()) return;
            var parts = selectedSheets == null ? rows.Select(r => r.ToNormalizedPart()).ToList() : LayoutRebuild.Parts(selectedSheets);
            if (parts.Count == 0)
            {
                TxtStatus.Text = L("Paigutamiseks ei leitud sobiva mõõduga detaile.", "No suitably sized parts were found for nesting.");
                SetStatusKind(StatusKind.Error);
                return;
            }

            int rotationStepDeg = (int)GetRotateStepFromUi();
            bool trueShape = SharedState.Settings?.TrueShapeNesting ?? true;
            bool useHoles = SharedState.Settings?.UseHoleNesting ?? false;
            if (!AngleRanges.TryParse(TxtAllowedAngles?.Text, out var defaultAngles, out var angleError))
            {
                TxtStatus.Text = angleError;
                SetStatusKind(StatusKind.Error);
                return;
            }
            // 2.7.16 lõppkontroll (ptk 5.1): pärast parameetrite kontrolli, enne arvutust; „Tagasi” jätab nesti tegemata. Omanik on lehe
            // enda aken (aknata leht – Ui.Smoke, Nesting.Quality – läbib väravast ilma aknata).
            // 2.7.31: automaatne nesting (iga muudatuse järel) ei ava lõppkontrolli akent – see käib väljundite (eksport) juures.
            if (!_automaticRun && !FinestSteelCalculator.App.Wpf.Services.FinalCheckGate.Ensure(FinalCheckOwner, FinestSteelCalculator.Core.Models.FinalCheckTrigger.BuildNest))
                return;

            var rules = new NestRules(gap, margin, trueShape, useHoles, defaultAngles, AllowMirror: ChkAllowMirror?.IsChecked == true,
                TwinLine: TwinLineOn, TwinLineBeamMm: TwinLineBeamFromSettings(),
                // 2.7.30 (Jüri, answer 9): blank spacing field = every thickness with its own automatic spacing (each thickness is nested separately).
                AutomaticGapByThickness: string.IsNullOrWhiteSpace(TxtGap?.Text),
                // 2.7.31 (kiri p 3.1, 3.2): ladumise suund ja pikem külg piki lehte (peamise lehe suuna järgi).
                LayingDirection: SelectedLayingDirection(), LongSideAlongSheet: ChkLongSideAlong?.IsChecked == true,
                SheetLongAxisX: sheetOptions.Count == 0 || sheetOptions[0].Width >= sheetOptions[0].Height,
                StartCorner: SelectedStartCorner());   // Jüri 28.10: alguse nurk (vaikimisi alt vasak)
            if (selectedSheets != null && _layoutRules != null) rules = _layoutRules;
            _runningRules = rules;
            var (timeLimit, useFullTime) = GetTimeLimit();
            _cachedRotateStep = rotationStepDeg;
            if (SharedState.Settings != null)
                SharedState.Settings.RotationStepDeg = rotationStepDeg;

            _nestBuildCts?.Dispose();
            _nestBuildCts = new CancellationTokenSource();
            CancellationToken ct = _nestBuildCts.Token;
            _nestStopCts?.Dispose();
            _nestStopCts = new CancellationTokenSource();
            _intermediateCount = 0;
            _stopPressed = false;
            _inputChangedStop = false;
            IReadOnlyList<NestViolation> rejected = Array.Empty<NestViolation>();
            IReadOnlyList<NestSkippedPart> skipped = Array.Empty<NestSkippedPart>();

            // 2.7.17 (Jõudlus): selle jooksu piirid seadetest ja arvuti praegusest mälust (sama mälu, mida nesting-teenus ise
            // kasutaks, ka tööobjekti mälupiiriga), ümberjoonistuste vahe, elumärk ja tõendikaust.
            var settings = SharedState.Settings ?? new AppSettings();
            string lang = settings.Language == "en" ? "en" : "et";
            var (memoryPhysical, memoryFree, _) = FinestSteelCalculator.App.Wpf.Services.PerformanceApplier.NestMemory();
            var limits = FinestSteelCalculator.App.Wpf.Services.PerformanceApplier.NestLimits(settings);
            int heartbeatSeconds = PerformanceSettings.LogHeartbeatSeconds(settings);
            int keepFailedRuns = PerformanceSettings.FailedRunsKeep(settings);
            _minRedrawInterval = TimeSpan.FromMilliseconds(PerformanceSettings.RedrawMinIntervalMs(settings));
            string? logDirectory = null;
            try { logDirectory = AppLogger.LogDirectory; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException) { }
            string? failedRunDir = logDirectory == null ? null : NestRunReport.FailedRunDirFor(logDirectory, keepFailedRuns, DateTime.Now);
            int requiredCopies = parts.Sum(p => p.Quantity);

            // Jüri 02.11: kiire nesting (~10 s) või täis otsing („Täpsem nesting”, esimene nesting „Täpne”).
            bool quick = QuickRun;
            string mode = quick ? NestFirstModes.Quick : NestFirstModes.Full;
            // Jüri 02.11 (töövoog): leht on arvutuse ajal kasutatav – jooks töötab hetketõmmisel. Detailid (ToNormalizedPart: uued Part-objektid,
            // kogus kopeeritud; kontuurid vahetatakse real tervikuna, mitte kohapeal), lehed (TryParseParams), reeglid (record) ja pööramissamm on
            // loetud eespool; siin jäetakse meelde ka masin, paksus ja lehtede järjekord, mida tulemus lõpus kasutab (kasutaja võib neid vahepeal muuta).
            string runMachineId = SharedState.SelectedMachineId;
            double? runThicknessMm = SharedState.SelectedThicknessMm;
            string runPriorityTag = (CbSheetPriority.SelectedItem as ComboBoxItem)?.Tag as string ?? DefaultSheetPriority;
            bool keepSheetOrder = NormalizeSheetPriority(runPriorityTag) != DefaultSheetPriority;
            StartBusySession(quick ? L("Kiire nesting (~10 s)...", "Quick nesting (~10 s)...") : _preciseRun ? L("Täpsem nesting...", "Precise nesting...") : L("Arvutan paigutust...", "Calculating layout..."),
                NestRunStatus.BusySubtitle(null, lang), NestRunStatus.BudgetSeconds(quick, useFullTime, timeLimit));
            TxtStatus.Text = L("Arvutan nestingut...", "Calculating nesting...");
            SetStatusKind(StatusKind.Info);   // lähtestab ka hoiatuspaneeli

            // 2.7.17 (I1): üks plokk jooksu kohta – „RUN START #n” app.log-i ENNE arvutust (märgitakse ka seansi märgifaili: krahhi korral
            // teatab järgmine käivitus pooleli jäänud jooksust, I3), teenuse diagnostika „#n +t s …” ja finally-s „RUN END #n (tulemus)”.
            var runWatch = Stopwatch.StartNew();
            // Lehed logis mõõtudega: lisalehe nimi on ainult silt („Leht 4”), mõõt on olulisem.
            var sheetSizeTexts = sheetOptions.Select(o => NestRunReport.SheetSizeText(o.Width, o.Height)).ToList();
            int runNumber = SessionJournal.NestRunStart(NestRunReport.RunStartDetails(parts.Count, requiredCopies, sheetSizeTexts,
                gap, margin, rotationStepDeg, useHoles, useFullTime, timeLimit, _nestingService.GetType().Name, limits.ToLogLine(), heartbeatSeconds, failedRunDir, mode));
            string runEnd = "error";

            AppendNestLog($"RUN START #{runNumber} | {limits.ToLogLine()}");
            AppendNestLog(FormattableString.Invariant($"Start nesting | mode={mode} | parts={parts.Count} | gap={gap:0.###}{(TwinLineOn ? " (TwinLine)" : "")} | margin={margin:0.##} | rotate={rotationStepDeg} | sheets={string.Join(", ", sheetSizeTexts)}"));

            // Jüri 10.11 (jäägiladu): märkused, mis lisatakse tulemuse olekureale (eemaldatud laojääk, jäägikäigu mootoriviga, vana mootor).
            var runNotices = new List<string>();
            try
            {
                await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
                // Jüri 10.11 (jäägiladu, ülevaatus): Lehe formaatide laojäägid laoga kokku (teise töö võetud / kasutatud jääk välja), siis selle
                // jooksu jäägid (valitud lehtede ümberarvutusel ainult need, mida ülejäänud lehed ei kasuta).
                string stockNotice = await RefreshStockSheetsAsync();
                if (stockNotice.Length > 0) { runNotices.Add(stockNotice); AppendNestLog("Stock remnants: " + stockNotice); }
                var stockForRun = StockSheetsForRun(selectedSheets, acceptedSheets);
                if (stockForRun.Count > 0) AppendNestLog("Stock remnants first: " + string.Join(", ", stockForRun.Select(r => FormattableString.Invariant($"{r.Number} {r.Width:0}x{r.Height:0}"))));

                // Keep the accepted result visible for a repeat of the same production input.
                bool originMatches=SharedState.NestOrigin is { } origin && origin.MachineId==runMachineId
                    && origin.ThicknessMm==runThicknessMm;
                bool canRetain=selectedSheets==null && acceptedSheets.Count>0 && originMatches && await Task.Run(()=>
                    LayoutRebuild.MatchesInput(acceptedSheets,parts)
                    // Jüri 10.11: laojäägi leht peab olema selle jooksu jääk sama mõõduga (vähendatud või eemaldatud jääk = uus paigutus).
                    && acceptedSheets.All(sheet=>sheet.IsStockRemnant
                        ? stockForRun.Any(r=>r.Id==sheet.StockRemnantId && Math.Abs(r.Width-sheet.Width)<0.001 && Math.Abs(r.Height-sheet.Height)<0.001)
                        : sheetOptions.Any(option=>Math.Abs(option.Width-sheet.Width)<0.001 && Math.Abs(option.Height-sheet.Height)<0.001))
                    && NestValidator.Validate(acceptedSheets,rules).Count==0,ct)
                    // Ladumise suund ja „pikem külg” ei ole valideerimise osa: nende muutus peab paigutuse uuesti arvutama (ülevaatus 27.10).
                    && (_layoutRules==null || (_layoutRules.LayingDirection==rules.LayingDirection && _layoutRules.LongSideAlongSheet==rules.LongSideAlongSheet
                        && _layoutRules.StartCorner==rules.StartCorner))
                    // Jüri 10.11: lisatud või eemaldatud laojääk = uus paigutus (senine ei kasuta sama jääkide valikut).
                    && SameStockRemnants(acceptedSheets,stockForRun);
                _incumbentDuringRun=canRetain?acceptedSheets:null;
                IReadOnlyList<NestSheet> builtSheets = Array.Empty<NestSheet>();
                bool wasCancelled = false;
                NestOutcome? outcome = null;

                AppendNestLog($"Solver started. mirror={(rules.AllowMirror ? "all" : "per part")} angles={AngleRanges.Format(defaultAngles)} time={(useFullTime ? $"{timeLimit:0} s" : "auto")}");
                if (_nestingService is IAnytimeNestingService anytime)
                {
                    var progress = new Progress<NestProgress>(ShowIntermediate);
                    // Teenuse diagnostika (S7) tuleb töölõimedest: app.log ja nestingu logi on lõimekindlad.
                    void Diagnostics(string line)
                    {
                        string text = NestRunReport.DiagnosticsLine(runNumber, runWatch.Elapsed, line);
                        AppLogger.Log("Nesting", text);
                        AppendNestLog("diag " + text);
                    }
                    var nestRequest =
                        new NestRequest(parts, sheetOptions, rules, rotationStepDeg, timeLimit, useFullTime,
                            SharedState.Settings?.NestPatienceSeconds ?? NestRequest.DefaultPatienceSeconds)
                        {
                            Diagnostics = Diagnostics,
                            FailedRunDir = failedRunDir,
                            SolverMemoryLimitMb = limits.MemoryLimitMb,
                            SolverPriority = limits.PriorityClass,
                            SolverAffinityMask = limits.AffinityMask,
                            HeartbeatSeconds = heartbeatSeconds,
                            // 2.7.27 (L9): an order the user chose ("Peamine esimesena", "Väikseim esimesena") reaches the engine as it
                            // is; otherwise the service gives the engine the largest sheet first.
                            KeepSheetOrder = keepSheetOrder,
                            Quick = quick,   // Jüri 02.11
                        };
                    // Jüri 10.11 (jäägiladu): Lehe formaatidesse lisatud laojäägid enne täislehti – iga jääk üks kord (RemnantFirstNesting).
                    outcome = stockForRun.Count == 0
                        ? await anytime.NestAsync(nestRequest, progress, _nestStopCts.Token, ct)
                        : await RemnantFirstNesting.NestAsync(anytime, nestRequest, stockForRun, progress, _nestStopCts.Token, ct);
                    CancelPendingProgress();
                    runNotices.AddRange(outcome.Notices);
                    builtSheets = outcome.Sheets;
                    wasCancelled = outcome.Stopped;
                    rejected = outcome.Removed;
                    skipped = outcome.Skipped;
                    rules = outcome.Rules ?? rules;
                    AppendNestLog(FormattableString.Invariant($"Solver finished ({outcome.EngineName}). Sheets={builtSheets.Count} stopped={outcome.Stopped} rejected={rejected.Count} skipped={skipped.Sum(x => x.Quantity)} time={outcome.Elapsed.TotalSeconds:0.0}s"));
                    if (!string.IsNullOrEmpty(outcome.Stage)) AppendNestLog("Result: " + outcome.Stage);
                    foreach (var v in rejected) AppendNestLog("Rejected by validator: " + v.Message);
                    foreach (var x in skipped) AppendNestLog($"Not nested ({x.Reason}): {x.Part.Name} ×{x.Quantity} – {x.Message}");
                }
                else
                {
                    if (stockForRun.Count > 0)
                        runNotices.Add(L("Laojääke selles nestingus ei kasutatud (see nestingu mootor ei toeta neid).", "Stock remnants were not used in this nesting (this nesting engine does not support them)."));
                    builtSheets = sheetOptions.Count == 1
                        ? await _nestingService.BuildNestAsync(parts, sheetOptions[0].Width, sheetOptions[0].Height,
                            gap, margin, ct, rotationStepDeg, trueShape, useHoles)
                        : await _nestingService.BuildNestMultiAsync(parts, sheetOptions,
                            gap, margin, ct, rotationStepDeg, trueShape, useHoles);
                    AppendNestLog($"Solver finished. Sheets={builtSheets.Count}");
                    wasCancelled = ct.IsCancellationRequested;
                }

                // 2.7.17 (I2): miks tulemus on tühi või poolik – teenuse põhjus; „peatatud” ainult siis, kui kasutaja vajutas Stopp.
                var endReason = NestRunReport.ReasonOf(outcome?.EndReason ?? NestEndReason.None, wasCancelled, _stopPressed);
                // Jüri 02.11 (töövoog): automaatne uus arvutus (sisend muutus) peatab teenuse sama märgiga nagu Stopp – see ei ole kasutaja Stopp:
                // olek „Muudatus – arvutan uuesti…” (Info, parem paan ei vaheta vahekaarti), logis „restart (input changed)”.
                var stopCause = NestRunStatus.CauseOf(_stopPressed, _inputChangedStop);
                bool inputRestart = NestRunStatus.IsInputRestart(outcome?.EndReason ?? NestEndReason.None, wasCancelled, stopCause);
                string reasonLog = NestRunStatus.ReasonLogText(endReason, inputRestart);
                string causeNote = NestRunStatus.CauseLogNote(stopCause);
                if (endReason != NestEndReason.None || inputRestart)
                {
                    AppendNestLog($"End reason: {reasonLog}{causeNote}"
                        + (string.IsNullOrWhiteSpace(outcome?.EndReasonText) ? string.Empty : " – " + outcome!.EndReasonText)
                        + (outcome?.SolverExitCode is { } exit ? " | exit code " + NestRunReport.ExitCodeText(exit) : string.Empty));
                    if (!string.IsNullOrWhiteSpace(outcome?.SolverErrorTail))
                        AppendNestLog("Engine stderr (last lines): " + NestRunReport.OneLine(outcome!.SolverErrorTail, 2000));
                }
                string memoryAdvice = endReason == NestEndReason.MemoryLimit
                    ? PerformanceSettings.MemoryLimitAdvice(settings, limits.MemoryLimitBytes, memoryFree, lang)
                    : string.Empty;
                string evidence = failedRunDir != null && Directory.Exists(failedRunDir)
                    ? L($" Tõendid: Logid\\{System.IO.Path.GetFileName(failedRunDir)}.", $" Evidence: Logs\\{System.IO.Path.GetFileName(failedRunDir)}.")
                    : string.Empty;

                // Reasons other than the stop itself (bad outline, no fitting sheet) are shown in every branch; an engine error that
                // the run's own reason already names (memory limit, engine exit, unreadable result) is not repeated per part.
                var notStopReasons = skipped.Where(x => x.Reason != NestSkipReason.TimeBudget
                    && !(x.Reason == NestSkipReason.EngineError && NestRunReport.CoversEngineErrors(endReason))).ToList();
                if ((builtSheets == null || builtSheets.Count == 0) && (wasCancelled || endReason != NestEndReason.None) && inputRestart)
                {
                    SetStatus(NestRunStatus.RestartStatusText(lang), StatusKind.Info);
                    AppendNestLog($"No layout | reason={reasonLog}{causeNote} | the run is started again with the changed input");
                    AppLogger.Log("Nesting", "BuildNest: no layout yet – restart (input changed)");
                    runEnd = "restart (input changed) – no layout yet";
                    return;
                }
                if ((builtSheets == null || builtSheets.Count == 0) && (wasCancelled || endReason != NestEndReason.None))
                {
                    // Jüri 02.11: ajalimiidi tekst ütleb, kui kaua otsiti ja mida teha – „vali pikem aeg” ainult siis, kui pikemat saab valida.
                    var noLayout = new NestRunReport.NoLayoutContext((outcome?.Elapsed ?? runWatch.Elapsed).TotalSeconds, quick,
                        !useFullTime || timeLimit >= NestRequest.MaxTimeLimitSeconds - 0.5);
                    TxtStatus.Text = NestRunReport.EmptyResultText(endReason, outcome?.EndReasonText, outcome?.SolverExitCode, outcome?.SolverErrorTail,
                            sheetOptions.Count, memoryAdvice, lang, noLayout)
                        + (notStopReasons.Count > 0 ? L(" Paigutamata: ", " Unplaced: ") + DescribeSkipped(notStopReasons) : string.Empty)
                        + evidence;
                    SetStatusKind(endReason is NestEndReason.TimeLimit or NestEndReason.UserStop ? StatusKind.Warn : StatusKind.Error);
                    _runFailure = endReason == NestEndReason.UserStop ? NestStaleKind.Stopped : NestStaleKind.NoLayout;
                    AppendNestLog($"No layout | reason={endReason} | {TxtStatus.Text}");
                    if (_stopPressed)
                        AppendNestLog("Cancelled by user.");
                    AppLogger.Log("Nesting", $"BuildNest: no layout – reason={endReason}{causeNote}: {TxtStatus.Text}");
                    runEnd = $"no layout – {endReason}{(outcome?.SolverExitCode is { } code ? ", exit code " + NestRunReport.ExitCodeText(code) : string.Empty)}";
                    return;
                }


                // Treat a missing solver result as an empty result, never as a nullable candidate.
                builtSheets ??= Array.Empty<NestSheet>();
                if(canRetain && !await Task.Run(()=>LayoutRebuild.CanReplace(acceptedSheets,builtSheets,rules),ct))
                {
                    if (inputRestart)
                    {
                        // Jüri 02.11: sisend muutus – senine paigutus jääb ekraanile kuni uue arvutuseni (Info, vahekaarti ei vahetata).
                        SetStatus(NestRunStatus.RestartStatusText(lang), StatusKind.Info);
                        AppendNestLog($"Stopped | reason={reasonLog}{causeNote} | incumbent kept until the new run");
                        runEnd="restart (input changed): incumbent retained";
                    }
                    else
                    {
                        TxtStatus.Text=L("Uus katse ei parandanud paigutust. Senine täielik paigutus ja kasulik jääk jäeti alles.",
                            "The new attempt did not improve the layout. The previous complete layout and reusable remnant were retained.");
                        SetStatusKind(StatusKind.Warn);
                        runEnd="incumbent retained: candidate incomplete or worse";
                    }
                    UpdateStats(rows.Sum(r=>r.Quantity));
                    _runProducedLayout=true;   // senine paigutus vastab praegusele sisendile (MatchesInput, lehed, reeglid)
                    return;
                }
                if (selectedSheets != null)
                {
                    var selection = _rebuildSelection;
                    if (selection == null || selection.Count == 0)
                    {
                        TxtStatus.Text = L("Lehtede valik puudub. Senised lehed jäeti alles.",
                            "Sheet selection is missing. Existing sheets were kept.");
                        runEnd = "selected rebuild rejected; selection missing";
                        return;
                    }
                    if (!await Task.Run(() => LayoutRebuild.CanReplace(selectedSheets, builtSheets, rules), ct))
                    {
                        TxtStatus.Text = L("Uus paigutus ei olnud täielik või kulutas rohkem materjali/lehti. Senised lehed jäeti alles.",
                            "The new layout was incomplete or used more material/sheets. Existing sheets were kept.");
                        AppendNestLog("Selected rebuild rejected; original sheets retained.");
                        runEnd = "selected rebuild rejected; originals retained";
                        return;
                    }
                    var merged = new List<NestSheet>();
                    int first = selection.Min();
                    for (int index = 0; index < acceptedSheets.Count; index++)
                    {
                        if (index == first) merged.AddRange(builtSheets);
                        if (!selection.Contains(index)) merged.Add(acceptedSheets[index]);
                    }
                    for (int index = 0; index < merged.Count; index++) merged[index].Index = index;
                    builtSheets = merged;
                }
                _sheets = builtSheets ?? Array.Empty<NestSheet>();
                _runProducedLayout = _sheets.Count > 0;
                if (SheetsList.ItemsSource is List<SheetCardItem> oldCards)
                    foreach (var card in oldCards) card.Rebuild = false;
                _layoutRules = rules;
                SharedState.NestSheets = _sheets;
                // 2.7.16 lõppkontroll H11: nesti hetke masin ja paksus (võrdlus hilisema valikuga). Lahendaja võib katkestuseta anda
                // 0 lehte (ükski detail ei mahu) – tühjal loendil päritolu ei ole (sama reegel kui SharedState.NestSheets omistusel).
                // Jüri 02.11: jooksu alguse masin ja paksus (kasutaja võis neid arvutuse ajal muuta – siis tuleb uus arvutus).
                SharedState.NestOrigin = _sheets.Count > 0 ? new NestOrigin(_sheets, runMachineId, runThicknessMm) : null;
                // TryParseParams keeps the user's original sheet order in SharedState.
                SharedState.SheetPriorityMode = runPriorityTag;

                _currentSheetIdx = 0;
                _selected = null;
                _zoomFactor = 1.0;
                TxtZoom.Text = "100%";

                UpdateStats(rows.Sum(r => r.Quantity));
                RefreshSheetList();
                RefreshAvailablePartsTray();
                await Dispatcher.InvokeAsync(() => DrawSheet(0), System.Windows.Threading.DispatcherPriority.Render);

                int sheetCount = _sheets.Sum(s2 => Math.Max(1, s2.RepeatCount));
                int partCount = _sheets.Sum(s2 => s2.PlacedParts.Count * Math.Max(1, s2.RepeatCount));
                string remnant = TailRemnantText();
                if (wasCancelled && inputRestart)
                {
                    // Parim seni leitud paigutus jääb ekraanile, kuid see on vana sisendiga: kohe tuleb uus arvutus (ei ole ajakohane).
                    SetStatus(NestRunStatus.RestartStatusText(lang), StatusKind.Info);
                    AppendNestLog($"Stopped | reason={reasonLog}{causeNote} | showing best partial result until the new run | totalSheets={sheetCount} | placedParts={partCount}");
                    runEnd = $"restart (input changed): {sheetCount} sheets, {partCount}/{requiredCopies} parts";
                }
                else if (wasCancelled)
                {
                    TxtStatus.Text = NestRunReport.StoppedLead(endReason, lang)
                        + L($": {sheetCount} leht(e), {partCount}/{parts.Sum(p => p.Quantity)} detaili", $": {sheetCount} sheets, {partCount}/{parts.Sum(p => p.Quantity)} parts")
                        + (remnant.Length > 0 ? " · " + remnant : string.Empty)
                        + (notStopReasons.Count > 0 ? L(". Paigutamata: ", ". Unplaced: ") + DescribeSkipped(notStopReasons) : string.Empty)
                        + (memoryAdvice.Length > 0 ? ". " + memoryAdvice : string.Empty);
                    SetStatusKind(StatusKind.Warn);
                    AppendNestLog($"Stopped | reason={endReason}{causeNote} | showing best partial result | totalSheets={sheetCount} | placedParts={partCount}");
                    runEnd = $"stopped – {endReason}{causeNote}: {sheetCount} sheets, {partCount}/{requiredCopies} parts";
                }
                else if (partCount < parts.Sum(p => p.Quantity))
                {
                    // 2.7.17 (U5): põhjus üks kord koos arvu ja esimeste nimedega (DescribeUnplaced), mitte iga detaili järel;
                    // kõik nimed koos põhjusega lähevad nestingu logisse.
                    var missing = MissingParts(parts, _sheets, skipped);
                    TxtStatus.Text = L($"Osaline paigutus: {partCount}/{parts.Sum(p => p.Quantity)} detaili. Paigutamata: ",
                            $"Partial layout: {partCount}/{parts.Sum(p => p.Quantity)} parts. Unplaced: ")
                        + DescribeUnplaced(missing)
                        + (memoryAdvice.Length > 0 ? ". " + memoryAdvice : string.Empty);
                    SetStatusKind(StatusKind.Error);
                    AppendNestLog(TxtStatus.Text);
                    if (missing.Count > 1)
                        AppendNestLog("Unplaced (all): " + string.Join("; ", missing.Select(p => p.Reason != null ? $"{p.Name} ×{p.Quantity} – {p.Reason}" : $"{p.Name} ×{p.Quantity}")));
                    runEnd = $"partial – {sheetCount} sheets, {partCount}/{requiredCopies} parts{(endReason != NestEndReason.None ? ", " + endReason : string.Empty)}";
                }
                else
                {
                    TxtStatus.Text = L($"Valmis – {sheetCount} leht(e), {partCount} detaili paigutatud",
                                       $"Done – {sheetCount} sheets, {partCount} parts placed") +
                                     (remnant.Length > 0 ? " · " + remnant : string.Empty) +
                                     (sheetOptions.Count > 1 ? L($" · {sheetOptions.Count} lehesuurust", $" · {sheetOptions.Count} sheet sizes") : string.Empty) +
                                     $" · {FinestSteelCalculator.App.Wpf.Services.UiLanguage.Translate(SharedState.GetSheetPriorityLabel(runPriorityTag), SharedState.Settings?.Language)}";
                    SetStatusKind(StatusKind.Ok);
                    AppendNestLog($"Done | totalSheets={sheetCount} | placedParts={partCount} | {remnant}");
                    runEnd = $"done – {sheetCount} sheets, {partCount}/{requiredCopies} parts";
                    // 2.7.17 (F1): põhiotsing ebaõnnestus (mälupiir, mootori viga) ja teenus päästis töö komplekti kordamisega – tulemus on kehtiv,
                    // kuid võib olla halvem kui täisotsingul; roheline „Valmis” üksi oleks seda varjanud (põhjus oli ainult logis).
                    var rescuedFrom = outcome?.RescuedFrom ?? NestEndReason.None;
                    string rescueNote = NestRunReport.RescueNote(rescuedFrom, lang);
                    if (rescueNote.Length > 0)
                    {
                        TxtStatus.Text = NestRunReport.AppendNote(TxtStatus.Text, rescueNote);
                        SetStatusKind(StatusKind.Warn);
                        AppendNestLog("Rescued: " + NestRunReport.RescueLogText(rescuedFrom));
                        runEnd += ", " + NestRunReport.RescueLogText(rescuedFrom);
                    }
                }
                if (rejected.Count > 0)
                {
                    TxtStatus.Text += L($" · Kontroll eemaldas {rejected.Count} detaili (vahe/kattumine/nurk), vt logi.",
                        $" · Validation removed {rejected.Count} parts (spacing/overlap/angle); see log.");
                    SetStatusKind(StatusKind.Error);
                    runEnd += $", validator removed {rejected.Count}";
                }
                if (evidence.Length > 0)
                    TxtStatus.Text = NestRunReport.AppendNote(TxtStatus.Text, evidence);
                // Jüri 10.11 (jäägiladu): märkused olekureale; muidu roheline „Valmis” muutub hoiatuseks.
                foreach (var note in runNotices.Distinct())
                    TxtStatus.Text = NestRunReport.AppendNote(TxtStatus.Text, note);
                if (runNotices.Count > 0 && !wasCancelled && partCount >= parts.Sum(p => p.Quantity) && rejected.Count == 0)
                    SetStatusKind(StatusKind.Warn);
                foreach (var s3 in _sheets)
                    AppLogger.Log("Nesting", $"Sheet #{s3.Index + 1}: {s3.Width:0}x{s3.Height:0}, placed={s3.PlacedParts.Count}, repeat={Math.Max(1, s3.RepeatCount)}, util={s3.UtilPct:0.0}%");
            }
            catch (OperationCanceledException)
            {
                TxtStatus.Text = L("Nesting peatati.", "Nesting stopped.");
                SetStatusKind(StatusKind.Warn);
                _runFailure = NestStaleKind.Stopped;
                // 2.7.17 (I2): „Cancelled by user.” ainult siis, kui kasutaja vajutas Stopp; muidu loobuti jooksust (leht/programm sulgus).
                AppendNestLog(_stopPressed ? "Cancelled by user." : "Cancelled: the run was abandoned (page or program closing), Stop was not pressed.");
                AppLogger.Log("Nesting", _stopPressed ? "BuildNest cancelled by user" : "BuildNest cancelled (abandoned, Stop not pressed)");
                runEnd = _stopPressed ? "cancelled by user" : "cancelled (abandoned)";
            }
            catch (Exception ex)
            {
                TxtStatus.Text = L("Viga: ", "Error: ") + ex.Message;
                SetStatusKind(StatusKind.Error);
                _runFailure = NestStaleKind.Error;
                AppendNestLog($"ERROR | {ex}");
                AppLogger.LogException("Nesting", ex, "BuildNest failed");
                FinestSteelCalculator.App.Wpf.Services.UsageTelemetry.Error(ex, "nesting");
                runEnd = $"error – {ex.GetType().Name}: {NestRunReport.OneLine(ex.Message, 300)}";
            }
            finally
            {
                // Üks tekst kolmele kohale (seansi märgifail, app.log, nestingu logi), aeg kultuurist sõltumatult: nestingu logi kirjutas
                // et-EE kultuuris „1,9 s”, app.log „1.9 s”.
                string runEndText = string.Create(CultureInfo.InvariantCulture, $"{runEnd}, {runWatch.Elapsed.TotalSeconds:0.0} s");
                SessionJournal.NestRunEnd(runEndText);
                AppendNestLog($"RUN END #{runNumber} ({runEndText})");
                // Jüri 28.10 kasutusandmed: kestus ja ainult tulemuse liik (done / partial / stopped / error …), mitte detailide nimed.
                FinestSteelCalculator.App.Wpf.Services.UsageTelemetry.Timing("nesting", runWatch.Elapsed.TotalMilliseconds,
                    FinestSteelCalculator.Infrastructure.Feedback.UsagePrivacy.OutcomeKind(runEnd) + $", {requiredCopies} tk");
                EndBusySession();
                _nestBuildCts?.Dispose();
                _nestBuildCts = null;
                // Ebaõnnestunud jooksude tõendikaustad: alles jääb perf_failed_runs_keep uusimat (taustal, ei viska). 0 = uusi ei salvestata,
                // olemasolevaid ei kustutata (varem kustus siis iga jooksu järel kõik varasemad tõendid).
                if (logDirectory != null && keepFailedRuns > 0)
                {
                    string dir = logDirectory;
                    _ = Task.Run(() =>
                    {
                        var removed = NestRunReport.PruneFailedRuns(dir, keepFailedRuns);
                        if (removed.Count > 0)
                            AppLogger.Log("Nesting", $"Removed {removed.Count} old failed-run evidence folder(s) (keep {keepFailedRuns}): {string.Join(", ", removed)}");
                    });
                }
            }
        }

        private void SetBusy(bool isBusy, string? title = null, string? sub = null)
        {
            _isBusy = isBusy;

            if (BusyOverlay != null)
            {
                BusyOverlay.Visibility = isBusy ? Visibility.Visible : Visibility.Collapsed;
                BusyOverlay.IsHitTestVisible = isBusy;
            }

            if (title != null && TxtBusyTitle != null)
                TxtBusyTitle.Text = title;
            if (sub != null && TxtBusySub != null)
                TxtBusySub.Text = sub;

            BtnBuildNest.IsEnabled = !isBusy;
            BtnImportDxfToNest.IsEnabled = !isBusy;
            BtnClear.IsEnabled = !isBusy;
            BtnRebuildSelected.IsEnabled = !isBusy;
            SyncRebuildAll();
            BtnPrevSheet.IsEnabled = _sheets.Count > 0;
            BtnNextSheet.IsEnabled = _sheets.Count > 0;
            if (BtnStopNest != null) BtnStopNest.IsEnabled = isBusy;
            if (BtnOpenNestLogFolder != null) BtnOpenNestLogFolder.IsEnabled = isBusy || !string.IsNullOrWhiteSpace(_activeNestLogFile);
            UpdatePreciseNestButton();   // Jüri 02.11
            UpdateAutoNestState();       // Jüri 02.11 (töövoog): märgi tekst ja „Arvuta uuesti” märgil/olekupaneelis (arvutuse ajal peidus)
        }

        /// <param name="budgetSeconds">Jüri 02.11: ajaeelarve edenemisriba jaoks (<see cref="NestRunStatus.BudgetSeconds"/>); null = määramata riba.</param>
        private void StartBusySession(string title, string sub, double? budgetSeconds = null)
        {
            EnsureNestLogFile();
            _busyBudgetSeconds = budgetSeconds;
            ShowStopButtonState(hasLayout: false, 0, 0);
            if (BusyDim != null) BusyDim.Visibility = Visibility.Visible;
            SetBusy(true, title, sub);
            _busyStopwatch?.Stop();
            _busyStopwatch = Stopwatch.StartNew();

            if (_busyTimer == null)
            {
                _busyTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
                _busyTimer.Tick += BusyTimer_Tick;
            }

            _busyTimer.Start();
            UpdateBusyUi();
        }

        private void EndBusySession()
        {
            CancelPendingProgress();
            _incumbentDuringRun=null;
            _intermediateCount = 0;
            _busyBudgetSeconds = null;
            if (BusyDim != null) BusyDim.Visibility = Visibility.Visible;
            if (BusyCard != null)
            {
                BusyCard.HorizontalAlignment = HorizontalAlignment.Center;
                BusyCard.VerticalAlignment = VerticalAlignment.Center;
                BusyCard.Margin = new Thickness(0);
            }
            if (TxtBusyBest != null) { TxtBusyBest.Text = string.Empty; TxtBusyBest.Visibility = Visibility.Collapsed; }
            _busyTimer?.Stop();
            _busyStopwatch?.Stop();
            _busyStopwatch = null;
            SetBusy(false);
        }

        private void BusyTimer_Tick(object? sender, EventArgs e)
        {
            if (!_isBusy)
                return;
            // Jüri 02.11: alapealkiri ei vaheta enam üldisi lauseid – see näitab teenuse tegelikku etappi (ShowIntermediate); siin aeg ja riba.
            UpdateBusyUi();
        }

        private void UpdateBusyUi()
        {
            var elapsed = _busyStopwatch?.Elapsed ?? TimeSpan.Zero;
            if (TxtBusyElapsed != null)
            {
                TxtBusyElapsed.Text = elapsed.TotalMinutes >= 1
                    ? L($"Aeg: {elapsed.Minutes} min {elapsed.Seconds} s", $"Time: {elapsed.Minutes} min {elapsed.Seconds} s")
                    : L($"Aeg: {elapsed.Seconds} s", $"Time: {elapsed.Seconds} s");
            }
            // Jüri 02.11: määratud riba ajaeelarve järgi, kui see on teada (kiire nesting, valitud „Arvutusaeg”); muidu (automaatne aeg või
            // eelarve ületatud – teenus ootab veel esimest paigutust) määramata riba.
            if (BusyProgress != null)
            {
                double? fraction = NestRunStatus.ProgressFraction(elapsed, _busyBudgetSeconds);
                BusyProgress.IsIndeterminate = fraction == null;
                if (fraction is { } f) BusyProgress.Value = f;
            }

            if (TxtBusyLogPath != null)
            {
                if (!string.IsNullOrWhiteSpace(_activeNestLogFile))
                {
                    var fileName = System.IO.Path.GetFileName(_activeNestLogFile);
                    TxtBusyLogPath.Text = $"Logi: {fileName}";
                }
                else
                {
                    TxtBusyLogPath.Text = "Logi: valmistun...";
                }
            }
        }

        private string EnsureNestLogFile()
        {
            if (!string.IsNullOrWhiteSpace(_activeNestLogFile))
                return _activeNestLogFile;

            // 2.7.17: sama kaust mis app.log (AppLogger.LogDirectory = %LOCALAPPDATA%\FinestSteelCalculator\Logs; testid suunavad selle ajutisse kausta).
            string logDir = AppLogger.LogDirectory;
            _activeNestLogFile = System.IO.Path.Combine(logDir, $"nesting_{DateTime.Now:yyyyMMdd_HHmmss}.log");
            File.AppendAllText(_activeNestLogFile, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] Log started{Environment.NewLine}");
            return _activeNestLogFile;
        }

        private void AppendNestLog(string message)
        {
            try
            {
                string path = EnsureNestLogFile();
                lock (_nestLogLock)
                {
                    File.AppendAllText(path, $"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}");
                }
            }
            catch
            {
                // jätame vaikseks, et logging ise nestingut ei rikuks
            }
        }

        private void BtnStopNest_Click(object s, RoutedEventArgs e) => RequestUserStop();

        /// <summary>Kasutaja peatab (nupp „Katkesta” / „Kasuta parimat”, Esc): parim kontrollitud paigutus jääb alles. False, kui arvutust ei käi.</summary>
        private bool RequestUserStop()
        {
            if (!_isBusy)
                return false;

            if (TxtBusyTitle != null)
                TxtBusyTitle.Text = L("Peatan arvutust...", "Stopping the calculation...");
            if (TxtBusySub != null)
                TxtBusySub.Text = _busyHasLayout
                    ? L("Lõpetan ja jätan alles parima kontrollitud paigutuse.", "Finishing and keeping the best verified layout.")
                    : L("Katkestan – ekraanil olev paigutus jääb alles.", "Cancelling – the layout on screen stays as it is.");
            AppendNestLog("Stop requested by user (keep best).");
            _stopPressed = true;
            _nestStopCts?.Cancel();
            return true;
        }

        /// <summary>Jüri 02.11: peatamisnupp „Katkesta” enne esimest paigutust, siis „Kasuta parimat (87/143 tk)” elava loenduriga.</summary>
        private void ShowStopButtonState(bool hasLayout, int placed, int required)
        {
            _busyHasLayout = hasLayout;
            if (TxtStopNest != null) TxtStopNest.Text = NestRunStatus.StopButtonText(hasLayout, placed, required, UiLang);
            if (BtnStopNest != null) BtnStopNest.ToolTip = NestRunStatus.StopButtonToolTip(hasLayout, UiLang);
        }

        private void BtnOpenNestLogFolder_Click(object s, RoutedEventArgs e)
        {
            try
            {
                string path = EnsureNestLogFile();
                string? dir = Directory.Exists(path) ? path : System.IO.Path.GetDirectoryName(path);
                if (string.IsNullOrWhiteSpace(dir))
                    return;

                Process.Start(new ProcessStartInfo
                {
                    FileName = dir,
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                TxtStatus.Text = $"Logikausta avamine ebaõnnestus: {ex.Message}";
                SetStatusKind(StatusKind.Error);
            }
        }

        private void BtnClear_Click(object s, RoutedEventArgs e)
        {
            _sheets = Array.Empty<NestSheet>();
            _layoutRules = null;
            // 2.7.16: tühjendatud nest ei tohi jääda SharedState'i (lõppkontroll, Kalkulatsiooni Excel, olekuriba näeksid vana nesti);
            // tühja loendi omistus kustutab ka NestOrigin-i (SharedState.NestSheets omistuse reegel).
            SharedState.NestSheets = _sheets;
            _selected = null;
            _currentSheetIdx = 0;
            NestCanvas.Children.Clear();
            NestCanvas.Width = NestCanvas.Height = 0;
            _ignoreSelChange = true;
            SheetsList.ItemsSource = null;
            _ignoreSelChange = false;
            SelInfoBar.Visibility = Visibility.Collapsed;
            TxtStatus.Text = L("Nesting tühjendatud.", "Nesting cleared.");
            SetStatusKind(StatusKind.Info);   // lähtestab ka hoiatuspaneeli
            TxtStatParts.Text = TxtStatSheets.Text = "0";
            UpdateActiveSheetSummary();
            TxtStatScrapTotal.Text = TxtStatArea.Text = TxtStatRotStep.Text = "—";
            TxtStatPartArea.Text = "—";
            TxtStatArea.ToolTip = null;
            ScrapBar.Width = 0;
            UpdateConsumptionStats();   // kiri v2: kulu, jääk, praak „—”
            TxtStatHumanFactor.Text = "—";
            TxtStatHumanFactor.ToolTip = LblStatHumanFactor.ToolTip = null;
            UpdateSummaryRow();
            TxtSheetNav.Text = "0/0";
            AppLogger.Log("Nesting", "Nest view cleared.");
            RefreshAvailablePartsTray();
        }

        // ─── Manual tools ────────────────────────────────────────────────────

        private void Page_PreviewKeyDown(object s, KeyEventArgs e)
        {
            // Jüri 02.11 (töövoog): F5 arvuta uuesti, Ctrl+F5 / Shift+F5 „Täpsem nesting”, Esc peatab arvutuse (NestPage.Arvutus.cs).
            if (HandleNestShortcut(e)) return;
            if (InputKeys.IsTypingText(e.OriginalSource) || InputKeys.IsTypingText(Keyboard.FocusedElement)) return;
            // Let input controls retain their own arrow selection; layout navigation applies to the drawing/page.
            if (Keyboard.FocusedElement is ComboBox || Keyboard.FocusedElement is ComboBoxItem) return;
            if (Keyboard.Modifiers != ModifierKeys.None) return;
            if (e.Key is Key.Left or Key.PageUp)
            { if (_currentSheetIdx > 0) GotoSheet(_currentSheetIdx - 1); e.Handled = true; }
            else if (e.Key is Key.Right or Key.PageDown)
            { if (_currentSheetIdx < _sheets.Count - 1) GotoSheet(_currentSheetIdx + 1); e.Handled = true; }
        }

        private double GetRotateStepFromUi()
        {
            if (CbRotateStep?.SelectedItem is ComboBoxItem item)
            {
                var tag = item.Tag as string;
                if (string.Equals(tag, "manual", StringComparison.OrdinalIgnoreCase))
                {
                    if (TryReadManualRotateStep(out var manualValue))
                        return manualValue;
                }
                else if (double.TryParse(tag, NumberStyles.Any, CultureInfo.InvariantCulture, out var comboValue) && comboValue > 0)
                {
                    return comboValue;
                }

                var text = (item.Content?.ToString() ?? string.Empty).Replace("°", string.Empty);
                if (double.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out var textValue) && textValue > 0)
                    return Math.Max(1, Math.Min(360, textValue));
            }

            int step = SharedState.Settings?.RotationStepDeg is > 0 ? SharedState.Settings.RotationStepDeg : (int)_cachedRotateStep;
            return Math.Max(1, Math.Min(360, step > 0 ? step : 45));
        }

        private double GetRotateStep()
        {
            if (!Dispatcher.CheckAccess())
                return NormalizeRotateStep(_cachedRotateStep > 0 ? _cachedRotateStep : SharedState.Settings.RotationStepDeg);

            double step = 45;
            if (CbRotateStep.SelectedItem is ComboBoxItem item)
            {
                var tag = (item.Tag ?? item.Content)?.ToString()?.Trim();
                if (string.Equals(tag, "manual", StringComparison.OrdinalIgnoreCase))
                {
                    // Vigane samm on punane; RotateSelected ja arvutus ei kasuta siis 45° asendust.
                    step = TryReadManualRotateStep(out var manual) ? manual : 45;
                }
                else if (!double.TryParse(tag?.Replace("°", string.Empty), NumberStyles.Float, CultureInfo.InvariantCulture, out step))
                {
                    step = TryParseNumber(item.Content?.ToString()?.Replace("°", string.Empty) ?? "45", 45);
                }
            }
            else
            {
                step = SharedState.Settings.RotationStepDeg;
            }

            _cachedRotateStep = NormalizeRotateStep(step);
            return _cachedRotateStep;
        }

        private static double NormalizeRotateStep(double step)
        {
            if (double.IsNaN(step) || double.IsInfinity(step) || step <= 0)
                return 45;
            if (step > 180)
                return 180;
            return step;
        }

        private static (double Width, double Height) GetBasePartSize(PlacedPart placed) => GetBasePartSize(placed.Part);

        /// <summary>Rules the page fields describe now (true shape, per-part holes, gap, angles, mirror), as the next nest uses them.</summary>
        private NestRules CurrentRules(double? gap = null)
        {
            var angles = AngleRanges.ParseOrAll(TxtAllowedAngles?.Text);
            return new NestRules(gap ?? CurrentGap(), TryParseNumber(TxtMargin.Text, 10),
                SharedState.Settings?.TrueShapeNesting ?? true, SharedState.Settings?.UseHoleNesting ?? false, angles,
                AllowMirror: ChkAllowMirror?.IsChecked == true, TwinLine: TwinLineOn, TwinLineBeamMm: TwinLineBeamFromSettings());
        }

        /// <summary>Rules for manual edits: the ones the shown layout was built with, so a moved, rotated, duplicated or added
        /// part obeys the same gap, margin, angles, holes and mirror permission as the rest of the sheet. Only before any nest
        /// (or after Tühjenda) the fields are read, and then an unreadable field stops the edit.</summary>
        private bool TryGetEditRules(out NestRules rules, bool angles = false)
        {
            if (_isBusy) { rules = null!; return false; }
            if (StopForTwinLineMachine()) { rules = null!; return false; }
            if (_layoutRules != null)
            {
                rules = _layoutRules;
                return true;
            }
            rules = null!;
            if (!TryReadManualRules(out var requestedGap, out _, angles))
                return false;
            rules = CurrentRules(requestedGap);
            return true;
        }

        /// <summary>E.g. "leht #5: kasutatud 1585 mm, jääk 1415×1500 mm" for the least used sheet, whose remnant is kept.</summary>
        private string TailRemnantText()
        {
            double gap = _layoutRules?.EffectiveGap ?? CurrentGap();
            int tail = SheetRemnant.TailIndex(_sheets, gap);
            if (tail < 0)
                return string.Empty;
            var remnant = SheetRemnant.Of(_sheets[tail], gap);
            return L($"leht #{tail + 1}: kasutatud {remnant.UsedLength:0} mm, {remnant.Text.ToLowerInvariant()}",
                $"sheet #{tail + 1}: used {remnant.UsedLength:0} mm, " +
                (remnant.Area >= 0.25 ? $"remaining {remnant.Width:0} × {remnant.Height:0} mm" : "no reusable remnant"));
        }

        private (double Seconds, bool UseFullTime) GetTimeLimit()
        {
            var tag = (CbTimeLimit?.SelectedItem as ComboBoxItem)?.Tag as string;
            return double.TryParse(tag, NumberStyles.Any, CultureInfo.InvariantCulture, out var s) && s > 0
                ? (Math.Min(s, NestRequest.MaxTimeLimitSeconds), true)
                : (NestRequest.MaxTimeLimitSeconds, false);
        }

        private void ShowIntermediate(NestProgress p)
        {
            if (!_isBusy)
                return;
            // Jüri 02.11: ootekaardi alapealkiri on teenuse tegelik etapp (nt „otsin esimest paigutust… 12 s”, „paranemist pole 5 s…”).
            if (TxtBusySub != null && !string.IsNullOrWhiteSpace(p.Stage) && !_stopPressed && !_inputChangedStop)
                TxtBusySub.Text = NestRunStatus.BusySubtitle(p.Stage, UiLang);
            if (p.Sheets.Count == 0)
                return;   // esimest paigutust pole veel: kaarti ega lehti ei muudeta
            // Peatamisnupp: paigutus on olemas – „Kasuta parimat (x/y tk)”.
            ShowStopButtonState(hasLayout: true, p.PlacedCount, p.RequiredCount);
            if (!p.LayoutChanged)
            {
                // Status only (e.g. "paranemist pole 12 s"): same layout, nothing to redraw.
                if (_intermediateCount > 0 && TxtBusyBest != null)
                    TxtBusyBest.Text = BestSoFarText(p);
                return;
            }
            AppendNestLog(FormattableString.Invariant($"Intermediate | placed={p.PlacedCount}/{p.RequiredCount} sheets={p.Sheets.Sum(s => Math.Max(1, s.RepeatCount))} t={p.Elapsed.TotalSeconds:0.0}s {p.Stage}"));
            // Improvements can come in bursts: redraw at most every _minRedrawInterval and then only the newest layout.
            _pendingProgress = p;
            var wait = _minRedrawInterval - _sinceRedraw.Elapsed;
            if (_intermediateCount > 0 && wait > TimeSpan.Zero)
            {
                if (_progressTimer == null)
                {
                    _progressTimer = new DispatcherTimer(DispatcherPriority.Background);
                    _progressTimer.Tick += (_, _) => ShowPendingProgress();
                }
                if (!_progressTimer.IsEnabled)
                {
                    _progressTimer.Interval = wait;
                    _progressTimer.Start();
                }
                return;
            }
            ShowPendingProgress();
        }

        /// <summary>Drops an intermediate layout still waiting for its redraw; the final result replaces it.</summary>
        private void CancelPendingProgress()
        {
            _progressTimer?.Stop();
            _pendingProgress = null;
        }

        private static string BestSoFarText(NestProgress p)
            => L($"Paigutatud {p.PlacedCount}/{p.RequiredCount} detaili · {p.Sheets.Sum(s => Math.Max(1, s.RepeatCount))} lehte",
                $"Placed {p.PlacedCount}/{p.RequiredCount} parts · {p.Sheets.Sum(s => Math.Max(1, s.RepeatCount))} sheets");

        /// <summary>Missing quantities with their reason, e.g. "bend ×2 – Detaili bend kontuuril puudub pindala."</summary>
        private static string DescribeSkipped(IEnumerable<NestSkippedPart> skipped)
            => DescribeUnplaced(skipped.Select(x => (x.Part.Name, x.Quantity, (string?)x.Message)));   // 2.7.17 (U5): põhjus üks kord

        private void ShowPendingProgress()
        {
            _progressTimer?.Stop();
            var p = _pendingProgress;
            _pendingProgress = null;
            if (p == null || !_isBusy) return;
            if (_rebuildSelection != null || _incumbentDuringRun != null)
            {
                BusyDim.Visibility=Visibility.Collapsed;BusyCard.HorizontalAlignment=HorizontalAlignment.Right;
                BusyCard.VerticalAlignment=VerticalAlignment.Top;BusyCard.Margin=new Thickness(0,12,12,0);
                TxtBusyBest.Visibility = Visibility.Visible;
                TxtBusyBest.Text = BestSoFarText(p);
                return; // Preview must not replace the accepted subset before quantity validation.
            }
            if (_intermediateCount++ == 0)
            {
                // Show the best layout so far under a small status card instead of a dark overlay.
                BusyDim.Visibility = Visibility.Collapsed;
                BusyCard.HorizontalAlignment = HorizontalAlignment.Right;
                BusyCard.VerticalAlignment = VerticalAlignment.Top;
                BusyCard.Margin = new Thickness(0, 12, 12, 0);
                TxtBusyBest.Visibility = Visibility.Visible;
                _currentSheetIdx = 0;
                _selected = null;
            }
            _sheets = p.Sheets;
            _layoutRules = _runningRules;
            _currentSheetIdx = Math.Clamp(_currentSheetIdx, 0, _sheets.Count - 1);
            UpdateStats(p.RequiredCount);
            RefreshSheetList();
            DrawSheet(_currentSheetIdx);
            TxtBusyBest.Text = BestSoFarText(p);
            _sinceRedraw.Restart();
        }

        private static (double Width, double Height) GetRotatedFootprint(PlacedPart placed, double angleDeg)
            => PartPlacement.Footprint(placed.Part, angleDeg, placed.MirrorX, placed.MirrorY);

        private static bool PartsOverlapAt(PlacedPart moving, double nx, double ny, PlacedPart other, NestRules rules)
        {
            try
            {
                // 2.7.29: the pair decides the spacing – two TwinLine parts the beam width, every other pair the ordinary spacing.
                return NestGeometry.Conflicts(rules.ShapeOf(moving), nx, ny, rules.ShapeOf(other), other.X, other.Y,
                    rules.PairTestGap(moving.Part, other.Part));
            }
            catch (ArgumentException)
            {
                return true; // Invalid geometry is never accepted as free space.
            }
        }

        private void RotateSelected(double angleDelta)
        {
            if (_selected == null || _currentSheetIdx >= _sheets.Count)
                return;
            if (IsManualRotateStep() && !TryReadManualRotateStep(out _))
            {
                SetManualStatus("Pööramissamm ei ole arv 1–360° – paranda punasega märgitud väli. Detaili ei pööratud.");
                return;
            }
            ApplyManualTransform(_selected, _selected.AngleDegrees + angleDelta, _selected.MirrorX, "Pööramine");
        }

        /// <summary>Rigid rotation/mirror about the footprint centre. Rejected when the angle is not allowed,
        /// the part leaves the sheet margin or comes closer than the gap to another part.</summary>
        private bool ApplyManualTransform(PlacedPart pp, double angle, bool mirrorX, string action)
        {
            var sheet = _sheets[_currentSheetIdx];
            if (!TryGetEditRules(out var rules, angles: true))
                return false;
            double newAngle = AngleRange.Normalize(angle);
            var allowed = rules.AnglesFor(pp.Part);
            if (!AngleRanges.Contains(allowed, newAngle))
            {
                SetManualStatus($"{action} keelatud: {newAngle:0.#}° pole detailile {pp.Part.Name} lubatud ({AngleRanges.Format(allowed)}).");
                return false;
            }
            if (mirrorX && !rules.MirrorAllowed(pp.Part))
            {
                SetManualStatus($"Peegeldamine pole detailile {pp.Part.Name} lubatud. Lülita sisse detaili veerg „Peegeldus” või nestingu reegel „Peegeldus”.");
                return false;
            }
            var old = (pp.X, pp.Y, pp.Width, pp.Height, pp.AngleDegrees, pp.Rotated, pp.MirrorX, pp.MirrorY);
            double cx = pp.X + pp.Width / 2, cy = pp.Y + pp.Height / 2;
            try { PartPlacement.Apply(pp, newAngle, mirrorX, pp.MirrorY); }
            catch (ArgumentException ex) { SetManualStatus(ex.Message); return false; }
            pp.X = Math.Max(rules.Margin, Math.Min(sheet.Width - rules.Margin - pp.Width, cx - pp.Width / 2));
            pp.Y = Math.Max(rules.Margin, Math.Min(sheet.Height - rules.Margin - pp.Height, cy - pp.Height / 2));
            bool fits = pp.Width <= sheet.Width - 2 * rules.Margin + 1e-6 && pp.Height <= sheet.Height - 2 * rules.Margin + 1e-6;
            if (!fits || WouldOverlap(pp, sheet.PlacedParts, pp.X, pp.Y, rules))
            {
                (pp.X, pp.Y, pp.Width, pp.Height, pp.AngleDegrees, pp.Rotated, pp.MirrorX, pp.MirrorY) = old;
                SetManualStatus($"{action} ei mahu: detail läheks lehe servale või teisele detailile lähemale kui {rules.EffectiveGap:0.###} mm" + (rules.IsTwinLine ? $" (kahe TwinLine-detaili vahe {rules.BeamMm:0.###} mm)" : "") + ".");
                return false;
            }
            DrawSheet(_currentSheetIdx);
            ShowSelInfo(pp);
            return true;
        }

        private void SetManualStatus(string text)
        {
            TxtStatus.Text = text;
            SetStatusKind(StatusKind.Error);
        }

        private void BtnRotateCW_Click(object s, RoutedEventArgs e)
            => RotateSelected(GetRotateStep());

        private void BtnRotateCCW_Click(object s, RoutedEventArgs e)
            => RotateSelected(-GetRotateStep());

        private void BtnMirrorH_Click(object s, RoutedEventArgs e)
        {
            if (_selected == null || _currentSheetIdx >= _sheets.Count) return;
            ApplyManualTransform(_selected, _selected.AngleDegrees, !_selected.MirrorX, "Peegeldamine");
        }

        private void BtnCompact_Click(object s, RoutedEventArgs e)
        {
            if (_currentSheetIdx >= _sheets.Count) return;
            var sheet = _sheets[_currentSheetIdx];
            // Paigutuse reeglid (vahe, aar); enne esimest nestingut väljad, sama lugemine kui nestingul (GAP-7).
            if (!TryGetEditRules(out var rules))
                return;
            CompactSheet(sheet, rules);
            DrawSheet(_currentSheetIdx);
        }

        private void CompactSheet(NestSheet sheet, NestRules rules)
        {
            double margin = rules.Margin;
            for (int pass = 0; pass < 8; pass++)
            {
                bool moved = false;
                foreach (var pp in sheet.PlacedParts.OrderBy(p => p.Y).ThenBy(p => p.X).ToList())
                {
                    while (pp.X > margin && !WouldOverlap(pp, sheet.PlacedParts, pp.X - 1, pp.Y, rules))
                    {
                        pp.X -= 1;
                        moved = true;
                    }
                    while (pp.Y > margin && !WouldOverlap(pp, sheet.PlacedParts, pp.X, pp.Y - 1, rules))
                    {
                        pp.Y -= 1;
                        moved = true;
                    }
                }
                if (!moved)
                    break;
            }
        }

        private static bool WouldOverlap(PlacedPart moving, IEnumerable<PlacedPart> all, double nx, double ny, NestRules rules)
        {
            foreach (var other in all)
            {
                if (ReferenceEquals(other, moving)) continue;
                if (PartsOverlapAt(moving, nx, ny, other, rules))
                    return true;
            }
            return false;
        }

        // ─── Navigation ──────────────────────────────────────────────────────

        private void BtnPrevSheet_Click(object s, RoutedEventArgs e)
        {
            if (_currentSheetIdx > 0)
                GotoSheet(_currentSheetIdx - 1);
        }

        private void BtnNextSheet_Click(object s, RoutedEventArgs e)
        {
            if (_currentSheetIdx < _sheets.Count - 1)
                GotoSheet(_currentSheetIdx + 1);
        }

        private void SheetsList_SelectionChanged(object s, SelectionChangedEventArgs e)
        {
            if (_ignoreSelChange) return;
            int idx = SheetsList.SelectedIndex;
            if (idx >= 0 && idx < _sheets.Count)
                GotoSheet(idx);
        }

        private void GotoSheet(int idx)
        {
            EndPan();
            if (idx < 0 || idx >= _sheets.Count) return;
            EndDrag();
            _currentSheetIdx = idx;
            _selected = null;
            SelInfoBar.Visibility = Visibility.Collapsed;
            _ignoreSelChange = true;
            SheetsList.SelectedIndex = idx;
            if (SheetsList.SelectedItem != null) SheetsList.ScrollIntoView(SheetsList.SelectedItem);
            _ignoreSelChange = false;
            TxtSheetNav.Text = _sheets.Count == 0 ? "0/0" : $"{idx + 1}/{_sheets.Count}";
            DrawSheet(idx);
            UpdateActiveSheetSummary();
        }

        private Point? _panStart;
        private double _panHorizontal, _panVertical;

        // 27.10 disain: olekurea tähendus. Värv tuleb teemast; paneeli nähtavus otsustatakse selle järgi, mitte värvi võrdlemisest.
        private StatusKind _statusKind = StatusKind.Info;

        private void SetStatus(string text, StatusKind kind)
        {
            TxtStatus.Text = text;
            SetStatusKind(kind);
        }

        private void SetStatusKind(StatusKind kind)
        {
            _statusKind = kind;
            StatusBrush.Apply(TxtStatus, kind);
            UpdateStatusVisibility();
        }

        private void UpdateStatusVisibility()
        {
            bool warning = _statusKind is StatusKind.Warn or StatusKind.Error;
            NestStatusPanel.Visibility = warning ? Visibility.Visible : Visibility.Collapsed;
            // Hoiatus (nt ekspordi keeld) on Kasutuse vahekaardil – avatakse, et teade ei jääks Reeglite või Detaili info taha peitu.
            if (warning && RightTabs != null && TabUsage != null && !Equals(RightTabs.SelectedItem, TabUsage)) RightTabs.SelectedItem = TabUsage;
        }

        private void Page_ResponsiveSizeChanged(object sender, SizeChangedEventArgs e)
        {
            double paneWidth = e.NewSize.Width < 1100 ? 240 : 280;
            if (StatsColumn != null) StatsColumn.Width = new GridLength(paneWidth);
            // Kiri p 2.1.2.3: töö riba klient/eksport plokk sama lai kui parem paan ka kitsas aknas (ülevaade 27.10).
            (Window.GetWindow(this) as MainWindow)?.SetJobBarRightWidth(paneWidth);
        }

        private bool _updatingRebuildAll;
        private void ChkRebuildAllSheets_Changed(object sender, RoutedEventArgs e)
        {
            if (_updatingRebuildAll) return;
            if (SheetsList?.ItemsSource is not List<SheetCardItem> items) return;
            bool check = ChkRebuildAllSheets.IsChecked == true;
            _updatingRebuildAll = true;
            try { foreach (var item in items) item.Rebuild = check; }
            finally { _updatingRebuildAll = false; }
            SyncRebuildAll();
        }

        private void SyncRebuildAll()
        {
            if (_updatingRebuildAll || ChkRebuildAllSheets == null) return;
            var items = (SheetsList.ItemsSource as List<SheetCardItem>) ?? new();
            _updatingRebuildAll = true;
            try
            {
                ChkRebuildAllSheets.IsEnabled = items.Count > 0 && !_isBusy;
                ChkRebuildAllSheets.IsChecked = items.Count > 0 && items.All(i => i.Rebuild)
                    ? true : items.Any(i => i.Rebuild) ? null : false;
            }
            finally { _updatingRebuildAll = false; }
        }

        private void NestScroll_PanDown(object sender, MouseButtonEventArgs e)
        {
            for (DependencyObject? node = e.OriginalSource as DependencyObject;
                 node is Visual; node = VisualTreeHelper.GetParent(node))
                if (node is System.Windows.Controls.Primitives.ScrollBar || node is System.Windows.Controls.Primitives.Thumb
                    || node is System.Windows.Controls.Primitives.RepeatButton) return;
            bool middle = e.ChangedButton == MouseButton.Middle;
            bool left = e.ChangedButton == MouseButton.Left;
            if (!middle && !left) return;
            if (left && !Keyboard.IsKeyDown(Key.Space) && HitTestPart(e.GetPosition(NestCanvas)) != null) return;
            HidePartHoverTip();   // 27.10 disain: vaate liigutamise ajal vihjet ei näidata
            Focus();
            EndDrag();
            _panStart = e.GetPosition(NestScroll);
            _panHorizontal = NestScroll.HorizontalOffset;
            _panVertical = NestScroll.VerticalOffset;
            NestScroll.CaptureMouse();
            NestScroll.Cursor = Cursors.Hand;
            e.Handled = true;
        }

        private void NestScroll_PanMove(object sender, MouseEventArgs e)
        {
            if (_panStart is not Point start) return;
            if (e.LeftButton != MouseButtonState.Pressed && e.MiddleButton != MouseButtonState.Pressed) { EndPan(); return; }
            Point current = e.GetPosition(NestScroll);
            NestScroll.ScrollToHorizontalOffset(_panHorizontal + start.X - current.X);
            NestScroll.ScrollToVerticalOffset(_panVertical + start.Y - current.Y);
            e.Handled = true;
        }

        private void NestScroll_PanUp(object sender, MouseButtonEventArgs e)
        {
            if (_panStart == null) return;
            EndPan();
            e.Handled = true;
        }

        private void NestScroll_PanLostCapture(object sender, MouseEventArgs e)
        {
            _panStart = null;
            NestScroll.Cursor = null;
        }

        private void EndPan()
        {
            _panStart = null;
            NestScroll.ReleaseMouseCapture();
            NestScroll.Cursor = null;
        }

        private void CanvasBorder_SizeChanged(object s, SizeChangedEventArgs e)
        {
            if (_sheets.Count > 0) DrawSheet(_currentSheetIdx);
        }

        // ─── Zoom (Ctrl+wheel) ────────────────────────────────────────────────

        private void NestScroll_PreviewMouseWheel(object s, MouseWheelEventArgs e)
        {
            bool ctrl  = Keyboard.IsKeyDown(Key.LeftCtrl)  || Keyboard.IsKeyDown(Key.RightCtrl);
            bool shift = Keyboard.IsKeyDown(Key.LeftShift) || Keyboard.IsKeyDown(Key.RightShift);

            // Ctrl + rull + detail valitud → pööra detaili seatud sammu võrra
            if ((Keyboard.IsKeyDown(Key.LeftAlt) || Keyboard.IsKeyDown(Key.RightAlt)) && _selected != null && _dragging == null && !_isBusy)
            {
                e.Handled = true;
                RotateSelected(e.Delta > 0 ? GetRotateStep() : -GetRotateStep());

                // Näita pööramisnurka statusribal
                TxtStatus.Text = $"Pööratud: {_selected.Part.Name}  →  {_selected.AngleDegrees:0}°  " +
                                 $"({(e.Delta > 0 ? "+" : "-")}{GetRotateStep():0}°)";
                SetStatusKind(StatusKind.Info);
                return;
            }

            // Ctrl + rull (ilma valitud detailita) → zoom
            if (ctrl)
            {
                e.Handled = true;
                // 2.7.31 (kiri p 2.1.6.2.3): välja suumimine peatub, kui leht mahub tervikuna (kerimisribad kaovad) – 100 % = sobitatud.
                // Jüri 08.11 (kiri v2): suum kursori kohale – hiire all olev lehe punkt jääb hiire alla (NestPage.Suum.cs).
                ZoomAt(e.GetPosition(NestCanvas), e.GetPosition(NestScroll), e.Delta > 0 ? 1.2 : 1 / 1.2);
                return;
            }

            // 2.7.32 (kiri: suumib ainult Ctrl + rull): Shift + rull kerib vaadet külgsuunas (tavapärane käitumine).
            if (shift)
            {
                e.Handled = true;
                NestScroll.ScrollToHorizontalOffset(NestScroll.HorizontalOffset - e.Delta);
                return;
            }

            // Tavaline rull ilma Ctrl/Shift = lase scroll'il toimida
        }

        // ─── Drag & Drop ──────────────────────────────────────────────────────

        private void NestCanvas_MouseLeftButtonDown(object s, MouseButtonEventArgs e)
        {
            Focus(); // Keep navigation keys on the page after selecting or panning the drawing.
            HidePartHoverTip();
            if (_isBusy) return;
            var pt = e.GetPosition(NestCanvas);
            var hit = HitTestPart(pt);
            if (hit is PlacedPart h)
            {
                if (e.ClickCount == 2)
                {
                    // Topeltklikk pöörab detaili
                    _selected = h;
                    RotateSelected(GetRotateStep());
                    e.Handled = true;
                    return;
                }

                // Üks klikk valib detaili ja alustab lohistamist
                _selected = h;
                _dragging = h;
                _dragStartMouse = pt;
                _dragStartX = h.X;
                _dragStartY = h.Y;
                NestCanvas.CaptureMouse();
                ShowSelInfo(h);
                DrawSheet(_currentSheetIdx);

                // Näita vihjemist statusribal
                TxtStatus.Text = $"Valitud: {h.Part.Name} — Ctrl+ratas suurendab, Alt+ratas pöörab, lohistamine liigutab, R = pööra, Del = eemalda";
                SetStatusKind(StatusKind.Info);

                e.Handled = true;
            }
            else
            {
                _selected = null;
                _dragging = null;
                SelInfoBar.Visibility = Visibility.Collapsed;
                DrawSheet(_currentSheetIdx);
            }
        }

        private void NestCanvas_MouseMove(object s, MouseEventArgs e)
        {
            if (_dragging == null) { UpdatePartHoverTip(e); return; }   // 27.10 disain: hõljuv vihje (ei joonista lõuendit ümber)
            if (_currentSheetIdx >= _sheets.Count)
                return;
            if (e.LeftButton != MouseButtonState.Pressed)
            {
                EndDrag();
                return;
            }

            var pt = e.GetPosition(NestCanvas);
            double dx = (pt.X - _dragStartMouse.X) / _scale;
            double dy = (pt.Y - _dragStartMouse.Y) / _scale;
            var sheet = _sheets[_currentSheetIdx];
            if (!TryGetEditRules(out var rules))
                return;
            double margin = rules.Margin;

            double nx = Math.Max(margin, Math.Min(sheet.Width - margin - _dragging.Width, _dragStartX + dx));
            double ny = Math.Max(margin, Math.Min(sheet.Height - margin - _dragging.Height, _dragStartY - dy));
            nx = Math.Round(nx);
            ny = Math.Round(ny);

            if (!WouldOverlap(_dragging, sheet.PlacedParts, nx, ny, rules))
            {
                _dragging.X = nx;
                _dragging.Y = ny;
                DrawSheet(_currentSheetIdx);
                ShowSelInfo(_dragging);
            }
        }

        private void NestCanvas_MouseLeftButtonUp(object s, MouseButtonEventArgs e)
        {
            EndDrag();
        }

        private void EndDrag()
        {
            if (_dragging != null)
            {
                _dragging = null;
                NestCanvas.ReleaseMouseCapture();
                DrawSheet(_currentSheetIdx);
            }
        }

        private static (double offX, double offY) GetOffset(NestSheet _)
            => (RulerSize + 8, RulerSize + 8);

        private PlacedPart? HitTestPart(Point pt)
        {
            if (_currentSheetIdx >= _sheets.Count)
                return null;

            var sheet = _sheets[_currentSheetIdx];
            for (int i = sheet.PlacedParts.Count - 1; i >= 0; i--)
            {
                var candidate = sheet.PlacedParts[i];
                if (ContainsPointInPart(sheet, candidate, pt))
                    return candidate;
            }

            return null;
        }

        private bool ContainsPointInPart(NestSheet sheet, PlacedPart pp, Point canvasPoint)
        {
            var (offX, offY) = GetOffset(sheet);
            double rx = offX + pp.X * _scale;
            double ry = offY + (sheet.Height - pp.Y - pp.Height) * _scale;
            double rw = Math.Max(1, pp.Width * _scale);
            double rh = Math.Max(1, pp.Height * _scale);

            if (canvasPoint.X < rx || canvasPoint.X > rx + rw || canvasPoint.Y < ry || canvasPoint.Y > ry + rh)
                return false;

            var geometry = BuildCanvasPartGeometry(sheet, pp);
            return geometry?.FillContains(canvasPoint) ?? true;
        }

        private void ShowSelInfo(PlacedPart pp)
        {
            var baseSize = GetBasePartSize(pp);
            TxtSelInfo.Text = $"{pp.Part.Name}  |  {baseSize.Width:0.#} × {baseSize.Height:0.#} mm  |  X: {pp.X:0.#}  Y: {pp.Y:0.#}  |  {pp.AngleDegrees:0}°" +
                              (pp.Rotated ? "  [R]" : "") + (pp.MirrorX ? "  [M]" : "");
            SelInfoBar.Visibility = Visibility.Visible;
        }

        // ─── Drawing ─────────────────────────────────────────────────────────

        private const double RulerSize = 28;

        private void DrawSheet(int idx)
        {
            NestCanvas.Children.Clear();
            // Jüri 18.11: geomeetria vahemälu jääb (võti: asukoht, nurk, suum, nähtav ala) – lohistamisel ehitatakse uuesti ainult liigutatud detail.
            _canvasCulled = false;
            _canvasSheetTotals = default;
            if (idx >= 0 && idx < _sheets.Count)
            {
                var onSheet = new HashSet<PlacedPart>(_sheets[idx].PlacedParts, ReferenceEqualityComparer.Instance);
                foreach (var gone in _canvasGeometry.Keys.Where(k => !onSheet.Contains(k)).ToList()) _canvasGeometry.Remove(gone);
            }
            else _canvasGeometry.Clear();
            HidePartHoverTip();
            if (idx < 0 || idx >= _sheets.Count) { if (SheetUtilBadge != null) SheetUtilBadge.Visibility = Visibility.Collapsed; return; }

            var sheet = _sheets[idx];
            double bW = CanvasBorder.ActualWidth;
            double bH = CanvasBorder.ActualHeight;
            if (bW < 100) bW = 800;
            if (bH < 100) bH = 500;

            // 100 % = leht mahub tervikuna ilma kerimisribadeta (kiri p 2.1.6.2.3): lõuend on dW + offX + 40, seega varu RulerSize + 8 + 40 + 2 px.
            double baseScale = Math.Min((bW - RulerSize - 50) / sheet.Width, (bH - RulerSize - 50) / sheet.Height);
            _scale = baseScale * _zoomFactor;
            if (_scale <= 0 || double.IsNaN(_scale)) _scale = 1;

            double dW = sheet.Width * _scale;
            double dH = sheet.Height * _scale;
            double offX = RulerSize + 8;
            double offY = RulerSize + 8;

            NestCanvas.Width = dW + offX + 40;
            NestCanvas.Height = dH + offY + 40;

            var sheetRect = new Rectangle
            {
                Width = dW,
                Height = dH,
                // 27.10 disain: neutraalne hall serv (sinine sulas siniste detailidega kokku), leht lehest #0D1117 selgelt heledam.
                Fill = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#1A212B")),
                Stroke = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#64748B")),
                StrokeThickness = 1.0,
                RadiusX = 1,
                RadiusY = 1,
            };
            Canvas.SetLeft(sheetRect, offX); Canvas.SetTop(sheetRect, offY);
            NestCanvas.Children.Add(sheetRect);

            // Rulers
            DrawRulers(offX, offY, dW, dH, sheet.Width, sheet.Height);
            DrawGrid(offX, offY, dW, dH, sheet.Width, sheet.Height);

            // Dimension labels on sheet edges
            AddLabel($"{sheet.Width:0} mm", offX + dW / 2 - 20, offY + dH + 6, "#94A3B8", 10);
            AddLabel($"{sheet.Height:0}", offX + dW + 6, offY + dH / 2 - 6, "#94A3B8", 10);
            // Jüri 10.11 (jäägiladu): laojäägi leht märgitakse lõuendil („Jääk J-0012”, kogus 1).
            if (sheet.IsStockRemnant)
                AddLabel(StockRemnants.SheetLabel(sheet.StockRemnantNumber, SharedState.Settings?.Language == "en") + L(" · laost", " · from stock"), offX + 2, offY + dH + 6, "#7DD3FC", 11);
            // Lehe info (mõõt, kasutus, detailide arv) on lehe kaardil ja nurga märgil – joonlaua kohal kattus see numbritega.

            // Waste area visualization — tühja ala punane viirutus
            DrawWasteOverlay(sheet, offX, offY, dW, dH);

            foreach (var pp in sheet.PlacedParts)
            {
                Color col = GetPartBrush(pp.Part.Name).Color;

                bool isSel = pp == _selected;
                DrawPart(pp, sheet, offX, offY, col, isSel);
            }

            // Jüri 18.11: väga paljude avadega detail (perforeeritud leht) – väikesed avad on joonisel peidetud, arvutuses kõik alles.
            int hiddenRings = CanvasHiddenRings(sheet);
            if (hiddenRings >= 200)   // üksikud alla piksli avad tavalisel detailil ei vaja märkust
                AddLabel(L($"Joonis lihtsustatud: {hiddenRings:N0} väikest ava siin vaates peidetud – suumi lähemale. Nesting, lõikeaeg ja eksport kasutavad kõiki.",
                           $"Drawing simplified: {hiddenRings:N0} small holes hidden in this view – zoom in. Nesting, cut time and export use all of them."),
                    offX + 2, offY + dH + 22, "#94A3B8", 10);

            UpdateSheetUtilBadge(sheet);   // kasutus nurga märgil (ei kata enam detaile)
            RefreshPartHighlight();        // 27.10 disain: nimekirja real hõljutud detaili eksemplarid valge kontuuriga
            NotifySelectionChanged();   // 2.7.31: detailide nimekiri ja „Detaili info” järgivad valikut
        }

        private void DrawPart(PlacedPart pp, NestSheet sheet, double offX, double offY, Color col, bool selected)
        {
            double rx = offX + pp.X * _scale;
            double ry = offY + (sheet.Height - pp.Y - pp.Height) * _scale;
            double rw = Math.Max(2, pp.Width * _scale);
            double rh = Math.Max(2, pp.Height * _scale);

            // 27.10 disain: valik = detaili enda kontuur kollasega (#FFD232) + heledam täide; ümbritsevat kasti ei joonistata (T-kujuline
            // detail ei paista enam ristkülikuna). Nimi, mõõt, X/Y ja nurk on valikuribal all.
            var outlines = pp.Part.Outlines;
            bool drawnOutline = false;

            if (outlines?.Count > 0 && rw > 8 && rh > 8)
                drawnOutline = TryDrawOutline(pp, sheet, col, selected);

            if (!drawnOutline)
            {
                Brush fill = new SolidColorBrush(Color.FromArgb(PartFillAlpha(selected, rw, rh), col.R, col.G, col.B));

                var stroke = selected ? new SolidColorBrush(Color.FromRgb(255, 210, 50)) : new SolidColorBrush(col);

                var rect = new Rectangle
                {
                    Width = rw,
                    Height = rh,
                    Fill = fill,
                    Stroke = stroke,
                    StrokeThickness = selected ? 2.0 : 1.0,
                    Tag = pp,
                    RadiusX = 1,
                    RadiusY = 1,
                };
                if (!selected && IsPartDashed(pp.Part.Name)) rect.StrokeDashArray = new DoubleCollection { 4, 2 };
                Canvas.SetLeft(rect, rx); Canvas.SetTop(rect, ry);
                NestCanvas.Children.Add(rect);
            }

            // 2.7.31 (kiri p 2.1.9): detailide nimed, mõõdud ja nurgad ei ole enam nestingus (need on vasakus detailide nimekirjas ja
            // vahekaardil „Detaili info”) – väikeste detailide puhul oli see sodi. Ümbritsev ristkülik ja valitud detaili mõõdud jäävad.
            if (ShowPartLabels && rw > 24 && rh > 14)
            {
                string label = (pp.Part.Name?.Length > 14 ? pp.Part.Name[..14] + ".." : pp.Part.Name) ?? "?";
                if (pp.Rotated) label += " \u21BA";
                if (pp.MirrorX) label += " \u21C4";
                double fs = Math.Min(11, Math.Max(7, rh * 0.22));
                var tb = new TextBlock
                {
                    Text = label,
                    Foreground = new SolidColorBrush(Color.FromArgb(230, 255, 255, 255)),
                    FontSize = fs,
                    MaxWidth = rw - 6,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    IsHitTestVisible = false,
                    Tag = pp,
                };
                // Teksti taustavari paremal lugemisel
                Canvas.SetLeft(tb, rx + 3); Canvas.SetTop(tb, ry + 2);
                NestCanvas.Children.Add(tb);

                // Dimension sublabel
                if (rw > 50 && rh > 26)
                {
                    double fs2 = Math.Min(9, Math.Max(6, fs * 0.75));
                    var baseSize = GetBasePartSize(pp);
                    var dim = new TextBlock
                    {
                        Text = $"{baseSize.Width:0.#}\u00D7{baseSize.Height:0.#}",
                        Foreground = new SolidColorBrush(Color.FromArgb(160, 255, 255, 255)),
                        FontSize = fs2,
                        IsHitTestVisible = false,
                    };
                    Canvas.SetLeft(dim, rx + 3); Canvas.SetTop(dim, ry + fs + 4);
                    NestCanvas.Children.Add(dim);
                }

                // Nurga info
                if (rw > 70 && rh > 36 && Math.Abs(pp.AngleDegrees) > 0.1)
                {
                    double fs3 = Math.Min(8, Math.Max(5.5, fs * 0.65));
                    var angleLabel = new TextBlock
                    {
                        Text = $"{pp.AngleDegrees:0}\u00B0",
                        Foreground = new SolidColorBrush(Color.FromArgb(120, 200, 220, 255)),
                        FontSize = fs3,
                        IsHitTestVisible = false,
                    };
                    Canvas.SetLeft(angleLabel, rx + 3); Canvas.SetTop(angleLabel, ry + fs + fs * 0.75 + 6);
                    NestCanvas.Children.Add(angleLabel);
                }
            }
        }

        /// <summary>Detaili täite läbipaistvus (27.10 disain): tume ühtlane täide ja hele 1 px serv, et kõrvuti samavärvilised detailid ja
        /// augud eristuks; väga väike detail saab tihedama täite, et ei kaoks.</summary>
        private static byte PartFillAlpha(bool selected, double w, double h)
            => selected ? (byte)150 : (w < 14 || h < 14) ? (byte)110 : (byte)72;

        /// <summary>Jüri 18.11 (P-RL-005: 21 513 ava): lõuendi geomeetria vahemälu detaili asukoha, nurga ja suumi kaupa. Joonistus, hiire
        /// tabamuse kontroll (iga liigutus) ja esiletõst kasutavad sama geomeetriat; DrawSheet tühjendab vahemälu.</summary>
        private readonly Dictionary<PlacedPart, (CanvasGeoKey Key, Geometry? Geometry, int Hidden)> _canvasGeometry = new(ReferenceEqualityComparer.Instance);
        private readonly record struct CanvasGeoKey(Part Part, object? Outlines, double X, double Y, double Angle, bool Rotated, bool MirrorX, bool MirrorY,
            double Scale, double SheetHeight, int Rings, int SheetRings, int SheetVertices, (double, double, double, double)? View);
        /// <summary>Praegusel lehel on üle piiri kontuure – joonistatakse ainult nähtav ala (ja varu ümber); kerimisel joonistatakse uuesti.</summary>
        private bool _canvasCulled;
        private DispatcherTimer? _cullRedrawTimer;
        /// <summary>Lehe kõigi detailide kontuuride ja tippude arv (lõuendi detailsuse piir, <see cref="CanvasDetail.PartBudget"/>).</summary>
        private (NestSheet? Sheet, int Count, int Rings, int Vertices) _canvasSheetTotals;

        private (int Rings, int Vertices) CanvasSheetTotals(NestSheet sheet)
        {
            if (ReferenceEquals(_canvasSheetTotals.Sheet, sheet) && _canvasSheetTotals.Count == sheet.PlacedParts.Count)
                return (_canvasSheetTotals.Rings, _canvasSheetTotals.Vertices);
            long rings = 0, vertices = 0;
            foreach (var pp in sheet.PlacedParts)
            {
                var outlines = pp.Part.Outlines;
                if (outlines == null) continue;
                rings += outlines.Count;
                foreach (var o in outlines) vertices += o?.Count ?? 0;
            }
            int r = (int)Math.Min(int.MaxValue, rings), v = (int)Math.Min(int.MaxValue, vertices);
            _canvasSheetTotals = (sheet, sheet.PlacedParts.Count, r, v);
            return (r, v);
        }

        /// <summary>Kerimisvaates nähtav lehe osa (mm, lehe koordinaatides): View = koos poole vaate laiuse varuga igas suunas (kerimiseks),
        /// Focus = ainult ekraanil olev (piir kulub esmalt sellele). Null, kui vaadet pole.</summary>
        private ((double, double, double, double)? View, (double, double, double, double)? Focus) VisibleSheetMm(NestSheet sheet)
        {
            if (NestScroll == null || _scale <= 0 || NestScroll.ViewportWidth <= 0 || NestScroll.ViewportHeight <= 0) return (null, null);
            double origin = RulerSize + 8;
            (double, double, double, double) Box(double padX, double padY)
            {
                double x0 = (NestScroll.HorizontalOffset - padX - origin) / _scale, x1 = (NestScroll.HorizontalOffset + NestScroll.ViewportWidth + padX - origin) / _scale;
                double top = (NestScroll.VerticalOffset - padY - origin) / _scale, bottom = (NestScroll.VerticalOffset + NestScroll.ViewportHeight + padY - origin) / _scale;
                // Ümardus 1 mm-ni: väike kerimine sama vahemälu võtmega.
                return (Math.Floor(x0), Math.Floor(sheet.Height - bottom), Math.Ceiling(x1), Math.Ceiling(sheet.Height - top));
            }
            return (Box(NestScroll.ViewportWidth / 2, NestScroll.ViewportHeight / 2), Box(0, 0));
        }

        /// <summary>Kerimine lehel, kus joonistatakse ainult nähtav ala: uus joonistus pärast kerimise lõppu (120 ms).</summary>
        private void NestScroll_CullScrollChanged(object sender, ScrollChangedEventArgs e)
        {
            if (!_canvasCulled || (e.HorizontalChange == 0 && e.VerticalChange == 0 && e.ViewportWidthChange == 0 && e.ViewportHeightChange == 0)) return;
            _cullRedrawTimer ??= CreateCullRedrawTimer();
            _cullRedrawTimer.Stop();
            _cullRedrawTimer.Start();
        }

        private DispatcherTimer CreateCullRedrawTimer()
        {
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                if (_currentSheetIdx >= 0 && _currentSheetIdx < _sheets.Count && _dragging == null) DrawSheet(_currentSheetIdx);
            };
            return timer;
        }

        /// <summary>Lõuendil peidetud väikeste kontuuride arv praegusel lehel (joonistuse märkus).</summary>
        private int CanvasHiddenRings(NestSheet sheet)
            => sheet.PlacedParts.Sum(pp => _canvasGeometry.TryGetValue(pp, out var c) ? c.Hidden : 0);

        /// <summary>Canvas geometry from the shared placement transform (same as solver, validator and export). Jüri 18.11: only what
        /// can be seen at this zoom (<see cref="CanvasDetail"/>) – a perforated plate with 21 513 holes no longer stalls WPF; cached.</summary>
        private Geometry? BuildCanvasPartGeometry(NestSheet sheet, PlacedPart pp)
        {
            var (sheetRings, sheetVertices) = CanvasSheetTotals(sheet);
            // Üle lehe piiri (perforeeritud leht): ainult nähtav ala + varu, et suumides ja kerides oleks kõik avad näha.
            bool cull = sheetRings > CanvasDetail.MaxRingsPerSheet || sheetVertices > CanvasDetail.MaxVerticesPerSheet;
            var (view, focus) = cull ? VisibleSheetMm(sheet) : (null, null);
            var key = new CanvasGeoKey(pp.Part, pp.Part.Outlines, pp.X, pp.Y, pp.AngleDegrees, pp.Rotated, pp.MirrorX, pp.MirrorY, _scale, sheet.Height,
                pp.Part.Outlines?.Count ?? 0, sheetRings, sheetVertices, view);
            if (_canvasGeometry.TryGetValue(pp, out var cached) && cached.Key == key) return cached.Geometry;

            List<List<Point2D>> rings;
            CanvasDetail.Result shown;
            try
            {
                rings = PartPlacement.SheetRings(pp);
                int partVertices = rings.Sum(r => r.Count);
                var (maxRings, maxVertices) = CanvasDetail.PartBudget(rings.Count, partVertices, sheetRings, sheetVertices);
                shown = CanvasDetail.Select(rings, _scale, maxRings, maxVertices, visibleMm: view, focusMm: focus);
            }
            catch (ArgumentException) { return null; }
            if (cull) _canvasCulled = true;
            var geo = new StreamGeometry { FillRule = FillRule.EvenOdd };
            using (var ctx = geo.Open())
                foreach (var ring in shown.Rings.Where(r => r.Count >= 3))
                {
                    ctx.BeginFigure(ToCanvasPoint(ring[0], sheet.Height), true, true);
                    ctx.PolyLineTo(ring.Skip(1).Select(q => ToCanvasPoint(q, sheet.Height)).ToList(), true, false);
                }
            geo.Freeze();
            Geometry? result = geo.Bounds.IsEmpty ? null : geo;
            _canvasGeometry[pp] = (key, result, shown.Hidden);
            return result;
        }

        private bool TryDrawOutline(PlacedPart pp, NestSheet sheet, Color col, bool selected)
        {
            try
            {
                var finalGeo = BuildCanvasPartGeometry(sheet, pp);
                if (finalGeo == null)
                    return false;

                var bounds = finalGeo.Bounds;

                Brush fillBrush = new SolidColorBrush(Color.FromArgb(PartFillAlpha(selected, bounds.Width, bounds.Height), col.R, col.G, col.B));

                var shapePath = new System.Windows.Shapes.Path
                {
                    Fill = fillBrush,
                    Stroke = selected ? new SolidColorBrush(Color.FromRgb(255, 210, 50)) : new SolidColorBrush(col),
                    StrokeThickness = selected ? 2.0 : 1.0,
                    Tag = pp,
                    Data = finalGeo,
                    IsHitTestVisible = false,
                };
                if (!selected && IsPartDashed(pp.Part.Name)) shapePath.StrokeDashArray = new DoubleCollection { 4, 2 };
                NestCanvas.Children.Add(shapePath);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private void DrawRulers(double offX, double offY, double dW, double dH, double sheetW, double sheetH)
        {
            // 27.10 disain: joonlaud tumehall ja loetav (enne poolläbipaistev sinine 8 pt).
            var rulerBg = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#111821"));
            var tickBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#3A4757"));
            var labelBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#7D8DA1"));

            // Top ruler background
            NestCanvas.Children.Add(new Rectangle
            {
                Width = dW,
                Height = RulerSize - 2,
                Fill = rulerBg,
                IsHitTestVisible = false,
            });
            Canvas.SetLeft(NestCanvas.Children[^1], offX);
            Canvas.SetTop(NestCanvas.Children[^1], offY - RulerSize + 2);

            // Left ruler background
            NestCanvas.Children.Add(new Rectangle
            {
                Width = RulerSize - 2,
                Height = dH,
                Fill = rulerBg,
                IsHitTestVisible = false,
            });
            Canvas.SetLeft(NestCanvas.Children[^1], offX - RulerSize + 2);
            Canvas.SetTop(NestCanvas.Children[^1], offY);

            // Determine tick spacing (100mm, 250mm, 500mm, etc.)
            double tickMm = 100;
            if (tickMm * _scale < 30) tickMm = 250;
            if (tickMm * _scale < 30) tickMm = 500;
            if (tickMm * _scale < 30) tickMm = 1000;

            // Horizontal ticks
            for (double mm = 0; mm <= sheetW; mm += tickMm)
            {
                double px = offX + mm * _scale;
                bool isMajor = mm % (tickMm * 2) < 0.01 || mm < 0.01;
                double tickH = isMajor ? RulerSize - 6 : (RulerSize - 6) * 0.5;
                NestCanvas.Children.Add(new Line
                {
                    X1 = px,
                    Y1 = offY - 4,
                    X2 = px,
                    Y2 = offY - 4 - tickH,
                    Stroke = tickBrush,
                    StrokeThickness = 0.7,
                    IsHitTestVisible = false,
                });
                if (isMajor && mm > 0 && tickMm * _scale >= 25)
                {
                    var lbl = new TextBlock
                    {
                        Text = $"{mm:0}",
                        Foreground = labelBrush,
                        FontSize = 9,
                        IsHitTestVisible = false,
                    };
                    Canvas.SetLeft(lbl, px - 8); Canvas.SetTop(lbl, offY - RulerSize + 4);
                    NestCanvas.Children.Add(lbl);
                }
            }

            // Vertical ticks
            for (double mm = 0; mm <= sheetH; mm += tickMm)
            {
                double py = offY + (sheetH - mm) * _scale;
                bool isMajor = mm % (tickMm * 2) < 0.01 || mm < 0.01;
                double tickW = isMajor ? RulerSize - 6 : (RulerSize - 6) * 0.5;
                NestCanvas.Children.Add(new Line
                {
                    X1 = offX - 4,
                    Y1 = py,
                    X2 = offX - 4 - tickW,
                    Y2 = py,
                    Stroke = tickBrush,
                    StrokeThickness = 0.7,
                    IsHitTestVisible = false,
                });
                if (isMajor && mm > 0 && tickMm * _scale >= 25)
                {
                    var lbl = new TextBlock
                    {
                        Text = $"{mm:0}",
                        Foreground = labelBrush,
                        FontSize = 9,
                        IsHitTestVisible = false,
                        RenderTransform = new RotateTransform(-90),
                    };
                    Canvas.SetLeft(lbl, offX - RulerSize + 2); Canvas.SetTop(lbl, py + 8);
                    NestCanvas.Children.Add(lbl);
                }
            }
        }

        private void DrawGrid(double offX, double offY, double dW, double dH, double sheetW, double sheetH)
        {
            double step = 100 * _scale;
            if (step < 12) step = 250 * _scale;
            if (step < 12) return;

            // Neutraalne hall ruudustik, täis pikslid (0,4/0,8 px jooned olid uduse äärega); tihe peenruudustik jääb ära.
            var gridBrush = new SolidColorBrush(Color.FromArgb(14, 148, 163, 184));
            var gridBrushMajor = new SolidColorBrush(Color.FromArgb(28, 148, 163, 184));
            bool minor = step >= 20;

            int i = 0;
            for (double gx = step; gx < dW - 1; gx += step)
            {
                i++;
                var l = new Line
                {
                    X1 = offX + gx,
                    Y1 = offY,
                    X2 = offX + gx,
                    Y2 = offY + dH,
                    Stroke = i % 5 == 0 ? gridBrushMajor : gridBrush,
                    StrokeThickness = 1.0,
                    IsHitTestVisible = false
                };
                if (minor || i % 5 == 0) NestCanvas.Children.Add(l);
            }
            i = 0;
            for (double gy = step; gy < dH - 1; gy += step)
            {
                i++;
                var l = new Line
                {
                    X1 = offX,
                    Y1 = offY + gy,
                    X2 = offX + dW,
                    Y2 = offY + gy,
                    Stroke = i % 5 == 0 ? gridBrushMajor : gridBrush,
                    StrokeThickness = 1.0,
                    IsHitTestVisible = false
                };
                if (minor || i % 5 == 0) NestCanvas.Children.Add(l);
            }

            // Ristküliku perimeetrit näitav diagonaalviirutus nurkades
            if (dW > 150 && dH > 100)
            {
                var cornerBrush = new SolidColorBrush(Color.FromArgb(14, 50, 120, 200));
                double cornerLen = Math.Min(24, Math.Min(dW, dH) * 0.06);
                // Vasakult ülevalt nurk
                NestCanvas.Children.Add(new Line { X1 = offX, Y1 = offY + cornerLen, X2 = offX + cornerLen, Y2 = offY, Stroke = cornerBrush, StrokeThickness = 1, IsHitTestVisible = false });
                // Paremalt ülevalt
                NestCanvas.Children.Add(new Line { X1 = offX + dW - cornerLen, Y1 = offY, X2 = offX + dW, Y2 = offY + cornerLen, Stroke = cornerBrush, StrokeThickness = 1, IsHitTestVisible = false });
                // Vasakult alt
                NestCanvas.Children.Add(new Line { X1 = offX, Y1 = offY + dH - cornerLen, X2 = offX + cornerLen, Y2 = offY + dH, Stroke = cornerBrush, StrokeThickness = 1, IsHitTestVisible = false });
                // Paremalt alt
                NestCanvas.Children.Add(new Line { X1 = offX + dW - cornerLen, Y1 = offY + dH, X2 = offX + dW, Y2 = offY + dH - cornerLen, Stroke = cornerBrush, StrokeThickness = 1, IsHitTestVisible = false });
            }
        }

        /// <summary>
        /// Jäägi visualiseerimine — punane viirutus lehe pika külje lõpus, kust jääk ära lõigatakse (lõikejoon = kaugeim
        /// detail + vahe, vt <see cref="SheetRemnant"/>). Silt näitab jäägi mõõte ja pinda.
        /// </summary>
        private void DrawWasteOverlay(NestSheet sheet, double offX, double offY, double dW, double dH)
        {
            if (sheet.PlacedParts.Count == 0) return;
            // 2.7.31 (kiri p 3.3): jäägi joonis valitud jäägi arvestuse järgi (NestPage.Workspace.cs); „Üks lõige” = senine riba.
            // 27.10: vana punane viirutus (alati üks lõige) eemaldatud – jääk on kasutatav materjal ja kaart ning lõuend kasutavad sama arvestust.
            DrawTrimOverlay(sheet, offX, offY, dW, dH);
        }

        private void AddLabel(string text, double x, double y, string hex, double size)
        {
            var tb = new TextBlock
            {
                Text = text,
                Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)),
                FontSize = size,
                IsHitTestVisible = false,
            };
            Canvas.SetLeft(tb, x);
            Canvas.SetTop(tb, Math.Max(0, y));
            NestCanvas.Children.Add(tb);
        }

        // ─── Stats & list ────────────────────────────────────────────────────

        private void UpdateStats(int totalReq)
        {
            int realSheets = _sheets.Sum(s => Math.Max(1, s.RepeatCount));
            int placed = _sheets.Sum(s => s.PlacedParts.Count * Math.Max(1, s.RepeatCount));
            double area = _sheets.Sum(s => s.Width * s.Height * Math.Max(1, s.RepeatCount)) / 1e6;
            double totalPartArea = _sheets.Sum(s => s.UsedArea * Math.Max(1, s.RepeatCount));

            TxtStatParts.Text = $"{placed}/{totalReq}";
            TxtStatSheets.Text = realSheets.ToString();
            TxtStatSheets.ToolTip = L("Füüsiliste lehtede koguarv, sealhulgas korduvad paigutused.",
                "Total physical sheets, including repeated layouts.");
            TxtSheetNav.ToolTip = L("Erineva paigutuse number. Sama paigutust võib lõigata mitmel lehel.",
                "Distinct layout number. The same layout may be cut on multiple sheets.");
            // Kiri v2: lehtede mõõdud vihjena (enne eraldi tekstiplokk, mis kordas „Lehti kokku” infot).
            TxtStatArea.ToolTip = _sheets.Count == 0 ? null : string.Join("\n", _sheets.GroupBy(sheet => (sheet.Width, sheet.Height))
                .Select(g => $"{g.Key.Width:0}×{g.Key.Height:0} mm — {g.Sum(sheet => Math.Max(1, sheet.RepeatCount))} " + L("lehte", "sheets")))
                + L($"\n{_sheets.Count} paigutust · {realSheets} füüsilist lehte", $"\n{_sheets.Count} layouts · {realSheets} physical sheets");
            UpdateActiveSheetSummary();
            TxtStatArea.Text = $"{area:F3} m²";
            TxtStatPartArea.Text = $"{totalPartArea / 1e6:F3} m²";
            UpdateRotateStepUi();
            UpdateHumanFactorStat();
            UpdateConsumptionStats();   // 2.7.31: kulu valitud jäägi arvestusega; kiri v2: jääk, praak m² ja praak %

            // Kiri v2 (Jüri 08.11): oluline on praagi protsent, mitte täituvus – suur kaart näitab kogu töö praaki
            // (Σ praak / Σ kulu, korduvad lehed kaasa; sama mis Kalkulatsiooni Exceli lehel „Nesting”).
            var totals = NestMaterialUse.Totals(_sheets, TrimRule());
            TxtStatScrapTotal.Text = _sheets.Count == 0 ? "—" : ScrapText(totals.ScrapPct);
            // Värv: vähe praaki roheline, palju merevaik (sama reegel mis lehe kaardil ja lõuendi märgil). Kaart on tume mõlemas teemas.
            double eff = totals.ConsumedArea > 0 ? 100.0 - totals.ScrapPct : 0;
            TxtStatScrapTotal.Foreground = UtilBrush(eff, onDark: true);
            QueueSummaryRow();          // 27.10 disain: kokkuvõte vahekaartide kohal (debounced – UpdateStats jookseb ka igal vahejoonistusel)

            if (ScrapBar != null)
            {
                double barMaxWidth = ScrapBar.Parent is Border parent ? Math.Max(60, parent.ActualWidth - 4) : 180;
                ScrapBar.Width = Math.Max(0, barMaxWidth * Math.Min(100, totals.ScrapPct) / 100.0);
                ScrapBar.Background = UtilBrush(eff, onDark: true);   // sama värvireegel mis TxtStatScrapTotal (riba rööbas on tume mõlemas teemas)
            }
        }

        /// <summary>Kiri v2 (Jüri 08.11): „Aktiivne leht” samas vormingus mis „Paigutus” (sildid vasakul, väärtused paremal); praak % rõhutatud.</summary>
        private void UpdateActiveSheetSummary()
        {
            UpdateRequiredCutSize();
            UpdateStockRemnantButtons();   // Jüri 10.11 (jäägiladu)
            if(TxtActLayout==null)return;
            var values=new[]{TxtActLayout,TxtActSize,TxtActParts,TxtActUsedLength,TxtActConsumed,TxtActRemnant,TxtActScrapArea,TxtActScrapPct};
            if(_currentSheetIdx<0 || _currentSheetIdx>=_sheets.Count)
            {
                foreach(var v in values){v.Text="—";v.ToolTip=null;}
                ActiveSheetGrid.ToolTip=L("Paigutuse kokkuvõte ilmub pärast arvutamist.","The layout summary appears after calculation.");
                return;
            }
            ActiveSheetGrid.ToolTip=null;
            var sheet=_sheets[_currentSheetIdx];double gap=LayoutGap();var remnant=SheetRemnant.Of(sheet,gap);
            // Kulu, jääk ja praak samast arvestusest mis pildil ja statistikas (SheetConsumption, valitud jäägi arvestus) – ülevaatus 27.10.
            var c=Use(sheet);
            int repeat=Math.Max(1,sheet.RepeatCount);
            TxtActLayout.Text=$"{_currentSheetIdx+1}/{_sheets.Count}";
            TxtActSize.Text=repeat>1?$"{sheet.Width:0}×{sheet.Height:0} mm × {repeat}":$"{sheet.Width:0}×{sheet.Height:0} mm";
            TxtActSize.ToolTip=L($"{repeat} lehte selle paigutusega",$"{repeat} sheets with this layout");
            TxtActParts.Text=sheet.PlacedParts.Count.ToString(CultureInfo.InvariantCulture);
            TxtActUsedLength.Text=$"{remnant.UsedLength:0} mm";
            TxtActConsumed.Text=$"{c.ConsumedArea/1e6:0.000} m²";
            TxtActConsumed.ToolTip=SheetConsumption.Label(_trimMode, SharedState.Settings?.Language=="en");
            TxtActRemnant.Text=$"{c.RemnantArea/1e6:0.000} m²";
            TxtActRemnant.ToolTip=c.NarrowRemnantArea>=1
                ?L($"Kitsas jääk (alla {MinRemnantMm():0} mm) {c.NarrowRemnantArea/1e6:0.000} m² on kulu ja praagi sees.",$"Narrow remnant (under {MinRemnantMm():0} mm) {c.NarrowRemnantArea/1e6:0.000} m² is counted as consumed and scrap.")
                :null;
            TxtActScrapArea.Text=$"{c.ScrapArea/1e6:0.000} m²";
            TxtActScrapPct.Text=ScrapText(c.ScrapPct);
            TxtActScrapPct.ToolTip=LblActScrapPct.ToolTip=ScrapTooltip(sheet,c);
        }

        private void UpdateRequiredCutSize()
        {
            if(TxtRequiredCutSize==null)return;
            // 27.10 disain: lehe mõõdu väljad ja nupud on lehe kaardi paremklõpsu menüüs (SheetsList_ContextMenuOpening).
            double margin=_layoutRules?.Margin??Math.Max(0,TryParseNumber(TxtMargin.Text,10));
            var sizes=_sheets.Select(s=>(Sheet:s,Size:SheetCutSize.Measure(s,margin))).Where(x=>x.Size!=null).ToList();
            if(sizes.Count==0){TxtRequiredCutSize.Text=L("Vajalik tüki mõõt ilmub pärast paigutamist.","Required stock size appears after placement.");return;}
            string active="";
            if(_currentSheetIdx>=0&&_currentSheetIdx<_sheets.Count&&SheetCutSize.Measure(_sheets[_currentSheetIdx],margin) is { } size)
                active=L($"Aktiivne tükk: {size.Width:0}×{size.Height:0} mm ({size.AreaM2:0.000} m²)\n",$"Active stock: {size.Width:0}×{size.Height:0} mm ({size.AreaM2:0.000} m²)\n");
            TxtRequiredCutSize.Text=active+L($"Servavaru {margin:0.##} mm igal küljel.\nVajalikud tükid:\n",$"Edge margin {margin:0.##} mm on every side.\nRequired stock:\n")
                +string.Join("\n",sizes.GroupBy(x=>(x.Size!.Width,x.Size.Height)).Select(g=>$"{g.Key.Width:0}×{g.Key.Height:0} mm × {g.Sum(x=>Math.Max(1,x.Sheet.RepeatCount))}"))
                +L($"\nKokku {sizes.Sum(x=>x.Size!.AreaM2*Math.Max(1,x.Sheet.RepeatCount)):0.000} m² (praegune paigutus).",$"\nTotal {sizes.Sum(x=>x.Size!.AreaM2*Math.Max(1,x.Sheet.RepeatCount)):0.000} m² (current arrangement).");
        }

        /// <summary>27.10 disain: lehe kaardi menüü „Muuda lehe mõõtu…” – mõõdud hüpikaknas (enne väljad Reeglite all). Suund jääb: pikkus = X, laius = Y.</summary>
        private void MiSheetResize_Click(object sender,RoutedEventArgs e)
        {
            if(_isBusy||_currentSheetIdx<0||_currentSheetIdx>=_sheets.Count)return;
            var active=_sheets[_currentSheetIdx];
            // Jüri 10.11 (ülevaatus): laojäägi lehe mõõt on jäägi mõõt.
            if(active.IsStockRemnant){SetStatus(L($"Laojäägi lehe ({active.StockRemnantNumber}) mõõtu ei saa muuta – see on jäägi mõõt. „Tee leht detailide mõõtu” võib seda vähendada.",$"The size of a stock remnant sheet ({active.StockRemnantNumber}) cannot be changed – it is the remnant's size. „Trim sheet to parts” can make it smaller."),StatusKind.Info);return;}
            var size=SheetSizeDialog.Ask(Window.GetWindow(this),CurrentMachine(),(active.Width,active.Height),L("Muuda lehe mõõtu","Edit sheet size"),keepOrientation:true);
            if(size==null)return;
            double width=size.Value.Length,height=size.Value.Width;
            try
            {
                double margin=_layoutRules?.Margin??Math.Max(0,TryParseNumber(TxtMargin.Text,10));
                SheetCutSize.Resize(_sheets[_currentSheetIdx],width,height,margin);
                SharedState.NestSheets=_sheets;
                SharedState.NestOrigin=new NestOrigin(_sheets,SharedState.SelectedMachineId,SharedState.SelectedThicknessMm);
                if(_currentSheetIdx==0&&!_sheets[_currentSheetIdx].IsStockRemnant){TxtSheetW.Text=width.ToString("0.###",System.Globalization.CultureInfo.InvariantCulture);TxtSheetH.Text=height.ToString("0.###",System.Globalization.CultureInfo.InvariantCulture);}
                UpdateStats(SharedState.CalcRows.Sum(r=>r.Quantity));RefreshSheetList();GotoSheet(_currentSheetIdx);
                TxtStatus.Text=L($"Lehe mõõt rakendatud: {width:0.###}×{height:0.###} mm.",$"Sheet size applied: {width:0.###}×{height:0.###} mm.");
                SetStatusKind(StatusKind.Ok);
            }
            catch(ArgumentException ex){SetStatus(ex.Message, StatusKind.Warn);}   // Warn = olekupaneel näitab teadet
        }

        /// <summary>27.10 disain: lehe kaardi menüü „Tee leht detailide mõõtu”.</summary>
        private void MiSheetTrim_Click(object sender,RoutedEventArgs e)
        {
            if(_isBusy||_currentSheetIdx<0||_currentSheetIdx>=_sheets.Count)return;
            double margin=_layoutRules?.Margin??Math.Max(0,TryParseNumber(TxtMargin.Text,10));
            bool stockSheet=_sheets[_currentSheetIdx].IsStockRemnant;
            if(SheetCutSize.Trim(_sheets[_currentSheetIdx],margin) is not { } size)return;
            SharedState.NestSheets=_sheets;
            SharedState.NestOrigin=new NestOrigin(_sheets,SharedState.SelectedMachineId,SharedState.SelectedThicknessMm);
            // Jüri 10.11: laojäägi leht ei muuda peamise lehe formaati (TxtSheetW/H).
            if(_currentSheetIdx==0&&!stockSheet){TxtSheetW.Text=size.Width.ToString("0",System.Globalization.CultureInfo.InvariantCulture);TxtSheetH.Text=size.Height.ToString("0",System.Globalization.CultureInfo.InvariantCulture);}
            UpdateStats(SharedState.CalcRows.Sum(r=>r.Quantity));RefreshSheetList();GotoSheet(_currentSheetIdx);
        }

        /// <summary>Statistika rida „Inimfaktor”: valitud masina käsitsemisajad (Masinad leht) × füüsilised lehed (RepeatCount)
        /// + detailid × s/tk (Core.Services.HumanFactor). Vihje näitab jaotust; masinata või seadmata aegadega „—”.
        /// Lehe kaardi ja olekurea teksti see ei muuda.</summary>
        private void UpdateHumanFactorStat()
        {
            var machine = SharedState.Machines.FirstOrDefault(m => m.Id == SharedState.SelectedMachineId);
            // 2.7.16 (w2-total-ui): human_factor.json laetud ja masin kaalupõhine → read „Masinaaeg”, „Inimfaktor”, „Koguaeg”
            // JobTimeService.For järgi (NestPage.TotalTime.cs). Laadimata (null) või legacy-masin → rida „Inimfaktor” täpselt 2.7.15;
            // legacy-masinal lisanduvad „Masinaaeg” ja „Koguaeg” (inimfaktor JobTime'is = HumanFactor.Job bitt-täpselt).
            var cfg = SharedState.HumanFactor;
            if (FinestSteelCalculator.App.Wpf.Services.JobTimeText.IsWeighted(cfg, machine))
            {
                ShowTotalTimeStats(machine!, CurrentNestJobTime(machine), keepLegacyHumanRow: false);
                return;
            }
            // Legacy-masin (plokk mode = legacy või migratsioon tegemata): masinaaeg ja koguaeg JobTime'ist, inimfaktori rida 2.7.15.
            // Plokita masin (failile tundmatu) või seadistus laadimata: ainult 2.7.15 rida.
            if (cfg != null && machine != null && cfg.IsLegacyFor(machine)) ShowTotalTimeStats(machine, CurrentNestJobTime(machine), keepLegacyHumanRow: true);
            else SetTotalTimeRowsVisible(false);
            var hf = FinestSteelCalculator.Core.Services.HumanFactor.Job(machine, _sheets);
            if (machine == null || !FinestSteelCalculator.Core.Services.HumanFactor.IsConfigured(machine))
            {
                TxtStatHumanFactor.Text = "—";
                TxtStatHumanFactor.ToolTip = LblStatHumanFactor.ToolTip = machine == null
                    ? L("Vali masin – käsitsemisajad on Masinate lehel.", "Select a machine – handling times are on the Machines page.")
                    : L($"Masinal „{machine.Name}” ei ole käsitsemisaegu seatud (Masinad → Inimfaktor).",
                        $"Machine \"{machine.Name}\" has no handling times set (Machines → Human factor).");
                return;
            }
            TxtStatHumanFactor.Text = $"{hf.TotalMinutes:F1} min";
            TxtStatHumanFactor.ToolTip = LblStatHumanFactor.ToolTip = L(
                $"{hf.PhysicalSheets} lehte × {hf.SheetMinutesEach:0.##} min/leht = {hf.SheetsMinutes:0.#} min + {hf.Parts} detaili × {hf.PartSecondsEach:0.##} s/tk = {hf.PartsMinutes:0.#} min (masin {machine.Name})",
                $"{hf.PhysicalSheets} sheets × {hf.SheetMinutesEach:0.##} min/sheet = {hf.SheetsMinutes:0.#} min + {hf.Parts} parts × {hf.PartSecondsEach:0.##} s/pc = {hf.PartsMinutes:0.#} min (machine {machine.Name})");
        }

        private void RefreshSheetList()
        {
            EnsureListVirtualization();                              // 2.7.17 (U4): ainult nähtavad kaardid
            _ignoreSelChange = true;
            // Until the new thumbnails are drawn, each card keeps the previous one at its position instead of flashing empty.
            var previous = SheetsList.ItemsSource as List<SheetCardItem>;
            SheetsList.ItemsSource = null;

            var items = _sheets.Select((s, i) =>
            {
                // Lehe kasutatud pind üks kord (UsedArea käib iga kutsega kõik lehe detailid läbi).
                double usedArea = s.UsedArea;
                // 27.10 disain: sama värvireegel ja sama jäägi arvestus mis lõuendil. Kiri v2: kaardil praagi protsent (mitte täituvus).
                var use = NestMaterialUse.Of(s, TrimRule());
                double eff = EffectivePct(use);

                return new SheetCardItem
                {
                    // Jüri 10.11 (jäägiladu): laojäägi leht on kaardil „Jääk J-0012”.
                    Title = s.IsStockRemnant ? $"{StockRemnants.SheetLabel(s.StockRemnantNumber, SharedState.Settings?.Language == "en")} · {s.Width:0}×{s.Height:0}  #{i + 1}"
                        : $"{s.Width:0}×{s.Height:0} mm  #{i + 1}",
                    // Lehe pindala on igal kaardil sama ja „Üksik leht” ei ütle midagi – kaardil ainult see, mis lehti eristab.
                    Meta = s.RepeatCount > 1 ? L($"{s.PlacedParts.Count} detaili · sama paigutus {s.RepeatCount}×", $"{s.PlacedParts.Count} parts · same layout {s.RepeatCount}×")
                                             : L($"{s.PlacedParts.Count} detaili", $"{s.PlacedParts.Count} parts"),
                    RepeatText = string.Empty,
                    AreaText = $"Kulu {usedArea / 1e6:0.###} · vaba {Math.Max(0, s.Width * s.Height - usedArea) / 1e6:0.###} m²",
                    RemnantText = use.RemnantArea < 1 ? L("Jääki ei jää", "No remnant") : L($"Jääk {use.RemnantArea / 1e6:0.00} m²", $"Remnant {use.RemnantArea / 1e6:0.00} m²"),
                    UtilText = L("Praak ", "Scrap ") + ScrapText(use.ScrapPct),
                    UtilLevel = UtilLevel(eff),
                    UtilBarWidth = Math.Max(8, Math.Min(92, use.ScrapPct * 0.92)),
                    Rebuild = previous != null && i < previous.Count && previous[i].Rebuild,
                    PreviewImage = previous != null && i < previous.Count ? previous[i].PreviewImage : null
                };
            }).ToList();

            foreach (var item in items)
                item.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(SheetCardItem.Rebuild)) SyncRebuildAll(); };
            SheetsList.ItemsSource = items;
            SyncRebuildAll();
            _ignoreSelChange = false;
            StartSheetPreviews(items);

            TxtSheetNav.Text = _sheets.Count == 0 ? "0/0" : $"{Math.Clamp(_currentSheetIdx, 0, _sheets.Count - 1) + 1}/{_sheets.Count}";
            if (_sheets.Count > 0)
                SheetsList.SelectedIndex = Math.Clamp(_currentSheetIdx, 0, _sheets.Count - 1);

            RefreshAvailablePartsTray();
            RefreshSheetSizeList();   // kiri p 2.1.6.4.2: lehtede nimekirja veerg „Lehti” (mitu lehte sellest mõõdust nesting kasutab)
        }

        /// <summary>Draws the sheet thumbnails on a worker thread, so many sheets never block the UI; a newer sheet list
        /// abandons an older one. Placements are copied first because manual edits may move parts in the meantime.</summary>
        private void StartSheetPreviews(List<SheetCardItem> items)
        {
            int generation = ++_sheetPreviewGeneration;
            var copies = _sheets.Select(s => new NestSheet
            {
                Width = s.Width, Height = s.Height,
                PlacedParts = s.PlacedParts.Take(200).Select(pp => new PlacedPart { Part = pp.Part, X = pp.X, Y = pp.Y,
                    AngleDegrees = pp.AngleDegrees, MirrorX = pp.MirrorX, MirrorY = pp.MirrorY }).ToList()
            }).ToList();
            Task.Run(() =>
            {
                try
                {
                    for (int i = 0; i < copies.Count && generation == Volatile.Read(ref _sheetPreviewGeneration); i++)
                    {
                        var image = BuildSheetPreviewImage(copies[i]);
                        var item = items[i];
                        Dispatcher.InvokeAsync(() => { if (generation == _sheetPreviewGeneration) item.PreviewImage = image; },
                            DispatcherPriority.Background);
                    }
                }
                catch (Exception ex)
                {
                    // Thumbnails are cosmetic; the sheet itself is drawn from the layout.
                    Dispatcher.InvokeAsync(() => AppLogger.LogException("Nesting", ex, "Sheet preview failed"));
                }
            });
        }

        // ─── Params ──────────────────────────────────────────────────────────

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.Handled || InputKeys.IsTypingText(e.OriginalSource) || InputKeys.IsTypingText(Keyboard.FocusedElement)) return;
            if (e.Key == Key.PageUp) { if (_currentSheetIdx > 0) GotoSheet(_currentSheetIdx - 1); e.Handled = true; return; }
            if (e.Key == Key.PageDown) { if (_currentSheetIdx < _sheets.Count - 1) GotoSheet(_currentSheetIdx + 1); e.Handled = true; return; }
            if (_isBusy) return;
            if (_selected == null || _currentSheetIdx >= _sheets.Count)
                return;
            // Tekstiväljal (vahe, aar, lehe mõõt, nurgad) kirjutatud klahv ei liiguta ega pööra detaili.
            if (InputKeys.IsTypingText(e.OriginalSource) || InputKeys.IsTypingText(Keyboard.FocusedElement))
                return;

            double step = (Keyboard.IsKeyDown(Key.LeftCtrl) || Keyboard.IsKeyDown(Key.RightCtrl)) ? 10 : 1;
            switch (e.Key)
            {
                case Key.R:
                    RotateSelected(GetRotateStep());
                    e.Handled = true;
                    break;
                case Key.Left when (Keyboard.Modifiers & ModifierKeys.Control) != 0:
                    MoveSelectedBy(-step, 0);
                    e.Handled = true;
                    break;
                case Key.Right when (Keyboard.Modifiers & ModifierKeys.Control) != 0:
                    MoveSelectedBy(step, 0);
                    e.Handled = true;
                    break;
                case Key.Up:
                    MoveSelectedBy(0, step);
                    e.Handled = true;
                    break;
                case Key.Down:
                    MoveSelectedBy(0, -step);
                    e.Handled = true;
                    break;
                case Key.Delete:
                case Key.Back:
                    if (DeleteSelectedPart())
                        e.Handled = true;
                    break;
            }
        }

        /// <summary>Fallback only where a wrong number cannot reach a layout (project state, display);
        /// manual edits and nesting check the fields first with <see cref="TryReadManualRules"/> / <see cref="TryParseParams"/>.</summary>
        private static double TryParseNumber(string? text, double fallback)
            => NumberInput.TryParse(text, out var value, "mm", "°") ? value : fallback;

        /// <summary>Paksus, mille järgi <see cref="PartSpacingPolicy"/> detailide vahe arvutab. Read nestitakse oma
        /// paksusega (<see cref="CalcRowItem.Thickness"/> on tabelis muudetav; BOX/hinnangulised read hoiavad oma paksust),
        /// seega võetakse nestitavate ridade (paksus > 0) SUURIM paksus; ridu pole → Kalkulatsioonis valitud paksus;
        /// sedagi pole → 1 mm ja Known = false. Label ütleb vihjes, milline paksus võeti, ja mainib erinevaid ridade paksusi.</summary>
        private static (double Mm, bool Known, string Label) SpacingPolicyThickness()
        {
            double max = 0, min = double.PositiveInfinity;
            foreach (var row in SharedState.CalcRows)
            {
                double t = row.Thickness;
                if (!double.IsFinite(t) || t <= 0) continue;
                if (t > max) max = t;
                if (t < min) min = t;
            }
            if (max > 0)
                return (max, true, min < max
                    ? L($"Ridade suurim paksus {max:0.##} mm (ridade paksused erinevad: {min:0.##}–{max:0.##} mm; iga paksus nestitakse eraldi, tühja välja korral oma paksuse vahega)",
                        $"Largest row thickness {max:0.##} mm (row thicknesses differ: {min:0.##}–{max:0.##} mm; every thickness is nested separately, with a blank field at its own thickness' spacing)")
                    : L($"Ridade suurim paksus {max:0.##} mm", $"Largest row thickness {max:0.##} mm"));
            if (SharedState.SelectedThicknessMm is > 0)
                return (SharedState.SelectedThicknessMm.Value, true,
                    L($"Kalkulatsioonis valitud paksus {SharedState.SelectedThicknessMm.Value:0.##} mm",
                      $"Thickness {SharedState.SelectedThicknessMm.Value:0.##} mm selected in Calculation"));
            return (1, false, L("Paksus teadmata (eeldus 1 mm)", "Thickness unknown (1 mm assumed)"));
        }

        /// <summary>2.7.28: Kalkulatsiooni read, mille paksus on valimata (≤ 0 või määramata): nestimine ja nesti eksport peatuvad selge teatega.</summary>
        internal static bool HasRowsWithoutThickness()
            => SharedState.CalcRows.Any(r => !(r.Thickness > 0) || !double.IsFinite(r.Thickness));

        internal static string RowsWithoutThicknessMessage()
            => L("Mõnel real on paksus valimata: vali Kalkulatsioonis paksus.",
                 "Some rows have no thickness selected: select the thickness in Calculation.");

        /// <summary>2.7.28: TwinLine (ühislõige) kiire laius seadetest (<c>twinline_beam_mm</c>, 0–2 mm, vaikimisi 0,125). Sisse lülitatud
        /// TwinLine'i korral on see kahe detaili vaheline vahe.</summary>
        private static double TwinLineBeamFromSettings()
            => PartSpacingPolicy.NormalizeBeamMm(SharedState.Settings?.TwinLineBeamMm ?? PartSpacingPolicy.DefaultTwinLineBeamMm);

        private static string TwinLineBeamText() => TwinLineBeamFromSettings().ToString("0.###", CultureInfo.CurrentCulture);

        /// <summary>The TwinLine (common cut) switch of the page. 2.7.29: on only with a machine that allows TwinLine (Laser 1, Star 12).</summary>
        private bool TwinLineOn => ChkTwinLine?.IsChecked == true && SharedState.SelectedMachineAllowsTwinLine;

        /// <summary>2.7.29 kontroll: the layout on the page was built with TwinLine on (two TwinLine parts 0.125 mm apart), but the machine now selected
        /// does not allow TwinLine (the machine was changed after the nest, or the project was opened with another machine, or the Machines page
        /// switched TwinLine off). The layout keeps the rules it was built with, so without this check it could still be edited, rebuilt and exported
        /// for a machine that must not cut it. A layout without placed parts is not affected.</summary>
        private bool TwinLineLayoutBlocked(out string message)
        {
            message = string.Empty;
            if (_layoutRules is not { IsTwinLine: true } || SharedState.SelectedMachineAllowsTwinLine || !_sheets.Any(s => s.PlacedParts.Count > 0)) return false;
            message = L($"Paigutus on tehtud TwinLine'iga, mida masin {MachineLabel()} ei luba (lubatud ainult Laser 1 ja Star 12). Käsitsi muutmine, uuesti arvutamine ja eksport on peatatud: arvuta paigutus uuesti (TwinLine on selle masinaga väljas) või vali TwinLine'i lubav masin.",
                $"The layout was built with TwinLine, which machine {MachineLabel()} does not allow (only Laser 1 and Star 12). Manual editing, recalculating and export are stopped: calculate the layout again (TwinLine is off with this machine) or select a machine that allows TwinLine.");
            return true;
        }

        /// <summary>Shows <see cref="TwinLineLayoutBlocked"/>'s message in the status line and tells the caller to stop.</summary>
        private bool StopForTwinLineMachine()
        {
            if (!TwinLineLayoutBlocked(out var message)) return false;
            TxtStatus.Text = message;
            SetStatusKind(StatusKind.Error);
            return true;
        }

        /// <summary>The ordinary spacing the next nest would use between parts (the field or the automatic rule). 2.7.29: the field is never locked – with
        /// TwinLine on the ordinary spacing still applies to every pair except two TwinLine parts.</summary>
        private double CurrentGap() => ResolvedGapForDisplay();

        private void ChkTwinLine_Changed(object sender, RoutedEventArgs e) => ApplyTwinLineUi();

        private void OnTwinLineMachineChanged()
        {
            if (Dispatcher.CheckAccess()) ApplyTwinLineMachine();
            else Dispatcher.BeginInvoke(new Action(() => ApplyTwinLineMachine()));
        }

        /// <summary>Selected machine name for messages ("masin valimata" when none).</summary>
        private static string MachineLabel()
        {
            var machine = SharedState.Machines.FirstOrDefault(m => string.Equals(m.Id, SharedState.SelectedMachineId, StringComparison.OrdinalIgnoreCase));
            return machine == null ? L("masin valimata", "no machine selected") : $"„{machine.Name}”";
        }

        /// <summary>2.7.29 (Jüri 14.10): the TwinLine check box is enabled only with a machine that allows TwinLine. Selecting another machine while it is on
        /// switches it off with a clear message (status line and log); the layout on the page stays, and its rules keep what it was built with.</summary>
        public void ApplyTwinLineMachine()
        {
            if (ChkTwinLine == null) return;
            bool allowed = SharedState.SelectedMachineAllowsTwinLine;
            ChkTwinLine.IsEnabled = allowed;
            ChkTwinLine.Visibility = allowed ? Visibility.Visible : Visibility.Collapsed;   // 27.10 disain: „Täpsem” all ainult lubaval masinal
            ChkTwinLine.ToolTip = allowed
                ? L("Sees: kahe TwinLine-detaili vahele jääb kiire laius (Seaded: TwinLine kiire laius, vaikimisi 0,125 mm), kõigile teistele paaridele tavaline detaili vahe. Detaili TwinLine seatakse vahekaardil „Detail” (ristkülikud on vaikimisi sees).\nVäljas: kõigile paaridele tavaline detaili vahe.",
                    "On: the spacing between two TwinLine parts is the beam width (Settings: TwinLine beam width, 0.125 mm by default), every other pair keeps the ordinary part spacing. A part's TwinLine is set in the TwinLine column of the Calculation table (rectangles are on by default).\nOff: every pair keeps the ordinary part spacing.")
                : L("TwinLine ei ole selle masinaga lubatud. Seda saavad kasutada ainult Laser 1 ja Star 12 (Masinad → TwinLine).",
                    "TwinLine is not allowed with this machine. Only Laser 1 and Star 12 can use it (Machines → TwinLine).");
            if (!allowed && ChkTwinLine.IsChecked == true)
            {
                ChkTwinLine.IsChecked = false; // Unchecked → ApplyTwinLineUi
                string text = L($"TwinLine lülitati välja: masin {MachineLabel()} ei luba TwinLine'i (lubatud ainult Laser 1 ja Star 12; Masinad → TwinLine).",
                    $"TwinLine was switched off: machine {MachineLabel()} does not allow TwinLine (only Laser 1 and Star 12; Machines → TwinLine).");
                TxtStatus.Text = text;
                SetStatusKind(StatusKind.Warn);
                AppLogger.Log("Nesting", "TwinLine switched off: machine does not allow TwinLine (" + MachineLabel() + ")");
            }
            ApplyTwinLineUi();
            AppendTwinLineLayoutNotice();
        }

        /// <summary>2.7.29 kontroll: a TwinLine layout on a machine that does not allow TwinLine is named in the status line (once), next to any other message.</summary>
        internal void AppendTwinLineLayoutNotice()
        {
            if (TxtStatus == null || !TwinLineLayoutBlocked(out var message)) return;
            if (!TxtStatus.Text.Contains(message))
            {
                TxtStatus.Text = TxtStatus.Text.Length == 0 ? message : TxtStatus.Text + " " + message;
                AppLogger.Log("Nesting", "TwinLine layout on a machine that does not allow TwinLine (" + MachineLabel() + "): editing, rebuilding and export are stopped");
            }
            SetStatusKind(StatusKind.Warn);
        }

        /// <summary>Keeps the hint under the rules and the shared state in step with the switch.</summary>
        private void ApplyTwinLineUi()
        {
            if (TxtGap == null) return;
            SharedState.NestTwinLine = TwinLineOn;
            var (thickness, _, thicknessLabel) = SpacingPolicyThickness();
            TxtGapRecommendation.Text = GapRecommendationText(thickness, thicknessLabel);
        }

        private string GapRecommendationText(double thickness, string thicknessLabel)
        {
            string ordinary = L($"{thicknessLabel}: väikseim vahe {PartSpacingPolicy.MinimumMm(thickness):0.##} mm; tühi väli valib automaatselt {PartSpacingPolicy.AutomaticMm(thickness):0.##} mm. 0 mm ei ole lubatud.",
                $"{thicknessLabel}: minimum spacing {PartSpacingPolicy.MinimumMm(thickness):0.##} mm; blank uses {PartSpacingPolicy.AutomaticMm(thickness):0.##} mm automatically. 0 mm is not allowed.");
            return TwinLineOn
                ? ordinary + L($" TwinLine on sees: kahe TwinLine-detaili vahe on kiire laius {TwinLineBeamText()} mm, kõigil teistel paaridel tavaline vahe. Lehe servavaru ei muutu.",
                    $" TwinLine is on: the spacing between two TwinLine parts is the beam width {TwinLineBeamText()} mm, every other pair keeps the ordinary spacing. The sheet edge margin does not change.")
                : ordinary;
        }

        /// <summary>The ordinary spacing rule's value (field or automatic).</summary>
        private double ResolvedGapForDisplay() => string.IsNullOrWhiteSpace(TxtGap?.Text)
            ? PartSpacingPolicy.AutomaticMm(SpacingPolicyThickness().Mm)
            : TryParseNumber(TxtGap!.Text, 10);

        private bool TryReadGap(out double gap)
        {
            double thickness = SpacingPolicyThickness().Mm;
            if (string.IsNullOrWhiteSpace(TxtGap?.Text))
            {
                gap = PartSpacingPolicy.AutomaticMm(thickness);
                InputFeedback.Clear(TxtGap);
                return true;
            }
            double minimum = PartSpacingPolicy.MinimumMm(thickness);
            return InputFeedback.Number(TxtGap, out gap,
                L($"Paksusel {thickness:0.##} mm on väikseim käsitsi määratav vahe {minimum:0.##} mm. Tühjaks jättes kasutatakse automaatset vahet. 0 mm ei ole lubatud: väiksem vahe kui see on ainult TwinLine'iga (Laser 1, Star 12) kahe TwinLine-detaili vahel.",
                  $"At {thickness:0.##} mm thickness, the minimum manual spacing is {minimum:0.##} mm. Leave blank for automatic spacing. 0 mm is not allowed: a smaller spacing exists only with TwinLine (Laser 1, Star 12) between two TwinLine parts."),
                value => PartSpacingPolicy.IsAllowed(value, thickness), "mm");
        }

        private bool TryReadMargin(out double margin)
            => InputFeedback.Number(TxtMargin, out margin, "Aar peab olema arv ≥ 0 mm (nt 10 või 7,5).", v => v >= 0, "mm");

        /// <summary>Gap, margin and (when <paramref name="angles"/>) the default angles for manual edits. When a field
        /// cannot be read nothing is changed: the field is red and the status says why (before, 5 / 10 mm or all
        /// angles were used silently).</summary>
        private bool TryReadManualRules(out double gap, out double margin, bool angles = false)
        {
            bool ok = TryReadGap(out gap) & TryReadMargin(out margin);
            string angleError = string.Empty;
            bool anglesOk = !angles || AngleRanges.TryParse(TxtAllowedAngles?.Text, out _, out angleError);
            if (angles)
                InputFeedback.Show(TxtAllowedAngles, anglesOk, angleError);
            if (ok && anglesOk)
                return true;
            SetManualStatus(anglesOk
                ? "Vahe või aar ei ole arv – paranda punasega märgitud väli. Paigutust ei muudetud."
                : angleError + " Paigutust ei muudetud.");
            return false;
        }

        private void MoveSelectedBy(double dx, double dy)
        {
            if (_selected == null || _currentSheetIdx >= _sheets.Count)
                return;

            var sheet = _sheets[_currentSheetIdx];
            if (!TryGetEditRules(out var rules))
                return;
            double margin = rules.Margin;
            double nx = Math.Max(margin, Math.Min(sheet.Width - margin - _selected.Width, _selected.X + dx));
            double ny = Math.Max(margin, Math.Min(sheet.Height - margin - _selected.Height, _selected.Y + dy));
            if (WouldOverlap(_selected, sheet.PlacedParts, nx, ny, rules))
                return;

            _selected.X = nx;
            _selected.Y = ny;
            DrawSheet(_currentSheetIdx);
            ShowSelInfo(_selected);
        }

        /// <summary>2.7.31: viimane lehemõõdu viga (automaatsel nestingul olekureale, hüpikakent ei ava).</summary>
        private string? _lastParamsError;

        private bool TryParseParams(out double gap, out double margin, out List<(double Width, double Height, string Name)> sheetOptions)
        {
            sheetOptions = new();
            _lastParamsError = null;
            // Kõik väljad kontrollitakse (ja vigased märgitakse) enne tagasipöördumist.
            bool ok = TryReadGap(out gap) & TryReadMargin(out margin);
            ok &= TryParsePrimarySheet(out var primary);
            // Märgitud, kuid vigane leht 2/3 peatab arvutuse; varem jäeti see vaikselt välja.
            ok &= TryParseSecondarySheet(out var secondary);
            ok &= TryParseThirdSheet(out var third);
            if (!ok)
                return false;

            var raw = new List<(double Width, double Height, string Name)> { primary };

            if (secondary is { } second)
                raw.Add(second);

            if (third is { } thirdSheet)
                raw.Add(thirdSheet);

            var extraSizes = new List<string>();
            foreach (var extra in _extraSheets)
            {
                string size = $"{extra.WidthText}x{extra.HeightText}";
                if (!SharedState.TryParseSheetSize(size, out double w, out double h) || w <= 0 || h <= 0)
                {
                    _lastParamsError = $"{extra.Label}: sisesta kehtiv lehemõõt millimeetrites.";
                    if (!_silentParams && !_automaticRun) MessageBox.Show(_lastParamsError, "Lehemõõt", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return false;
                }
                raw.Add((w, h, extra.Label));
                extraSizes.Add($"{w:0.##}x{h:0.##}");
            }
            SharedState.AdditionalSheetSizes = extraSizes;
            var machine = SharedState.Machines.FirstOrDefault(m => m.Id == SharedState.SelectedMachineId);
            if (machine != null)
            {
                var invalid = raw.FirstOrDefault(sheet => !MachineSheetPolicy.Fits(machine, sheet.Width, sheet.Height));
                if (invalid.Width > 0)
                {
                    var bed = MachineSheetPolicy.Bed(machine);
                    _lastParamsError = $"Leht {invalid.Width:0} × {invalid.Height:0} mm ei mahu masinale „{machine.Name}”. Lubatud tööala: {bed.Width:0} × {bed.Height:0} mm. Vali väiksem leht või teine masin.";
                    if (!_silentParams && !_automaticRun) MessageBox.Show(_lastParamsError,
                        "Leht ületab masina tööala", MessageBoxButton.OK, MessageBoxImage.Error);
                    return false;
                }
            }

            SharedState.PrimarySheetSizeText = SharedState.FormatSheetSize(primary.Width, primary.Height);
            SharedState.UseSecondarySheet = secondary.HasValue;
            SharedState.SecondarySheetSizeText = secondary is { } secondSize
                ? SharedState.FormatSheetSize(secondSize.Width, secondSize.Height) : string.Empty;
            SharedState.UseTertiarySheet = third.HasValue;
            SharedState.TertiarySheetSizeText = third is { } thirdSize
                ? SharedState.FormatSheetSize(thirdSize.Width, thirdSize.Height) : string.Empty;

            var mode = (CbSheetPriority.SelectedItem as ComboBoxItem)?.Tag as string ?? DefaultSheetPriority;
            SharedState.SheetPriorityMode = mode;

            IEnumerable<(double Width, double Height, string Name)> ordered = mode switch
            {
                "SmallestFirst" => raw.OrderBy(s => s.Width * s.Height).ThenBy(s => s.Width).ThenBy(s => s.Height),
                "LargestFirst" => raw.OrderByDescending(s => s.Width * s.Height).ThenByDescending(s => s.Width).ThenByDescending(s => s.Height),
                _ => raw
            };

            foreach (var sheet in ordered)
            {
                bool same = sheetOptions.Any(existing =>
                    Math.Abs(existing.Width - sheet.Width) < 0.001 &&
                    Math.Abs(existing.Height - sheet.Height) < 0.001);
                if (!same)
                    sheetOptions.Add(sheet);
            }

            return sheetOptions.Count > 0;
        }

        public bool SyncSheetSettingsForSave() => TryParseParams(out _, out _, out _);

        /// <summary>2.7.31 (partiid): partii vahetusel ja koondekspordil loetakse väljad ilma hüpikakendeta (vigane väli jääb punaseks).</summary>
        private bool _silentParams;
        public bool SyncSheetSettingsSilently()
        {
            _silentParams = true;
            try { return TryParseParams(out _, out _, out _); }
            finally { _silentParams = false; }
        }
    }
}
