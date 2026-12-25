Imports System.Drawing
Imports System.Drawing.Drawing2D
Imports System.Globalization
Imports System.Windows.Forms
Imports DxfSorter.Bending

' Pliiats (1.9.1): profiili külgvaate visandamine hiirega. Klõps lisab nurga, suund haardub 15° sammu ja pikkus 5 mm sammu külge
' (Shift = vaba). Visandist tehakse ääred DxfSorter.Core/Bending/BendSketch-iga (kontroll BendRegression); täpseid mõõte saab muuta lõigul topeltklõpsuga.
Friend Class BendSketchCanvas
    Inherits Control

    Public Const MmPerPixel As Double = 0.5
    Private Const AngleSnapDegrees As Double = 15
    Private Const LengthSnapMm As Double = 5

    Private ReadOnly sketchPoints As New List(Of PointF)
    Private ReadOnly undoHistory As New Stack(Of PointF())
    Private viewScale As Single = 1
    Private viewOffset As PointF
    Private clickedSegment As Integer = -1
    Private hoverPoint As PointF
    Private hoverActive As Boolean

    Public Event Finished As EventHandler
    Public Event PointsChanged As EventHandler
    Public Property SnapEnabled As Boolean = True

    Public ReadOnly Property PointCount As Integer
        Get
            Return sketchPoints.Count
        End Get
    End Property

    Public ReadOnly Property CanUndo As Boolean
        Get
            Return undoHistory.Count > 0
        End Get
    End Property

    Public Function Flanges() As List(Of BendFlange)
        Return BendSketch.ToFlanges(PointsMm(), angleStep:=0.01, lengthStep:=0.01)
    End Function

    Public Sub New()
        SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or ControlStyles.ResizeRedraw Or ControlStyles.Selectable, True)
        BackColor = Color.White
        Cursor = Cursors.Cross
    End Sub

    ' Visandi punktid millimeetrites, +Y üles.
    Private Function PointsMm() As List(Of SimPoint)
        Return sketchPoints.Select(Function(p) New SimPoint(p.X * MmPerPixel, -p.Y * MmPerPixel)).ToList()
    End Function

    Public Sub Clear()
        If sketchPoints.Count = 0 Then Return
        SaveUndo()
        sketchPoints.Clear()
        FitSketch()
        UpdateSketch()
    End Sub

    Public Sub Undo()
        If Not CanUndo Then Return
        sketchPoints.Clear()
        sketchPoints.AddRange(undoHistory.Pop())
        FitSketch()
        UpdateSketch()
    End Sub

    ''' <summary>Kas lõik on pooleli (Esc katkestab selle).</summary>
    Public ReadOnly Property HasPendingSegment As Boolean
        Get
            Return sketchPoints.Count > 0 AndAlso (hoverActive OrElse clickedSegment >= 0)
        End Get
    End Property

    Public Sub CancelPendingSegment()
        clickedSegment = -1
        hoverActive = False
        Invalidate()
    End Sub

    Private Sub SaveUndo()
        undoHistory.Push(sketchPoints.ToArray())
    End Sub

    Private Sub UpdateSketch()
        hoverActive = False
        RaiseEvent PointsChanged(Me, EventArgs.Empty)
        Invalidate()
    End Sub

    ' Hiire asukoht haardumisega eelmise punkti suhtes.
    Private Function Snapped(location As Point) As PointF
        Dim position As New PointF((location.X - viewOffset.X) / viewScale, (location.Y - viewOffset.Y) / viewScale)
        If sketchPoints.Count = 0 OrElse Not SnapEnabled OrElse (ModifierKeys And Keys.Shift) = Keys.Shift Then Return position
        Dim origin = sketchPoints(sketchPoints.Count - 1)
        Dim dx = position.X - origin.X, dy = position.Y - origin.Y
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
        If e.Button <> MouseButtons.Left OrElse e.Clicks <> 1 Then Return
        clickedSegment = SegmentAt(e.Location)
        If clickedSegment >= 0 Then Return
        Dim target = Snapped(e.Location)
        If sketchPoints.Count > 0 Then
            Dim last = sketchPoints(sketchPoints.Count - 1)
            If Math.Abs(last.X - target.X) < 1 AndAlso Math.Abs(last.Y - target.Y) < 1 Then Return
        End If
        SaveUndo()
        sketchPoints.Add(target)
        UpdateSketch()
    End Sub

    Protected Overrides Sub OnMouseMove(e As MouseEventArgs)
        MyBase.OnMouseMove(e)
        Dim overSegment = SegmentAt(e.Location) >= 0
        Cursor = If(overSegment, Cursors.Hand, Cursors.Cross)
        hoverPoint = Snapped(e.Location)
        hoverActive = Not overSegment
        If sketchPoints.Count > 0 Then Invalidate()
    End Sub

    Protected Overrides Sub OnMouseLeave(e As EventArgs)
        MyBase.OnMouseLeave(e)
        hoverActive = False
        Invalidate()
    End Sub

    Protected Overrides Sub OnMouseDoubleClick(e As MouseEventArgs)
        MyBase.OnMouseDoubleClick(e)
        If e.Button <> MouseButtons.Left OrElse clickedSegment < 0 Then Return
        Dim selected = SegmentAt(e.Location)
        If selected = clickedSegment Then EditSegment(selected)
    End Sub

    Private Function ToScreen(point As PointF) As PointF
        Return New PointF(point.X * viewScale + viewOffset.X, point.Y * viewScale + viewOffset.Y)
    End Function

    Private Function SegmentAt(location As Point) As Integer
        Dim found = -1
        Dim hitRadius = 8.0 * DeviceDpi / 96.0
        Dim closest = hitRadius * hitRadius
        For i = 0 To sketchPoints.Count - 2
            Dim a = ToScreen(sketchPoints(i)), b = ToScreen(sketchPoints(i + 1))
            Dim dx = CDbl(b.X - a.X), dy = CDbl(b.Y - a.Y)
            Dim squaredLength = dx * dx + dy * dy
            If squaredLength = 0 Then Continue For
            Dim fraction = ((location.X - a.X) * dx + (location.Y - a.Y) * dy) / squaredLength
            If fraction <= 0 OrElse fraction >= 1 Then Continue For
            Dim offsetX = location.X - (a.X + fraction * dx)
            Dim offsetY = location.Y - (a.Y + fraction * dy)
            Dim squaredDistance = offsetX * offsetX + offsetY * offsetY
            If squaredDistance < closest Then
                closest = squaredDistance
                found = i
            End If
        Next
        Return found
    End Function

    Private Sub EditSegment(index As Integer)
        Dim start = sketchPoints(index), finish = sketchPoints(index + 1)
        Dim currentHeading = Heading(start, finish)
        Dim reference = If(index = 0, 0.0, Heading(sketchPoints(index - 1), start))
        Dim angle = NormalizeAngle((reference - currentHeading) * 180 / Math.PI)
        Dim angleLimit = If(index = 0, 180D, 179D)
        Dim length = Math.Sqrt((finish.X - start.X) ^ 2 + (finish.Y - start.Y) ^ 2) * MmPerPixel

        Using dialog As New Form With {.Text = "Äär " & (index + 1).ToString(), .StartPosition = FormStartPosition.CenterParent,
            .FormBorderStyle = FormBorderStyle.FixedDialog, .ClientSize = New Size(390, 205), .MinimizeBox = False, .MaximizeBox = False,
            .Padding = New Padding(12)}
            AppTheme.Initialize(dialog)
            Dim fields As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 2, .RowCount = 4}
            fields.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 60))
            fields.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 40))
            For row = 0 To 3
                fields.RowStyles.Add(New RowStyle(SizeType.AutoSize))
            Next
            Dim lengthBox As New NumericUpDown With {.Minimum = 1D, .Maximum = Math.Max(20000D, Math.Ceiling(CDec(length))),
                .Value = Math.Max(1D, Math.Round(CDec(length), 2)), .DecimalPlaces = 2, .Dock = DockStyle.Fill, .AccessibleName = "Pikkus (mm)"}
            Dim angleCaption = If(index = 0, "Suund rõhtjoonest (°)", "Paine eelmisest äärest (°)")
            Dim angleBox As New NumericUpDown With {.Minimum = -angleLimit, .Maximum = angleLimit,
                .Value = Math.Clamp(Math.Round(CDec(angle), 2), -angleLimit, angleLimit), .DecimalPlaces = 2, .Dock = DockStyle.Fill, .AccessibleName = angleCaption}
            fields.Controls.Add(New Label With {.Text = "Pikkus (mm)", .AutoSize = True}, 0, 0)
            fields.Controls.Add(lengthBox, 1, 0)
            fields.Controls.Add(New Label With {.Text = angleCaption, .AutoSize = True}, 0, 1)
            fields.Controls.Add(angleBox, 1, 1)
            Dim hint As New Label With {.Text = "Positiivne nurk pöörab üles, negatiivne alla.", .AutoSize = True, .Tag = "muted"}
            fields.Controls.Add(hint, 0, 2)
            fields.SetColumnSpan(hint, 2)
            Dim actions As New FlowLayoutPanel With {.AutoSize = True, .WrapContents = False}
            Dim apply As New Button With {.Text = "Rakenda", .AutoSize = True, .Tag = "primary"}
            Dim cancel As New Button With {.Text = "Loobu", .AutoSize = True, .DialogResult = DialogResult.Cancel}
            AddHandler apply.Click, Sub()
                                        ' Value commits the text currently in the numeric field.
                                        Dim enteredAngle = angleBox.Value
                                        If index > 0 AndAlso enteredAngle <> 0 AndAlso Math.Abs(enteredAngle) < 1 Then
                                            UiMessage.Show(dialog, "Sisesta paindenurk 1…179° või 0° sirge jätku jaoks.", "Ääre mõõdud", MessageBoxButtons.OK, MessageBoxIcon.Information)
                                            angleBox.Focus()
                                            Return
                                        End If
                                        dialog.DialogResult = DialogResult.OK
                                    End Sub
            actions.Controls.Add(apply)
            actions.Controls.Add(cancel)
            fields.Controls.Add(actions, 0, 3)
            fields.SetColumnSpan(actions, 2)
            dialog.Controls.Add(fields)
            dialog.AcceptButton = apply
            dialog.CancelButton = cancel
            AppTheme.Apply(dialog)
            dialog.ActiveControl = lengthBox
            lengthBox.Select(0, lengthBox.Text.Length)
            If dialog.ShowDialog(FindForm()) <> DialogResult.OK Then Return
            SaveUndo()
            ResizeSegment(index, CDbl(lengthBox.Value), reference - CDbl(angleBox.Value) * Math.PI / 180)
        End Using
    End Sub

    Private Sub ResizeSegment(index As Integer, lengthMm As Double, newHeading As Double)
        Dim start = sketchPoints(index), oldEnd = sketchPoints(index + 1)
        Dim newEnd As New PointF(CSng(start.X + lengthMm / MmPerPixel * Math.Cos(newHeading)),
            CSng(start.Y + lengthMm / MmPerPixel * Math.Sin(newHeading)))
        Dim rotation = newHeading - Heading(start, oldEnd)
        Dim cosine = Math.Cos(rotation), sine = Math.Sin(rotation)
        ' Move the following points as a group to preserve their lengths and relative angles.
        For i = index + 2 To sketchPoints.Count - 1
            Dim dx = sketchPoints(i).X - oldEnd.X, dy = sketchPoints(i).Y - oldEnd.Y
            sketchPoints(i) = New PointF(CSng(newEnd.X + cosine * dx - sine * dy), CSng(newEnd.Y + sine * dx + cosine * dy))
        Next
        sketchPoints(index + 1) = newEnd
        FitSketch()
        UpdateSketch()
    End Sub

    Private Sub FitSketch()
        viewScale = 1
        viewOffset = PointF.Empty
        If sketchPoints.Count = 0 OrElse Width < 80 OrElse Height < 80 Then Return
        Dim minX = sketchPoints.Min(Function(p) p.X), maxX = sketchPoints.Max(Function(p) p.X)
        Dim minY = sketchPoints.Min(Function(p) p.Y), maxY = sketchPoints.Max(Function(p) p.Y)
        If minX >= 0 AndAlso maxX <= Width AndAlso minY >= 0 AndAlso maxY <= Height Then Return
        viewScale = Math.Min(1.0F, Math.Min((Width - 64) / Math.Max(1.0F, maxX - minX), (Height - 64) / Math.Max(1.0F, maxY - minY)))
        viewOffset = New PointF((Width - (maxX + minX) * viewScale) / 2, (Height - (maxY + minY) * viewScale) / 2)
    End Sub

    Protected Overrides Sub OnResize(e As EventArgs)
        MyBase.OnResize(e)
        If sketchPoints IsNot Nothing Then FitSketch()
    End Sub

    Private Shared Function Heading(a As PointF, b As PointF) As Double
        Return Math.Atan2(b.Y - a.Y, b.X - a.X)
    End Function

    Private Shared Function NormalizeAngle(angle As Double) As Double
        If angle > 180 Then Return angle - 360
        If angle <= -180 Then Return angle + 360
        Return angle
    End Function

    Protected Overrides Function IsInputKey(keyData As Keys) As Boolean
        Return keyData = Keys.Enter OrElse MyBase.IsInputKey(keyData)
    End Function

    Protected Overrides Sub OnKeyDown(e As KeyEventArgs)
        MyBase.OnKeyDown(e)
        If e.KeyCode = Keys.Enter AndAlso Flanges().Count >= 2 Then RaiseEvent Finished(Me, EventArgs.Empty)
        If e.KeyCode = Keys.Back Then Undo()
    End Sub

    Friend Sub DrawRightAngleSmoke()
        Clear()
        FitSketch()
        OnMouseDown(New MouseEventArgs(MouseButtons.Left, 1, 30, 170, 0))
        OnMouseDown(New MouseEventArgs(MouseButtons.Left, 1, 140, 170, 0))
        OnMouseDown(New MouseEventArgs(MouseButtons.Left, 1, 140, 40, 0))
    End Sub

    Friend Sub CheckEscapeSmoke(toolbarButton As Button)
        OnMouseDown(New MouseEventArgs(MouseButtons.Left, 1, 30, 30, 0))
        OnMouseDown(New MouseEventArgs(MouseButtons.Left, 1, 110, 30, 0))
        Dim original = sketchPoints.ToArray()
        If original.Length <> 2 Then Throw New InvalidOperationException("Esc testi jaoks ei tekkinud visandilõiku.")
        Const keyDownMessage As Integer = &H100
        For Each target As Control In New Control() {Me, toolbarButton}
            OnMouseMove(New MouseEventArgs(MouseButtons.None, 0, 110, 90, 0))
            target.Focus()
            Dim escapeMessage = Message.Create(target.Handle, keyDownMessage, New IntPtr(CInt(Keys.Escape)), IntPtr.Zero)
            If Not hoverActive OrElse Not target.PreProcessMessage(escapeMessage) OrElse hoverActive OrElse
                Not sketchPoints.SequenceEqual(original) Then
                Throw New InvalidOperationException("Esc ei katkestanud lõigu eelvaadet või muutis valmis joonist.")
            End If
        Next
    End Sub

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        Dim g = e.Graphics
        g.Clear(Color.FromArgb(249, 251, 255))
        g.SmoothingMode = SmoothingMode.AntiAlias
        ' Ruudustik hõreneb, kui kogu profiil mahutatakse vaatesse.
        Dim cell = Math.Max(12.0F, CSng(10 / MmPerPixel * viewScale))
        Using gridPen As New Pen(Color.FromArgb(225, 233, 243), 1.0F)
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
            Dim drawn = sketchPoints.Select(AddressOf ToScreen).ToArray()
            If drawn.Length >= 2 Then g.DrawLines(linePen, drawn)
            For i = 0 To sketchPoints.Count - 1
                g.FillEllipse(dotBrush, drawn(i).X - 4, drawn(i).Y - 4, 8, 8)
                If i > 0 Then DrawLength(g, sketchPoints(i - 1), sketchPoints(i), labelBrush)
                If i > 0 AndAlso i < sketchPoints.Count - 1 Then
                    DrawTurn(g, sketchPoints(i - 1), sketchPoints(i), sketchPoints(i + 1), labelBrush)
                End If
            Next
            If hoverActive AndAlso sketchPoints.Count > 0 Then
                Dim origin = sketchPoints(sketchPoints.Count - 1)
                g.DrawLine(previewPen, ToScreen(origin), ToScreen(hoverPoint))
                DrawLength(g, origin, hoverPoint, hintBrush)
                If sketchPoints.Count >= 2 Then DrawTurn(g, sketchPoints(sketchPoints.Count - 2), origin, hoverPoint, hintBrush)
            End If
        End Using
    End Sub

    Private Sub DrawLength(g As Graphics, a As PointF, b As PointF, brush As Brush)
        Dim length = Math.Sqrt((b.X - a.X) ^ 2 + (b.Y - a.Y) ^ 2) * MmPerPixel
        If length < 1 Then Return
        Dim center = ToScreen(New PointF((a.X + b.X) / 2, (a.Y + b.Y) / 2))
        DrawMeasurement(g, length.ToString("0.##", CultureInfo.CurrentCulture) & " mm", brush, center.X + 6, center.Y + 4)
    End Sub
    Private Sub DrawTurn(g As Graphics, a As PointF, b As PointF, c As PointF, brush As Brush)
        If b = c Then Return
        Dim turn = NormalizeAngle((Heading(a, b) - Heading(b, c)) * 180 / Math.PI)
        If Math.Abs(turn) < 1 Then Return
        Dim vertex = ToScreen(b)
        DrawMeasurement(g, Math.Abs(turn).ToString("0.##", CultureInfo.CurrentCulture) & "° " & If(turn > 0, "üles", "alla"), brush, vertex.X + 8, vertex.Y - Font.Height - 6)
    End Sub

    Private Sub DrawMeasurement(g As Graphics, value As String, brush As Brush, x As Single, y As Single)
        Dim size = g.MeasureString(value, Font)
        x = Math.Max(0.0F, Math.Min(x, ClientSize.Width - size.Width))
        y = Math.Max(0.0F, Math.Min(y, ClientSize.Height - size.Height))
        g.FillRectangle(Brushes.White, x, y, size.Width, size.Height)
        g.DrawString(value, Font, brush, x, y)
    End Sub
End Class
