Imports System.Drawing
Imports System.Drawing.Drawing2D
Imports System.Drawing.Printing
Imports System.IO
Imports System.Windows.Forms
Imports DxfSorter.Laser

' Jooniste printimine ja PDF-iks salvestamine (1.13.12, ABVieweri 2. etapp). Leht nagu ScenePdf: iga joonis omal lehel, suurim
' tavaline mõõtkava, mis mahub, jaluses nimi, mõõt ja mõõtkava. Mitu joonist korraga = partiiprint.
Friend NotInheritable Class ScenePrinter
    Private Const FooterMm As Single = 7

    ''' <summary>Joonistab lehe (g ühik = mm) antud alasse. Tagastab kasutatud mõõtkava teksti.</summary>
    Public Shared Function DrawSheet(g As Graphics, sheet As DxfSorter.PdfSheet, area As RectangleF) As String
        Dim scene = sheet.Scene
        Dim curves = scene.Visible(sheet.Hidden).SelectMany(Function(e) e.Curves).ToList()
        Dim all = curves.ToList()
        If sheet.Difference IsNot Nothing Then all.AddRange(sheet.Difference.OnlySecond)
        ' Mõõdumeistri lisatud mõõdud (siniselt nagu PDF-is).
        Dim strokes = If(sheet.Dimensions Is Nothing, New List(Of DxfSorter.DimensionStrokes),
            sheet.Dimensions.Where(Function(d) d.Chosen).Select(Function(d) DxfSorter.AutoDimensions.Draw(d, sheet.DimensionHeight)).ToList())
        Dim dimensionLines = strokes.SelectMany(Function(s) s.Lines).Select(Function(l) New LaserCurve With {.Kind = LaserCurveKind.Line, .X1 = l.X1, .Y1 = l.Y1, .X2 = l.X2, .Y2 = l.Y2}).ToList()
        all.AddRange(dimensionLines)
        Dim minX = 0.0, minY = 0.0, maxX = 1.0, maxY = 1.0
        If all.Count > 0 Then
            Dim boxes = all.Select(Function(c) c.Bounds()).ToList()
            minX = boxes.Min(Function(b) b.MinX) : maxX = boxes.Max(Function(b) b.MaxX) : minY = boxes.Min(Function(b) b.MinY) : maxY = boxes.Max(Function(b) b.MaxY)
        End If
        Dim width = Math.Max(maxX - minX, 0.000001), height = Math.Max(maxY - minY, 0.000001)
        Dim factor = DxfSorter.ScenePdf.StandardScale(Math.Min(area.Width / width, (area.Height - FooterMm) / height))
        Dim left = area.Left + (area.Width - width * factor) / 2, bottom = area.Bottom - FooterMm - (area.Height - FooterMm - height * factor) / 2
        Dim map = Function(x As Double, y As Double) New PointF(CSng(left + (x - minX) * factor), CSng(bottom - (y - minY) * factor))
        Dim draw = Sub(pen As Pen, curve As LaserCurve)
                       If curve.Kind = LaserCurveKind.Line Then
                           g.DrawLine(pen, map(curve.X1, curve.Y1), map(curve.X2, curve.Y2))
                       Else
                           Dim steps = CInt(Math.Max(6, Math.Min(360, Math.Ceiling(Math.Abs(curve.Sweep()) * Math.Sqrt(Math.Max(curve.Radius * factor, 1)) * 12))))
                           Dim points(steps) As PointF
                           For k = 0 To steps
                               Dim p = curve.PointAt(k / steps)
                               points(k) = map(p.X, p.Y)
                           Next
                           g.DrawLines(pen, points)
                       End If
                   End Sub
        g.SmoothingMode = SmoothingMode.AntiAlias
        If sheet.Difference Is Nothing Then
            Using pen As New Pen(Color.Black, 0.25F)
                For Each curve In curves : draw(pen, curve) : Next
            End Using
        Else
            Using same As New Pen(Color.FromArgb(150, 150, 150), 0.2F), removed As New Pen(Color.FromArgb(215, 25, 25), 0.4F), added As New Pen(Color.FromArgb(0, 140, 50), 0.4F)
                For Each curve In sheet.Difference.Common : draw(same, curve) : Next
                For Each curve In sheet.Difference.OnlyFirst : draw(removed, curve) : Next
                For Each curve In sheet.Difference.OnlySecond : draw(added, curve) : Next
            End Using
        End If
        If strokes.Count > 0 Then
            Using pen As New Pen(Color.FromArgb(0, 51, 191), 0.18F), fill As New SolidBrush(Color.FromArgb(0, 51, 191))
                For Each line In dimensionLines : draw(pen, line) : Next
                For Each arrow In strokes.SelectMany(Function(s) s.Arrows)
                    g.FillPolygon(fill, New PointF() {map(arrow.X1, arrow.Y1), map(arrow.X2, arrow.Y2), map(arrow.X3, arrow.Y3)})
                Next
            End Using
        End If
        For Each note In scene.VisibleTexts(sheet.Hidden).Take(5000)
            Dim size = note.Height * factor
            If size < 0.6 OrElse size > 150 Then Continue For
            Using font As New Font("Arial", CSng(size / 0.72), FontStyle.Regular, GraphicsUnit.Millimeter)
                Dim state = g.Save()
                Dim p = map(note.X, note.Y)
                g.TranslateTransform(p.X, p.Y)
                If Math.Abs(note.Angle) > 0.01 Then g.RotateTransform(CSng(-note.Angle))
                g.DrawString(note.Value, font, Brushes.DimGray, 0, CSng(-size * 1.45), StringFormat.GenericTypographic)
                g.Restore(state)
            End Using
        Next
        Dim label = DxfSorter.ScenePdf.ScaleLabel(factor)
        Dim footer = $"{sheet.Title} · mõõt {DxfSorter.DrawingScene.Number(width)} × {DxfSorter.DrawingScene.Number(height)} {scene.Units} · mõõtkava {label}"
        If sheet.Difference IsNot Nothing Then footer &= " · " & sheet.Difference.Describe(scene.Units)
        Using font As New Font("Arial", 2.8F, FontStyle.Regular, GraphicsUnit.Millimeter), format As New StringFormat(StringFormatFlags.NoWrap) With {.Trimming = StringTrimming.EllipsisCharacter}
            g.DrawString(footer, font, Brushes.Black, New RectangleF(area.Left, area.Bottom - 4.5F, area.Width, 4.5F), format)
        End Using
        Return label
    End Function

    ''' <summary>Prindib joonised (iga joonis omal lehel, suund joonise kuju järgi). False, kui kasutaja loobus.</summary>
    Public Shared Function Print(owner As IWin32Window, sheets As IList(Of DxfSorter.PdfSheet), jobName As String) As Boolean
        If sheets Is Nothing OrElse sheets.Count = 0 Then Return False
        Using document As New PrintDocument With {.DocumentName = jobName}, dialog As New PrintDialog With {.Document = document, .UseEXDialog = True, .AllowSomePages = False}
            If dialog.ShowDialog(owner) <> DialogResult.OK Then Return False
            Dim index = 0
            Dim landscape = Function(sheet As DxfSorter.PdfSheet) As Boolean
                                Dim total = sheet.Scene.Summary(sheet.Hidden, contours:=False)
                                Return total.Width >= total.Height
                            End Function
            AddHandler document.QueryPageSettings, Sub(sender, e)
                                                       e.PageSettings.Landscape = landscape(sheets(index))
                                                       e.PageSettings.Margins = New Margins(39, 39, 39, 39)
                                                   End Sub
            AddHandler document.PrintPage, Sub(sender, e)
                                               Dim g = e.Graphics
                                               g.PageUnit = GraphicsUnit.Millimeter
                                               Const Unit As Single = 0.254F
                                               Dim shiftX = If(document.PrintController.IsPreview, 0, e.PageSettings.HardMarginX), shiftY = If(document.PrintController.IsPreview, 0, e.PageSettings.HardMarginY)
                                               Dim area As New RectangleF((e.MarginBounds.Left - shiftX) * Unit, (e.MarginBounds.Top - shiftY) * Unit, e.MarginBounds.Width * Unit, e.MarginBounds.Height * Unit)
                                               DrawSheet(g, sheets(index), area)
                                               index += 1
                                               e.HasMorePages = index < sheets.Count
                                           End Sub
            document.Print()
            Return True
        End Using
    End Function

    ''' <summary>Küsib failinime ja salvestab joonised üheks PDF-iks. Tagastab faili tee või Nothing.</summary>
    Public Shared Function SavePdf(owner As IWin32Window, sheets As IList(Of DxfSorter.PdfSheet), suggestedName As String, folder As String) As String
        If sheets Is Nothing OrElse sheets.Count = 0 Then Return Nothing
        Using dialog As New SaveFileDialog With {.Filter = UiMessage.DialogFilter("PDF A4 (*.pdf)|*.pdf|PDF A3 (*.pdf)|*.pdf"), .FileName = suggestedName, .OverwritePrompt = True, .Title = UiMessage.DialogTitle("Salvesta PDF")}
            If Not String.IsNullOrEmpty(folder) AndAlso Directory.Exists(folder) Then dialog.InitialDirectory = folder
            If dialog.ShowDialog(owner) <> DialogResult.OK Then Return Nothing
            File.WriteAllBytes(dialog.FileName, DxfSorter.ScenePdf.Write(sheets, If(dialog.FilterIndex = 2, "A3", "A4")))
            Return dialog.FileName
        End Using
    End Function
End Class
