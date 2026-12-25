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
    ' Pildil on ees operaatori põrand (sellel nool pingi poole ja noole taga silt) ja taga sein; takistus on punane ja kokkupuutepunkt punase rõngaga.
    ' supersample: 2 = silutud (tavaline), 1 = kiire (lohistamise ajal).
    Public Sub Draw(g As Graphics, area As Rectangle, model As PressSceneModel, camera As SceneCamera, overview As Boolean, Optional supersample As Integer = 2,
                    Optional fitModel As PressSceneModel = Nothing, Optional labelFont As Font = Nothing, Optional options As SceneOptions = Nothing)
        If model Is Nothing OrElse model.Faces.Count = 0 OrElse area.Width < 30 OrElse area.Height < 30 Then Return
        Dim fitYaw = If(overview, SceneCamera.OverviewYaw, SceneCamera.WorkYaw), fitPitch = If(overview, SceneCamera.OverviewPitch, SceneCamera.WorkPitch)
        Dim image = PressSceneRaster.Render(model, area.Width, area.Height, camera.Yaw, camera.Pitch, camera.Zoom, camera.PanX, camera.PanY,
                                            overview, fitYaw, fitPitch, supersample, fitModel:=fitModel, options:=options)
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
        If image.ShowOperator Then DrawOperator(g, area, New PointF(CSng(area.Left + image.OperatorX), CSng(area.Top + image.OperatorY)),
                     New PointF(CSng(area.Left + image.ArrowX), CSng(area.Top + image.ArrowY)), labelFont)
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

    Private ReadOnly OperatorColor As Color = Color.FromArgb(0, 94, 106)

    ' 1.13.99 (kasutaja 22.12.2026): ainult eesmisel plaadil nool pingi poole ja noole taga "Operaator". Taga teksti ei ole.
    Public Sub DrawOperator(g As Graphics, area As Rectangle, tail As PointF, tip As PointF, labelFont As Font)
        If area.Width < 120 OrElse area.Height < 60 Then Return
        Dim basis = If(labelFont, SystemFonts.MessageBoxFont)
        Using font As New Font(basis.FontFamily, basis.Size, FontStyle.Bold)
            Dim shown = DxfSorter.UiText.Translate("Operaator")
            Dim size = g.MeasureString(shown, font)
            Dim width = size.Width + 14, height = size.Height + 6
            ' Suund pildil. Kui nool jääks lühikeseks (kaugvaade), nihkub silt tahapoole, et nool oleks alati näha.
            Dim dx = tip.X - tail.X, dy = tip.Y - tail.Y
            Dim length = CSng(Math.Sqrt(dx * dx + dy * dy))
            Dim ux = If(length > 0.5F, dx / length, 0.0F), uy = If(length > 0.5F, dy / length, -1.0F)
            Dim edge = Math.Min((width / 2) / Math.Max(Math.Abs(ux), 0.001F), (height / 2) / Math.Max(Math.Abs(uy), 0.001F)) + 3
            Dim centre = If(length - edge >= 38, tail, New PointF(tip.X - ux * (edge + 38), tip.Y - uy * (edge + 38)))
            Dim left = Math.Max(area.Left + 3, Math.Min(centre.X - width / 2, area.Right - width - 3))
            Dim top = Math.Max(area.Top + 3, Math.Min(centre.Y - height / 2, area.Bottom - height - 3))
            Dim box As New RectangleF(left, top, width, height)
            Dim smoothing = g.SmoothingMode
            g.SmoothingMode = SmoothingMode.AntiAlias
            ' Nool algab sildi servast, et see sildi alla ei jääks.
            centre = New PointF(box.X + box.Width / 2, box.Y + box.Height / 2)
            dx = tip.X - centre.X : dy = tip.Y - centre.Y
            length = CSng(Math.Sqrt(dx * dx + dy * dy))
            If length > 1 Then
                ux = dx / length : uy = dy / length
                edge = Math.Min((width / 2) / Math.Max(Math.Abs(ux), 0.001F), (height / 2) / Math.Max(Math.Abs(uy), 0.001F)) + 3
                If length - edge >= 16 Then
                    Dim start As New PointF(centre.X + ux * edge, centre.Y + uy * edge)
                    Dim neck As New PointF(tip.X - ux * 13, tip.Y - uy * 13)
                    Dim head = New PointF() {tip, New PointF(neck.X - uy * 7, neck.Y + ux * 7), New PointF(neck.X + uy * 7, neck.Y - ux * 7)}
                    Using halo As New Pen(Color.FromArgb(225, 255, 255, 255), 7.0F), line As New Pen(OperatorColor, 3.5F), ink As New SolidBrush(OperatorColor)
                        g.DrawLine(halo, start, neck)
                        g.DrawPolygon(halo, head)
                        g.DrawLine(line, start, neck)
                        g.FillPolygon(ink, head)
                    End Using
                End If
            End If
            Using fill As New SolidBrush(OperatorColor), format As New StringFormat With {.Alignment = StringAlignment.Center, .LineAlignment = StringAlignment.Center}
                g.FillRectangle(fill, box)
                g.DrawString(shown, font, Brushes.White, box, format)
            End Using
            g.SmoothingMode = smoothing
        End Using
    End Sub
End Module
