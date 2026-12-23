Imports System.Collections.Generic
Imports System.Drawing
Imports System.Drawing.Drawing2D
Imports System.Globalization
Imports System.Linq
Imports System.Windows.Forms
Imports DxfSorter.Bending

''' <summary>
''' 1.22.0 Joonestus: lahtilaotuse lõuend. Näitab kontuuri (nurgad töödeldud), avasid, paindejooni ja nurkade märke; hiirega saab
''' joonistada kontuuri, lisada paindejoone ja ava ning valida ja nihutada. Rullik suumib, parem nupp nihutab vaadet.
''' </summary>
Friend NotInheritable Class SketchCanvas
    Inherits Control

    Friend Enum SketchTool
        Pick
        Outline
        Bend
        Hole
    End Enum

    Private model As FlatSketch
    Private built As SketchResult
    Private zoom As Double = 2
    Private originX As Double = 40
    Private originY As Double = 40
    Private panning As Boolean
    Private lastMouse As Point
    Private downAt As Point
    Private dragging As Boolean
    Private bendStart As PointF?
    Private hover As PointF
    Private ReadOnly drawing As New List(Of PointF)

    Public Property Tool As SketchTool = SketchTool.Pick
    Public Property SelectedBend As SketchBend
    Public Property SelectedHole As SketchHole
    Public Property SelectedCorner As SketchCorner
    Public Property NewHoleDiameter As Double = 10

    ''' <summary>Lõuend muutis joonist (lisas, nihutas): vorm arvutab uuesti.</summary>
    Public Event Edited As EventHandler
    Public Event SelectionChanged As EventHandler
    Public Event Hovered(x As Double, y As Double)

    Public Sub New()
        DoubleBuffered = True
        SetStyle(ControlStyles.ResizeRedraw Or ControlStyles.Selectable Or ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint, True)
        BackColor = Color.White
        TabStop = True
        AccessibleName = "Lahtilaotuse joonis"
    End Sub

    Public Sub SetSketch(sketch As FlatSketch, result As SketchResult, Optional fitView As Boolean = False)
        model = sketch
        built = result
        If SelectedBend IsNot Nothing AndAlso Not sketch.Bends.Contains(SelectedBend) Then SelectedBend = Nothing
        If SelectedHole IsNot Nothing AndAlso Not sketch.Holes.Contains(SelectedHole) Then SelectedHole = Nothing
        If SelectedCorner IsNot Nothing AndAlso Not sketch.Corners.Contains(SelectedCorner) Then
            Dim old = SelectedCorner
            SelectedCorner = sketch.Corners.FirstOrDefault(Function(c) Math.Abs(c.X - old.X) < 0.01 AndAlso Math.Abs(c.Y - old.Y) < 0.01)
        End If
        If fitView Then Fit() Else Invalidate()
    End Sub

    Public Sub Fit()
        If model Is Nothing Then Return
        Dim box = model.Bounds()
        Dim width = Math.Max(10, box.MaxX - box.MinX), height = Math.Max(10, box.MaxY - box.MinY)
        zoom = Math.Max(0.02, Math.Min((ClientSize.Width - 90) / width, (ClientSize.Height - 90) / height))
        originX = (ClientSize.Width - width * zoom) / 2 - box.MinX * zoom
        originY = (ClientSize.Height + height * zoom) / 2 + box.MinY * zoom
        Invalidate()
    End Sub

    Public Sub CancelDrawing()
        drawing.Clear()
        bendStart = Nothing
        Invalidate()
    End Sub

    ' ---- teisendused ----

    Private Function ToScreen(x As Double, y As Double) As PointF
        Return New PointF(CSng(originX + x * zoom), CSng(originY - y * zoom))
    End Function

    Private Function ToWorld(point As Point) As PointF
        Return New PointF(CSng((point.X - originX) / zoom), CSng((originY - point.Y) / zoom))
    End Function

    Private Function GridStep() As Double
        Return If(zoom >= 8, 0.5, If(zoom >= 1.5, 1.0, If(zoom >= 0.4, 5.0, 10.0)))
    End Function

    ''' <summary>Punkt võrgule; kontuuri tipp tõmbab ligi (8 pikslit).</summary>
    Private Function Snap(point As Point) As PointF
        Dim world = ToWorld(point)
        If model IsNot Nothing Then
            For Each segment In model.Outline
                Dim corner = ToScreen(segment.X1, segment.Y1)
                If Math.Abs(corner.X - point.X) <= 8 AndAlso Math.Abs(corner.Y - point.Y) <= 8 Then Return New PointF(CSng(segment.X1), CSng(segment.Y1))
            Next
        End If
        Dim unit = GridStep()
        Return New PointF(CSng(Math.Round(world.X / unit) * unit), CSng(Math.Round(world.Y / unit) * unit))
    End Function

    ' ---- hiir ----

    Protected Overrides Sub OnMouseWheel(e As MouseEventArgs)
        Dim before = ToWorld(e.Location)
        zoom = Math.Max(0.02, Math.Min(200, zoom * If(e.Delta > 0, 1.2, 1 / 1.2)))
        originX = e.X - before.X * zoom
        originY = e.Y + before.Y * zoom
        Invalidate()
    End Sub

    Protected Overrides Sub OnMouseDown(e As MouseEventArgs)
        Focus()
        If model Is Nothing Then Return
        If e.Button = MouseButtons.Right OrElse e.Button = MouseButtons.Middle Then
            panning = True
            lastMouse = e.Location
            Return
        End If
        If e.Button <> MouseButtons.Left Then Return
        downAt = e.Location
        dragging = False
        Select Case Tool
            Case SketchTool.Pick
                PickAt(e.Location)
            Case SketchTool.Bend
                bendStart = Snap(e.Location)
        End Select
    End Sub

    Protected Overrides Sub OnMouseMove(e As MouseEventArgs)
        If panning Then
            originX += e.X - lastMouse.X
            originY += e.Y - lastMouse.Y
            lastMouse = e.Location
            Invalidate()
            Return
        End If
        hover = Snap(e.Location)
        RaiseEvent Hovered(hover.X, hover.Y)
        If e.Button = MouseButtons.Left AndAlso (Math.Abs(e.X - downAt.X) > 4 OrElse Math.Abs(e.Y - downAt.Y) > 4) Then dragging = True
        If e.Button = MouseButtons.Left AndAlso dragging AndAlso Tool = SketchTool.Pick AndAlso model IsNot Nothing Then
            If SelectedHole IsNot Nothing Then
                SelectedHole.X = hover.X : SelectedHole.Y = hover.Y
                RaiseEvent Edited(Me, EventArgs.Empty)
            ElseIf SelectedBend IsNot Nothing Then
                MoveBend(SelectedBend, hover)
                RaiseEvent Edited(Me, EventArgs.Empty)
            End If
        End If
        Invalidate()
    End Sub

    ''' <summary>Paindejoon nihkub endaga risti nii, et läheb läbi antud punkti.</summary>
    Private Shared Sub MoveBend(bend As SketchBend, target As PointF)
        Dim dx = bend.X2 - bend.X1, dy = bend.Y2 - bend.Y1
        Dim length = Math.Sqrt(dx * dx + dy * dy)
        If length < 0.001 Then Return
        Dim nx = -dy / length, ny = dx / length
        Dim shift = (target.X - bend.X1) * nx + (target.Y - bend.Y1) * ny
        bend.X1 += shift * nx : bend.Y1 += shift * ny
        bend.X2 += shift * nx : bend.Y2 += shift * ny
    End Sub

    Protected Overrides Sub OnMouseUp(e As MouseEventArgs)
        If panning Then
            panning = False
            Return
        End If
        If e.Button <> MouseButtons.Left OrElse model Is Nothing Then Return
        Dim point = Snap(e.Location)
        Select Case Tool
            Case SketchTool.Outline
                If drawing.Count >= 3 Then
                    Dim first = ToScreen(drawing(0).X, drawing(0).Y)
                    If Math.Abs(first.X - e.X) <= 9 AndAlso Math.Abs(first.Y - e.Y) <= 9 Then
                        CloseOutline()
                        Return
                    End If
                End If
                If drawing.Count = 0 OrElse Math.Abs(drawing(drawing.Count - 1).X - point.X) > 0.001 OrElse Math.Abs(drawing(drawing.Count - 1).Y - point.Y) > 0.001 Then drawing.Add(point)
                Invalidate()
            Case SketchTool.Bend
                If bendStart.HasValue Then AddBend(bendStart.Value, point, dragging)
                bendStart = Nothing
            Case SketchTool.Hole
                Dim hole As New SketchHole With {.X = point.X, .Y = point.Y, .Diameter = NewHoleDiameter}
                model.Holes.Add(hole)
                SelectedHole = hole : SelectedBend = Nothing : SelectedCorner = Nothing
                RaiseEvent Edited(Me, EventArgs.Empty)
                RaiseEvent SelectionChanged(Me, EventArgs.Empty)
        End Select
        dragging = False
    End Sub

    Protected Overrides Sub OnMouseDoubleClick(e As MouseEventArgs)
        If Tool = SketchTool.Outline AndAlso drawing.Count >= 3 Then CloseOutline()
    End Sub

    Private Sub CloseOutline()
        Dim points = drawing.Select(Function(p) (X:=CDbl(p.X), Y:=CDbl(p.Y))).ToList()
        drawing.Clear()
        Try
            model.SetPolygon(points)
        Catch ex As ArgumentException
            Return
        End Try
        RaiseEvent Edited(Me, EventArgs.Empty)
    End Sub

    ''' <summary>Klõps: paindejoon lähima kontuuri serva suunas läbi klõpsatud punkti, üle kogu detaili. Lohistus: joon punktist punkti
    ''' (peaaegu rõhtne või püstine tehakse täpseks).</summary>
    Private Sub AddBend(first As PointF, last As PointF, dragged As Boolean)
        Dim box = model.Bounds()
        Dim bend As New SketchBend
        If dragged AndAlso (Math.Abs(last.X - first.X) > 0.5 OrElse Math.Abs(last.Y - first.Y) > 0.5) Then
            Dim dx = last.X - first.X, dy = last.Y - first.Y
            If Math.Abs(dy) < 0.05 * Math.Abs(dx) Then last = New PointF(last.X, first.Y)
            If Math.Abs(dx) < 0.05 * Math.Abs(dy) Then last = New PointF(first.X, last.Y)
            bend.X1 = first.X : bend.Y1 = first.Y : bend.X2 = last.X : bend.Y2 = last.Y
        Else
            ' Lähim sirge serv annab suuna.
            Dim best As DrawSegment = Nothing
            Dim bestDistance = Double.MaxValue
            For Each segment In model.Outline.Where(Function(s) Not s.IsArc)
                Dim sx = segment.X2 - segment.X1, sy = segment.Y2 - segment.Y1
                Dim lengthSquared = sx * sx + sy * sy
                If lengthSquared < 0.0001 Then Continue For
                Dim t = Math.Max(0.0, Math.Min(1.0, ((first.X - segment.X1) * sx + (first.Y - segment.Y1) * sy) / lengthSquared))
                Dim distance = Math.Sqrt((first.X - segment.X1 - t * sx) ^ 2 + (first.Y - segment.Y1 - t * sy) ^ 2)
                If distance < bestDistance Then
                    bestDistance = distance : best = segment
                End If
            Next
            If best Is Nothing Then Return
            Dim ux = best.X2 - best.X1, uy = best.Y2 - best.Y1
            Dim length = Math.Sqrt(ux * ux + uy * uy)
            ux /= length : uy /= length
            Dim reach = Math.Abs(box.MaxX - box.MinX) + Math.Abs(box.MaxY - box.MinY)
            ' Joon ümbrise servast servani (ehitamisel lõigatakse see kontuuri sisse).
            Dim low = -reach, high = reach
            If Math.Abs(ux) > 0.000001 Then
                Dim a = (box.MinX - first.X) / ux, b = (box.MaxX - first.X) / ux
                low = Math.Max(low, Math.Min(a, b)) : high = Math.Min(high, Math.Max(a, b))
            End If
            If Math.Abs(uy) > 0.000001 Then
                Dim a = (box.MinY - first.Y) / uy, b = (box.MaxY - first.Y) / uy
                low = Math.Max(low, Math.Min(a, b)) : high = Math.Min(high, Math.Max(a, b))
            End If
            If high - low < 1 Then Return
            bend.X1 = first.X + ux * low : bend.Y1 = first.Y + uy * low
            bend.X2 = first.X + ux * high : bend.Y2 = first.Y + uy * high
        End If
        Dim template = model.Bends.LastOrDefault()
        If template IsNot Nothing Then
            bend.Angle = template.Angle : bend.Up = template.Up : bend.Radius = template.Radius
        End If
        model.Bends.Add(bend)
        SelectedBend = bend : SelectedHole = Nothing : SelectedCorner = Nothing
        RaiseEvent Edited(Me, EventArgs.Empty)
        RaiseEvent SelectionChanged(Me, EventArgs.Empty)
    End Sub

    Private Sub PickAt(point As Point)
        Dim corner As SketchCorner = Nothing, bend As SketchBend = Nothing, hole As SketchHole = Nothing
        For Each item In model.Corners
            Dim at = ToScreen(item.X, item.Y)
            If Math.Abs(at.X - point.X) <= 9 AndAlso Math.Abs(at.Y - point.Y) <= 9 Then corner = item
        Next
        If corner Is Nothing Then
            For Each item In model.Holes
                Dim at = ToScreen(item.X, item.Y)
                Dim radius = Math.Max(6, item.Diameter / 2 * zoom)
                If (at.X - point.X) ^ 2 + (at.Y - point.Y) ^ 2 <= radius * radius Then hole = item
            Next
        End If
        If corner Is Nothing AndAlso hole Is Nothing Then
            Dim bestDistance = 7.0
            For Each item In model.Bends
                Dim a = ToScreen(item.X1, item.Y1), b = ToScreen(item.X2, item.Y2)
                Dim dx = b.X - a.X, dy = b.Y - a.Y
                Dim lengthSquared = dx * dx + dy * dy
                If lengthSquared < 1 Then Continue For
                Dim t = Math.Max(0.0F, Math.Min(1.0F, ((point.X - a.X) * dx + (point.Y - a.Y) * dy) / lengthSquared))
                Dim distance = Math.Sqrt((point.X - a.X - t * dx) ^ 2 + (point.Y - a.Y - t * dy) ^ 2)
                If distance < bestDistance Then
                    bestDistance = distance : bend = item
                End If
            Next
        End If
        SelectedCorner = corner : SelectedBend = bend : SelectedHole = hole
        Invalidate()
        RaiseEvent SelectionChanged(Me, EventArgs.Empty)
    End Sub

    Protected Overrides Function IsInputKey(keyData As Keys) As Boolean
        If keyData = Keys.Escape OrElse keyData = Keys.Delete OrElse keyData = Keys.Back OrElse keyData = Keys.Enter Then Return True
        Return MyBase.IsInputKey(keyData)
    End Function

    Public Event DeleteRequested As EventHandler

    Protected Overrides Sub OnKeyDown(e As KeyEventArgs)
        MyBase.OnKeyDown(e)
        Select Case e.KeyCode
            Case Keys.Escape
                CancelDrawing()
            Case Keys.Back
                If drawing.Count > 0 Then drawing.RemoveAt(drawing.Count - 1)
                Invalidate()
            Case Keys.Enter
                If Tool = SketchTool.Outline AndAlso drawing.Count >= 3 Then CloseOutline()
            Case Keys.Delete
                RaiseEvent DeleteRequested(Me, EventArgs.Empty)
        End Select
    End Sub

    ' ---- joonistamine ----

    Private Shared Function Fmt(value As Double) As String
        Return value.ToString("0.##", CultureInfo.CurrentCulture)
    End Function

    Private Sub PaintSegments(g As Graphics, pen As Pen, segments As IEnumerable(Of DrawSegment))
        For Each segment In segments
            If segment.IsArc Then
                Dim sweep = segment.A1 - segment.A0
                While sweep <= 0 : sweep += 2 * Math.PI : End While
                Dim radius = CSng(segment.R * zoom)
                If radius < 0.5F Then Continue For
                Dim centre = ToScreen(segment.CX, segment.CY)
                ' Ekraanil on y allapoole: nurk vastupidi.
                g.DrawArc(pen, centre.X - radius, centre.Y - radius, 2 * radius, 2 * radius, CSng(-segment.A0 * 180 / Math.PI), CSng(-sweep * 180 / Math.PI))
            Else
                g.DrawLine(pen, ToScreen(segment.X1, segment.Y1), ToScreen(segment.X2, segment.Y2))
            End If
        Next
    End Sub

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        Dim g = e.Graphics
        g.Clear(Color.White)
        g.SmoothingMode = SmoothingMode.AntiAlias
        ' Võrk: samm, mis on ekraanil vähemalt 12 pikslit.
        Dim unit = 1.0
        For Each candidate In {1.0, 5.0, 10.0, 50.0, 100.0, 500.0}
            unit = candidate
            If candidate * zoom >= 12 Then Exit For
        Next
        Using fine As New Pen(Color.FromArgb(236, 240, 245)), bold As New Pen(Color.FromArgb(214, 222, 232))
            Dim left = Math.Floor(-originX / zoom / unit) * unit, top = Math.Floor((originY - ClientSize.Height) / zoom / unit) * unit
            Dim x = left
            While originX + x * zoom < ClientSize.Width
                Dim sx = CSng(originX + x * zoom)
                g.DrawLine(If(Math.Abs(Math.IEEERemainder(x, unit * 5)) < 0.0001, bold, fine), sx, 0, sx, ClientSize.Height)
                x += unit
            End While
            Dim y = top
            While originY - y * zoom > 0
                Dim sy = CSng(originY - y * zoom)
                g.DrawLine(If(Math.Abs(Math.IEEERemainder(y, unit * 5)) < 0.0001, bold, fine), 0, sy, ClientSize.Width, sy)
                y += unit
            End While
        End Using
        If model Is Nothing Then Return
        Dim ink = Color.FromArgb(28, 40, 54)
        ' Joonistatud kontuur peenelt (nurkade töötlus võtab sellest osa ära), ehitatud kontuur jämedalt.
        Using faint As New Pen(Color.FromArgb(170, 182, 196), 1.0F) With {.DashStyle = DashStyle.Dash}, cut As New Pen(ink, 2.2F) With {.LineJoin = LineJoin.Round}
            PaintSegments(g, faint, model.Outline)
            If built IsNot Nothing AndAlso built.Blank IsNot Nothing Then
                PaintSegments(g, cut, built.Blank.Contour)
                For Each cutout In built.Blank.Cutouts
                    PaintSegments(g, cut, cutout)
                Next
            Else
                PaintSegments(g, cut, model.Outline)
            End If
            For Each hole In model.Holes
                Dim centre = ToScreen(hole.X, hole.Y)
                Dim radius = CSng(hole.Diameter / 2 * zoom)
                Using pen As New Pen(If(hole Is SelectedHole, Color.FromArgb(214, 90, 20), ink), If(hole Is SelectedHole, 3.0F, 2.2F))
                    g.DrawEllipse(pen, centre.X - radius, centre.Y - radius, 2 * radius, 2 * radius)
                End Using
            Next
        End Using
        ' Paindejooned: üles roheline, alla sinine; valitud jämedam.
        Using font As New Font(Me.Font.FontFamily, 9.0F, FontStyle.Bold)
            Dim number = 0
            For Each bend In model.Bends
                number += 1
                Dim shade = If(bend.Up, Color.FromArgb(22, 140, 70), Color.FromArgb(30, 100, 200))
                Dim a = ToScreen(bend.X1, bend.Y1), b = ToScreen(bend.X2, bend.Y2)
                Using pen As New Pen(shade, If(bend Is SelectedBend, 3.2F, 1.8F)) With {.DashStyle = DashStyle.Dash}
                    g.DrawLine(pen, a, b)
                End Using
                Dim label = "P" & number.ToString(CultureInfo.InvariantCulture) & " " & If(bend.Up, "↑", "↓") & " " & Fmt(bend.Angle) & "°" &
                    If(Double.IsNaN(bend.Radius), "", " R" & Fmt(bend.Radius))
                Dim size = g.MeasureString(label, font)
                Dim mid As New PointF((a.X + b.X) / 2 - size.Width / 2, (a.Y + b.Y) / 2 - size.Height - 2)
                Using back As New SolidBrush(Color.FromArgb(230, 255, 255, 255)), brush As New SolidBrush(shade)
                    g.FillRectangle(back, mid.X - 2, mid.Y, size.Width + 4, size.Height)
                    g.DrawString(label, font, brush, mid)
                End Using
            Next
            ' Nurgad: romb paindejoonte ristumiskohas (hall = ei muuda, oranž = töödeldud), valitud ümber ring.
            For Each corner In model.Corners
                Dim at = ToScreen(corner.X, corner.Y)
                Dim shade = If(corner.Relief = SketchRelief.Keep, Color.FromArgb(120, 132, 146), Color.FromArgb(214, 110, 20))
                Dim diamond = {New PointF(at.X, at.Y - 6), New PointF(at.X + 6, at.Y), New PointF(at.X, at.Y + 6), New PointF(at.X - 6, at.Y)}
                Using brush As New SolidBrush(shade), edge As New Pen(Color.White, 1.5F)
                    g.FillPolygon(brush, diamond)
                    g.DrawPolygon(edge, diamond)
                End Using
                If corner Is SelectedCorner Then
                    Using ring As New Pen(Color.FromArgb(214, 90, 20), 2.5F)
                        g.DrawEllipse(ring, at.X - 11, at.Y - 11, 22, 22)
                    End Using
                End If
            Next
            ' Pooleli kontuur ja paindejoon.
            Using live As New Pen(Color.FromArgb(214, 90, 20), 2.0F), brush As New SolidBrush(Color.FromArgb(214, 90, 20))
                If drawing.Count > 0 Then
                    Dim points = drawing.Select(Function(p) ToScreen(p.X, p.Y)).ToList()
                    points.Add(ToScreen(hover.X, hover.Y))
                    g.DrawLines(live, points.ToArray())
                    For Each point In points.Take(points.Count - 1)
                        g.FillEllipse(brush, point.X - 3.5F, point.Y - 3.5F, 7, 7)
                    Next
                    Dim last = drawing(drawing.Count - 1)
                    Dim span = Math.Sqrt((hover.X - last.X) ^ 2 + (hover.Y - last.Y) ^ 2)
                    g.DrawString(Fmt(span) & " mm", font, brush, ToScreen(hover.X, hover.Y).X + 10, ToScreen(hover.X, hover.Y).Y + 8)
                End If
                If bendStart.HasValue AndAlso dragging Then
                    live.DashStyle = DashStyle.Dash
                    g.DrawLine(live, ToScreen(bendStart.Value.X, bendStart.Value.Y), ToScreen(hover.X, hover.Y))
                End If
            End Using
            ' Üldmõõt ja kursori koht.
            Dim box = model.Bounds()
            Using brush As New SolidBrush(Color.FromArgb(70, 84, 100))
                If box.MaxX > box.MinX Then
                    g.DrawString(Fmt(box.MaxX - box.MinX) & " × " & Fmt(box.MaxY - box.MinY) & " mm", font, brush, 10, ClientSize.Height - font.Height - 8)
                End If
                g.DrawString("X " & Fmt(hover.X) & "   Y " & Fmt(hover.Y), font, brush, 10, 8)
            End Using
        End Using
        If Focused Then ControlPaint.DrawFocusRectangle(g, New Rectangle(1, 1, ClientSize.Width - 2, ClientSize.Height - 2))
    End Sub
End Class
