Imports System.Globalization

' Suletud kontuur, mille kohta saab öelda, kas punkt on selle sees (kaared on lähendatud lõikudega).
Friend Class Ring
    Public Poly As Point()
    Public CenterX As Double
    Public CenterY As Double
    Public Radius As Double
    Public Area As Double

    ' Ring (CIRCLE) on kontuur ilma polügoonita.
    Public ReadOnly Property IsCircle As Boolean
        Get
            Return Poly Is Nothing
        End Get
    End Property

    Public Function Contains(p As Point) As Boolean
        If IsCircle Then
            Dim dx = p.X - CenterX, dy = p.Y - CenterY
            Return dx * dx + dy * dy <= Radius * Radius
        End If
        Dim inside = False, j = Poly.Length - 1
        For i = 0 To Poly.Length - 1
            If (Poly(i).Y > p.Y) <> (Poly(j).Y > p.Y) AndAlso p.X < (Poly(j).X - Poly(i).X) * (p.Y - Poly(i).Y) / (Poly(j).Y - Poly(i).Y) + Poly(i).X Then inside = Not inside
            j = i
        Next
        Return inside
    End Function

    ' Punkt kontuuri peal (ringi puhul parempoolseim, muidu esimene tipp).
    Public Function SamplePoint() As Point
        Return If(IsCircle, New Point(CenterX + Radius, CenterY), Poly(0))
    End Function
End Class

