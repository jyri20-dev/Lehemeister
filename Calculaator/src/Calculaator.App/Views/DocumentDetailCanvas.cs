using System.Collections.Immutable;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.App.Wpf.Views;

public enum DocumentCanvasMode { Select, WorkArea, MaterialSeed, DrawOuter, DrawHole, EditVertices, Calibration }

/// <summary>One invertible source-to-viewport transform for the preview, geometry and input. No export or OCR authority.</summary>
public sealed class DocumentDetailCanvas : FrameworkElement
{
    static readonly DependencyProperty SurfaceBrushProperty = DependencyProperty.Register("SurfaceBrush", typeof(Brush), typeof(DocumentDetailCanvas), new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));
    bool emittingEdit;
    DocumentPage? page;
    DocumentPartDraft? draft;
    BitmapSource? preview;
    string? previewPath;
    DocumentCanvasMode mode;
    Affine2D viewport = Affine2D.Identity;
    readonly List<Point2D> drawing = new();
    Point2D? start;
    Point? pointer;
    Point? panStart;
    Affine2D panViewport;
    string? selectedRing;
    int? selectedVertex;
    public DocumentDetailCanvas()
    {
        Focusable = true; ClipToBounds = true; Cursor = Cursors.Cross;
        SetResourceReference(SurfaceBrushProperty, "Theme.Background.FFFFFF");
        AutomationProperties.SetName(this, "Document detail canvas");
    }
    public DocumentPage? Page => page;
    public DocumentPartDraft? ActiveDraft => draft;
    public Affine2D Viewport => viewport;
    public string? SelectedRingId => selectedRing;
    public int? SelectedVertexIndex => selectedVertex;
    public DocumentCanvasMode Mode
    {
        get => mode;
        set { if (!Enum.IsDefined(value)) throw new ArgumentException("Unknown canvas mode."); if (mode == value) return; CancelOperation(); mode = value; Cursor = value == DocumentCanvasMode.Select ? Cursors.Arrow : Cursors.Cross; InvalidateVisual(); }
    }
    public event Action<DocumentRect>? WorkAreaSelected;
    public event Action<Point2D>? MaterialSeedPicked;
    public event Action<DocumentEdit>? RingEdited;
    public event Action<Point2D, Point2D>? CalibrationPointsPicked;
    public event EventHandler? SelectionChanged;
    public event EventHandler? ViewportChanged;
    public event Action<string>? PreviewFailed;
    public void SetContext(DocumentPage page, DocumentPartDraft? activeDraft, Affine2D viewport)
    {
        ArgumentNullException.ThrowIfNull(page); _ = viewport.Inverse();
        if (activeDraft != null && (activeDraft.PageId != page.Id || activeDraft.SourceSha256 != page.SourceSha256)) throw new ArgumentException("Active draft belongs to a different page.");
        if (this.page?.Id != page.Id || this.page?.SourceSha256 != page.SourceSha256 || draft?.Id != activeDraft?.Id || (!emittingEdit && draft?.Revision != activeDraft?.Revision))
        { CancelOperation(); selectedRing = null; selectedVertex = null; SelectionChanged?.Invoke(this, EventArgs.Empty); }
        this.page = page; draft = activeDraft;
        if (previewPath != page.PreviewPath)
        {
            previewPath = page.PreviewPath; preview = null;
            if (!string.IsNullOrWhiteSpace(previewPath))
            {
                try
                {
                    using var stream = File.OpenRead(previewPath);
                    var image = new BitmapImage(); image.BeginInit(); image.CacheOption = BitmapCacheOption.OnLoad; image.StreamSource = stream; image.EndInit(); image.Freeze(); preview = image;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or FileFormatException or ArgumentException)
                { PreviewFailed?.Invoke(ex.Message); }
            }
        }
        if (selectedRing != null && !Rings().Any(r => r.Id == selectedRing)) { selectedRing = null; selectedVertex = null; }
        if (selectedVertex is int index && SelectedRing() is { } selected && index >= selected.Points.Length) selectedVertex = null;
        SetViewport(viewport); InvalidateVisual();
    }
    public void SetViewport(Affine2D value)
    {
        _ = value.Inverse(); if (viewport == value) return;
        viewport = value; InvalidateVisual(); ViewportChanged?.Invoke(this, EventArgs.Empty);
    }
    public Point2D ViewportToSource(Point point) => viewport.Inverse().Map(new(point.X, point.Y));
    public Point SourceToViewport(Point2D point) { var p = viewport.Map(point); return new(p.X, p.Y); }
    public void ZoomAt(Point anchor, double factor)
    {
        if (!double.IsFinite(factor) || factor <= 0) throw new ArgumentOutOfRangeException(nameof(factor));
        var next = viewport.Then(new(factor, 0, 0, factor, anchor.X * (1-factor), anchor.Y * (1-factor)));
        var magnitude = Math.Max(Math.Max(Math.Abs(next.A), Math.Abs(next.B)), Math.Max(Math.Abs(next.C), Math.Abs(next.D)));
        if (magnitude < 1e-6 || magnitude > 1e6) return;
        SetViewport(next);
    }
    public void Fit()
    {
        if (page is null || ActualWidth <= 48 || ActualHeight <= 48 || page.Bounds.Width <= 0 || page.Bounds.Height <= 0) return;
        var zoom = Math.Min((ActualWidth-48)/page.Bounds.Width, (ActualHeight-48)/page.Bounds.Height);
        SetViewport(new(zoom,0,0,zoom,(ActualWidth-page.Bounds.Width*zoom)/2-page.Bounds.X0*zoom,(ActualHeight-page.Bounds.Height*zoom)/2-page.Bounds.Y0*zoom));
    }
    /// <summary>Pointer commands also serve keyboard/accessibility adapters; native mouse handlers call this same path.</summary>
    public void PointerDown(Point position)
    {
        if (page is null || draft is null) return;
        pointer = position; var source = ViewportToSource(position);
        switch (mode)
        {
            case DocumentCanvasMode.WorkArea: start = source; break;
            case DocumentCanvasMode.MaterialSeed: MaterialSeedPicked?.Invoke(source); break;
            case DocumentCanvasMode.Calibration:
                if (start is { } a) { start = null; CalibrationPointsPicked?.Invoke(a, source); } else start = source;
                break;
            case DocumentCanvasMode.DrawOuter:
            case DocumentCanvasMode.DrawHole:
                if (drawing.Count == 0 || drawing[^1] != source) drawing.Add(source);
                break;
            case DocumentCanvasMode.Select:
            case DocumentCanvasMode.EditVertices:
                SelectAt(position, mode == DocumentCanvasMode.EditVertices); start = selectedVertex.HasValue ? source : null;
                break;
        }
        InvalidateVisual();
    }
    public void PointerMove(Point position) { pointer = position; InvalidateVisual(); }
    public void PointerUp(Point position)
    {
        pointer = position;
        if (draft is null || start is not { } a) return;
        var b = ViewportToSource(position);
        if (mode == DocumentCanvasMode.WorkArea)
        {
            start = null;
            var area = new DocumentRect(Math.Min(a.X,b.X),Math.Min(a.Y,b.Y),Math.Max(a.X,b.X),Math.Max(a.Y,b.Y));
            if (page is { } p) area = new(Math.Max(area.X0,p.Bounds.X0),Math.Max(area.Y0,p.Bounds.Y0),Math.Min(area.X1,p.Bounds.X1),Math.Min(area.Y1,p.Bounds.Y1));
            if (area.Width > 0 && area.Height > 0) WorkAreaSelected?.Invoke(area);
        }
        else if (mode == DocumentCanvasMode.EditVertices && selectedRing is { } ring && selectedVertex is int index)
        {
            start = null; if (a != b) EmitEdit(new DocumentEdit.MoveVertex(ring,index,b));
        }
        else if (mode == DocumentCanvasMode.Select) start = null;
        InvalidateVisual();
    }
    public void CompleteRing()
    {
        if (draft is null || mode is not (DocumentCanvasMode.DrawOuter or DocumentCanvasMode.DrawHole) || drawing.Distinct().Count() < 3) return;
        var ring = DocumentRing.Create(Guid.NewGuid().ToString("N"),drawing,true,mode == DocumentCanvasMode.DrawOuter ? DocumentRingRole.Outer : DocumentRingRole.Hole,DocumentOrigin.Manual);
        EmitEdit(new DocumentEdit.AddRing(ring)); drawing.Clear(); InvalidateVisual();
    }
    public void CancelOperation()
    { drawing.Clear(); start = null; pointer = null; panStart = null; if (IsMouseCaptured) ReleaseMouseCapture(); InvalidateVisual(); }
    public void DeleteSelection()
    {
        if (draft is null || mode is not (DocumentCanvasMode.Select or DocumentCanvasMode.EditVertices) || selectedRing is null) return;
        DocumentEdit edit = mode == DocumentCanvasMode.EditVertices && selectedVertex is int index
            ? new DocumentEdit.DeleteVertex(selectedRing,index) : new DocumentEdit.DeleteRing(selectedRing);
        EmitEdit(edit); selectedVertex = null; InvalidateVisual();
    }
    public void InsertVertexAt(Point position)
    {
        if (mode != DocumentCanvasMode.EditVertices || SelectedRing() is not { } ring) return;
        var segment = NearestSegment(ring,position);
        if (segment.Index >= 0 && segment.Distance <= 8) EmitEdit(new DocumentEdit.AddVertex(ring.Id,segment.Index+1,ViewportToSource(position)));
    }
    public void CloseSelectedRing()
    { if (mode is DocumentCanvasMode.Select or DocumentCanvasMode.EditVertices && SelectedRing() is { Closed: false } ring) EmitEdit(new DocumentEdit.CloseRing(ring.Id)); }
    void EmitEdit(DocumentEdit edit)
    {
        emittingEdit = true;
        try { RingEdited?.Invoke(edit); } finally { emittingEdit = false; }
    }
    void SelectAt(Point position, bool vertices)
    {
        selectedRing = null; selectedVertex = null; double nearest = 8;
        if (vertices)
            foreach (var ring in Rings())
                for (int i=0;i<ring.Points.Length;i++)
                {
                    double distance = (SourceToViewport(ring.Points[i])-position).Length;
                    if (distance <= nearest) { nearest = distance; selectedRing = ring.Id; selectedVertex = i; }
                }
        if (selectedRing == null)
            foreach (var ring in Rings())
            {
                var hit = NearestSegment(ring, position);
                if (hit.Distance <= nearest) { nearest = hit.Distance; selectedRing = ring.Id; }
            }
        SelectionChanged?.Invoke(this,EventArgs.Empty);
    }
    (int Index,double Distance) NearestSegment(DocumentRing ring, Point position)
    {
        int index = -1; double nearest = double.PositiveInfinity;
        int count = ring.Closed ? ring.Points.Length : ring.Points.Length-1;
        for (int i=0;i<count;i++)
        {
            var a=SourceToViewport(ring.Points[i]); var b=SourceToViewport(ring.Points[(i+1)%ring.Points.Length]); var delta=b-a;
            double t=delta.LengthSquared==0?0:Math.Clamp(Vector.Multiply(position-a,delta)/delta.LengthSquared,0,1);
            var distance=(position-(a+delta*t)).Length;
            if (distance < nearest) {nearest=distance;index=i;}
        }
        return (index,nearest);
    }
    IEnumerable<DocumentRing> Rings() => draft is null ? [] : draft.Outer is { } outer ? new[] {outer}.Concat(draft.HoleCandidates) : draft.HoleCandidates;
    DocumentRing? SelectedRing() => Rings().FirstOrDefault(r=>r.Id==selectedRing);
    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e); Focus();
        if (e.ChangedButton == MouseButton.Middle) {panStart=e.GetPosition(this);panViewport=viewport;CaptureMouse();e.Handled=true;return;}
        if (e.ChangedButton != MouseButton.Left) return;
        if (e.ClickCount == 2 && mode == DocumentCanvasMode.EditVertices) InsertVertexAt(e.GetPosition(this));
        else if (e.ClickCount == 2 && mode is DocumentCanvasMode.DrawOuter or DocumentCanvasMode.DrawHole) CompleteRing();
        else PointerDown(e.GetPosition(this));
        if (mode is DocumentCanvasMode.WorkArea or DocumentCanvasMode.EditVertices) CaptureMouse();
        e.Handled=true;
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e); var position=e.GetPosition(this);
        if (panStart is { } from) { var delta=position-from; SetViewport(panViewport.Then(new(1,0,0,1,delta.X,delta.Y))); }
        else PointerMove(position);
    }
    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.ChangedButton==MouseButton.Middle) panStart=null;
        if (e.ChangedButton==MouseButton.Left) PointerUp(e.GetPosition(this));
        if (IsMouseCaptured) ReleaseMouseCapture(); e.Handled=true;
    }
    protected override void OnMouseWheel(MouseWheelEventArgs e) {base.OnMouseWheel(e);ZoomAt(e.GetPosition(this),Math.Pow(1.15,e.Delta/120.0));e.Handled=true;}
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key==Key.Escape) {CancelOperation();selectedRing=null;selectedVertex=null;SelectionChanged?.Invoke(this,EventArgs.Empty);e.Handled=true;}
        else if (e.Key==Key.Delete) {DeleteSelection();e.Handled=true;}
        else if (e.Key==Key.Enter) {if (mode is DocumentCanvasMode.DrawOuter or DocumentCanvasMode.DrawHole) CompleteRing();else CloseSelectedRing();e.Handled=true;}
        else if (e.Key==Key.Insert && pointer is { } position) {InsertVertexAt(position);e.Handled=true;}
        else if (mode==DocumentCanvasMode.EditVertices && selectedVertex is int index && SelectedRing() is { } ring && e.Key is Key.Left or Key.Right or Key.Up or Key.Down)
        {
            var p=SourceToViewport(ring.Points[index]); double step=Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)?10:1;
            var next=new Point(p.X+(e.Key==Key.Left?-step:e.Key==Key.Right?step:0),p.Y+(e.Key==Key.Up?-step:e.Key==Key.Down?step:0));
            EmitEdit(new DocumentEdit.MoveVertex(ring.Id,index,ViewportToSource(next)));e.Handled=true;
        }
    }
    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);
    // Jüri 03.11: kontuurid joonistatakse valge halo peale (paberi eelvaade on valge mõlemas teemas), seega tumedad paberitoonid mõlemas teemas.
    // Varem teema võtmed: tumedas teemas helesinine/-oranž joon valgel halol ja paberil (≈ 2:1), töövälja raam heledas teemas valgel 1,4:1.
    static readonly Brush Halo=Common.ThemeInk.Frozen(0xFF,0xFF,0xFF), InkAccent=Common.ThemeInk.Frozen(0x15,0x70,0xC8), InkAccent2=Common.ThemeInk.Frozen(0x0D,0x5B,0xA3),
        InkWarn=Common.ThemeInk.Frozen(0xB4,0x53,0x09), InkMuted=Common.ThemeInk.Frozen(0x58,0x6B,0x80);
    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc); dc.DrawRectangle((Brush)GetValue(SurfaceBrushProperty),null,new Rect(RenderSize));
        if (page is null) return;
        if (preview is { } image)
        {
            var m=page.PreviewToSource.Then(viewport);
            dc.PushTransform(new MatrixTransform(m.A,m.B,m.C,m.D,m.E,m.F));
            dc.DrawImage(image,new Rect(0,0,image.PixelWidth,image.PixelHeight)); dc.Pop();
        }
        foreach (var ring in Rings())
        {
            var brush=ring.Id==selectedRing?InkAccent:ring.Role==DocumentRingRole.Unresolved?InkWarn:ring.Role==DocumentRingRole.Exclude?InkMuted:InkAccent2;
            var pen=new Pen(brush,ring.Id==selectedRing?3:2) {DashStyle=ring.Role is DocumentRingRole.Exclude or DocumentRingRole.Unresolved?DashStyles.Dot:ring.Role==DocumentRingRole.Hole?DashStyles.Dash:DashStyles.Solid};
            DrawPath(dc,ring.Points,ring.Closed,new Pen(Halo,pen.Thickness+2)); DrawPath(dc,ring.Points,ring.Closed,pen);
            if (mode==DocumentCanvasMode.EditVertices)
                for(int i=0;i<ring.Points.Length;i++) dc.DrawEllipse(i==selectedVertex&&ring.Id==selectedRing?brush:Halo,new Pen(brush,1.5),SourceToViewport(ring.Points[i]),4,4);
        }
        if (draft is { } d)
        {
            var r=d.WorkArea;
            DrawPath(dc,[new(r.X0,r.Y0),new(r.X1,r.Y0),new(r.X1,r.Y1),new(r.X0,r.Y1)],true,new Pen(Halo,3)); DrawPath(dc,[new(r.X0,r.Y0),new(r.X1,r.Y0),new(r.X1,r.Y1),new(r.X0,r.Y1)],true,new Pen(InkMuted,1){DashStyle=DashStyles.Dash});
            if (d.SeedPoint is { } seed) dc.DrawEllipse(null,new Pen(InkAccent,2),SourceToViewport(seed),5,5);
        }
        var temporary=drawing.ToList();
        if (drawing.Count>0 && pointer is { } last) temporary.Add(ViewportToSource(last));
        DrawPath(dc,temporary,false,new Pen(Halo,4)); DrawPath(dc,temporary,false,new Pen(InkAccent,2));
        if (start is { } first && pointer is { } cursor)
        {
            var a=SourceToViewport(first);
            if (mode==DocumentCanvasMode.WorkArea) {dc.DrawRectangle(null,new Pen(Halo,3),new Rect(a,cursor));dc.DrawRectangle(null,new Pen(InkAccent,1),new Rect(a,cursor));}
            else if (mode==DocumentCanvasMode.Calibration) {dc.DrawLine(new Pen(Halo,4),a,cursor);dc.DrawLine(new Pen(InkWarn,2),a,cursor);dc.DrawEllipse(Halo,new Pen(InkWarn,2),a,4,4);}
            else if (mode==DocumentCanvasMode.EditVertices) dc.DrawEllipse(null,new Pen(InkAccent,2),cursor,5,5);
        }
    }
    void DrawPath(DrawingContext dc,IEnumerable<Point2D> points,bool closed,Pen pen)
    {
        var list=points.Select(SourceToViewport).ToArray(); if(list.Length<2) return;
        var geometry=new StreamGeometry(); using(var context=geometry.Open()) {context.BeginFigure(list[0],false,closed);context.PolyLineTo(list.Skip(1).ToArray(),true,false);} geometry.Freeze();dc.DrawGeometry(null,pen,geometry);
    }
}
