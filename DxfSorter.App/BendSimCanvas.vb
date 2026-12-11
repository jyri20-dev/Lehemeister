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

    Public Sub New()
        SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or ControlStyles.ResizeRedraw, True)
        BackColor = Color.White
    End Sub

    ' frame = Nothing → näidatakse ainult teksti (nt miks simulatsiooni ei ole).
    Public Sub Display(frame As SimulationFrame, message As String)
        shownFrame = frame
        caption = If(frame Is Nothing, "", If(message, ""))
        emptyText = If(frame Is Nothing, If(message, ""), "")
        Invalidate()
    End Sub

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        MyBase.OnPaint(e)
        Dim g = e.Graphics
        g.SmoothingMode = SmoothingMode.AntiAlias
        g.Clear(BackColor)
        If shownFrame Is Nothing OrElse shownFrame.Part Is Nothing OrElse shownFrame.Part.Length < 3 Then
            If emptyText.Length > 0 Then
                Using brush As New SolidBrush(Color.Gray)
                    g.DrawString(emptyText, Font, brush, New RectangleF(8, 8, Width - 16, Height - 16))
                End Using
            End If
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
        maxX = Math.Max(maxX, shownFrame.GaugeDistance + 12)
        Dim topPad = Font.Height * 3 + 5, margin = 14
        Dim spanX = Math.Max(maxX - minX, 1), spanY = Math.Max(maxY - minY, 1)
        Dim zoom = Math.Min((Width - 2 * margin) / spanX, (Height - topPad - margin) / spanY)
        If zoom <= 0 OrElse Double.IsNaN(zoom) Then Return
        Dim offsetX = margin + ((Width - 2 * margin) - spanX * zoom) / 2 - minX * zoom
        Dim offsetY = topPad + ((Height - topPad - margin) - spanY * zoom) / 2 + maxY * zoom
        Dim map As Func(Of SimPoint, PointF) = Function(p As SimPoint) New PointF(CSng(offsetX + p.X * zoom), CSng(offsetY - p.Y * zoom))
        Using toolBrush As New SolidBrush(Color.FromArgb(200, 204, 210)), frameBrush As New SolidBrush(Color.FromArgb(228, 230, 234)), toolPen As New Pen(Color.FromArgb(90, 96, 105), 1.0F),
              partBrush As New SolidBrush(If(shownFrame.Collision, Color.FromArgb(230, 90, 80), Color.FromArgb(60, 130, 215))), partPen As New Pen(If(shownFrame.Collision, Color.DarkRed, Color.FromArgb(20, 70, 140)), 1.2F),
              gaugeBrush As New SolidBrush(Color.FromArgb(240, 160, 40)), textBrush As New SolidBrush(If(shownFrame.Collision, Color.Firebrick, ForeColor))
            FillShape(g, shownFrame.Table, map, frameBrush, toolPen)
            FillShape(g, shownFrame.Ram, map, frameBrush, toolPen)
            FillShape(g, shownFrame.DieAdapter, map, frameBrush, toolPen)
            FillShape(g, shownFrame.Die, map, toolBrush, toolPen)
            FillShape(g, shownFrame.Punch, map, toolBrush, toolPen)
            ' Tagapiire: detaili tagumine serv enne painutust.
            If shownFrame.BackGauge IsNot Nothing Then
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
            g.DrawString(If(shownFrame.Collision AndAlso shownFrame.CollisionText.Length > 0, shownFrame.CollisionText, caption), Font, textBrush,
                New RectangleF(8, 5, Math.Max(1, Width - 16), topPad - 5))
        End Using
    End Sub

    Private Shared Sub FillShape(g As Graphics, points As SimPoint(), map As Func(Of SimPoint, PointF), brush As Brush, pen As Pen)
        If points Is Nothing OrElse points.Length < 3 Then Return
        Dim mapped = points.Select(map).ToArray()
        g.FillPolygon(brush, mapped)
        g.DrawPolygon(pen, mapped)
    End Sub
End Class
