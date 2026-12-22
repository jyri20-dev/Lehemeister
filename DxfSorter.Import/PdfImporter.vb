Imports System.Globalization
Imports System.IO
Imports UglyToad.PdfPig
Imports UglyToad.PdfPig.Core

' PDF → vektorjoonis. Vektor-PDF (CAD-ist trükitud): teed → polüjooned mm-des (Bezier lamendatakse, nelja kaarega suletud tee
' → ring, katkendjoon → kiht "Peitjooned", õhuke täidetud nelinurk → joon), sõnad → TEXT. Skaneeritud PDF (teid pole, pilt on):
' suurim pilt → rastri vektoriseerija; mm/piksel tuleb pildi suurusest lehel.
Public Class PdfImportOptions
    ' Leht (1-põhine).
    Public Property Page As Integer = 1
    ' Joonise mõõtkava PDF-is (1:2 → 2.0): koordinaadid korrutatakse sellega.
    Public Property ScaleFactor As Double = 1.0
    ' Bezier-kõvera lamendamise hälve mm.
    Public Property FlattenTolerance As Double = 0.02
    ' Alla selle laiusega täidetud nelinurk on joon (CAD trükib jooned täidetud ribadena).
    Public Property ThinFillWidth As Double = 0.6
    ' Rastri seaded skaneeritud PDF-ile.
    Public Property Raster As New RasterOptions
    Public Property IncludeTexts As Boolean = True
    Public Property BendingGeometry As Boolean
    ' Tootmisjoonise geomeetria kasutatakse eraldi üldisest PDF-i puhastamisest.
    Friend Property OrthographicGeometry As Boolean
    Friend Property QuarterTurns As Integer
End Class