' Seob sildid kontuuridega suletud kontuuride pesastuse järgi.
' Sildi punkt -> kontuurid, mille sees ta päriselt on (punkt-polügoonis test, mitte kast), väikseimast suurimani.
' Paarisarvuline sügavus on väliskontuur (detail), paaritu on auk. Kui ümbritseva kontuuri sees on ainult auk-sildiga ring,
' on detail ümbritsev väliskontuur (hoiatusega); kui seos pole kindel, antakse veaolek, mitte kunagi vaikselt vale detail.
Friend Class LabelLinker
    Private ReadOnly groups As List(Of List(Of Entity))
    Private ReadOnly boxes As List(Of Box)
    Private ReadOnly corners As PointGrid
    Private ReadOnly rings As New Dictionary(Of Integer, Ring)
    Private ReadOnly closedCache As New Dictionary(Of Integer, Boolean)
    Private ReadOnly chains As New List(Of List(Of Integer))
    ' Mitu silti on kontuuri materjalis (kontuur on sildi sisim kontuur) ja millised kontuurid on selle kontuuri sees sildiga.
    Private ReadOnly direct As New Dictionary(Of Integer, Integer)
    Private ReadOnly kids As New Dictionary(Of Integer, HashSet(Of Integer))
    Private ReadOnly sheets As New Dictionary(Of Integer, Boolean)

    Public Sub New(groups As List(Of List(Of Entity)), boxes As List(Of Box), corners As PointGrid, positions As List(Of Point), around As List(Of List(Of Integer)))
        Me.groups = groups : Me.boxes = boxes : Me.corners = corners
        For k = 0 To positions.Count - 1
            Dim chain = BuildChain(positions(k), around(k))
            chains.Add(chain)
            If chain Is Nothing OrElse chain.Count = 0 Then Continue For
            direct(chain(0)) = If(direct.ContainsKey(chain(0)), direct(chain(0)), 0) + 1
            For t = 0 To chain.Count - 2
                If Not kids.ContainsKey(chain(t + 1)) Then kids(chain(t + 1)) = New HashSet(Of Integer)
                kids(chain(t + 1)).Add(chain(t))
            Next
        Next
    End Sub

    ' Mitu kontuuri sildi ümber on: 0 = ühtegi, -1 = kontuurid ristuvad (ei ole pesastatud).
    Public Function ContourCount(k As Integer) As Integer
        Return If(chains(k) Is Nothing, -1, chains(k).Count)
    End Function

    Public Function IsClosedGroup(i As Integer) As Boolean
        Dim result As Boolean
        If Not closedCache.TryGetValue(i, result) Then
            result = Drawing.IsClosed(groups(i))
            closedCache(i) = result
        End If
        Return result
    End Function

    Private Function GetRing(i As Integer) As Ring
        Dim result As Ring = Nothing
        If rings.TryGetValue(i, result) Then Return result
        result = BuildRing(i)
        rings(i) = result
        Return result
    End Function

    Private Function AreaOf(i As Integer) As Double
        Dim ring = GetRing(i)
        Return If(ring IsNot Nothing, ring.Area, boxes(i).Area)
    End Function

    ' Lahtine kontuur loetakse kontuuriks, kui see on mitmest lõigust või polüjoon (üksik sirglõik ei ole).
    Private Function Substantial(i As Integer) As Boolean
        Return boxes(i).Area > 0 AndAlso (groups(i).Count >= 3 OrElse groups(i).Any(Function(e) e.Kind = "LWPOLYLINE"))
    End Function

    Private Function Coincident(a As Integer, b As Integer) As Boolean
        Dim p = boxes(a), q = boxes(b)
        Return Math.Abs(p.MinX - q.MinX) <= 0.02 AndAlso Math.Abs(p.MinY - q.MinY) <= 0.02 AndAlso Math.Abs(p.MaxX - q.MaxX) <= 0.02 AndAlso Math.Abs(p.MaxY - q.MaxY) <= 0.02 AndAlso
            Math.Abs(AreaOf(a) - AreaOf(b)) <= 0.001 * Math.Max(AreaOf(a), AreaOf(b))
    End Function

    ' Kas kontuur a asub kontuuri b sees (kast ja kuni neli tippu; ristuvad kontuurid ei ole pesastatud).
    Private Function Nested(a As Integer, b As Integer) As Boolean
        If Not boxes(b).Contains(boxes(a)) OrElse Not (AreaOf(b) > AreaOf(a)) Then Return False
        Dim outer = GetRing(b), inner = GetRing(a)
        If outer Is Nothing OrElse inner Is Nothing OrElse (Not outer.IsCircle AndAlso outer.Poly.Length > 500) Then Return True
        Dim samples As New List(Of Point) From {inner.SamplePoint()}
        If Not inner.IsCircle Then
            For s = 1 To 3 : samples.Add(inner.Poly((inner.Poly.Length - 1) * s \ 3)) : Next
        End If
        Return samples.All(Function(p) outer.Contains(p) OrElse NearBoundary(outer, p))
    End Function

    Private Shared Function NearBoundary(ring As Ring, p As Point, Optional tolerance As Double = 0.05) As Boolean
        If ring.IsCircle Then Return Math.Abs(Math.Sqrt((p.X - ring.CenterX) ^ 2 + (p.Y - ring.CenterY) ^ 2) - ring.Radius) <= tolerance
        Dim j = ring.Poly.Length - 1
        For i = 0 To ring.Poly.Length - 1
            If SegmentDistance(p, ring.Poly(j), ring.Poly(i)) <= tolerance Then Return True
            j = i
        Next
        Return False
    End Function

    Friend Shared Function SegmentDistance(p As Point, a As Point, b As Point) As Double
        Dim dx = b.X - a.X, dy = b.Y - a.Y, length2 = dx * dx + dy * dy
        Dim t = If(length2 > 0, Math.Max(0, Math.Min(1, ((p.X - a.X) * dx + (p.Y - a.Y) * dy) / length2)), 0)
        Return Math.Sqrt((p.X - (a.X + t * dx)) ^ 2 + (p.Y - (a.Y + t * dy)) ^ 2)
    End Function

    ' Kontuurid, mille sees silt on, väikseimast suurimani; kokku langevad kontuurid (nt sama kontuur kahel kihil) on üks.
    ' Nothing, kui kontuurid ei ole pesastatud (ristuvad).
    Private Function BuildChain(position As Point, around As List(Of Integer)) As List(Of Integer)
        Dim result As New List(Of Integer)
        For Each i In around.OrderBy(Function(x) boxes(x).Area).ThenBy(Function(x) x)
            If Not (boxes(i).Area > 0) Then Continue For
            Dim ring = GetRing(i)
            If ring IsNot Nothing Then
                ' Silt kontuuri joonel (tolerants 0,01 nagu kastil) loetakse kontuuri sisse.
                If Not (ring.Contains(position) OrElse NearBoundary(ring, position, 0.010000001)) Then Continue For
            ElseIf Not Substantial(i) Then
                Continue For
            End If
            If result.Count > 0 AndAlso Coincident(result(result.Count - 1), i) Then Continue For
            If result.Count > 0 AndAlso Not Nested(result(result.Count - 1), i) Then Return Nothing
            result.Add(i)
        Next
        Return result
    End Function

    Private Function DirectLabels(i As Integer) As Integer
        Return If(direct.ContainsKey(i), direct(i), 0)
    End Function

    ' Leht (või raam mitme detaili ümber): kontuuri materjalis pole silti ja sees on vähemalt kaks sildiga kontuuri. Seda ei loeta pesastussügavusse.
    Private Function IsSheet(i As Integer) As Boolean
        Dim result As Boolean
        If sheets.TryGetValue(i, result) Then Return result
        result = DirectLabels(i) = 0 AndAlso kids.ContainsKey(i) AndAlso kids(i).Where(Function(q) DirectLabels(q) > 0).Count() >= 2
        sheets(i) = result
        Return result
    End Function

    Private Function IsRound(i As Integer) As Boolean
        Return groups(i).Count = 1 AndAlso groups(i)(0).Kind = "CIRCLE"
    End Function

    ' Kas kontuuri sees on teisi suletud kontuure (kontuuril on augud või sees on teine detail).
    Private Function HasRingInside(i As Integer) As Boolean
        Dim outer = GetRing(i)
        For Each m In corners.Near(boxes(i))
            If m = i OrElse Not boxes(i).Contains(boxes(m)) OrElse Not (boxes(m).Area > 0) Then Continue For
            Dim ring = GetRing(m)
            If ring Is Nothing OrElse Coincident(i, m) Then Continue For
            If outer Is Nothing OrElse outer.Contains(ring.SamplePoint()) OrElse NearBoundary(outer, ring.SamplePoint()) Then Return True
        Next
        Return False
    End Function

    ' Valib sildile detaili väliskontuuri rühma. -1 ja problem, kui seos pole kindel; holeLabel = silt oli augus (ümbritsev väliskontuur).
    Public Function Choose(k As Integer, ByRef holeLabel As Boolean, ByRef problem As String) As Integer
        holeLabel = False
        Dim chain = chains(k)
        If chain Is Nothing OrElse chain.Count = 0 Then
            problem = Ambiguous : Return -1
        End If
        Dim levels As New List(Of Integer)(chain)
        While levels.Count >= 2 AndAlso IsSheet(levels(levels.Count - 1)) : levels.RemoveAt(levels.Count - 1) : End While
        ' Üksik raam ühe detaili ümber, mille sees on augud: silt on detaili materjalis.
        If levels.Count = 2 AndAlso DirectLabels(levels(1)) = 0 AndAlso HasRingInside(levels(0)) Then Return levels(0)
        Dim index = 0
        If (levels.Count - 1) Mod 2 = 1 Then
            ' Paaritu sügavus: silt on augus. Ümmargune auk, mille sees pole midagi, kuulub ümbritsevale väliskontuurile.
            If Not IsRound(levels(0)) OrElse HasRingInside(levels(0)) Then
                problem = Ambiguous : Return -1
            End If
            index = 1 : holeLabel = True
        End If
        ' Detaili ümbritsevad plaadid (paaris sügavus) peavad ise silti kandma, muidu võib see olla raam.
        For j = index + 2 To levels.Count - 1 Step 2
            If DirectLabels(levels(j)) = 0 Then
                holeLabel = False : problem = Ambiguous : Return -1
            End If
        Next
        Return levels(index)
    End Function

    ' ---- päringud sildita režiimile (UnlabelledDrawing) ----

    ' Kas suletud kontuur outer ümbritseb suletud kontuuri inner; kokku langevad kontuurid (sama kontuur kahel kihil) ei ümbritse teineteist.
    Public Function Encloses(outer As Integer, inner As Integer) As Boolean
        If outer = inner OrElse Not IsClosedGroup(outer) OrElse Not IsClosedGroup(inner) OrElse Coincident(outer, inner) Then Return False
        Return Nested(inner, outer)
    End Function

    Public Function SameOutline(a As Integer, b As Integer) As Boolean
        Return a <> b AndAlso Coincident(a, b)
    End Function

    ' Kas punkt on suletud kontuuri sees (polügoontest, mitte kast).
    Public Function EnclosesPoint(i As Integer, p As Point) As Boolean
        Return boxes(i).Contains(p) AndAlso ContainsPoint(i, p)
    End Function

    ' Suletud kontuuri pindala (polügoonist; ringil täpne).
    Public Function ClosedArea(i As Integer) As Double
        Return AreaOf(i)
    End Function

    ' ---- päringud käsitsi kontuuri valikuks ----

    Private Function ContainsPoint(i As Integer, p As Point) As Boolean
        Dim ring = GetRing(i)
        Return ring IsNot Nothing AndAlso ring.Contains(p)
    End Function

    ' Suletud kontuurid, mille sees punkt on, väikseimast suurimani (kokku langevad kontuurid on üks).
    Public Function ContoursAt(p As Point) As List(Of Integer)
        Dim found As New List(Of Integer)
        For i = 0 To groups.Count - 1
            If Not (boxes(i).Area > 0) OrElse Not boxes(i).Contains(p) Then Continue For
            If ContainsPoint(i, p) Then found.Add(i)
        Next
        Dim result As New List(Of Integer)
        For Each i In found.OrderBy(Function(x) AreaOf(x)).ThenBy(Function(x) x)
            If result.Count > 0 AndAlso Coincident(result(result.Count - 1), i) Then Continue For
            result.Add(i)
        Next
        Return result
    End Function

    Private Function SampleOf(i As Integer) As Point
        Dim ring = GetRing(i)
        If ring IsNot Nothing Then Return ring.SamplePoint()
        For Each e In groups(i)
            Dim v = e.Ends()
            If v.Count > 0 Then Return v(0)
        Next
        Return New Point((boxes(i).MinX + boxes(i).MaxX) / 2, (boxes(i).MinY + boxes(i).MaxY) / 2)
    End Function

    ' Detaili geomeetria, kui väliskontuur on c: c ise (ja sellega kokku langevad), selle augud (otse sees olevad suletud kontuurid) ja
    ' selle sees olevad lahtised objektid (märgid). Suletud kontuur augu sees (saar) kuulub teisele detailile ainult siis, kui tema sees (või
    ' teda ümbritseva saare sees) on teise detaili silt (foreign); sildita saar (nt keermeauk, abiring) jääb sellele detailile nagu
    ' automaatse tuvastuse korral. Nothing, kui kontuuri sees on üle maxInside objekti (nt leht tuhandete detailidega): kontuuri sisu arvutamine oleks liiga aeglane.
    Public Function Members(c As Integer, maxInside As Integer, Optional foreign As List(Of Point) = Nothing) As List(Of Integer)
        Dim outer = GetRing(c)
        Dim result As New List(Of Integer) From {c}
        If outer Is Nothing Then Return result
        Dim inside As New List(Of Integer)
        For Each m In corners.Near(boxes(c))
            If m = c OrElse Not boxes(c).Contains(boxes(m)) Then Continue For
            If Coincident(c, m) Then
                result.Add(m) : Continue For
            End If
            Dim sample = SampleOf(m)
            If outer.Contains(sample) OrElse NearBoundary(outer, sample) Then inside.Add(m)
        Next
        If inside.Count > maxInside Then Return Nothing
        Dim ancestors As New Dictionary(Of Integer, List(Of Integer))
        For Each m In inside.OrderBy(Function(x) x)
            Dim ring = GetRing(m), sample = SampleOf(m)
            Dim counted As New List(Of Integer)
            For Each h In inside
                If h = m OrElse Not boxes(h).Contains(boxes(m)) OrElse Coincident(h, m) Then Continue For
                Dim holder = GetRing(h)
                If holder Is Nothing OrElse (ring IsNot Nothing AndAlso Not (holder.Area > ring.Area)) OrElse Not holder.Contains(sample) Then Continue For
                If counted.Any(Function(q) Coincident(q, h)) Then Continue For
                counted.Add(h)
            Next
            ancestors(m) = counted
        Next
        Dim foreignCache As New Dictionary(Of Integer, Boolean)
        For Each m In inside.OrderBy(Function(x) x)
            Dim ring = GetRing(m), parents = ancestors(m).Count
            ' Suletud kontuur on auk, kui ükski teine kontuur seda ei ümbritse; lahtine objekt võib olla augus (tsentrimärk).
            If parents = 0 OrElse (ring Is Nothing AndAlso parents = 1) Then
                result.Add(m)
            ElseIf foreign IsNot Nothing AndAlso Not HasForeignLabel(m, foreignCache, foreign) AndAlso ancestors(m).Where(Function(a) ancestors(a).Count > 0).All(Function(a) Not HasForeignLabel(a, foreignCache, foreign)) Then
                ' Saar augu sees, mille materjalis pole teise detaili silti (keermeauk, abiring): kuulub sellele detailile.
                result.Add(m)
            End If
        Next
        Return result
    End Function

    ' Kas suletud kontuuri sees on mõni nimekirja silt (lahtisel objektil sildi kontroll puudub).
    Private Function HasForeignLabel(m As Integer, cache As Dictionary(Of Integer, Boolean), labels As List(Of Point)) As Boolean
        Dim found As Boolean
        If cache.TryGetValue(m, found) Then Return found
        Dim ring = GetRing(m)
        found = ring IsNot Nothing AndAlso labels.Any(Function(label) Double.IsFinite(label.X) AndAlso Double.IsFinite(label.Y) AndAlso boxes(m).Contains(label) AndAlso ring.Contains(label))
        cache(m) = found
        Return found
    End Function

    Public Function GroupBox(i As Integer) As Box
        Return boxes(i)
    End Function

    Public Function GroupEntities(i As Integer) As List(Of Entity)
        Return groups(i)
    End Function

    Public Function HasOtherLabel(c As Integer, memberGroups As List(Of Integer), labels As List(Of Point), ignore As Integer) As Integer
        ' Teise sildi indeks, mis asub kontuuri c materjalis (kontuuri sees, aga mitte ühegi augu sees), muidu -1.
        Dim outer = GetRing(c)
        If outer Is Nothing Then Return -1
        Dim holes = memberGroups.Where(Function(m) m <> c AndAlso GetRing(m) IsNot Nothing AndAlso Not Coincident(c, m)).ToList()
        For k = 0 To labels.Count - 1
            If k = ignore OrElse Not Double.IsFinite(labels(k).X) OrElse Not boxes(c).Contains(labels(k)) OrElse Not outer.Contains(labels(k)) Then Continue For
            Dim label = labels(k)
            If holes.Any(Function(h) GetRing(h).Contains(label)) Then Continue For
            Return k
        Next
        Return -1
    End Function

    Public Const Ambiguous As String = "Silt asub kontuuris, mis on teise kontuuri sees (auk, raam, ääris või kattuvad detailid): seos on ebaselge. Kui silt on augus, aseta see materjali kohale; raami või äärist detaili osaks ei loeta, kustuta see CAD-is"

    ' ---- kontuuri polügoon ----

    Private Function BuildRing(i As Integer) As Ring
        Dim group = groups(i)
        If group.Count = 1 AndAlso group(0).Kind = "CIRCLE" Then
            Dim radius = group(0).Number(40)
            If Not (radius > 0) Then Return Nothing
            Return New Ring With {.CenterX = group(0).Number(10), .CenterY = group(0).Number(20), .Radius = radius, .Area = Math.PI * radius * radius}
        End If
        If group.Count = 1 AndAlso group(0).Kind = "LWPOLYLINE" Then
            If (CInt(group(0).Number(70)) And 1) <> 1 Then Return Nothing
            Dim vertices = group(0).Ends()
            Return If(vertices.Count >= 3, FromPolygon(vertices), Nothing)
        End If
        If group.Any(Function(e) e.Kind <> "LINE" AndAlso e.Kind <> "ARC") OrElse Not IsClosedGroup(i) Then Return Nothing
        ' Suletud LINE/ARC rühmas on igal otspunktil täpselt üks teine otspunkt: käime kontuuri ümber.
        Dim n = group.Count
        Dim ends = group.Select(Function(e) e.Ends()).ToList()
        Dim cells As New Dictionary(Of (Long, Long), List(Of Integer))
        For s = 0 To n - 1
            For t = 0 To 1
                Dim key = (CLng(Math.Floor(ends(s)(t).X / 0.02)), CLng(Math.Floor(ends(s)(t).Y / 0.02)))
                If Not cells.ContainsKey(key) Then cells(key) = New List(Of Integer)
                cells(key).Add(s * 2 + t)
            Next
        Next
        Dim used(n - 1) As Boolean
        Dim poly As New List(Of Point)
        Dim current = 0, forward = True, count = 0
        Do
            used(current) = True : count += 1
            Dim stepPoints = Samples(group(current), Not forward)
            For s = If(poly.Count = 0, 0, 1) To stepPoints.Count - 1 : poly.Add(stepPoints(s)) : Next
            Dim exitEnd = If(forward, 1, 0)
            Dim partner = FindPartner(cells, ends, current, exitEnd)
            If partner < 0 Then Return Nothing
            Dim j = partner \ 2, entryEnd = partner Mod 2
            If j = 0 AndAlso entryEnd = 0 Then
                If count = n Then Exit Do
                Return Nothing
            End If
            If used(j) Then Return Nothing
            current = j : forward = entryEnd = 0
        Loop
        Return If(poly.Count >= 3, FromPolygon(poly), Nothing)
    End Function

    Private Shared Function FromPolygon(points As List(Of Point)) As Ring
        Dim area = 0.0, j = points.Count - 1
        For i = 0 To points.Count - 1
            area += (points(j).X + points(i).X) * (points(j).Y - points(i).Y)
            j = i
        Next
        Return New Ring With {.Poly = points.ToArray(), .Area = Math.Abs(area / 2)}
    End Function

    Private Shared Function FindPartner(cells As Dictionary(Of (Long, Long), List(Of Integer)), ends As List(Of List(Of Point)), entity As Integer, endIndex As Integer) As Integer
        Dim p = ends(entity)(endIndex)
        Dim gx = CLng(Math.Floor(p.X / 0.02)), gy = CLng(Math.Floor(p.Y / 0.02))
        For dx = -1 To 1
            For dy = -1 To 1
                Dim cell As List(Of Integer) = Nothing
                If Not cells.TryGetValue((gx + dx, gy + dy), cell) Then Continue For
                For Each code In cell
                    If code = entity * 2 + endIndex Then Continue For
                    Dim q = ends(code \ 2)(code Mod 2)
                    If Math.Abs(q.X - p.X) <= 0.01 AndAlso Math.Abs(q.Y - p.Y) <= 0.01 Then Return code
                Next
            Next
        Next
        Return -1
    End Function

    ' Lõigu punktid algusest lõpuni (kaar 5-kraadiste lõikudena); reversed = vastupidi.
    Private Shared Function Samples(e As Entity, reversed As Boolean) As List(Of Point)
        Dim result As New List(Of Point)
        If e.Kind = "LINE" Then
            result.Add(e.Position) : result.Add(New Point(e.Number(11), e.Number(21)))
        Else
            Dim cx = e.Number(10), cy = e.Number(20), r = e.Number(40), a1 = e.Number(50)
            Dim sweep = (e.Number(51) - a1 + 360.0) Mod 360.0
            If sweep < 0.000001 Then sweep = 360
            Dim segments = Math.Max(1, CInt(Math.Ceiling(sweep / 5.0)))
            For s = 0 To segments
                Dim a = (a1 + sweep * s / segments) * Math.PI / 180
                result.Add(New Point(cx + r * Math.Cos(a), cy + r * Math.Sin(a)))
            Next
        End If
        If reversed Then result.Reverse()
        Return result
    End Function
End Class
