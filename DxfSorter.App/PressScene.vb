Imports System.Drawing
Imports System.Drawing.Drawing2D
Imports DxfSorter.Bending

' Pööratav 3D-vaade simulatsioonikaadrist. Geomeetria (pink, tööriistad, detail, karbi seinad, kokkupuutepunkt) tuleb
' DxfSorter.Core/Bending/PressScene3D-st; siin on kaamera, valgustus, värvid ja sildid. Joonistus: kaugemad tahud enne (maalija algoritm).
Friend Class SceneCamera
    Public Const WorkYaw As Double = 54
    Public Const WorkPitch As Double = 17
    Public Const OverviewYaw As Double = 58
    Public Const OverviewPitch As Double = 13
    Public Yaw As Double = WorkYaw
    Public Pitch As Double = WorkPitch
    Public Zoom As Double = 1
    Public PanX As Double
    Public PanY As Double
    ' False = algvaade (vaatenurk järgib vaate tüüpi); True = kasutaja on pööranud.
    Public Moved As Boolean

    Public Sub Reset(overview As Boolean)
        Yaw = If(overview, OverviewYaw, WorkYaw)
        Pitch = If(overview, OverviewPitch, WorkPitch)
        Zoom = 1 : PanX = 0 : PanY = 0
        Moved = False
    End Sub
End Class

