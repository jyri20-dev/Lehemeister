Imports System.Collections.Generic
Imports System.IO
Imports System.Linq
Imports DxfSorter.Drafting
Imports DxfSorter.Laser
Imports UglyToad.PdfPig
Imports UglyToad.PdfPig.Core

' 1.40.0 (Jüri 25.12.2026: PDF-joonis Joonestusse, seal muuta ja automaatselt puhastada): PDF-i leht muudetavaks jooniseks.
' Siin loetakse ainult jooned, tekstid ja paindemärked; mis on kontuur ja mis vormistus, otsustab DxfSorter.Drafting.SheetSort.
Public Module PdfSheetReader
    Private Const MaxItems As Integer = 80000

    ''' <summary>Koordinaatide sammud punktides, mida trükidraiverid kasutavad (1/10 punkti, 300, 600, 1200 dpi jne).</summary>
    Private ReadOnly Grains As Double() = {1, 0.5, 0.36, 0.24, 0.18, 0.12, 0.1, 0.06, 0.05, 0.03, 0.02, 0.015, 0.01}

    ''' <summary>Leht, millega alustada: see, kus on lahtilaotus paindemärketega, muidu esimene.</summary>
    Public Function BestPage(path As String) As Integer
        Try
            If PdfImporter.PageCount(path) < 2 Then Return 1
            Return Math.Max(1, PdfBendMarks.Read(path).PageNumber)
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Return 1
        End Try
    End Function

    ''' <summary>Loeb lehe, eristab vormistuse ja leiab vaated ning mõõtkava. Skannitud lehel on PictureOnly = True ja jooni ei ole.</summary>
    Public Function Read(path As String, pageNumber As Integer) As SheetScan
        Dim scan As New SheetScan With {.Page = pageNumber}
        Dim marks As PdfBendMarks = Nothing
        Using document = PdfDocument.Open(path)
            scan.PageCount = document.NumberOfPages
            If pageNumber < 1 OrElse pageNumber > document.NumberOfPages Then Throw New ArgumentException($"PDF-is on {document.NumberOfPages} lehte, küsiti lehte {pageNumber}.")
            Dim page = document.GetPage(pageNumber)
            scan.Width = page.Width * PdfImporter.PointsToMm
            scan.Height = page.Height * PdfImporter.PointsToMm
            ReadLines(document, page, scan)
            ReadWords(page, scan)
            If scan.Items.Count = 0 Then scan.PictureOnly = page.GetImages().Any()
        End Using
        If scan.Items.Count = 0 Then Return scan
        Try
            marks = PdfBendMarks.Read(path, pageNumber)
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            ' Paindemärketa joonis: painded jäävad joonestaja märkida.
        End Try
        Dim lines As New List(Of SheetBendLine)
        If marks IsNot Nothing Then
            Dim k = PdfImporter.PointsToMm
            For Each mark In marks.Marks
                lines.Add(New SheetBendLine With {.X1 = mark.X1 * k, .Y1 = mark.Y1 * k, .X2 = mark.X2 * k, .Y2 = mark.Y2 * k, .Up = mark.Up, .Angle = mark.Angle, .Radius = mark.Radius})
            Next
        End If
        Dim facts As Bending.DrawingFacts = Nothing
        Try
            facts = Bending.DrawingFacts.FromText(PdfImporter.PlainText(path))
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
        End Try
        MoveOntoPage(scan, lines)
        SheetSort.Classify(scan, lines)
        SheetSort.FindScale(scan, If(facts Is Nothing, Double.NaN, facts.DrawingScale))
        If facts IsNot Nothing AndAlso facts.Thickness > 0 Then scan.Thickness = facts.Thickness
        Return scan
    End Function

    ' Kärbitud lehel (CropBox nihkega) ei alga koordinaadid lehe nurgast: siis on leht joonte ümbris.
    Private Sub MoveOntoPage(scan As SheetScan, bends As List(Of SheetBendLine))
        Dim boxes = scan.Items.Select(Function(one) one.Curve.Bounds()).ToList()
        Dim x1 = boxes.Min(Function(b) b.MinX), y1 = boxes.Min(Function(b) b.MinY), x2 = boxes.Max(Function(b) b.MaxX), y2 = boxes.Max(Function(b) b.MaxY)
        If x1 >= -0.02 * scan.Width AndAlso y1 >= -0.02 * scan.Height AndAlso x2 <= 1.02 * scan.Width AndAlso y2 <= 1.02 * scan.Height Then Return
        scan.Width = x2 - x1
        scan.Height = y2 - y1
        For Each one In scan.Items
            Dim c = one.Curve
            one.Curve = New LaserCurve With {.Kind = c.Kind, .X1 = c.X1 - x1, .Y1 = c.Y1 - y1, .X2 = c.X2 - x1, .Y2 = c.Y2 - y1, .CX = c.CX - x1, .CY = c.CY - y1, .Radius = c.Radius, .Ccw = c.Ccw, .Layer = c.Layer}
        Next
        For Each word In scan.Words
            word.X -= x1
            word.Y -= y1
        Next
        For Each line In bends
            line.X1 -= x1 : line.X2 -= x1 : line.Y1 -= y1 : line.Y2 -= y1
        Next
    End Sub

    Private Sub ReadLines(document As PdfDocument, page As Content.Page, scan As SheetScan)
        Dim layered = PdfLayers.Read(document, page)
        Dim index = -1
        Dim traced As New List(Of (Chain As List(Of (X As Double, Y As Double)), Pattern As SheetItem, Straight As Boolean))
        For Each path In page.Paths
            index += 1
            If path.IsClipping OrElse Not (path.IsStroked OrElse path.IsFilled) Then Continue For
            Dim ink = If(path.IsStroked, path.StrokeColor, path.FillColor)
            Dim colour = ColourOf(ink)
            ' Valge täide või joon valgel lehel ei ole joonis.
            If colour = &HFFFFFF Then Continue For
            Dim dashes = If(path.IsStroked AndAlso path.LineDashPattern.HasValue AndAlso path.LineDashPattern.Value.Array IsNot Nothing,
                            path.LineDashPattern.Value.Array.Select(Function(v) CDbl(v)).Where(Function(v) v > 0).ToList(), New List(Of Double))
            For Each subpath In path
                Dim points = PdfImporter.Flatten(subpath, 1.0, 0.02)
                If points.Count < 2 Then Continue For
                Dim pattern As New SheetItem With {.Colour = colour, .Weight = Math.Max(0, CDbl(path.LineWidth)) * PdfImporter.PointsToMm, .Dashed = dashes.Count > 0,
                    .DashDot = dashes.Count >= 4 AndAlso dashes.Max() > 2 * dashes.Min(), .Filled = Not path.IsStroked, .Group = index,
                    .Layer = If(layered Is Nothing, "", layered(index).Layer)}
                If Not path.IsStroked AndAlso points.Count >= 4 AndAlso points.Count <= 5 Then
                    ' Joon täidetud ribana.
                    Dim centre = PdfImporter.ThinQuadCentreLine(points.Take(4).ToList(), 0.6 / PdfImporter.PointsToMm)
                    If centre.HasValue Then
                        pattern.Filled = False
                        points = New List(Of (X As Double, Y As Double)) From {(centre.Value.X1, centre.Value.Y1), (centre.Value.X2, centre.Value.Y2)}
                    End If
                End If
                traced.Add((points, pattern, Not subpath.Commands.Any(Function(c) TypeOf c Is PdfSubpath.CubicBezierCurve OrElse TypeOf c Is PdfSubpath.QuadraticBezierCurve)))
                If traced.Count >= MaxItems Then Exit For
            Next
            If traced.Count >= MaxItems Then Exit For
        Next
        Dim grain = SheetTrace.GrainOf(traced.Where(Function(t) t.Straight AndAlso Not t.Pattern.Filled).Select(Function(t) t.Chain), Grains)
        Dim k = PdfImporter.PointsToMm
        scan.Grain = grain * k
        Dim tolerance = Math.Max(0.012, scan.Grain * 0.85)
        ' Üks serv on trükitud mitme järjestikuse lõiguna (iga lõik omaette tee): need, mis jätkuvad täpselt sealt, kus eelmine lõppes,
        ' on üks murdjoon.
        Dim open As List(Of (X As Double, Y As Double)) = Nothing
        Dim openPattern As SheetItem = Nothing
        Dim flush = Sub()
                        If open Is Nothing Then Return
                        AddChain(scan, open, openPattern, tolerance)
                        open = Nothing
                    End Sub
        For Each part In traced
            Dim chain = part.Chain.Select(Function(p) (X:=p.X * k, Y:=p.Y * k)).ToList()
            Dim follows = open IsNot Nothing AndAlso Not part.Pattern.Filled AndAlso Not openPattern.Filled AndAlso part.Pattern.Style = openPattern.Style AndAlso
                part.Pattern.Dashed = openPattern.Dashed AndAlso part.Pattern.Layer = openPattern.Layer AndAlso
                Math.Abs(open(open.Count - 1).X - chain(0).X) + Math.Abs(open(open.Count - 1).Y - chain(0).Y) < 0.0005
            If follows Then
                open.AddRange(chain.Skip(1))
            Else
                flush()
                open = chain
                openPattern = part.Pattern
            End If
        Next
        flush()
    End Sub

    Private Sub AddChain(scan As SheetScan, chain As List(Of (X As Double, Y As Double)), pattern As SheetItem, tolerance As Double)
        For Each curve In SheetTrace.Curves(chain, tolerance)
            curve.Layer = pattern.Layer
            scan.Items.Add(New SheetItem With {.Curve = curve, .Colour = pattern.Colour, .Weight = pattern.Weight, .Dashed = pattern.Dashed, .DashDot = pattern.DashDot,
                                               .Filled = pattern.Filled, .Group = pattern.Group, .Layer = pattern.Layer})
        Next
    End Sub

    Private Sub ReadWords(page As Content.Page, scan As SheetScan)
        Dim k = PdfImporter.PointsToMm
        Dim words As IEnumerable(Of Content.Word)
        Try
            words = page.GetWords(UglyToad.PdfPig.DocumentLayoutAnalysis.WordExtractor.NearestNeighbourWordExtractor.Instance).ToList()
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            words = page.GetWords().ToList()
        End Try
        For Each word In words
            If String.IsNullOrWhiteSpace(word.Text) OrElse word.Letters.Count = 0 Then Continue For
            Dim box = word.BoundingBox
            Dim xs = {box.TopLeft.X, box.TopRight.X, box.BottomLeft.X, box.BottomRight.X}, ys = {box.TopLeft.Y, box.TopRight.Y, box.BottomLeft.Y, box.BottomRight.Y}
            Dim first = word.Letters(0).StartBaseLine, last = word.Letters(word.Letters.Count - 1).EndBaseLine
            Dim size = word.Letters.Select(Function(l) l.PointSize).DefaultIfEmpty(8).Max() * 0.72
            scan.Words.Add(New SheetWord With {.Value = word.Text, .X = (xs.Min() + xs.Max()) / 2 * k, .Y = (ys.Min() + ys.Max()) / 2 * k, .Height = Math.Max(0.5, size * k),
                .Width = Math.Sqrt((last.X - first.X) ^ 2 + (last.Y - first.Y) ^ 2) * k, .Angle = Math.Atan2(last.Y - first.Y, last.X - first.X) * 180 / Math.PI})
        Next
    End Sub

    Private Function ColourOf(colour As Graphics.Colors.IColor) As Integer
        If colour Is Nothing Then Return 0
        If TypeOf colour Is Graphics.Colors.PatternColor Then Return &H969696
        Try
            Dim value = colour.ToRGBValues()
            Dim part = Function(v As Double) Math.Max(0, Math.Min(255, CInt(Math.Round(v * 255))))
            Return part(CDbl(value.r)) * 65536 + part(CDbl(value.g)) * 256 + part(CDbl(value.b))
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Return 0
        End Try
    End Function
End Module
