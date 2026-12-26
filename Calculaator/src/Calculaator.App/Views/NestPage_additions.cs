using FinestSteelCalculator.Core.Geometry;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.App.Wpf.Models;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Services;
using Microsoft.Win32;

using MessageBox = FinestSteelCalculator.App.Wpf.Services.LocalizedMessageBox;

namespace FinestSteelCalculator.App.Wpf.Views;

public partial class NestPage
{
    private readonly List<Part> _manualParts = new();

    private (Part Part, int Sheet, double X, double Y, double Angle)? _lastRemoved;

    /// <summary>Lohistamise andmevorming: detailide nimekirja rida (<see cref="CalcRowItem"/>) lõuendile (27.10 disain; endine detailisalv).</summary>
    public static readonly string PartDragFormat = typeof(CalcRowItem).FullName!;

    private void BtnSvgNest_Click(object s, RoutedEventArgs e)
    {
        TxtStatus.Text = "SVGnest integratsioon on eemaldatud. Kasuta uut nestingu mootorit.";
        SetStatusKind(StatusKind.Info);   // lähtestab ka hoiatuspaneeli
        MessageBox.Show(
            "SVGnest vana aken on sellest versioonist eemaldatud. Kasuta programmi enda nestingu mootorit.",
            "SVGnest eemaldatud",
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }

    public void OpenCadImportDialog()
    {
        BtnImportDxfToNest_Click(this, new RoutedEventArgs());
    }

    /// <summary>2.7.31 (partiid): nesting arvutab – partiid ei saa siis vahetada.</summary>
    public bool IsBusy => _isBusy;


    public ProjectNestingState CaptureProjectNestingState()
    {
        return ExportProjectNestingState();
    }

    public void RestoreProjectNestingState(ProjectNestingState? state)
    {
        ImportProjectNestingState(state);
    }

    private void BtnAddManualPart_Click(object s, RoutedEventArgs e)
    {
        var dlg = new AddManualPartDialog(SharedState.SelectedThicknessMm) { Owner = Window.GetWindow(this) };
        if (dlg.ShowDialog() != true || dlg.ResultPart == null)
            return;

        var part = dlg.ResultPart;
        _manualParts.Add(part);
        RefreshManualPartsList();

        SharedState.CalcRows.Add(new CalcRowItem
        {
            Name = part.Name,
            WidthMm = part.WidthMm,
            HeightMm = part.HeightMm,
            ThicknessMm = part.ThicknessMm,
            Quantity = part.Quantity,
            PerimeterMm = part.PerimeterMm,
            PierceCount = part.PierceCount,
            FilePath = string.Empty,
            Outlines = part.Outlines ?? new(),
            OpenCutPaths = PartPathGeometry.CopyAll(part.OpenCutPaths),
            EngravingPaths = PartPathGeometry.CopyAll(part.EngravingPaths)
        });

        var dims = GetBasePartSize(part);
        TxtStatus.Text = $"Lisatud käsitsi: {part.Name} ({dims.Width:0}×{dims.Height:0} mm)";
        SetStatusKind(StatusKind.Ok);
        AppLogger.Log("Nesting", $"Manual part added: {part.Name} {part.WidthMm:0}x{part.HeightMm:0} qty={part.Quantity}");
    }

    /// <summary>2.7.28: CAD nestingusse imporditud detaili paksus: detaili enda paksus (BOX) jääb, muidu operaatori valitud paksus või 0
    /// (valimata). Programm ei vali paksust ise.</summary>
    internal static double ImportedPartThickness(double ownThicknessMm)
        => ownThicknessMm > 0 ? ownThicknessMm : SharedState.SelectedThicknessMm is > 0 ? SharedState.SelectedThicknessMm.Value : 0;

    // 27.10 disain: Reeglite „Käsitsi detailid” loend eemaldatud – _manualParts ei läinud nestingusse; detailid on Kalkulatsiooni ridades
    // (eemaldamine vasakult detailide nimekirjast, paigutatud detail lõuendil Delete-klahviga).
    private void RefreshManualPartsList()
    {
        RefreshAvailablePartsTray();
    }

    private async void BtnImportDxfToNest_Click(object s, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Vali DXF fail nestingu jaoks",
            Filter = "DXF failid (*.dxf)|*.dxf|Kõik failid|*.*",
            Multiselect = true
        };
        if (dlg.ShowDialog() != true)
            return;

        int added = 0;
        if (!ServiceLocator.TryGet<IDxfImportService>(out var dxfService) || dxfService is null)
        {
            TxtStatus.Text = "DXF teenus ei ole registreeritud.";
            SetStatusKind(StatusKind.Error);
            return;
        }

        // ParseAsync töötab taustalõimel; ühikud (mm) ja kogused nagu kalkulatsiooni lehe impordis.
        var parsed = new List<(string File, DxfParseResult Result)>();
        string? lastError = null;
        using (var progress = new DxfImportProgress(Window.GetWindow(this), dlg.FileNames.Length))
        {
            for (int n = 0; n < dlg.FileNames.Length; n++)
            {
                string file = dlg.FileNames[n];
                progress.Report(n + 1, file);
                try { parsed.Add((file, await dxfService.ParseAsync(file, null, progress.Token))); }
                catch (OperationCanceledException)
                {
                    TxtStatus.Text = "Import katkestati.";
                    SetStatusKind(StatusKind.Warn);
                    return;
                }
                catch (Exception ex)
                {
                    lastError = $"Viga: {System.IO.Path.GetFileName(file)}: {ex.Message}";
                    AppLogger.LogException("Nesting", ex, $"DXF import to nesting failed: {file}");
                }
            }
        }
        // Kiri v2 (Jüri 08.11): failide nimekirja akent pole – ühik on millimeeter (nagu aknas), kogus failist või failinimest (linnukesega).
        bool quantityFromName = ImportPreferences.QuantityFromFileName;
        foreach (var (file, result) in parsed) CalcPage.ApplyFileNameQuantity(file, result, quantityFromName);
        if (parsed.Count > 0)
        {
            // Millimeetritena loetud faili ei loeta uuesti; teise mõõtkavaga loetud fail loetakse (tolerantsid on mm-is).
            var reread = ImportUnits.ConfirmMillimetres(parsed);
            using var progress = new DxfImportProgress(Window.GetWindow(this), reread.Count);
            for (int n = reread.Count - 1; n >= 0; n--)
            {
                int i = reread[n];
                progress.Report(reread.Count - n, parsed[i].File);
                try
                {
                    var again = await dxfService.ParseAsync(parsed[i].File, new DxfImportOptions(ImportUnits.MillimetreScale), progress.Token);
                    CalcPage.ApplyFileNameQuantity(parsed[i].File, again, quantityFromName);
                    parsed[i] = (parsed[i].File, again);
                }
                catch (OperationCanceledException)
                {
                    TxtStatus.Text = "Import katkestati.";
                    SetStatusKind(StatusKind.Warn);
                    return;
                }
                catch (Exception ex)
                {
                    lastError = $"Viga: {System.IO.Path.GetFileName(parsed[i].File)}: {ex.Message}";
                    parsed.RemoveAt(i);
                }
            }
        }

        int attention = 0;
        foreach (var (file, result) in parsed)
        {
            var part = result.Part;
            if (result.NeedsAttention) attention++;
            var parts = MultiPartDxfDetector.Detect(part);
            foreach (var p in parts)
            {
                // Split parts keep the file's import findings.
                foreach (var key in new[] { "import_status", "import_diagnostics", "dxf_insunits", "units_confirmed", "unit_scale" })
                    if (part.SourceMeta.TryGetValue(key, out var value)) p.SourceMeta.TryAdd(key, value);
                // 2.7.28: paksust ei vali programm; detaili enda paksus (BOX) jääb, muidu operaatori valitud paksus või 0 (valimata)
                p.ThicknessMm = ImportedPartThickness(p.ThicknessMm);
                _manualParts.Add(p);
                SharedState.CalcRows.Add(new CalcRowItem
                {
                    Name = p.Name,
                    SourceType = p.SourceType,
                    SourceMeta = new(p.SourceMeta),
                    WidthMm = p.WidthMm,
                    HeightMm = p.HeightMm,
                    ThicknessMm = p.ThicknessMm,
                    Quantity = Math.Max(1, p.Quantity),
                    PerimeterMm = p.PerimeterMm,
                    PierceCount = p.PierceCount,
                    FilePath = file,
                    Outlines = p.Outlines ?? new(),
                    Contours = p.Contours ?? new(),
                    OpenCutPaths = PartPathGeometry.CopyAll(p.OpenCutPaths),
                    EngravingPaths = PartPathGeometry.CopyAll(p.EngravingPaths)
                });
                added++;
            }

            AppLogger.Log("Nesting", $"DXF imported to nesting: {System.IO.Path.GetFileName(file)} -> {parts.Count} part(s), status {part.SourceMeta.GetValueOrDefault("import_status")}");
        }

        RefreshManualPartsList();
        if (added > 0 && attention == 0 && lastError == null)
        {
            TxtStatus.Text = $"{added} detaili imporditud nestingusse. Vajuta 'Arvuta nesting'.";
            SetStatusKind(StatusKind.Ok);
            if (HasRowsWithoutThickness())   // 2.7.28: paksust ei vali programm
            {
                TxtStatus.Text = L($"{added} detaili imporditud nestingusse. Paksus on valimata: vali see Kalkulatsioonis, siis vajuta 'Arvuta nesting'.",
                    $"{added} part(s) imported to nesting. The thickness is not selected: select it in Calculation, then press 'Calculate nesting'.");
                SetStatusKind(StatusKind.Warn);
            }
        }
        else if (added > 0 || lastError != null)
        {
            TxtStatus.Text = (added > 0 ? $"{added} detaili imporditud. " : "")
                + (attention > 0 ? $"{attention} faili vajab kontrolli (kalkulatsiooni veerg „Import”). " : "")
                + (lastError ?? "");
            SetStatusKind(StatusKind.Error);
        }
    }

