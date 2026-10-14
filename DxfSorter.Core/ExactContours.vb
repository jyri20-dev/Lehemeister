Imports netDxf
Imports netDxf.Entities

' E3a „Lõikedetail“ täpsed kaared (kavand §11.2, algoritm docs/cut-part.md §2): DrawingPrep teegi valitud rõngad (tipud
' joonisühikutes; kaared, ringid ja kõverad lõigud on teegis tükeldatud kõõluveaga kuni 0,02) seotakse tagasi algjoonise LINE-,
' ARC-, CIRCLE- ja LWPOLYLINE-lõikudega. Teek ei hoia kontuuri ja algobjekti seost, seega seos tehakse geomeetriliselt.
' Tulemus on algobjekti täpne geomeetria (sirge otspunktid, kaare keskpunkt ja raadius). Rõnga osa, millele vastet ei leita
' (SPLINE, ELLIPSE, vahe, loetamatu algfail), jääb teegi tippudest sirglõikudeks ja märgitakse (Approximation).
Public Enum ContourPieceKind
    Line
    Arc
    Approximation
End Enum

Public NotInheritable Class ContourPiece
    Friend Sub New(kind As ContourPieceKind, start As Vector2, finish As Vector2, center As Vector2, radius As Double, sweep As Double, sourceKind As String)
        Me.Kind = kind : Me.Start = start : Me.Finish = finish : Me.Center = center : Me.Radius = radius : Me.Sweep = sweep : Me.SourceKind = sourceKind
    End Sub
    Public ReadOnly Property Kind As ContourPieceKind
    Public ReadOnly Property Start As Vector2
    Public ReadOnly Property Finish As Vector2
    ' Kaarel: algobjekti keskpunkt ja raadius; märgiga kaare nurk radiaanides (+ = vastupäeva). Sirgel 0.
    Public ReadOnly Property Center As Vector2
    Public ReadOnly Property Radius As Double
    Public ReadOnly Property Sweep As Double
    ' Algobjekti liik (LINE, ARC, CIRCLE, LWPOLYLINE, ELLIPSE, POLYLINE); lähendusel lähenduse põhjus (SPLINE, GAP …).
    Public ReadOnly Property SourceKind As String
    ' LWPOLYLINE-i tipu kumerus: tan(nurk / 4).
    Public ReadOnly Property Bulge As Double
        Get
            Return If(Kind = ContourPieceKind.Arc, Math.Tan(Sweep / 4), 0.0)
        End Get
    End Property
End Class

Public NotInheritable Class MappedContour
    Friend Sub New(pieces As List(Of ContourPiece), approximatedEdges As Integer, kinds As IEnumerable(Of String))
        Me.Pieces = pieces.AsReadOnly()
        Me.ApproximatedEdges = approximatedEdges
        ApproximationKinds = kinds.Distinct(StringComparer.Ordinal).OrderBy(Function(k) k, StringComparer.Ordinal).ToList().AsReadOnly()
    End Sub
    Public ReadOnly Property Pieces As IReadOnlyList(Of ContourPiece)
    ' Teegi rõnga lõigud, millele algobjekti ei leitud (0 = täpne kontuur).
    Public ReadOnly Property ApproximatedEdges As Integer
    Public ReadOnly Property ApproximationKinds As IReadOnlyList(Of String)
    ' Terve ring (üks kaar 360°): kirjutatakse CIRCLE-na.
    Public ReadOnly Property IsCircle As Boolean
        Get
            Return Pieces.Count = 1 AndAlso Pieces(0).Kind = ContourPieceKind.Arc AndAlso Math.Abs(Math.Abs(Pieces(0).Sweep) - 2 * Math.PI) < 0.000000001
        End Get
    End Property
    ' Märgiga pindala koos kaaresegmentidega (vastupäeva positiivne), joonisühikutes.
    Public ReadOnly Property SignedArea As Double
        Get
            If IsCircle Then Return Math.Sign(Pieces(0).Sweep) * Math.PI * Pieces(0).Radius * Pieces(0).Radius
            Dim area = 0.0
            For Each piece In Pieces
                area += (piece.Start.X * piece.Finish.Y - piece.Finish.X * piece.Start.Y) / 2
                If piece.Kind = ContourPieceKind.Arc Then
                    Dim chord = Vector2.Distance(piece.Start, piece.Finish)
                    Dim theta = piece.Sweep
                    Dim r = chord / (2 * Math.Sin(Math.Abs(theta) / 2))
                    area += r * r / 2 * (theta - Math.Sin(theta))
                End If
            Next
            Return area
        End Get
    End Property
End Class

