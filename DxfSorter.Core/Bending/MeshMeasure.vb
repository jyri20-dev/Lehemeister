Imports System.Globalization

Namespace Bending

    ' 3D-vaate lõige (1.13.12): tasapind teljega risti, lõikejooned ja ristlõike mõõdud.
    Public Class MeshSection
        Public ReadOnly Property Segments As New List(Of (A As Vec3, B As Vec3))
        ' 0 = X, 1 = Y, 2 = Z.
        Public Property Axis As Integer
        Public Property Position As Double
        Public Property Length As Double
        Public Property Loops As Integer
        Public Property OpenEnds As Integer
        ' Ristlõike pindala (avad maha arvatud); NaN, kui lõikejoon ei ole kinnine.
        Public Property Area As Double = Double.NaN
        ' Ristlõike ulatus kahe ülejäänud telje suunas.
        Public Property Width As Double
        Public Property Height As Double

        Public Function Describe() As String
            Dim name = "XYZ".Substring(Math.Max(0, Math.Min(2, Axis)), 1)
            If Segments.Count = 0 Then Return $"Lõige {name} = {MeshMeasure.Number(Position)} mm: tasapind ei läbi detaili."
            Dim text = $"Lõige {name} = {MeshMeasure.Number(Position)} mm · ristlõige {MeshMeasure.Number(Width)} × {MeshMeasure.Number(Height)} mm · lõikejoon {MeshMeasure.Number(Length)} mm"
            If Double.IsNaN(Area) Then
                text &= " · pindala ei arvutatud (lõikejoon ei ole kinnine)"
            Else
                text &= $" · pindala {MeshMeasure.Number(Area)} mm² · kontuure {Loops}"
            End If
            Return text
        End Function
    End Class

    Public Class MeshHit
        Public Property Point As Vec3
        ' Punkt haaras pinna serva tipu külge.
        Public Property Snapped As Boolean
    End Class

    ' 3D-vaate mõõtmine ja lõige (ABVieweri 2. etapp). Ainult vaatamiseks ja kontrolliks: võrk on sama, mida 3D-vaade näitab
    ' (STEP-i pinnad ribadena või arvutatud painutatud detail), kõverad pinnad on tahkudeks jagatud.
    Public NotInheritable Class MeshMeasure
        Friend Shared Function Number(value As Double) As String
            Return value.ToString("N2", CultureInfo.GetCultureInfo("et-EE"))
        End Function

        Private Shared Function Coordinate(p As Vec3, axis As Integer) As Double
            Return If(axis = 0, p.X, If(axis = 1, p.Y, p.Z))
        End Function

        Public Shared Function Range(quads As IEnumerable(Of MeshQuad), axis As Integer) As (Min As Double, Max As Double)
            Dim low = Double.MaxValue, high = Double.MinValue
            For Each quad In quads
                For Each corner In quad.Corners
                    Dim value = Coordinate(corner, axis)
                    If value < low Then low = value
                    If value > high Then high = value
                Next
            Next
            If low > high Then Return (0, 0)
            Return (low, high)
        End Function

        Public Shared Function DescribeDistance(a As Vec3, b As Vec3) As String
            Dim dx = b.X - a.X, dy = b.Y - a.Y, dz = b.Z - a.Z
            Return $"Kaugus {Number(Math.Sqrt(dx * dx + dy * dy + dz * dz))} mm · ΔX {Number(Math.Abs(dx))} · ΔY {Number(Math.Abs(dy))} · ΔZ {Number(Math.Abs(dz))}"
        End Function

        ' Kumer hulknurk lõigatakse tasapinnaga: alles jääb pool, kus (koordinaat − asukoht)·märk ≥ 0. arrive(i) = tippu i saabuva serva
        ' joonistamise lipp (algse serva lipp või lõikeserv = True). Tagastab False, kui midagi ei jää.
        Private Shared Function ClipPolygon(corners As Vec3(), edgeReal As Boolean(), axis As Integer, position As Double, sign As Double,
                                            output As List(Of Vec3), arrive As List(Of Boolean), ByRef cutA As Vec3, ByRef cutB As Vec3, ByRef hasCut As Boolean) As Boolean
            output.Clear() : arrive.Clear() : hasCut = False
            Dim count = corners.Length
            Dim distance(count - 1) As Double
            Dim anyInside = False, anyOutside = False
            For i = 0 To count - 1
                distance(i) = (Coordinate(corners(i), axis) - position) * sign
                If distance(i) >= 0 Then anyInside = True Else anyOutside = True
            Next
            If Not anyInside Then Return False
            If Not anyOutside Then
                For i = 0 To count - 1
                    output.Add(corners(i)) : arrive.Add(edgeReal((i + count - 1) Mod count))
                Next
                Return True
            End If
            Dim cuts As New List(Of Vec3)(2)
            For i = 0 To count - 1
                Dim j = (i + 1) Mod count
                Dim inI = distance(i) >= 0, inJ = distance(j) >= 0
                If inI AndAlso inJ Then
                    output.Add(corners(j)) : arrive.Add(edgeReal(i))
                ElseIf inI <> inJ Then
                    Dim t = distance(i) / (distance(i) - distance(j))
                    Dim hit As New Vec3(corners(i).X + (corners(j).X - corners(i).X) * t, corners(i).Y + (corners(j).Y - corners(i).Y) * t, corners(i).Z + (corners(j).Z - corners(i).Z) * t)
                    cuts.Add(hit)
                    If inI Then
                        output.Add(hit) : arrive.Add(edgeReal(i))
                    Else
                        output.Add(hit) : arrive.Add(True)
                        output.Add(corners(j)) : arrive.Add(edgeReal(i))
                    End If
                End If
            Next
            If cuts.Count = 2 Then
                cutA = cuts(0) : cutB = cuts(1)
                Dim dx = cutB.X - cutA.X, dy = cutB.Y - cutA.Y, dz = cutB.Z - cutA.Z
                hasCut = dx * dx + dy * dy + dz * dz > 0.0000000001
            End If
            Return output.Count >= 3
        End Function

        ''' <summary>Lõikab võrgu tasapinnaga (telg 0/1/2, asukoht mm). Alles jääb pool, kus koordinaat ≤ asukoht (keepAbove = False) või ≥ asukoht.
        ''' section saab lõikejooned ja ristlõike mõõdud.</summary>
        Public Shared Function Cut(quads As IList(Of MeshQuad), axis As Integer, position As Double, keepAbove As Boolean, ByRef section As MeshSection) As List(Of MeshQuad)
            section = New MeshSection With {.Axis = axis, .Position = position}
            Dim result As New List(Of MeshQuad)
            Dim output As New List(Of Vec3), arrive As New List(Of Boolean)
            Dim sign = If(keepAbove, 1.0, -1.0)
            For Each quad In quads
                Dim real(3) As Boolean
                For i = 0 To 3
                    real(i) = (quad.EdgeMask And (1 << i)) <> 0
                Next
                Dim a As Vec3, b As Vec3, hasCut As Boolean
                If Not ClipPolygon(quad.Corners, real, axis, position, sign, output, arrive, a, b, hasCut) Then Continue For
                If hasCut Then section.Segments.Add((a, b))
                Dim n = output.Count
                If n = 4 AndAlso Not hasCut Then
                    result.Add(quad)
                    Continue For
                End If
                ' Lehvik tipust 0: kolmnurk (0, i, i+1) kõdunud nelinurgana; serva k (tipp k → k+1) lipp = arrive(k+1).
                For i = 1 To n - 2
                    Dim mask = 0
                    If i = 1 AndAlso arrive(1) Then mask = mask Or 1
                    If arrive(i + 1) Then mask = mask Or 2
                    If i = n - 2 AndAlso arrive(0) Then mask = mask Or 8
                    result.Add(New MeshQuad With {.Corners = {output(0), output(i), output(i + 1), output(i + 1)}, .Normal = quad.Normal,
                                                  .BendIndex = quad.BendIndex, .FlangeIndex = quad.FlangeIndex, .EdgeMask = mask, .Side = quad.Side})
                Next
            Next
            Summarize(section)
            Return result
        End Function

        ''' <summary>Sama kolmnurkvõrgule (veeb): points = x, y, z järjest, triangles = tippude numbrid kolmekaupa.</summary>
        Public Shared Function CutTriangles(points As Single(), triangles As Integer(), axis As Integer, position As Double, keepAbove As Boolean, ByRef section As MeshSection) As (Points As Single(), Triangles As Integer())
            section = New MeshSection With {.Axis = axis, .Position = position}
            Dim outPoints As New List(Of Single), outTriangles As New List(Of Integer)
            Dim output As New List(Of Vec3), arrive As New List(Of Boolean)
            Dim real = {False, False, False}
            Dim sign = If(keepAbove, 1.0, -1.0)
            Dim corners(2) As Vec3
            For k = 0 To triangles.Length - 3 Step 3
                For i = 0 To 2
                    Dim index = 3 * triangles(k + i)
                    corners(i) = New Vec3(points(index), points(index + 1), points(index + 2))
                Next
                Dim a As Vec3, b As Vec3, hasCut As Boolean
                If Not ClipPolygon(corners, real, axis, position, sign, output, arrive, a, b, hasCut) Then Continue For
                If hasCut Then section.Segments.Add((a, b))
                Dim first = outPoints.Count \ 3
                For Each p In output
                    outPoints.Add(CSng(p.X)) : outPoints.Add(CSng(p.Y)) : outPoints.Add(CSng(p.Z))
                Next
                For i = 1 To output.Count - 2
                    outTriangles.Add(first) : outTriangles.Add(first + i) : outTriangles.Add(first + i + 1)
                Next
            Next
            Summarize(section)
            Return (outPoints.ToArray(), outTriangles.ToArray())
        End Function

        Public Shared Function Range(points As Single(), axis As Integer) As (Min As Double, Max As Double)
            Dim low = Double.MaxValue, high = Double.MinValue
            For i = axis To points.Length - 1 Step 3
                If points(i) < low Then low = points(i)
                If points(i) > high Then high = points(i)
            Next
            If low > high Then Return (0, 0)
            Return (low, high)
        End Function

        ' Lõikejoonte kokkuvõte: pikkus, ulatus, kinnised kontuurid ja pindala (paaris-paaritu pesastus).
        Private Shared Sub Summarize(section As MeshSection)
            If section.Segments.Count = 0 Then Return
            Dim u = If(section.Axis = 0, 1, 0), v = If(section.Axis = 2, 1, 2)
            Dim flat = section.Segments.Select(Function(s) (AX:=Coordinate(s.A, u), AY:=Coordinate(s.A, v), BX:=Coordinate(s.B, u), BY:=Coordinate(s.B, v))).ToList()
            section.Length = flat.Sum(Function(s) Math.Sqrt((s.BX - s.AX) ^ 2 + (s.BY - s.AY) ^ 2))
            Dim minU = flat.Min(Function(s) Math.Min(s.AX, s.BX)), maxU = flat.Max(Function(s) Math.Max(s.AX, s.BX))
            Dim minV = flat.Min(Function(s) Math.Min(s.AY, s.BY)), maxV = flat.Max(Function(s) Math.Max(s.AY, s.BY))
            section.Width = maxU - minU : section.Height = maxV - minV
            ' Otspunktid sõlmedeks (0,002 mm võre; float-võrgu ümardus).
            Const Grid As Double = 0.002
            Dim nodes As New Dictionary(Of (Long, Long), Integer)
            Dim nodePoint As New List(Of (X As Double, Y As Double))
            Dim links As New List(Of List(Of Integer))
            Dim nodeOf = Function(x As Double, y As Double) As Integer
                             Dim gx = CLng(Math.Round(x / Grid)), gy = CLng(Math.Round(y / Grid))
                             For ix = gx - 1 To gx + 1
                                 For iy = gy - 1 To gy + 1
                                     Dim found As Integer
                                     If nodes.TryGetValue((ix, iy), found) Then Return found
                                 Next
                             Next
                             nodes((gx, gy)) = nodePoint.Count
                             nodePoint.Add((x, y))
                             links.Add(New List(Of Integer))
                             Return nodePoint.Count - 1
                         End Function
            For Each s In flat
                Dim a = nodeOf(s.AX, s.AY), b = nodeOf(s.BX, s.BY)
                If a = b Then Continue For
                If links(a).Contains(b) Then Continue For
                links(a).Add(b) : links(b).Add(a)
            Next
            section.OpenEnds = links.Where(Function(l) l.Count <> 2 AndAlso l.Count > 0).Count()
            If section.OpenEnds > 0 Then Return
            Dim seen(nodePoint.Count - 1) As Boolean
            Dim loops As New List(Of List(Of (X As Double, Y As Double)))
            For start = 0 To nodePoint.Count - 1
                If seen(start) OrElse links(start).Count = 0 Then Continue For
                Dim path As New List(Of (X As Double, Y As Double))
                Dim previous = -1, current = start
                Do
                    seen(current) = True
                    path.Add(nodePoint(current))
                    Dim nextNode = If(links(current)(0) <> previous, links(current)(0), links(current)(1))
                    previous = current : current = nextNode
                Loop While current <> start AndAlso Not seen(current)
                If path.Count >= 3 Then loops.Add(path)
            Next
            Dim areaOf = Function(path As List(Of (X As Double, Y As Double))) As Double
                             Dim sum = 0.0
                             For i = 0 To path.Count - 1
                                 Dim p = path(i), q = path((i + 1) Mod path.Count)
                                 sum += p.X * q.Y - q.X * p.Y
                             Next
                             Return Math.Abs(sum) / 2
                         End Function
            Dim inside = Function(path As List(Of (X As Double, Y As Double)), x As Double, y As Double) As Boolean
                             Dim hit = False
                             For i = 0 To path.Count - 1
                                 Dim p = path(i), q = path((i + 1) Mod path.Count)
                                 If (p.Y > y) <> (q.Y > y) AndAlso x < p.X + (q.X - p.X) * (y - p.Y) / (q.Y - p.Y) Then hit = Not hit
                             Next
                             Return hit
                         End Function
            Dim total = 0.0
            For i = 0 To loops.Count - 1
                ' Proovipunkt: esimese serva keskkoht (teise kontuuri tipuga kokku langemise vältimiseks).
                Dim px = (loops(i)(0).X + loops(i)(1).X) / 2, py = (loops(i)(0).Y + loops(i)(1).Y) / 2
                Dim depth = 0
                For j = 0 To loops.Count - 1
                    If j <> i AndAlso inside(loops(j), px, py) Then depth += 1
                Next
                total += If(depth Mod 2 = 0, 1, -1) * areaOf(loops(i))
            Next
            section.Loops = loops.Count
            section.Area = total
        End Sub

        ''' <summary>Vaates klõpsatud punkt (vaate ühikutes nagu BendGeometry.Project: X paremale, Y üles, keskpunkti suhtes) detaili pinnal.
        ''' Haarab tabatud tahu päris serva tipu külge, kui see on vaates lähemal kui snapRadius. Nothing, kui detaili ei tabatud.</summary>
        Public Shared Function Pick(quads As IList(Of MeshQuad), centre As Vec3, yawDegrees As Double, pitchDegrees As Double, viewX As Double, viewY As Double, snapRadius As Double) As MeshHit
            If quads Is Nothing Then Return Nothing
            Dim yaw = yawDegrees * Math.PI / 180, pitch = pitchDegrees * Math.PI / 180
            Dim cy = Math.Cos(yaw), sy = Math.Sin(yaw), cp = Math.Cos(pitch), sp = Math.Sin(pitch)
            Dim rotate = Function(x As Double, y As Double, z As Double) As Vec3
                             Dim x1 = cy * x + sy * z, z1 = -sy * x + cy * z
                             Return New Vec3(x1, cp * y - sp * z1, sp * y + cp * z1)
                         End Function
            Dim best As MeshQuad = Nothing, bestDepth = Double.MinValue
            Dim view(3) As Vec3
            For Each quad In quads
                Dim normal = rotate(quad.Normal.X, quad.Normal.Y, quad.Normal.Z)
                If normal.Z <= 0.000001 Then Continue For
                Dim positive = 0, negative = 0
                For i = 0 To 3
                    view(i) = rotate(quad.Corners(i).X - centre.X, quad.Corners(i).Y - centre.Y, quad.Corners(i).Z - centre.Z)
                Next
                For i = 0 To 3
                    Dim j = (i + 1) Mod 4
                    Dim cross = (view(j).X - view(i).X) * (viewY - view(i).Y) - (view(j).Y - view(i).Y) * (viewX - view(i).X)
                    If cross > 0.000000001 Then positive += 1
                    If cross < -0.000000001 Then negative += 1
                Next
                If positive <> 0 AndAlso negative <> 0 Then Continue For
                Dim depth = view(0).Z - (normal.X * (viewX - view(0).X) + normal.Y * (viewY - view(0).Y)) / normal.Z
                If depth > bestDepth Then
                    bestDepth = depth : best = quad
                End If
            Next
            If best Is Nothing Then Return Nothing
            ' Tagasi mudeli koordinaatidesse: p = Ry(yaw)ᵀ·Rx(pitch)ᵀ·p' + keskpunkt.
            Dim y1 = cp * viewY + sp * bestDepth, zr = -sp * viewY + cp * bestDepth
            Dim hit As New MeshHit With {.Point = New Vec3(cy * viewX - sy * zr + centre.X, y1 + centre.Y, sy * viewX + cy * zr + centre.Z)}
            Dim nearest = snapRadius
            For i = 0 To 3
                If (best.EdgeMask And ((1 << i) Or (1 << ((i + 3) Mod 4)))) = 0 Then Continue For
                Dim p = rotate(best.Corners(i).X - centre.X, best.Corners(i).Y - centre.Y, best.Corners(i).Z - centre.Z)
                Dim gap = Math.Sqrt((p.X - viewX) ^ 2 + (p.Y - viewY) ^ 2)
                If gap <= nearest Then
                    nearest = gap
                    hit.Point = best.Corners(i)
                    hit.Snapped = True
                End If
            Next
            Return hit
        End Function

        ''' <summary>Punkti projektsioon vaatesse (sama teisendus mis BendGeometry.Project).</summary>
        Public Shared Function ToView(point As Vec3, centre As Vec3, yawDegrees As Double, pitchDegrees As Double) As Vec3
            Dim yaw = yawDegrees * Math.PI / 180, pitch = pitchDegrees * Math.PI / 180
            Dim x = point.X - centre.X, y = point.Y - centre.Y, z = point.Z - centre.Z
            Dim x1 = Math.Cos(yaw) * x + Math.Sin(yaw) * z, z1 = -Math.Sin(yaw) * x + Math.Cos(yaw) * z
            Return New Vec3(x1, Math.Cos(pitch) * y - Math.Sin(pitch) * z1, Math.Sin(pitch) * y + Math.Cos(pitch) * z1)
        End Function
    End Class
End Namespace
