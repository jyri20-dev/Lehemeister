Imports System.Collections.Generic
Imports System.Drawing
Imports System.Drawing.Drawing2D
Imports System.Drawing.Text
Imports System.IO
Imports System.Linq
Imports DxfSorter.Import

''' <summary>
''' 1.20.0 (kasutaja 23.12.2026: vestluses avatud PDF-ist ei saanud midagi lugeda): PDF-i lehekülg pildina nii, nagu PDF-is on,
''' pildina tehtud vaated, jooned oma värvi ja jämedusega (peenike joon vähemalt 1,25 pikslit) ja tekst oma kohal. Enne näidati
''' lehte joonisevaatena (PDF → DXF), kus pildid puudusid ja jooned olid kihi värvi.
''' </summary>
Friend NotInheritable Class PdfPagePicture
    Private Sub New()
    End Sub

    Private Const ThinnestLine As Single = 1.25F

    ''' <summary>Lehekülg mahutatuna antud suurusse. Nothing, kui lehel ei ole midagi näidata.</summary>
    Friend Shared Function Render(path As String, pageNumber As Integer, fit As Size) As Bitmap
        Dim view = PdfPageView.Read(path, pageNumber)
        If view.IsEmpty Then Return Nothing
        Dim scale = Math.Min(fit.Width / view.Width, fit.Height / view.Height)
        scale = Math.Max(0.2, Math.Min(scale, 8))
        Dim result As New Bitmap(Math.Max(1, CInt(Math.Ceiling(view.Width * scale))), Math.Max(1, CInt(Math.Ceiling(view.Height * scale))),
                                 Imaging.PixelFormat.Format32bppArgb)
        Try
            Using g = Graphics.FromImage(result)
                g.Clear(Color.White)
                g.SmoothingMode = SmoothingMode.AntiAlias
                g.InterpolationMode = InterpolationMode.HighQualityBicubic
                g.PixelOffsetMode = PixelOffsetMode.HighQuality
                g.TextRenderingHint = TextRenderingHint.AntiAlias
                PaintPictures(g, view, scale)
                PaintShapes(g, view, scale)
                PaintTexts(g, view, scale)
            End Using
            Return result
        Catch
            result.Dispose()
            Throw
        End Try
    End Function

    Private Shared Sub PaintPictures(g As Graphics, view As PdfPageView, scale As Double)
        For Each item In view.Pictures
            Try
                Using stream As New MemoryStream(item.Data), picture = Image.FromStream(stream)
                    g.DrawImage(picture, New RectangleF(CSng(item.Left * scale), CSng((view.Height - item.Bottom - item.Height) * scale),
                                                        CSng(item.Width * scale), CSng(item.Height * scale)))
                End Using
            Catch ex As Exception When TypeOf ex Is ArgumentException OrElse TypeOf ex Is OutOfMemoryException OrElse
                                       TypeOf ex Is Runtime.InteropServices.ExternalException
                ' GDI+ ei tunne seda pilti: jääb vahele, ülejäänud leht on ikka näha.
            End Try
        Next
    End Sub

    Private Shared Sub PaintShapes(g As Graphics, view As PdfPageView, scale As Double)
        For Each shape In view.Shapes
            Using outline As New GraphicsPath(If(shape.EvenOdd, FillMode.Alternate, FillMode.Winding))
                For i = 0 To shape.Figures.Count - 1
                    Dim points = shape.Figures(i).Select(Function(p) New PointF(CSng(p.X * scale), CSng((view.Height - p.Y) * scale))).ToArray()
                    If points.Length < 2 Then Continue For
                    outline.StartFigure()
                    outline.AddLines(points)
                    If shape.Closed(i) Then outline.CloseFigure()
                Next
                If outline.PointCount < 2 Then Continue For
                Try
                    If shape.Filled Then
                        Using brush As New SolidBrush(Color.FromArgb(shape.FillRed, shape.FillGreen, shape.FillBlue))
                            g.FillPath(brush, outline)
                        End Using
                    End If
                    If shape.Stroked Then
                        Dim width = Math.Max(ThinnestLine, CSng(shape.Width * scale))
                        Using pen As New Pen(Color.FromArgb(shape.StrokeRed, shape.StrokeGreen, shape.StrokeBlue), width) With {
                            .StartCap = LineCap.Round, .EndCap = LineCap.Round, .LineJoin = LineJoin.Round}
                            If shape.Dashes IsNot Nothing Then
                                pen.StartCap = LineCap.Flat
                                pen.EndCap = LineCap.Flat
                                pen.DashPattern = shape.Dashes.Select(Function(d) Math.Max(0.5F, CSng(d * scale) / width)).ToArray()
                            End If
                            g.DrawPath(pen, outline)
                        End Using
                    End If
                Catch ex As Exception When TypeOf ex Is ArgumentException OrElse TypeOf ex Is OverflowException OrElse TypeOf ex Is OutOfMemoryException
                    ' Vigane tee (nt lõpmatu koordinaat) jääb vahele.
                End Try
            End Using
        Next
    End Sub

    Private Shared Sub PaintTexts(g As Graphics, view As PdfPageView, scale As Double)
        Dim fonts As New Dictionary(Of Integer, Font)
        Try
            Using format = DirectCast(StringFormat.GenericTypographic.Clone(), StringFormat)
                format.FormatFlags = format.FormatFlags Or StringFormatFlags.MeasureTrailingSpaces Or StringFormatFlags.NoWrap
                For Each textRun In view.Texts
                    Dim em = CSng(textRun.Size * scale)
                    If em < 1.5F OrElse em > 2000 Then Continue For
                    Dim key = CInt(Math.Round(em * 2))
                    Dim font As Font = Nothing
                    If Not fonts.TryGetValue(key, font) Then
                        font = New Font("Arial", key / 2.0F, FontStyle.Regular, GraphicsUnit.Pixel)
                        fonts(key) = font
                    End If
                    Dim dx = textRun.EndX - textRun.X, dy = textRun.EndY - textRun.Y
                    Dim length = CSng(Math.Sqrt(dx * dx + dy * dy) * scale)
                    Dim measured = g.MeasureString(textRun.Text, font, PointF.Empty, format).Width
                    Dim family = font.FontFamily
                    Dim ascent = font.Size * family.GetCellAscent(FontStyle.Regular) / family.GetEmHeight(FontStyle.Regular)
                    Dim state = g.Save()
                    Try
                        g.TranslateTransform(CSng(textRun.X * scale), CSng((view.Height - textRun.Y) * scale))
                        If length > 0.5F Then g.RotateTransform(CSng(-Math.Atan2(dy, dx) * 180 / Math.PI))
                        ' Kirja laius PDF-i järgi (meie kiri ei ole sama font): sõna ei sõida naabri peale.
                        If measured > 0.5F AndAlso length > 0.5F Then g.ScaleTransform(Math.Max(0.55F, Math.Min(1.7F, length / measured)), 1)
                        Using brush As New SolidBrush(Color.FromArgb(textRun.Red, textRun.Green, textRun.Blue))
                            g.DrawString(textRun.Text, font, brush, 0, -ascent, format)
                        End Using
                    Finally
                        g.Restore(state)
                    End Try
                Next
            End Using
        Finally
            For Each font In fonts.Values
                font.Dispose()
            Next
        End Try
    End Sub
End Class
