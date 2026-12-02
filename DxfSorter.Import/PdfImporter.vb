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
End Class

Public Module PdfImporter
    Public Const PointsToMm As Double = 25.4 / 72

    Public Function PageCount(path As String) As Integer
        Using document = PdfDocument.Open(path)
            Return document.NumberOfPages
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
        Dim thin = 0, dashed = 0
        For Each path In page.Paths
            If path.IsClipping Then Continue For
            Dim isDashed = path.LineDashPattern.HasValue AndAlso path.LineDashPattern.Value.Array IsNot Nothing AndAlso path.LineDashPattern.Value.Array.Count > 0 AndAlso path.LineDashPattern.Value.Array.Any(Function(v) v > 0)
            Dim layer = If(isDashed, VectorDrawing.HiddenLayer, VectorDrawing.CutLayer)
            If isDashed Then dashed += 1
            For Each subpath In path
                Dim points = Flatten(subpath, k, options.FlattenTolerance)
                If points.Count < 2 Then Continue For
                Dim closed = subpath.IsClosed() OrElse (points.Count >= 3 AndAlso Near(points(0), points(points.Count - 1), options.FlattenTolerance))
                If closed AndAlso Near(points(0), points(points.Count - 1), options.FlattenTolerance) AndAlso points.Count > 1 Then points.RemoveAt(points.Count - 1)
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
                    drawing.Polylines.Add(New VectorDrawing.Polyline With {.Points = points, .Closed = closed, .Layer = layer})
                End If
            Next
        Next
        If options.IncludeTexts Then
            For Each word In page.GetWords()
                If String.IsNullOrWhiteSpace(word.Text) Then Continue For
                Dim box = word.BoundingBox
                drawing.Texts.Add((box.Left * k, box.Bottom * k, Math.Max(box.Height * k, 0.5), word.Text))
            Next
        End If
        If thin > 0 Then drawing.Notes.Add($"{thin} täidetud riba teisendati jooneks.")
        If dashed > 0 Then drawing.Notes.Add($"{dashed} katkendjoont pandi kihile '{VectorDrawing.HiddenLayer}'.")
        Return drawing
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
    Friend Function Flatten(subpath As PdfSubpath, k As Double, tolerance As Double) As List(Of (X As Double, Y As Double))
        Dim points As New List(Of (X As Double, Y As Double))
        Dim add = Sub(p As PdfPoint)
                      Dim q = (p.X * k, p.Y * k)
                      If points.Count = 0 OrElse Not Near(points(points.Count - 1), q, 1e-6) Then points.Add(q)
                  End Sub
        For Each cmd In subpath.Commands
            If TypeOf cmd Is PdfSubpath.Move Then
                add(DirectCast(cmd, PdfSubpath.Move).Location)
            ElseIf TypeOf cmd Is PdfSubpath.Line Then
                Dim line = DirectCast(cmd, PdfSubpath.Line)
                If points.Count = 0 Then add(line.From)
                add(line.To)
            ElseIf TypeOf cmd Is PdfSubpath.BezierCurve Then
                Dim curve = DirectCast(cmd, PdfSubpath.BezierCurve)
                If points.Count = 0 Then add(curve.StartPoint)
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
            ElseIf TypeOf cmd Is PdfSubpath.Close Then
                If points.Count > 0 Then points.Add(points(0))
            End If
        Next
        Return points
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
