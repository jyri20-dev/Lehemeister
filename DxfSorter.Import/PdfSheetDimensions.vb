Imports System.Globalization
Imports System.IO
Imports DxfSorter.Laser
Imports UglyToad.PdfPig
Imports UglyToad.PdfPig.Core
Imports UglyToad.PdfPig.Fonts.Standard14Fonts
Imports UglyToad.PdfPig.Graphics.Operations.SpecialGraphicsState
Imports UglyToad.PdfPig.Writer

' PDF-i leht mõõtude lisamiseks (1.13.79): ReadScene annab lehe paberi millimeetrites koos joone jämedusega (kontuur eristub mõõdujoontest),
' Save kirjutab uue PDF-i, kus originaalleht on muutmata ja lisatud mõõdud on selle peal siniselt. Algfaili ei kirjutata üle.
Public Module PdfSheetDimensions
    ''' <summary>Lehe jooned ja tekstid. Koordinaadid mm, nullpunkt lehe vasak alumine nurk nii, nagu lehte vaadatakse.</summary>
    Public Function ReadScene(path As String, pageNumber As Integer) As DrawingScene
        Using document = PdfDocument.Open(path)
            If pageNumber < 1 OrElse pageNumber > document.NumberOfPages Then Throw New ArgumentException($"PDF-is on {document.NumberOfPages} lehte, küsiti lehte {pageNumber}.")
            Dim page = document.GetPage(pageNumber)
            Dim scene As New DrawingScene
            Dim k = PdfImporter.PointsToMm
            Dim layered = PdfLayers.Read(document, page)
            Dim names = If(layered Is Nothing, Nothing, layered.Select(Function(p) p.Layer).ToList())
            Dim index = -1
            For Each path1 In page.Paths
                index += 1
                If path1.IsClipping OrElse scene.Entities.Count >= 60000 Then Continue For
                Dim dashed = path1.LineDashPattern.HasValue AndAlso path1.LineDashPattern.Value.Array IsNot Nothing AndAlso path1.LineDashPattern.Value.Array.Any(Function(v) v > 0)
                Dim layer = If(names Is Nothing OrElse names(index) = "", "0", names(index))
                For Each subpath In path1
                    Dim vertices As New List(Of (X As Double, Y As Double, Bulge As Double))
                    Dim points = PdfImporter.Flatten(subpath, k, 0.02, vertices)
                    If points.Count < 2 Then Continue For
                    Dim item As New SceneEntity With {.Kind = "Joon", .Layer = layer, .Linetype = If(dashed, "DASHED", "CONTINUOUS"), .Weight = Math.Max(0.001, CDbl(path1.LineWidth))}
                    If Not path1.IsStroked Then
                        ' Joon täidetud ribana; muud täidised (logo, nooled, kõverateks tehtud tekst) ei ole kontuur.
                        Dim corners = points.Take(4).ToList()
                        If Not path1.IsFilled OrElse points.Count < 4 OrElse points.Count > 5 Then Continue For
                        Dim centre = PdfImporter.ThinQuadCentreLine(corners, 0.6)
                        If Not centre.HasValue Then Continue For
                        item.Curves.Add(New LaserCurve With {.Kind = LaserCurveKind.Line, .X1 = centre.Value.X1, .Y1 = centre.Value.Y1, .X2 = centre.Value.X2, .Y2 = centre.Value.Y2, .Layer = layer})
                        item.Weight = 0
                    Else
                        AddCurves(item, vertices, subpath.IsClosed(), layer)
                    End If
                    If item.Curves.Count > 0 Then scene.Entities.Add(item)
                Next
            Next
            For Each word In page.GetWords()
                If String.IsNullOrWhiteSpace(word.Text) Then Continue For
                Dim box = word.BoundingBox
                Dim size = word.Letters.Select(Function(l) l.PointSize).DefaultIfEmpty(8).Max() * 0.72
                scene.Texts.Add(New SceneText With {.Kind = "Tekst", .Layer = "0", .Value = word.Text, .Centered = True, .Angle = WordAngle(word), .X = (box.Left + box.Right) / 2 * k, .Y = (box.Bottom + box.Top) / 2 * k, .Height = Math.Max(0.5, size * k)})
            Next
            ' AutoCAD-i SHX-kiri on PDF-is joontena, tekst ise märkuses (AutoCAD SHX Text).
            For Each annotation In page.GetAnnotations()
                Dim value = If(annotation.Content, "").Trim()
                If value = "" OrElse value.Length > 200 Then Continue For
                Dim box = annotation.Rectangle
                Dim w = Math.Abs(box.Right - box.Left), h = Math.Abs(box.Top - box.Bottom)
                If w <= 0 OrElse h <= 0 Then Continue For
                scene.Texts.Add(New SceneText With {.Kind = "Tekst", .Layer = "0", .Value = value, .Centered = True, .Outlined = True, .X = (box.Left + box.Right) / 2 * k, .Y = (box.Bottom + box.Top) / 2 * k, .Height = Math.Min(Math.Min(w, h) * k, 3.5)})
            Next
            If scene.Texts.Count = 0 AndAlso layered IsNot Nothing Then
                For Each row In PdfOutlineText.Read(layered)
                    If row.WorstDistance > 0.3 OrElse row.Text.Contains("?"c) Then Continue For
                    scene.Texts.Add(New SceneText With {.Kind = "Tekst", .Layer = "0", .Value = row.Text, .Centered = True, .Outlined = True, .X = row.CenterX * k, .Y = row.CenterY * k, .Height = row.Height * k})
                Next
            End If
            Return scene
        End Using
    End Function

    ''' <summary>PDF-leht, kus on painutatud detaili külgvaade ja sama detaili lahtilaotus paindejoonega, aga paindemärget ei ole
    ''' (1.13.82, BentFlatView): lõikekontuur, avad, paindejooned ja nurgad. Nothing, kui kindlat vastet ei ole.</summary>
    Public Function ReadBentFlat(path As String, facts As Bending.DrawingFacts, Optional errors As ICollection(Of String) = Nothing) As Bending.ProfileDrawingResult
        For pageNumber = 1 To Math.Min(PdfImporter.PageCount(path), 3)
            Try
                Dim scene = ReadScene(path, pageNumber)
                If scene.Entities.Count = 0 Then Continue For
                Dim guess = AutoDimensions.GuessScale(scene)
                Dim factor = guess.Factor
                If Not guess.Confirmed AndAlso facts IsNot Nothing AndAlso Double.IsFinite(facts.DrawingScale) AndAlso facts.DrawingScale > 0 Then factor = facts.DrawingScale
                Dim profile = AutoDimensions.FindBentProfile(scene, factor)
                If profile Is Nothing Then Continue For
                Dim known = If(facts Is Nothing, Double.NaN, facts.Thickness)
                If Double.IsFinite(known) AndAlso known > 0 Then
                    If Math.Abs(profile.Thickness - known) > Math.Max(0.3, known * 0.08) Then Continue For
                ElseIf profile.Thickness > 25 Then
                    Continue For
                End If
                Dim result = Bending.BentFlatView.Read(scene, profile, factor)
                If result Is Nothing Then Continue For
                result.Thickness = If(Double.IsFinite(known) AndAlso known > 0, known, Math.Round(profile.Thickness * 2) / 2)
                If guess.Confirmed Then result.Notes.Add(guess.Note)
                Return result
            Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException AndAlso errors IsNot Nothing
                errors.Add("Külgvaade ja lahtilaotus, leht " & pageNumber.ToString(CultureInfo.InvariantCulture) & ": " & ex.Message)
            End Try
        Next
        Return Nothing
    End Function

    Private Function WordAngle(word As Content.Word) As Double
        Dim first = word.Letters.FirstOrDefault(), last = word.Letters.LastOrDefault()
        If first Is Nothing Then Return 0
        Return Math.Atan2(last.EndBaseLine.Y - first.StartBaseLine.Y, last.EndBaseLine.X - first.StartBaseLine.X) * 180 / Math.PI
    End Function

    Private Sub AddCurves(item As SceneEntity, vertices As List(Of (X As Double, Y As Double, Bulge As Double)), closed As Boolean, layer As String)
        If vertices.Count < 2 Then Return
        Dim open = Math.Abs(vertices(0).X - vertices.Last().X) + Math.Abs(vertices(0).Y - vertices.Last().Y) > 0.001
        closed = closed OrElse (Not open AndAlso vertices.Count > 2)
        If closed AndAlso Not open Then vertices.RemoveAt(vertices.Count - 1)
        ' Kaar, mis on trükitud lühikeste sirgetena, tagasi kaareks.
        vertices = JoinArcs(vertices, closed)
        If closed AndAlso vertices.Count > 0 Then vertices.Add((vertices(0).X, vertices(0).Y, 0))
        For i = 0 To vertices.Count - 2
            Dim a = vertices(i), b = vertices(i + 1)
            Dim dx = b.X - a.X, dy = b.Y - a.Y
            Dim curve As LaserCurve = Nothing
            If Math.Abs(a.Bulge) > 0.000001 Then curve = LaserCurve.ArcThrough(a.X, a.Y, (a.X + b.X) / 2 + a.Bulge / 2 * dy, (a.Y + b.Y) / 2 - a.Bulge / 2 * dx, b.X, b.Y)
            If curve Is Nothing Then
                If Math.Abs(dx) + Math.Abs(dy) < 0.000001 Then Continue For
                curve = New LaserCurve With {.Kind = LaserCurveKind.Line, .X1 = a.X, .Y1 = a.Y, .X2 = b.X, .Y2 = b.Y}
            End If
            curve.Layer = layer
            ' Ring on PDF-is mitu Bézier' kaart: sama keskpunktiga järjestikused kaared üheks.
            Dim last = item.Curves.LastOrDefault()
            If curve.Kind = LaserCurveKind.Arc AndAlso last IsNot Nothing AndAlso last.Kind = LaserCurveKind.Arc AndAlso last.Ccw = curve.Ccw AndAlso
                Math.Abs(last.Radius - curve.Radius) <= Math.Max(0.02, curve.Radius * 0.003) AndAlso Math.Abs(last.CX - curve.CX) + Math.Abs(last.CY - curve.CY) <= Math.Max(0.03, curve.Radius * 0.004) Then
                Dim total = Math.Abs(last.Sweep()) + Math.Abs(curve.Sweep())
                If total >= 2 * Math.PI - 0.02 Then
                    item.Curves(item.Curves.Count - 1) = New LaserCurve With {.Kind = LaserCurveKind.Circle, .CX = last.CX, .CY = last.CY, .Radius = last.Radius,
                        .X1 = last.CX + last.Radius, .Y1 = last.CY, .X2 = last.CX + last.Radius, .Y2 = last.CY, .Layer = layer}
                Else
                    last.X2 = curve.X2 : last.Y2 = curve.Y2
                End If
                Continue For
            End If
            item.Curves.Add(curve)
        Next
    End Sub

    ' CAD-i PDF ümardab koordinaadid (~0,04 mm) ja jagab ühe kaare paljudeks kõverateks või sirgeteks: järjestikused punktid, mis on
    ' ühel ringjoonel 0,06 mm täpsusega, saavad üheks kaareks. Üle poolringi kaar jagatakse kaheks.
    Private Function JoinArcs(source As List(Of (X As Double, Y As Double, Bulge As Double)), closed As Boolean) As List(Of (X As Double, Y As Double, Bulge As Double))
        Const limit As Double = 0.06
        If source.Count < 5 OrElse source.Count > 4000 Then Return source
        Dim points = source.ToList()
        If closed Then points.Add((source(0).X, source(0).Y, 0))
        Dim middle = Function(i As Integer) As (X As Double, Y As Double)
                         Dim a = points(i), b = points(i + 1)
                         Return ((a.X + b.X) / 2 + a.Bulge / 2 * (b.Y - a.Y), (a.Y + b.Y) / 2 - a.Bulge / 2 * (b.X - a.X))
                     End Function
        Dim fits = Function(first As Integer, last As Integer) As LaserCurve
                       Dim centre = (first + last) \ 2
                       Dim arc = LaserCurve.ArcThrough(points(first).X, points(first).Y, points(centre).X, points(centre).Y, points(last).X, points(last).Y)
                       If arc Is Nothing OrElse arc.Kind <> LaserCurveKind.Arc OrElse Math.Abs(arc.Sweep()) > Math.PI Then Return Nothing
                       For i = first To last
                           If Math.Abs(Math.Sqrt((points(i).X - arc.CX) ^ 2 + (points(i).Y - arc.CY) ^ 2) - arc.Radius) > limit Then Return Nothing
                           If i < last Then
                               Dim m = middle(i)
                               If Math.Abs(Math.Sqrt((m.X - arc.CX) ^ 2 + (m.Y - arc.CY) ^ 2) - arc.Radius) > limit * 2 Then Return Nothing
                           End If
                       Next
                       ' Peaaegu sirge jada ei ole kaar.
                       If arc.Radius * (1 - Math.Cos(Math.Abs(arc.Sweep()) / 2)) < limit * 3 Then Return Nothing
                       Return arc
                   End Function
        Dim result As New List(Of (X As Double, Y As Double, Bulge As Double))
        Dim index = 0
        While index < points.Count - 1
            Dim best = -1
            Dim bestArc As LaserCurve = Nothing
            For last = index + 3 To points.Count - 1
                Dim arc = fits(index, last)
                If arc IsNot Nothing Then
                    best = last : bestArc = arc
                ElseIf last > Math.Max(index + 6, best + 2) Then
                    Exit For
                End If
            Next
            If best < 0 Then
                result.Add(points(index))
                index += 1
            Else
                result.Add((points(index).X, points(index).Y, Math.Tan(bestArc.Sweep() / 4)))
                index = best
            End If
        End While
        If Not closed Then result.Add(points.Last())
        Return result
    End Function

    ''' <summary>Uus PDF: kõik lehed nagu algfailis, valitud lehel lisaks mõõdud (mm paberil, nagu ReadScene).</summary>
    Public Sub Save(source As String, pageNumber As Integer, items As IEnumerable(Of AddedDimension), textHeight As Double, output As String, Optional footer As String = "")
        If String.Equals(Path.GetFullPath(source), Path.GetFullPath(output), StringComparison.OrdinalIgnoreCase) Then Throw New IOException("Algfaili ei kirjutata üle. Vali teine failinimi.")
        Dim data As Byte()
        Using document = PdfDocument.Open(source), builder As New PdfDocumentBuilder
            Dim target As PdfPageBuilder = Nothing
            For number = 1 To document.NumberOfPages
                Dim added = builder.AddPage(document, number)
                If number = pageNumber Then target = added
            Next
            If target Is Nothing Then Throw New ArgumentException("PDF-is ei ole lehte " & pageNumber.ToString(CultureInfo.InvariantCulture) & ".")
            Dim page = document.GetPage(pageNumber)
            ' Lehe enda sisu võib jätta koordinaadid muutma: see suletakse q … Q vahele, mõõdud tulevad peale puhtas lehe koordinaadistikus.
            target.SelectContentStream(0)
            target.NewContentStreamBefore()
            target.CurrentStream.Operations.Add(Push.Value)
            target.SelectContentStream(target.ContentStreams.Count - 1)
            target.NewContentStreamAfter()
            target.SelectContentStream(target.ContentStreams.Count - 1)
            target.CurrentStream.Operations.Add(Pop.Value)
            Dim crop = page.CropBox.Bounds
            Dim turn = ((page.Rotation.Value Mod 360) + 360) Mod 360
            Dim x0 = Math.Min(crop.Left, crop.Right), y0 = Math.Min(crop.Bottom, crop.Top)
            Dim w = Math.Abs(crop.Right - crop.Left), h = Math.Abs(crop.Top - crop.Bottom)
            Dim map = Function(x As Double, y As Double) As PdfPoint
                          Dim px = x / PdfImporter.PointsToMm, py = y / PdfImporter.PointsToMm
                          Select Case turn
                              Case 90 : Return New PdfPoint(x0 + w - py, y0 + px)
                              Case 180 : Return New PdfPoint(x0 + w - px, y0 + h - py)
                              Case 270 : Return New PdfPoint(x0 + py, y0 + h - px)
                              Case Else : Return New PdfPoint(x0 + px, y0 + py)
                          End Select
                      End Function
            target.SetStrokeColor(0, 50, 190)
            target.SetTextAndFillColor(0, 50, 190)
            For Each item In items.Where(Function(i) i.Chosen)
                Dim strokes = AutoDimensions.Draw(item, textHeight)
                For Each line In strokes.Lines
                    target.DrawLine(map(line.X1, line.Y1), map(line.X2, line.Y2), 0.6)
                Next
                For Each arrow In strokes.Arrows
                    target.DrawTriangle(map(arrow.X1, arrow.Y1), map(arrow.X2, arrow.Y2), map(arrow.X3, arrow.Y3), 0.2, True)
                Next
            Next
            data = builder.Build()
        End Using
        File.WriteAllBytes(output, data)
    End Sub
End Module