    private void BtnShowToolpath_Click(object s, RoutedEventArgs e)
    {
        TxtStatus.Text = "Toolpath nupp on eemaldatud sellest vaatest.";
        SetStatusKind(StatusKind.Info);   // lähtestab ka hoiatuspaneeli
    }

    /// <summary>Parem klõps detailil: valib selle ja avab menüü. 27.10 disain: siia tulid endise tööriistariba „Pööra 90°” ja „Eemalda”
    /// (klahvid R ja Del töötavad ka otse, kui detail on valitud – OnKeyDown).</summary>
    private void NestCanvas_MouseRightButtonDown(object s, MouseButtonEventArgs e)
    {
        // Jüri 02.11 (töövoog): ootekaart ei kata enam lõuendit – arvutuse ajal ei muudeta näidatavat (vahe)paigutust käsitsi.
        if (_isBusy) return;
        var pt = e.GetPosition(NestCanvas);
        var hit = HitTestPart(pt);
        if (hit == null)
            return;

        Focus();   // R ja Del jõuavad pärast menüüd lehele
        HidePartHoverTip();
        _selected = hit;
        ShowSelInfo(hit);
        DrawSheet(_currentSheetIdx);

        var size = GetBasePartSize(hit);
        double step = GetRotateStep();
        bool stepIs90 = Math.Abs(step - 90) < 0.01;
        var menu = new ContextMenu { PlacementTarget = NestCanvas };
        menu.Items.Add(new MenuItem
        {
            Header = $"{(hit.Part.Name ?? "?").Replace("_", "__")}  —  {size.Width:0.#}×{size.Height:0.#} mm",
            IsEnabled = false,
            FontWeight = FontWeights.SemiBold
        });
        menu.Items.Add(new Separator());

        var itemRot90 = new MenuItem { Header = L("Pööra 90°", "Rotate 90°"), InputGestureText = stepIs90 ? "R" : string.Empty };
        itemRot90.Click += (_, _) => { _selected = hit; RotateSelected(90); };
        menu.Items.Add(itemRot90);
        if (!stepIs90)
        {
            // R pöörab reeglite pööramissammu võrra – see on eraldi rida, et kiirklahv vastaks menüüle.
            var itemRotStep = new MenuItem { Header = L($"Pööra {step:0.#}°", $"Rotate {step:0.#}°"), InputGestureText = "R" };
            itemRotStep.Click += (_, _) => { _selected = hit; RotateSelected(GetRotateStep()); };
            menu.Items.Add(itemRotStep);
        }

        var itemMirror = new MenuItem { Header = L("Peegelda horisontaalselt", "Mirror horizontally") };
        itemMirror.Click += (_, _) => { _selected = hit; ApplyManualTransform(hit, hit.AngleDegrees, !hit.MirrorX, "Peegeldamine"); };
        menu.Items.Add(itemMirror);

        menu.Items.Add(new Separator());

        var itemDuplicate = new MenuItem { Header = L("Dubleeri detail", "Duplicate part") };
        itemDuplicate.Click += (_, _) => DuplicatePart(hit);
        menu.Items.Add(itemDuplicate);

        var itemDelete = new MenuItem { Header = L("Eemalda lehelt", "Remove from sheet"), InputGestureText = "Del" };
        itemDelete.Click += (_, _) => RemovePartFromSheet(hit);
        menu.Items.Add(itemDelete);

        menu.IsOpen = true;
        e.Handled = true;
    }

    private void DuplicatePart(PlacedPart original)
    {
        if (_currentSheetIdx >= _sheets.Count)
            return;

        var sheet = _sheets[_currentSheetIdx];
        // Paigutuse reeglid; enne esimest nestingut väljad, sama lugemine kui nestingul (GAP-7).
        if (!TryGetEditRules(out var rules))
            return;
        double gap = rules.EffectiveGap, margin = rules.Margin;

        double nx = Math.Min(original.X + original.Width + gap, sheet.Width - original.Width - margin);
        double ny = original.Y;
        if (WouldOverlap(original, sheet.PlacedParts, nx, ny, rules))
        {
            nx = margin;
            ny = Math.Min(original.Y + original.Height + gap, sheet.Height - original.Height - margin);
        }

        var clone = new PlacedPart
        {
            Part = original.Part,
            Width = original.Width,
            Height = original.Height,
            AngleDegrees = original.AngleDegrees,
            MirrorX = original.MirrorX,
            MirrorY = original.MirrorY,
            X = Math.Max(margin, nx),
            Y = Math.Max(margin, ny),
            SheetIndex = _currentSheetIdx,
            Rotated = original.Rotated
        };

        if (clone.X + clone.Width > sheet.Width - margin + 1e-6 || clone.Y + clone.Height > sheet.Height - margin + 1e-6
            || WouldOverlap(clone, sheet.PlacedParts, clone.X, clone.Y, rules))
        {
            TxtStatus.Text = $"Dubleerimiseks pole kõrval vaba kohta (vahe {gap:0.###} mm).";
            SetStatusKind(StatusKind.Error);
            return;
        }

        sheet.PlacedParts.Add(clone);
        _selected = clone;
        DrawSheet(_currentSheetIdx);
        ShowSelInfo(clone);
        UpdateStats(SharedState.CalcRows.Sum(r => r.Quantity));
        RefreshSheetList();
        RefreshAvailablePartsTray();
        AppLogger.Log("Nesting", $"Part duplicated on sheet {_currentSheetIdx + 1}: {original.Part.Name}");
    }

