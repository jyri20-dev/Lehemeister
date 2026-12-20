Imports System.Globalization

Namespace Laser

    ''' <summary>Suletud kontuur: järjestatud kõverad (iga järgmine algab eelmise lõpust), polügoon pindala ja sisalduvuse jaoks.</summary>
    Public Class LaserLoop
        Public ReadOnly Property Curves As New List(Of LaserCurve)
        Public ReadOnly Property Points As New List(Of (X As Double, Y As Double))
        Public Property Area As Double
        Public Property Perimeter As Double
        Public Property MinX As Double
        Public Property MinY As Double
        Public Property MaxX As Double
        Public Property MaxY As Double
        ' Komponendi sisejooned, mis välisservale ei jää (painde- või puutujajooned, tiitliploki lahtrid).
        Public Property InnerEdges As Integer
        Public Property InnerLines As New List(Of LaserCurve)
        Public Property Parent As LaserLoop
        Public ReadOnly Property Children As New List(Of LaserLoop)
        Public Property DirectTexts As Integer
        Public Property IsContainer As Boolean

        Public ReadOnly Property Width As Double
            Get
                Return MaxX - MinX
            End Get
        End Property

        Public ReadOnly Property Height As Double
            Get
                Return MaxY - MinY
            End Get
        End Property

        Public ReadOnly Property IsCircle As Boolean
            Get
                Return Curves.Count = 1 AndAlso Curves(0).Kind = LaserCurveKind.Circle
            End Get
        End Property

        ' Keskmine laius 2A/P: ribal ligikaudu riba laius (külgvaate puhul materjali paksus).
        Public ReadOnly Property MeanWidth As Double
            Get
                Return If(Perimeter > 0, 2 * Area / Perimeter, 0)
            End Get
        End Property

        ' Teljesuunaline ristkülik: neli sirget ja pindala täidab ümbrisristküliku.
        Public ReadOnly Property IsRectangle As Boolean
            Get
                ' Küljed võivad olla mitmest lõigust (sisejoonte sõlmed); kõik teljesuunalised.
                If Width * Height <= 0 OrElse Not Curves.All(Function(c) c.Kind = LaserCurveKind.Line) Then Return False
                Dim slack = Math.Max(Width, Height) * 0.0001
                Return Curves.All(Function(c) Math.Abs(c.X1 - c.X2) <= slack OrElse Math.Abs(c.Y1 - c.Y2) <= slack) AndAlso Area / (Width * Height) > 0.995
            End Get
        End Property

        Public Sub Finish()
            Points.Clear()
            Dim per = 0.0
            For Each curve In Curves
                per += curve.Length()
                Select Case curve.Kind
                    Case LaserCurveKind.Line
                        Points.Add((curve.X1, curve.Y1))
                    Case Else
                        Dim n = Math.Max(4, Math.Min(256, CInt(Math.Ceiling(Math.Abs(curve.Sweep()) / (Math.PI / 36)))))
                        For k = 0 To n - 1
                            Points.Add(curve.PointAt(k / n))
                        Next
                End Select
            Next
            Perimeter = per
            Dim signed = 0.0
            For i = 0 To Points.Count - 1
                Dim a = Points(i), b = Points((i + 1) Mod Points.Count)
                signed += a.X * b.Y - b.X * a.Y
            Next
            Area = Math.Abs(signed / 2)
            Dim boxes = Curves.Select(Function(c) c.Bounds()).ToList()
            MinX = boxes.Min(Function(b) b.MinX) : MaxX = boxes.Max(Function(b) b.MaxX)
            MinY = boxes.Min(Function(b) b.MinY) : MaxY = boxes.Max(Function(b) b.MaxY)
            If IsCircle Then Area = Math.PI * Curves(0).Radius * Curves(0).Radius
        End Sub

        Public Function ContainsPoint(x As Double, y As Double) As Boolean
            If x < MinX OrElse x > MaxX OrElse y < MinY OrElse y > MaxY Then Return False
            If IsCircle Then
                Dim c = Curves(0)
                Return (x - c.CX) ^ 2 + (y - c.CY) ^ 2 < c.Radius * c.Radius
            End If
            Dim inside = False
            Dim j = Points.Count - 1
            For i = 0 To Points.Count - 1
                Dim a = Points(i), b = Points(j)
                If (a.Y > y) <> (b.Y > y) AndAlso x < (b.X - a.X) * (y - a.Y) / (b.Y - a.Y) + a.X Then inside = Not inside
                j = i
            Next
            Return inside
        End Function

        ' Kas see kontuur on täielikult teise sees (ümbris ja kolm punkti).
        Public Function IsInside(other As LaserLoop) As Boolean
            If other Is Me OrElse other.Area <= Area Then Return False
            If MinX < other.MinX - 0.000001 OrElse MaxX > other.MaxX + 0.000001 OrElse MinY < other.MinY - 0.000001 OrElse MaxY > other.MaxY + 0.000001 Then Return False
            Dim votes = 0
            For Each index In {0, Points.Count \ 3, (2 * Points.Count) \ 3}
                Dim p = Points(Math.Min(index, Points.Count - 1))
                If other.ContainsPoint(p.X, p.Y) Then votes += 1
            Next
            Return votes >= 2
        End Function

        ' Lähim kaugus punktist kontuuri kõveratele (või kaare/ringi keskpunktile).
        Public Function DistanceTo(x As Double, y As Double) As Double
            Dim best = Double.MaxValue
            For Each curve In Curves
                best = Math.Min(best, CurveDistance(curve, x, y))
                If curve.Kind <> LaserCurveKind.Line Then best = Math.Min(best, Math.Sqrt((x - curve.CX) ^ 2 + (y - curve.CY) ^ 2))
            Next
            Return best
        End Function

        Friend Shared Function CurveDistance(curve As LaserCurve, x As Double, y As Double) As Double
            Select Case curve.Kind
                Case LaserCurveKind.Line
                    Dim dx = curve.X2 - curve.X1, dy = curve.Y2 - curve.Y1
                    Dim l2 = dx * dx + dy * dy
                    Dim t = If(l2 > 0, Math.Max(0, Math.Min(1, ((x - curve.X1) * dx + (y - curve.Y1) * dy) / l2)), 0)
                    Return Math.Sqrt((curve.X1 + dx * t - x) ^ 2 + (curve.Y1 + dy * t - y) ^ 2)
                Case LaserCurveKind.Circle
                    Return Math.Abs(Math.Sqrt((x - curve.CX) ^ 2 + (y - curve.CY) ^ 2) - curve.Radius)
                Case Else
                    Dim angle = Math.Atan2(y - curve.CY, x - curve.CX)
                    Dim a1 = Math.Atan2(curve.Y1 - curve.CY, curve.X1 - curve.CX)
                    Dim sweep = curve.Sweep()
                    Dim d = angle - a1
                    If sweep > 0 Then
                        While d < 0 : d += 2 * Math.PI : End While
                        While d > 2 * Math.PI : d -= 2 * Math.PI : End While
                    Else
                        While d > 0 : d -= 2 * Math.PI : End While
                        While d < -2 * Math.PI : d += 2 * Math.PI : End While
                    End If
                    If Math.Abs(d) <= Math.Abs(sweep) Then Return Math.Abs(Math.Sqrt((x - curve.CX) ^ 2 + (y - curve.CY) ^ 2) - curve.Radius)
                    Return Math.Min(Math.Sqrt((x - curve.X1) ^ 2 + (y - curve.Y1) ^ 2), Math.Sqrt((x - curve.X2) ^ 2 + (y - curve.Y2) ^ 2))
            End Select
        End Function
    End Class

    ''' <summary>Kõverad → suletud kontuurid. Otspunktid liidetakse tolerantsiga, rippuvad jooned (keskjooned, viited) eemaldatakse,
    ''' iga ühendatud komponendi välisserv leitakse tahkude läbimisega (sisejooned ei lõika kontuuri pooleks).
    ''' 1.13.32: Build annab soovi korral tagasi ka kõverad, mis ühtegi kontuuri ei läinud (rippuvad ahelad, sillad), et kutsuja
    ''' saaks hoiatada – nt ava, mille kontuuris on tolerantsist suurem vahe, kadus varem vaikselt.</summary>
    Public Module LaserLoops

        Private Class Node
            Public X As Double
            Public Y As Double
            Public ReadOnly Edges As New List(Of Integer)
        End Class

        Private Class Edge
            Public Curve As LaserCurve
            Public A As Integer
            Public B As Integer
            Public Alive As Boolean = True
        End Class

        Public Function Build(curves As IList(Of LaserCurve), tolerance As Double, Optional unused As List(Of LaserCurve) = Nothing) As List(Of LaserLoop)
            Dim result As New List(Of LaserLoop)
            Dim nodes As New List(Of Node)
            Dim grid As New Dictionary(Of (Long, Long), List(Of Integer))
            Dim cell = Math.Max(tolerance, 0.000001)
            Dim nodeAt = Function(x As Double, y As Double) As Integer
                             Dim gx = CLng(Math.Floor(x / cell)), gy = CLng(Math.Floor(y / cell))
                             For ix = gx - 1 To gx + 1
                                 For iy = gy - 1 To gy + 1
                                     Dim bucket As List(Of Integer) = Nothing
                                     If Not grid.TryGetValue((ix, iy), bucket) Then Continue For
                                     For Each index In bucket
                                         If Math.Abs(nodes(index).X - x) <= tolerance AndAlso Math.Abs(nodes(index).Y - y) <= tolerance Then Return index
                                     Next
                                 Next
                             Next
                             nodes.Add(New Node With {.X = x, .Y = y})
                             Dim list As List(Of Integer) = Nothing
                             If Not grid.TryGetValue((gx, gy), list) Then
                                 list = New List(Of Integer)
                                 grid((gx, gy)) = list
                             End If
                             list.Add(nodes.Count - 1)
                             Return nodes.Count - 1
                         End Function
            Dim edges As New List(Of Edge)
            Dim seen As New HashSet(Of String)(StringComparer.Ordinal)
            Dim key = Function(v As Double) Math.Round(v / cell).ToString(CultureInfo.InvariantCulture)
            For Each curve In curves
                If curve.Kind = LaserCurveKind.Circle Then
                    If curve.Radius <= tolerance Then Continue For
                    If Not seen.Add("C" & key(curve.CX) & "," & key(curve.CY) & "," & key(curve.Radius)) Then Continue For
                    Dim circleLoop As New LaserLoop
                    circleLoop.Curves.Add(curve)
                    circleLoop.Finish()
                    result.Add(circleLoop)
                    Continue For
                End If
                Dim a = nodeAt(curve.X1, curve.Y1), b = nodeAt(curve.X2, curve.Y2)
                If a = b Then
                    ' Kinnine kaar (algus = lõpp) on ring.
                    If curve.Kind = LaserCurveKind.Arc AndAlso Math.Abs(curve.Sweep()) > Math.PI Then
                        Dim full As New LaserCurve With {.Kind = LaserCurveKind.Circle, .CX = curve.CX, .CY = curve.CY, .Radius = curve.Radius, .X1 = curve.CX + curve.Radius, .Y1 = curve.CY, .X2 = curve.CX + curve.Radius, .Y2 = curve.CY, .Layer = curve.Layer}
                        If seen.Add("C" & key(full.CX) & "," & key(full.CY) & "," & key(full.Radius)) Then
                            Dim circleLoop As New LaserLoop
                            circleLoop.Curves.Add(full)
                            circleLoop.Finish()
                            result.Add(circleLoop)
                        End If
                    End If
                    Continue For
                End If
                ' Kattuvad koopiad (sama joon kaks korda) üks kord.
                Dim lo = Math.Min(a, b), hi = Math.Max(a, b)
                Dim mid = curve.PointAt(0.5)
                If Not seen.Add("E" & lo & "," & hi & "," & key(mid.X) & "," & key(mid.Y)) Then Continue For
                edges.Add(New Edge With {.Curve = curve, .A = a, .B = b})
                nodes(a).Edges.Add(edges.Count - 1)
                nodes(b).Edges.Add(edges.Count - 1)
            Next
            Dim degree = Function(n As Integer) nodes(n).Edges.Where(Function(e) edges(e).Alive).Count()
            ' Rippuvad jooned ära (korduvalt).
            Dim pending As New Stack(Of Integer)(Enumerable.Range(0, nodes.Count).Where(Function(n) degree(n) <= 1))
            While pending.Count > 0
                Dim n = pending.Pop()
                If degree(n) <> 1 Then Continue While
                Dim e = nodes(n).Edges.First(Function(i) edges(i).Alive)
                edges(e).Alive = False
                Dim other = If(edges(e).A = n, edges(e).B, edges(e).A)
                If degree(other) = 1 Then pending.Push(other)
            End While
            ' Komponendid.
            Dim done As New HashSet(Of Integer)
            For start = 0 To edges.Count - 1
                If Not edges(start).Alive OrElse done.Contains(start) Then Continue For
                Dim component As New List(Of Integer)
                Dim stack As New Stack(Of Integer)
                stack.Push(start)
                done.Add(start)
                While stack.Count > 0
                    Dim e = stack.Pop()
                    component.Add(e)
                    For Each n In {edges(e).A, edges(e).B}
                        For Each f In nodes(n).Edges
                            If edges(f).Alive AndAlso done.Add(f) Then stack.Push(f)
                        Next
                    Next
                End While
                TraceOuter(component, nodes, edges, result, tolerance)
            Next
            If unused IsNot Nothing Then
                ' 1.13.32: mis üle jäi – serv, mis ei ole ühegi kontuuri välisserval ega sisejoonte hulgas.
                Dim taken As New HashSet(Of LaserCurve)
                For Each item In result
                    For Each curve In item.Curves.Concat(item.InnerLines)
                        taken.Add(If(curve.Source, curve))
                    Next
                Next
                For Each item In edges
                    If Not taken.Contains(If(item.Curve.Source, item.Curve)) Then unused.Add(item.Curve)
                Next
            End If
            Return result
        End Function

        ' Poolserva lähtesuund sõlmest (kaare puhul punkt veidi kaare peal, et puutujad eristuks).
        Private Function DepartureAngle(edge As Edge, fromNode As Integer, nodes As List(Of Node)) As Double
            Dim forward = edge.A = fromNode
            Dim curve = edge.Curve
            Dim t = If(curve.Kind = LaserCurveKind.Line, 0.5, 0.02)
            Dim p = curve.PointAt(If(forward, t, 1 - t))
            Return Math.Atan2(p.Y - nodes(fromNode).Y, p.X - nodes(fromNode).X)
        End Function

        Private Sub TraceOuter(component As List(Of Integer), nodes As List(Of Node), edges As List(Of Edge), result As List(Of LaserLoop), tolerance As Double)
            Dim alive As New HashSet(Of Integer)(component)
            If alive.Count > 0 Then
                ' Iga sõlme väljuvad poolservad nurga järgi.
                Dim outgoing As New Dictionary(Of Integer, List(Of (Edge As Integer, Angle As Double)))
                For Each e In alive
                    For Each n In {edges(e).A, edges(e).B}
                        Dim list As List(Of (Edge As Integer, Angle As Double)) = Nothing
                        If Not outgoing.TryGetValue(n, list) Then
                            list = New List(Of (Edge As Integer, Angle As Double))
                            outgoing(n) = list
                        End If
                        If Not list.Any(Function(x) x.Edge = e) OrElse edges(e).A = edges(e).B Then list.Add((e, DepartureAngle(edges(e), n, nodes)))
                    Next
                Next
                For Each list In outgoing.Values
                    list.Sort(Function(p, q) p.Angle.CompareTo(q.Angle))
                Next
                ' Läbitakse kõik tahud; välisserv on suurima pindalaga tahk.
                Dim used As New HashSet(Of (Integer, Boolean))
                Dim faces As New List(Of List(Of (Edge As Integer, Forward As Boolean)))
                For Each e In alive
                    For Each forward In {True, False}
                        If used.Contains((e, forward)) Then Continue For
                        Dim face As New List(Of (Edge As Integer, Forward As Boolean))
                        Dim current = (e, forward)
                        Dim ok = True
                        For count = 0 To alive.Count * 2 + 2
                            If Not used.Add(current) Then
                                ok = current.Equals((e, forward))
                                Exit For
                            End If
                            face.Add((current.Item1, current.Item2))
                            Dim edge = edges(current.Item1)
                            Dim arrive = If(current.Item2, edge.B, edge.A)
                            Dim back = DepartureAngle(edge, arrive, nodes)
                            Dim list = outgoing(arrive)
                            ' Järgmine: esimene serv päripäeva tagasisuunast (tahk jääb vasakule).
                            Dim index = list.FindIndex(Function(x) x.Edge = current.Item1 AndAlso Math.Abs(x.Angle - back) < 0.0000001)
                            If index < 0 Then index = list.FindIndex(Function(x) x.Edge = current.Item1)
                            Dim nextIndex = (index - 1 + list.Count) Mod list.Count
                            Dim nextEdge = list(nextIndex).Edge
                            current = (nextEdge, edges(nextEdge).A = arrive)
                        Next
                        If ok AndAlso face.Count > 0 Then faces.Add(face)
                    Next
                Next
                If faces.Count = 0 Then Return
                Dim best As LaserLoop = Nothing, bestFace As List(Of (Edge As Integer, Forward As Boolean)) = Nothing
                For Each face In faces
                    Dim candidate As New LaserLoop
                    For Each item In face
                        candidate.Curves.Add(If(item.Forward, edges(item.Edge).Curve, edges(item.Edge).Curve.Reversed()))
                    Next
                    candidate.Finish()
                    If best Is Nothing OrElse candidate.Area > best.Area + 0.0000001 Then
                        best = candidate
                        bestFace = face
                    End If
                Next
                ' Sild (serv, mille mõlemad pooled on välisservas): eemaldatakse ja komponent jagatakse.
                Dim counts = bestFace.GroupBy(Function(x) x.Edge).Where(Function(g) g.Count() > 1).Select(Function(g) g.Key).ToList()
                If counts.Count > 0 Then
                    For Each bridge In counts
                        alive.Remove(bridge)
                    Next
                    ' Uuesti rippuvad otsad ära ja jagatud osad eraldi.
                    PruneAndSplit(alive, nodes, edges, result, tolerance)
                    Return
                End If
                If best.Area > tolerance * tolerance Then
                    Dim onOuter As New HashSet(Of Integer)(bestFace.Select(Function(x) x.Edge))
                    best.InnerEdges = alive.Count - onOuter.Count
                    best.InnerLines = alive.Where(Function(e) Not onOuter.Contains(e)).Select(Function(e) edges(e).Curve).ToList()
                    result.Add(best)
                End If
            End If
        End Sub

        Private Sub PruneAndSplit(alive As HashSet(Of Integer), nodes As List(Of Node), edges As List(Of Edge), result As List(Of LaserLoop), tolerance As Double)
            Dim degree = Function(n As Integer) nodes(n).Edges.Where(Function(e) alive.Contains(e)).Count()
            Dim changed = True
            While changed
                changed = False
                For Each e In alive.ToList()
                    If degree(edges(e).A) <= 1 OrElse degree(edges(e).B) <= 1 Then
                        alive.Remove(e)
                        changed = True
                    End If
                Next
            End While
            Dim done As New HashSet(Of Integer)
            For Each start In alive.ToList()
                If done.Contains(start) Then Continue For
                Dim component As New List(Of Integer)
                Dim stack As New Stack(Of Integer)
                stack.Push(start)
                done.Add(start)
                While stack.Count > 0
                    Dim e = stack.Pop()
                    component.Add(e)
                    For Each n In {edges(e).A, edges(e).B}
                        For Each f In nodes(n).Edges
                            If alive.Contains(f) AndAlso done.Add(f) Then stack.Push(f)
                        Next
                    Next
                End While
                TraceOuter(component, nodes, edges, result, tolerance)
            Next
        End Sub

        ''' <summary>Pesastus: iga kontuuri vanem on väikseim kontuur, mille sees see on.</summary>
        Public Sub Nest(loops As List(Of LaserLoop))
            Dim ordered = loops.OrderByDescending(Function(l) l.Area).ToList()
            For i = 0 To ordered.Count - 1
                Dim item = ordered(i)
                item.Parent = Nothing
                item.Children.Clear()
            Next
            For i = 0 To ordered.Count - 1
                Dim item = ordered(i)
                For j = i - 1 To 0 Step -1
                    If item.IsInside(ordered(j)) Then
                        item.Parent = ordered(j)
                        ordered(j).Children.Add(item)
                        Exit For
                    End If
                Next
            Next
        End Sub
    End Module
End Namespace
