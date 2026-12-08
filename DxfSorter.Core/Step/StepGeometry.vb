Namespace StepImport

    ' 3D vektor (mm).
    Public Structure V3
        Public ReadOnly X As Double
        Public ReadOnly Y As Double
        Public ReadOnly Z As Double

        Public Sub New(x As Double, y As Double, z As Double)
            Me.X = x : Me.Y = y : Me.Z = z
        End Sub

        Public Shared Operator +(a As V3, b As V3) As V3
            Return New V3(a.X + b.X, a.Y + b.Y, a.Z + b.Z)
        End Operator
        Public Shared Operator -(a As V3, b As V3) As V3
            Return New V3(a.X - b.X, a.Y - b.Y, a.Z - b.Z)
        End Operator
        Public Shared Operator *(a As V3, k As Double) As V3
            Return New V3(a.X * k, a.Y * k, a.Z * k)
        End Operator
        Public Function Dot(b As V3) As Double
            Return X * b.X + Y * b.Y + Z * b.Z
        End Function
        Public Function Cross(b As V3) As V3
            Return New V3(Y * b.Z - Z * b.Y, Z * b.X - X * b.Z, X * b.Y - Y * b.X)
        End Function
        Public ReadOnly Property Length As Double
            Get
                Return Math.Sqrt(X * X + Y * Y + Z * Z)
            End Get
        End Property
        Public Function Unit() As V3
            Dim l = Length
            Return If(l < 1.0E-300, New V3(0, 0, 0), Me * (1 / l))
        End Function
        Public Function DistanceTo(b As V3) As Double
            Return (Me - b).Length
        End Function
        ' Pööre ümber ühikvektori axis (Rodrigues).
        Public Function Rotate(axis As V3, angle As Double) As V3
            Dim c = Math.Cos(angle), s = Math.Sin(angle)
            Return Me * c + axis.Cross(Me) * s + axis * (axis.Dot(Me) * (1 - c))
        End Function
    End Structure

    ' AXIS2_PLACEMENT_3D: alguspunkt ja ortonormaalne teljestik.
    Public Class Frame3
        Public Property Origin As V3
        Public Property Z As V3 = New V3(0, 0, 1)
        Public Property X As V3 = New V3(1, 0, 0)
        Public ReadOnly Property Y As V3
            Get
                Return Z.Cross(X)
            End Get
        End Property
    End Class

    Public Enum CurveKind
        Line
        Circle
        Ellipse
        Spline
        Other
    End Enum

    Public Enum SurfaceKind
        Plane
        Cylinder
        Cone
        Other
    End Enum

    ' EDGE_CURVE: kahe tahu ühine serv.
    Public Class BrepEdge
        Public Property Id As Integer
        Public Property P1 As V3
        Public Property P2 As V3
        Public Property Kind As CurveKind
        Public Property Frame As Frame3
        Public Property Radius As Double
        Public Property Radius2 As Double
        Public Property SameSense As Boolean = True
        ' Splaini (või tundmatu kõvera) näidispunktid kõvera parameetri suunas.
        Public Property Samples As V3()
        Public ReadOnly Property Faces As New List(Of BrepFace)

        Public ReadOnly Property IsClosed As Boolean
            Get
                Return P1.DistanceTo(P2) < 0.000001
            End Get
        End Property
    End Class

    ' Serva kasutus tahu kontuuris (ORIENTED_EDGE).
    Public Class BrepEdgeUse
        Public Property Edge As BrepEdge
        Public Property Forward As Boolean = True

        Public ReadOnly Property StartPoint As V3
            Get
                Return If(Forward, Edge.P1, Edge.P2)
            End Get
        End Property
        Public ReadOnly Property EndPoint As V3
            Get
                Return If(Forward, Edge.P2, Edge.P1)
            End Get
        End Property

        ' Kas läbitakse kõvera parameetri kasvamise suunas.
        Private ReadOnly Property AlongCurve As Boolean
            Get
                Return Forward = Edge.SameSense
            End Get
        End Property

        Private Function AngleOf(p As V3) As Double
            Dim d = p - Edge.Frame.Origin
            Dim x = d.Dot(Edge.Frame.X), y = d.Dot(Edge.Frame.Y)
            If Edge.Kind = CurveKind.Ellipse Then Return Math.Atan2(y / Edge.Radius2, x / Edge.Radius)
            Return Math.Atan2(y, x)
        End Function

        ' Ringi/ellipsi kaare nurk märgiga (+ = vastupäeva ümber Frame.Z); täisring = ±2π. Muu kõvera korral 0.
        Public Function Sweep() As Double
            If Edge.Kind <> CurveKind.Circle AndAlso Edge.Kind <> CurveKind.Ellipse Then Return 0
            If Edge.IsClosed Then Return If(AlongCurve, 2 * Math.PI, -2 * Math.PI)
            Dim a1 = AngleOf(StartPoint), a2 = AngleOf(EndPoint)
            Dim delta = a2 - a1
            If AlongCurve Then
                While delta <= 0.000000001
                    delta += 2 * Math.PI
                End While
            Else
                While delta >= -0.000000001
                    delta -= 2 * Math.PI
                End While
            End If
            Return delta
        End Function

        Public Function PointAt(fraction As Double) As V3
            Select Case Edge.Kind
                Case CurveKind.Line
                    Return StartPoint + (EndPoint - StartPoint) * fraction
                Case CurveKind.Circle, CurveKind.Ellipse
                    Dim a = AngleOf(StartPoint) + Sweep() * fraction
                    Dim r2 = If(Edge.Kind = CurveKind.Ellipse, Edge.Radius2, Edge.Radius)
                    Return Edge.Frame.Origin + Edge.Frame.X * (Edge.Radius * Math.Cos(a)) + Edge.Frame.Y * (r2 * Math.Sin(a))
                Case Else
                    Dim pts = Sample(0)
                    Return pts(CInt(Math.Round(fraction * (pts.Count - 1))))
            End Select
        End Function

        ' Punktid algusest lõpuni (otsad kaasa). Kaared jaotatakse nii, et kõõlu viga ≤ tolerance (0 = vaikimisi 0,01 mm).
        Public Function Sample(tolerance As Double) As List(Of V3)
            Dim tol = If(tolerance > 0, tolerance, 0.01)
            Dim result As New List(Of V3)
            Select Case Edge.Kind
                Case CurveKind.Line
                    result.Add(StartPoint) : result.Add(EndPoint)
                Case CurveKind.Circle, CurveKind.Ellipse
                    Dim sweep = Me.Sweep(), r = Math.Max(Edge.Radius, Edge.Radius2)
                    Dim stepAngle = If(r <= tol, Math.PI / 4, 2 * Math.Acos(Math.Max(0, 1 - tol / r)))
                    Dim n = Math.Max(2, Math.Min(720, CInt(Math.Ceiling(Math.Abs(sweep) / Math.Max(stepAngle, 0.001)))))
                    result.Add(StartPoint)
                    For i = 1 To n - 1
                        result.Add(PointAt(i / n))
                    Next
                    result.Add(EndPoint)
                Case Else
                    Dim pts = Edge.Samples
                    If pts Is Nothing OrElse pts.Length < 2 Then
                        result.Add(StartPoint) : result.Add(EndPoint)
                    Else
                        ' Lähimad näidised tippudele; kinnine serv = kogu kõver.
                        Dim i1 = 0, i2 = pts.Length - 1
                        If Not Edge.IsClosed Then
                            i1 = Nearest(pts, StartPoint) : i2 = Nearest(pts, EndPoint)
                        ElseIf Not AlongCurve Then
                            i1 = pts.Length - 1 : i2 = 0
                        End If
                        result.Add(StartPoint)
                        Dim stepI = If(i2 >= i1, 1, -1)
                        Dim k = i1 + stepI
                        While (stepI > 0 AndAlso k < i2) OrElse (stepI < 0 AndAlso k > i2)
                            result.Add(pts(k))
                            k += stepI
                        End While
                        result.Add(EndPoint)
                        result = Simplify(result, tol)
                    End If
            End Select
            Return result
        End Function

        ' Douglas–Peucker: jätab alles punktid, mis kalduvad sirgest üle tolerantsi (splaini tihe näidisrida hõredamaks).
        Private Shared Function Simplify(pts As List(Of V3), tol As Double) As List(Of V3)
            If pts.Count < 3 Then Return pts
            Dim keep(pts.Count - 1) As Boolean
            keep(0) = True : keep(pts.Count - 1) = True
            Dim stack As New Stack(Of (A As Integer, B As Integer))
            stack.Push((0, pts.Count - 1))
            ' Kinnine kõver: poolita, et alg- ja lõpp-punkt ei langeks kokku.
            If pts(0).DistanceTo(pts(pts.Count - 1)) < 0.000001 Then
                Dim mid = pts.Count \ 2
                keep(mid) = True
                stack.Clear() : stack.Push((0, mid)) : stack.Push((mid, pts.Count - 1))
            End If
            While stack.Count > 0
                Dim range = stack.Pop()
                Dim a = pts(range.A), d = pts(range.B) - a
                Dim len = d.Length, worst = -1, worstD = tol
                For i = range.A + 1 To range.B - 1
                    Dim v = pts(i) - a
                    Dim dist = If(len < 0.000000001, v.Length, v.Cross(d).Length / len)
                    If dist > worstD Then worstD = dist : worst = i
                Next
                If worst >= 0 Then
                    keep(worst) = True
                    stack.Push((range.A, worst)) : stack.Push((worst, range.B))
                End If
            End While
            Return pts.Where(Function(p, i) keep(i)).ToList()
        End Function

        Private Shared Function Nearest(pts As V3(), p As V3) As Integer
            Dim best = 0, bestD = Double.MaxValue
            For i = 0 To pts.Length - 1
                Dim d = pts(i).DistanceTo(p)
                If d < bestD Then bestD = d : best = i
            Next
            Return best
        End Function
    End Class

    Public Class BrepLoop
        Public Property IsOuter As Boolean
        Public ReadOnly Property Uses As New List(Of BrepEdgeUse)
    End Class

    ' B-splainpind (ka ratsionaalne): ainult normaali hindamiseks serva juures, et eristada lehe pinda lõikeservast.
    Public Class SplineSurface
        Public DegreeU As Integer
        Public DegreeV As Integer
        Public Control As V3(,)
        Public Weights As Double(,)
        Public KnotsU As Double()
        Public KnotsV As Double()

        Private Shared Function Basis(degree As Integer, knots As Double(), count As Integer, u As Double) As Double()
            Dim n(count + degree) As Double
            Dim last = knots(count)
            For i = 0 To count + degree - 1
                n(i) = If((u >= knots(i) AndAlso u < knots(i + 1)) OrElse (u >= last AndAlso knots(i) < last AndAlso knots(i + 1) >= last), 1.0, 0.0)
            Next
            For p = 1 To degree
                For i = 0 To count + degree - 1 - p
                    Dim a = knots(i + p) - knots(i), b = knots(i + p + 1) - knots(i + 1)
                    n(i) = If(a > 0, (u - knots(i)) / a * n(i), 0.0) + If(b > 0, (knots(i + p + 1) - u) / b * n(i + 1), 0.0)
                Next
            Next
            Return n
        End Function

        Public Function PointAt(u As Double, v As Double) As V3
            Dim nu = Control.GetLength(0), nv = Control.GetLength(1)
            Dim bu = Basis(DegreeU, KnotsU, nu, u), bv = Basis(DegreeV, KnotsV, nv, v)
            Dim sum As New V3(0, 0, 0), total = 0.0
            For i = 0 To nu - 1
                If bu(i) = 0 Then Continue For
                For j = 0 To nv - 1
                    Dim w = bu(i) * bv(j) * If(Weights Is Nothing, 1.0, Weights(i, j))
                    sum += Control(i, j) * w
                    total += w
                Next
            Next
            Return If(Math.Abs(total) < 1.0E-300, sum, sum * (1 / total))
        End Function

        ' Pinna normaal (du × dv) punktile p lähimas kohas: võrguotsing + lõplikud vahed. False, kui punkt ei ole pinnal.
        Public Function TryNormalNear(p As V3, ByRef normal As V3) As Boolean
            Dim u0 = KnotsU(DegreeU), u1 = KnotsU(Control.GetLength(0)), v0 = KnotsV(DegreeV), v1 = KnotsV(Control.GetLength(1))
            Dim bestU = u0, bestV = v0, bestD = Double.MaxValue
            Dim spanU = u1 - u0, spanV = v1 - v0
            Dim cu = (u0 + u1) / 2, cv = (v0 + v1) / 2
            For pass = 0 To 3
                Const n As Integer = 12
                For i = 0 To n
                    For j = 0 To n
                        Dim u = Math.Min(u1, Math.Max(u0, cu + spanU * (i / n - 0.5))), v = Math.Min(v1, Math.Max(v0, cv + spanV * (j / n - 0.5)))
                        Dim d = PointAt(u, v).DistanceTo(p)
                        If d < bestD Then bestD = d : bestU = u : bestV = v
                    Next
                Next
                cu = bestU : cv = bestV
                spanU /= 5 : spanV /= 5
            Next
            If bestD > 0.05 Then Return False
            Dim hu = (u1 - u0) * 0.001, hv = (v1 - v0) * 0.001
            Dim du = PointAt(Math.Min(u1, bestU + hu), bestV) - PointAt(Math.Max(u0, bestU - hu), bestV)
            Dim dv = PointAt(bestU, Math.Min(v1, bestV + hv)) - PointAt(bestU, Math.Max(v0, bestV - hv))
            Dim c = du.Cross(dv)
            If c.Length < 1.0E-300 Then Return False
            normal = c.Unit()
            Return True
        End Function
    End Class

    ' ADVANCED_FACE.
    Public Class BrepFace
        Public Property Id As Integer
        Public Property Kind As SurfaceKind
        Public Property SurfaceName As String = ""
        Public Property Frame As Frame3
        Public Property Radius As Double
        Public Property SemiAngle As Double
        Public Property SameSense As Boolean = True
        Public Property Spline As SplineSurface
        Public ReadOnly Property Loops As New List(Of BrepLoop)

        ' Tasapinna välisnormaal (materjalist välja).
        Public ReadOnly Property PlaneNormal As V3
            Get
                Return If(SameSense, Frame.Z, Frame.Z * -1)
            End Get
        End Property

        ' Silinder on nõgus (materjal väljaspool: painde sisepind või ava), kui tahk on pinna normaali vastu.
        Public ReadOnly Property IsConcave As Boolean
            Get
                Return Not SameSense
            End Get
        End Property

        ' Välisnormaal punktis p; False, kui pinda ei osata hinnata (splain jms).
        Public Function TryNormalAt(p As V3, ByRef normal As V3) As Boolean
            Select Case Kind
                Case SurfaceKind.Plane
                    normal = PlaneNormal
                    Return True
                Case SurfaceKind.Cylinder, SurfaceKind.Cone
                    Dim d = p - Frame.Origin
                    Dim h = d.Dot(Frame.Z)
                    Dim radial = d - Frame.Z * h
                    If radial.Length < 0.000000001 Then Return False
                    Dim n = radial.Unit()
                    If Kind = SurfaceKind.Cone Then n = (n * Math.Cos(SemiAngle) - Frame.Z * Math.Sin(SemiAngle)).Unit()
                    normal = If(SameSense, n, n * -1)
                    Return True
            End Select
            If Spline IsNot Nothing AndAlso Spline.TryNormalNear(p, normal) Then
                If Not SameSense Then normal = normal * -1
                Return True
            End If
            Return False
        End Function

        Public Iterator Function AllUses() As IEnumerable(Of BrepEdgeUse)
            For Each l In Loops
                For Each u In l.Uses
                    Yield u
                Next
            Next
        End Function

        ' Tahu pindala hinnang: tasapinnal täpne (hulknurk kaartega), muul pinnal tippude ümbrise järgi.
        Public Function ApproxArea() As Double
            If Kind = SurfaceKind.Plane Then
                Dim total = 0.0
                For Each l In Loops
                    Dim pts As New List(Of V3)
                    For Each u In l.Uses
                        Dim s = u.Sample(0.05)
                        pts.AddRange(s.Take(s.Count - 1))
                    Next
                    Dim sum As New V3(0, 0, 0)
                    For i = 0 To pts.Count - 1
                        sum += pts(i).Cross(pts((i + 1) Mod pts.Count))
                    Next
                    Dim a = Math.Abs(sum.Dot(Frame.Z)) / 2
                    total += If(l.IsOuter, a, -a)
                Next
                Return Math.Abs(total)
            End If
            Dim minP = New V3(Double.MaxValue, Double.MaxValue, Double.MaxValue), maxP = New V3(Double.MinValue, Double.MinValue, Double.MinValue)
            For Each u In AllUses()
                For Each p In u.Sample(0.5)
                    minP = New V3(Math.Min(minP.X, p.X), Math.Min(minP.Y, p.Y), Math.Min(minP.Z, p.Z))
                    maxP = New V3(Math.Max(maxP.X, p.X), Math.Max(maxP.Y, p.Y), Math.Max(maxP.Z, p.Z))
                Next
            Next
            Dim d = maxP - minP
            Return Math.Max(d.X * d.Y, Math.Max(d.Y * d.Z, d.X * d.Z))
        End Function
    End Class

    Public Class BrepSolid
        Public Property Name As String = ""
        Public ReadOnly Property Faces As New List(Of BrepFace)
        Public ReadOnly Property Edges As New Dictionary(Of Integer, BrepEdge)
    End Class

    ' STEP-i B-rep topoloogia lugeja: MANIFOLD_SOLID_BREP → CLOSED_SHELL → ADVANCED_FACE → kontuurid → servad.
    Public Class BrepReader
        Private ReadOnly file As StepFile
        Private ReadOnly scale As Double
        Public ReadOnly Property Warnings As New List(Of String)

        Public Sub New(source As StepFile)
            file = source
            scale = source.LengthScale()
        End Sub

        Public ReadOnly Property LengthScale As Double
            Get
                Return scale
            End Get
        End Property

        ' Kõik tahked kehad failis.
        Public Function ReadSolids() As List(Of BrepSolid)
            Dim result As New List(Of BrepSolid)
            For Each entity In file.Entities.Values.Where(Function(e) e.Name = "MANIFOLD_SOLID_BREP" OrElse e.Name = "BREP_WITH_VOIDS").OrderBy(Function(e) e.Id)
                If entity.Args.Count < 2 Then Continue For
                Dim shell = file.Find(entity.Args(1))
                If shell Is Nothing OrElse shell.Args.Count < 2 OrElse shell.Args(1).Kind <> StepKind.List Then Continue For
                Dim solid As New BrepSolid With {.Name = entity.Args(0).Text}
                For Each faceRef In shell.Args(1).Items
                    Dim face = ReadFace(file.Find(faceRef), solid)
                    If face IsNot Nothing Then solid.Faces.Add(face)
                Next
                If solid.Faces.Count > 0 Then result.Add(solid)
            Next
            Return result
        End Function

        Private Function Point(value As StepValue) As V3
            Dim e = file.Find(value)
            If e Is Nothing OrElse e.Args.Count < 2 OrElse e.Args(1).Kind <> StepKind.List Then Throw New StepFormatException("Vigane CARTESIAN_POINT.")
            Dim c = e.Args(1).Items
            Return New V3(If(c.Count > 0, c(0).AsNumber(), 0) * scale, If(c.Count > 1, c(1).AsNumber(), 0) * scale, If(c.Count > 2, c(2).AsNumber(), 0) * scale)
        End Function

        Private Function Direction(value As StepValue, fallback As V3) As V3
            Dim e = file.Find(value)
            If e Is Nothing OrElse e.Args.Count < 2 OrElse e.Args(1).Kind <> StepKind.List Then Return fallback
            Dim c = e.Args(1).Items
            Dim v = New V3(If(c.Count > 0, c(0).AsNumber(), 0), If(c.Count > 1, c(1).AsNumber(), 0), If(c.Count > 2, c(2).AsNumber(), 0))
            Return If(v.Length < 0.000000000001, fallback, v.Unit())
        End Function

        Private Function Placement(value As StepValue) As Frame3
            Dim e = file.Find(value)
            If e Is Nothing OrElse e.Args.Count < 2 Then Throw New StepFormatException("Vigane AXIS2_PLACEMENT_3D.")
            Dim f As New Frame3 With {.Origin = Point(e.Args(1))}
            f.Z = Direction(If(e.Args.Count > 2, e.Args(2), Nothing), New V3(0, 0, 1))
            Dim guess = If(Math.Abs(f.Z.X) < 0.9, New V3(1, 0, 0), New V3(0, 1, 0))
            Dim x = Direction(If(e.Args.Count > 3, e.Args(3), Nothing), guess)
            ' Ortogonaliseeri (ref_direction ei pruugi olla täpselt risti).
            x = x - f.Z * x.Dot(f.Z)
            If x.Length < 0.000000001 Then x = guess - f.Z * guess.Dot(f.Z)
            f.X = x.Unit()
            Return f
        End Function

        Private Function ReadFace(entity As StepEntity, solid As BrepSolid) As BrepFace
            If entity Is Nothing OrElse (entity.Name <> "ADVANCED_FACE" AndAlso entity.Name <> "FACE_SURFACE") OrElse entity.Args.Count < 4 Then Return Nothing
            Dim face As New BrepFace With {.Id = entity.Id, .SameSense = entity.Args(3).AsBool()}
            Dim surface = file.Find(entity.Args(2))
            face.SurfaceName = If(surface Is Nothing, "?", If(surface.IsComplex, String.Join("+", surface.Parts.Select(Function(p) p.Name)), surface.Name))
            face.Kind = SurfaceKind.Other
            If surface IsNot Nothing AndAlso Not surface.IsComplex Then
                Select Case surface.Name
                    Case "PLANE"
                        face.Kind = SurfaceKind.Plane
                        face.Frame = Placement(surface.Args(1))
                    Case "CYLINDRICAL_SURFACE"
                        face.Kind = SurfaceKind.Cylinder
                        face.Frame = Placement(surface.Args(1))
                        face.Radius = surface.Args(2).AsNumber() * scale
                    Case "CONICAL_SURFACE"
                        face.Kind = SurfaceKind.Cone
                        face.Frame = Placement(surface.Args(1))
                        face.Radius = surface.Args(2).AsNumber() * scale
                        face.SemiAngle = surface.Args(3).AsNumber() * file.AngleScale()
                End Select
            End If
            If surface IsNot Nothing AndAlso face.Kind = SurfaceKind.Other Then
                Try
                    face.Spline = ReadSplineSurface(surface)
                Catch ex As Exception When TypeOf ex Is StepFormatException OrElse TypeOf ex Is ArgumentException OrElse TypeOf ex Is IndexOutOfRangeException OrElse TypeOf ex Is NullReferenceException
                    face.Spline = Nothing
                End Try
            End If
            If entity.Args(1).Kind = StepKind.List Then
                For Each boundRef In entity.Args(1).Items
                    Dim bound = file.Find(boundRef)
                    If bound Is Nothing OrElse bound.Args.Count < 2 Then Continue For
                    Dim edgeLoop = file.Find(bound.Args(1))
                    If edgeLoop Is Nothing OrElse edgeLoop.Name <> "EDGE_LOOP" OrElse edgeLoop.Args.Count < 2 OrElse edgeLoop.Args(1).Kind <> StepKind.List Then Continue For
                    Dim l As New BrepLoop With {.IsOuter = bound.Name = "FACE_OUTER_BOUND"}
                    For Each orientedRef In edgeLoop.Args(1).Items
                        Dim oriented = file.Find(orientedRef)
                        If oriented Is Nothing OrElse oriented.Args.Count < 5 Then Continue For
                        Dim edge = ReadEdge(file.Find(oriented.Args(3)), solid)
                        If edge Is Nothing Then Continue For
                        If Not edge.Faces.Contains(face) Then edge.Faces.Add(face)
                        l.Uses.Add(New BrepEdgeUse With {.Edge = edge, .Forward = oriented.Args(4).AsBool()})
                    Next
                    If l.Uses.Count > 0 Then face.Loops.Add(l)
                Next
            End If
            ' Kui ükski kontuur ei ole märgitud väliseks (paljud CAD-id kirjutavad kõik FACE_BOUND-ina), on selleks suurima ulatusega
            ' kontuur: välisserv ümbritseb kõiki avasid. Esimene kontuur võib olla ava.
            If face.Loops.Count > 0 AndAlso Not face.Loops.Any(Function(x) x.IsOuter) Then
                face.Loops.OrderByDescending(Function(x) LoopExtent(x)).First().IsOuter = True
            End If
            Return face
        End Function

        ' Kontuuri ümbritseva karbi diagonaal.
        Friend Shared Function LoopExtent(edgeLoop As BrepLoop) As Double
            Dim minP = New V3(Double.MaxValue, Double.MaxValue, Double.MaxValue), maxP = New V3(Double.MinValue, Double.MinValue, Double.MinValue)
            For Each u In edgeLoop.Uses
                For Each p In u.Sample(0.5)
                    minP = New V3(Math.Min(minP.X, p.X), Math.Min(minP.Y, p.Y), Math.Min(minP.Z, p.Z))
                    maxP = New V3(Math.Max(maxP.X, p.X), Math.Max(maxP.Y, p.Y), Math.Max(maxP.Z, p.Z))
                Next
            Next
            Return If(maxP.X < minP.X, 0, (maxP - minP).Length)
        End Function

        Private Function ReadEdge(entity As StepEntity, solid As BrepSolid) As BrepEdge
            If entity Is Nothing OrElse entity.Name <> "EDGE_CURVE" OrElse entity.Args.Count < 5 Then Return Nothing
            Dim edge As BrepEdge = Nothing
            If solid.Edges.TryGetValue(entity.Id, edge) Then Return edge
            edge = New BrepEdge With {.Id = entity.Id, .SameSense = entity.Args(4).AsBool()}
            edge.P1 = VertexPoint(entity.Args(1))
            edge.P2 = VertexPoint(entity.Args(2))
            Dim curve = file.Find(entity.Args(3))
            ' SURFACE_CURVE / SEAM_CURVE viitavad tegelikule 3D-kõverale.
            Dim guard = 0
            While curve IsNot Nothing AndAlso (curve.Name = "SURFACE_CURVE" OrElse curve.Name = "SEAM_CURVE" OrElse curve.Name = "INTERSECTION_CURVE" OrElse curve.Name = "TRIMMED_CURVE") AndAlso guard < 4
                curve = file.Find(curve.Args(1))
                guard += 1
            End While
            edge.Kind = CurveKind.Other
            If curve IsNot Nothing Then
                Select Case curve.Name
                    Case "LINE"
                        edge.Kind = CurveKind.Line
                    Case "CIRCLE"
                        edge.Kind = CurveKind.Circle
                        edge.Frame = Placement(curve.Args(1))
                        edge.Radius = curve.Args(2).AsNumber() * scale
                        edge.Radius2 = edge.Radius
                    Case "ELLIPSE"
                        edge.Kind = CurveKind.Ellipse
                        edge.Frame = Placement(curve.Args(1))
                        edge.Radius = curve.Args(2).AsNumber() * scale
                        edge.Radius2 = curve.Args(3).AsNumber() * scale
                    Case Else
                        If curve.Parts.Any(Function(p) p.Name = "B_SPLINE_CURVE_WITH_KNOTS") Then
                            edge.Kind = CurveKind.Spline
                            edge.Samples = SampleSpline(curve)
                        End If
                End Select
            End If
            If edge.Kind = CurveKind.Other Then Warnings.Add("Serv #" & entity.Id.ToString() & ": kõverat " & If(curve Is Nothing, "?", curve.Name) & " ei tunta; asendatud sirglõiguga.")
            solid.Edges(entity.Id) = edge
            Return edge
        End Function

        Private Shared Function ExpandKnots(mults As StepValue, values As StepValue) As Double()
            Dim knots As New List(Of Double)
            For i = 0 To values.Items.Count - 1
                For k = 1 To CInt(mults.Items(i).AsNumber())
                    knots.Add(values.Items(i).AsNumber())
                Next
            Next
            Return knots.ToArray()
        End Function

        Private Function ReadSplineSurface(surface As StepEntity) As SplineSurface
            Dim basePart = If(surface.IsComplex, surface.Part("B_SPLINE_SURFACE"), surface.Part("B_SPLINE_SURFACE_WITH_KNOTS"))
            Dim knotPart = surface.Part("B_SPLINE_SURFACE_WITH_KNOTS")
            If basePart Is Nothing OrElse knotPart Is Nothing Then Return Nothing
            Dim o = If(surface.IsComplex, 0, 1), k = If(surface.IsComplex, 0, 8)
            Dim rows = basePart.Args(o + 2).Items
            Dim result As New SplineSurface With {.DegreeU = CInt(basePart.Args(o).AsNumber()), .DegreeV = CInt(basePart.Args(o + 1).AsNumber())}
            Dim nu = rows.Count, nv = rows(0).Items.Count
            Dim control(nu - 1, nv - 1) As V3
            For i = 0 To nu - 1
                For j = 0 To nv - 1
                    control(i, j) = Point(rows(i).Items(j))
                Next
            Next
            result.Control = control
            result.KnotsU = ExpandKnots(knotPart.Args(k), knotPart.Args(k + 2))
            result.KnotsV = ExpandKnots(knotPart.Args(k + 1), knotPart.Args(k + 3))
            If result.KnotsU.Length <> nu + result.DegreeU + 1 OrElse result.KnotsV.Length <> nv + result.DegreeV + 1 Then Return Nothing
            Dim rational = surface.Part("RATIONAL_B_SPLINE_SURFACE")
            If rational IsNot Nothing Then
                Dim weights(nu - 1, nv - 1) As Double
                For i = 0 To nu - 1
                    For j = 0 To nv - 1
                        weights(i, j) = rational.Args(0).Items(i).Items(j).AsNumber(1)
                    Next
                Next
                result.Weights = weights
            End If
            Return result
        End Function

        Private Function VertexPoint(value As StepValue) As V3
            Dim v = file.Find(value)
            If v Is Nothing OrElse v.Args.Count < 2 Then Throw New StepFormatException("Vigane VERTEX_POINT.")
            Return Point(v.Args(1))
        End Function

        ' B_SPLINE_CURVE_WITH_KNOTS (ka ratsionaalne liitkirje) → punktid de Boori algoritmiga.
        Private Function SampleSpline(curve As StepEntity) As V3()
            Dim degree As Integer, pointList As StepValue, multList As StepValue, knotList As StepValue, weightList As StepValue = Nothing
            If curve.IsComplex Then
                Dim basePart = curve.Part("B_SPLINE_CURVE"), knotPart = curve.Part("B_SPLINE_CURVE_WITH_KNOTS"), rational = curve.Part("RATIONAL_B_SPLINE_CURVE")
                If basePart Is Nothing OrElse knotPart Is Nothing Then Return Nothing
                degree = CInt(basePart.Args(0).AsNumber()) : pointList = basePart.Args(1)
                multList = knotPart.Args(0) : knotList = knotPart.Args(1)
                If rational IsNot Nothing Then weightList = rational.Args(0)
            Else
                degree = CInt(curve.Args(1).AsNumber()) : pointList = curve.Args(2)
                multList = curve.Args(6) : knotList = curve.Args(7)
            End If
            Dim control = pointList.Items.Select(Function(p) Point(p)).ToArray()
            Dim weights = If(weightList Is Nothing, Nothing, weightList.Items.Select(Function(w) w.AsNumber(1)).ToArray())
            Dim knots As New List(Of Double)
            For i = 0 To knotList.Items.Count - 1
                For k = 1 To CInt(multList.Items(i).AsNumber())
                    knots.Add(knotList.Items(i).AsNumber())
                Next
            Next
            If knots.Count <> control.Length + degree + 1 OrElse control.Length <= degree Then Return control
            Dim u0 = knots(degree), u1 = knots(control.Length)
            Dim n = Math.Max(24, control.Length * 8)
            Dim result(n) As V3
            For i = 0 To n
                result(i) = DeBoor(degree, knots, control, weights, u0 + (u1 - u0) * i / n)
            Next
            Return result
        End Function

        Private Shared Function DeBoor(p As Integer, knots As List(Of Double), control As V3(), weights As Double(), u As Double) As V3
            Dim n = control.Length - 1
            Dim k = p
            While k < n AndAlso u >= knots(k + 1)
                k += 1
            End While
            Dim d(p) As V3, w(p) As Double
            For j = 0 To p
                Dim wj = If(weights Is Nothing, 1.0, weights(j + k - p))
                d(j) = control(j + k - p) * wj : w(j) = wj
            Next
            For r = 1 To p
                For j = p To r Step -1
                    Dim denom = knots(j + 1 + k - r) - knots(j + k - p)
                    Dim a = If(Math.Abs(denom) < 1.0E-300, 0.0, (u - knots(j + k - p)) / denom)
                    d(j) = d(j - 1) * (1 - a) + d(j) * a
                    w(j) = w(j - 1) * (1 - a) + w(j) * a
                Next
            Next
            Return If(Math.Abs(w(p)) < 1.0E-300, d(p), d(p) * (1 / w(p)))
        End Function
    End Class
End Namespace