Public NotInheritable Class ExactContourMap
    Friend Sub New(contours As List(Of MappedContour), items As List(Of SourceItem), used As HashSet(Of SourceItem), problems As List(Of String))
        Me.Contours = contours.AsReadOnly()
        Me.Items = items.AsReadOnly()
        UsedItems = used
        SourceEntities = items.Select(Function(item) item.Entity).ToList().AsReadOnly()
        UsedSourceEntities = New HashSet(Of EntityObject)(used.Select(Function(item) item.Entity))
        Me.Problems = problems.AsReadOnly()
    End Sub
    Public ReadOnly Property Contours As IReadOnlyList(Of MappedContour)
    ' Algjoonise geomeetria, millega rõngad seoti (SourceGeometry.Collect; tühi, kui algfaili ei saanud lugeda). Lõikedetaili eksport
    ' kasutab sama loendit, mitte ei kogu uuesti: Insert.Explode teeb igal kutsel uued koopiad, mida UsedItems ei tunne.
    Friend ReadOnly Property Items As IReadOnlyList(Of SourceItem)
    ' Items-i objektid, mille geomeetria on lõikes (ka sama lõiku katvad duplikaadid): need ei lähe kihtidele BEND ega ANNOTATION.
    ' Objekti, mitte mudeliruumi omaniku täpsusega: plokina joonistatud detaili lõikejooned on kasutatud, sama ploki painutus- ja
    ' märgistusjooned mitte.
    Friend ReadOnly Property UsedItems As IReadOnlyCollection(Of SourceItem)
    ' Items ja UsedItems avalikult objektidena (kontrollide jaoks): mudeliruumi objekt või ploki lahti võetud objekt maailmakoordinaatides.
    Public ReadOnly Property SourceEntities As IReadOnlyList(Of EntityObject)
    Public ReadOnly Property UsedSourceEntities As IReadOnlyCollection(Of EntityObject)
    ' Algfaili lugemise probleemid (loetamatu algfail, lahti võtmata plokk).
    Public ReadOnly Property Problems As IReadOnlyList(Of String)
End Class

