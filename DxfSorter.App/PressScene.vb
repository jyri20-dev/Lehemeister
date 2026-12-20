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
    ' Pildil teksti ei ole (puhas vaade); takistus on punane ja kokkupuutepunkt punase rõngaga.
    ' supersample: 2 = silutud (tavaline), 1 = kiire (lohistamise ajal).
    Public Sub Draw(g As Graphics, area As Rectangle, model As PressSceneModel, camera As SceneCamera, overview As Boolean, Optional supersample As Integer = 2,
                    Optional fitModel As PressSceneModel = Nothing)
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
End Module
