Imports System.Globalization
Imports System.IO
Imports netDxf
Imports netDxf.Entities
Imports netDxf.Tables

Namespace Bending

    ''' <summary>Nurga töötlus kahe ristuva paindejoone kohtumiskohas (Joonestus, 1.22.0).</summary>
    Public Enum SketchRelief
        ''' <summary>Ei muuda: kontuur jääb nii, nagu on joonistatud või laetud.</summary>
        Keep = 0
        ''' <summary>Ainult sälk: nurk lõigatakse paindejooni mööda välja.</summary>
        Notch = 1
        ''' <summary>Sälk ja ruut paindejoonte ristumiskohas.</summary>
        Square = 2
        ''' <summary>Sälk ja ümar auk paindejoonte ristumiskohas.</summary>
        Round = 3
        ''' <summary>Kinnine nurk nagu lehtmetalli CAD-is: äärte otsad kaldu, tipus väike ümar leevendus.</summary>
        Closed = 4
    End Enum

    Public NotInheritable Class SketchBend
        Public Property X1 As Double
        Public Property Y1 As Double
        Public Property X2 As Double
        Public Property Y2 As Double
        Public Property Angle As Double = 90
        Public Property Up As Boolean = True
        ''' <summary>Siseraadius; NaN = tööriistast (arvutustes võetakse paksus).</summary>
        Public Property Radius As Double = Double.NaN
    End Class

    Public NotInheritable Class SketchHole
        Public Property X As Double
        Public Property Y As Double
        Public Property Diameter As Double
    End Class

    Public NotInheritable Class SketchCorner
        ''' <summary>Paindejoonte ristumiskoht.</summary>
        Public Property X As Double
        Public Property Y As Double
        Public Property First As SketchBend
        Public Property Second As SketchBend
        Public Property Relief As SketchRelief
        ''' <summary>Ruudu külg, ümara augu läbimõõt või kinnise nurga tipu raadius; 0 = vaikimisi.</summary>
        Public Property Size As Double
        ' Ühikvektorid ristumiskohast nurga poole: piki esimest ja piki teist paindejoont.
        Friend AlongFirstX As Double, AlongFirstY As Double, AlongSecondX As Double, AlongSecondY As Double
    End Class

    Public NotInheritable Class SketchResult
        Public Property Blank As FlatBlank
        Public ReadOnly Property Marks As New List(Of DrawingBendMark)
        Public ReadOnly Property Notes As New List(Of String)
        ''' <summary>Nurgad, kus paindejooned ristuvad ja nurgatükk on lahti lõikamata (leevendus "Ei muuda"): sellist detaili ei saa painutada.</summary>
        Public Property UncutCorners As Integer
        ''' <summary>Põhjus, miks laotust ei saanud teha; tühi = korras.</summary>
        Public Property Problem As String = ""
    End Class

    ''' <summary>
    ''' 1.22.0 (kasutaja 23.12.2026: joonestuse osa – laen joonise sisse või joonistan 2D ise, määran nurgad ja nupust tuleb 3D):
    ''' lahtilaotus pealtvaates. Kontuur (suletud ahel), avad, paindejooned ja iga paindejoonte ristumiskoha nurga töötlus.
    ''' Build teeb sellest lõikekontuuri (nurgad välja lõigatud) ja painded samal kujul, mida loeb Painutus; ToDxf kirjutab
    ''' laotuse paindejoonte kihiga (Bend Lines Up / Down), mille Lehemeister ise tagasi loeb.
    ''' </summary>
    Public NotInheritable Class FlatSketch
        Public Property Name As String = "detail"
        Public Property Thickness As Double = 2
        ''' <summary>Neutraalkihi tegur paindetsooni laiuse hindamiseks (leevenduse vaikesuurus).</summary>
        Public Property KFactor As Double = 0.4
        Public ReadOnly Property Outline As New List(Of DrawSegment)
        Public ReadOnly Property Holes As New List(Of SketchHole)
        Public ReadOnly Property Cutouts As New List(Of List(Of DrawSegment))
        Public ReadOnly Property Bends As New List(Of SketchBend)
        Public ReadOnly Property Corners As New List(Of SketchCorner)
        ''' <summary>Uue nurga töötlus: uuel joonisel ruut, laetud joonisel „ei muuda“.</summary>
        Public Property DefaultRelief As SketchRelief = SketchRelief.Square

        Private Structure Pt
            Public X As Double
            Public Y As Double
            Public Sub New(px As Double, py As Double)
                X = px : Y = py
            End Sub
        End Structure

        Private Const Tiny As Double = 0.000001

        Private Shared Function Fmt(value As Double) As String
            Return value.ToString("0.##", CultureInfo.CurrentCulture)
        End Function

        ' ---- kontuuri seadmine ----

        Public Sub SetRectangle(width As Double, height As Double)
            If Not (width > 0 AndAlso height > 0) Then Throw New ArgumentException("Plaadi laius ja kõrgus peavad olema nullist suuremad.")
            SetPolygon({(0.0, 0.0), (width, 0.0), (width, height), (0.0, height)})
        End Sub

        Public Sub SetPolygon(points As IEnumerable(Of (X As Double, Y As Double)))
            Dim list = points.ToList()
            If list.Count < 3 Then Throw New ArgumentException("Kontuuril peab olema vähemalt kolm punkti.")
            Outline.Clear()
            For i = 0 To list.Count - 1
                Dim a = list(i), b = list((i + 1) Mod list.Count)
                If Math.Abs(a.X - b.X) < Tiny AndAlso Math.Abs(a.Y - b.Y) < Tiny Then Continue For
                Outline.Add(DrawSegment.Line(a.X, a.Y, b.X, b.Y))
            Next
            Cutouts.Clear()
            RefreshCorners()
        End Sub

        ''' <summary>Kontuuri ümbris (MinX, MinY, MaxX, MaxY); tühi kontuur annab nullid.</summary>
        Public Function Bounds() As (MinX As Double, MinY As Double, MaxX As Double, MaxY As Double)
            Dim points = Flatten(Outline)
            If points.Count = 0 Then Return (0, 0, 0, 0)
            Return (points.Min(Function(p) p.X), points.Min(Function(p) p.Y), points.Max(Function(p) p.X), points.Max(Function(p) p.Y))
        End Function

        ''' <summary>Paindetsooni poollaius lahtilaotuses: nurk × (R + k·t) / 2.</summary>
        Public Function HalfZone(bend As SketchBend) As Double
            Dim radius = If(Double.IsNaN(bend.Radius) OrElse bend.Radius < 0, Thickness, bend.Radius)
            Return Math.Abs(bend.Angle) * Math.PI / 180 * (radius + KFactor * Thickness) / 2
        End Function

        Public Function DefaultSize(corner As SketchCorner) As Double
            Dim zone = Math.Max(HalfZone(corner.First), HalfZone(corner.Second))
            Select Case corner.Relief
                Case SketchRelief.Square : Return Math.Ceiling(2 * zone * 2) / 2
                Case SketchRelief.Round : Return Math.Ceiling(2 * Math.Max(zone, Thickness) * 2) / 2
                Case SketchRelief.Closed : Return 0.3
                Case Else : Return 0
            End Select
        End Function

        ''' <summary>Leiab paindejoonte ristumiskohad uuesti; sama koha kasutaja valik (töötlus, suurus) jääb alles.</summary>
        Public Sub RefreshCorners()
            Dim previous = Corners.ToList()
            Corners.Clear()
            Dim points = Flatten(Outline)
            If points.Count < 3 Then Return
            Dim gx = points.Average(Function(p) p.X), gy = points.Average(Function(p) p.Y)
            Dim reach = Math.Max(12, 5 * Thickness)
            For i = 0 To Bends.Count - 2
                For j = i + 1 To Bends.Count - 1
                    Dim a = Bends(i), b = Bends(j)
                    Dim ax = a.X2 - a.X1, ay = a.Y2 - a.Y1, bx = b.X2 - b.X1, by = b.Y2 - b.Y1
                    Dim la = Math.Sqrt(ax * ax + ay * ay), lb = Math.Sqrt(bx * bx + by * by)
                    If la < Tiny OrElse lb < Tiny Then Continue For
                    Dim cross = (ax * by - ay * bx) / (la * lb)
                    If Math.Abs(cross) < 0.05 Then Continue For
                    Dim ta = ((b.X1 - a.X1) * by - (b.Y1 - a.Y1) * bx) / (ax * by - ay * bx)
                    Dim px = a.X1 + ta * ax, py = a.Y1 + ta * ay
                    If Distance(px, py, a) > reach OrElse Distance(px, py, b) > reach Then Continue For
                    Dim corner As New SketchCorner With {.X = px, .Y = py, .First = a, .Second = b, .Relief = DefaultRelief}
                    ' Väljapoole (keskmest eemale) suunatud ühikvektorid piki kumbagi joont.
                    Dim ux = ax / la, uy = ay / la, vx = bx / lb, vy = by / lb
                    ' Piki esimest joont nurga poole: teisest joonest väljapoole, st keskmest eemale teise joone suhtes.
                    Dim side = Function(dx As Double, dy As Double, nx As Double, ny As Double) As Double
                                   ' +1, kui (dx,dy) viib teise joone suhtes keskmest eemale.
                                   Dim centre = (gx - px) * nx + (gy - py) * ny
                                   Dim move = dx * nx + dy * ny
                                   Return If(centre * move < 0, 1.0, -1.0)
                               End Function
                    Dim s1 = side(ux, uy, -vy, vx), s2 = side(vx, vy, -uy, ux)
                    corner.AlongFirstX = ux * s1 : corner.AlongFirstY = uy * s1
                    corner.AlongSecondX = vx * s2 : corner.AlongSecondY = vy * s2
                    Dim old = previous.FirstOrDefault(Function(c) Math.Abs(c.X - px) < 0.01 AndAlso Math.Abs(c.Y - py) < 0.01)
                    If old IsNot Nothing Then
                        corner.Relief = old.Relief
                        corner.Size = old.Size
                    End If
                    Corners.Add(corner)
                Next
            Next
        End Sub

        Private Shared Function Distance(x As Double, y As Double, bend As SketchBend) As Double
            Dim dx = bend.X2 - bend.X1, dy = bend.Y2 - bend.Y1
            Dim lengthSquared = dx * dx + dy * dy
            Dim t = If(lengthSquared < Tiny, 0.0, Math.Max(0.0, Math.Min(1.0, ((x - bend.X1) * dx + (y - bend.Y1) * dy) / lengthSquared)))
            Return Math.Sqrt((x - bend.X1 - t * dx) ^ 2 + (y - bend.Y1 - t * dy) ^ 2)
        End Function

        ' ---- ehitamine ----

        ''' <summary>Lõikekontuur (nurgad töödeldud), avad ja painded Painutuse jaoks.</summary>
        Public Function Build() As SketchResult
            Dim result As New SketchResult
            If Outline.Count < 2 Then
                result.Problem = "Kontuuri ei ole: joonista plaat või ava joonis."
                Return result
            End If
            If Not (Thickness > 0) Then
                result.Problem = "Sisesta paksus."
                Return result
            End If
            Dim circles As New List(Of (X As Double, Y As Double, R As Double))
            For Each segment In Outline.Concat(Cutouts.SelectMany(Function(c) c))
                If segment.IsArc Then circles.Add((segment.CX, segment.CY, segment.R))
            Next
            Dim loops As New List(Of List(Of Pt)) From {Flatten(Outline)}
            Dim extraLoops As New List(Of List(Of Pt))
            Dim box = Me.Bounds()
            Dim far = 4 * (Math.Abs(box.MaxX - box.MinX) + Math.Abs(box.MaxY - box.MinY)) + 100
            Dim shaped = 0
            For Each corner In Corners
                If corner.Relief = SketchRelief.Keep Then Continue For
                Dim cutter = CornerCutter(corner, far, circles)
                If cutter Is Nothing Then
                    result.Notes.Add("Nurga (" & Fmt(corner.X) & "; " & Fmt(corner.Y) & ") leevenduse suurus ei sobi: jäeti muutmata.")
                    Continue For
                End If
                Dim pieces = Subtract(loops(0), cutter)
                If pieces.Count = 0 Then
                    result.Problem = "Nurga töötlus lõikaks kogu detaili ära. Kontrolli paindejooni."
                    Return result
                End If
                pieces = pieces.OrderByDescending(Function(p) Math.Abs(Area(p))).ToList()
                loops(0) = pieces(0)
                For Each piece In pieces.Skip(1)
                    If Inside(pieces(0), piece(0)) Then
                        extraLoops.Add(piece)
                    ElseIf Math.Abs(Area(piece)) > 1 Then
                        result.Notes.Add("Nurga töötlus eraldas detailist tüki (" & Fmt(Math.Abs(Area(piece))) & " mm²): see jäeti välja. Kontrolli kontuuri.")
                    End If
                Next
                shaped += 1
            Next
            ' 1.22.1: "Ei muuda" nurgas, kus nurgatükk on veel küljes (joonisel sälku ei ole): kaks äärt jääksid nurgast kokku ja Painutus
            ' ei saa detaili lahti laotada. Öeldakse välja, ise ei lõigata.
            For Each corner In Corners
                If corner.Relief <> SketchRelief.Keep Then Continue For
                Dim probe As New Pt(corner.X + 0.5 * (corner.AlongFirstX + corner.AlongSecondX), corner.Y + 0.5 * (corner.AlongFirstY + corner.AlongSecondY))
                If Not Inside(loops(0), probe) Then Continue For
                result.UncutCorners += 1
                result.Notes.Add("Nurgas (" & Fmt(corner.X) & "; " & Fmt(corner.Y) & ") ristuvad paindejooned ja nurgatükk on lahti lõikamata: vali nurgale leevendus, muidu ei saa detaili painutada.")
            Next
            Dim contour = ToSegments(loops(0), circles)
            If contour.Count < 3 Then
                result.Problem = "Kontuurist ei jäänud midagi alles."
                Return result
            End If
            Dim holeList = Me.Holes.Where(Function(h) h.Diameter > 0).Select(Function(h) New FlatBlank.Hole With {.X = h.X, .Y = h.Y, .Diameter = h.Diameter}).ToList()
            Dim cutoutList = Me.Cutouts.Select(Function(c) c.ToList()).ToList()
            For Each extra In extraLoops
                cutoutList.Add(ToSegments(extra, circles))
            Next
            Try
                result.Blank = FlatBlank.FromChain(contour, holeList, cutoutList.Count, Nothing, cutoutList)
            Catch ex As Exception When TypeOf ex Is InvalidDataException OrElse TypeOf ex Is ArgumentException OrElse TypeOf ex Is InvalidOperationException
                result.Problem = "Kontuurist ei saanud lahtilaotust: " & ex.Message
                Return result
            End Try
            For Each bend In Bends
                Dim length = Math.Sqrt((bend.X2 - bend.X1) ^ 2 + (bend.Y2 - bend.Y1) ^ 2)
                If length < 0.5 Then Continue For
                Dim mark As New DrawingBendMark With {.X1 = bend.X1, .Y1 = bend.Y1, .X2 = bend.X2, .Y2 = bend.Y2, .Angle = bend.Angle, .Up = bend.Up,
                                                      .Radius = bend.Radius, .Length = length}
                If Not ClipInside(mark, loops(0)) Then mark.Length = 0
                If mark.Length < 0.5 Then
                    result.Notes.Add("Paindejoon (" & Fmt(bend.X1) & "; " & Fmt(bend.Y1) & ") – (" & Fmt(bend.X2) & "; " & Fmt(bend.Y2) & ") ei jää kontuuri sisse: jäeti välja.")
                    Continue For
                End If
                result.Marks.Add(mark)
            Next
            If shaped > 0 Then result.Notes.Add("Nurki töödeldud: " & shaped.ToString(CultureInfo.InvariantCulture) & ".")
            Return result
        End Function

        ''' <summary>Paindejoon kontuuri sisse: joon pikendatakse ja võetakse see kontuuri sees olev lõik, mis katab joonistatud
        ''' joont kõige rohkem (sälgu serval jooksev osa ei ole detaili sees). False, kui joon detaili sisse ei jää.</summary>
        Private Shared Function ClipInside(mark As DrawingBendMark, polygon As List(Of Pt)) As Boolean
            Dim dx = mark.X2 - mark.X1, dy = mark.Y2 - mark.Y1
            Dim length = Math.Sqrt(dx * dx + dy * dy)
            If length < 0.001 Then Return False
            dx /= length : dy /= length
            Dim hits As New List(Of Double)
            For i = 0 To polygon.Count - 1
                Dim a = polygon(i), b = polygon((i + 1) Mod polygon.Count)
                Dim sx = b.X - a.X, sy = b.Y - a.Y
                Dim denominator = dx * sy - dy * sx
                If Math.Abs(denominator) < 0.000000001 Then Continue For
                Dim qx = a.X - mark.X1, qy = a.Y - mark.Y1
                Dim t = (qx * sy - qy * sx) / denominator
                Dim u = (qx * dy - qy * dx) / denominator
                If u >= -0.000001 AndAlso u <= 1.000001 Then hits.Add(t)
            Next
            hits.Sort()
            Dim bestStart = 0.0, bestEnd = 0.0, bestCover = -1.0
            Dim runStart = Double.NaN
            For i = 0 To hits.Count - 2
                Dim t0 = hits(i), t1 = hits(i + 1)
                Dim middle As New Pt(mark.X1 + dx * (t0 + t1) / 2, mark.Y1 + dy * (t0 + t1) / 2)
                Dim within = t1 - t0 > 0.0001 AndAlso Not OnEdge(polygon, middle) AndAlso Inside(polygon, middle)
                If within AndAlso Double.IsNaN(runStart) Then runStart = t0
                If Not Double.IsNaN(runStart) AndAlso (Not within OrElse i = hits.Count - 2) Then
                    If t1 - t0 <= 0.0001 AndAlso i < hits.Count - 2 Then Continue For
                    Dim runEnd = If(within, t1, t0)
                    Dim cover = Math.Min(runEnd, length) - Math.Max(runStart, 0)
                    If cover > bestCover Then
                        bestCover = cover : bestStart = runStart : bestEnd = runEnd
                    End If
                    runStart = Double.NaN
                End If
            Next
            If bestCover <= 0 Then Return False
            Dim x1 = mark.X1, y1 = mark.Y1
            mark.X1 = x1 + dx * bestStart : mark.Y1 = y1 + dy * bestStart
            mark.X2 = x1 + dx * bestEnd : mark.Y2 = y1 + dy * bestEnd
            mark.Length = bestEnd - bestStart
            mark.ClippedToContour = True
            Return True
        End Function

        ''' <summary>Nurga lõikekuju maailma teljestikus (sälk + leevendus); Nothing, kui suurus ei sobi.</summary>
        Private Function CornerCutter(corner As SketchCorner, far As Double, circles As List(Of (X As Double, Y As Double, R As Double))) As List(Of Pt)
            Dim size = If(corner.Size > 0, corner.Size, DefaultSize(corner))
            Dim local As New List(Of (P As Double, Q As Double))
            Select Case corner.Relief
                Case SketchRelief.Notch
                    local.AddRange({(0.0, 0.0), (far, 0.0), (far, far), (0.0, far)})
                Case SketchRelief.Square
                    Dim half = size / 2
                    If Not (half > 0) Then Return Nothing
                    local.AddRange({(-half, -half), (half, -half), (half, 0.0), (far, 0.0), (far, far), (0.0, far), (0.0, half), (-half, half)})
                Case SketchRelief.Round
                    Dim radius = size / 2
                    If Not (radius > 0) Then Return Nothing
                    local.AddRange({(far, 0.0), (far, far), (0.0, far)})
                    For angle = 90 To 360 Step 3
                        local.Add((radius * Math.Cos(angle * Math.PI / 180), radius * Math.Sin(angle * Math.PI / 180)))
                    Next
                    circles.Add((corner.X, corner.Y, radius))
                Case SketchRelief.Closed
                    Dim zone = Math.Max(HalfZone(corner.First), HalfZone(corner.Second))
                    Dim tip = Math.Max(0, size)
                    Dim run = 2 * zone - tip * Math.Sqrt(2)
                    If Not (zone > 0.05 AndAlso run > 0.05) Then Return Nothing
                    Dim centre = zone - tip / Math.Sqrt(2)
                    local.AddRange({(far, 0.0), (far, far), (0.0, far), (0.0, zone)})
                    Const steps As Integer = 16
                    For i = 1 To steps
                        Dim u = i / CDbl(steps)
                        local.Add((-zone * (1 - Math.Cos(Math.PI * u / 2)), zone - u * run))
                    Next
                    If tip > 0.01 Then
                        For angle = 150 To 300 Step 15
                            local.Add((-centre + tip * Math.Cos(angle * Math.PI / 180), -centre + tip * Math.Sin(angle * Math.PI / 180)))
                        Next
                        circles.Add((corner.X - centre * (corner.AlongFirstX + corner.AlongSecondX), corner.Y - centre * (corner.AlongFirstY + corner.AlongSecondY), tip))
                    End If
                    For i = steps To 1 Step -1
                        Dim u = i / CDbl(steps)
                        local.Add((zone - u * run, -zone * (1 - Math.Cos(Math.PI * u / 2))))
                    Next
                    local.Add((zone, 0.0))
                Case Else
                    Return Nothing
            End Select
            ' Kohalik (p, q): p piki esimest paindejoont nurga poole, q piki teist.
            Return local.Select(Function(v) New Pt(corner.X + v.P * corner.AlongFirstX + v.Q * corner.AlongSecondX,
                                                   corner.Y + v.P * corner.AlongFirstY + v.Q * corner.AlongSecondY)).ToList()
        End Function

        ' ---- hulknurgad ----

        Private Shared Function Flatten(segments As IEnumerable(Of DrawSegment)) As List(Of Pt)
            Dim points As New List(Of Pt)
            For Each segment In segments
                If Not segment.IsArc Then
                    points.Add(New Pt(segment.X1, segment.Y1))
                    Continue For
                End If
                ' Kaar ahela suunas (X1,Y1) → (X2,Y2); A0 → A1 on alati vastupäeva.
                Dim sweep = segment.A1 - segment.A0
                While sweep <= 0 : sweep += 2 * Math.PI : End While
                While sweep > 2 * Math.PI : sweep -= 2 * Math.PI : End While
                Dim forward = Math.Abs(segment.CX + segment.R * Math.Cos(segment.A0) - segment.X1) < 0.001 AndAlso Math.Abs(segment.CY + segment.R * Math.Sin(segment.A0) - segment.Y1) < 0.001
                Dim count = Math.Max(3, CInt(Math.Ceiling(sweep / (Math.PI / 60))))
                For i = 0 To count - 1
                    Dim angle = If(forward, segment.A0 + sweep * i / count, segment.A1 - sweep * i / count)
                    points.Add(New Pt(segment.CX + segment.R * Math.Cos(angle), segment.CY + segment.R * Math.Sin(angle)))
                Next
            Next
            Return points
        End Function

        Private Shared Function Area(loop1 As List(Of Pt)) As Double
            Dim sum = 0.0
            For i = 0 To loop1.Count - 1
                Dim a = loop1(i), b = loop1((i + 1) Mod loop1.Count)
                sum += a.X * b.Y - b.X * a.Y
            Next
            Return sum / 2
        End Function

        Private Shared Function OnEdge(polygon As List(Of Pt), p As Pt) As Boolean
            For i = 0 To polygon.Count - 1
                Dim a = polygon(i), b = polygon((i + 1) Mod polygon.Count)
                Dim dx = b.X - a.X, dy = b.Y - a.Y
                Dim lengthSquared = dx * dx + dy * dy
                If lengthSquared < Tiny * Tiny Then Continue For
                Dim t = Math.Max(0.0, Math.Min(1.0, ((p.X - a.X) * dx + (p.Y - a.Y) * dy) / lengthSquared))
                If (p.X - a.X - t * dx) ^ 2 + (p.Y - a.Y - t * dy) ^ 2 < 0.00001 * 0.00001 Then Return True
            Next
            Return False
        End Function

        Private Shared Function Inside(polygon As List(Of Pt), p As Pt) As Boolean
            Dim result = False
            Dim j = polygon.Count - 1
            For i = 0 To polygon.Count - 1
                Dim a = polygon(i), b = polygon(j)
                If (a.Y > p.Y) <> (b.Y > p.Y) AndAlso p.X < (b.X - a.X) * (p.Y - a.Y) / (b.Y - a.Y) + a.X Then result = Not result
                j = i
            Next
            Return result
        End Function

        ''' <summary>Hulknurga servad, tükeldatud teise hulknurga servade ja tippude kohalt.</summary>
        Private Shared Function SplitEdges(polygon As List(Of Pt), other As List(Of Pt)) As List(Of (A As Pt, B As Pt))
            Dim result As New List(Of (A As Pt, B As Pt))
            For i = 0 To polygon.Count - 1
                Dim a = polygon(i), b = polygon((i + 1) Mod polygon.Count)
                Dim dx = b.X - a.X, dy = b.Y - a.Y
                Dim length = Math.Sqrt(dx * dx + dy * dy)
                If length < Tiny Then Continue For
                Dim cuts As New List(Of Double) From {0.0, 1.0}
                For k = 0 To other.Count - 1
                    Dim c = other(k), d = other((k + 1) Mod other.Count)
                    Dim ex = d.X - c.X, ey = d.Y - c.Y
                    Dim denominator = dx * ey - dy * ex
                    Dim otherLength = Math.Sqrt(ex * ex + ey * ey)
                    If otherLength < Tiny Then Continue For
                    If Math.Abs(denominator) > 0.000000001 * length * otherLength Then
                        Dim t = ((c.X - a.X) * ey - (c.Y - a.Y) * ex) / denominator
                        Dim s = ((c.X - a.X) * dy - (c.Y - a.Y) * dx) / denominator
                        If t > Tiny / length AndAlso t < 1 - Tiny / length AndAlso s > -Tiny / otherLength AndAlso s < 1 + Tiny / otherLength Then cuts.Add(t)
                    End If
                    ' Teise hulknurga tipp selle serva peal (ka samal sirgel kattuvate servade korral).
                    Dim along = ((c.X - a.X) * dx + (c.Y - a.Y) * dy) / (length * length)
                    If along > Tiny / length AndAlso along < 1 - Tiny / length AndAlso
                        Math.Abs((c.X - a.X) * dy - (c.Y - a.Y) * dx) / length < 0.000001 Then cuts.Add(along)
                Next
                cuts.Sort()
                For k = 0 To cuts.Count - 2
                    If cuts(k + 1) - cuts(k) < 0.0000001 / length Then Continue For
                    result.Add((New Pt(a.X + cuts(k) * dx, a.Y + cuts(k) * dy), New Pt(a.X + cuts(k + 1) * dx, a.Y + cuts(k + 1) * dy)))
                Next
            Next
            Return result
        End Function

        ''' <summary>Kontuur miinus lõikekuju: kontuuri servad, mis jäävad lõikekujust välja, ja lõikekuju servad, mis jäävad
        ''' kontuuri sisse (või selle servale), ühendatakse uuesti suletud ahelateks.</summary>
        Private Shared Function Subtract(outline As List(Of Pt), cutter As List(Of Pt)) As List(Of List(Of Pt))
            Dim edges As New List(Of (A As Pt, B As Pt))
            For Each edge In SplitEdges(outline, cutter)
                Dim middle As New Pt((edge.A.X + edge.B.X) / 2, (edge.A.Y + edge.B.Y) / 2)
                If Not (OnEdge(cutter, middle) OrElse Inside(cutter, middle)) Then edges.Add(edge)
            Next
            For Each edge In SplitEdges(cutter, outline)
                Dim middle As New Pt((edge.A.X + edge.B.X) / 2, (edge.A.Y + edge.B.Y) / 2)
                If OnEdge(outline, middle) OrElse Inside(outline, middle) Then edges.Add(edge)
            Next
            Dim loops As New List(Of List(Of Pt))
            Dim used(edges.Count - 1) As Boolean
            Dim same = Function(p As Pt, q As Pt) Math.Abs(p.X - q.X) < 0.00002 AndAlso Math.Abs(p.Y - q.Y) < 0.00002
            For start = 0 To edges.Count - 1
                If used(start) Then Continue For
                used(start) = True
                Dim chain As New List(Of Pt) From {edges(start).A, edges(start).B}
                Dim closed = False
                While Not closed
                    Dim tail = chain(chain.Count - 1)
                    If chain.Count > 2 AndAlso same(tail, chain(0)) Then
                        chain.RemoveAt(chain.Count - 1)
                        closed = True
                        Exit While
                    End If
                    Dim found = -1, flipped = False
                    For k = 0 To edges.Count - 1
                        If used(k) Then Continue For
                        If same(edges(k).A, tail) Then
                            found = k
                            Exit For
                        End If
                        If same(edges(k).B, tail) Then
                            found = k : flipped = True
                            Exit For
                        End If
                    Next
                    If found < 0 Then Exit While
                    used(found) = True
                    chain.Add(If(flipped, edges(found).A, edges(found).B))
                End While
                If closed AndAlso chain.Count >= 3 Then loops.Add(chain)
            Next
            Return loops
        End Function

        ''' <summary>Ahel tagasi joonteks ja kaarteks: teadaoleval ringil olevad järjestikused tipud on kaar, samal sirgel olevad lõigud üks joon.</summary>
        Private Shared Function ToSegments(chain As List(Of Pt), circles As List(Of (X As Double, Y As Double, R As Double))) As List(Of DrawSegment)
            Dim n = chain.Count
            Dim owner(n - 1) As Integer
            For i = 0 To n - 1
                owner(i) = -1
                For c = 0 To circles.Count - 1
                    If Math.Abs(Math.Sqrt((chain(i).X - circles(c).X) ^ 2 + (chain(i).Y - circles(c).Y) ^ 2) - circles(c).R) < 0.0002 Then
                        owner(i) = c
                        Exit For
                    End If
                Next
            Next
            ' Alusta tipust, kus ring vahetub, et kaar ei jääks alguse kohalt pooleks.
            Dim first = 0
            For i = 0 To n - 1
                If owner(i) <> owner((i + n - 1) Mod n) OrElse owner(i) < 0 Then
                    first = i
                    Exit For
                End If
            Next
            Dim result As New List(Of DrawSegment)
            Dim index = 0
            While index < n
                Dim a = chain((first + index) Mod n)
                Dim circle = owner((first + index) Mod n)
                Dim run = 1
                If circle >= 0 Then
                    While index + run <= n AndAlso owner((first + index + run) Mod n) = circle AndAlso run < n
                        run += 1
                    End While
                    run -= 1
                End If
                If circle >= 0 AndAlso run >= 2 Then
                    Dim last = chain((first + index + run) Mod n), mid = chain((first + index + 1) Mod n)
                    Dim centre = circles(circle)
                    Dim turn = (a.X - centre.X) * (mid.Y - centre.Y) - (a.Y - centre.Y) * (mid.X - centre.X)
                    Dim startAngle = Math.Atan2(a.Y - centre.Y, a.X - centre.X), endAngle = Math.Atan2(last.Y - centre.Y, last.X - centre.X)
                    If turn > 0 Then
                        result.Add(New DrawSegment With {.IsArc = True, .CX = centre.X, .CY = centre.Y, .R = centre.R, .A0 = startAngle, .A1 = endAngle,
                                                         .X1 = a.X, .Y1 = a.Y, .X2 = last.X, .Y2 = last.Y})
                    Else
                        result.Add(New DrawSegment With {.IsArc = True, .CX = centre.X, .CY = centre.Y, .R = centre.R, .A0 = endAngle, .A1 = startAngle,
                                                         .X1 = a.X, .Y1 = a.Y, .X2 = last.X, .Y2 = last.Y})
                    End If
                    index += run
                Else
                    Dim b = chain((first + index + 1) Mod n)
                    result.Add(DrawSegment.Line(a.X, a.Y, b.X, b.Y))
                    index += 1
                End If
            End While
            ' Samal sirgel järjestikused jooned üheks.
            Dim merged = True
            While merged AndAlso result.Count > 3
                merged = False
                For i = 0 To result.Count - 1
                    Dim p = result(i), q = result((i + 1) Mod result.Count)
                    If p.IsArc OrElse q.IsArc Then Continue For
                    Dim length = Math.Sqrt((q.X2 - p.X1) ^ 2 + (q.Y2 - p.Y1) ^ 2)
                    If length < Tiny Then Continue For
                    Dim off = Math.Abs((q.X2 - p.X1) * (p.Y2 - p.Y1) - (q.Y2 - p.Y1) * (p.X2 - p.X1)) / length
                    If off > 0.00001 OrElse (p.X2 - p.X1) * (q.X2 - q.X1) + (p.Y2 - p.Y1) * (q.Y2 - q.Y1) <= 0 Then Continue For
                    result(i) = DrawSegment.Line(p.X1, p.Y1, q.X2, q.Y2)
                    result.RemoveAt((i + 1) Mod result.Count)
                    merged = True
                    Exit For
                Next
            End While
            Return result
        End Function

        ' ---- fail ----

        ''' <summary>Laotus paindejoonte kihiga: kontuur kihil 0, painded kihtidel Bend Lines Up / Down, nurk ja raadius tekstina
        ''' joone kõrval, paksus tekstina (t=…). Lehemeister loeb sellise faili painetega tagasi.</summary>
        Public Function ToDxf() As DxfDocument
            Dim built = Build()
            If built.Problem <> "" Then Throw New InvalidDataException(built.Problem)
            Return BendLayerDxf(built.Blank, built.Marks, Thickness)
        End Function

        ''' <summary>1.28.2 (kasutaja 24.12.2026: Painutuses avatud detail otse Joonestusse): sama fail valmis laotusest – lõikekontuur
        ''' ja avad kihil 0, painded kihtidel Bend Lines Up / Down, nurk ja raadius tekstina joone kõrval, paksus tekstina (t=…).
        ''' textHeight on paindeteksti kõrgus millimeetrites (suurel detailil suurem, et tekst oleks joonisel loetav).</summary>
        Public Shared Function BendLayerDxf(blank As FlatBlank, marks As IEnumerable(Of DrawingBendMark), thickness As Double, Optional textHeight As Double = 2.5) As DxfDocument
            If blank Is Nothing OrElse blank.Contour Is Nothing OrElse blank.Contour.Count = 0 Then Throw New InvalidDataException("Lahtilaotuse kontuur puudub.")
            Return BendLayerDxf(blank.Contour, blank.Holes, blank.Cutouts, marks, thickness, textHeight)
        End Function

        ''' <summary>1.40.0: sama fail otse kontuuri lõikudest (Joonestuse 3D lehtdetail).</summary>
        Public Shared Function BendLayerDxf(contour As IEnumerable(Of DrawSegment), holes As IEnumerable(Of FlatBlank.Hole), cutouts As IEnumerable(Of List(Of DrawSegment)),
                                            marks As IEnumerable(Of DrawingBendMark), thickness As Double, textHeight As Double) As DxfDocument
            Dim outer = contour.ToList()
            Dim document As New DxfDocument()
            document.DrawingVariables.InsUnits = Units.DrawingUnits.Millimeters
            For Each segment In outer.Concat(cutouts.SelectMany(Function(c) c))
                If segment.IsArc Then
                    document.Entities.Add(New Arc(New Vector2(segment.CX, segment.CY), segment.R, segment.A0 * 180 / Math.PI, segment.A1 * 180 / Math.PI))
                Else
                    document.Entities.Add(New Line(New Vector2(segment.X1, segment.Y1), New Vector2(segment.X2, segment.Y2)))
                End If
            Next
            For Each hole In holes
                document.Entities.Add(New Circle(New Vector2(hole.X, hole.Y), hole.Diameter / 2))
            Next
            AddBendLayers(document, marks, thickness, outer.Min(Function(s) Math.Min(s.X1, s.X2)), outer.Min(Function(s) Math.Min(s.Y1, s.Y2)), textHeight)
            Return document
        End Function

        ' Paindejooned kihtidel Bend Lines Up / Down, nurk ja raadius tekstina joone keskkoha kõrval (teksti alumine vasak nurk; lugeja
        ' otsib teksti kuni 10 mm kauguselt joonest, seepärast jääb vahe väikeseks ka suure teksti korral), paksus kontuuri all.
        Private Shared Sub AddBendLayers(document As DxfDocument, marks As IEnumerable(Of DrawingBendMark), thickness As Double, minX As Double, minY As Double, textHeight As Double)
            Dim inv = CultureInfo.InvariantCulture
            Dim scale = Math.Max(1.0, textHeight / 2.5)
            Dim gap = Math.Min(1.7 * scale, 4.0)
            Dim upLayer As New Layer("Bend Lines Up") With {.Color = AciColor.Green}
            Dim downLayer As New Layer("Bend Lines Down") With {.Color = AciColor.Green}
            Dim textLayer As New Layer("Bend Dimensions")
            For Each mark In marks
                document.Entities.Add(New Line(New Vector2(mark.X1, mark.Y1), New Vector2(mark.X2, mark.Y2)) With {.Layer = If(mark.Up, upLayer, downLayer)})
                ' Nurgata märge (jooniselt lugemata): teksti ei kirjutata, tagasi lugedes küsib Painutus nurga üle.
                If Double.IsNaN(mark.Angle) Then Continue For
                Dim text = mark.Angle.ToString("0.##", inv) & "°" & If(Double.IsNaN(mark.Radius), "", " R" & mark.Radius.ToString("0.##", inv))
                Dim dx = mark.X2 - mark.X1, dy = mark.Y2 - mark.Y1
                Dim length = Math.Max(Tiny, Math.Sqrt(dx * dx + dy * dy))
                document.Entities.Add(New MText(text, New Vector2((mark.X1 + mark.X2) / 2 - dy / length * gap, (mark.Y1 + mark.Y2) / 2 + dx / length * gap), 2.5 * scale) With {
                    .Layer = textLayer, .AttachmentPoint = If(scale > 1.0, MTextAttachmentPoint.BottomLeft, MTextAttachmentPoint.TopLeft)})
            Next
            If thickness > 0 Then
                document.Entities.Add(New MText("t=" & thickness.ToString("0.##", inv), New Vector2(minX, minY - 12 * scale), 3.5 * scale) With {.Layer = textLayer})
            End If
            Dim neutral = marks.Select(Function(mark) mark.KFactor).Where(Function(value) Not Double.IsNaN(value)).DefaultIfEmpty(Double.NaN).First()
            If Not Double.IsNaN(neutral) Then
                document.Entities.Add(New MText("K=" & neutral.ToString("0.####", inv), New Vector2(minX, minY - 18 * scale), 2.5 * scale) With {.Layer = textLayer})
            End If
        End Sub

        ''' <summary>Salvestab laotuse DXF-ina; olemasolev fail kirjutatakse üle ainult siis, kui overwrite on True.</summary>
        Public Sub Save(fileName As String, overwrite As Boolean)
            Dim document = ToDxf()
            If File.Exists(fileName) AndAlso Not overwrite Then Throw New IOException("Fail on juba olemas: " & fileName)
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(fileName)))
            Using stream As New FileStream(fileName, FileMode.Create, FileAccess.Write, FileShare.None)
                If Not document.Save(stream) Then Throw New IOException("DXF-i kirjutamine ebaõnnestus: " & fileName)
            End Using
        End Sub

        ''' <summary>Laeb joonise muutmiseks: laotus paindejoontega (kihid või märked) või ainult kontuur. Nurgad jäävad muutmata,
        ''' kuni kasutaja neile töötluse valib.</summary>
        Public Shared Function FromFile(fileName As String) As FlatSketch
            Dim sketch As New FlatSketch With {.Name = Path.GetFileNameWithoutExtension(fileName), .DefaultRelief = SketchRelief.Keep}
            Dim blank As FlatBlank = Nothing
            Dim marks As IEnumerable(Of DrawingBendMark) = Array.Empty(Of DrawingBendMark)()
            Dim sheet As DrawingSheetBends = Nothing
            Try
                sheet = DrawingSheetBends.Read(fileName)
            Catch ex As Exception When TypeOf ex Is InvalidDataException OrElse TypeOf ex Is NotSupportedException OrElse TypeOf ex Is IOException OrElse TypeOf ex Is ArgumentException OrElse TypeOf ex Is InvalidOperationException
            End Try
            If sheet IsNot Nothing AndAlso sheet.Blank IsNot Nothing AndAlso sheet.Marks.Count > 0 Then
                blank = sheet.Blank
                marks = sheet.Marks
                If sheet.Facts IsNot Nothing AndAlso Double.IsFinite(sheet.Facts.Thickness) AndAlso sheet.Facts.Thickness > 0 Then sketch.Thickness = sheet.Facts.Thickness
            Else
                blank = FlatBlank.Load(fileName)
            End If
            sketch.Outline.AddRange(blank.Contour)
            For Each hole In blank.Holes
                sketch.Holes.Add(New SketchHole With {.X = hole.X, .Y = hole.Y, .Diameter = hole.Diameter})
            Next
            For Each cutout In blank.Cutouts
                sketch.Cutouts.Add(cutout.ToList())
            Next
            For Each mark In marks
                sketch.Bends.Add(New SketchBend With {.X1 = mark.X1, .Y1 = mark.Y1, .X2 = mark.X2, .Y2 = mark.Y2, .Up = mark.Up, .Radius = mark.Radius,
                                                      .Angle = If(Double.IsNaN(mark.Angle), 90, mark.Angle)})
            Next
            sketch.RefreshCorners()
            Return sketch
        End Function
    End Class
End Namespace
