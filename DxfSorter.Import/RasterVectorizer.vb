' Rasterpilt (JPG/PNG/skaneeritud PDF) → suletud kontuurid. Puhas .NET: lävi (Otsu või käsitsi), müra eemaldamine,
' piirkondade märgistamine, piiri jälgimine (välispiir + augud), Douglas–Peucker lihtsustamine, ringi tuvastus.
' Tulemus on millimeetrites: pikslite ja mm suhe tuleb mõõtkavast (DPI, teadaolev laius või kaks punkti).
Public Class RasterOptions
    ' Lävi 0–255; Nothing = Otsu automaatne.
    Public Property Threshold As Integer?
    ' Tume = materjal (joonis valgel paberil: joon on tume). False: hele = materjal.
    Public Property DarkIsMaterial As Boolean = True
    ' Müra: alla selle piksliarvuga piirkonnad kaovad.
    Public Property MinRegionPixels As Integer = 30
    ' Lihtsustuse hälve pikslites (1.0 = üks piksel).
    Public Property SimplifyPixels As Double = 1.0
    ' Avamine/sulgemine (0 = ei tee): eemaldab üksikud pikslid ja sulgeb pisikesed augud joonte vahel.
    Public Property MorphologyRadius As Integer = 1
    ' Mitu mm on üks piksel.
    Public Property MillimetresPerPixel As Double = 0.1
    ' Ring, mille punktid on keskmisest raadiusest alla selle osa kaugusel, läheb CIRCLE-ks.
    Public Property CircleTolerance As Double = 0.04
    ' Pildi suurim külg pikslites, millest suurem vähendatakse.
    Public Property MaxSide As Integer = 3000
    ' Jooniste puhul: materjal on jooneks joonistatud kontuuri sisemus (täidetud ala leitakse joontest),
    ' mitte joon ise. True = täida suletud joonte sisemus enne kontuuride leidmist.
    Public Property FillOutlines As Boolean = True
    ' Väikseim auk (mm², alla selle jäetakse ära — nt tekst detaili sees).
    Public Property MinHoleAreaMm As Double = 1.0
End Class

Public Class RasterPolygon
    Public Property Points As List(Of (X As Double, Y As Double))
    Public Property Holes As New List(Of List(Of (X As Double, Y As Double)))
    Public Property AreaPixels As Integer
    ' Kui väliskontuur või auk on ring: keskpunkt ja raadius mm; muidu Nothing.
    Public Property Circle As (X As Double, Y As Double, R As Double)?
    Public Property HoleCircles As New List(Of (X As Double, Y As Double, R As Double)?)
End Class

Public Class RasterResult
    Public Property Polygons As New List(Of RasterPolygon)
    Public Property Threshold As Integer
    Public Property Width As Integer
    Public Property Height As Integer
    Public Property Scale As Integer = 1
    Public Property Notes As New List(Of String)
    Public Property MillimetresPerPixel As Double

    ' Kõigi kontuuride ümbris mm.
    Public Function Bounds() As (MinX As Double, MinY As Double, MaxX As Double, MaxY As Double)?
        Dim all = Polygons.SelectMany(Function(p) p.Points).ToList()
        If all.Count = 0 Then Return Nothing
        Return (all.Min(Function(p) p.X), all.Min(Function(p) p.Y), all.Max(Function(p) p.X), all.Max(Function(p) p.Y))
    End Function

    ' Korrutab kõik koordinaadid teguriga (mõõtkava muutmine pärast vektoriseerimist, nt teadaoleva laiuse järgi).
    Public Sub ScaleBy(factor As Double)
        If Not (factor > 0) OrElse Not Double.IsFinite(factor) Then Throw New ArgumentException("Mõõtkava tegur peab olema positiivne.")
        For Each polygon In Polygons
            polygon.Points = polygon.Points.Select(Function(p) (p.X * factor, p.Y * factor)).ToList()
            polygon.Holes = polygon.Holes.Select(Function(h) h.Select(Function(p) (p.X * factor, p.Y * factor)).ToList()).ToList()
            If polygon.Circle.HasValue Then polygon.Circle = (polygon.Circle.Value.X * factor, polygon.Circle.Value.Y * factor, polygon.Circle.Value.R * factor)
            polygon.HoleCircles = polygon.HoleCircles.Select(Function(c) If(c.HasValue, CType((c.Value.X * factor, c.Value.Y * factor, c.Value.R * factor), (X As Double, Y As Double, R As Double)?), Nothing)).ToList()
        Next
        MillimetresPerPixel *= factor
    End Sub

    ' Mõõtkava nii, et kontuuride kogulaius oleks widthMm.
    Public Sub ScaleToWidth(widthMm As Double)
        Dim b = Bounds()
        If b Is Nothing OrElse Not (b.Value.MaxX - b.Value.MinX > 0) Then Return
        ScaleBy(widthMm / (b.Value.MaxX - b.Value.MinX))
    End Sub
