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
    ' Pildil on ees operaatori põrand ja taga sein, nende all sildid (1.13.98); takistus on punane ja kokkupuutepunkt punase rõngaga.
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

    ' Sildid põranda (ees) ja seina (taga) all. Ankur = koht, mille alla silt kirjutatakse.
    Public Sub DrawSides(g As Graphics, area As Rectangle, front As PointF, rear As PointF, labelFont As Font)
        If area.Width < 120 OrElse area.Height < 60 Then Return
        Dim basis = If(labelFont, SystemFonts.MessageBoxFont)
        Using font As New Font(basis.FontFamily, basis.Size, FontStyle.Bold)
            Dim first = DrawTag(g, area, front, "EES · operaator", font, FrontColor, RectangleF.Empty)
            DrawTag(g, area, rear, "TAGA · tagapiire", font, RearColor, first)
        End Using
    End Sub

    Private Function DrawTag(g As Graphics, area As Rectangle, anchor As PointF, text As String, font As Font, color As Color, avoid As RectangleF) As RectangleF
        Dim shown = DxfSorter.UiText.Translate(text)
        Dim size = g.MeasureString(shown, font)
        Dim width = size.Width + 14, height = size.Height + 6
        Dim left = Math.Max(area.Left + 3, Math.Min(anchor.X - width / 2, area.Right - width - 3))
        Dim top = Math.Max(area.Top + 3, Math.Min(anchor.Y + 6, area.Bottom - height - 3))
        Dim box As New RectangleF(left, top, width, height)
        If Not avoid.IsEmpty AndAlso box.IntersectsWith(avoid) Then box.Y = If(avoid.Top - height - 4 >= area.Top, avoid.Top - height - 4, avoid.Bottom + 4)
        Dim smoothing = g.SmoothingMode
        g.SmoothingMode = SmoothingMode.AntiAlias
        Using fill As New SolidBrush(color), format As New StringFormat With {.Alignment = StringAlignment.Center, .LineAlignment = StringAlignment.Center}
            g.FillRectangle(fill, box)
            g.DrawString(shown, font, Brushes.White, box, format)
        End Using
        g.SmoothingMode = smoothing
        Return box
    End Function
End Module