Friend Module PressScene
    Private Structure ViewPoint
        Public X As Double
        Public Y As Double
        Public Z As Double
    End Structure

    Private Function Rotate(p As Vec3, centre As Vec3, yaw As Double, pitch As Double) As ViewPoint
        Dim cy = Math.Cos(yaw * Math.PI / 180), sy = Math.Sin(yaw * Math.PI / 180)
        Dim cp = Math.Cos(pitch * Math.PI / 180), sp = Math.Sin(pitch * Math.PI / 180)
        Dim x = p.X - centre.X, y = p.Y - centre.Y, z = p.Z - centre.Z
        Dim depth = -x * sy + z * cy
        Return New ViewPoint With {.X = x * cy + z * sy, .Y = y * cp - depth * sp, .Z = y * sp + depth * cp}
    End Function

    Private Function KindColor(kind As SceneKind) As Color
        Select Case kind
            Case SceneKind.Frame : Return Color.FromArgb(156, 169, 186)
            Case SceneKind.Table, SceneKind.Ram : Return Color.FromArgb(172, 183, 197)
            Case SceneKind.DieAdapter : Return Color.FromArgb(150, 166, 184)
            Case SceneKind.Die : Return Color.FromArgb(98, 116, 137)
            Case SceneKind.Punch : Return Color.FromArgb(207, 135, 85)
            Case SceneKind.Part : Return Color.FromArgb(38, 113, 169)
            Case SceneKind.CrossWall : Return Color.FromArgb(70, 140, 190)
            Case SceneKind.BackGauge : Return Color.FromArgb(211, 157, 67)
            Case Else : Return Color.FromArgb(230, 30, 30)
        End Select
    End Function

    Public Sub Draw(g As Graphics, area As Rectangle, model As PressSceneModel, camera As SceneCamera, overview As Boolean, textFont As Font)
        If model Is Nothing OrElse model.Faces.Count = 0 OrElse area.Width < 30 OrElse area.Height < 30 Then Return
        Dim centre As Vec3
        model.Bounds(centre)
        ' Mõõtkava algvaate järgi: pööramine ei muuda suurust hüplikult.
        Dim baseYaw = If(overview, SceneCamera.OverviewYaw, SceneCamera.WorkYaw), basePitch = If(overview, SceneCamera.OverviewPitch, SceneCamera.WorkPitch)
        Dim minX = Double.MaxValue, maxX = Double.MinValue, minY = Double.MaxValue, maxY = Double.MinValue
        For Each face In model.Faces
            For Each p In face.Points
                Dim v = Rotate(p, centre, baseYaw, basePitch)
                minX = Math.Min(minX, v.X) : maxX = Math.Max(maxX, v.X) : minY = Math.Min(minY, v.Y) : maxY = Math.Max(maxY, v.Y)
            Next
        Next
        Dim scale = Math.Min(area.Width / Math.Max(1, maxX - minX), area.Height / Math.Max(1, maxY - minY)) * camera.Zoom
        Dim offsetX = (minX + maxX) / 2, offsetY = (minY + maxY) / 2
        Dim screenX = Function(v As ViewPoint) CSng(area.Left + area.Width / 2 + (v.X - offsetX) * scale + camera.PanX)
        Dim screenY = Function(v As ViewPoint) CSng(area.Top + area.Height / 2 - (v.Y - offsetY) * scale + camera.PanY)
        ' Valgus kaamera poolt, veidi ülevalt: tahu heledus sõltub selle suunast vaataja suhtes.
        Dim lightLength = Math.Sqrt(0.3 * 0.3 + 0.5 * 0.5 + 1)
        Dim lx = 0.3 / lightLength, ly = 0.5 / lightLength, lz = 1 / lightLength
        Dim drawn As New List(Of (Depth As Double, Points As PointF(), Fill As Color))
        For Each face In model.Faces
            Dim view = face.Points.Select(Function(p) Rotate(p, centre, camera.Yaw, camera.Pitch)).ToArray()
            Dim ux = view(1).X - view(0).X, uy = view(1).Y - view(0).Y, uz = view(1).Z - view(0).Z
            Dim vx = view(2).X - view(0).X, vy = view(2).Y - view(0).Y, vz = view(2).Z - view(0).Z
            Dim nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx
            Dim normal = Math.Sqrt(nx * nx + ny * ny + nz * nz)
            Dim light = If(normal < 0.000000001, 0.8, Math.Abs(nx * lx + ny * ly + nz * lz) / normal)
            Dim tint = If(face.Hazard, Color.FromArgb(228, 70, 52), KindColor(face.Kind))
            Dim alpha = If(face.Kind = SceneKind.Ram OrElse face.Kind = SceneKind.Table OrElse face.Kind = SceneKind.Frame, If(overview, 215, 140), 255)
            Dim strength = 0.55 + 0.45 * light
            Dim fill = Color.FromArgb(alpha, Math.Min(255, CInt(tint.R * strength)), Math.Min(255, CInt(tint.G * strength)), Math.Min(255, CInt(tint.B * strength)))
            drawn.Add((view.Average(Function(v) v.Z), view.Select(Function(v) New PointF(screenX(v), screenY(v))).ToArray(), fill))
        Next
        Using edge As New Pen(Color.FromArgb(70, 50, 60, 75), 0.6F)
            For Each item In drawn.OrderBy(Function(d) d.Depth)
                Using brush As New SolidBrush(item.Fill)
                    g.FillPolygon(brush, item.Points, FillMode.Winding)
                End Using
                g.DrawPolygon(edge, item.Points)
            Next
        End Using
        ' Sildid: tavavaates kõik, pingi ülevaates ainult takistus. Kattuvad sildid nihutatakse allapoole.
        Dim placed As New List(Of RectangleF)
        Using back As New SolidBrush(Color.FromArgb(225, 255, 255, 255)), normalInk As New SolidBrush(Color.FromArgb(38, 52, 76)),
              hazardInk As New SolidBrush(Color.FromArgb(160, 30, 20)), leader As New Pen(Color.FromArgb(150, 60, 70, 90), 1.0F)
            For Each caption In model.Labels.Where(Function(item) Not overview OrElse item.Hazard).OrderByDescending(Function(item) item.Hazard)
                Dim v = Rotate(caption.Position, centre, camera.Yaw, camera.Pitch)
                Dim anchor As New PointF(screenX(v), screenY(v))
                Dim size = g.MeasureString(caption.Text, textFont)
                Dim box As New RectangleF(anchor.X + 8, anchor.Y - size.Height / 2, size.Width + 6, size.Height + 2)
                Dim guard = 0
                While placed.Any(Function(other) other.IntersectsWith(box)) AndAlso guard < 30
                    box.Y += size.Height + 3
                    guard += 1
                End While
                placed.Add(box)
                g.DrawLine(leader, anchor, New PointF(box.X, box.Y + box.Height / 2))
                g.FillEllipse(If(caption.Hazard, hazardInk, normalInk), anchor.X - 2.5F, anchor.Y - 2.5F, 5, 5)
                g.FillRectangle(back, box)
                g.DrawString(caption.Text, textFont, If(caption.Hazard, hazardInk, normalInk), box.X + 3, box.Y + 1)
            Next
        End Using
        If model.Contact.HasValue Then
            Dim v = Rotate(model.Contact.Value, centre, camera.Yaw, camera.Pitch)
            Dim x = screenX(v), y = screenY(v)
            Using ring As New Pen(Color.FromArgb(230, 10, 10), 3.0F), bold As New Font(textFont, FontStyle.Bold), ink As New SolidBrush(Color.FromArgb(200, 10, 10)),
                  back As New SolidBrush(Color.FromArgb(230, 255, 255, 255))
                g.DrawEllipse(ring, x - 14, y - 14, 28, 28)
                g.DrawLine(ring, x - 21, y, x + 21, y)
                g.DrawLine(ring, x, y - 21, x, y + 21)
                Dim size = g.MeasureString(model.ContactText, bold)
                g.FillRectangle(back, x + 18, y + 14, size.Width + 4, size.Height)
                g.DrawString(model.ContactText, bold, ink, x + 20, y + 14)
            End Using
        End If
    End Sub
End Module