End Class

Public Module RasterVectorizer

    ' Otsu lävi: jagab histogrammi kaheks klassiks suurima klassidevahelise hajuvusega.
    Public Function OtsuThreshold(image As GrayImage) As Integer
        Dim histogram(255) As Long
        For Each p In image.Pixels : histogram(p) += 1 : Next
        Dim total = CLng(image.Pixels.Length)
        Dim sum = 0.0
        For i = 0 To 255 : sum += i * CDbl(histogram(i)) : Next
        ' Lävi t: tumedad on pikslid <= t. Kui mitu t annab sama parima tulemuse (puhas must-valge pilt), võetakse vahemiku keskmine.
        Dim sumB = 0.0, wB = 0L, best = -1.0, first = 128, last = 128
        For t = 0 To 255
            wB += histogram(t)
            If wB = 0 Then Continue For
            Dim wF = total - wB
            If wF = 0 Then Exit For
            sumB += t * CDbl(histogram(t))
            Dim mB = sumB / wB, mF = (sum - sumB) / wF
            Dim between = wB * CDbl(wF) * (mB - mF) * (mB - mF)
            If between > best * (1 + 1e-9) Then
                best = between : first = t : last = t
            ElseIf between >= best * (1 - 1e-9) Then
                last = t
            End If
        Next
        Return (first + last) \ 2
    End Function

    ' Põhitee: pilt → polügoonid (mm).
    ' FillOutlines = True (joonis): tumedad jooned on kontuurid; joonekomponentide sisalduvus annab detaili (paarisarvuline sügavus)
    ' ja augud (paaritu sügavus); lahtised kriipsud ja tekst jäetakse ära. FillOutlines = False (täidetud kujund): tume ala on materjal,
    ' heledad alad selle sees on augud.
    Public Function Vectorize(source As GrayImage, options As RasterOptions) As RasterResult
        Dim result As New RasterResult
        Dim factor = source.DownscaleFactor(options.MaxSide)
        Dim image = source.Downscale(factor)
        result.Scale = factor
        result.Width = image.Width : result.Height = image.Height
        If factor > 1 Then result.Notes.Add($"Pilt vähendati {factor}× ({source.Width}×{source.Height} → {image.Width}×{image.Height}).")
        Dim threshold = If(options.Threshold, OtsuThreshold(image))
        result.Threshold = threshold
        Dim w = image.Width, h = image.Height
        Dim mask = Binarize(image, threshold, options.DarkIsMaterial)
        If options.MorphologyRadius > 0 Then mask = Close(mask, w, h, options.MorphologyRadius)
        Dim mmPerPixel = options.MillimetresPerPixel * factor
        result.MillimetresPerPixel = mmPerPixel
        Dim toMm = Function(pts As List(Of (X As Double, Y As Double))) pts.Select(Function(p) (p.X * mmPerPixel, (h - p.Y) * mmPerPixel)).ToList()
        Dim components = LabelRegions(mask, w, h, options.MinRegionPixels)
        Dim minHolePixels = CInt(Math.Ceiling(options.MinHoleAreaMm / (mmPerPixel * mmPerPixel)))

        If Not options.FillOutlines Then
            For Each region In components
                Dim polygon As New RasterPolygon With {.AreaPixels = region.Pixels}
                polygon.Points = toMm(Simplify(TraceBoundary(region.Mask, w, h, region.StartX, region.StartY, False), options.SimplifyPixels))
                polygon.Circle = FitCircle(polygon.Points, options.CircleTolerance, 1.5 * mmPerPixel)
                For Each hole In FindHoles(region.Mask, w, h, Math.Max(1, minHolePixels))
                    Dim pts = toMm(Simplify(TraceBoundary(hole.Mask, w, h, hole.StartX, hole.StartY, False), options.SimplifyPixels))
                    If pts.Count >= 3 Then polygon.Holes.Add(pts) : polygon.HoleCircles.Add(FitCircle(pts, options.CircleTolerance, 1.5 * mmPerPixel))
                Next
                If polygon.Points.Count >= 3 Then result.Polygons.Add(polygon)
            Next
            result.Polygons.Sort(Function(a, b) b.AreaPixels.CompareTo(a.AreaPixels))
            Return result
        End If

        ' Joonis: komponentide sisalduvuspuu. Komponendi "täidetud mask" = komponent + tema sees olev taust.
        Dim n = components.Count
        Dim filled As Boolean()() = New Boolean(Math.Max(n - 1, 0))() {}
        Dim filledCount(n - 1) As Integer
        Dim boxes(n - 1) As (MinX As Integer, MinY As Integer, MaxX As Integer, MaxY As Integer)
        For i = 0 To n - 1
            boxes(i) = BoundsOf(components(i).Mask, w, h)
            filled(i) = FillEnclosed(components(i).Mask, w, h)
            filledCount(i) = filled(i).Count(Function(b) b)
        Next
        ' Vanem = väikseim komponent, mille täidetud maskis on selle komponendi alguspiksel.
        Dim parent(n - 1) As Integer
        For i = 0 To n - 1
            parent(i) = -1
            Dim best = Integer.MaxValue
            For j = 0 To n - 1
                If j = i OrElse filledCount(j) <= components(i).Pixels Then Continue For
                If boxes(i).MinX < boxes(j).MinX OrElse boxes(i).MaxX > boxes(j).MaxX OrElse boxes(i).MinY < boxes(j).MinY OrElse boxes(i).MaxY > boxes(j).MaxY Then Continue For
                If filled(j)(components(i).StartY * w + components(i).StartX) AndAlso Not components(j).Mask(components(i).StartY * w + components(i).StartX) AndAlso filledCount(j) < best Then
                    best = filledCount(j) : parent(i) = j
                End If
            Next
        Next
        Dim depth(n - 1) As Integer
        For i = 0 To n - 1
            Dim d = 0, k = parent(i)
            While k >= 0 AndAlso d < n : d += 1 : k = parent(k) : End While
            depth(i) = d
        Next
        ' Joone laius pikslites: sisemusega komponentidel pikslid / välispiiri pikkus (mediaan); ilma selleta 2.
        Dim outlines As List(Of (X As Double, Y As Double))() = New List(Of (X As Double, Y As Double))(Math.Max(n - 1, 0)) {}
        Dim widths As New List(Of Double)
        For i = 0 To n - 1
            outlines(i) = TraceBoundary(components(i).Mask, w, h, components(i).StartX, components(i).StartY, False)
            If filledCount(i) > components(i).Pixels * 1.3 Then
                Dim length = 0.0
                For k = 0 To outlines(i).Count - 1
                    Dim a = outlines(i)(k), b = outlines(i)((k + 1) Mod outlines(i).Count)
                    length += Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y)
                Next
                If length > 0 Then widths.Add(components(i).Pixels / length)
            End If
        Next
        widths.Sort()
        Dim lineWidth = If(widths.Count = 0, 2.0, widths(widths.Count \ 2))
        ' Kriips või tekst: ilma sisemuseta ja kas hõre ümbrises (ei ole täidetud kujund) või joone laiusega (mõõtjoon, tähe kriips).
        Dim isStroke = Function(i As Integer) As Boolean
                           Dim hasInterior = filledCount(i) > components(i).Pixels * 1.3
                           If hasInterior Then Return False
                           Dim minSide = Math.Min(boxes(i).MaxX - boxes(i).MinX + 1, boxes(i).MaxY - boxes(i).MinY + 1)
                           Dim boxArea = CDbl(boxes(i).MaxX - boxes(i).MinX + 1) * (boxes(i).MaxY - boxes(i).MinY + 1)
                           Return components(i).Pixels < 0.5 * boxArea OrElse minSide <= 2 * lineWidth + 1
                       End Function
        Dim skippedStrokes = 0
        For i = 0 To n - 1
            If depth(i) Mod 2 <> 0 Then Continue For
            If isStroke(i) Then skippedStrokes += 1 : Continue For
            Dim polygon As New RasterPolygon With {.AreaPixels = filledCount(i)}
            polygon.Points = toMm(Simplify(outlines(i), options.SimplifyPixels))
            polygon.Circle = FitCircle(polygon.Points, options.CircleTolerance, 1.5 * mmPerPixel)
            For j = 0 To n - 1
                If parent(j) <> i Then Continue For
                If isStroke(j) Then skippedStrokes += 1 : Continue For
                If filledCount(j) < minHolePixels Then Continue For
                Dim pts = toMm(Simplify(outlines(j), options.SimplifyPixels))
                If pts.Count >= 3 Then polygon.Holes.Add(pts) : polygon.HoleCircles.Add(FitCircle(pts, options.CircleTolerance, 1.5 * mmPerPixel))
            Next
            If polygon.Points.Count >= 3 Then result.Polygons.Add(polygon)
        Next
        If skippedStrokes > 0 Then result.Notes.Add($"Jäeti ära {skippedStrokes} lahtist kriipsu või teksti.")
        result.Polygons.Sort(Function(a, b) b.AreaPixels.CompareTo(a.AreaPixels))
        Return result
    End Function

    Private Function BoundsOf(mask As Boolean(), w As Integer, h As Integer) As (MinX As Integer, MinY As Integer, MaxX As Integer, MaxY As Integer)
        Dim minX = w, minY = h, maxX = -1, maxY = -1
        For y = 0 To h - 1
            For x = 0 To w - 1
                If mask(y * w + x) Then
                    If x < minX Then minX = x
                    If x > maxX Then maxX = x
                    If y < minY Then minY = y
                    If y > maxY Then maxY = y
                End If
            Next
        Next
        Return (minX, minY, maxX, maxY)
    End Function

    Friend Function Binarize(image As GrayImage, threshold As Integer, darkIsMaterial As Boolean) As Boolean()
        Dim mask(image.Pixels.Length - 1) As Boolean
        For i = 0 To mask.Length - 1
            mask(i) = If(darkIsMaterial, image.Pixels(i) <= threshold, image.Pixels(i) > threshold)
        Next
        Return mask
    End Function

    Private Function Dilate(mask As Boolean(), w As Integer, h As Integer, r As Integer) As Boolean()
        Dim result(mask.Length - 1) As Boolean
        For y = 0 To h - 1
            For x = 0 To w - 1
                If Not mask(y * w + x) Then Continue For
                For dy = -r To r
                    Dim yy = y + dy
                    If yy < 0 OrElse yy >= h Then Continue For
                    For dx = -r To r
                        Dim xx = x + dx
                        If xx >= 0 AndAlso xx < w Then result(yy * w + xx) = True
                    Next
                Next
            Next
        Next
        Return result
    End Function

    Private Function Erode(mask As Boolean(), w As Integer, h As Integer, r As Integer) As Boolean()
        Dim inverse = mask.Select(Function(b) Not b).ToArray()
        Return Dilate(inverse, w, h, r).Select(Function(b) Not b).ToArray()
    End Function

    ' Sulgemine: paisutus + söövitus — sulgeb katkendlikud jooned ja pisiaugud.
    Friend Function Close(mask As Boolean(), w As Integer, h As Integer, r As Integer) As Boolean()
        Return Erode(Dilate(mask, w, h, r), w, h, r)
    End Function

    ' Täidab kõik taustaalad, mis ei ulatu pildi servani (= suletud joone sisemus).
    Friend Function FillEnclosed(mask As Boolean(), w As Integer, h As Integer) As Boolean()
        Dim outside(mask.Length - 1) As Boolean
        Dim stack As New Stack(Of Integer)
        For x = 0 To w - 1
            If Not mask(x) Then stack.Push(x)
            If Not mask((h - 1) * w + x) Then stack.Push((h - 1) * w + x)
        Next
        For y = 0 To h - 1
            If Not mask(y * w) Then stack.Push(y * w)
            If Not mask(y * w + w - 1) Then stack.Push(y * w + w - 1)
        Next
        While stack.Count > 0
            Dim i = stack.Pop()
            If outside(i) OrElse mask(i) Then Continue While
            outside(i) = True
            Dim x = i Mod w, y = i \ w
            If x > 0 Then stack.Push(i - 1)
            If x < w - 1 Then stack.Push(i + 1)
            If y > 0 Then stack.Push(i - w)
            If y < h - 1 Then stack.Push(i + w)
        End While
        Dim result(mask.Length - 1) As Boolean
        For i = 0 To mask.Length - 1 : result(i) = Not outside(i) : Next
        Return result
    End Function

    Friend Structure Region
        Public Mask As Boolean()
        Public Pixels As Integer
        Public StartX As Integer
        Public StartY As Integer
    End Structure

    ' 4-ühenduse piirkonnad; iga piirkond saab oma maski (piiri jälgimiseks). Väiksemad kui minPixels jäetakse ära.
    Friend Function LabelRegions(mask As Boolean(), w As Integer, h As Integer, minPixels As Integer) As List(Of Region)
        Dim regions As New List(Of Region)
        Dim seen(mask.Length - 1) As Boolean
        Dim stack As New Stack(Of Integer)
        For start = 0 To mask.Length - 1
            If Not mask(start) OrElse seen(start) Then Continue For
            Dim members As New List(Of Integer)
            stack.Push(start) : seen(start) = True
            While stack.Count > 0
                Dim i = stack.Pop()
                members.Add(i)
                Dim x = i Mod w, y = i \ w
                If x > 0 AndAlso mask(i - 1) AndAlso Not seen(i - 1) Then seen(i - 1) = True : stack.Push(i - 1)
                If x < w - 1 AndAlso mask(i + 1) AndAlso Not seen(i + 1) Then seen(i + 1) = True : stack.Push(i + 1)
                If y > 0 AndAlso mask(i - w) AndAlso Not seen(i - w) Then seen(i - w) = True : stack.Push(i - w)
                If y < h - 1 AndAlso mask(i + w) AndAlso Not seen(i + w) Then seen(i + w) = True : stack.Push(i + w)
            End While
            If members.Count < minPixels Then Continue For
            Dim own(mask.Length - 1) As Boolean
            For Each m In members : own(m) = True : Next
            regions.Add(New Region With {.Mask = own, .Pixels = members.Count, .StartX = start Mod w, .StartY = start \ w})
        Next
        Return regions
    End Function

    ' Augud: piirkonna sees olevad taustaalad, mis ei ulatu pildi servani.
    Friend Function FindHoles(region As Boolean(), w As Integer, h As Integer, minPixels As Integer) As List(Of Region)
        Dim filled = FillEnclosed(region, w, h)
        Dim holes(region.Length - 1) As Boolean
        For i = 0 To region.Length - 1 : holes(i) = filled(i) AndAlso Not region(i) : Next
        Return LabelRegions(holes, w, h, minPixels)
    End Function

    ' Piiri jälgimine piksli servi mööda (crack following): tulemus on pikslite servade nurgapunktid, alustades
    ' piirkonna ülemisest vasakust pikslist, päripäeva. Annab alati suletud kontuuri ilma enesekatketa.
    Friend Function TraceBoundary(mask As Boolean(), w As Integer, h As Integer, startX As Integer, startY As Integer, dummy As Boolean) As List(Of (X As Double, Y As Double))
        Dim inside = Function(x As Integer, y As Integer) x >= 0 AndAlso x < w AndAlso y >= 0 AndAlso y < h AndAlso mask(y * w + x)
        ' Vertex (vx, vy) on piksli nurk; liigume suunas d: 0 = paremale, 1 = alla, 2 = vasakule, 3 = üles.
        ' Alguspunkt: piksli (startX, startY) ülemine vasak nurk, suund paremale (piksel on paremal-all).
        Dim points As New List(Of (X As Double, Y As Double))
        Dim vx = startX, vy = startY, d = 0
        Dim sx = vx, sy = vy, sd = d
        Dim guard = 0
        Do
            points.Add((vx, vy))
            ' Liigu ühe serva võrra
            Select Case d
                Case 0 : vx += 1
                Case 1 : vy += 1
                Case 2 : vx -= 1
                Case 3 : vy -= 1
            End Select
            ' Uues tipus otsusta suund: piirkond peab jääma paremale käele (päripäeva pildikoordinaatides, y alla).
            ' Pikslid tipu ümber: vasak-üles (vx-1,vy-1), parem-üles (vx,vy-1), vasak-alla (vx-1,vy), parem-alla (vx,vy).
            Dim lu = inside(vx - 1, vy - 1), ru = inside(vx, vy - 1), ld = inside(vx - 1, vy), rd = inside(vx, vy)
            ' Ühtne reegel: kui "ees-paremal" piksel on tühi, pööra paremale; kui täis ja "ees-vasakul" tühi, mine otse; muidu pööra vasakule.
            Dim aheadRight As Boolean, aheadLeft As Boolean
            Select Case d
                Case 0 : aheadRight = rd : aheadLeft = ru
                Case 1 : aheadRight = ld : aheadLeft = rd
                Case 2 : aheadRight = lu : aheadLeft = ld
                Case Else : aheadRight = ru : aheadLeft = lu
            End Select
            If Not aheadRight Then
                d = (d + 1) Mod 4
            ElseIf aheadLeft Then
                d = (d + 3) Mod 4
            End If
            guard += 1
            If guard > 4 * mask.Length + 8 Then Exit Do
        Loop Until vx = sx AndAlso vy = sy AndAlso d = sd
        ' Eemalda sirgete keskel olevad punktid
        Return RemoveCollinear(points)
    End Function

    Private Function RemoveCollinear(points As List(Of (X As Double, Y As Double))) As List(Of (X As Double, Y As Double))
        If points.Count < 3 Then Return points
        Dim result As New List(Of (X As Double, Y As Double))
        For i = 0 To points.Count - 1
            Dim prev = points((i - 1 + points.Count) Mod points.Count), cur = points(i), nxt = points((i + 1) Mod points.Count)
            Dim cross = (cur.X - prev.X) * (nxt.Y - cur.Y) - (cur.Y - prev.Y) * (nxt.X - cur.X)
            If Math.Abs(cross) > 1e-9 Then result.Add(cur)
        Next
        Return result
    End Function

    ' Douglas–Peucker suletud kontuurile: jagatakse kaugeima punkti juurest kaheks ja lihtsustatakse mõlemat.
    Public Function Simplify(points As List(Of (X As Double, Y As Double)), tolerance As Double) As List(Of (X As Double, Y As Double))
        If points.Count < 4 OrElse tolerance <= 0 Then Return points
        Dim far = 0
        For i = 1 To points.Count - 1
            If Distance(points(0), points(i)) > Distance(points(0), points(far)) Then far = i
        Next
        Dim a = SimplifyOpen(points.GetRange(0, far + 1), tolerance)
        Dim second = points.GetRange(far, points.Count - far) : second.Add(points(0))
        Dim b = SimplifyOpen(second, tolerance)
        Dim result As New List(Of (X As Double, Y As Double))
        result.AddRange(a)
        result.AddRange(b.Skip(1).Take(b.Count - 2))
        Return result
    End Function

    Private Function SimplifyOpen(points As List(Of (X As Double, Y As Double)), tolerance As Double) As List(Of (X As Double, Y As Double))
        If points.Count < 3 Then Return points
        Dim keep(points.Count - 1) As Boolean
        keep(0) = True : keep(points.Count - 1) = True
        Dim stack As New Stack(Of (Integer, Integer))
        stack.Push((0, points.Count - 1))
        While stack.Count > 0
            Dim seg = stack.Pop()
            Dim first = seg.Item1, last = seg.Item2
            Dim maxDist = 0.0, index = -1
            For i = first + 1 To last - 1
                Dim dist = PointToSegment(points(i), points(first), points(last))
                If dist > maxDist Then maxDist = dist : index = i
            Next
            If index >= 0 AndAlso maxDist > tolerance Then
                keep(index) = True
                stack.Push((first, index)) : stack.Push((index, last))
            End If
        End While
        Return Enumerable.Range(0, points.Count).Where(Function(i) keep(i)).Select(Function(i) points(i)).ToList()
    End Function

    Private Function Distance(a As (X As Double, Y As Double), b As (X As Double, Y As Double)) As Double
        Return Math.Sqrt((a.X - b.X) ^ 2 + (a.Y - b.Y) ^ 2)
    End Function

    Private Function PointToSegment(p As (X As Double, Y As Double), a As (X As Double, Y As Double), b As (X As Double, Y As Double)) As Double
        Dim dx = b.X - a.X, dy = b.Y - a.Y
        Dim len2 = dx * dx + dy * dy
        If len2 = 0 Then Return Distance(p, a)
        Dim t = Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / len2, 0, 1)
        Return Distance(p, (a.X + t * dx, a.Y + t * dy))
    End Function

    ' Ringi sobitus (Kåsa vähimruudud); tagastab ringi, kui kõik punktid on raadiusest max(tolerance·R, absoluteTolerance) kaugusel ja punkte on ≥ 8.
    Public Function FitCircle(points As List(Of (X As Double, Y As Double)), tolerance As Double, Optional absoluteTolerance As Double = 0) As (X As Double, Y As Double, R As Double)?
        If points.Count < 8 Then Return Nothing
        Dim n = points.Count
        Dim sx = 0.0, sy = 0.0, sxx = 0.0, syy = 0.0, sxy = 0.0, sxz = 0.0, syz = 0.0, sz = 0.0
        For Each p In points
            Dim z = p.X * p.X + p.Y * p.Y
            sx += p.X : sy += p.Y : sxx += p.X * p.X : syy += p.Y * p.Y : sxy += p.X * p.Y : sxz += p.X * z : syz += p.Y * z : sz += z
        Next
        ' Lahenda [sxx sxy sx; sxy syy sy; sx sy n] · [a b c] = [sxz syz sz], kus x²+y² = a x + b y + c
        Dim m = {{sxx, sxy, sx}, {sxy, syy, sy}, {sx, sy, CDbl(n)}}
        Dim rhs = {sxz, syz, sz}
        Dim solution = Solve3(m, rhs)
        If solution Is Nothing Then Return Nothing
        Dim cx = solution(0) / 2, cy = solution(1) / 2
        Dim r2 = solution(2) + cx * cx + cy * cy
        If r2 <= 0 Then Return Nothing
        Dim r = Math.Sqrt(r2)
        For Each p In points
            If Math.Abs(Distance(p, (cx, cy)) - r) > Math.Max(tolerance * r, absoluteTolerance) Then Return Nothing
        Next
        ' Nurkade kate: punktid peavad katma kogu ringi (mitte ainult kaare)
        Dim angles = points.Select(Function(p) Math.Atan2(p.Y - cy, p.X - cx)).OrderBy(Function(a) a).ToList()
        Dim maxGap = 2 * Math.PI - (angles(angles.Count - 1) - angles(0))
        For i = 1 To angles.Count - 1 : maxGap = Math.Max(maxGap, angles(i) - angles(i - 1)) : Next
        If maxGap > Math.PI / 2 Then Return Nothing
        Return (cx, cy, r)
    End Function

    Private Function Solve3(m As Double(,), rhs As Double()) As Double()
        Dim a(2, 3) As Double
        For i = 0 To 2
            For j = 0 To 2 : a(i, j) = m(i, j) : Next
            a(i, 3) = rhs(i)
        Next
        For col = 0 To 2
            Dim pivot = col
            For r = col + 1 To 2
                If Math.Abs(a(r, col)) > Math.Abs(a(pivot, col)) Then pivot = r
            Next
            If Math.Abs(a(pivot, col)) < 1e-12 Then Return Nothing
            If pivot <> col Then
                For j = 0 To 3
                    Dim t = a(col, j) : a(col, j) = a(pivot, j) : a(pivot, j) = t
                Next
            End If
            For r = 0 To 2
                If r = col Then Continue For
                Dim f = a(r, col) / a(col, col)
                For j = col To 3 : a(r, j) -= f * a(col, j) : Next
            Next
        Next
        Return {a(0, 3) / a(0, 0), a(1, 3) / a(1, 1), a(2, 3) / a(2, 2)}
    End Function
End Module
