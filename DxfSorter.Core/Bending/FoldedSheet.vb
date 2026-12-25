Imports System.IO

Namespace Bending

    ''' <summary>
    ''' 1.40.0: painutatud lehe osad koos lahtilaotuse ja ruumi vastavusega. Joonestuse 3D kasutab seda selleks, et leida, millisele
    ''' seinale, servale või paindele hiir näitab, ja et ava läheks lahtilaotuses õigesse kohta. Voltimine on sama, millega kirjutatakse STEP
    ''' (BentSolidStep). Koordinaadid: lahtilaotus X, Y; ruumis on põhiplaadi alumine pind kõrgusel 0.
    ''' </summary>
    Public NotInheritable Class FoldedSheet

        ''' <summary>Tasane sein: lahtilaotuse punkt (x, y) kõrgusel z seina alumisest pinnast → Origin + x·X + y·Y + z·Normal.</summary>
        Public NotInheritable Class Wall
            Public Property Origin As Double()
            Public Property X As Double()
            Public Property Y As Double()
            Public Property Normal As Double()
            ''' <summary>Seina kontuur ja avad lahtilaotuses.</summary>
            Public ReadOnly Property Loops As New List(Of List(Of DrawSegment))
            ''' <summary>Painded põhiplaadist selle seinani (järjekorranumbrid sisendis).</summary>
            Public ReadOnly Property Path As New List(Of Integer)

            Public Function Place(px As Double, py As Double, pz As Double) As Double()
                Return {Origin(0) + px * X(0) + py * Y(0) + pz * Normal(0), Origin(1) + px * X(1) + py * Y(1) + pz * Normal(1), Origin(2) + px * X(2) + py * Y(2) + pz * Normal(2)}
            End Function

            ''' <summary>Ruumi punkt seina lahtilaotuse koordinaatides (x, y ja kõrgus seina alumisest pinnast).</summary>
            Public Function Flat(p As Double()) As Double()
                Dim d = {p(0) - Origin(0), p(1) - Origin(1), p(2) - Origin(2)}
                Dim along = Function(axis As Double()) d(0) * axis(0) + d(1) * axis(1) + d(2) * axis(2)
                Return {along(X), along(Y), along(Normal)}
            End Function
        End Class

        ''' <summary>Paine: telg ruumis ja raadiused.</summary>
        Public NotInheritable Class Bend
            Public Property Index As Integer
            Public Property Axis As Double()
            Public Property Direction As Double()
            Public Property InnerRadius As Double
            Public Property Angle As Double
            Public Property Up As Boolean
        End Class

        ''' <summary>Seina sirge väliskontuuri serv (mitte paindega ühine): sinna saab uue seina panna.</summary>
        Public NotInheritable Class Edge
            Public Property WallIndex As Integer
            ''' <summary>Lahtilaotuses; materjal on suunast A → B vasakul.</summary>
            Public Property AX As Double
            Public Property AY As Double
            Public Property BX As Double
            Public Property BY As Double
        End Class

        ''' <summary>
        ''' Tükk detaili pinnast ekraanile ja hiirega tabamiseks: seina või painde pealmine või alumine pind, või paksuse külg ühe
        ''' kontuuri lõigu juures. Pealmine = lahtilaotuse ülemine pool.
        ''' </summary>
        Public NotInheritable Class Patch
            Public Property WallIndex As Integer = -1
            Public Property BendIndex As Integer = -1
            Public Property Rim As Boolean
            Public Property Top As Boolean
            ''' <summary>Paksuse küljel: sirge lõigu otsad lahtilaotuses (materjal vasakul); kaarel ja painde küljel Nothing.</summary>
            Public Property Side As Edge
            ''' <summary>Paksuse küljel: ava järjekorranumber seinal (0 = väliskontuur).</summary>
            Public Property LoopIndex As Integer
            Public ReadOnly Property Points As New List(Of Double())
            Public ReadOnly Property Normals As New List(Of Double())
            Public ReadOnly Property Triangles As New List(Of Integer)
        End Class

        Public ReadOnly Property Patches As New List(Of Patch)
        ''' <summary>Servajooned ekraanile; Soft: painde algus- ja lõpujoon (pind läheb seal sujuvalt üle).</summary>
        Public ReadOnly Property Lines As New List(Of (Points As Double()(), Soft As Boolean))
        Public ReadOnly Property Walls As New List(Of Wall)
        Public ReadOnly Property Bends As New List(Of Bend)
        Public ReadOnly Property Edges As New List(Of Edge)
        Public Property Thickness As Double
        ''' <summary>Avad ja väljalõiked, mis ulatuvad painde alasse: kehas ja STEP-is neid ei ole, 3D-s on näha ainult piirjoon.</summary>
        Public Property Skipped As Integer
    End Class

    Partial Public NotInheritable Class BentSolidStep
        ' Sein, mis jääb paigale (selles punktis); ilma selleta on see suurim tasane osa.
        Private rootAt As P2?

        Private Function RootRegion() As Region
            If rootAt.HasValue Then
                Dim place = rootAt.Value
                Dim found = flats.FirstOrDefault(Function(f) Inside(place, f.Outer.Select(Function(k) items(k).Part)))
                If found IsNot Nothing Then Return found
            End If
            Return flats.OrderByDescending(Function(f) f.Area).First()
        End Function

        Private Shared Function SegmentOf(p As Piece) As DrawSegment
            If Not p.IsArc Then Return DrawSegment.Line(p.A.X, p.A.Y, p.B.X, p.B.Y)
            Return If(p.T1 >= p.T0, DrawSegment.Arc(p.C.X, p.C.Y, p.R, p.T0, p.T1), DrawSegment.Arc(p.C.X, p.C.Y, p.R, p.T1, p.T0))
        End Function

        Private Shared Function Triple(p As V) As Double()
            Return {p.X, p.Y, p.Z}
        End Function

        Partial Private Structure V
            Public Shared Operator +(a As V, b As V) As V
                Return New V(a.X + b.X, a.Y + b.Y, a.Z + b.Z)
            End Operator
        End Structure

        ''' <summary>Voldib lahtilaotuse ja kirjutab soovi korral STEP-faili (fileName tühi = ei kirjuta). Põhiplaat on sein, mille sees on
        ''' punkt rootX, rootY; selle alumine pind jääb kõrgusele 0.</summary>
        Public Shared Function Fold(fileName As String, partName As String, contour As IEnumerable(Of DrawSegment), marks As IEnumerable(Of DrawingBendMark),
                                    thickness As Double, holes As IEnumerable(Of FlatBlank.Hole), cutouts As IEnumerable(Of List(Of DrawSegment)), rootX As Double, rootY As Double, Optional kFactor As Double = BentSolidStep.KFactor) As FoldedSheet
            If Not (thickness > 0) Then Throw New ArgumentException("Paksus peab olema suurem kui 0.", NameOf(thickness))
            Dim builder As New BentSolidStep(thickness) With {.simplifyCorners = True, .rootAt = New P2(rootX, rootY), .neutral = kFactor}
            builder.ReadContour(contour)
            builder.ReadBends(marks, allowFlat:=True)
            builder.SplitAndLoop(holes.ToList(), cutouts)
            builder.BuildTree()
            builder.BuildFaces()
            builder.CheckClosed()
            If fileName <> "" Then
                ' Mudel on keskpinna ümber; Joonestuses on põhiplaadi alumine pind tööpinnal.
                For index = 0 To builder.vertexPos.Count - 1
                    builder.vertexPos(index) = builder.vertexPos(index) + New V(0, 0, thickness / 2)
                Next
                For Each face In builder.faceDefs
                    face.Origin = face.Origin + New V(0, 0, thickness / 2)
                Next
                For Each edge In builder.edgeDefs
                    If edge.IsCircle Then edge.Center = edge.Center + New V(0, 0, thickness / 2)
                Next
                builder.WriteFile(fileName, partName)
            End If
            Dim result As New FoldedSheet With {.Thickness = thickness}
            Dim lift = New V(0, 0, thickness / 2)
            For Each region In builder.flats
                Dim path = region.Path
                Dim wall As New FoldedSheet.Wall With {.Origin = Triple(builder.UpChain(path, New V(0, 0, -thickness / 2)) + lift),
                    .X = Triple(builder.UpDir(path, New V(1, 0, 0))), .Y = Triple(builder.UpDir(path, New V(0, 1, 0))), .Normal = Triple(builder.UpDir(path, New V(0, 0, 1)))}
                wall.Path.AddRange(path)
                For Each part In {region.Outer}.Concat(region.Holes)
                    wall.Loops.Add(part.Select(Function(k) SegmentOf(builder.items(k).Part)).ToList())
                Next
                ' Kontuuri suund: välisserv võib ringi mõlemat pidi joosta; siin on materjal alati vasakul.
                Dim turn = AreaOf(region.Outer.Select(Function(k) builder.items(k).Part)) > 0
                For Each k In region.Outer
                    Dim item = builder.items(k)
                    If item.Kind <> 0 OrElse item.Part.IsArc Then Continue For
                    Dim a = item.Part.StartPoint(), b = item.Part.EndPoint()
                    If Not turn Then
                        Dim keep = a
                        a = b
                        b = keep
                    End If
                    result.Edges.Add(New FoldedSheet.Edge With {.WallIndex = result.Walls.Count, .AX = a.X, .AY = a.Y, .BX = b.X, .BY = b.Y})
                Next
                result.Walls.Add(wall)
            Next
            For index = 0 To builder.bends.Count - 1
                Dim b = builder.bends(index)
                Dim h = thickness / 2 + b.R
                result.Bends.Add(New FoldedSheet.Bend With {.Index = index, .InnerRadius = b.R, .Angle = b.Beta * 180 / Math.PI, .Up = b.Sg > 0,
                    .Axis = Triple(builder.UpChain(b.Path, New V(b.Cx - b.Nx * b.W / 2, b.Cy - b.Ny * b.W / 2, b.Sg * h)) + lift),
                    .Direction = Triple(builder.UpDir(b.Path, New V(b.Ux, b.Uy, 0)))})
            Next
            builder.Cover(result)
            result.Skipped = builder.skippedCutouts.Count
            builder.OutlineSkipped(result)
            Return result
        End Function

        ''' <summary>Painde alasse ulatuva ava piirjoon volditud pinnal (mõlemal pool), et oleks näha, kus ava on.</summary>
        Private Sub OutlineSkipped(result As FoldedSheet)
            Dim lift = New V(0, 0, t / 2)
            Dim areas = flats.Select(Function(region) (Region:=region, Ring:=LoopPoints(region.Outer, False))).ToList()
            For Each cut In skippedCutouts
                For Each segment In cut.Segments
                    Const count As Integer = 24
                    For Each layer In {1, -1}
                        Dim row As New List(Of Double())
                        For k = 0 To count
                            Dim p = AlongSegment(segment, k / count)
                            Dim bent = zones.FirstOrDefault(Function(zone)
                                                                Dim b = bends(zone.Label)
                                                                Dim s = (p.X - b.Cx) * b.Nx + (p.Y - b.Cy) * b.Ny, a = (p.X - b.Cx) * b.Ux + (p.Y - b.Cy) * b.Uy
                                                                Return Math.Abs(s) <= b.W / 2 AndAlso a >= Math.Min(b.Lo0, b.Hi0) - 0.01 AndAlso a <= Math.Max(b.Lo1, b.Hi1) + 0.01
                                                            End Function)
                            If bent IsNot Nothing Then
                                row.Add(Triple(UpChain(bends(bent.Label).Path, ArcMap(bends(bent.Label), p.X, p.Y, layer * t / 2)) + lift))
                                Continue For
                            End If
                            Dim home = areas.FirstOrDefault(Function(area) RingHolds(area.Ring, p))
                            If home.Region Is Nothing Then
                                If row.Count > 1 Then result.Lines.Add((row.ToArray(), False))
                                row = New List(Of Double())
                            Else
                                row.Add(Triple(UpChain(home.Region.Path, New V(p.X, p.Y, layer * t / 2)) + lift))
                            End If
                        Next
                        If row.Count > 1 Then result.Lines.Add((row.ToArray(), False))
                    Next
                Next
            Next
        End Sub

        Private Shared Function AlongSegment(segment As DrawSegment, share As Double) As P2
            If Not segment.IsArc Then Return New P2(segment.X1 + (segment.X2 - segment.X1) * share, segment.Y1 + (segment.Y2 - segment.Y1) * share)
            Dim angle = segment.A0 + (segment.A1 - segment.A0) * share
            Return New P2(segment.CX + segment.R * Math.Cos(angle), segment.CY + segment.R * Math.Sin(angle))
        End Function

        Private Shared Function RingHolds(ring As List(Of P2), p As P2) As Boolean
            Dim inside = False
            For i = 0 To ring.Count - 1
                Dim a = ring(i), b = ring((i + 1) Mod ring.Count)
                If (a.Y > p.Y) <> (b.Y > p.Y) AndAlso p.X < (b.X - a.X) * (p.Y - a.Y) / (b.Y - a.Y) + a.X Then inside = Not inside
            Next
            Return inside
        End Function

        ''' <summary>Pinnatükid ja servajooned: sama voltimine mis STEP-is, kaared murdjoontena.</summary>
        Private Sub Cover(result As FoldedSheet)
            Dim lift = New V(0, 0, t / 2)
            For Each entry In flats.Select(Function(f) (Region:=f, Zone:=False)).Concat(zones.Select(Function(z) (Region:=z, Zone:=True)))
                Dim reg = entry.Region, inZone = entry.Zone
                Dim wallIndex = If(inZone, -1, flats.IndexOf(reg)), bendIndex = If(inZone, reg.Label, -1)
                Dim place As Func(Of P2, Integer, V)
                If inZone Then
                    place = Function(p, layer) UpChain(bends(bendIndex).Path, ArcMap(bends(bendIndex), p.X, p.Y, layer * t / 2)) + lift
                Else
                    place = Function(p, layer) UpChain(reg.Path, New V(p.X, p.Y, layer * t / 2)) + lift
                End If
                Dim tris As List(Of P2())
                Dim loops = {reg.Outer}.Concat(reg.Holes).ToList()
                If inZone Then
                    Dim poly = BentModelBuilder.Dedupe(LoopPoints(reg.Outer, True).Select(Function(p) New Double() {p.X, p.Y}).ToList(), 0.000001)
                    If poly.Count < 3 Then Continue For
                    Dim raw = BentModelBuilder.EarClip(poly)
                    tris = New List(Of P2())
                    For i = 0 To raw.Count - 1 Step 6
                        tris.Add({New P2(raw(i), raw(i + 1)), New P2(raw(i + 2), raw(i + 3)), New P2(raw(i + 4), raw(i + 5))})
                    Next
                    Dim b = bends(bendIndex)
                    Dim n = Math.Max(2, CInt(Math.Ceiling(b.Beta / (MeshStepDegrees * Math.PI / 180))))
                    For j = 1 To n - 1
                        Dim split As New List(Of P2())
                        For Each tri In tris
                            SplitTriangle(tri, b, -b.W / 2 + b.W * j / n, split)
                        Next
                        tris = split
                    Next
                Else
                    tris = SlabTriangles(loops.Select(Function(l) LoopPoints(l, False)).ToList())
                End If
                For Each layer In {1, -1}
                    Dim side = layer
                    Dim patch As New FoldedSheet.Patch With {.WallIndex = wallIndex, .BendIndex = bendIndex, .Top = side > 0}
                    Dim known As New Dictionary(Of (Long, Long), Integer)
                    For Each tri In tris
                        For Each p In tri
                            Dim key = (CLng(Math.Round(p.X * 100000)), CLng(Math.Round(p.Y * 100000)))
                            Dim index As Integer
                            If Not known.TryGetValue(key, index) Then
                                index = patch.Points.Count
                                known(key) = index
                                patch.Points.Add(Triple(place(p, side)))
                                patch.Normals.Add(Triple((place(p, side) - place(p, -side)).Unit()))
                            End If
                            patch.Triangles.Add(index)
                        Next
                    Next
                    result.Patches.Add(patch)
                Next
                Dim turn = AreaOf(reg.Outer.Select(Function(k) items(k).Part)) > 0
                For loopIndex = 0 To loops.Count - 1
                    For at = 0 To loops(loopIndex).Count - 1
                        Dim k = loops(loopIndex)(at)
                        Dim item = items(k), part = item.Part
                        Dim pts As New List(Of P2)
                        If inZone AndAlso item.Kind = 0 Then
                            pts.AddRange(Samples(k))
                        ElseIf part.IsArc Then
                            Dim n = Math.Max(2, CInt(Math.Ceiling(Math.Abs(part.T1 - part.T0) / (6 * Math.PI / 180))))
                            pts.AddRange(Enumerable.Range(0, n + 1).Select(Function(j) part.PointAt(j / n)))
                        Else
                            pts.Add(part.StartPoint())
                            pts.Add(part.EndPoint())
                        End If
                        If item.Kind = 2 Then
                            If Not inZone Then
                                For Each layer In {1, -1}
                                    Dim side = layer
                                    result.Lines.Add((pts.Select(Function(p) Triple(place(p, side))).ToArray(), True))
                                Next
                            End If
                            Continue For
                        End If
                        For Each layer In {1, -1}
                            Dim side = layer
                            result.Lines.Add((pts.Select(Function(p) Triple(place(p, side))).ToArray(), False))
                        Next
                        ' Nurgas püstine servajoon; sujuval üleminekul (ümardus) ja painde küljel mitte.
                        If Not inZone Then
                            Dim before = items(loops(loopIndex)((at + loops(loopIndex).Count - 1) Mod loops(loopIndex).Count))
                            Dim q = before.Part.PointAt(0.999), r = part.PointAt(0.001), s = part.StartPoint()
                            Dim smooth = before.Kind <> 2 AndAlso ((s.X - q.X) * (r.X - s.X) + (s.Y - q.Y) * (r.Y - s.Y)) / Math.Max(0.000000000001, Dist(q, s) * Dist(s, r)) > 0.99
                            If Not smooth Then result.Lines.Add(({Triple(place(s, 1)), Triple(place(s, -1))}, False))
                        End If
                        Dim rim As New FoldedSheet.Patch With {.WallIndex = wallIndex, .BendIndex = bendIndex, .Rim = True, .LoopIndex = loopIndex}
                        If Not inZone AndAlso Not part.IsArc Then
                            Dim a = part.StartPoint(), b = part.EndPoint()
                            If loopIndex = 0 AndAlso Not turn Then
                                Dim keep = a
                                a = b
                                b = keep
                            End If
                            rim.Side = New FoldedSheet.Edge With {.WallIndex = wallIndex, .AX = a.X, .AY = a.Y, .BX = b.X, .BY = b.Y}
                        End If
                        For j = 0 To pts.Count - 2
                            Dim pt = place(pts(j), 1), pb = place(pts(j), -1), qt = place(pts(j + 1), 1), qb = place(pts(j + 1), -1)
                            Dim n = (qt - pt).Cross(pb - pt)
                            If n.Length() < 0.000000000001 Then Continue For
                            Dim normal = Triple(n.Unit()), first = rim.Points.Count
                            For Each corner In {pt, pb, qb, qt}
                                rim.Points.Add(Triple(corner))
                                rim.Normals.Add(normal)
                            Next
                            rim.Triangles.AddRange({first, first + 1, first + 2, first, first + 2, first + 3})
                        Next
                        result.Patches.Add(rim)
                    Next
                Next
            Next
        End Sub
    End Class
End Namespace
