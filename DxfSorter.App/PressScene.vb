Imports System.Drawing
Imports System.Drawing.Drawing2D
Imports DxfSorter.Bending

' Pööratav 3D-vaade simulatsioonikaadrist. Geomeetria (pink, tööriistad, detail, karbi seinad, kokkupuutepunkt) tuleb
' DxfSorter.Core/Bending/PressScene3D-st, pilt PressSceneRaster-ist; siin on kaamera ja pildi kandmine ekraanile.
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
    ' Joonistus sügavuspuhvriga (DxfSorter.Core/Bending/PressSceneRaster, 14.12.2026): tahud ei paista läbi, servad ainult murdekohtadel.
    ' Pildil on ainult pingi esi- ja tagakülje märk (1.13.94); takistus on punane ja kokkupuutepunkt punase rõngaga.
    ' supersample: 2 = silutud (tavaline), 1 = kiire (lohistamise ajal).
    Public Sub Draw(g As Graphics, area As Rectangle, model As PressSceneModel, camera As SceneCamera, overview As Boolean, Optional supersample As Integer = 2,
                    Optional fitModel As PressSceneModel = Nothing, Optional labelFont As Font = Nothing)
        If model Is Nothing OrElse model.Faces.Count = 0 OrElse area.Width < 30 OrElse area.Height < 30 Then Return
        Dim fitYaw = If(overview, SceneCamera.OverviewYaw, SceneCamera.WorkYaw), fitPitch = If(overview, SceneCamera.OverviewPitch, SceneCamera.WorkPitch)
        Dim image = PressSceneRaster.Render(model, area.Width, area.Height, camera.Yaw, camera.Pitch, camera.Zoom, camera.PanX, camera.PanY,
                                            overview, fitYaw, fitPitch, supersample, fitModel:=fitModel)
        If image Is Nothing Then Return
        Using bitmap As New Bitmap(image.Width, image.Height, Imaging.PixelFormat.Format32bppArgb)
            Dim data = bitmap.LockBits(New Rectangle(0, 0, image.Width, image.Height), Imaging.ImageLockMode.WriteOnly, Imaging.PixelFormat.Format32bppArgb)
            Try
                For row = 0 To image.Height - 1
                    System.Runtime.InteropServices.Marshal.Copy(image.Pixels, row * image.Width, data.Scan0 + row * data.Stride, image.Width)
                Next
            Finally
                bitmap.UnlockBits(data)
            End Try
            g.DrawImageUnscaled(bitmap, area.Left, area.Top)
        End Using
        DrawSides(g, area, New PointF(CSng(area.Left + image.FrontX), CSng(area.Top + image.FrontY)),
                  New PointF(CSng(area.Left + image.RearX), CSng(area.Top + image.RearY)), labelFont)
        If image.ContactX.HasValue AndAlso image.ContactY.HasValue Then
            Dim x = CSng(area.Left + image.ContactX.Value), y = CSng(area.Top + image.ContactY.Value)
            Dim smoothing = g.SmoothingMode
            g.SmoothingMode = SmoothingMode.AntiAlias
            Using halo As New Pen(Color.FromArgb(200, 255, 255, 255), 6.0F), ring As New Pen(Color.FromArgb(225, 20, 20), 3.0F)
                g.DrawEllipse(halo, x - 13, y - 13, 26, 26)
                g.DrawEllipse(ring, x - 13, y - 13, 26, 26)
                g.FillEllipse(Brushes.White, x - 4, y - 4, 8, 8)
                Using dot As New SolidBrush(Color.FromArgb(225, 20, 20))
                    g.FillEllipse(dot, x - 3, y - 3, 6, 6)
                End Using
            End Using
            g.SmoothingMode = smoothing
        End If
    End Sub

    Private ReadOnly FrontColor As Color = Color.FromArgb(0, 94, 106)
    Private ReadOnly RearColor As Color = Color.FromArgb(157, 88, 14)

    ' Joonisel on ainult asukohamärgid. Selgitused on fikseeritud ribal vaatest väljas.
    Public Sub DrawSides(g As Graphics, area As Rectangle, front As PointF, rear As PointF, labelFont As Font)
        Const radius As Integer = 12
        If area.Width <= 2 * radius + 6 OrElse area.Height <= 2 * radius + 6 Then Return
        Dim floor = area.Bottom - radius - 3, ceiling = area.Top + radius + 3
        Dim x1 = Math.Clamp(front.X, area.Left + radius + 3, area.Right - radius - 3)
        Dim x2 = Math.Clamp(rear.X, area.Left + radius + 3, area.Right - radius - 3)
        Dim y1 = Math.Clamp(front.Y, ceiling, floor), y2 = Math.Clamp(rear.Y, ceiling, floor)
        If Math.Abs(x1 - x2) < 27 AndAlso Math.Abs(y1 - y2) < 27 Then
            y2 = If(y1 - 27 >= ceiling, y1 - 27, Math.Min(floor, y1 + 27))
        End If
        Dim basis = If(labelFont, SystemFonts.MessageBoxFont)
        Using font As New Font(basis.FontFamily, basis.Size, FontStyle.Bold)
            DrawMarker(g, x1, y1, radius, "E", font, FrontColor)
            DrawMarker(g, x2, y2, radius, "T", font, RearColor)
        End Using
    End Sub

    Public Sub DrawOrientationLegend(g As Graphics, area As Rectangle, font As Font)
        If area.Height < 24 OrElse area.Width < 120 Then Return
        Using bg As New SolidBrush(Color.FromArgb(251, 253, 254)), divider As New Pen(Color.FromArgb(207, 220, 226))
            g.FillRectangle(bg, area)
            g.DrawLine(divider, area.Left, area.Top, area.Right, area.Top)
        End Using
        Dim centerY = area.Top + area.Height / 2.0F
        Dim half = area.Width \ 2
        DrawMarker(g, area.Left + 19, centerY, 10, "E", font, FrontColor)
        DrawMarker(g, area.Left + half + 15, centerY, 10, "T", font, RearColor)
        Dim flags = System.Windows.Forms.TextFormatFlags.VerticalCenter Or System.Windows.Forms.TextFormatFlags.NoPrefix Or
            System.Windows.Forms.TextFormatFlags.EndEllipsis Or System.Windows.Forms.TextFormatFlags.SingleLine
        Dim textWidth = Math.Max(1, half - 50)
        System.Windows.Forms.TextRenderer.DrawText(g, DxfSorter.UiText.Translate("EES · operaator"), font,
            New Rectangle(area.Left + 33, area.Top, textWidth, area.Height), FrontColor, flags)
        System.Windows.Forms.TextRenderer.DrawText(g, DxfSorter.UiText.Translate("TAGA · tagapiire"), font,
            New Rectangle(area.Left + half + 28, area.Top, textWidth, area.Height), RearColor, flags)
    End Sub

    Private Sub DrawMarker(g As Graphics, x As Single, y As Single, radius As Integer, text As String, font As Font, color As Color)
        Dim box As New RectangleF(x - radius, y - radius, radius * 2, radius * 2)
        Dim smoothing = g.SmoothingMode
        g.SmoothingMode = SmoothingMode.AntiAlias
        Using fill As New SolidBrush(color), border As New Pen(Color.White, 1.4F),
              format As New StringFormat With {.Alignment = StringAlignment.Center, .LineAlignment = StringAlignment.Center}
            g.FillEllipse(fill, box)
            g.DrawEllipse(border, box)
            g.DrawString(text, font, Brushes.White, box, format)
        End Using
        g.SmoothingMode = smoothing
    End Sub
End Module
