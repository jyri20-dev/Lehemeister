Imports System.Globalization
Imports System.IO

Namespace Bending

    ''' <summary>Ehitab painutatud detaili kolmnurkvõrgu: lahtilaotuse kontuur (avadega) jagatakse kolmnurkadeks, painde tsoonid lõigatakse
    ''' ribadeks ja iga punkt voldib mööda paindejooni. Joonis annab nurga, suuna ja raadiuse, DXF-i kontuur täpse kuju.</summary>
    Public NotInheritable Class BentModelBuilder
        ''' <summary>Neutraalkiu asukoht paindes (K-tegur), nagu STEP-i lahtilaotusel.</summary>
        Public Const KFactor As Double = 0.45
        Private Const Eps As Double = 0.0000001

        Private Class Bend
            Public Cx, Cy, Ux, Uy, Nx, Ny As Double
            Public Beta, Rho, W, Sg As Double
            Public Slices As Integer
            Public Ancestors As New List(Of Integer)
        End Class

        Private Shared Function Cross(ax As Double, ay As Double, bx As Double, by As Double, cx As Double, cy As Double) As Double
            Return (bx - ax) * (cy - ay) - (by - ay) * (cx - ax)
        End Function

        Private Shared Function InTri(p As Double(), a As Double(), b As Double(), c As Double()) As Boolean
            Return Cross(a(0), a(1), b(0), b(1), p(0), p(1)) >= -0.000000000001 AndAlso
                   Cross(b(0), b(1), c(0), c(1), p(0), p(1)) >= -0.000000000001 AndAlso
                   Cross(c(0), c(1), a(0), a(1), p(0), p(1)) >= -0.000000000001
        End Function

        Private Shared Function RingArea2(ring As List(Of Double())) As Double
            Dim sum = 0.0
            For i = 0 To ring.Count - 1
                Dim a = ring(i), b = ring((i + 1) Mod ring.Count)
                sum += a(0) * b(1) - b(0) * a(1)
            Next
            Return sum
        End Function

        Private Shared Function Sample(segment As DrawSegment) As List(Of Double())
            Dim points As New List(Of Double())
            If segment.IsArc Then
                Dim sweep = segment.A1 - segment.A0
                Do While sweep <= 0
                    sweep += 2 * Math.PI
                Loop
                Dim stepAngle = If(segment.R > 0.1, 2 * Math.Acos(Math.Max(0, 1 - 0.03 / segment.R)), Math.PI / 4)
                Dim count = Math.Max(2, CInt(Math.Ceiling(sweep / Math.Max(stepAngle, 0.01))))
                For k = 0 To count
                    Dim angle = segment.A0 + sweep * k / count
                    points.Add({segment.CX + segment.R * Math.Cos(angle), segment.CY + segment.R * Math.Sin(angle)})
                Next
            Else
                points.Add({segment.X1, segment.Y1})
                points.Add({segment.X2, segment.Y2})
            End If
            Return points
        End Function

        ' Lõigud (suvalises järjekorras ja suunas) üheks suletud ringiks: lähim otspunkt ees.
        Private Shared Function ChainContour(contour As IEnumerable(Of DrawSegment)) As List(Of Double())
            Dim pieces = contour.Select(Function(s) Sample(s)).Where(Function(p) p.Count >= 2).ToList()
            If pieces.Count = 0 Then Throw New InvalidDataException("Kontuuris ei ole lõike.")
            Dim ring As New List(Of Double())(pieces(0))
            pieces.RemoveAt(0)
            Do While pieces.Count > 0
                Dim last = ring(ring.Count - 1)
                Dim bestDistance = 0.08, bestIndex = -1, bestReverse = False
                For i = 0 To pieces.Count - 1
                    Dim first = pieces(i)(0), tail = pieces(i)(pieces(i).Count - 1)
                    Dim d1 = Math.Sqrt((first(0) - last(0)) ^ 2 + (first(1) - last(1)) ^ 2)
                    Dim d2 = Math.Sqrt((tail(0) - last(0)) ^ 2 + (tail(1) - last(1)) ^ 2)
                    If d1 < bestDistance Then
                        bestDistance = d1 : bestIndex = i : bestReverse = False
                    End If
                    If d2 < bestDistance Then
                        bestDistance = d2 : bestIndex = i : bestReverse = True
                    End If
                Next
                If bestIndex < 0 Then Exit Do
                Dim piece = pieces(bestIndex)
                pieces.RemoveAt(bestIndex)
                If bestReverse Then piece.Reverse()
                For k = 1 To piece.Count - 1
                    ring.Add(piece(k))
                Next
            Loop
            Return ring
        End Function

        Friend Shared Function Dedupe(ring As List(Of Double()), tolerance As Double) As List(Of Double())
            Dim result As New List(Of Double()) From {ring(0)}
            For i = 1 To ring.Count - 1
                Dim last = result(result.Count - 1)
                If Math.Sqrt((ring(i)(0) - last(0)) ^ 2 + (ring(i)(1) - last(1)) ^ 2) >= tolerance Then result.Add(ring(i))
            Next
            Do While result.Count > 3 AndAlso Math.Sqrt((result(0)(0) - result(result.Count - 1)(0)) ^ 2 + (result(0)(1) - result(result.Count - 1)(1)) ^ 2) < tolerance
                result.RemoveAt(result.Count - 1)
            Loop
            Return result
        End Function

        ' Punktid, mis on lõikejoonele lähemal kui 0,001 mm, tõstetakse joonele: nii ei teki hõlmamata kolmnurki.
        Private Shared Function Snap(points As List(Of Double()), bends As List(Of Bend)) As List(Of Double())
            Dim result As New List(Of Double())
            For Each p In points
                Dim x = p(0), y = p(1)
                For Each bend In bends
                    For k = 0 To bend.Slices
                        Dim s0 = -bend.W / 2 + bend.W * k / bend.Slices
                        Dim d = (x - bend.Cx) * bend.Nx + (y - bend.Cy) * bend.Ny - s0
                        If Math.Abs(d) < 0.001 Then
                            x -= d * bend.Nx : y -= d * bend.Ny
                        End If
                    Next
                Next
                result.Add({x, y})
            Next
            Return result
        End Function

        ' Ava ühendatakse väliskontuuriga sillaga (parempoolseim ava punkt → nähtav kontuuripunkt).
        Friend Shared Function Bridge(outer As List(Of Double()), hole As List(Of Double())) As List(Of Double())
            Dim mi = 0
            For i = 1 To hole.Count - 1
                If hole(i)(0) > hole(mi)(0) Then mi = i
            Next
            Dim m = hole(mi)
            Dim bestX = Double.MaxValue, bestI = -1
            Dim n = outer.Count
            For i = 0 To n - 1
                Dim a = outer(i), b = outer((i + 1) Mod n)
                If (a(1) - m(1)) * (b(1) - m(1)) <= 0 AndAlso a(1) <> b(1) Then
                    Dim t = (m(1) - a(1)) / (b(1) - a(1))
                    Dim x = a(0) + t * (b(0) - a(0))
                    If x >= m(0) - 0.000000001 AndAlso x < bestX Then
                        bestX = x : bestI = i
                    End If
                End If
            Next
            If bestI < 0 Then Throw New InvalidDataException("Ava ei jää kontuuri sisse: kontuur ei ole suletud.")
            Dim ea = outer(bestI), eb = outer((bestI + 1) Mod n)
            Dim pi = If(ea(0) > eb(0), bestI, (bestI + 1) Mod n)
            Dim hit = {bestX, m(1)}
            Dim anchor = outer(pi)
            Dim isCounterClockwise = Cross(m(0), m(1), hit(0), hit(1), anchor(0), anchor(1)) > 0
            Dim cand = pi, bestAngle = Double.MaxValue
            For j = 0 To n - 1
                If j = pi Then Continue For
                Dim q = outer(j)
                Dim inside = If(isCounterClockwise, InTri(q, m, hit, anchor), InTri(q, m, anchor, hit))
                If inside Then
                    Dim angle = Math.Abs(Math.Atan2(q(1) - m(1), q(0) - m(0)))
                    If angle < bestAngle Then
                        bestAngle = angle : cand = j
                    End If
                End If
            Next
            pi = cand
            Dim result As New List(Of Double())
            For i = 0 To pi
                result.Add(outer(i))
            Next
            For k = 0 To hole.Count - 1
                result.Add(hole((mi + k) Mod hole.Count))
            Next
            result.Add(hole(mi))
            For i = pi To n - 1
                result.Add(outer(i))
            Next
            Return result
        End Function

        Friend Shared Function EarClip(poly As List(Of Double())) As List(Of Double)
            Dim index As New List(Of Integer)
            For i = 0 To poly.Count - 1
                index.Add(i)
            Next
            Dim triangles As New List(Of Double)
            Dim guard = 0
            Do While index.Count > 3 AndAlso guard < 1000000
                guard += 1
                Dim n = index.Count
                Dim found = False
                For k = 0 To n - 1
                    Dim ia = index((k + n - 1) Mod n), ib = index(k), ic = index((k + 1) Mod n)
                    Dim a = poly(ia), b = poly(ib), c = poly(ic)
                    If Cross(a(0), a(1), b(0), b(1), c(0), c(1)) <= 0.000000000001 Then Continue For
                    Dim ok = True
                    For Each m In index
                        If m = ia OrElse m = ib OrElse m = ic Then Continue For
                        Dim q = poly(m)
                        If (q(0) = a(0) AndAlso q(1) = a(1)) OrElse (q(0) = b(0) AndAlso q(1) = b(1)) OrElse (q(0) = c(0) AndAlso q(1) = c(1)) Then Continue For
                        If InTri(q, a, b, c) Then
                            ok = False
                            Exit For
                        End If
                    Next
                    If ok Then
                        triangles.AddRange({a(0), a(1), b(0), b(1), c(0), c(1)})
                        index.RemoveAt(k)
                        found = True
                        Exit For
                    End If
                Next
                If Not found Then index.RemoveAt(0)
            Loop
            If index.Count = 3 Then
                Dim a = poly(index(0)), b = poly(index(1)), c = poly(index(2))
                triangles.AddRange({a(0), a(1), b(0), b(1), c(0), c(1)})
            End If
            Return triangles
        End Function

        Private Shared Function Ccw(t As Double()) As Double()
            If Cross(t(0), t(1), t(2), t(3), t(4), t(5)) >= 0 Then Return t
            Return {t(0), t(1), t(4), t(5), t(2), t(3)}
        End Function

        Private Shared Function Intersect(t As Double(), d As Double(), i As Integer, j As Integer) As Double()
            Dim a = i, b = j
            If t(2 * i) > t(2 * j) OrElse (t(2 * i) = t(2 * j) AndAlso t(2 * i + 1) > t(2 * j + 1)) Then
                a = j : b = i
            End If
            Dim f = d(a) / (d(a) - d(b))
            Return {t(2 * a) + f * (t(2 * b) - t(2 * a)), t(2 * a + 1) + f * (t(2 * b + 1) - t(2 * a + 1))}
        End Function

        Private Shared Sub SplitTriangle(t As Double(), bend As Bend, s0 As Double, result As List(Of Double()))
            Dim d(2) As Double
            For i = 0 To 2
                d(i) = (t(2 * i) - bend.Cx) * bend.Nx + (t(2 * i + 1) - bend.Cy) * bend.Ny - s0
            Next
            If Not (d.Min() < -Eps AndAlso d.Max() > Eps) Then
                result.Add(t)
                Return
            End If
            Dim pos As New List(Of Integer), neg As New List(Of Integer), zer As New List(Of Integer)
            For i = 0 To 2
                If d(i) > Eps Then
                    pos.Add(i)
                ElseIf d(i) < -Eps Then
                    neg.Add(i)
                Else
                    zer.Add(i)
                End If
            Next
            If zer.Count = 1 Then
                Dim z = zer(0), i = pos(0), j = neg(0)
                Dim x = Intersect(t, d, i, j)
                result.Add(Ccw({t(2 * z), t(2 * z + 1), t(2 * i), t(2 * i + 1), x(0), x(1)}))
                result.Add(Ccw({t(2 * z), t(2 * z + 1), x(0), x(1), t(2 * j), t(2 * j + 1)}))
                Return
            End If
            Dim lone As Integer, o1 As Integer, o2 As Integer
            If pos.Count = 1 Then
                lone = pos(0) : o1 = neg(0) : o2 = neg(1)
            Else
                lone = neg(0) : o1 = pos(0) : o2 = pos(1)
            End If
            Dim x1 = Intersect(t, d, lone, o1), x2 = Intersect(t, d, lone, o2)
            result.Add(Ccw({t(2 * lone), t(2 * lone + 1), x1(0), x1(1), x2(0), x2(1)}))
            result.Add(Ccw({x1(0), x1(1), t(2 * o1), t(2 * o1 + 1), t(2 * o2), t(2 * o2 + 1)}))
            result.Add(Ccw({x1(0), x1(1), t(2 * o2), t(2 * o2 + 1), x2(0), x2(1)}))
        End Sub

        ' ---- Voltimine ----

        Private Shared Function ArcMap(bend As Bend, x As Double, y As Double, z As Double) As Double()
            Dim vx = x - bend.Cx, vy = y - bend.Cy
            Dim a = vx * bend.Ux + vy * bend.Uy, s = vx * bend.Nx + vy * bend.Ny
            Dim theta = (s + bend.W / 2) / bend.Rho
            Dim zz = z * bend.Sg
            Dim nc = -bend.W / 2 + bend.Rho * Math.Sin(theta) - zz * Math.Sin(theta)
            Dim zc = bend.Rho - bend.Rho * Math.Cos(theta) + zz * Math.Cos(theta)
            Return {bend.Cx + bend.Ux * a + bend.Nx * nc, bend.Cy + bend.Uy * a + bend.Ny * nc, zc * bend.Sg}
        End Function

        Private Shared Function RigidMap(bend As Bend, p As Double()) As Double()
            Dim vx = p(0) - bend.Cx, vy = p(1) - bend.Cy
            Dim a = vx * bend.Ux + vy * bend.Uy, s = vx * bend.Nx + vy * bend.Ny
            Dim zz = p(2) * bend.Sg
            Dim beyond = s - bend.W / 2
            Dim nc = -bend.W / 2 + bend.Rho * Math.Sin(bend.Beta) + beyond * Math.Cos(bend.Beta) - zz * Math.Sin(bend.Beta)
            Dim zc = bend.Rho - bend.Rho * Math.Cos(bend.Beta) + beyond * Math.Sin(bend.Beta) + zz * Math.Cos(bend.Beta)
            Return {bend.Cx + bend.Ux * a + bend.Nx * nc, bend.Cy + bend.Uy * a + bend.Ny * nc, zc * bend.Sg}
        End Function

        Private Shared Function FoldPoint(bends As List(Of Bend), x As Double, y As Double, z As Double) As Double()
            Dim owner = -1, best = -1, inZone = False
            For i = 0 To bends.Count - 1
                Dim bend = bends(i)
                Dim sd = (x - bend.Cx) * bend.Nx + (y - bend.Cy) * bend.Ny
                If sd >= -bend.W / 2 - 0.000000001 AndAlso bend.Ancestors.Count >= best Then
                    best = bend.Ancestors.Count
                    owner = i
                    inZone = sd < bend.W / 2 - 0.000000001
                End If
            Next
            If owner < 0 Then Return {x, y, z}
            Dim own = bends(owner)
            Dim pt = If(inZone, ArcMap(own, x, y, z), RigidMap(own, {x, y, z}))
            For Each j In own.Ancestors.OrderByDescending(Function(k) bends(k).Ancestors.Count)
                pt = RigidMap(bends(j), pt)
            Next
            Return pt
        End Function

        ''' <summary>Voldib lahtilaotuse mudeliks. marks on paindejooned DXF-i koordinaatides (nurk, suund, raadius joonisest).
        ''' Esmalt sama osade jaotusega mis painutatud STEP (<see cref="BentSolidStep.BuildMesh"/>: painded, mis ei ulatu üle kogu
        ''' detaili, ristuvad painded, väljalõiked); kui see ei õnnestu, siis vana lihtne voltimine (iga paine lõpmatu joonena).</summary>
        Public Shared Function Build(contour As IEnumerable(Of DrawSegment), holes As IEnumerable(Of FlatBlank.Hole),
                                     marks As IEnumerable(Of DrawingBendMark), thickness As Double,
                                     Optional cutouts As IEnumerable(Of List(Of DrawSegment)) = Nothing) As BentMesh
            If Not (thickness > 0) Then Throw New ArgumentException("Paksus peab olema suurem kui 0.", NameOf(thickness))
            Dim regionNote As String = Nothing
            Try
                Return BentSolidStep.BuildMesh(contour, holes, marks, thickness, cutouts)
            Catch ex As Exception When TypeOf ex Is InvalidDataException OrElse TypeOf ex Is InvalidOperationException
                regionNote = "3D-vaade lihtsustatud (" & ex.Message & ")"
            End Try
            Dim simple = BuildSimple(contour, holes, marks, thickness)
            simple.Notes.Add(regionNote)
            If cutouts IsNot Nothing AndAlso cutouts.Any() Then simple.Notes.Add("Väljalõiked ei ole lihtsustatud 3D-vaates näha.")
            Return simple
        End Function

        Private Shared Function BuildSimple(contour As IEnumerable(Of DrawSegment), holes As IEnumerable(Of FlatBlank.Hole),
                                            marks As IEnumerable(Of DrawingBendMark), thickness As Double) As BentMesh
            Dim bends As New List(Of Bend)
            For Each mark In marks
                If Double.IsNaN(mark.Angle) OrElse mark.Angle <= 0 OrElse mark.Angle > 180.001 Then Continue For
                Dim dx = mark.X2 - mark.X1, dy = mark.Y2 - mark.Y1
                Dim len = Math.Sqrt(dx * dx + dy * dy)
                If len < 0.001 Then Continue For
                Dim bend As New Bend
                bend.Cx = (mark.X1 + mark.X2) / 2 : bend.Cy = (mark.Y1 + mark.Y2) / 2
                bend.Ux = dx / len : bend.Uy = dy / len
                bend.Nx = -bend.Uy : bend.Ny = bend.Ux
                bend.Beta = mark.Angle * Math.PI / 180
                Dim radius = If(Double.IsNaN(mark.Radius) OrElse mark.Radius < 0, thickness, mark.Radius)
                If ClosedHem.IsHem(mark.Angle) Then radius = Math.Max(radius, 0.1)
                bend.Rho = radius + If(Double.IsNaN(mark.KFactor), KFactor, mark.KFactor) * thickness
                bend.W = bend.Beta * bend.Rho
                bend.Sg = If(mark.Up, 1.0, -1.0)
                bend.Slices = Math.Max(2, CInt(Math.Ceiling(mark.Angle / 8)))
                bends.Add(bend)
            Next
            If bends.Count = 0 Then Throw New InvalidOperationException("Painutatud mudeli jaoks ei ole ühtegi painet nurgaga.")

            Dim ring = Dedupe(ChainContour(contour), 0.08)
            If ring.Count < 3 Then Throw New InvalidDataException("Kontuur on liiga lühike.")
            If RingArea2(ring) < 0 Then ring.Reverse()
            Dim holeRings As New List(Of List(Of Double()))
            For Each hole In holes
                Dim circle As New List(Of Double())
                For k = 0 To 47
                    Dim angle = -2 * Math.PI * k / 48
                    circle.Add({hole.X + hole.Diameter / 2 * Math.Cos(angle), hole.Y + hole.Diameter / 2 * Math.Sin(angle)})
                Next
                holeRings.Add(circle)
            Next
            ring = Snap(ring, bends)
            Dim poly = ring
            For Each hole In holeRings.OrderByDescending(Function(h) h.Max(Function(p) p(0)))
                poly = Bridge(poly, Snap(hole, bends))
            Next
            Dim flat As New List(Of Double())
            Dim raw = EarClip(poly)
            For i = 0 To raw.Count - 1 Step 6
                flat.Add(Ccw({raw(i), raw(i + 1), raw(i + 2), raw(i + 3), raw(i + 4), raw(i + 5)}))
            Next
            For Each bend In bends
                For k = 0 To bend.Slices
                    Dim s0 = -bend.W / 2 + bend.W * k / bend.Slices
                    Dim nextList As New List(Of Double())
                    For Each t In flat
                        Dim pieces As New List(Of Double())
                        SplitTriangle(t, bend, s0, pieces)
                        For Each piece In pieces
                            nextList.Add(Ccw(piece))
                        Next
                    Next
                    flat = nextList
                Next
            Next

            ' Põhiosa = suurim ala; iga painde "kaugem pool" on põhiosa vastas.
            Dim signatureArea As New Dictionary(Of String, Double)
            For Each t In flat
                Dim cx = (t(0) + t(2) + t(4)) / 3, cy = (t(1) + t(3) + t(5)) / 3
                Dim key As New System.Text.StringBuilder()
                Dim usable = True
                For Each bend In bends
                    Dim sd = (cx - bend.Cx) * bend.Nx + (cy - bend.Cy) * bend.Ny
                    If Math.Abs(sd) <= bend.W / 2 Then
                        usable = False
                        Exit For
                    End If
                    key.Append(If(sd > 0, "+", "-"))
                Next
                If Not usable Then Continue For
                Dim area = Cross(t(0), t(1), t(2), t(3), t(4), t(5)) / 2
                Dim k2 = key.ToString()
                signatureArea(k2) = If(signatureArea.ContainsKey(k2), signatureArea(k2), 0.0) + area
            Next
            If signatureArea.Count = 0 Then Throw New InvalidDataException("Laotuse osi ei õnnestunud paindejoonte järgi eraldada.")
            Dim baseKey = signatureArea.OrderByDescending(Function(kv) kv.Value).First().Key
            For i = 0 To bends.Count - 1
                If baseKey(i) = "+"c Then
                    bends(i).Nx = -bends(i).Nx : bends(i).Ny = -bends(i).Ny
                End If
            Next
            For i = 0 To bends.Count - 1
                For j = 0 To bends.Count - 1
                    If i = j Then Continue For
                    If (bends(i).Cx - bends(j).Cx) * bends(j).Nx + (bends(i).Cy - bends(j).Cy) * bends(j).Ny > 0 Then bends(i).Ancestors.Add(j)
                Next
            Next

            Dim mesh As New BentMesh
            Dim vertexIds As New Dictionary(Of (Long, Long, Long), Integer)
            Dim vertexId = Function(p As Double()) As Integer
                               Dim key = (CLng(Math.Round(p(0) * 100000)), CLng(Math.Round(p(1) * 100000)), CLng(Math.Round(p(2) * 100000)))
                               Dim found As Integer
                               If Not vertexIds.TryGetValue(key, found) Then
                                   found = mesh.Vertices.Count
                                   vertexIds.Add(key, found)
                                   mesh.Vertices.Add(p)
                               End If
                               Return found
                           End Function
            Dim half = thickness / 2
            Dim addTriangle = Sub(a As Integer, b As Integer, c As Integer, side As SByte)
                                  If a = b OrElse b = c OrElse a = c Then Return
                                  mesh.Triangles.Add({a, b, c})
                                  mesh.Sides.Add(side)
                              End Sub
            For Each t In flat
                Dim top(2) As Integer, bottom(2) As Integer
                For i = 0 To 2
                    top(i) = vertexId(FoldPoint(bends, t(2 * i), t(2 * i + 1), half))
                    bottom(i) = vertexId(FoldPoint(bends, t(2 * i), t(2 * i + 1), -half))
                Next
                addTriangle(top(0), top(1), top(2), 1)
                addTriangle(bottom(0), bottom(2), bottom(1), -1)
            Next

            ' Küljed: servad, mida kasutab ainult üks lame kolmnurk.
            Dim pointKey = Function(x As Double, y As Double) As (Long, Long)
                               Return (CLng(Math.Round(x * 100000)), CLng(Math.Round(y * 100000)))
                           End Function
            Dim edgeCount As New Dictionary(Of String, Integer)
            Dim edgeName = Function(ax As Double, ay As Double, bx As Double, by As Double) As String
                               Dim p = pointKey(ax, ay), q = pointKey(bx, by)
                               If p.Item1 > q.Item1 OrElse (p.Item1 = q.Item1 AndAlso p.Item2 > q.Item2) Then
                                   Dim swap = p : p = q : q = swap
                               End If
                               Return p.Item1.ToString(CultureInfo.InvariantCulture) & "_" & p.Item2.ToString(CultureInfo.InvariantCulture) & "_" &
                                      q.Item1.ToString(CultureInfo.InvariantCulture) & "_" & q.Item2.ToString(CultureInfo.InvariantCulture)
                           End Function
            For Each t In flat
                For i = 0 To 2
                    Dim j = (i + 1) Mod 3
                    Dim name = edgeName(t(2 * i), t(2 * i + 1), t(2 * j), t(2 * j + 1))
                    edgeCount(name) = If(edgeCount.ContainsKey(name), edgeCount(name), 0) + 1
                Next
            Next
            For Each t In flat
                For i = 0 To 2
                    Dim j = (i + 1) Mod 3
                    If edgeCount(edgeName(t(2 * i), t(2 * i + 1), t(2 * j), t(2 * j + 1))) <> 1 Then Continue For
                    Dim pb = vertexId(FoldPoint(bends, t(2 * i), t(2 * i + 1), -half))
                    Dim qb = vertexId(FoldPoint(bends, t(2 * j), t(2 * j + 1), -half))
                    Dim qt = vertexId(FoldPoint(bends, t(2 * j), t(2 * j + 1), half))
                    Dim pt = vertexId(FoldPoint(bends, t(2 * i), t(2 * i + 1), half))
                    addTriangle(pb, qb, qt, 0)
                    addTriangle(pb, qt, pt, 0)
                Next
            Next

            Dim used As New Dictionary(Of Long, Integer)
            For Each t In mesh.Triangles
                For i = 0 To 2
                    Dim u = t(i), v = t((i + 1) Mod 3)
                    Dim edgeKey = CLng(Math.Min(u, v)) * 100000000L + Math.Max(u, v)
                    used(edgeKey) = If(used.ContainsKey(edgeKey), used(edgeKey), 0) + 1
                Next
            Next
            mesh.OpenEdges = used.Values.Where(Function(c) c <> 2).Count()
            Return mesh
        End Function
    End Class
End Namespace
