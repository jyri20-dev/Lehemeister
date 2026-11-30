Imports System.Drawing
Imports System.Drawing.Drawing2D
Imports System.Globalization
Imports System.Windows.Forms
Imports DxfSorter.Bending

' Pliiats (1.9.1): profiili külgvaate visandamine hiirega. Klõps lisab nurga, suund haardub 15° sammu ja pikkus 5 mm sammu külge
' (Shift = vaba). Visandist tehakse ääred DxfSorter.Core/Bending/BendSketch-iga (kontroll BendRegression); täpsed mõõdud kirjutatakse tabelis.
Friend Class BendSketchCanvas
    Inherits Control

    Public Const MmPerPixel As Double = 0.5
    Private Const AngleSnapDegrees As Double = 15
    Private Const LengthSnapMm As Double = 5

    Private ReadOnly sketchPoints As New List(Of PointF)
    Private hoverPoint As PointF
    Private hoverActive As Boolean

    Public Event Finished As EventHandler

    Public Sub New()
        SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or ControlStyles.ResizeRedraw Or ControlStyles.Selectable, True)
        BackColor = Color.White
        Cursor = Cursors.Cross
    End Sub

    ' Visandi punktid millimeetrites, +Y üles.
    Public Function PointsMm() As List(Of SimPoint)
        Return sketchPoints.Select(Function(p) New SimPoint(p.X * MmPerPixel, -p.Y * MmPerPixel)).ToList()
    End Function

    Public Sub Clear()
        sketchPoints.Clear()
        Invalidate()
    End Sub

    Public Sub Undo()
        If sketchPoints.Count > 0 Then sketchPoints.RemoveAt(sketchPoints.Count - 1)
        Invalidate()
    End Sub

    ' Hiire asukoht haardumisega eelmise punkti suhtes.
    Private Function Snapped(location As Point) As PointF
        If sketchPoints.Count = 0 OrElse (ModifierKeys And Keys.Shift) = Keys.Shift Then Return New PointF(location.X, location.Y)
        Dim origin = sketchPoints(sketchPoints.Count - 1)
        Dim dx = location.X - origin.X, dy = location.Y - origin.Y
        Dim length = Math.Sqrt(dx * dx + dy * dy)
        If length < 1 Then Return origin
        Dim angle = Math.Round(Math.Atan2(dy, dx) * 180 / Math.PI / AngleSnapDegrees) * AngleSnapDegrees * Math.PI / 180
        Dim snappedLength = Math.Max(LengthSnapMm, Math.Round(length * MmPerPixel / LengthSnapMm) * LengthSnapMm) / MmPerPixel
        Return New PointF(CSng(origin.X + Math.Cos(angle) * snappedLength), CSng(origin.Y + Math.Sin(angle) * snappedLength))
    End Function

    Protected Overrides Sub OnMouseDown(e As MouseEventArgs)
        MyBase.OnMouseDown(e)
        Focus()
        If e.Button = MouseButtons.Right Then
            Undo()
            Return
        End If
        If e.Button <> MouseButtons.Left Then Return
        Dim target = Snapped(e.Location)
        If sketchPoints.Count > 0 Then
            Dim last = sketchPoints(sketchPoints.Count - 1)
            If Math.Abs(last.X - target.X) < 1 AndAlso Math.Abs(last.Y - target.Y) < 1 Then Return
        End If
        sketchPoints.Add(target)
        Invalidate()
    End Sub

    Protected Overrides Sub OnMouseMove(e As MouseEventArgs)
        MyBase.OnMouseMove(e)
        hoverPoint = Snapped(e.Location)
        hoverActive = True
        If sketchPoints.Count > 0 Then Invalidate()
    End Sub

    Protected Overrides Sub OnMouseLeave(e As EventArgs)
        MyBase.OnMouseLeave(e)
        hoverActive = False
        Invalidate()
    End Sub

    Protected Overrides Sub OnMouseDoubleClick(e As MouseEventArgs)
        MyBase.OnMouseDoubleClick(e)
        If e.Button = MouseButtons.Left AndAlso sketchPoints.Count >= 3 Then RaiseEvent Finished(Me, EventArgs.Empty)
    End Sub

    Protected Overrides Function IsInputKey(keyData As Keys) As Boolean
        Return keyData = Keys.Enter OrElse keyData = Keys.Escape OrElse MyBase.IsInputKey(keyData)
    End Function

    Protected Overrides Sub OnKeyDown(e As KeyEventArgs)
        MyBase.OnKeyDown(e)
        If e.KeyCode = Keys.Enter AndAlso sketchPoints.Count >= 3 Then RaiseEvent Finished(Me, EventArgs.Empty)
        If e.KeyCode = Keys.Escape Then Clear()
        If e.KeyCode = Keys.Back Then Undo()
    End Sub

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        Dim g = e.Graphics
        g.Clear(BackColor)
        g.SmoothingMode = SmoothingMode.AntiAlias
        ' Ruudustik 10 mm.
        Dim cell = CSng(10 / MmPerPixel)
        Using gridPen As New Pen(Color.FromArgb(236, 238, 242), 1.0F)
            Dim x = 0.0F
            While x < Width
                g.DrawLine(gridPen, x, 0, x, Height)
                x += cell
            End While
            Dim y = 0.0F
            While y < Height
                g.DrawLine(gridPen, 0, y, Width, y)
                y += cell
            End While
        End Using
        Using hintBrush As New SolidBrush(Color.Gray), linePen As New Pen(Color.FromArgb(40, 110, 200), 4.0F) With {.LineJoin = LineJoin.Round, .StartCap = LineCap.Round, .EndCap = LineCap.Round},
              previewPen As New Pen(Color.FromArgb(120, 160, 220), 2.0F) With {.DashStyle = DashStyle.Dash}, dotBrush As New SolidBrush(Color.FromArgb(20, 70, 140)), labelBrush As New SolidBrush(Color.Black)
            g.DrawString("Joonista profiil külgvaates: klõpsa iga nurga kohta. Topeltklõps või 'Valmis → tabelisse' viib kuju tabelisse, täpsed mõõdud kirjuta seal." & Environment.NewLine &
                         "Paremklõps = samm tagasi, Esc = tühjenda, Shift = vaba nurk. Ruut = 10 mm.", Font, hintBrush, 8, 6)
            If sketchPoints.Count >= 2 Then g.DrawLines(linePen, sketchPoints.ToArray())
            For i = 0 To sketchPoints.Count - 1
                g.FillEllipse(dotBrush, sketchPoints(i).X - 4, sketchPoints(i).Y - 4, 8, 8)
                If i > 0 Then DrawLength(g, sketchPoints(i - 1), sketchPoints(i), labelBrush)
            Next
            If hoverActive AndAlso sketchPoints.Count > 0 Then
                Dim origin = sketchPoints(sketchPoints.Count - 1)
                g.DrawLine(previewPen, origin, hoverPoint)
                DrawLength(g, origin, hoverPoint, hintBrush)
            End If
        End Using
    End Sub

    Private Sub DrawLength(g As Graphics, a As PointF, b As PointF, brush As Brush)
        Dim length = Math.Sqrt((b.X - a.X) ^ 2 + (b.Y - a.Y) ^ 2) * MmPerPixel
        If length < 1 Then Return
        g.DrawString("≈ " & length.ToString("0", CultureInfo.CurrentCulture), Font, brush, CSng((a.X + b.X) / 2 + 6), CSng((a.Y + b.Y) / 2 + 4))
    End Sub
End Class
