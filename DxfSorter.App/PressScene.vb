Imports System.Drawing
Imports System.Drawing.Drawing2D
Imports DxfSorter.Bending

' Ortograafiline vaade sama simulatsioonikaadri ristlõigetest. Ekstrusiooni Z on paindejoone telg.
Friend Module PressScene
    Private Class Face
        Public Points As Vec3()
        Public Fill As Color
        Public Depth As Double
    End Class

    Public Sub Draw(g As Graphics, area As Rectangle, frame As SimulationFrame, span As Double, machineLength As Double,
                    punch As ToolSpan, die As ToolSpan, overview As Boolean)
        Dim faces As New List(Of Face)
        Dim bodySpan = If(overview, Math.Max(span, machineLength), span + Math.Clamp(span * 0.3, 70, 260))
        Dim body = Color.FromArgb(If(overview, 224, 158), 172, 183, 197)
        Dim part = If(frame.Collision, Color.FromArgb(226, 77, 52), Color.FromArgb(38, 113, 169))
        Dim punchColor = If(punch?.Problem IsNot Nothing OrElse (frame.Collision AndAlso frame.CollisionElement = SimElement.Punch), Color.FromArgb(232, 110, 75), Color.FromArgb(207, 135, 85))
        Dim dieColor = If(die?.Problem IsNot Nothing OrElse (frame.Collision AndAlso frame.CollisionElement = SimElement.Die), Color.FromArgb(232, 110, 75), Color.FromArgb(98, 116, 137))
        Dim hazard = Color.FromArgb(228, 106, 82)
        If overview Then
            Dim nearX = frame.Ram.Max(Function(p) p.X), rearX = nearX + 260
            Dim top = frame.Ram.Max(Function(p) p.Y), bottom = frame.Table.Min(Function(p) p.Y)
            Dim openingTop = frame.Ram.Min(Function(p) p.Y), openingBottom = frame.Table.Max(Function(p) p.Y)
            Dim upright As SimPoint() = {New SimPoint(nearX, top), New SimPoint(rearX, top), New SimPoint(rearX, bottom),
                New SimPoint(nearX, bottom), New SimPoint(nearX, openingBottom), New SimPoint(nearX + 90, openingBottom),
                New SimPoint(nearX + 90, openingTop), New SimPoint(nearX, openingTop)}
            For Each endSign In {-1, 1}
                Dim z = bodySpan * endSign * 0.47
                AddSolid(faces, upright, z - 22, z + 22, Color.FromArgb(206, 156, 169, 186))
            Next
        End If
        Dim table = frame.Table, ram = frame.Ram
        If Not overview Then
            Dim high = Math.Max(frame.Part.Max(Function(p) p.Y) + 35, frame.Punch.Max(Function(p) p.Y) + 55)
            Dim low = Math.Min(frame.Part.Min(Function(p) p.Y) - 35, table.Max(Function(p) p.Y) - 60)
            table = ClipAtY(table, low, keepAbove:=True)
            ram = ClipAtY(ram, high, keepAbove:=False)
        End If
        AddSolid(faces, table, -bodySpan / 2, bodySpan / 2, If(frame.Collision AndAlso frame.CollisionElement = SimElement.Table, hazard, body))
        AddSolid(faces, ram, -bodySpan / 2, bodySpan / 2, If(frame.Collision AndAlso frame.CollisionElement = SimElement.Ram, hazard, body))
        Dim drawTool As Action(Of SimPoint(), ToolSpan, Color) =
            Sub(shape, stock, brush)
                Dim pieces = stock?.Pieces
                ' Info puudumisel joonistatakse ligikaudne tööriist, mille pikkus on sama kui paine.
                If pieces Is Nothing OrElse pieces.Length = 0 Then pieces = {If(stock?.Problem IsNot Nothing, stock.StockLength, span)}
                Dim z = -pieces.Sum() / 2
                Dim limit = If(overview, Double.PositiveInfinity, bodySpan / 2)
                For Each length In pieces
                    Dim line = Math.Min(0.35, length * 0.015)
                    AddSolid(faces, shape, Math.Max(-limit, z + line), Math.Min(limit, z + length - line), brush)
                    z += length
                Next
            End Sub
        drawTool(frame.Die, die, dieColor)
        drawTool(frame.DieAdapter, die, Color.FromArgb(150, 166, 184))
        drawTool(frame.Punch, punch, punchColor)
        AddSolid(faces, frame.Part, -span / 2, span / 2, part)
        If frame.CrossWall IsNot Nothing Then
            AddSolid(faces, frame.CrossWall, span / 2 + 0.3, span / 2 + 2, Color.FromArgb(170, part))
        End If
        If frame.BackGauge IsNot Nothing AndAlso frame.FailureKind <> SimFailureKind.GaugeOutOfRange Then
            For Each endSign In {-1, 1}
                Dim pos = span * endSign * 0.31
                AddSolid(faces, frame.BackGauge, pos - 8, pos + 8, Color.FromArgb(211, 157, 67))
            Next
        End If
        If faces.Count = 0 OrElse area.Width < 30 OrElse area.Height < 30 Then Return
        Project(g, area, faces, overview)
    End Sub

    Private Function ClipAtY(shape As SimPoint(), limit As Double, keepAbove As Boolean) As SimPoint()
        Dim clipped As New List(Of SimPoint)
        For i = 0 To shape.Length - 1
            Dim a = shape(i), b = shape((i + 1) Mod shape.Length)
            Dim keepA = If(keepAbove, a.Y >= limit, a.Y <= limit), keepB = If(keepAbove, b.Y >= limit, b.Y <= limit)
            If keepA Then clipped.Add(a)
            If keepA <> keepB Then clipped.Add(New SimPoint(a.X + (b.X - a.X) * (limit - a.Y) / (b.Y - a.Y), limit))
        Next
        Return clipped.ToArray()
    End Function

    Private Sub AddSolid(faces As List(Of Face), path As SimPoint(), z1 As Double, z2 As Double, tint As Color)
        If path Is Nothing OrElse path.Length < 3 OrElse z2 <= z1 Then Return
        Dim points = path.ToList()
        If points(0).X = points.Last().X AndAlso points(0).Y = points.Last().Y Then points.RemoveAt(points.Count - 1)
        If points.Count < 3 Then Return
        Dim near = points.Select(Function(p) New Vec3(p.X, p.Y, z1)).ToArray()
        Dim far = points.Select(Function(p) New Vec3(p.X, p.Y, z2)).ToArray()
        faces.Add(New Face With {.Points = near, .Fill = Shade(tint, 1.03)})
        faces.Add(New Face With {.Points = far, .Fill = Shade(tint, 1.03)})
        For i = 0 To points.Count - 1
            Dim j = (i + 1) Mod points.Count
            Dim dx = points(j).X - points(i).X, dy = points(j).Y - points(i).Y
            Dim length = Math.Sqrt(dx * dx + dy * dy)
            If length < 0.001 Then Continue For
            Dim strength = Math.Abs((dx * 0.9 + dy * 0.42) / length)
            faces.Add(New Face With {.Points = {near(i), far(i), far(j), near(j)}, .Fill = Shade(tint, 0.77 + strength * 0.28)})
        Next
    End Sub

    Private Function Shade(tint As Color, strength As Double) As Color
        Return Color.FromArgb(tint.A, Math.Min(255, CInt(tint.R * strength)), Math.Min(255, CInt(tint.G * strength)), Math.Min(255, CInt(tint.B * strength)))
    End Function

    Private Sub Project(g As Graphics, area As Rectangle, faces As List(Of Face), overview As Boolean)
        Dim yaw = If(overview, 58, 54) * Math.PI / 180
        Dim pitch = If(overview, 13, 17) * Math.PI / 180
        Dim cy = Math.Cos(yaw), sy = Math.Sin(yaw), cp = Math.Cos(pitch), sp = Math.Sin(pitch)
        For Each surface In faces
            surface.Points = surface.Points.Select(Function(p)
                Dim depth = -p.X * sy + p.Z * cy
                Return New Vec3(p.X * cy + p.Z * sy, p.Y * cp - depth * sp, p.Y * sp + depth * cp)
            End Function).ToArray()
            surface.Depth = surface.Points.Average(Function(p) p.Z)
        Next
        Dim all = faces.SelectMany(Function(surface) surface.Points).ToArray()
        Dim minX = all.Min(Function(p) p.X), maxX = all.Max(Function(p) p.X)
        Dim minY = all.Min(Function(p) p.Y), maxY = all.Max(Function(p) p.Y)
        Dim scale = Math.Min(area.Width / Math.Max(1, maxX - minX), area.Height / Math.Max(1, maxY - minY))
        Dim cx = area.Left + area.Width / 2 - (maxX + minX) * scale / 2
        Dim uy = area.Top + area.Height / 2 + (minY + maxY) * scale / 2
        For Each surface In faces.OrderBy(Function(f) f.Depth)
            Dim pts = surface.Points.Select(Function(p) New PointF(CSng(cx + p.X * scale), CSng(uy - p.Y * scale))).ToArray()
            Using brush As New SolidBrush(surface.Fill)
                g.FillPolygon(brush, pts, FillMode.Winding)
            End Using
        Next
    End Sub
End Module
