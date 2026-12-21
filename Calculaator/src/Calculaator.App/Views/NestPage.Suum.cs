using System.Windows;
using FinestSteelCalculator.App.Wpf.Services;

namespace FinestSteelCalculator.App.Wpf.Views;

/// <summary>
/// Jüri 08.11 (kiri v2):
/// <list type="bullet">
/// <item>suum hiire kohale – Ctrl + hiireratas suumib nii, et kursori all olev lehe punkt jääb kursori alla (matemaatika: <see cref="CanvasZoom"/>);
///   nupud + / − suumivad vaate keskpunkti ümber;</item>
/// <item>detaili kustutamine nimekirjast – <see cref="RemovePartsFromLayout"/> võtab kustutatud detaili eksemplarid lehtedelt kohe ära (ekraanile ei jää
///   kustutatud detaili), automaatne nesting arvutab seejärel uuesti.</item>
/// </list>
/// </summary>
public partial class NestPage
{
    /// <summary>Lehe nurk lõuendil (joonlaud + vahe) – sama mis <see cref="DrawSheet"/> offX/offY.</summary>
    private static double CanvasOrigin => RulerSize + 8;

    /// <summary>Suumib teguriga <paramref name="factor"/> nii, et lõuendi punkt <paramref name="canvasPoint"/> (vaates kohas <paramref name="viewportPoint"/>)
    /// jääb paigale. Piirid: 100 % (leht mahub tervikuna) … 800 %.</summary>
    private void ZoomAt(Point canvasPoint, Point viewportPoint, double factor)
    {
        double next = CanvasZoom.NextZoom(_zoomFactor, factor, MinZoom, 8.0);
        if (Math.Abs(next - _zoomFactor) < 1e-9) return;
        double oldScale = _scale;
        _zoomFactor = next;
        TxtZoom.Text = $"{_zoomFactor * 100:0}%";
        DrawSheet(_currentSheetIdx);
        if (_currentSheetIdx < 0 || _currentSheetIdx >= _sheets.Count || NestScroll == null) return;
        NestScroll.UpdateLayout();   // uus lõuendi suurus kerimisvaatesse, siis nihe (muidu piiratakse vana suurusega)
        double x = CanvasZoom.OffsetToKeepPoint(canvasPoint.X, viewportPoint.X, CanvasOrigin, oldScale, _scale);
        double y = CanvasZoom.OffsetToKeepPoint(canvasPoint.Y, viewportPoint.Y, CanvasOrigin, oldScale, _scale);
        NestScroll.ScrollToHorizontalOffset(CanvasZoom.Clamp(x, NestScroll.ExtentWidth, NestScroll.ViewportWidth));
        NestScroll.ScrollToVerticalOffset(CanvasZoom.Clamp(y, NestScroll.ExtentHeight, NestScroll.ViewportHeight));
    }

    /// <summary>Nupud + / −: suum vaate keskpunkti ümber.</summary>
    private void ZoomAtViewCenter(double factor)
    {
        if (NestScroll == null || NestCanvas == null) return;
        var center = new Point(NestScroll.ViewportWidth / 2, NestScroll.ViewportHeight / 2);
        var onCanvas = NestScroll.TranslatePoint(center, NestCanvas);
        ZoomAt(onCanvas, center, factor);
    }

    /// <summary>Detailide nimekirjast kustutatud read (Jüri 08.11): nende eksemplarid lehtedelt ära, tühjaks jäänud lehed kaovad. Tagastab
    /// eemaldatud paigutuste arvu. Rea enda eemaldab kutsuja (<see cref="SharedState.CalcRows"/>) – see märgib nestingu vananenuks.</summary>
    public int RemovePartsFromLayout(IReadOnlySet<string> rowIds)
    {
        if (_isBusy || _sheets.Count == 0 || rowIds.Count == 0) return 0;
        var kept = PartsListLogic.RemovePlacements(_sheets, rowIds, out int removed);
        if (removed == 0) return 0;
        EndDrag();
        if (_selected != null && rowIds.Contains(_selected.Part.Id)) { _selected = null; SelInfoBar.Visibility = Visibility.Collapsed; }
        _sheets = kept;
        SharedState.NestSheets = _sheets;
        _currentSheetIdx = Math.Clamp(_currentSheetIdx, 0, Math.Max(0, _sheets.Count - 1));
        DrawSheet(_currentSheetIdx);   // lehti pole → tühjendab lõuendi
        UpdateStats(SharedState.CalcRows.Sum(r => r.Quantity));
        RefreshSheetList();
        RefreshAvailablePartsTray();
        AppLogger.Log("Nesting", $"Detailide nimekirjast kustutatud {rowIds.Count} detaili: lehtedelt eemaldati {removed} paigutust");
        return removed;
    }
}
