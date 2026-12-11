Imports System.Drawing
Imports System.Drawing.Drawing2D
Imports System.Globalization
Imports System.Windows.Forms
Imports DxfSorter.Bending

' Painutuse simulatsiooni vaade (1.9.0): ristlõige templi, matriitsi, tala ja lauaga. Geomeetria ja kokkupõrke kontroll tulevad
' DxfSorter.Core/Bending/BendSimulation-ist (kontroll BendSimulationRegression); siin on ainult joonistamine.
Friend Class BendSimCanvas
    Inherits Control

    Private shownFrame As SimulationFrame
    Private caption As String = ""
    Private emptyText As String = ""
    Private outcome As BendCheckStatus
    Private upper As ToolSpan
    Private lower As ToolSpan
    Private pressLength As Double
    Private bendSpan As Double
    Private sceneMode As Integer

    Public Sub New()
        SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or ControlStyles.ResizeRedraw, True)
        BackColor = Color.White
    End Sub

    ' frame = Nothing → näidatakse ainult teksti (nt miks simulatsiooni ei ole).
    Public Sub Display(frame As SimulationFrame, message As String, Optional span As Double = 0, Optional machineWidth As Double = 0,
                       Optional punch As ToolSpan = Nothing, Optional die As ToolSpan = Nothing)
        shownFrame = frame
        caption = If(frame Is Nothing, "", If(message, ""))
        emptyText = If(frame Is Nothing, If(message, ""), "")
        bendSpan = span
        pressLength = machineWidth
        upper = punch
        lower = die
        Invalidate()
    End Sub

    Public Sub SetSceneMode(mode As Integer)
        sceneMode = mode
        Invalidate()
    End Sub

    Public Sub SetOutcome(status As BendCheckStatus)
        outcome = status
        Invalidate()
    End Sub

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        MyBase.OnPaint(e)
        Dim g = e.Graphics
        g.SmoothingMode = SmoothingMode.AntiAlias
        g.Clear(Color.FromArgb(242, 246, 250))
        Dim pad = DrawCaption(g)
        If shownFrame Is Nothing OrElse shownFrame.Part Is Nothing OrElse shownFrame.Part.Length < 3 Then
            If emptyText.Length > 0 Then
                Using brush As New SolidBrush(Color.Gray)
                    g.DrawString(emptyText, Font, brush, New RectangleF(14, pad + 8, Math.Max(1, Width - 28), Math.Max(1, Height - pad - 8)))
                End Using
            End If
            Return
        End If
        If sceneMode <> 2 AndAlso bendSpan > 0 Then
            Dim scene = Rectangle.FromLTRB(18, pad + 10, Width - 18, Height - 12)
            PressScene.Draw(g, scene, shownFrame, bendSpan, pressLength, upper, lower, sceneMode = 1)
            Return
        End If
        ' Vaateaken: detail, matriits ja templi alumine osa; tala ja laud ulatuvad vajadusel pildist välja.
        Dim minX = Double.MaxValue, maxX = Double.MinValue, minY = Double.MaxValue, maxY = Double.MinValue
        For Each p In shownFrame.Part.Concat(shownFrame.Die).Concat(If(shownFrame.CrossWall, Array.Empty(Of SimPoint)()))
            minX = Math.Min(minX, p.X) : maxX = Math.Max(maxX, p.X) : minY = Math.Min(minY, p.Y) : maxY = Math.Max(maxY, p.Y)
        Next
        Dim punchLow = shownFrame.Punch.Min(Function(p) p.Y), punchHigh = shownFrame.Punch.Max(Function(p) p.Y)
        maxY = Math.Max(maxY, punchHigh + 25)
        minY = Math.Min(minY, punchLow) - 25
        For Each p In shownFrame.Punch
            minX = Math.Min(minX, p.X) : maxX = Math.Max(maxX, p.X)
        Next
        If shownFrame.FailureKind <> SimFailureKind.GaugeOutOfRange Then maxX = Math.Max(maxX, shownFrame.GaugeDistance + 12)
        Dim topPad = pad + 10, margin = 14
        Dim spanX = Math.Max(maxX - minX, 1), spanY = Math.Max(maxY - minY, 1)
        Dim zoom = Math.Min((Width - 2 * margin) / spanX, (Height - topPad - margin) / spanY)
        If zoom <= 0 OrElse Double.IsNaN(zoom) Then Return
        Dim offsetX = margin + ((Width - 2 * margin) - spanX * zoom) / 2 - minX * zoom
        Dim offsetY = topPad + ((Height - topPad - margin) - spanY * zoom) / 2 + maxY * zoom
        Dim map As Func(Of SimPoint, PointF) = Function(p As SimPoint) New PointF(CSng(offsetX + p.X * zoom), CSng(offsetY - p.Y * zoom))
        Using toolBrush As New SolidBrush(Color.FromArgb(200, 204, 210)), frameBrush As New SolidBrush(Color.FromArgb(228, 230, 234)), toolPen As New Pen(Color.FromArgb(90, 96, 105), 1.0F),
              partBrush As New SolidBrush(If(shownFrame.Collision, Color.FromArgb(230, 90, 80), Color.FromArgb(60, 130, 215))), partPen As New Pen(If(shownFrame.Collision, Color.DarkRed, Color.FromArgb(20, 70, 140)), 1.2F),
              gaugeBrush As New SolidBrush(Color.FromArgb(240, 160, 40))
            FillShape(g, shownFrame.Table, map, frameBrush, toolPen)
            FillShape(g, shownFrame.Ram, map, frameBrush, toolPen)
            FillShape(g, shownFrame.DieAdapter, map, frameBrush, toolPen)
            FillShape(g, shownFrame.Die, map, toolBrush, toolPen)
            FillShape(g, shownFrame.Punch, map, toolBrush, toolPen)
            ' Tagapiire: detaili tagumine serv enne painutust.
            If shownFrame.FailureKind = SimFailureKind.GaugeOutOfRange Then
                ' Tagapiire ei olnud selles asendis saavutatav. Näita põhjust päises, mitte oletatavat sõrme asendit.
            ElseIf shownFrame.BackGauge IsNot Nothing Then
                FillShape(g, shownFrame.BackGauge, map, gaugeBrush, toolPen)
            Else
                Dim stopAt = map(New SimPoint(shownFrame.GaugeDistance, 0))
                g.FillRectangle(gaugeBrush, stopAt.X, stopAt.Y - CSng(Math.Max(10, 14 * zoom)), CSng(Math.Max(6, 8 * zoom)), CSng(Math.Max(12, 18 * zoom)))
            End If
            If shownFrame.CrossWall IsNot Nothing Then
                Using wall As New SolidBrush(Color.FromArgb(95, partBrush.Color))
                    FillShape(g, shownFrame.CrossWall, map, wall, partPen)
                End Using
            End If
            FillShape(g, shownFrame.Part, map, partBrush, partPen)
        End Using
    End Sub

    Private Function DrawCaption(g As Graphics) As Integer
        Dim state = If(outcome?.State, BendCheckState.NoInput)
        Dim failedFrame = shownFrame IsNot Nothing AndAlso (shownFrame.Collision OrElse shownFrame.FailureKind <> SimFailureKind.None)
        If Not failedFrame AndAlso String.IsNullOrEmpty(caption) AndAlso (outcome Is Nothing OrElse state = BendCheckState.NoInput) Then Return 5
        Dim red = state = BendCheckState.Blocked OrElse (failedFrame AndAlso state = BendCheckState.Passed)
        Dim yellow = Not red AndAlso (failedFrame OrElse state = BendCheckState.Incomplete OrElse state = BendCheckState.Alternative)
        Dim ink = If(red, Color.FromArgb(146, 41, 32), If(yellow, Color.FromArgb(117, 78, 20), Color.FromArgb(38, 63, 83)))
        Dim bg = If(red, Color.FromArgb(251, 231, 228), If(yellow, Color.FromArgb(255, 246, 219), Color.White))
        Dim title = If(red, "Takistus", If(yellow, "Kontrolli enne painutamist", "Painutuse simulatsioon"))
        Dim lines As New List(Of String)
        If outcome IsNot Nothing AndAlso (red OrElse yellow) AndAlso outcome.Detail.Length > 0 Then lines.Add(outcome.Detail)
        If caption.Length > 0 AndAlso Not lines.Contains(caption) Then lines.Add(caption)
        If upper IsNot Nothing AndAlso lower IsNot Nothing Then lines.Add(upper.Label() & "   ·   " & lower.Label())
        Dim rows = lines.SelectMany(Function(line) line.Replace(vbCr, "").Split(ChrW(10))).ToArray()
        Dim maxWidth = Math.Max(1, Width - 36)
        Dim rowHeights = rows.Select(Function(row) Math.Max(Font.Height + 2, CInt(Math.Ceiling(g.MeasureString(row, Font, maxWidth).Height)))).ToArray()
        Dim messageHeight = rowHeights.Sum()
        Dim panelHeight = Math.Min(Math.Max(Font.Height + 19, Font.Height + messageHeight + 24), Math.Max(42, Me.Height \ 2))
        Using brush As New SolidBrush(bg), textBrush As New SolidBrush(ink), bold As New Font(Font, FontStyle.Bold)
            g.FillRectangle(brush, 8, 6, Math.Max(1, Width - 16), panelHeight)
            g.DrawString(title, bold, textBrush, 18, 12)
            Dim y = 16 + Font.Height
            For index = 0 To rows.Length - 1
                Dim remaining = Math.Min(rowHeights(index), panelHeight + 3 - y)
                If remaining <= 0 Then Exit For
                g.DrawString(rows(index), Font, textBrush, New RectangleF(18, y, maxWidth, remaining))
                y += rowHeights(index)
            Next
        End Using
        Return panelHeight + 8
    End Function

    Private Shared Sub FillShape(g As Graphics, points As SimPoint(), map As Func(Of SimPoint, PointF), brush As Brush, pen As Pen)
        If points Is Nothing OrElse points.Length < 3 Then Return
        Dim mapped = points.Select(map).ToArray()
        g.FillPolygon(brush, mapped)
        g.DrawPolygon(pen, mapped)
    End Sub
End Class
