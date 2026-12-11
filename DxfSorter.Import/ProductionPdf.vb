Imports System.Globalization
Imports System.IO
Imports System.Text.RegularExpressions
Imports DxfSorter.Bending
Imports netDxf
Imports netDxf.Entities
Imports UglyToad.PdfPig
Imports UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor

''' <summary>Vektor-PDF-i mõõtude ja detailivaadete ettevalmistus. Joonise mõõtkava tuletatakse mõõtjoontest.</summary>
Public Module ProductionPdf
    Public Function Read(path As String, ByRef facts As DrawingFacts) As ProfileDrawingResult
        Using pdf = PdfDocument.Open(path)
            For pageNumber = 1 To Math.Min(pdf.NumberOfPages, 3)
                Dim page = pdf.GetPage(pageNumber)
                Dim orderText = ContentOrderTextExtractor.GetText(page)
                Dim model = Regex.Match(orderText, "(?im)^.*\.psm\s*$")
                If Not model.Success OrElse Not Regex.IsMatch(orderText.Substring(0, model.Index), "\b(?:Thickness|Paksus)\b", RegexOptions.IgnoreCase) Then Continue For
                Dim fields = orderText.Substring(model.Index + model.Length)
                Const gradePattern As String = "S\d{3}[+\w-]*|DC0\d|DX\d{2}D[+\w-]*"
                Dim gauge = Regex.Match(fields, "(?im)^[ \t]*(?<number>\d+(?:[.,]\d+)?)[ \t]*mm(?:[ \t]+(?:" & gradePattern & "))?[ \t]*\r?$")
                If Not gauge.Success Then Continue For
                Dim thickness = Number(gauge.Groups("number").Value)
                If Not (thickness > 0 AndAlso thickness <= 50) Then Continue For
                Dim title = Regex.Match(fields, "(?im)^[ \t]*(?:\d+(?:[.,]\d+)?[ \t]*mm[ \t]+)?(?<grade>" & gradePattern & ")[ \t]*\r?$")
                Dim effective As New DrawingFacts With {.Thickness = thickness, .MaterialToken = If(title.Success, title.Groups("grade").Value, "")}
                For Each hole As Match In Regex.Matches(fields, "(?im)^[ \t]*(?:O|[Ø⌀])[ \t]*\r?\n?[ \t]*(\d+(?:[.,]\d+)?)[ \t]*\r?$")
                    effective.HoleDiameters.Add(Number(hole.Groups(1).Value))
                Next
                Dim measuredValues = Regex.Matches(fields, "(?m)^\s*\d+(?:[.,]\d+)?[ \t]*\r?$").Select(Function(m) Number(m.Value.Trim())).ToHashSet()
                For Each turn In {1, -1, 0}
                    Dim drawing = PdfImporter.FromPaths(page, New PdfImportOptions With {.BendingGeometry = True, .OrthographicGeometry = True, .QuarterTurns = turn})
                    Dim dimensions = Measurements(drawing).Where(Function(d) measuredValues.Contains(d.Value)).ToList()
                    If dimensions.Count < 2 Then Continue For
                    Dim doc = RestoreCurves(drawing)
                    ' Trükitud mõõtkava võib erineda nurgatemplis nimetatust. Kõrvutame sama teguriga mõõtjooni.
                    For Each guess In dimensions.GroupBy(Function(d) Math.Round(Math.Log(d.Scale) * 55)).OrderByDescending(Function(group) group.Count()).Take(4)
                        effective.DrawingScale = guess.OrderByDescending(Function(d) d.PaperLength).First().Scale
                        Dim result = ReadPlate(doc, effective, guess.ToList())
                        If result Is Nothing Then
                            Try
                                Dim profileDoc = RestoreCurves(drawing, effective.Thickness / effective.DrawingScale)
                                For Each dimension In guess.Where(Function(d) d.Horizontal)
                                    profileDoc.Entities.Add(New Text(dimension.Value.ToString(CultureInfo.InvariantCulture), New Vector2(dimension.X, dimension.Y), 0.5))
                                Next
                                result = ProfileDrawing.Read(profileDoc, effective, requireRectangularProjection:=True)
                                If result IsNot Nothing AndAlso (Not result.Profile.Certain OrElse result.Marks.Count < 2 OrElse
                                    Not result.Profile.Flanges.All(Function(f) measuredValues.Any(Function(v) Math.Abs(f.Length - v) <= 0.2)) OrElse
                                    Not measuredValues.Contains(result.PartLength) OrElse result.Notes.Any(Function(note) note.Contains("jäid laotusest välja", StringComparison.Ordinal))) Then result = Nothing
                            Catch ex As InvalidDataException
                                Continue For
                            End Try
                        End If
                        If result IsNot Nothing Then
                            If result.Marks.Count > 0 Then
                                effective.Radii.AddRange(result.Marks.Select(Function(m) m.Radius).Distinct().OrderBy(Function(r) r))
                                result.Notes.Add("Siseraadiused on mõõdetud PDF-i lõikevaatest. Vaata enne salvestamist materjali, tööriistu ja painde suunda.")
                            End If
                            Dim fileMaterials = DrawingMaterial.Tokens(System.IO.Path.GetFileNameWithoutExtension(path))
                            If effective.MaterialToken <> "" AndAlso fileMaterials.Any(Function(t) DrawingMaterial.TableName(t) <> DrawingMaterial.TableName(effective.MaterialToken)) Then
                                result.Notes.Add("Failinime ja joonise materjalitähised erinevad. Aluseks on joonise nurgatempel (" & effective.MaterialToken & ").")
                            End If
                            facts = effective
                            Return result
                        End If
                    Next
                Next
            Next
        End Using
        Return Nothing
    End Function

    Private Function Number(value As String) As Double
        Dim result As Double
        Return If(Double.TryParse(value.Replace(",", "."), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, result), result, Double.NaN)
    End Function

    Private Structure Dimension
        Public X As Double, Y As Double, PaperLength As Double, Value As Double
        Public Horizontal As Boolean
        Public ReadOnly Property Scale As Double
            Get
                Return Value / PaperLength
            End Get
        End Property
    End Structure

    Private Function Measurements(drawing As VectorDrawing) As List(Of Dimension)
        Dim nums = drawing.DimensionTexts.Where(Function(t) Regex.IsMatch(t.Value, "^[0-9.,]+$")).ToList()
        Dim result As New List(Of Dimension)
        For Each line In drawing.DimensionLines
            Dim dx = Math.Abs(line.X2 - line.X1), dy = Math.Abs(line.Y2 - line.Y1)
            Dim horizontal = dy < 0.025 AndAlso dx > 0.18
            If Not horizontal AndAlso Not (dx < 0.025 AndAlso dy > 0.18) Then Continue For
            Dim length = If(horizontal, dx, dy)
            Dim x = (line.X1 + line.X2) / 2, y = (line.Y1 + line.Y2) / 2
            Dim center = If(horizontal, x, y), axis = If(horizontal, y, x)
            Dim near = nums.Select(Function(t) (Along:=If(horizontal, t.X, t.Y), Off:=If(horizontal, t.Y, t.X) - axis, t.Value)).
                Where(Function(n) Math.Abs(n.Off) >= 0.2 AndAlso Math.Abs(n.Off) <= 5 AndAlso Math.Abs(n.Along - center) <= Math.Max(5, 0.3 * length)).ToList()
            For Each start In near
                Dim band = near.Where(Function(n) Math.Abs(n.Off - start.Off) < 0.37).OrderBy(Function(n) n.Along).ToList()
                Dim first = band.IndexOf(start), last = first
                While first > 0 AndAlso band(first).Along - band(first - 1).Along <= 1.8
                    first -= 1
                End While
                While last < band.Count - 1 AndAlso band(last + 1).Along - band(last).Along <= 1.8
                    last += 1
                End While
                Dim mid = (band(first).Along + band(last).Along) / 2
                If Math.Abs(mid - center) > Math.Max(1.1, 0.15 * length) Then Continue For
                Dim chunks = band.Skip(first).Take(last - first + 1).Select(Function(n) n.Value).ToArray()
                For Each raw In {String.Concat(chunks), String.Concat(chunks.Reverse())}.Distinct()
                    Dim value = Number(raw)
                    If Not Double.IsFinite(value) OrElse value < 1 OrElse value > 15000 OrElse value / length < 0.5 OrElse value / length > 100 Then Continue For
                    If result.Any(Function(d) d.Horizontal = horizontal AndAlso Math.Abs(d.X - x) < 0.05 AndAlso Math.Abs(d.Y - y) < 0.05 AndAlso Math.Abs(d.Value - value) < 0.01) Then Continue For
                    result.Add(New Dimension With {.X = x, .Y = y, .PaperLength = length, .Value = value, .Horizontal = horizontal})
                Next
            Next
        Next
        Return result
    End Function

    Private Function RestoreCurves(drawing As VectorDrawing, Optional gauge As Double = 0) As DxfDocument
        Dim document = drawing.ToDxf(False)
        Dim lines = document.Entities.Lines.ToList()
        Dim unique As New Dictionary(Of (Double, Double, Double, Double), Line)
        Dim adjacent As New Dictionary(Of (Double, Double), List(Of (Double, Double)))
        For Each edge In lines
            Dim a = Endpoint(edge.StartPoint), b = Endpoint(edge.EndPoint)
            If a.Equals(b) Then Continue For
            Dim key = EdgeKey(a, b)
            If Not unique.TryAdd(key, edge) Then Continue For
            If Not adjacent.ContainsKey(a) Then adjacent(a) = New List(Of (Double, Double))
            If Not adjacent.ContainsKey(b) Then adjacent(b) = New List(Of (Double, Double))
            adjacent(a).Add(b) : adjacent(b).Add(a)
        Next
        Dim visited As New HashSet(Of (Double, Double, Double, Double))
        For Each start In adjacent.Keys.OrderBy(Function(p) If(adjacent(p).Count = 2, 1, 0))
            For Each neighbour In adjacent(start)
                Dim key = EdgeKey(start, neighbour)
                If Not visited.Add(key) Then Continue For
                Dim points As New List(Of (X As Double, Y As Double)) From {start, neighbour}
                Dim traversed As New List(Of Line) From {unique(key)}
                Dim previous = start, current = neighbour
                While Not current.Equals(start) AndAlso adjacent(current).Count = 2
                    Dim following = adjacent(current).First(Function(p) Not p.Equals(previous))
                    key = EdgeKey(current, following)
                    If Not visited.Add(key) Then Exit While
                    points.Add(following)
                    traversed.Add(unique(key))
                    previous = current : current = following
                End While
                If current.Equals(start) AndAlso points.Count >= 9 Then
                    Dim circle = RasterVectorizer.FitCircle(points.Take(points.Count - 1).ToList(), 0.008, 0.035)
                    If circle.HasValue Then
                        For Each item In traversed
                            document.Entities.Remove(item)
                        Next
                        document.Entities.Add(New Circle(New Vector2(circle.Value.X, circle.Value.Y), circle.Value.R))
                        Continue For
                    End If
                End If
                If gauge > 0 Then RestoreArcs(document, points, traversed)
            Next
        Next
        If gauge > 0 Then AlignBendArcs(document, gauge)
        Return document
    End Function

    ' PDF-i punktid on ümardatud. Sisemise ja välimise kaare vahe peab vastama nurgatempli paksusele.
    Private Sub AlignBendArcs(document As DxfDocument, gauge As Double)
        Dim arcs = document.Entities.Arcs.ToList()
        Dim lines = document.Entities.Lines.ToList()
        For Each inner In arcs
            Dim candidates = arcs.Where(Function(outer) outer.Radius > inner.Radius AndAlso
                Math.Abs(outer.Radius - inner.Radius - gauge) <= Math.Max(0.055, 0.04 * gauge) AndAlso
                Vector3.Distance(inner.Center, outer.Center) <= 0.025 AndAlso
                AngleGap(inner.StartAngle, outer.StartAngle) < 1 AndAlso AngleGap(inner.EndAngle, outer.EndAngle) < 1).ToList()
            If candidates.Count <> 1 Then Continue For
            Dim reference = candidates(0)
            Dim radius = reference.Radius - gauge
            If radius <= 0 Then Continue For
            For Each arc In {inner, reference}
                For Each angle In {arc.StartAngle, arc.EndAngle}
                    Dim a = angle * Math.PI / 180
                    Dim direction As New Vector3(Math.Cos(a), Math.Sin(a), 0)
                    Dim oldPoint = arc.Center + arc.Radius * direction
                    Dim correctedPoint = reference.Center + If(arc Is inner, radius, reference.Radius) * direction
                    For Each edge In lines
                        If Vector3.Distance(edge.StartPoint, oldPoint) <= 0.055 Then edge.StartPoint = correctedPoint
                        If Vector3.Distance(edge.EndPoint, oldPoint) <= 0.055 Then edge.EndPoint = correctedPoint
                    Next
                Next
            Next
            inner.Center = reference.Center
            inner.Radius = radius
        Next
    End Sub

    Private Function AngleGap(a As Double, b As Double) As Double
        Dim gap = Math.Abs(a - b) Mod 360
        Return Math.Min(gap, 360 - gap)
    End Function

    ' Paindekaar peab ühendama kaht puutujat. Üksikutele kõveratele, millel puutujad puuduvad, kaart ei oletata.
    Private Sub RestoreArcs(document As DxfDocument, points As List(Of (X As Double, Y As Double)), edges As List(Of Line))
        Dim closed = points(0).Equals(points(points.Count - 1))
        If closed Then
            Dim seam = Enumerable.Range(0, edges.Count).OrderByDescending(Function(i) (points(i + 1).X - points(i).X) ^ 2 + (points(i + 1).Y - points(i).Y) ^ 2).First()
            edges = edges.Skip(seam).Concat(edges.Take(seam)).ToList()
            points = points.Skip(seam).Take(edges.Count - seam).Concat(points.Take(seam + 1)).ToList()
        End If
        Dim start = If(closed, 0, 1)
        While start + 3 <= points.Count - If(closed, 1, 2)
            Dim previous = points(If(start = 0, points.Count - 2, start - 1))
            Dim a = points(start)
            Dim ux = a.X - previous.X, uy = a.Y - previous.Y
            Dim before = Math.Sqrt(ux * ux + uy * uy)
            Dim best As Arc = Nothing, finish = start, maxChord = 0.0
            For last = start + 1 To Math.Min(points.Count - If(closed, 1, 2), start + 20)
                Dim c = points(last), prior = points(last - 1)
                maxChord = Math.Max(maxChord, Math.Sqrt((c.X - prior.X) ^ 2 + (c.Y - prior.Y) ^ 2))
                If maxChord > before * 0.75 Then Exit For
                If last < start + 3 Then Continue For
                Dim following = points(If(last = points.Count - 1, 1, last + 1))
                Dim vx = following.X - c.X, vy = following.Y - c.Y
                Dim after = Math.Sqrt(vx * vx + vy * vy)
                If maxChord > after * 0.75 Then Continue For
                Dim cross = ux * vy - uy * vx
                Dim sweep = Math.Atan2(cross, ux * vx + uy * vy)
                If Math.Abs(sweep) < 0.35 OrElse Math.Abs(sweep) > Math.PI - 0.03 Then Continue For
                Dim offset = ((c.X - a.X) * vx + (c.Y - a.Y) * vy) / cross
                Dim x = a.X - uy * offset, y = a.Y + ux * offset
                Dim radius = Math.Abs(offset) * before
                If radius < 0.08 OrElse radius > 20 Then Continue For
                Dim tolerance = Math.Min(0.065, 0.04 + radius * 0.017)
                Dim a0 = Math.Atan2(a.Y - y, a.X - x), a1 = a0 + sweep
                Dim valid = True, angleBefore = 0.0
                For j = start + 1 To last
                    Dim q = points(j)
                    Dim angle = (Math.Atan2(q.Y - y, q.X - x) - a0) * Math.Sign(sweep)
                    If angle < -Math.PI Then angle += 2 * Math.PI
                    If angle <= angleBefore OrElse angle > Math.Abs(sweep) + 0.08 OrElse
                       Math.Abs(Math.Sqrt((q.X - x) ^ 2 + (q.Y - y) ^ 2) - radius) > tolerance Then
                        valid = False
                        Exit For
                    End If
                    angleBefore = angle
                Next
                If Not valid Then Continue For
                best = New Arc(New Vector2(x, y), radius, If(sweep > 0, a0, a1) * 180 / Math.PI, If(sweep > 0, a1, a0) * 180 / Math.PI)
                finish = last
                Exit For
            Next
            If best Is Nothing Then
                start += 1
                Continue While
            End If
            For j = start To finish - 1
                document.Entities.Remove(edges(j))
            Next
            document.Entities.Add(best)
            start = finish
        End While
    End Sub

    Private Function Endpoint(point As Vector3) As (Double, Double)
        Return (Math.Round(point.X, 2), Math.Round(point.Y, 2))
    End Function

    Private Function EdgeKey(a As (X As Double, Y As Double), b As (X As Double, Y As Double)) As (Double, Double, Double, Double)
        If a.X > b.X OrElse (a.X = b.X AndAlso a.Y > b.Y) Then Return (b.X, b.Y, a.X, a.Y)
        Return (a.X, a.Y, b.X, b.Y)
    End Function

    Private Function ReadPlate(document As DxfDocument, facts As DrawingFacts, dimensions As List(Of Dimension)) As ProfileDrawingResult
        Dim horizontal = dimensions.Where(Function(d) d.Horizontal).ToList()
        Dim vertical = dimensions.Where(Function(d) Not d.Horizontal).ToList()
        If horizontal.Count = 0 OrElse vertical.Count = 0 Then Return Nothing
        Dim segments = BendProfileDetector.Segments(document)
        Dim candidates As New List(Of ProfileDrawingResult)
        For Each h In horizontal
            For Each v In vertical
                If h.Value <= facts.Thickness * 2 OrElse v.Value <= facts.Thickness * 2 Then Continue For
                Dim x0 = h.X - h.PaperLength / 2, y0 = v.Y - v.PaperLength / 2
                Dim x1 = x0 + h.PaperLength, y1 = y0 + v.PaperLength
                If Math.Min(Math.Abs(h.Y - y0), Math.Abs(h.Y - y1)) > 14 OrElse Math.Min(Math.Abs(v.X - x0), Math.Abs(v.X - x1)) > 14 Then Continue For
                Dim region As New DxfDocument
                Dim inside = Function(x As Double, y As Double) x >= x0 - 0.25 AndAlso x <= x1 + 0.25 AndAlso y >= y0 - 0.25 AndAlso y <= y1 + 0.25
                If segments.Any(Function(edge) edge.IsArc AndAlso inside(edge.X1, edge.Y1) AndAlso inside(edge.X2, edge.Y2)) Then Continue For
                For Each edge In segments
                    If edge.IsArc OrElse Not inside(edge.X1, edge.Y1) OrElse Not inside(edge.X2, edge.Y2) Then Continue For
                    region.Entities.Add(New Line(New Vector2((edge.X1 - x0) * h.Scale, (edge.Y1 - y0) * v.Scale), New Vector2((edge.X2 - x0) * h.Scale, (edge.Y2 - y0) * v.Scale)))
                Next
                For Each circle In document.Entities.Circles
                    Dim p = circle.Center, r = circle.Radius
                    If Not inside(p.X - r, p.Y - r) OrElse Not inside(p.X + r, p.Y + r) Then Continue For
                    Dim diameter = r * (h.Scale + v.Scale)
                    Dim nominal = facts.HoleDiameters.Where(Function(d) Math.Abs(d - diameter) <= Math.Max(0.05, 0.005 * diameter)).Distinct().ToList()
                    If nominal.Count = 1 Then diameter = nominal(0)
                    region.Entities.Add(New Circle(New Vector2((p.X - x0) * h.Scale, (p.Y - y0) * v.Scale), diameter / 2))
                Next
                If region.Entities.Lines.Count() <> 4 Then Continue For
                ' Eraldi õhuke ristkülik kinnitab, et põhipilt on plaadi tasapind, mitte painutatud profiili projektsioon.
                If Not PlateSide(segments, h, v, facts.Thickness) Then Continue For
                Try
                    Dim blank = FlatBlank.FromDocument(region)
                    If Math.Abs(blank.BoxLength - Math.Max(h.Value, v.Value)) > 0.3 OrElse Math.Abs(blank.BoxWidth - Math.Min(h.Value, v.Value)) > 0.3 Then Continue For
                    candidates.Add(New ProfileDrawingResult With {.Blank = blank, .FlatDocument = region, .PartLength = Math.Max(h.Value, v.Value), .Thickness = facts.Thickness})
                Catch ex As InvalidDataException
                End Try
            Next
        Next
        Dim unique = candidates.GroupBy(Function(p) (Math.Round(p.Blank.BoxLength, 1), Math.Round(p.Blank.BoxWidth, 1), p.Blank.Holes.Count)).ToList()
        If unique.Count <> 1 Then Return Nothing
        Dim result = unique(0).First()
        result.Notes.Add("PDF-i kahest mõõdistatud vaatest leiti tasapinnaline plaat. " & result.Blank.Describe())
        Return result
    End Function

    Private Function PlateSide(segments As List(Of DrawSegment), h As Dimension, v As Dimension, thickness As Double) As Boolean
        For Each line In segments
            If line.IsArc Then Continue For
            Dim dx = Math.Abs(line.X2 - line.X1), dy = Math.Abs(line.Y2 - line.Y1)
            Dim isHorizontal = dy < 0.035 AndAlso Math.Abs(dx - h.PaperLength) <= 0.14 AndAlso Math.Abs((line.X1 + line.X2) / 2 - h.X) <= 0.15
            Dim isVertical = dx < 0.035 AndAlso Math.Abs(dy - v.PaperLength) <= 0.14 AndAlso Math.Abs((line.Y1 + line.Y2) / 2 - v.Y) <= 0.15
            If Not isHorizontal AndAlso Not isVertical Then Continue For
            If isHorizontal AndAlso Math.Abs(line.Y1 - v.Y) < v.PaperLength / 2 + 3 Then Continue For
            If isVertical AndAlso Math.Abs(line.X1 - h.X) < h.PaperLength / 2 + 3 Then Continue For
            Dim expected = thickness / If(isHorizontal, v.Scale, h.Scale)
            If segments.Any(Function(edge) Not edge.IsArc AndAlso If(isHorizontal,
                Math.Abs(edge.X1 - edge.X2) <= 0.04 AndAlso Math.Abs(Math.Abs(edge.Y2 - edge.Y1) - expected) <= 0.13 AndAlso
                    Math.Min(Math.Abs(edge.X1 - line.X1), Math.Abs(edge.X1 - line.X2)) <= 0.08 AndAlso Math.Min(Math.Abs(edge.Y1 - line.Y1), Math.Abs(edge.Y2 - line.Y1)) <= 0.08,
                Math.Abs(edge.Y1 - edge.Y2) <= 0.04 AndAlso Math.Abs(Math.Abs(edge.X2 - edge.X1) - expected) <= 0.13 AndAlso
                    Math.Min(Math.Abs(edge.Y1 - line.Y1), Math.Abs(edge.Y1 - line.Y2)) <= 0.08 AndAlso Math.Min(Math.Abs(edge.X1 - line.X1), Math.Abs(edge.X2 - line.X1)) <= 0.08)) Then Return True
        Next
        Return False
    End Function
End Module
