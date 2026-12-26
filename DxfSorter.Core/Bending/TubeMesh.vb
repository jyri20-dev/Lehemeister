Namespace Bending

    Public Enum TubeFace
        Outside
        Inside
        StartEnd
        FinishEnd
        Hole
    End Enum

    ''' <summary>Üks pinnatükk ekraanil: toru külg, ots või ava sein. Kolmnurgad ja normaalid toru enda teljestikus.</summary>
    Public NotInheritable Class TubePatch
        Public Sub New(face As TubeFace, index As Integer)
            Me.Face = face
            Me.Index = index
        End Sub
        Public ReadOnly Property Face As TubeFace
        ''' <summary>Pinna osa number (TubeSection) või ava number.</summary>
        Public ReadOnly Property Index As Integer
        Public ReadOnly Property Points As New List(Of Double())
        Public ReadOnly Property Normals As New List(Of Double())
        Public ReadOnly Property Triangles As New List(Of Integer)

        Friend Sub Quad(a As Double(), b As Double(), c As Double(), d As Double(), na As Double(), nb As Double())
            Dim first = Points.Count
            Points.AddRange({a, b, c, d})
            Normals.AddRange({na, nb, nb, na})
            Triangles.AddRange({first, first + 1, first + 2, first, first + 2, first + 3})
        End Sub
    End Class

    ''' <summary>
    ''' Toru pilt (1.43.0): kolmnurgad ja servajooned otse kirjeldusest, ilma tahkiseta – eelvaade käib hiirega kaasas. Pind jagatakse
    ''' veergudeks (nurga järgi); veerus on materjal otsast avani, avast avani ja avast otsani. Täpne kuju on TubeSolid-is.
    ''' </summary>
    Public NotInheritable Class TubeMesh
        Public ReadOnly Property Patches As New List(Of TubePatch)
        ''' <summary>Nähtavad servad (otsad ja avad).</summary>
        Public ReadOnly Property Lines As New List(Of List(Of Double()))
        ''' <summary>Avade servad välispinnal ja puurimise suund väljapoole: selle järgi leitakse hiire all olev ava.</summary>
        Public ReadOnly Property Rims As New List(Of (Hole As Integer, Points As List(Of Double()), Outward As Double()))

        Public Sub New(part As TubePart)
            Dim section As New TubeSection(part)
            Dim skins = {section.Outer, section.Inner}
            Dim count = section.Outer.Count
            Dim drills = section.Part.Holes.SelectMany(Function(hole, number) If(hole.Through, {False, True}, {False}).Select(Function(back) (Hole:=hole, Number:=number, Frame:=TubeSection.DrillFrame(hole, back)))).ToList()
            Dim samples = drills.Select(Function(drill) SideSamples(drill.Hole)).ToList()
            Dim curved = part.StartCut.Kind = TubeEndKind.Saddle OrElse part.EndCut.Kind = TubeEndKind.Saddle
            ' Veergude piirid on välis- ja sisepinnal samad: siis lähevad otsad ja küljed täpselt kokku.
            Dim columns(count - 1) As List(Of Double)
            For k = 0 To count - 1
                Dim piece = section.Outer(k)
                Dim steps = If(piece.IsArc, CInt(Math.Ceiling((piece.Last - piece.First) / (Math.PI / 36) * If(part.Shape = TubeShape.Box AndAlso Not curved, 0.5, 1))), If(curved, 24, 1))
                ' Sadula serval läheb lõige järsuks: tasane külg jagatakse äärtes tihedamalt.
                columns(k) = Enumerable.Range(0, steps + 1).Select(Function(n) If(piece.IsArc, n / steps, (1 - Math.Cos(Math.PI * n / steps)) / 2)).ToList()
            Next
            For d = 0 To drills.Count - 1
                For Each skin In skins
                    For Each w In samples(d)
                        Dim at = 0, f = 0.0
                        If TubeSection.Locate(skin, drills(d).Frame, drills(d).Frame.Offset + w, at, f) Then columns(at).Add(f)
                    Next
                Next
            Next
            For k = 0 To count - 1
                Dim sorted = columns(k).OrderBy(Function(f) f).ToList()
                columns(k) = sorted.Where(Function(f, n) n = 0 OrElse f - sorted(n - 1) > 0.0000000001).ToList()
            Next

            For layer = 0 To 1
                Dim sign = If(layer = 0, 1, -1)
                For k = 0 To count - 1
                    Dim piece = skins(layer)(k), patch As New TubePatch(If(layer = 0, TubeFace.Outside, TubeFace.Inside), k)
                    For c = 0 To columns(k).Count - 2
                        Dim f0 = columns(k)(c), f1 = columns(k)(c + 1)
                        Dim p0 = piece.At(f0), p1 = piece.At(f1), middle = piece.At((f0 + f1) / 2), n0 = piece.NormalAt(f0), n1 = piece.NormalAt(f1)
                        Dim low As New List(Of Double) From {section.Start(p0.Y, p0.Z)}, high As New List(Of Double) From {section.Start(p1.Y, p1.Z)}
                        For Each drill In drills.OrderBy(Function(item) item.Hole.X)
                            Dim frame = drill.Frame, half = TubeSection.HalfWidth(drill.Hole)
                            If middle.Y * frame.NY + middle.Z * frame.NZ <= 0 OrElse Math.Abs(middle.Y * frame.WY + middle.Z * frame.WZ - frame.Offset) >= half Then Continue For
                            Dim reach = Function(p As (Y As Double, Z As Double)) TubeSection.HalfLength(drill.Hole, Math.Min(half, Math.Abs(p.Y * frame.WY + p.Z * frame.WZ - frame.Offset)))
                            low.Add(drill.Hole.X - reach(p0)) : low.Add(drill.Hole.X + reach(p0))
                            high.Add(drill.Hole.X - reach(p1)) : high.Add(drill.Hole.X + reach(p1))
                        Next
                        low.Add(section.Finish(p0.Y, p0.Z)) : high.Add(section.Finish(p1.Y, p1.Z))
                        Dim na = {0.0, sign * n0.Y, sign * n0.Z}, nb = {0.0, sign * n1.Y, sign * n1.Z}
                        For n = 0 To low.Count - 2 Step 2
                            patch.Quad({low(n), p0.Y, p0.Z}, {high(n), p1.Y, p1.Z}, {high(n + 1), p1.Y, p1.Z}, {low(n + 1), p0.Y, p0.Z}, na, nb)
                        Next
                    Next
                    Patches.Add(patch)
                Next
            Next

            For side = 0 To 1
                Dim level As Func(Of Double, Double, Double) = If(side = 0, New Func(Of Double, Double, Double)(AddressOf section.Start), New Func(Of Double, Double, Double)(AddressOf section.Finish))
                Dim patch As New TubePatch(If(side = 0, TubeFace.StartEnd, TubeFace.FinishEnd), side)
                Dim rims = {New List(Of Double()), New List(Of Double())}
                For k = 0 To count - 1
                    For c = 0 To columns(k).Count - 1
                        For layer = 0 To 1
                            Dim p = skins(layer)(k).At(columns(k)(c))
                            rims(layer).Add({level(p.Y, p.Z), p.Y, p.Z})
                        Next
                        If c = 0 Then Continue For
                        Dim n = rims(0).Count - 1
                        Dim normal = Facing(rims(0)(n - 1), rims(0)(n), rims(1)(n), If(side = 0, -1, 1))
                        patch.Quad(rims(0)(n - 1), rims(0)(n), rims(1)(n), rims(1)(n - 1), normal, normal)
                    Next
                Next
                Patches.Add(patch)
                Lines.AddRange(rims)
            Next

            For number = 0 To section.Part.Holes.Count - 1
                Dim patch As New TubePatch(TubeFace.Hole, number)
                For d = 0 To drills.Count - 1
                    If drills(d).Number <> number Then Continue For
                    Dim frame = drills(d).Frame, hole = drills(d).Hole
                    ' Kontuur: alumine pool w kasvades, ülemine tagasi.
                    Dim round = samples(d).Select(Function(w) (X:=hole.X - TubeSection.HalfLength(hole, w), W:=w)).
                        Concat(Enumerable.Reverse(samples(d)).Select(Function(w) (X:=hole.X + TubeSection.HalfLength(hole, w), W:=w))).ToList()
                    Dim rims = skins.Select(Function(skin) round.Select(Function(q)
                                                                              Dim at = 0, f = 0.0
                                                                              TubeSection.Locate(skin, frame, frame.Offset + q.W, at, f)
                                                                              Dim p = skin(at).At(f)
                                                                              Return New Double() {q.X, p.Y, p.Z}
                                                                          End Function).ToList()).ToArray()
                    For n = 0 To round.Count - 1
                        Dim after = (n + 1) Mod round.Count
                        Dim dx = round(after).X - round(n).X, dw = round(after).W - round(n).W, size = Math.Sqrt(dx * dx + dw * dw)
                        If size < 0.0000001 Then Continue For
                        ' Normaal ava keskele (materjalist välja).
                        Dim normal = {dw / size, -dx / size * frame.WY, -dx / size * frame.WZ}
                        patch.Quad(rims(0)(n), rims(0)(after), rims(1)(after), rims(1)(n), normal, normal)
                    Next
                    For Each rim In rims
                        rim.Add(rim(0))
                        Lines.Add(rim)
                    Next
                    Me.Rims.Add((number, rims(0), {0.0, frame.NY, frame.NZ}))
                Next
                Patches.Add(patch)
            Next
        End Sub

        Private Shared Function Facing(a As Double(), b As Double(), c As Double(), towards As Double) As Double()
            Dim u = {b(0) - a(0), b(1) - a(1), b(2) - a(2)}, v = {c(0) - a(0), c(1) - a(1), c(2) - a(2)}
            Dim n = {u(1) * v(2) - u(2) * v(1), u(2) * v(0) - u(0) * v(2), u(0) * v(1) - u(1) * v(0)}
            Dim size = Math.Sqrt(n(0) * n(0) + n(1) * n(1) + n(2) * n(2))
            If size < 0.000000000001 Then Return {towards, 0.0, 0.0}
            If n(0) * towards < 0 Then size = -size
            Return {n(0) / size, n(1) / size, n(2) / size}
        End Function

        ''' <summary>Ava kontuuri kohad risti toruga (−poollaius … +poollaius), ümara osa juures tihedamalt.</summary>
        Friend Shared Function SideSamples(hole As TubeHole) As List(Of Double)
            Dim half = TubeSection.HalfWidth(hole)
            Dim result As New List(Of Double)
            If hole.Kind = TubeHoleKind.Square Then
                result.AddRange(Enumerable.Range(0, 13).Select(Function(k) half * (k / 6 - 1)))
            ElseIf hole.Kind = TubeHoleKind.Slot AndAlso hole.Length < hole.Width Then
                Dim r = hole.Length / 2, flat = half - r
                result.AddRange(Enumerable.Range(0, 13).Select(Function(k) -flat - r * Math.Cos(k * Math.PI / 24)))
                result.AddRange(Enumerable.Range(1, 11).Select(Function(k) flat * (k / 6 - 1)))
                result.AddRange(Enumerable.Range(0, 13).Select(Function(k) flat + r * Math.Sin(k * Math.PI / 24)))
            Else
                result.AddRange(Enumerable.Range(0, 25).Select(Function(k) -half * Math.Cos(k * Math.PI / 24)))
            End If
            Return result
        End Function
    End Class
End Namespace
