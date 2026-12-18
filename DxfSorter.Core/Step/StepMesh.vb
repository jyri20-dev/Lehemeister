Imports System.Globalization
Imports System.Linq
Imports DxfSorter.Bending

Namespace StepImport

    ''' <summary>STEP-i keha(de) pinnad 3D-vaatele. Ainult vaatamiseks: lahtilaotus ja mõõdud tulevad endiselt SheetMetalModel-ist.</summary>
    Public Class StepSolidView
        ''' <summary>Nelinurgad mudeli teljestikus (mm). EdgeMask ütleb, millised küljed on pinna tegelikud servad.</summary>
        Public ReadOnly Property Quads As New List(Of MeshQuad)
        Public Property Solids As Integer
        Public Property Faces As Integer
        ''' <summary>Pinnad, mille kuju on lihtsustatud (splain, kera, toor): näidatakse tasase lapina.</summary>
        Public Property ApproximateFaces As Integer
        Public Property SkippedFaces As Integer
        Public Property SizeX As Double
        Public Property SizeY As Double
        Public Property SizeZ As Double

        ''' <summary>Sama võrk 3D-vaate teljestikus (Y üles), nagu painutatud detaili eelvaade.</summary>
        Public Function ViewQuads() As List(Of MeshQuad)
            Dim turn = Function(v As Vec3) New Vec3(v.X, v.Z, -v.Y)
            Return Quads.Select(Function(q) New MeshQuad With {.Corners = q.Corners.Select(turn).ToArray(), .Normal = turn(q.Normal), .EdgeMask = q.EdgeMask}).ToList()
        End Function

        ''' <summary>Kolmnurkvõrk (veebi 3D-vaade, STL).</summary>
        Public Function ToMesh() As BentMesh
            Dim mesh As New BentMesh
            For Each q In Quads
                Dim first = mesh.Vertices.Count
                For Each c In q.Corners
                    mesh.Vertices.Add(New Double() {c.X, c.Y, c.Z})
                Next
                If Not Same(q.Corners(0), q.Corners(1)) AndAlso Not Same(q.Corners(1), q.Corners(2)) AndAlso Not Same(q.Corners(0), q.Corners(2)) Then
                    mesh.Triangles.Add(New Integer() {first, first + 1, first + 2})
                End If
                If Not Same(q.Corners(0), q.Corners(2)) AndAlso Not Same(q.Corners(2), q.Corners(3)) AndAlso Not Same(q.Corners(0), q.Corners(3)) Then
                    mesh.Triangles.Add(New Integer() {first, first + 2, first + 3})
                End If
            Next
            Return mesh
        End Function

        Private Shared Function Same(a As Vec3, b As Vec3) As Boolean
            Return Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y) + Math.Abs(a.Z - b.Z) < 0.000000001
        End Function

        Public Function Describe() As String
            Dim f = Function(v As Double) v.ToString("0.#", CultureInfo.CurrentCulture)
            Return If(Solids > 1, Solids.ToString(CultureInfo.CurrentCulture) & " keha · ", "") & "gabariit " & f(SizeX) & " × " & f(SizeY) & " × " & f(SizeZ) & " mm"
        End Function
    End Class

    ''' <summary>B-rep pindade jaotus nelinurkadeks: tasapind, silinder ja koonus täpselt (parameetriruumis ribadeks, paaris-paaritu reegel),
    ''' muu pind serva järgi tasase lapina. Võrk ei ole veekindel (T-ühendused): see on vaatamiseks.</summary>
    Public Module StepMesh
        Private Const MaxQuads As Integer = 60000

        Public Function Load(fileName As String) As StepSolidView
            Return FromStep(StepFile.Load(fileName))
        End Function

        Public Function FromStep(source As StepFile) As StepSolidView
            Dim reader As New BrepReader(source)
            Return Build(reader.ReadSolids())
        End Function

        Public Function Build(solids As IEnumerable(Of BrepSolid)) As StepSolidView
            Dim list = solids.Where(Function(s) s IsNot Nothing).ToList()
            Dim minP = New V3(Double.MaxValue, Double.MaxValue, Double.MaxValue), maxP = New V3(Double.MinValue, Double.MinValue, Double.MinValue)
            Dim any = False
            For Each solid In list
                For Each edge In solid.Edges.Values
                    For Each p In {edge.P1, edge.P2}
                        minP = New V3(Math.Min(minP.X, p.X), Math.Min(minP.Y, p.Y), Math.Min(minP.Z, p.Z))
                        maxP = New V3(Math.Max(maxP.X, p.X), Math.Max(maxP.Y, p.Y), Math.Max(maxP.Z, p.Z))
                        any = True
                    Next
                Next
            Next
            Dim view As New StepSolidView With {.Solids = list.Count}
            If Not any Then Return view
            Dim diagonal = (maxP - minP).Length
            Dim tolerance = Math.Min(0.2, Math.Max(0.02, diagonal / 3000))
            For attempt = 0 To 2
                view.Quads.Clear()
                view.Faces = 0 : view.ApproximateFaces = 0 : view.SkippedFaces = 0
                For Each solid In list
                    Dim centre = (minP + maxP) * 0.5
                    For Each face In solid.Faces
                        view.Faces += 1
                        Dim before = view.Quads.Count
                        Try
                            Select Case face.Kind
                                Case SurfaceKind.Plane
                                    AddPlane(view.Quads, face, tolerance)
                                Case SurfaceKind.Cylinder, SurfaceKind.Cone
                                    AddRevolved(view.Quads, face, tolerance)
                                Case Else
                                    AddPatch(view.Quads, face, tolerance, centre)
                                    view.ApproximateFaces += 1
                            End Select
                        Catch ex As Exception When TypeOf ex Is ArithmeticException OrElse TypeOf ex Is ArgumentException OrElse TypeOf ex Is IndexOutOfRangeException OrElse TypeOf ex Is NullReferenceException OrElse TypeOf ex Is InvalidOperationException
                            If view.Quads.Count > before Then view.Quads.RemoveRange(before, view.Quads.Count - before)
                        End Try
                        If view.Quads.Count = before Then view.SkippedFaces += 1
                    Next
                Next
                If view.Quads.Count <= MaxQuads Then Exit For
                tolerance *= 4
            Next
            ' Gabariit võrgust (kaared ulatuvad serva otspunktidest kaugemale).
            If view.Quads.Count > 0 Then
                Dim xs = view.Quads.SelectMany(Function(q) q.Corners).ToList()
                view.SizeX = xs.Max(Function(c) c.X) - xs.Min(Function(c) c.X)
                view.SizeY = xs.Max(Function(c) c.Y) - xs.Min(Function(c) c.Y)
                view.SizeZ = xs.Max(Function(c) c.Z) - xs.Min(Function(c) c.Z)
            End If
            Return view
        End Function

        ' ---- Parameetriruumi jaotus ----

        Private Structure Trapezoid
            Public A0 As Double, A1 As Double
            Public Lo0 As Double, Lo1 As Double, Hi0 As Double, Hi1 As Double
            ' bitt 0 = alumine serv, 1 = külg A1, 2 = ülemine serv, 3 = külg A0
            Public Mask As Integer
        End Structure

        Private Function NearestIndex(sorted As List(Of Double), value As Double) As Integer
            Dim lo = 0, hi = sorted.Count - 1
            While hi - lo > 1
                Dim mid = (lo + hi) \ 2
                If sorted(mid) <= value Then lo = mid Else hi = mid
            End While
            Return If(Math.Abs(sorted(lo) - value) <= Math.Abs(sorted(hi) - value), lo, hi)
        End Function

        ' Suletud hulknurgad (a, b) → trapetsid piki a-telge. Sisemus paaris-paaritu reegliga, seega avad ei vaja eraldi käsitlust.
        Private Function Slice(loops As List(Of List(Of (A As Double, B As Double))), extraCuts As IEnumerable(Of Double), eps As Double, seams As List(Of Double)) As List(Of Trapezoid)
            Dim result As New List(Of Trapezoid)
            Dim raw As New List(Of Double)
            For Each lp In loops
                raw.AddRange(lp.Select(Function(p) p.A))
            Next
            If raw.Count < 3 Then Return result
            Dim minA = raw.Min(), maxA = raw.Max()
            If extraCuts IsNot Nothing Then raw.AddRange(extraCuts.Where(Function(c) c > minA AndAlso c < maxA))
            raw.Sort()
            Dim cuts As New List(Of Double)
            For Each c In raw
                If cuts.Count = 0 OrElse c - cuts(cuts.Count - 1) > eps Then cuts.Add(c)
            Next
            If cuts.Count < 2 Then Return result
            Dim slabs(cuts.Count - 2) As List(Of (B0 As Double, B1 As Double))
            Dim verticals(cuts.Count - 1) As List(Of (Lo As Double, Hi As Double))
            For Each lp In loops
                For i = 0 To lp.Count - 1
                    Dim p = lp(i), q = lp((i + 1) Mod lp.Count)
                    Dim ip = NearestIndex(cuts, p.A), iq = NearestIndex(cuts, q.A)
                    If ip = iq Then
                        If seams IsNot Nothing AndAlso seams.Any(Function(s) Math.Abs(s - cuts(ip)) <= eps * 4) Then Continue For
                        If verticals(ip) Is Nothing Then verticals(ip) = New List(Of (Lo As Double, Hi As Double))
                        verticals(ip).Add((Math.Min(p.B, q.B), Math.Max(p.B, q.B)))
                        Continue For
                    End If
                    If ip > iq Then
                        Dim swapIndex = ip : ip = iq : iq = swapIndex
                        Dim swapPoint = p : p = q : q = swapPoint
                    End If
                    Dim span = cuts(iq) - cuts(ip)
                    For k = ip To iq - 1
                        Dim b0 = p.B + (q.B - p.B) * (cuts(k) - cuts(ip)) / span
                        Dim b1 = p.B + (q.B - p.B) * (cuts(k + 1) - cuts(ip)) / span
                        If slabs(k) Is Nothing Then slabs(k) = New List(Of (B0 As Double, B1 As Double))
                        slabs(k).Add((b0, b1))
                    Next
                Next
            Next
            Dim covered = Function(index As Integer, lo As Double, hi As Double) As Boolean
                              If verticals(index) Is Nothing OrElse hi - lo <= eps Then Return False
                              Dim mid = (lo + hi) / 2
                              Return verticals(index).Any(Function(v) v.Lo - eps <= mid AndAlso mid <= v.Hi + eps)
                          End Function
            For k = 0 To cuts.Count - 2
                If slabs(k) Is Nothing OrElse slabs(k).Count < 2 Then Continue For
                Dim ordered = slabs(k).OrderBy(Function(e) e.B0 + e.B1).ToList()
                For i = 0 To ordered.Count - 2 Step 2
                    Dim lo = ordered(i), hi = ordered(i + 1)
                    If hi.B0 - lo.B0 <= eps AndAlso hi.B1 - lo.B1 <= eps Then Continue For
                    Dim mask = 1 Or 4
                    If covered(k, lo.B0, hi.B0) Then mask = mask Or 8
                    If covered(k + 1, lo.B1, hi.B1) Then mask = mask Or 2
                    result.Add(New Trapezoid With {.A0 = cuts(k), .A1 = cuts(k + 1), .Lo0 = lo.B0, .Lo1 = lo.B1, .Hi0 = hi.B0, .Hi1 = hi.B1, .Mask = mask})
                Next
            Next
            Return result
        End Function

        Private Function ToVec(p As V3) As Vec3
            Return New Vec3(p.X, p.Y, p.Z)
        End Function

        ' Trapets pinnal: nurgad järjestatakse nii, et ringkäik oleks vastupäeva ümber välisnormaali.
        Private Sub AddQuad(quads As List(Of MeshQuad), shape As Trapezoid, at As Func(Of Double, Double, V3), normal As V3)
            Dim c0 = at(shape.A0, shape.Lo0), c1 = at(shape.A1, shape.Lo1), c2 = at(shape.A1, shape.Hi1), c3 = at(shape.A0, shape.Hi0)
            ' Newelli normaal (töötab ka kolmnurgaks kokku langenud trapetsil).
            Dim pts = {c0, c1, c2, c3}
            Dim nx = 0.0, ny = 0.0, nz = 0.0
            For i = 0 To 3
                Dim p = pts(i), q = pts((i + 1) Mod 4)
                nx += (p.Y - q.Y) * (p.Z + q.Z) : ny += (p.Z - q.Z) * (p.X + q.X) : nz += (p.X - q.X) * (p.Y + q.Y)
            Next
            Dim geometric As New V3(nx, ny, nz)
            If geometric.Length < 0.000000000001 Then Return
            Dim n = normal
            If n.Length < 0.5 Then n = geometric.Unit()
            Dim mask = shape.Mask
            If geometric.Dot(n) < 0 Then
                pts = {c3, c2, c1, c0}
                mask = (mask And 10) Or If((shape.Mask And 1) <> 0, 4, 0) Or If((shape.Mask And 4) <> 0, 1, 0)
            End If
            quads.Add(New MeshQuad With {.Corners = pts.Select(AddressOf ToVec).ToArray(), .Normal = ToVec(n), .EdgeMask = mask})
        End Sub

        ' Kontuuri punktid ruumis (korduvad liitekohad välja).
        Private Function LoopPoints(edgeLoop As BrepLoop, tolerance As Double) As List(Of V3)
            Dim points As New List(Of V3)
            For Each use In edgeLoop.Uses
                For Each p In use.Sample(tolerance)
                    If points.Count = 0 OrElse points(points.Count - 1).DistanceTo(p) > 0.0000001 Then points.Add(p)
                Next
            Next
            If points.Count > 1 AndAlso points(0).DistanceTo(points(points.Count - 1)) <= 0.0000001 Then points.RemoveAt(points.Count - 1)
            Return points
        End Function

        ' ---- Tasapind ----

        Private Sub AddPlane(quads As List(Of MeshQuad), face As BrepFace, tolerance As Double)
            Dim frame = face.Frame
            Dim origin = frame.Origin, xAxis = frame.X, yAxis = frame.Y
            Dim loops As New List(Of List(Of (A As Double, B As Double)))
            For Each edgeLoop In face.Loops
                Dim flat = LoopPoints(edgeLoop, tolerance).Select(Function(p) ((p - origin).Dot(xAxis), (p - origin).Dot(yAxis))).ToList()
                If flat.Count >= 3 Then loops.Add(flat.Select(Function(p) (A:=p.Item1, B:=p.Item2)).ToList())
            Next
            Dim normal = face.PlaneNormal
            Dim at = Function(a As Double, b As Double) origin + xAxis * a + yAxis * b
            For Each shape In Slice(loops, Nothing, 0.000001, Nothing)
                AddQuad(quads, shape, at, normal)
            Next
        End Sub

        ' ---- Silinder ja koonus: a = nurk ümber telje (lahti keritud), b = kõrgus piki telge ----

        Private Sub AddRevolved(quads As List(Of MeshQuad), face As BrepFace, tolerance As Double)
            Dim frame = face.Frame
            Dim origin = frame.Origin, xAxis = frame.X, yAxis = frame.Y, zAxis = frame.Z
            Dim slope = If(face.Kind = SurfaceKind.Cone, Math.Tan(face.SemiAngle), 0.0)
            Const Turn As Double = 2 * Math.PI
            Dim closed As New List(Of List(Of (A As Double, B As Double)))
            Dim winding As New List(Of List(Of (A As Double, B As Double)))
            For Each edgeLoop In face.Loops
                Dim points = LoopPoints(edgeLoop, tolerance)
                If points.Count < 2 Then Continue For
                Dim path As New List(Of (A As Double, B As Double))
                Dim previous = Double.NaN
                Dim rawAngles As New List(Of Double)
                For Each p In points
                    Dim d = p - origin
                    Dim x = d.Dot(xAxis), y = d.Dot(yAxis), h = d.Dot(zAxis)
                    Dim angle As Double
                    If x * x + y * y < 0.000000000001 Then
                        angle = If(Double.IsNaN(previous), 0, previous)
                    Else
                        angle = Math.Atan2(y, x)
                        If Not Double.IsNaN(previous) Then angle += Turn * Math.Round((previous - angle) / Turn)
                    End If
                    previous = angle
                    path.Add((angle, h))
                Next
                Dim firstAgain = path(0).A + Turn * Math.Round((previous - path(0).A) / Turn)
                Dim total = firstAgain - path(0).A
                If Math.Abs(total) < Math.PI Then
                    If path.Count >= 3 Then closed.Add(path)
                Else
                    ' Kontuur käib ümber telje (täissilindri otsaring): sirge tee üle 2π, kasvavas suunas.
                    path.Add((firstAgain, path(0).B))
                    If total < 0 Then path.Reverse()
                    winding.Add(path)
                End If
            Next
            Dim loops As New List(Of List(Of (A As Double, B As Double)))
            Dim seams As List(Of Double) = Nothing
            If winding.Count >= 1 Then
                Dim base = winding(0)(0).A
                Dim rims As New List(Of List(Of (A As Double, B As Double)))
                For Each path In winding
                    rims.Add(RimFrom(path, base, Turn))
                Next
                Dim low As List(Of (A As Double, B As Double)), high As List(Of (A As Double, B As Double))
                If rims.Count = 1 Then
                    ' Koonuse tipp: teine serv on tipp ise.
                    If face.Kind <> SurfaceKind.Cone OrElse Math.Abs(slope) < 0.000000001 Then Return
                    Dim apex = -face.Radius / slope
                    low = rims(0)
                    high = New List(Of (A As Double, B As Double)) From {(base, apex), (base + Turn, apex)}
                Else
                    Dim ordered = rims.OrderBy(Function(r) r.Average(Function(p) p.B)).ToList()
                    low = ordered(0) : high = ordered(ordered.Count - 1)
                End If
                Dim band As New List(Of (A As Double, B As Double))(low)
                band.AddRange(Enumerable.Reverse(high))
                loops.Add(band)
                seams = New List(Of Double) From {base, base + Turn}
                For Each hole In closed
                    Dim mean = hole.Average(Function(p) p.A)
                    Dim shift = Turn * Math.Floor((mean - base) / Turn)
                    loops.Add(hole.Select(Function(p) (A:=p.A - shift, B:=p.B)).ToList())
                Next
            Else
                If closed.Count = 0 Then Return
                Dim outer = closed.OrderByDescending(Function(c) (c.Max(Function(p) p.A) - c.Min(Function(p) p.A)) + (c.Max(Function(p) p.B) - c.Min(Function(p) p.B)) / Math.Max(face.Radius, 0.001)).First()
                Dim outerMean = (outer.Max(Function(p) p.A) + outer.Min(Function(p) p.A)) / 2
                For Each path In closed
                    If path Is outer Then
                        loops.Add(path)
                    Else
                        Dim mean = path.Average(Function(p) p.A)
                        Dim shift = Turn * Math.Round((mean - outerMean) / Turn)
                        loops.Add(path.Select(Function(p) (A:=p.A - shift, B:=p.B)).ToList())
                    End If
                Next
            End If
            Dim minA = loops.Min(Function(l) l.Min(Function(p) p.A)), maxA = loops.Max(Function(l) l.Max(Function(p) p.A))
            Dim radius = Math.Max(Math.Abs(face.Radius), 0.001)
            Dim stepAngle = Math.Min(15 * Math.PI / 180, Math.Max(5 * Math.PI / 180, 2 * Math.Acos(Math.Max(0, 1 - tolerance / radius))))
            Dim count = Math.Max(1, CInt(Math.Ceiling((maxA - minA) / stepAngle)))
            Dim extra = Enumerable.Range(1, Math.Max(0, count - 1)).Select(Function(i) minA + (maxA - minA) * i / count).ToList()
            Dim at = Function(a As Double, b As Double)
                         Dim r = face.Radius + b * slope
                         Return origin + xAxis * (r * Math.Cos(a)) + yAxis * (r * Math.Sin(a)) + zAxis * b
                     End Function
            For Each shape In Slice(loops, extra, 0.000000001, seams)
                Dim mid = (shape.A0 + shape.A1) / 2
                Dim n = xAxis * Math.Cos(mid) + yAxis * Math.Sin(mid)
                If face.Kind = SurfaceKind.Cone Then n = (n * Math.Cos(face.SemiAngle) - zAxis * Math.Sin(face.SemiAngle)).Unit()
                If Not face.SameSense Then n = n * -1
                AddQuad(quads, shape, at, n)
            Next
        End Sub

        ' Ümber telje käiv tee → täpselt vahemik [base, base + 2π], otstes sama kõrgus.
        Private Function RimFrom(path As List(Of (A As Double, B As Double)), base As Double, turn As Double) As List(Of (A As Double, B As Double))
            Dim start = path(0).A
            Dim shift = turn * Math.Floor((base - start) / turn)
            Dim moved = path.Select(Function(p) (A:=p.A + shift, B:=p.B)).ToList()
            If Math.Abs(moved(0).A - base) < 0.000000001 Then
                moved(0) = (base, moved(0).B)
                moved(moved.Count - 1) = (base + turn, moved(moved.Count - 1).B)
                Return moved
            End If
            ' Lõika kohalt base: eesmine osa läheb 2π võrra edasi.
            Dim cut = -1
            For i = 0 To moved.Count - 2
                If moved(i).A <= base AndAlso moved(i + 1).A > base Then cut = i : Exit For
            Next
            If cut < 0 Then
                moved(0) = (base, moved(0).B)
                moved(moved.Count - 1) = (base + turn, moved(moved.Count - 1).B)
                Return moved
            End If
            Dim p0 = moved(cut), p1 = moved(cut + 1)
            Dim height = p0.B + (p1.B - p0.B) * (base - p0.A) / (p1.A - p0.A)
            Dim rim As New List(Of (A As Double, B As Double)) From {(base, height)}
            For i = cut + 1 To moved.Count - 1
                rim.Add(moved(i))
            Next
            For i = 1 To cut
                rim.Add((moved(i).A + turn, moved(i).B))
            Next
            rim.Add((base + turn, height))
            Return rim
        End Function

        ' ---- Muu pind (splain, kera, toor): serva järgi sobitatud tasapind ----

        Private Sub AddPatch(quads As List(Of MeshQuad), face As BrepFace, tolerance As Double, solidCentre As V3)
            Dim spatial = face.Loops.Select(Function(l) LoopPoints(l, tolerance)).Where(Function(l) l.Count >= 3).ToList()
            If spatial.Count = 0 Then Return
            Dim outer = spatial.OrderByDescending(Function(l) l.Count).First()
            Dim mainLoop = face.Loops.FirstOrDefault(Function(l) l.IsOuter)
            If mainLoop IsNot Nothing Then
                Dim marked = LoopPoints(mainLoop, tolerance)
                If marked.Count >= 3 Then outer = marked
            End If
            Dim centre As New V3(0, 0, 0)
            For Each p In outer
                centre += p
            Next
            centre = centre * (1.0 / outer.Count)
            Dim nx = 0.0, ny = 0.0, nz = 0.0
            For i = 0 To outer.Count - 1
                Dim p = outer(i), q = outer((i + 1) Mod outer.Count)
                nx += (p.Y - q.Y) * (p.Z + q.Z) : ny += (p.Z - q.Z) * (p.X + q.X) : nz += (p.X - q.X) * (p.Y + q.Y)
            Next
            Dim normal = New V3(nx, ny, nz)
            If normal.Length < 0.000000001 Then Return
            normal = normal.Unit()
            Dim known As V3
            If face.TryNormalAt(outer(0), known) Then
                If known.Dot(normal) < 0 Then normal = normal * -1
            ElseIf (centre - solidCentre).Dot(normal) < 0 Then
                normal = normal * -1
            End If
            Dim guess = If(Math.Abs(normal.X) < 0.9, New V3(1, 0, 0), New V3(0, 1, 0))
            Dim xAxis = (guess - normal * guess.Dot(normal)).Unit()
            Dim yAxis = normal.Cross(xAxis)
            Dim loops = spatial.Select(Function(l) l.Select(Function(p) (A:=(p - centre).Dot(xAxis), B:=(p - centre).Dot(yAxis))).ToList()).ToList()
            Dim at = Function(a As Double, b As Double) centre + xAxis * a + yAxis * b
            For Each shape In Slice(loops, Nothing, 0.000001, Nothing)
                AddQuad(quads, shape, at, normal)
            Next
        End Sub
    End Module
End Namespace