    private void RemovePartFromSheet(PlacedPart pp)
    {
        if (_currentSheetIdx >= _sheets.Count)
            return;

        _lastRemoved = (ClonePart(pp.Part), _currentSheetIdx, pp.X, pp.Y, pp.AngleDegrees);
        _sheets[_currentSheetIdx].PlacedParts.Remove(pp);
        _selected = null;
        SelInfoBar.Visibility = Visibility.Collapsed;
        DrawSheet(_currentSheetIdx);
        UpdateStats(SharedState.CalcRows.Sum(r => r.Quantity));
        RefreshSheetList();
        RefreshAvailablePartsTray();
        AppLogger.Log("Nesting", $"Part removed from sheet {_currentSheetIdx + 1}: {pp.Part.Name}");
    }



    private void NestCanvas_DragOver(object s, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(PartDragFormat) && !_isBusy
            ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    /// <summary>Detailide nimekirjast lohistatud rida lõuendile: paigutatakse kukkumise kohta (kui mahub), muidu vabasse kohta.</summary>
    private void NestCanvas_Drop(object s, DragEventArgs e)
    {
        if (e.Data.GetData(PartDragFormat) is not CalcRowItem row) return;
        AddPartToCurrentSheet(row, e.GetPosition(NestCanvas));
        e.Handled = true;
    }

    // ─── 27.10 disain: paigutatud/kokku detailide nimekirja ridadel (endine detailisalv) ───────────────────────────

    /// <summary>Paigutatud kogus rea kaupa (lehe kordused arvestatud); tühi, kui paigutust pole.</summary>
    private Dictionary<CalcRowItem, int> _placedByRow = new(ReferenceEqualityComparer.Instance);

    /// <summary>Paigutatud kogused muutusid (nesting, käsitsi lisamine/eemaldamine, partii vahetus) – detailide nimekiri uuendab loendurid.</summary>
    public event Action? PlacedCountsChanged;

    /// <summary>Rea paigutatud kogus; null, kui paigutust pole (nimekiri ei näita siis loendurit).</summary>
    public int? PlacedCountFor(CalcRowItem row) => _placedByRow.TryGetValue(row, out int placed) ? placed : null;

    /// <summary>Paigutatud kogused rea kaupa (nimi on endisest detailisalvest; kutsutakse pärast nestingut, lehtede nimekirja värskendust ja
    /// käsitsi muudatusi, mitte hiire liigutusel). Sama sobitus mis salvel: nimi, normaliseeritud mõõt ja paksus (<see cref="AreSamePart"/>).
    /// Teatab ainult siis, kui mõni arv muutus.</summary>
    private void RefreshAvailablePartsTray()
    {
        var next = new Dictionary<CalcRowItem, int>(ReferenceEqualityComparer.Instance);
        if (_sheets is { Count: > 0 })
        {
            var placedCounts = PlacedPartCounts();
            foreach (var row in SharedState.CalcRows)
            {
                var part = row.ToNormalizedPart();
                if (part.WidthMm <= 0 || part.HeightMm <= 0) continue;
                next[row] = CountPlacedPartsFor(placedCounts, part);
            }
        }
        bool same = next.Count == _placedByRow.Count && next.All(kv => _placedByRow.TryGetValue(kv.Key, out int old) && old == kv.Value);
        _placedByRow = next;
        if (!same) PlacedCountsChanged?.Invoke();
    }

    private bool _listsVirtualized;

    /// <summary>Lehtede eelvaadete riba loob ainult nähtavad kaardid (horisontaalne VirtualizingStackPanel). XAML-is on tavaline StackPanel,
    /// mis lõi iga värskenduse järel kõik kaardid uuesti (787 lehega sekundeid). Seatakse koodist esimesel värskendusel.</summary>
    private void EnsureListVirtualization()
    {
        if (_listsVirtualized) return;
        _listsVirtualized = true;
        foreach (var list in new[] { SheetsList })
        {
            if (list == null) continue;
            var panel = new FrameworkElementFactory(typeof(VirtualizingStackPanel));
            panel.SetValue(VirtualizingStackPanel.OrientationProperty, Orientation.Horizontal);
            list.ItemsPanel = new ItemsPanelTemplate(panel);
            VirtualizingPanel.SetIsVirtualizing(list, true);
            VirtualizingPanel.SetVirtualizationMode(list, VirtualizationMode.Recycling);
            ScrollViewer.SetCanContentScroll(list, true);
        }
    }

    // ─── 27.10 disain: hõljuv vihje lõuendil ja nimekirja rea esiletõst ─────────────────────────────────────────

    private PlacedPart? _hoverPart;
    private string? _highlightPartId;
    private System.Windows.Shapes.Path? _highlightPath;

    /// <summary>Hiir lõuendil (mitte lohistamisel): detaili kohal näitab ühte taaskasutatavat vihjet „Nimi · 400×500 mm · 8/8 paigutatud”
    /// kursori kõrval. Lõuendit ei joonistata ümber; tekst tehakse uuesti ainult siis, kui detail kursori all vahetub.</summary>
    private void UpdatePartHoverTip(MouseEventArgs e)
    {
        if (PartHoverTip == null || CanvasBorder == null) return;
        if (_panStart != null || _isBusy) { HidePartHoverTip(); return; }
        var hit = HitTestPart(e.GetPosition(NestCanvas));
        if (hit == null) { HidePartHoverTip(); return; }
        PartHoverTip.Visibility = Visibility.Visible;
        if (!ReferenceEquals(hit, _hoverPart))
        {
            _hoverPart = hit;
            TxtPartHoverTip.Text = PartHoverText(hit);
            PartHoverTip.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));   // uus tekst: suurus serva lähedal pööramiseks
        }
        var pos = e.GetPosition(CanvasBorder);
        double w = PartHoverTip.DesiredSize.Width, h = PartHoverTip.DesiredSize.Height;
        double x = pos.X + 12, y = pos.Y + 12;
        if (x + w > CanvasBorder.ActualWidth - 4) x = Math.Max(0, pos.X - 12 - w);   // parema serva juures kursorist vasakule
        if (y + h > CanvasBorder.ActualHeight - 4) y = Math.Max(0, pos.Y - 12 - h);  // alumise serva juures kursorist üles
        PartHoverTip.Margin = new Thickness(x, y, 0, 0);
    }

    private string PartHoverText(PlacedPart pp)
    {
        var size = GetBasePartSize(pp);
        string text = $"{pp.Part.Name} · {size.Width:0.#}×{size.Height:0.#} mm";
        var row = SharedState.CalcRows.FirstOrDefault(r => r.Id == pp.Part.Id);
        if (row != null && PlacedCountFor(row) is int placed)
        {
            int total = Math.Max(1, row.Quantity);
            text += L($" · {placed}/{total} paigutatud", $" · {placed}/{total} placed");
        }
        return text;
    }

    private void HidePartHoverTip()
    {
        _hoverPart = null;
        if (PartHoverTip != null && PartHoverTip.Visibility != Visibility.Collapsed)
            PartHoverTip.Visibility = Visibility.Collapsed;
    }

    private void NestCanvas_MouseLeave(object s, MouseEventArgs e) => HidePartHoverTip();

    /// <summary>Detailide nimekirja real hõljumine: aktiivse lehe kõik selle detaili eksemplarid saavad 1 px valge kontuuri (üks taaskasutatav
    /// Path, lõuendit ümber ei joonistata). null = esiletõst maha.</summary>
    public void HighlightPart(string? id)
    {
        if (string.Equals(id, _highlightPartId, StringComparison.Ordinal)) return;
        _highlightPartId = id;
        RefreshPartHighlight();
    }

    /// <summary>Esiletõstu kontuur praeguse suumi ja lehe järgi; DrawSheet kutsub seda pärast joonistamist (Children tühjendati).</summary>
    private void RefreshPartHighlight()
    {
        if (NestCanvas == null) return;
        GeometryGroup? group = null;
        if (_highlightPartId != null && _currentSheetIdx >= 0 && _currentSheetIdx < _sheets.Count)
        {
            var sheet = _sheets[_currentSheetIdx];
            var (offX, offY) = GetOffset(sheet);
            foreach (var pp in sheet.PlacedParts)
            {
                if (!string.Equals(pp.Part.Id, _highlightPartId, StringComparison.Ordinal)) continue;
                group ??= new GeometryGroup { FillRule = FillRule.Nonzero };
                group.Children.Add(BuildCanvasPartGeometry(sheet, pp)
                    ?? new RectangleGeometry(new Rect(offX + pp.X * _scale, offY + (sheet.Height - pp.Y - pp.Height) * _scale,
                        Math.Max(1, pp.Width * _scale), Math.Max(1, pp.Height * _scale))));
            }
        }
        if (group == null)
        {
            if (_highlightPath != null) NestCanvas.Children.Remove(_highlightPath);
            return;
        }
        group.Freeze();
        _highlightPath ??= new System.Windows.Shapes.Path { Stroke = Brushes.White, StrokeThickness = 1, IsHitTestVisible = false, SnapsToDevicePixels = true };
        _highlightPath.Data = group;
        if (!NestCanvas.Children.Contains(_highlightPath)) NestCanvas.Children.Add(_highlightPath);
    }

    /// <summary>Kõik paigutatud detailid ühe läbikäiguga: nimi (tühikuteta, tõstutundetu) → mõõdu ja paksuse kaupa loendurid
    /// (lehe korduste arvuga korrutatult). <c>CountPlacedPartsFor</c>
    /// liidab neist need, mis on reaga <see cref="AreSamePart"/> mõttes samad – tulemus on sama mis 2.7.16 rea kaupa läbikäigul.</summary>
    private Dictionary<string, List<(double Width, double Height, double Thickness, int Count)>> PlacedPartCounts()
    {
        var counts = new Dictionary<string, List<(double Width, double Height, double Thickness, int Count)>>(StringComparer.OrdinalIgnoreCase);
        if (_sheets == null) return counts;
        foreach (var sheet in _sheets)
        {
            int repeat = Math.Max(1, sheet.RepeatCount);
            foreach (var placed in sheet.PlacedParts)
            {
                var part = placed.Part;
                string key = TrayNameKey(part.Name);
                if (!counts.TryGetValue(key, out var buckets))
                    counts[key] = buckets = new List<(double, double, double, int)>(1);
                int index = buckets.FindIndex(b => b.Width.Equals(part.WidthMm) && b.Height.Equals(part.HeightMm) && b.Thickness.Equals(part.ThicknessMm));
                if (index < 0) buckets.Add((part.WidthMm, part.HeightMm, part.ThicknessMm, repeat));
                else buckets[index] = (part.WidthMm, part.HeightMm, part.ThicknessMm, buckets[index].Count + repeat);
            }
        }
        return counts;
    }

    /// <summary><see cref="AreSamePart"/> võrdleb nimesid <c>Name?.Trim()</c> järgi; null ei võrdu tühja nimega.</summary>
    private static string TrayNameKey(string? name) => name == null ? "\u0000" : name.Trim();

    private static int CountPlacedPartsFor(Dictionary<string, List<(double Width, double Height, double Thickness, int Count)>> counts, Part sourcePart)
    {
        if (!counts.TryGetValue(TrayNameKey(sourcePart.Name), out var buckets))
            return 0;
        int placed = 0;
        foreach (var bucket in buckets)
            if (Math.Abs(bucket.Width - sourcePart.WidthMm) < 0.1 && Math.Abs(bucket.Height - sourcePart.HeightMm) < 0.1
                && Math.Abs(bucket.Thickness - sourcePart.ThicknessMm) < 0.1)
                placed += bucket.Count;
        return placed;
    }

    private static bool AreSamePart(Part a, Part b)
    {
        return string.Equals(a.Name?.Trim(), b.Name?.Trim(), StringComparison.OrdinalIgnoreCase)
               && Math.Abs(a.WidthMm - b.WidthMm) < 0.1
               && Math.Abs(a.HeightMm - b.HeightMm) < 0.1
               && Math.Abs(a.ThicknessMm - b.ThicknessMm) < 0.1;
    }

    private static Part ClonePart(Part source)
    {
        return new Part
        {
            // Id jääb samaks nagu automaatnestis (CloneSingle): Monitor-eksport grupeerib ja võrdleb kalkulatsiooni
            // ridadega Id järgi — uue Id-ga oleks käsitsi paigutatud detail failis topelt ja nest alati "osaline".
            Id = source.Id,
            Name = source.Name,
            WidthMm = source.WidthMm,
            HeightMm = source.HeightMm,
            ThicknessMm = source.ThicknessMm,
            Quantity = Math.Max(1, source.Quantity),
            MaterialKey = source.MaterialKey,
            PerimeterMm = source.PerimeterMm,
            PierceCount = source.PierceCount,
            ColorIndex = source.ColorIndex,
            FilePath = source.FilePath,
            IncludeInterior = source.IncludeInterior,
            Mirrorable = source.Mirrorable,
            TwinLineSetting = source.TwinLineAllowed,
            MicrotabsEnabled = source.MicrotabsEnabled,
            MicrotabCount = source.MicrotabCount,
            MicrotabSpacingMm = source.MicrotabSpacingMm,
            SourceType = source.SourceType,
            SourceMeta = new Dictionary<string, object>(source.SourceMeta),
            Operations = source.Operations.ToList(),
            Outlines = source.Outlines.Select(poly => poly.Select(pt => new Point2D(pt.X, pt.Y)).ToList()).ToList(),
            Contours = source.Contours.ToList(),
            OpenCutPaths = PartPathGeometry.CopyAll(source.OpenCutPaths),
            EngravingPaths = PartPathGeometry.CopyAll(source.EngravingPaths),
            AllowedAngles = source.AllowedAngles,
            AllowPartsInHoles = source.AllowPartsInHoles,
            // Kalkulatsiooni tulemused käivad detailiga kaasas (nagu CalcRowItem.ToPart ja nestingu CloneSingle).
            UnitPrice = source.UnitPrice,
            TotalPrice = source.TotalPrice,
            CutTimeMin = source.CutTimeMin,
            CutTimeStatus = source.CutTimeStatus,
            WeightKg = source.WeightKg,
            OperationsPrice = source.OperationsPrice
        };
    }

    /// <summary>Detailide nimekirja parem menüü „Lisa aktiivsele lehele” (27.10 disain; endine salve nupp „Lisa valitud lehele”).</summary>
    public void AddRowToActiveSheet(CalcRowItem row) => AddPartToCurrentSheet(row);

    /// <summary>Lisab rea detaili aktiivsele lehele: kukkumise kohta (lohistamisel), viimati eemaldatud kohta või esimesse vabasse kohta.</summary>
    private void AddPartToCurrentSheet(CalcRowItem row, Point? dropPoint = null)
    {
        if (_isBusy)
        {
            SetManualStatus(L("Oota, kuni nesting lõpetab arvutamise.", "Wait until nesting has finished."));
            return;
        }
        var source = row.ToNormalizedPart();
        if (source.WidthMm <= 0 || source.HeightMm <= 0)
        {
            SetManualStatus(L($"Detailil '{source.Name}' pole mõõtu – seda ei saa lehele lisada.", $"Part '{source.Name}' has no size – it cannot be added to the sheet."));
            return;
        }
        source.Quantity = Math.Max(1, source.Quantity);           // nagu varasem salv: kogus on vähemalt 1
        if (source.Quantity - CountPlacedPartsFor(PlacedPartCounts(), source) <= 0)
        {
            TxtStatus.Text = $"Detail '{source.Name}' on juba täies koguses paigutatud.";
            SetStatusKind(StatusKind.Warn);
            return;
        }

        if (!TryGetEditRules(out var rules, angles: true))
            return;
        if (!EnsureSheetForManualPlacement())
            return;

        var sheet = _sheets[_currentSheetIdx];
        var part = ClonePart(source);
        if (sheet.PlacedParts.Any(p => !string.Equals(p.Part.MaterialKey.Trim(), part.MaterialKey.Trim(), StringComparison.OrdinalIgnoreCase)
            || Math.Abs(p.Part.ThicknessMm - part.ThicknessMm) > 1e-7))
        {
            TxtStatus.Text = "Aktiivsel lehel on teine materjal või paksus. Vali sobiv leht või arvuta uus paigutus.";
            SetStatusKind(StatusKind.Error);
            return;
        }

        PlacedPart? placed = null;
        List<List<Point2D>> rings;
        try { rings = NestGeometry.Build(part, 0).Rings; }
        catch (ArgumentException ex) { SetManualStatus(ex.Message); return; }
        foreach (var candidateAngle in NestAngles.Candidates(rings, Math.Max(1, (int)Math.Round(GetRotateStep())), rules.AnglesFor(part)))
        {
            var probe = new PlacedPart { Part = part, SheetIndex = _currentSheetIdx };
            PartPlacement.Apply(probe, candidateAngle, false, false);
            if (dropPoint is Point point)
            {
                var (offX, offY) = GetOffset(sheet);
                double dropX = Math.Round((point.X - offX) / _scale);
                double dropY = Math.Round(sheet.Height - (point.Y - offY) / _scale - probe.Height);
                if (dropX >= rules.Margin && dropY >= rules.Margin &&
                    dropX + probe.Width <= sheet.Width - rules.Margin &&
                    dropY + probe.Height <= sheet.Height - rules.Margin &&
                    !WouldOverlap(probe, sheet.PlacedParts, dropX, dropY, rules))
                {
                    probe.X = dropX; probe.Y = dropY;
                    placed = probe;
                    break;
                }
            }
            if (_lastRemoved is { } removed && removed.Sheet == _currentSheetIdx &&
                AreSamePart(removed.Part, part) && Math.Abs(candidateAngle - removed.Angle) < 0.01 &&
                !WouldOverlap(probe, sheet.PlacedParts, removed.X, removed.Y, rules))
            {
                probe.X = removed.X; probe.Y = removed.Y;
                placed = probe;
                break;
            }
            if (TryFindFreeSpot(sheet, probe, rules, out var x, out var y))
            {
                probe.X = x; probe.Y = y;
                placed = probe;
                break;
            }
        }
        if (placed == null)
        {
            TxtStatus.Text = $"Valitud detailile '{part.Name}' ei leitud aktiivsel lehel vaba kohta lubatud nurkadega.";
            SetStatusKind(StatusKind.Error);
            return;
        }
        double width = placed.Width, height = placed.Height;

        sheet.PlacedParts.Add(placed);
        _lastRemoved = null;
        _selected = placed;

        UpdateStats(SharedState.CalcRows.Sum(r => r.Quantity));
        RefreshSheetList();
        DrawSheet(_currentSheetIdx);
        ShowSelInfo(placed);
        RefreshAvailablePartsTray();

        TxtStatus.Text = $"Lisatud lehele: {part.Name} ({width:0.#} × {height:0.#} mm).";
        SetStatusKind(StatusKind.Ok);
        AppLogger.Log("Nesting", $"Manual tray insert: {part.Name} on sheet {_currentSheetIdx + 1}");
    }

    private bool EnsureSheetForManualPlacement()
    {
        if (_sheets.Count > 0 && _currentSheetIdx >= 0 && _currentSheetIdx < _sheets.Count)
            return true;

        if (!TryParsePrimarySheet(out var primary))
        {
            TxtStatus.Text = "Määra esmalt korrektne lehesuurus.";
            SetStatusKind(StatusKind.Error);
            return false;
        }

        var machine = SharedState.Machines.FirstOrDefault(m => m.Id == SharedState.SelectedMachineId);
        if (machine != null && !FinestSteelCalculator.Core.Services.MachineSheetPolicy.Fits(machine, primary.Width, primary.Height))
        {
            var bed = FinestSteelCalculator.Core.Services.MachineSheetPolicy.Bed(machine);
            TxtStatus.Text = $"Leht ei mahu masinale „{machine.Name}”. Lubatud tööala {bed.Width:0} × {bed.Height:0} mm.";
            SetStatusKind(StatusKind.Error);
            return false;
        }

        _sheets = new List<NestSheet>
        {
            new NestSheet
            {
                Index = 0,
                Width = primary.Width,
                Height = primary.Height,
                SheetName = primary.Name,
                RepeatCount = 1
            }
        };

        SharedState.NestSheets = _sheets;
        _currentSheetIdx = 0;
        _selected = null;
        _zoomFactor = 1.0;
        TxtZoom.Text = "100%";
        RefreshSheetList();
        DrawSheet(0);
        UpdateStats(SharedState.CalcRows.Sum(r => r.Quantity));
        return true;
    }

    /// <summary>Lowest-then-leftmost free position (from the sheet's start corner) for <paramref name="probe"/> (its angle/mirror already set),
    /// checked with the true shape, gap and margin of <paramref name="rules"/>.</summary>
    private static bool TryFindFreeSpot(NestSheet sheet, PlacedPart probe, NestRules rules, out double x, out double y)
    {
        x = y = 0;

        double gap = rules.EffectiveGap;
        double margin = rules.Margin;
        double width = probe.Width, height = probe.Height;

        if (width <= 0 || height <= 0)
            return false;
        if (width > sheet.Width - margin * 2 || height > sheet.Height - margin * 2)
            return false;

        var anchors = new List<(double X, double Y)>
        {
            (margin, margin),
            (sheet.Width - margin - width, margin),
            (margin, sheet.Height - margin - height)
        };

        foreach (var placed in sheet.PlacedParts)
        {
            anchors.Add((placed.X + placed.Width + gap, placed.Y));
            anchors.Add((placed.X, placed.Y + placed.Height + gap));
            anchors.Add((placed.X + placed.Width + gap, placed.Y + placed.Height + gap));
            anchors.Add((placed.X + placed.Width + gap, Math.Max(margin, placed.Y - height - gap)));
            anchors.Add((Math.Max(margin, placed.X - width - gap), placed.Y + placed.Height + gap));
            anchors.Add((Math.Max(margin, placed.X - width - gap), placed.Y));
            anchors.Add((placed.X, Math.Max(margin, placed.Y - height - gap)));
            anchors.Add((placed.X + (placed.Width - width) / 2.0, placed.Y + placed.Height + gap));
            anchors.Add((placed.X + placed.Width + gap, placed.Y + (placed.Height - height) / 2.0));
        }

        foreach (var candidate in anchors
                     .Select(a => (X: Math.Round(a.X), Y: Math.Round(a.Y)))
                     .Where(a => a.X >= margin && a.Y >= margin && a.X + width <= sheet.Width - margin + 0.01 && a.Y + height <= sheet.Height - margin + 0.01)
                     .Distinct()
                     // Jüri 28.10: esmalt lehe alguse nurga poolt (vaikimisi alt vasakult, nagu varem).
                     .OrderBy(a => sheet.StartCorner.FromTop() ? -(a.Y + height) : a.Y)
                     .ThenBy(a => sheet.StartCorner.FromRight() ? -(a.X + width) : a.X))
        {
            if (!WouldOverlap(probe, sheet.PlacedParts, candidate.X, candidate.Y, rules))
            {
                x = candidate.X;
                y = candidate.Y;
                return true;
            }
        }

        double step = Math.Max(4, Math.Min(18, gap <= 0 ? 8 : gap));
        for (double py = margin; py <= sheet.Height - margin - height; py += step)
        {
            for (double px = margin; px <= sheet.Width - margin - width; px += step)
            {
                double nx = Math.Round(px);
                double ny = Math.Round(py);

                if (!WouldOverlap(probe, sheet.PlacedParts, nx, ny, rules))
                {
                    x = nx;
                    y = ny;
                    return true;
                }
            }
        }

        return false;
    }

    // ── 2.7.17 (U5): paigutamata detailide olekutekst ──────────────────────────────────────────────────────────────

    /// <summary>Read, millest osa või kõik jäi paigutamata: nimi, puuduv kogus ja põhjus (teenuse antud; puudub, kui teenus seda ei nimetanud).</summary>
    private static List<(string Name, int Quantity, string? Reason)> MissingParts(IReadOnlyList<Part> parts, IReadOnlyList<NestSheet> sheets,
        IReadOnlyList<NestSkippedPart> skipped)
    {
        var reasons = skipped.GroupBy(x => x.Part.Id).ToDictionary(g => g.Key, g => string.Join(", ", g.Select(x => x.Message).Distinct()));
        var produced = new Dictionary<string, int>();
        foreach (var sheet in sheets)
        {
            int repeat = Math.Max(1, sheet.RepeatCount);
            foreach (var placed in sheet.PlacedParts)
                produced[placed.Part.Id] = produced.GetValueOrDefault(placed.Part.Id) + repeat;
        }
        var missing = new List<(string Name, int Quantity, string? Reason)>();
        foreach (var part in parts)
        {
            int left = part.Quantity - produced.GetValueOrDefault(part.Id);
            if (left > 0) missing.Add((part.Name, left, reasons.TryGetValue(part.Id, out var why) ? why : null));
        }
        return missing;
    }

    /// <summary>Paigutamata detailid põhjuse kaupa: põhjus üks kord koos detailide arvu, koguse ja esimeste nimedega, nt
    /// „1175 detaili (11750 tk) – nesting-mootor lõpetas veaga (-1073741571): A ×10, B ×10, C ×10 … ja veel 1172”. Üksik detail jääb
    /// kujule „A ×2 – põhjus”. 2.7.16 kordas põhjust iga detaili järel (mootorivea korral 1175 nime ja põhjust ühel olekureal).</summary>
    internal static string DescribeUnplaced(IEnumerable<(string Name, int Quantity, string? Reason)> missing, int maxNames = 3)
    {
        var groups = new List<(string Reason, List<(string Name, int Quantity)> Parts)>();
        foreach (var (name, quantity, reason) in missing)
        {
            string key = reason?.Trim() ?? string.Empty;
            int index = groups.FindIndex(g => string.Equals(g.Reason, key, StringComparison.Ordinal));
            if (index < 0) { groups.Add((key, new List<(string, int)>())); index = groups.Count - 1; }
            groups[index].Parts.Add((name, quantity));
        }
        return string.Join("; ", groups.Select(g =>
        {
            string why = g.Reason.Length > 0 ? " – " + g.Reason : string.Empty;
            if (g.Parts.Count == 1)
                return $"{g.Parts[0].Name} ×{g.Parts[0].Quantity}{why}";
            string names = string.Join(", ", g.Parts.Take(maxNames).Select(p => $"{p.Name} ×{p.Quantity}"));
            string more = g.Parts.Count > maxNames ? L($" … ja veel {g.Parts.Count - maxNames}", $" … and {g.Parts.Count - maxNames} more") : string.Empty;
            return L($"{g.Parts.Count} detaili ({g.Parts.Sum(p => p.Quantity)} tk){why}: {names}{more}",
                $"{g.Parts.Count} parts ({g.Parts.Sum(p => p.Quantity)} pcs){why}: {names}{more}");
        }));
    }

    // Jüri 08.11 (kiri v2): nupud suumivad vaate keskpunkti ümber (nähtav ala jääb ette), mitte lehe vasakusse ülanurka.
    private void BtnZoomIn_Click(object s, RoutedEventArgs e)
    {
        EndDrag();
        ZoomAtViewCenter(1.25);
    }

    private void BtnZoomOut_Click(object s, RoutedEventArgs e)
    {
        EndDrag();
        ZoomAtViewCenter(1 / 1.25);
    }

    /// <summary>27.10 disain: suumimärgi klõps lõuendi nurgas sobitab lehe vaatesse (endine nupp „Sobita” lehtede ribal).</summary>
    private void ZoomBadge_MouseLeftButtonUp(object s, MouseButtonEventArgs e)
    {
        FitZoom();
        e.Handled = true;
    }

    private void FitZoom()
    {
        EndDrag();
        _zoomFactor = 1.0;
        TxtZoom.Text = "100%";
        DrawSheet(_currentSheetIdx);
    }


    /// <summary>Kõik, mida kasutaja Nestingu reeglites muuta saab, ühe tekstina: salvestamata töö kontroll (MainWindow.WorkState). Suum ja
    /// valitud leht ei ole muudatus.</summary>
    internal string RulesText()
    {
        var rules = CaptureWorkspaceRules();
        return string.Join("|", TxtGap?.Text, TxtMargin?.Text, TwinLineOn, GetRotateStep(), TxtAllowedAngles?.Text, ChkAllowMirror?.IsChecked, rules.Direction, rules.LongSide,
            rules.Trim, rules.Corner, string.Join(";", SharedState.AdditionalSheetSizes));
    }

    public ProjectNestingState ExportProjectNestingState()
    {
        return new ProjectNestingState
        {
            Gap = ResolvedGapForDisplay(),
            GapAutomatic = string.IsNullOrWhiteSpace(TxtGap?.Text),
            TwinLine = TwinLineOn,
            Margin = TryParseNumber(TxtMargin?.Text, 10),
            RotationStepDeg = Math.Max(1, (int)Math.Round(GetRotateStep())),
            NestStale = NestStaleForSave,
            AllowedAngles = TxtAllowedAngles?.Text ?? string.Empty,
            AllowMirror = ChkAllowMirror?.IsChecked == true,
            LayingDirection = CaptureWorkspaceRules().Direction,
            LongSideAlongSheet = CaptureWorkspaceRules().LongSide,
            TrimMode = CaptureWorkspaceRules().Trim,
            StartCorner = CaptureWorkspaceRules().Corner,
            LayoutRules = _layoutRules == null ? null : new ProjectNestRules
            {
                Gap = _layoutRules.Gap,
                GapByThickness = _layoutRules.AutomaticGapByThickness,
                Margin = _layoutRules.Margin,
                TrueShape = _layoutRules.TrueShape,
                UseHoles = _layoutRules.UseHoles,
                AllowedAngles = AngleRanges.Format(_layoutRules.DefaultAngles ?? AngleRange.All),
                AllowMirror = _layoutRules.AllowMirror,
                TwinLine = _layoutRules.IsTwinLine,
                TwinLineBeamMm = _layoutRules.TwinLineBeamMm,
                TwinLinePerPart = true,
                LayingDirection = _layoutRules.LayingDirection.ToString(),
                LongSideAlongSheet = _layoutRules.LongSideAlongSheet,
                SheetLongAxisX = _layoutRules.SheetLongAxisX,
                StartCorner = _layoutRules.StartCorner.ToString(),
            },
            CurrentSheetIndex = _sheets.Count == 0 ? 0 : Math.Clamp(_currentSheetIdx, 0, _sheets.Count - 1),
            ZoomFactor = _zoomFactor > 0 ? _zoomFactor : 1.0,
            PrimarySheetSizeText = SharedState.PrimarySheetSizeText ?? string.Empty,
            SecondarySheetSizeText = SharedState.SecondarySheetSizeText ?? string.Empty,
            TertiarySheetSizeText = SharedState.TertiarySheetSizeText,
            AdditionalSheetSizes = new(SharedState.AdditionalSheetSizes),
            UseSecondarySheet = SharedState.UseSecondarySheet,
            UseTertiarySheet = SharedState.UseTertiarySheet,
            SheetPriorityMode = SharedState.SheetPriorityMode,
            Sheets = _sheets.Select(sheet => new ProjectNestingSheet
            {
                Index = sheet.Index,
                Width = sheet.Width,
                Height = sheet.Height,
                SheetName = sheet.SheetName,
                RepeatCount = Math.Max(1, sheet.RepeatCount),
                RemnantAlongX = sheet.RemnantAlongX,
                StartCorner = sheet.StartCorner == NestStartCorner.BottomLeft ? null : sheet.StartCorner.ToString(),
                StockRemnantId = sheet.StockRemnantId,          // Jüri 10.11 (jäägiladu)
                StockRemnantNumber = sheet.StockRemnantNumber,
                PlacedParts = sheet.PlacedParts.Select(pp => new ProjectPlacedPart
                {
                    SourceType = pp.Part.SourceType,
                    SourceMeta = new(pp.Part.SourceMeta),
                    Operations = pp.Part.Operations.ToList(),
                    Id = pp.Part.Id,
                    Name = pp.Part.Name,
                    WidthMm = pp.Part.WidthMm,
                    HeightMm = pp.Part.HeightMm,
                    ThicknessMm = pp.Part.ThicknessMm,
                    MaterialKey = pp.Part.MaterialKey,
                    SourceFile = pp.Part.FilePath,
                    PerimeterMm = pp.Part.PerimeterMm,
                    PierceCount = pp.Part.PierceCount,
                    UnitPrice = pp.Part.UnitPrice,
                    CutTimeMin = pp.Part.CutTimeMin,
                    NetAreaMm2 = FinestSteelCalculator.Core.Geometry.NestGeometry.NetArea(pp.Part),
                    Outlines = pp.Part.Outlines?.Select(poly => poly.Select(pt => new Point2D(pt.X, pt.Y)).ToList()).ToList() ?? new List<List<Point2D>>(),
                    OpenCutPaths = PartPathGeometry.CopyAll(pp.Part.OpenCutPaths),
                    EngravingPaths = PartPathGeometry.CopyAll(pp.Part.EngravingPaths),
                    AllowedAngles = pp.Part.AllowedAngles,
                    AllowPartsInHoles = pp.Part.AllowPartsInHoles,
                    Mirrorable = pp.Part.Mirrorable,
                    TwinLine = pp.Part.TwinLineAllowed,
                    X = pp.X,
                    Y = pp.Y,
                    Width = pp.Width,
                    Height = pp.Height,
                    AngleDegrees = pp.AngleDegrees,
                    Rotated = pp.Rotated,
                    MirrorX = pp.MirrorX,
                    MirrorY = pp.MirrorY,
                }).ToList()
            }).ToList(),
            StockRemnants = _stockSheets.Count == 0 ? null : _stockSheets.Select(r => r.Clone()).ToList(),   // Jüri 10.11 (jäägiladu)
        };
    }

    /// <summary>Nestingu lehe väljad projektist/partiist (paigutusest sõltumatu osa).</summary>
    private void ApplyProjectNestingFields(ProjectNestingState state)
    {
        // 2.7.29 (Jüri 14.10): 0 mm is not a spacing any more – an old project with 0 mm opens with the automatic spacing (field blank) and says so.
        bool zeroGapMigrated = !state.GapAutomatic && double.IsFinite(state.Gap) && state.Gap == 0;
        if (TxtGap != null) TxtGap.Text = state.GapAutomatic || zeroGapMigrated ? string.Empty :
            (double.IsFinite(state.Gap) && state.Gap >= 0 ? state.Gap : 5).ToString("0.##");
        if (zeroGapMigrated)
            AppLogger.Log("Nesting", "Projekti salvestatud vahe 0 mm ei ole enam lubatud: projekt avati automaatse vahega (paksuse järgi).");
        if (!state.GapAutomatic && double.IsFinite(state.Gap) && state.Gap > 0)
        {
            // Vana projekti käsitsi vahe võib olla alla praeguse paksusepõhise miinimumi: tekst jääb alles (väli on
            // punane, kuni kasutaja selle parandab), aga logisse jääb jälg, miks nesting seda vahet enam ei luba.
            double thickness = SpacingPolicyThickness().Mm;
            if (!PartSpacingPolicy.IsAllowed(state.Gap, thickness))
                AppLogger.Log("Nesting", $"Projekti salvestatud vahe {state.Gap:0.##} mm on alla paksuse {thickness:0.##} mm väikseima lubatud vahe {PartSpacingPolicy.MinimumMm(thickness):0.##} mm; väli jääb punaseks, kuni see parandatakse.");
        }
        if (TxtMargin != null) TxtMargin.Text = (double.IsFinite(state.Margin) && state.Margin >= 0 ? state.Margin : 10).ToString("0.##");
        SelectRotationStep(state.RotationStepDeg > 0 ? state.RotationStepDeg : 45);
        // Lehe Loaded valib sammu seadetest: sama väärtus seal, muidu vahetaks see taastatud sammu ja käivitaks automaatse nestingu.
        if (SharedState.Settings != null) SharedState.Settings.RotationStepDeg = (int)Math.Round(GetRotateStep());
        if (TxtAllowedAngles != null) TxtAllowedAngles.Text = state.AllowedAngles ?? string.Empty;
        if (ChkAllowMirror != null) ChkAllowMirror.IsChecked = state.AllowMirror;
        ApplyWorkspaceRules(state.LayingDirection, state.LongSideAlongSheet, state.TrimMode, state.StartCorner);   // 2.7.31; Jüri 28.10 alguse nurk
        // 2.7.28 files have the TwinLine switch for the whole job; the switch stays, and from 2.7.29 on it applies to the TwinLine parts only
        // (rectangles are on by default). A machine that does not allow TwinLine switches it off with a message.
        if (ChkTwinLine != null) ChkTwinLine.IsChecked = state.TwinLine;
        ApplyTwinLineMachine();
        if (zeroGapMigrated)
        {
            TxtStatus.Text = L($"Projekti detailide vahe oli 0 mm; see ei ole enam lubatud. Vahe on nüüd automaatne ({PartSpacingPolicy.AutomaticMm(SpacingPolicyThickness().Mm):0.##} mm). Paigutus on vana vahega – arvuta uuesti.",
                $"The project's part spacing was 0 mm, which is no longer allowed. The spacing is now automatic ({PartSpacingPolicy.AutomaticMm(SpacingPolicyThickness().Mm):0.##} mm). The layout was made with the old spacing – calculate again.");
            SetStatusKind(StatusKind.Warn);
        }
        UpdateManualRotateUi();
        UpdateRotateStepUi();

        if (!string.IsNullOrWhiteSpace(state.PrimarySheetSizeText))
            SharedState.PrimarySheetSizeText = state.PrimarySheetSizeText;
        if (!string.IsNullOrWhiteSpace(state.SecondarySheetSizeText))
            SharedState.SecondarySheetSizeText = state.SecondarySheetSizeText;
        SharedState.UseSecondarySheet = state.UseSecondarySheet;
        SharedState.UseTertiarySheet = state.UseTertiarySheet;
        SharedState.TertiarySheetSizeText = state.TertiarySheetSizeText;
        SharedState.AdditionalSheetSizes = state.AdditionalSheetSizes ?? new();
        // 2.7.27 (L9): a file without a known order gets the default, the largest sheet first.
        SharedState.SheetPriorityMode = NormalizeSheetPriority(state.SheetPriorityMode);
        // Jüri 10.11 (jäägiladu): partii Lehe formaatidesse lisatud laojäägid.
        _stockSheets.Clear();
        if (state.StockRemnants != null) _stockSheets.AddRange(state.StockRemnants.Where(r => r != null && r.Id.Length > 0 && r.WidthMm > 0 && r.HeightMm > 0));
        RefreshSheetSizeList();
        if (_stockSheets.Count > 0) CheckStockSheetsOnOpen();   // ülevaatus 10.11: kas jäägid on veel selle töö jaoks laos
    }

    public void ImportProjectNestingState(ProjectNestingState? state)
    {
        _restoredStale = state?.NestStale == true;
        if (state == null || state.Sheets == null || state.Sheets.Count == 0)
        {
            // 2.7.31 (partiid): nestimata partii väljad (vahe, ääris, nurgad, peegeldus, TwinLine, lehed) tulevad partiist, mitte eelmiselt partiilt.
            if (state != null) ApplyProjectNestingFields(state);
            else { _stockSheets.Clear(); RefreshSheetSizeList(); }   // Jüri 10.11: uus partii/projekt ilma laojääkideta
            _sheets = Array.Empty<NestSheet>();
            _layoutRules = null;
            SharedState.NestSheets = _sheets;
            _currentSheetIdx = 0;
            _selected = null;
            _zoomFactor = 1.0;
            if (TxtZoom != null) TxtZoom.Text = "100%";
            RefreshSheetList();
            UpdateStats(SharedState.CalcRows.Sum(r => r.Quantity));
            return;
        }

        ApplyProjectNestingFields(state);

        // The saved layout keeps the rules it was built with; an older file only has the page fields it was saved with.
        var saved = state.LayoutRules;
        double NonNegative(double value, double fallback) => double.IsFinite(value) && value >= 0 ? value : fallback;
        // 2.7.29: a saved 0 mm spacing is replaced by the automatic one for further edits (the layout itself stays as it was built).
        double AllowedGap(double value, double fallback)
            => double.IsFinite(value) && value > 0 ? value : PartSpacingPolicy.AutomaticMm(SpacingPolicyThickness().Mm);
        // A 2.7.28 layout was built with TwinLine for every part of the job: its placed parts all count as TwinLine parts, so the layout stays valid.
        bool legacyTwinLineAll = saved != null ? saved.TwinLine && !saved.TwinLinePerPart : state.TwinLine;
        _layoutRules = saved != null
            ? new NestRules(AllowedGap(saved.Gap, 5), NonNegative(saved.Margin, 10), saved.TrueShape, saved.UseHoles,
                AngleRanges.ParseOrAll(saved.AllowedAngles), AllowMirror: saved.AllowMirror,
                TwinLine: saved.TwinLine, TwinLineBeamMm: PartSpacingPolicy.NormalizeBeamMm(saved.TwinLineBeamMm), AutomaticGapByThickness: saved.GapByThickness,
                LayingDirection: Enum.TryParse<NestLayingDirection>(saved.LayingDirection, out var savedDirection) ? savedDirection : NestLayingDirection.Auto,
                LongSideAlongSheet: saved.LongSideAlongSheet, SheetLongAxisX: saved.SheetLongAxisX, StartCorner: NestCorner.Parse(saved.StartCorner))
            : new NestRules(AllowedGap(state.Gap, 5), NonNegative(state.Margin, 10), SharedState.Settings?.TrueShapeNesting ?? true,
                SharedState.Settings?.UseHoleNesting ?? false, AngleRanges.ParseOrAll(state.AllowedAngles), AllowMirror: state.AllowMirror,
                TwinLine: state.TwinLine, TwinLineBeamMm: TwinLineBeamFromSettings());

        _sheets = state.Sheets.Select(sheet => new NestSheet
        {
            Index = sheet.Index,
            Width = sheet.Width,
            Height = sheet.Height,
            SheetName = string.IsNullOrWhiteSpace(sheet.SheetName) ? $"{sheet.Width:0}×{sheet.Height:0} mm #{sheet.Index + 1}" : sheet.SheetName,
            RemnantAlongX = sheet.RemnantAlongX,
            StartCorner = NestCorner.Parse(sheet.StartCorner),
            StockRemnantId = string.IsNullOrWhiteSpace(sheet.StockRemnantId) ? null : sheet.StockRemnantId,   // Jüri 10.11 (jäägiladu)
            StockRemnantNumber = sheet.StockRemnantNumber,
            RepeatCount = string.IsNullOrWhiteSpace(sheet.StockRemnantId) ? Math.Max(1, sheet.RepeatCount) : 1,
            PlacedParts = (sheet.PlacedParts ?? sheet.Parts ?? new List<ProjectPlacedPart>()).Select(pp => new PlacedPart
            {
                Part = new Part
                {
                    SourceType = pp.SourceType,
                    SourceMeta = pp.SourceMeta ?? new(),
                    Operations = pp.Operations ?? new(),
                    Id = string.IsNullOrWhiteSpace(pp.Id) ? Guid.NewGuid().ToString("N")[..8] : pp.Id,
                    Name = pp.Name,
                    WidthMm = pp.WidthMm > 0 ? pp.WidthMm : pp.Width,
                    HeightMm = pp.HeightMm > 0 ? pp.HeightMm : pp.Height,
                    ThicknessMm = pp.ThicknessMm,
                    MaterialKey = pp.MaterialKey,
                    FilePath = pp.SourceFile ?? pp.FilePath ?? string.Empty,
                    PerimeterMm = pp.PerimeterMm,
                    PierceCount = Math.Max(1, pp.PierceCount),
                    UnitPrice = pp.UnitPrice,
                    CutTimeMin = pp.CutTimeMin,
                    Outlines = pp.Outlines?.Select(poly => poly.Select(pt => new Point2D(pt.X, pt.Y)).ToList()).ToList() ?? new List<List<Point2D>>(),
                    OpenCutPaths = PartPathGeometry.CopyAll(pp.OpenCutPaths),
                    EngravingPaths = PartPathGeometry.CopyAll(pp.EngravingPaths),
                    AllowedAngles = pp.AllowedAngles ?? string.Empty,
                    AllowPartsInHoles = pp.AllowPartsInHoles,
                    Mirrorable = pp.Mirrorable,
                    TwinLineSetting = pp.TwinLine ?? (legacyTwinLineAll ? true : null)
                },
                SheetIndex = sheet.Index,
                X = pp.X,
                Y = pp.Y,
                Width = pp.Width,
                Height = pp.Height,
                AngleDegrees = pp.AngleDegrees,
                Rotated = pp.Rotated,
                MirrorX = pp.MirrorX,
                MirrorY = pp.MirrorY,
            }).ToList()
        }).OrderBy(s => s.Index).ToList();

        for (int i = 0; i < _sheets.Count; i++)
        {
            _sheets[i].Index = i;
            foreach (var pp in _sheets[i].PlacedParts)
                pp.SheetIndex = i;
        }

        SharedState.NestSheets = _sheets;
        _currentSheetIdx = Math.Clamp(state.CurrentSheetIndex, 0, Math.Max(0, _sheets.Count - 1));
        _selected = null;
        _zoomFactor = Math.Max(MinZoom, state.ZoomFactor > 0 ? state.ZoomFactor : 1.0);   // vana projekt alla 100 % avaneb sobitatuna
        if (TxtZoom != null) TxtZoom.Text = $"{_zoomFactor * 100:0}%";
        RefreshSheetList();
        if (_sheets.Count > 0)
            DrawSheet(_currentSheetIdx);
        else
            NestCanvas.Children.Clear();
        UpdateStats(SharedState.CalcRows.Sum(r => r.Quantity));
        RefreshAvailablePartsTray();
        AppendTwinLineLayoutNotice(); // 2.7.29 kontroll: TwinLine paigutus, aga projekti masin TwinLine'i ei luba
    }

}