Public Module PdfImporter
    Public Const PointsToMm As Double = 25.4 / 72

    ''' <summary>1.13.46: programm, millega PDF tehti (PDF-i Creator, puudumisel Producer), nt "Autodesk Inventor Professional 2024". "" kui pole.</summary>
    Public Function CreatorOf(path As String) As String
        Using document = PdfDocument.Open(path)
            Dim info = document.Information
            Dim creator = If(info?.Creator, "").Trim()
            If creator = "" Then creator = If(info?.Producer, "").Trim()
            Return creator
        End Using
    End Function

    Public Function PageCount(path As String) As Integer
        Using document = PdfDocument.Open(path)
            Return document.NumberOfPages
        End Using
    End Function

    ''' <summary>Lehtede sõnad (ja märkused) ühe tekstina, nt nurgatempli materjali lugemiseks. Esimesed maxPages lehte.</summary>
    Public Function PlainText(path As String, Optional maxPages As Integer = 3) As String
        Using document = PdfDocument.Open(path)
            Dim parts As New List(Of String)
            For number = 1 To Math.Min(maxPages, document.NumberOfPages)
                Dim page = document.GetPage(number)
                Dim words = page.GetWords().Select(Function(word) word.Text).ToList()
                parts.AddRange(words)
                ' CAD-i SHX-tähtede tekst võib olla ainult PDF-i märkustes.
                For Each annotation In page.GetAnnotations()
                    If Not String.IsNullOrWhiteSpace(annotation.Content) Then parts.Add(annotation.Content)
                Next
                If words.Count = 0 Then
                    Try
                        parts.Add(PdfOutlineText.PageText(document, page))
                    Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is InvalidOperationException OrElse
                            TypeOf ex Is ArgumentException OrElse TypeOf ex Is UglyToad.PdfPig.Core.PdfDocumentFormatException
                        ' Vigase kõverateksti korral säilivad juba loetud PDF-i märkused.
                    End Try
                End If
            Next
            Return String.Join(" ", parts)
        End Using
    End Function

    Public Function Import(path As String, options As PdfImportOptions) As VectorDrawing
        Using document = PdfDocument.Open(path)
            If options.Page < 1 OrElse options.Page > document.NumberOfPages Then Throw New ArgumentException($"PDF-is on {document.NumberOfPages} lehte, küsiti lehte {options.Page}.")
            Dim page = document.GetPage(options.Page)
            Dim drawing = FromPaths(page, options)
            If drawing.ClosedCount = 0 AndAlso drawing.Lines.Count + drawing.Polylines.Count < 5 Then
                Dim scanned = FromImage(page, options)
                If scanned IsNot Nothing Then
                    scanned.Texts.AddRange(drawing.Texts)
                    Return scanned
                End If
                If drawing.Bounds() Is Nothing Then drawing.Notes.Add("PDF-is ei ole vektorjooni ega pilti.")
            End If
            Return drawing
        End Using
    End Function

    Friend Function FromPaths(page As Content.Page, options As PdfImportOptions) As VectorDrawing
        Dim drawing As New VectorDrawing
        Dim k = PointsToMm * options.ScaleFactor
        Dim angle = options.QuarterTurns * Math.PI / 2
        Dim c = Math.Cos(angle), s = Math.Sin(angle)
        Dim rotate = Function(x As Double, y As Double) (X:=x * c - y * s, Y:=x * s + y * c)
        Dim thin = 0, dashed = 0
        For Each path In page.Paths
            If path.IsClipping Then Continue For
            If options.OrthographicGeometry Then
                If Not path.IsStroked OrElse path.StrokeColor Is Nothing OrElse TypeOf path.StrokeColor Is Graphics.Colors.PatternColor Then Continue For
                Dim colour = path.StrokeColor.ToRGBValues()
                If colour.r > 0.18 OrElse colour.g > 0.18 OrElse colour.b > 0.18 Then
                    If colour.b > 0.35 AndAlso colour.b - colour.r > 0.2 Then
                        For Each subpath In path
                            Dim pts = Flatten(subpath, k, options.FlattenTolerance)
                            If pts.Count <> 2 Then Continue For
                            Dim a = rotate(pts(0).X, pts(0).Y), b = rotate(pts(1).X, pts(1).Y)
                            drawing.DimensionLines.Add((a.X, a.Y, b.X, b.Y))
                        Next
                    End If
                    Continue For
                End If
            End If
            Dim isDashed = path.LineDashPattern.HasValue AndAlso path.LineDashPattern.Value.Array IsNot Nothing AndAlso path.LineDashPattern.Value.Array.Count > 0 AndAlso path.LineDashPattern.Value.Array.Any(Function(v) v > 0)
            Dim layer = If(options.BendingGeometry AndAlso GreenPath(path), VectorDrawing.BendLayer, If(isDashed, VectorDrawing.HiddenLayer, VectorDrawing.CutLayer))
            If isDashed Then dashed += 1
            For Each subpath In path
                Dim vertices = If(options.BendingGeometry, New List(Of (X As Double, Y As Double, Bulge As Double)), Nothing)
                Dim points = Flatten(subpath, k, options.FlattenTolerance, vertices)
                If options.QuarterTurns Mod 4 <> 0 Then
                    points = points.Select(Function(p) rotate(p.X, p.Y)).ToList()
                    If vertices IsNot Nothing Then vertices = vertices.Select(Function(p)
                        Dim v = rotate(p.X, p.Y)
                        Return (v.X, v.Y, p.Bulge)
                    End Function).ToList()
                End If
                If points.Count < 2 Then Continue For
                Dim closed = subpath.IsClosed() OrElse (points.Count >= 3 AndAlso Near(points(0), points(points.Count - 1), options.FlattenTolerance))
                If closed AndAlso Near(points(0), points(points.Count - 1), options.FlattenTolerance) AndAlso points.Count > 1 Then points.RemoveAt(points.Count - 1)
                If closed AndAlso vertices IsNot Nothing AndAlso vertices.Count > 1 AndAlso
                    Near((vertices(0).X, vertices(0).Y), (vertices.Last().X, vertices.Last().Y), options.FlattenTolerance) Then
                    vertices.RemoveAt(vertices.Count - 1)
                End If
                ' Täidetud õhuke riba (joon trükitud täidetud nelinurgana) → joon piki keskjoont.
                If path.IsFilled AndAlso Not path.IsStroked AndAlso closed AndAlso points.Count = 4 Then
                    Dim centre = ThinQuadCentreLine(points, options.ThinFillWidth)
                    If centre.HasValue Then
                        drawing.Lines.Add((centre.Value.X1, centre.Value.Y1, centre.Value.X2, centre.Value.Y2, layer))
                        thin += 1
                        Continue For
                    End If
                End If
                If closed AndAlso points.Count >= 8 Then
                    Dim circle = RasterVectorizer.FitCircle(points, 0.01)
                    If circle.HasValue Then
                        drawing.Circles.Add((circle.Value.X, circle.Value.Y, circle.Value.R, layer))
                        Continue For
                    End If
                End If
                If points.Count = 2 Then
                    drawing.Lines.Add((points(0).X, points(0).Y, points(1).X, points(1).Y, layer))
                Else
                    If vertices IsNot Nothing AndAlso layer = VectorDrawing.CutLayer Then vertices = RestoreArcRuns(vertices, closed)
                    drawing.Polylines.Add(New VectorDrawing.Polyline With {.Points = points, .Closed = closed, .Layer = layer, .CadVertices = vertices})
                End If
            Next
        Next
        If options.IncludeTexts Then
            For Each word In page.GetWords()
                If String.IsNullOrWhiteSpace(word.Text) Then Continue For
                Dim box = word.BoundingBox
                If options.OrthographicGeometry Then
                    Dim letter = word.Letters.FirstOrDefault()
                    If letter Is Nothing Then Continue For
                    Dim direction = rotate(letter.EndBaseLine.X - letter.StartBaseLine.X, letter.EndBaseLine.Y - letter.StartBaseLine.Y)
                    Dim point = rotate((box.Left + box.Right) * k / 2, (box.Bottom + box.Top) * k / 2)
                    Dim horizontal = Math.Abs(direction.Y) <= 0.1 * Math.Abs(direction.X)
                    drawing.DimensionTexts.Add((point.X, point.Y, word.Text))
                    If horizontal Then drawing.Texts.Add((point.X, point.Y, 0.5, word.Text))
                Else
                    drawing.Texts.Add((box.Left * k, box.Bottom * k, Math.Max(box.Height * k, 0.5), word.Text))
                End If
            Next
        End If
        If thin > 0 Then drawing.Notes.Add($"{thin} täidetud riba teisendati jooneks.")
        If dashed > 0 Then drawing.Notes.Add($"{dashed} katkendjoont pandi kihile '{VectorDrawing.HiddenLayer}'.")
        Return drawing
    End Function

    ' CAD-i PDF võib ühe ringikaare trükkida mitme Bézier' kõvera või hulga lühikeste sirglõikudena.
    Private Function RestoreArcRuns(source As List(Of (X As Double, Y As Double, Bulge As Double)), closed As Boolean) As List(Of (X As Double, Y As Double, Bulge As Double))
        Dim vertices = source.ToList()
        If closed Then
            ' Alusta pikima sirge juurest, et sulgumiskoht ei poolitaks kaart.
            Dim start = Enumerable.Range(0, source.Count).OrderByDescending(Function(i)
                Dim a = source(i), b = source((i + 1) Mod source.Count)
                Return If(a.Bulge = 0, (a.X - b.X) ^ 2 + (a.Y - b.Y) ^ 2, 0)
            End Function).First()
            vertices = source.Skip(start).Concat(source.Take(start)).ToList()
            vertices.Add(vertices(0))
        End If

        Dim result As New List(Of (X As Double, Y As Double, Bulge As Double))
        Dim index = 0
        While index < vertices.Count - 1
            Dim first = vertices(index)
            Dim finish = index + 1, bulge = first.Bulge
            If bulge <> 0 Then
                Dim centre = ArcCentre(first, vertices(finish))
                Dim sweep = 4 * Math.Atan(bulge)
                While finish < vertices.Count - 1 AndAlso Math.Sign(vertices(finish).Bulge) = Math.Sign(bulge)
                    Dim nextArc = vertices(finish)
                    Dim nextCentre = ArcCentre(nextArc, vertices(finish + 1))
                    Dim nextSweep = sweep + 4 * Math.Atan(nextArc.Bulge)
                    If Math.Abs(nextSweep) >= Math.PI OrElse Not Near(centre, nextCentre, 0.01) Then Exit While
                    sweep = nextSweep
                    finish += 1
                End While
                bulge = Math.Tan(sweep / 4)
            ElseIf index + 3 < vertices.Count AndAlso ArcTurn(vertices(index), vertices(index + 1), vertices(index + 2)) Then
                For nextIndex = index + 3 To vertices.Count - 1
                    If Not ArcTurn(vertices(nextIndex - 2), vertices(nextIndex - 1), vertices(nextIndex)) Then Exit For
                    Dim samples = vertices.GetRange(index, nextIndex - index + 1).Select(Function(v) (v.X, v.Y)).ToList()
                    Dim candidate = CircularBulge(samples)
                    If candidate = 0 Then Exit For
                    bulge = candidate
                    finish = nextIndex
                Next
            End If
            result.Add((first.X, first.Y, bulge))
            index = finish
        End While
        If Not closed Then result.Add(vertices.Last())
        Return result
    End Function

    Private Function ArcCentre(a As (X As Double, Y As Double, Bulge As Double), b As (X As Double, Y As Double, Bulge As Double)) As (X As Double, Y As Double)
        Dim offset = (1 - a.Bulge ^ 2) / (4 * a.Bulge)
        Return ((a.X + b.X) / 2 - (b.Y - a.Y) * offset, (a.Y + b.Y) / 2 + (b.X - a.X) * offset)
    End Function

    Private Function ArcTurn(a As (X As Double, Y As Double, Bulge As Double), b As (X As Double, Y As Double, Bulge As Double),
                             c As (X As Double, Y As Double, Bulge As Double)) As Boolean
        If a.Bulge <> 0 OrElse b.Bulge <> 0 Then Return False
        Dim ux = b.X - a.X, uy = b.Y - a.Y, vx = c.X - b.X, vy = c.Y - b.Y
        Dim first = ux * ux + uy * uy, second = vx * vx + vy * vy
        If Math.Min(first, second) * 9 < Math.Max(first, second) Then Return False
        Dim turn = Math.Abs(Math.Atan2(ux * vy - uy * vx, ux * vx + uy * vy))
        Return turn >= Math.PI / 180 AndAlso turn <= Math.PI / 6
    End Function

    Private Function GreenPath(path As Graphics.PdfPath) As Boolean
        Dim color = If(path.IsStroked, path.StrokeColor, path.FillColor)
        If color Is Nothing OrElse TypeOf color Is Graphics.Colors.PatternColor Then Return False
        Dim rgb = color.ToRGBValues()
        Return rgb.g > 0.3 AndAlso rgb.r < 0.25 AndAlso rgb.b < 0.25
    End Function

    ' Skaneeritud PDF: suurim pilt → raster. Pildi mm/piksel = pildi laius lehel (pt → mm) / pikslite arv.
    Friend Function FromImage(page As Content.Page, options As PdfImportOptions) As VectorDrawing
        Dim best As Content.IPdfImage = Nothing
        For Each image In page.GetImages()
            If best Is Nothing OrElse image.WidthInSamples * CLng(image.HeightInSamples) > best.WidthInSamples * CLng(best.HeightInSamples) Then best = image
        Next
        If best Is Nothing Then Return Nothing
        Dim png As Byte() = Nothing
        If Not best.TryGetPng(png) Then Throw New InvalidDataException("PDF-i pilti ei õnnestunud lugeda (pakkimine, mida ei toetata). Salvesta leht PNG-na ja ava see.")
        Dim gray = GrayImage.ReadPng(png)
        Dim raster = New RasterOptions With {
            .Threshold = options.Raster.Threshold, .DarkIsMaterial = options.Raster.DarkIsMaterial, .MinRegionPixels = options.Raster.MinRegionPixels,
            .SimplifyPixels = options.Raster.SimplifyPixels, .MorphologyRadius = options.Raster.MorphologyRadius, .CircleTolerance = options.Raster.CircleTolerance,
            .MaxSide = options.Raster.MaxSide, .FillOutlines = options.Raster.FillOutlines, .MinHoleAreaMm = options.Raster.MinHoleAreaMm,
            .MillimetresPerPixel = best.BoundingBox.Width * PointsToMm * options.ScaleFactor / best.WidthInSamples}
        Dim result = RasterVectorizer.Vectorize(gray, raster)
        Dim drawing = VectorDrawing.FromRaster(result)
        drawing.Translate(best.BoundingBox.Left * PointsToMm * options.ScaleFactor, best.BoundingBox.Bottom * PointsToMm * options.ScaleFactor)
        drawing.Notes.Insert(0, String.Format(CultureInfo.InvariantCulture, "Skaneeritud PDF: pilt {0}×{1} pikslit, {2:0.000} mm/piksel, lävi {3}.", best.WidthInSamples, best.HeightInSamples, raster.MillimetresPerPixel, result.Threshold))
        Return drawing
    End Function

    Private Function Near(a As (X As Double, Y As Double), b As (X As Double, Y As Double), tolerance As Double) As Boolean
        Return Math.Abs(a.X - b.X) <= tolerance AndAlso Math.Abs(a.Y - b.Y) <= tolerance
    End Function

    ' Alamtee punktideks mm-des; Bezier jagatakse nii mitmeks, et hälve jääb alla tolerance.
    Friend Function Flatten(subpath As PdfSubpath, k As Double, tolerance As Double,
                            Optional vertices As List(Of (X As Double, Y As Double, Bulge As Double)) = Nothing) As List(Of (X As Double, Y As Double))
        Dim points As New List(Of (X As Double, Y As Double))
        Dim add = Sub(p As PdfPoint)
                      Dim q = (p.X * k, p.Y * k)
                      If points.Count = 0 OrElse Not Near(points(points.Count - 1), q, 1e-6) Then points.Add(q)
                  End Sub
        Dim addVertex = Sub(p As PdfPoint)
                            Dim count = points.Count
                            add(p)
                            If vertices IsNot Nothing AndAlso points.Count > count Then vertices.Add((p.X * k, p.Y * k, 0))
                        End Sub
        For Each cmd In subpath.Commands
            If TypeOf cmd Is PdfSubpath.Move Then
                addVertex(DirectCast(cmd, PdfSubpath.Move).Location)
            ElseIf TypeOf cmd Is PdfSubpath.Line Then
                Dim line = DirectCast(cmd, PdfSubpath.Line)
                If points.Count = 0 Then addVertex(line.From)
                addVertex(line.To)
            ElseIf TypeOf cmd Is PdfSubpath.BezierCurve Then
                Dim curve = DirectCast(cmd, PdfSubpath.BezierCurve)
                If points.Count = 0 Then addVertex(curve.StartPoint)
                Dim begin = points.Count - 1
                Dim p0 = curve.StartPoint, p3 = curve.EndPoint
                Dim p1 As PdfPoint, p2 As PdfPoint
                If TypeOf curve Is PdfSubpath.CubicBezierCurve Then
                    p1 = DirectCast(curve, PdfSubpath.CubicBezierCurve).FirstControlPoint
                    p2 = DirectCast(curve, PdfSubpath.CubicBezierCurve).SecondControlPoint
                Else
                    Dim c = DirectCast(curve, PdfSubpath.QuadraticBezierCurve).ControlPoint
                    p1 = New PdfPoint(p0.X + 2 / 3 * (c.X - p0.X), p0.Y + 2 / 3 * (c.Y - p0.Y))
                    p2 = New PdfPoint(p3.X + 2 / 3 * (c.X - p3.X), p3.Y + 2 / 3 * (c.Y - p3.Y))
                End If
                ' Segmentide arv kõvera "lameduse" järgi: kontrollpunktide kaugus sirgest.
                Dim chord = Math.Sqrt((p3.X - p0.X) ^ 2 + (p3.Y - p0.Y) ^ 2) * k
                Dim bend = (Math.Sqrt((p1.X - p0.X) ^ 2 + (p1.Y - p0.Y) ^ 2) + Math.Sqrt((p2.X - p1.X) ^ 2 + (p2.Y - p1.Y) ^ 2) + Math.Sqrt((p3.X - p2.X) ^ 2 + (p3.Y - p2.Y) ^ 2)) * k
                Dim segments = CInt(Math.Clamp(Math.Ceiling(Math.Sqrt(Math.Max(bend, chord) / Math.Max(tolerance, 1e-4)) * 0.8), 4, 64))
                For i = 1 To segments
                    Dim t = i / segments, u = 1 - t
                    Dim x = u * u * u * p0.X + 3 * u * u * t * p1.X + 3 * u * t * t * p2.X + t * t * t * p3.X
                    Dim y = u * u * u * p0.Y + 3 * u * u * t * p1.Y + 3 * u * t * t * p2.Y + t * t * t * p3.Y
                    add(New PdfPoint(x, y))
                Next
                If vertices IsNot Nothing AndAlso points.Count > begin + 1 Then
                    Dim samples = points.GetRange(begin, points.Count - begin)
                    Dim bulge = CircularBulge(samples)
                    If bulge = 0 Then
                        vertices.AddRange(samples.Skip(1).Select(Function(p) (p.X, p.Y, 0.0)))
                    Else
                        Dim first = vertices.Last(), last = samples.Last()
                        vertices(vertices.Count - 1) = (first.X, first.Y, bulge)
                        vertices.Add((last.X, last.Y, 0))
                    End If
                End If
            ElseIf TypeOf cmd Is PdfSubpath.Close Then
                If points.Count > 0 Then points.Add(points(0))
            End If
        Next
        Return points
    End Function

    ' CAD-i ringikaar on PDF-is sageli kuup-Bézier. Sobita keskpunkt kolme punkti järgi ja kontrolli ülejäänud punkte.
    Private Function CircularBulge(points As List(Of (X As Double, Y As Double))) As Double
        If points.Count < 4 Then Return 0
        Dim a = points(0), mid = points(points.Count \ 2), last = points.Last()
        Dim mx = mid.X - a.X, my = mid.Y - a.Y, bx = last.X - a.X, by = last.Y - a.Y
        Dim cross = mx * by - my * bx
        If Math.Abs(cross) < 0.00000001 Then Return 0
        Dim m2 = mx * mx + my * my, b2 = bx * bx + by * by
        Dim cx = (m2 * by - b2 * my) / (2 * cross), cy = (mx * b2 - bx * m2) / (2 * cross)
        Dim radius = Math.Sqrt(cx * cx + cy * cy)
        Dim tolerance = Math.Min(0.02, Math.Max(0.001, radius * 0.00035))
        If points.Any(Function(p) Math.Abs(Math.Sqrt((p.X - a.X - cx) ^ 2 + (p.Y - a.Y - cy) ^ 2) - radius) > tolerance) Then Return 0
        Dim sweep = (Math.Atan2(by - cy, bx - cx) - Math.Atan2(-cy, -cx)) * Math.Sign(cross)
        sweep = (sweep + 2 * Math.PI) Mod (2 * Math.PI)
        If sweep < Math.PI / 180 OrElse sweep > Math.PI + 0.00001 Then Return 0
        Return Math.Sign(cross) * Math.Tan(sweep / 4)
    End Function

    ' Nelinurk, mille üks külg on alla width: tagastab pikema telje keskjoone.
    Friend Function ThinQuadCentreLine(points As List(Of (X As Double, Y As Double)), width As Double) As (X1 As Double, Y1 As Double, X2 As Double, Y2 As Double)?
        Dim side = Function(i As Integer) Math.Sqrt((points((i + 1) Mod 4).X - points(i).X) ^ 2 + (points((i + 1) Mod 4).Y - points(i).Y) ^ 2)
        Dim s0 = side(0), s1 = side(1)
        If s0 < width AndAlso s1 >= 2 * width Then
            Return ((points(0).X + points(1).X) / 2, (points(0).Y + points(1).Y) / 2, (points(2).X + points(3).X) / 2, (points(2).Y + points(3).Y) / 2)
        ElseIf s1 < width AndAlso s0 >= 2 * width Then
            Return ((points(1).X + points(2).X) / 2, (points(1).Y + points(2).Y) / 2, (points(3).X + points(0).X) / 2, (points(3).Y + points(0).Y) / 2)
        End If
        Return Nothing
    End Function
End Module