Public NotInheritable Class ExactContours
    ' Tipu kaugus algobjektist joonisühikutes (kavand §11.2).
    Public Const Tolerance As Double = 0.02
    ' Teegi CurveTessellation: kõõluviga 0,02 ja kuni 1024 lõiku kõvera kohta (suure raadiusega kaarel võib kõõluviga olla suurem).
    Public Const LibraryChordTolerance As Double = 0.02
    Public Const LibraryMaxSegments As Integer = 1024
    ' Teegi kõõl ei ole kunagi pikem kui 1/8 täisringist.
    Private Const MaxChordAngle As Double = Math.PI / 4 + 0.000000001
    Private Const TwoPi As Double = 2 * Math.PI
    ' Ühenduspunkt võib tipust olla kuni teegi vahede sulgemise piirini (DxfContourBuilder.CloseTol): teegi sõlm on lauge lõikumise korral
    ' kõõlul kaugel tegelikust lõikepunktist.
    Private Const JunctionLimit As Double = 0.25
    ' LWPOLYLINE-i lõik, mille kumerus on alla selle, on sirge. Nool on |b| · kõõl / 2 ja kaare raadius kõõl / (4|b|); alla 1e-8 on nool
    ' väiksem kui keskpunkti kaudu arvutatud ühenduspunktide ümardusviga (raadius × 2,2e-16), seega sirge on kaarest täpsem. Teek ei
    ' tükelda sellist lõiku (nool alla kõõluvea 0,02; lisanduda võib ainult veerandpunkt).
    Private Const StraightBulge As Double = 0.00000001

    Private Sub New()
    End Sub

    Private NotInheritable Class Primitive
        Public IsArc As Boolean
        Public A As Vector2
        Public B As Vector2
        Public C As Vector2
        Public R As Double
        Public A0 As Double
        Public S As Double
        Public Allowance As Double
        Public Kind As String
        Public Rank As Integer
        Public Item As SourceItem
        Public MinX As Double, MinY As Double, MaxX As Double, MaxY As Double
    End Class

    Private NotInheritable Class Other
        Public Kind As String
        Public MinX As Double, MinY As Double, MaxX As Double, MaxY As Double
    End Class

    ''' <summary>Seob rõngad algjoonisega. source = Nothing (algfaili ei saanud lugeda): kõik rõngad lähendatakse põhjusega SOURCE.</summary>
    Public Shared Function Map(source As DxfDocument, rings As IReadOnlyList(Of IReadOnlyList(Of Vector2))) As ExactContourMap
        Dim problems As New List(Of String)
        Dim primitives As New List(Of Primitive), others As New List(Of Other)
        Dim items = If(source Is Nothing, New List(Of SourceItem), SourceGeometry.Collect(source, problems))
        For Each item In items
            AddPrimitives(item, primitives, others)
        Next
        Dim used As New HashSet(Of SourceItem)
        Dim result As New List(Of MappedContour)
        For Each ring In rings
            result.Add(MapRing(ring, primitives, others, used, source Is Nothing))
        Next
        Return New ExactContourMap(result, items, used, problems)
    End Function

    Private Shared Sub AddPrimitives(item As SourceItem, primitives As List(Of Primitive), others As List(Of Other))
        Dim rank = If(CutPartLayers.Role(item.Layer) = CutPartRole.Cut, 0, 1)
        Dim entity = item.Entity
        Select Case True
            Case TypeOf entity Is Line
                Dim line = DirectCast(entity, Line)
                If Math.Abs(line.StartPoint.Z - line.EndPoint.Z) > 0.000001 * Math.Max(1, (line.EndPoint - line.StartPoint).Modulus()) Then Return
                AddSegment(primitives, New Vector2(line.StartPoint.X, line.StartPoint.Y), New Vector2(line.EndPoint.X, line.EndPoint.Y), "LINE", rank, item)
            Case TypeOf entity Is Arc
                Dim arc = DirectCast(entity, Arc)
                Dim sign = SourceGeometry.OcsSign(arc.Normal)
                If sign = 0 Then Return
                Dim sweep = ((arc.EndAngle - arc.StartAngle) Mod 360 + 360) Mod 360
                If sweep < 0.000000001 Then sweep = 360
                AddArc(primitives, New Vector2(arc.Center.X, arc.Center.Y), arc.Radius, arc.StartAngle * Math.PI / 180, sweep * Math.PI / 180, sign, "ARC", rank, item)
            Case TypeOf entity Is Circle
                Dim circle = DirectCast(entity, Circle)
                Dim sign = SourceGeometry.OcsSign(circle.Normal)
                If sign = 0 Then Return
                AddArc(primitives, New Vector2(circle.Center.X, circle.Center.Y), circle.Radius, 0, TwoPi, sign, "CIRCLE", rank, item)
            Case TypeOf entity Is Ellipse
                Dim ellipse = DirectCast(entity, Ellipse)
                Dim sign = SourceGeometry.OcsSign(ellipse.Normal)
                ' Võrdsete telgedega ELLIPSE on ring või kaar (nt peegeldatud ploki ring pärast Insert.Explode-i).
                If sign <> 0 AndAlso ellipse.MajorAxis > 0 AndAlso Math.Abs(ellipse.MajorAxis - ellipse.MinorAxis) <= 0.000000001 * ellipse.MajorAxis Then
                    Dim sweep = If(ellipse.IsFullEllipse, 360.0, ((ellipse.EndAngle - ellipse.StartAngle) Mod 360 + 360) Mod 360)
                    If sweep < 0.000000001 Then sweep = 360
                    Dim startAngle = If(ellipse.IsFullEllipse, 0.0, ellipse.StartAngle) + ellipse.Rotation
                    AddArc(primitives, New Vector2(ellipse.Center.X, ellipse.Center.Y), ellipse.MajorAxis / 2, startAngle * Math.PI / 180, sweep * Math.PI / 180, sign, "ELLIPSE", rank, item)
                Else
                    Dim r = ellipse.MajorAxis / 2
                    others.Add(New Other With {.Kind = "ELLIPSE", .MinX = ellipse.Center.X - r, .MinY = ellipse.Center.Y - r, .MaxX = ellipse.Center.X + r, .MaxY = ellipse.Center.Y + r})
                End If
            Case TypeOf entity Is Polyline2D
                Dim poly = DirectCast(entity, Polyline2D)
                Dim sign = SourceGeometry.OcsSign(poly.Normal)
                Dim vertices = poly.Vertexes
                If vertices.Count < 2 Then Return
                If sign = 0 OrElse poly.SmoothType <> PolylineSmoothType.NoSmooth Then
                    ' Kõveraks silutud polüjoon (PEDIT spline) on oma raami sees.
                    others.Add(BoxOf("LWPOLYLINE", vertices.Select(Function(v) New Vector2(If(sign = 0, 1, sign) * v.Position.X, v.Position.Y))))
                    Return
                End If
                Dim count = If(poly.IsClosed, vertices.Count, vertices.Count - 1)
                For i = 0 To count - 1
                    Dim a = vertices(i).Position, b = vertices((i + 1) Mod vertices.Count).Position
                    Dim bulge = vertices(i).Bulge
                    Dim chord = Vector2.Distance(a, b)
                    If Math.Abs(bulge) < StraightBulge OrElse chord < 0.000000000001 OrElse Not Double.IsFinite(bulge) Then
                        AddSegment(primitives, New Vector2(sign * a.X, a.Y), New Vector2(sign * b.X, b.Y), "LWPOLYLINE", rank, item)
                    Else
                        ' Kumeruse keskpunkt objektikoordinaatides (sama valem mis teegi CurveTessellation.BulgeInterior-is).
                        Dim k = (1 - bulge * bulge) / (4 * bulge)
                        Dim cx = (a.X + b.X) / 2 - (b.Y - a.Y) * k, cy = (a.Y + b.Y) / 2 + (b.X - a.X) * k
                        Dim radius = chord * (1 + bulge * bulge) / (4 * Math.Abs(bulge))
                        AddArc(primitives, New Vector2(cx, cy), radius, Math.Atan2(a.Y - cy, a.X - cx), 4 * Math.Atan(bulge), sign, "LWPOLYLINE", rank, item, ocsCenter:=True)
                    End If
                Next
            Case TypeOf entity Is Polyline3D
                Dim poly = DirectCast(entity, Polyline3D)
                Dim vertices = poly.Vertexes
                If vertices.Count < 2 Then Return
                If poly.SmoothType <> PolylineSmoothType.NoSmooth OrElse vertices.Max(Function(v) v.Z) - vertices.Min(Function(v) v.Z) > 0.000001 Then
                    others.Add(BoxOf("POLYLINE", vertices.Select(Function(v) New Vector2(v.X, v.Y))))
                    Return
                End If
                Dim count = If(poly.IsClosed, vertices.Count, vertices.Count - 1)
                For i = 0 To count - 1
                    Dim a = vertices(i), b = vertices((i + 1) Mod vertices.Count)
                    AddSegment(primitives, New Vector2(a.X, a.Y), New Vector2(b.X, b.Y), "POLYLINE", rank, item)
                Next
            Case TypeOf entity Is Spline
                Dim spline = DirectCast(entity, Spline)
                ' B-splain on oma juhtpunktide kumera katte sees; sobituspunktidega splain läbib oma punkte.
                Dim points = If(spline.ControlPoints IsNot Nothing AndAlso spline.ControlPoints.Length > 0, spline.ControlPoints.AsEnumerable(), If(spline.FitPoints, New List(Of Vector3)).AsEnumerable())
                If points.Any() Then others.Add(BoxOf("SPLINE", points.Select(Function(v) New Vector2(v.X, v.Y))))
        End Select
    End Sub

    Private Shared Function BoxOf(kind As String, points As IEnumerable(Of Vector2)) As Other
        Dim list = points.ToList()
        Return New Other With {.Kind = kind, .MinX = list.Min(Function(p) p.X), .MinY = list.Min(Function(p) p.Y), .MaxX = list.Max(Function(p) p.X), .MaxY = list.Max(Function(p) p.Y)}
    End Function

    Private Shared Sub AddSegment(primitives As List(Of Primitive), a As Vector2, b As Vector2, kind As String, rank As Integer, item As SourceItem)
        If Not (Double.IsFinite(a.X) AndAlso Double.IsFinite(a.Y) AndAlso Double.IsFinite(b.X) AndAlso Double.IsFinite(b.Y)) Then Return
        primitives.Add(New Primitive With {.IsArc = False, .A = a, .B = b, .Kind = kind, .Rank = rank, .Item = item,
                       .MinX = Math.Min(a.X, b.X), .MinY = Math.Min(a.Y, b.Y), .MaxX = Math.Max(a.X, b.X), .MaxY = Math.Max(a.Y, b.Y)})
    End Sub

    ' Kaar objektikoordinaatides (algusnurk ja märgiga nurk vastupäeva): sign = -1 peegeldab x-telje (normaal -Z). Ringi ja kaare keskpunkt
    ' on netDxf-is maailmakoordinaatides (ocsCenter = False); LWPOLYLINE-i kumeruse keskpunkt arvutati objektikoordinaatides (ocsCenter = True).
    Private Shared Sub AddArc(primitives As List(Of Primitive), center As Vector2, radius As Double, startAngle As Double, sweep As Double, sign As Integer, kind As String, rank As Integer, item As SourceItem, Optional ocsCenter As Boolean = False)
        If Not (radius > 0) OrElse Not Double.IsFinite(radius) OrElse Not Double.IsFinite(center.X) OrElse Not Double.IsFinite(center.Y) Then Return
        Dim c = If(ocsCenter, New Vector2(sign * center.X, center.Y), center)
        Dim a0 = If(sign < 0, Math.PI - startAngle, startAngle)
        Dim s = If(sign < 0, -sweep, sweep)
        Dim allowance = Math.Max(LibraryChordTolerance, radius * (1 - Math.Cos(Math.Abs(s) / (2 * LibraryMaxSegments))))
        primitives.Add(New Primitive With {.IsArc = True, .C = c, .R = radius, .A0 = a0, .S = s, .Allowance = allowance, .Kind = kind, .Rank = rank, .Item = item,
                       .A = New Vector2(c.X + radius * Math.Cos(a0), c.Y + radius * Math.Sin(a0)),
                       .B = New Vector2(c.X + radius * Math.Cos(a0 + s), c.Y + radius * Math.Sin(a0 + s)),
                       .MinX = c.X - radius, .MinY = c.Y - radius, .MaxX = c.X + radius, .MaxY = c.Y + radius})
    End Sub

    Private Shared Function Normalize(angle As Double) As Double
        Dim a = angle Mod TwoPi
        If a <= -Math.PI Then a += TwoPi
        If a > Math.PI Then a -= TwoPi
        Return a
    End Function

    Private Shared Function InSpan(p As Primitive, angle As Double, slack As Double) As Boolean
        If Math.Abs(p.S) >= TwoPi - 0.000000000001 Then Return True
        Dim u = ((angle - p.A0) * Math.Sign(p.S)) Mod TwoPi
        If u < 0 Then u += TwoPi
        Return u <= Math.Abs(p.S) + slack OrElse u >= TwoPi - slack
    End Function

    ' Tipp on algobjektil: sirgel kuni Tolerance, kaarel lisaks teegi lubatud kõõluviga (T- ja lõikumissõlmed on kõõlul).
    Private Shared Function Near(p As Primitive, v As Vector2) As Boolean
        If p.IsArc Then
            Dim d = Vector2.Distance(v, p.C)
            If d < 0.000000000001 OrElse Math.Abs(d - p.R) > Tolerance + p.Allowance Then Return False
            Return InSpan(p, Math.Atan2(v.Y - p.C.Y, v.X - p.C.X), Tolerance / p.R)
        End If
        Dim dx = p.B.X - p.A.X, dy = p.B.Y - p.A.Y
        Dim length2 = dx * dx + dy * dy
        If length2 < 1.0E-24 Then Return Vector2.Distance(v, p.A) <= Tolerance
        Dim length = Math.Sqrt(length2)
        Dim t = ((v.X - p.A.X) * dx + (v.Y - p.A.Y) * dy) / length2
        If t < -Tolerance / length OrElse t > 1 + Tolerance / length Then Return False
        Return Math.Abs(dx * (v.Y - p.A.Y) - dy * (v.X - p.A.X)) / length <= Tolerance
    End Function

    ' Rõnga lõik p→q kuulub algobjektile: mõlemad otsad on sellel (Near) ja kaarel on lõik selle kaare kõõl (lühike, keskkoht kaare ulatuses,
    ' kõõlu keskpunkti kaugus ringist lubatud piires). Kõõlu kontroll hoiab ära, et ringi peal olevate tippudega sirge seotaks ringiga.
    Private Shared Function Covers(p As Primitive, a As Vector2, b As Vector2) As Boolean
        If Not p.IsArc Then Return True
        Dim fa = Math.Atan2(a.Y - p.C.Y, a.X - p.C.X), fb = Math.Atan2(b.Y - p.C.Y, b.X - p.C.X)
        Dim delta = Normalize(fb - fa)
        If Math.Abs(delta) > MaxChordAngle Then Return False
        If Not InSpan(p, fa + delta / 2, Tolerance / p.R) Then Return False
        Dim middle = New Vector2((a.X + b.X) / 2, (a.Y + b.Y) / 2)
        Return Math.Abs(Vector2.Distance(middle, p.C) - p.R) <= Tolerance + p.Allowance
    End Function

    Private Shared Function MapRing(ring As IReadOnlyList(Of Vector2), primitives As List(Of Primitive), others As List(Of Other), used As HashSet(Of SourceItem), noSource As Boolean) As MappedContour
        Dim n = ring.Count
        If n < 3 Then Throw New ArgumentException("Kontuuris peab olema vähemalt kolm tippu.")
        Dim grid = New PrimitiveGrid(ring, primitives)
        Dim nearSets(n - 1) As HashSet(Of Integer)
        For i = 0 To n - 1
            Dim vertex = ring(i)
            nearSets(i) = New HashSet(Of Integer)(grid.Candidates(vertex).Where(Function(index) Near(primitives(index), vertex)))
        Next
        ' coverSets(e): algobjektid, millel on rõnga lõik e = ring(e) → ring(e + 1).
        Dim coverSets(n - 1) As HashSet(Of Integer)
        For e = 0 To n - 1
            Dim a = ring(e), b = ring((e + 1) Mod n)
            Dim common = New HashSet(Of Integer)(nearSets(e))
            common.IntersectWith(nearSets((e + 1) Mod n))
            common.RemoveWhere(Function(index) Not Covers(primitives(index), a, b))
            coverSets(e) = common
        Next
        ' Algus: lõik, mille eelmisega ühist algobjekti ei ole; kui sellist pole, algab rõngas lõigust 0 (ümberringi liitmine allpool).
        Dim start = Enumerable.Range(0, n).FirstOrDefault(Function(e) Not coverSets(e).Overlaps(coverSets((e + n - 1) Mod n)), -1)
        Dim wraps = start < 0
        If wraps Then start = 0
        ' Kogu rõngas ühel algobjektil (ring): üks jooks.
        Dim all = New HashSet(Of Integer)(coverSets(0))
        For e = 1 To n - 1
            all.IntersectWith(coverSets(e))
        Next
        Dim runs As New List(Of (First As Integer, Count As Integer, Candidates As HashSet(Of Integer)))
        If all.Count > 0 Then
            runs.Add((0, n, all))
        Else
            Dim e = start, done = 0
            While done < n
                Dim current = New HashSet(Of Integer)(coverSets(e))
                Dim first = e, count = 1
                If current.Count = 0 Then
                    While done + count < n AndAlso coverSets((first + count) Mod n).Count = 0
                        count += 1
                    End While
                Else
                    While done + count < n
                        Dim following = coverSets((first + count) Mod n)
                        If Not current.Overlaps(following) Then Exit While
                        current.IntersectWith(following)
                        count += 1
                    End While
                End If
                runs.Add((first, count, current))
                done += count
                e = (first + count) Mod n
            End While
            ' Ümberringi: viimane ja esimene jooks samal algobjektil liidetakse.
            If wraps AndAlso runs.Count > 1 AndAlso runs(0).Candidates.Count > 0 AndAlso runs(runs.Count - 1).Candidates.Overlaps(runs(0).Candidates) Then
                Dim last = runs(runs.Count - 1)
                Dim merged = New HashSet(Of Integer)(last.Candidates)
                merged.IntersectWith(runs(0).Candidates)
                runs(0) = (last.First, last.Count + runs(0).Count, merged)
                runs.RemoveAt(runs.Count - 1)
            End If
        End If
        ' Jooksu algobjekt: lõikekihil enne mitte-lõikekihti, siis failijärjekord.
        Dim chosen = runs.Select(Function(run) If(run.Candidates.Count = 0, -1, run.Candidates.OrderBy(Function(index) primitives(index).Rank).ThenBy(Function(index) primitives(index).Item.Index).ThenBy(Function(index) index).First())).ToList()
        For r = 0 To runs.Count - 1
            If chosen(r) < 0 Then Continue For
            For k = 0 To runs(r).Count - 1
                For Each index In coverSets((runs(r).First + k) Mod n)
                    used.Add(primitives(index).Item)
                Next
            Next
        Next
        ' Ühenduspunktid: kahe algobjekti lõikepunkt (sirge pikendus ja ring), kui see on tipu lähedal (teegi sõlm võib olla kõõlul või
        ' ülejooksu lõikumiskohas); muidu tipp kaarele projitseeritult. Nii jäävad sirge suund ja kaare keskpunkt ning raadius täpseks.
        Dim junction(runs.Count - 1) As Vector2
        For r = 0 To runs.Count - 1
            Dim previous = chosen((r + runs.Count - 1) Mod runs.Count), current = chosen(r)
            junction(r) = JunctionPoint(If(previous >= 0, primitives(previous), Nothing), If(current >= 0, primitives(current), Nothing), ring(runs(r).First))
        Next
        Dim pieces As New List(Of ContourPiece)
        Dim approximated = 0
        Dim kinds As New List(Of String)
        For r = 0 To runs.Count - 1
            Dim run = runs(r)
            Dim startPoint = junction(r), endPoint = junction((r + 1) Mod runs.Count)
            If chosen(r) < 0 Then
                approximated += run.Count
                kinds.AddRange(ApproximationReason(ring, run.First, run.Count, nearSets, others, noSource))
                For k = 0 To run.Count - 1
                    Dim a = If(k = 0, startPoint, ring((run.First + k) Mod n))
                    Dim b = If(k = run.Count - 1, endPoint, ring((run.First + k + 1) Mod n))
                    pieces.Add(New ContourPiece(ContourPieceKind.Approximation, a, b, Vector2.Zero, 0, 0, Nothing))
                Next
                Continue For
            End If
            Dim p = primitives(chosen(r))
            If Not p.IsArc Then
                pieces.Add(New ContourPiece(ContourPieceKind.Line, startPoint, endPoint, Vector2.Zero, 0, 0, p.Kind))
                Continue For
            End If
            ' Kaare nurk: tippude nurkade summa (läbimise suund), parandatud ühenduspunktide projektsiooniga.
            Dim sweep = 0.0
            For k = 0 To run.Count - 1
                sweep += Normalize(Angle(p, ring((run.First + k + 1) Mod n)) - Angle(p, ring((run.First + k) Mod n)))
            Next
            If run.Count = n Then
                Dim onCircle = Project(p, ring(0))
                pieces.Add(New ContourPiece(ContourPieceKind.Arc, onCircle, onCircle, p.C, p.R, Math.Sign(sweep) * TwoPi, p.Kind))
                Continue For
            End If
            sweep += Normalize(Angle(p, endPoint) - Angle(p, ring((run.First + run.Count) Mod n))) - Normalize(Angle(p, startPoint) - Angle(p, ring(run.First)))
            pieces.Add(New ContourPiece(ContourPieceKind.Arc, startPoint, endPoint, p.C, p.R, sweep, p.Kind))
        Next
        Return New MappedContour(pieces, approximated, kinds)
    End Function

    Private Shared Function JunctionPoint(previous As Primitive, current As Primitive, vertex As Vector2) As Vector2
        If previous IsNot Nothing AndAlso current IsNot Nothing AndAlso previous IsNot current Then
            ' Tipp on juba mõlemal algobjektil (tavaline täpne ühendus, ka puutuja): lõikepunkti ei arvutata, sest puutuja korral on see ebatäpne.
            Dim tight = 0.000000001 * Math.Max(1, Math.Max(Math.Abs(vertex.X), Math.Abs(vertex.Y)))
            If Offset(previous, vertex) <= tight AndAlso Offset(current, vertex) <= tight Then Return vertex
            Dim best As Vector2? = Nothing
            For Each point In Intersections(previous, current)
                If Vector2.Distance(point, vertex) <= JunctionLimit AndAlso OnSpan(previous, point) AndAlso OnSpan(current, point) AndAlso
                   (Not best.HasValue OrElse Vector2.Distance(point, vertex) < Vector2.Distance(best.Value, vertex)) Then best = point
            Next
            If best.HasValue Then Return best.Value
        End If
        If previous IsNot Nothing AndAlso previous.IsArc Then Return Project(previous, vertex)
        If current IsNot Nothing AndAlso current.IsArc Then Return Project(current, vertex)
        ' Sirge ja lähenduse (SPLINE, vahe) ühendus: tipp sirgele, et sirge jääks täpseks; nihke võtab lähendus.
        If previous Is Nothing AndAlso current IsNot Nothing Then Return Project(current, vertex)
        If current Is Nothing AndAlso previous IsNot Nothing Then Return Project(previous, vertex)
        Return vertex
    End Function

    ' Punkti kaugus algobjekti lõputust sirgest või ringist.
    Private Shared Function Offset(p As Primitive, v As Vector2) As Double
        If p.IsArc Then Return Math.Abs(Vector2.Distance(v, p.C) - p.R)
        Dim d = p.B - p.A
        Dim length = d.Modulus()
        If length < 0.000000000001 Then Return Vector2.Distance(v, p.A)
        Return Math.Abs(d.X * (v.Y - p.A.Y) - d.Y * (v.X - p.A.X)) / length
    End Function

    ' Punkt on algobjekti ulatuses (kuni JunctionLimit üle otsa).
    Private Shared Function OnSpan(p As Primitive, v As Vector2) As Boolean
        If p.IsArc Then Return InSpan(p, Math.Atan2(v.Y - p.C.Y, v.X - p.C.X), JunctionLimit / p.R)
        Dim d = p.B - p.A
        Dim length2 = d.X * d.X + d.Y * d.Y
        If length2 < 1.0E-24 Then Return Vector2.Distance(v, p.A) <= JunctionLimit
        Dim t = ((v.X - p.A.X) * d.X + (v.Y - p.A.Y) * d.Y) / length2
        Dim slack = JunctionLimit / Math.Sqrt(length2)
        Return t >= -slack AndAlso t <= 1 + slack
    End Function

    ' Lõikepunktid: sirge = lõputu sirge läbi otspunktide, kaar = terve ring. Paralleelsed sirged ja kontsentrilised ringid: lõikepunkte pole.
    Private Shared Function Intersections(a As Primitive, b As Primitive) As List(Of Vector2)
        Dim result As New List(Of Vector2)
        If Not a.IsArc AndAlso Not b.IsArc Then
            Dim d1 = a.B - a.A, d2 = b.B - b.A
            Dim cross = d1.X * d2.Y - d1.Y * d2.X
            If Math.Abs(cross) <= 0.000000000001 * d1.Modulus() * d2.Modulus() Then Return result
            Dim t = ((b.A.X - a.A.X) * d2.Y - (b.A.Y - a.A.Y) * d2.X) / cross
            result.Add(a.A + d1 * t)
        ElseIf a.IsArc AndAlso b.IsArc Then
            Dim d = Vector2.Distance(a.C, b.C)
            If d < 0.000000000001 OrElse d > a.R + b.R OrElse d < Math.Abs(a.R - b.R) Then Return result
            Dim along = (a.R * a.R - b.R * b.R + d * d) / (2 * d)
            Dim h = Math.Sqrt(Math.Max(0, a.R * a.R - along * along))
            Dim u = (b.C - a.C) / d
            Dim m = a.C + u * along
            result.Add(New Vector2(m.X - u.Y * h, m.Y + u.X * h))
            result.Add(New Vector2(m.X + u.Y * h, m.Y - u.X * h))
        Else
            Dim line = If(a.IsArc, b, a), circle = If(a.IsArc, a, b)
            Dim d = line.B - line.A
            Dim length2 = d.X * d.X + d.Y * d.Y
            If length2 < 1.0E-24 Then Return result
            Dim f = line.A - circle.C
            Dim bq = 2 * (f.X * d.X + f.Y * d.Y), cq = f.X * f.X + f.Y * f.Y - circle.R * circle.R
            Dim discriminant = bq * bq - 4 * length2 * cq
            If discriminant < 0 Then Return result
            Dim root = Math.Sqrt(discriminant)
            result.Add(line.A + d * ((-bq - root) / (2 * length2)))
            result.Add(line.A + d * ((-bq + root) / (2 * length2)))
        End If
        Return result
    End Function

    Private Shared Function Angle(p As Primitive, v As Vector2) As Double
        Return Math.Atan2(v.Y - p.C.Y, v.X - p.C.X)
    End Function

    ' Lähim punkt algobjekti ringil või lõputul sirgel.
    Private Shared Function Project(p As Primitive, v As Vector2) As Vector2
        If Not p.IsArc Then
            Dim d = p.B - p.A
            Dim length2 = d.X * d.X + d.Y * d.Y
            If length2 < 1.0E-24 Then Return v
            Return p.A + d * (((v.X - p.A.X) * d.X + (v.Y - p.A.Y) * d.Y) / length2)
        End If
        Dim distance = Vector2.Distance(v, p.C)
        If distance < 0.000000000001 Then Return v
        Return New Vector2(p.C.X + (v.X - p.C.X) * p.R / distance, p.C.Y + (v.Y - p.C.Y) * p.R / distance)
    End Function

    ' Miks rõnga osal algobjekti ei ole: SOURCE (algfaili ei saanud lugeda), GAP (teek sulges kahe algobjekti vahe), lähedal oleva
    ' toetamata objekti liik (SPLINE, ELLIPSE …) või UNKNOWN.
    Private Shared Function ApproximationReason(ring As IReadOnlyList(Of Vector2), first As Integer, count As Integer, nearSets As HashSet(Of Integer)(), others As List(Of Other), noSource As Boolean) As List(Of String)
        If noSource Then Return New List(Of String) From {"SOURCE"}
        Dim n = ring.Count
        If count = 1 AndAlso nearSets(first).Count > 0 AndAlso nearSets((first + 1) Mod n).Count > 0 Then Return New List(Of String) From {"GAP"}
        Dim pad = Tolerance + LibraryChordTolerance
        Dim kinds As New List(Of String)
        For k = 0 To count
            Dim v = ring((first + k) Mod n)
            For Each o In others
                If v.X >= o.MinX - pad AndAlso v.X <= o.MaxX + pad AndAlso v.Y >= o.MinY - pad AndAlso v.Y <= o.MaxY + pad AndAlso Not kinds.Contains(o.Kind) Then kinds.Add(o.Kind)
            Next
        Next
        If kinds.Count = 0 Then kinds.Add("UNKNOWN")
        Return kinds
    End Function

    ' Ruudustik rõnga ümber: ainult algobjektid, mis on rõnga lähedal. Väga pikk algobjekt (üle 4096 lahtri) on eraldi nimekirjas.
    Private NotInheritable Class PrimitiveGrid
        Private ReadOnly minX As Double, minY As Double, cell As Double
        Private ReadOnly columns As Integer, rows As Integer
        Private ReadOnly cells As New Dictionary(Of Long, List(Of Integer))
        Private ReadOnly oversize As New List(Of Integer)

        Public Sub New(ring As IReadOnlyList(Of Vector2), primitives As List(Of Primitive))
            Dim pad = Tolerance + LibraryChordTolerance
            minX = ring.Min(Function(p) p.X) - pad : minY = ring.Min(Function(p) p.Y) - pad
            Dim maxX = ring.Max(Function(p) p.X) + pad, maxY = ring.Max(Function(p) p.Y) + pad
            cell = Math.Max(1.0, Math.Max(maxX - minX, maxY - minY) / 256)
            columns = CInt(Math.Floor((maxX - minX) / cell)) + 1
            rows = CInt(Math.Floor((maxY - minY) / cell)) + 1
            For index = 0 To primitives.Count - 1
                Dim p = primitives(index)
                Dim grow = Tolerance + p.Allowance
                If p.MaxX + grow < minX OrElse p.MinX - grow > maxX OrElse p.MaxY + grow < minY OrElse p.MinY - grow > maxY Then Continue For
                Dim x0 = CellIndex(p.MinX - grow - minX, columns), x1 = CellIndex(p.MaxX + grow - minX, columns)
                Dim y0 = CellIndex(p.MinY - grow - minY, rows), y1 = CellIndex(p.MaxY + grow - minY, rows)
                If CLng(x1 - x0 + 1) * (y1 - y0 + 1) > 4096 Then
                    oversize.Add(index)
                    Continue For
                End If
                For x = x0 To x1
                    For y = y0 To y1
                        Dim key = CLng(x) * rows + y
                        Dim list As List(Of Integer) = Nothing
                        If Not cells.TryGetValue(key, list) Then
                            list = New List(Of Integer)
                            cells(key) = list
                        End If
                        list.Add(index)
                    Next
                Next
            Next
        End Sub

        ' Lahtri number 0 … limit - 1. Piiratakse Double-is enne teisendust: väga suure raadiusega kaare (ka peaaegu sirge kumeruse või
        ' kauge suure ARC-i) piirkast ei mahu Int32-sse ja CInt viskaks OverflowException-i kogu kaardistusele.
        Private Function CellIndex(offset As Double, limit As Integer) As Integer
            Dim index = Math.Floor(offset / cell)
            If Not (index > 0) Then Return 0
            If index >= limit - 1 Then Return limit - 1
            Return CInt(index)
        End Function

        Public Function Candidates(v As Vector2) As IEnumerable(Of Integer)
            Dim x = CellIndex(v.X - minX, columns), y = CellIndex(v.Y - minY, rows)
            Dim list As List(Of Integer) = Nothing
            If cells.TryGetValue(CLng(x) * rows + y, list) Then Return list.Concat(oversize)
            Return oversize
        End Function
    End Class
End Class
