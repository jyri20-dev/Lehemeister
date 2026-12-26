Imports System.Globalization
Imports System.IO
Imports System.Text

Namespace Bending

    ''' <summary>
    ''' Toru täpse tahkisena STEP-faili (1.43.0, AP203, MANIFOLD_SOLID_BREP). Pinnad on tasapinnad ja silindrid, servad sirged, ringikaared
    ''' või kuupsplainid (silindri ja kaldtasapinna või kahe silindri lõikejoon, viga alla 0,0005 mm). Iga serv tehakse üks kord ja seda
    ''' kasutavad täpselt kaks pinda vastassuunas: kontroll lõpus ei lase avatud kestaga faili kirjutada.
    ''' </summary>
    Public NotInheritable Class TubeSolid
        Private Const SplineError As Double = 0.0003

        Private NotInheritable Class EdgeInfo
            Public V0 As Integer, V1 As Integer
            ' 0 = sirge, 1 = ringikaar, 2 = splain (Bézier' tükid: 3n + 1 kontrollpunkti).
            Public Kind As Integer
            Public Centre As Vec3, Axis As Vec3, Reference As Vec3, Radius As Double
            Public Control As List(Of Vec3)
        End Class

        Private NotInheritable Class FaceInfo
            Public IsCylinder As Boolean
            Public Origin As Vec3, Axis As Vec3, Reference As Vec3, Radius As Double
            Public SameSense As Boolean = True
            Public ReadOnly Loops As New List(Of List(Of (Edge As Integer, Forward As Boolean)))
        End Class

        ' Ava kontuuri tükk: 0 alumine (x väiksem), 1 ülemine, 2 külg w0, 3 külg w1. Alumine ja ülemine käivad w kasvu, küljed x kasvu suunas.
        Private NotInheritable Class Piece
            Public Role As Integer
            Public IsArc As Boolean
            Public CentreX As Double, CentreW As Double, Radius As Double
            Public T0 As Double, T1 As Double
            Public X0 As Double, W0 As Double, X1 As Double, W1 As Double

            Public Function At(t As Double) As (X As Double, W As Double)
                If Not IsArc Then Return (X0 + (X1 - X0) * t, W0 + (W1 - W0) * t)
                Dim angle = T0 + (T1 - T0) * t
                Return (CentreX + If(Role = 0, -1, 1) * Radius * Math.Cos(angle), CentreW + Radius * Math.Sin(angle))
            End Function

            Public Function TimeOf(w As Double) As Double
                If Not IsArc Then Return (w - W0) / (W1 - W0)
                Return (Math.Asin(Math.Clamp((w - CentreW) / Radius, -1, 1)) - T0) / (T1 - T0)
            End Function
        End Class

        Private ReadOnly section As TubeSection
        Private ReadOnly vertices As New List(Of Vec3)
        Private ReadOnly vertexIds As New Dictionary(Of (Long, Long, Long), Integer)
        Private ReadOnly edges As New List(Of EdgeInfo)
        Private ReadOnly faces As New List(Of FaceInfo)

        Private ReadOnly placed As TubeItem

        Private Sub New(item As TubeItem)
            placed = item
            section = New TubeSection(item.Part)
        End Sub

        ''' <summary>Kirjutab toru STEP-faili. Teostamatu toru korral InvalidDataException põhjusega.</summary>
        Public Shared Sub Write(part As TubePart, fileName As String, Optional name As String = "")
            WriteAll({New TubeItem(part)}, fileName, name)
        End Sub

        ''' <summary>Mitu toru ühte faili, igaüks oma kohal. Faili päisesse jääb toru kirjeldus: Lehemeister avab selle uuesti muudetavana.</summary>
        Public Shared Sub WriteAll(items As IEnumerable(Of TubeItem), fileName As String, Optional name As String = "")
            Dim builders As New List(Of TubeSolid)
            For Each item In items
                Dim trouble = item.Part.Problem()
                If trouble <> "" Then Throw New InvalidDataException(trouble)
                Dim builder As New TubeSolid(item)
                builder.Build()
                builder.CheckClosed()
                builders.Add(builder)
            Next
            If builders.Count = 0 Then Throw New InvalidDataException("Mudelis ei ole toru.")
            WriteFile(builders, fileName, If(String.IsNullOrWhiteSpace(name), builders(0).placed.Part.Name, name))
        End Sub

        Private Const HeaderMark As String = "LEHEMEISTER-TORU"

        ''' <summary>Lehemeistri kirjutatud STEP-failist torud tagasi. Nothing: fail ei ole siit või selle kuju on hiljem muudetud (kontrollsumma ei klapi).</summary>
        Public Shared Function Read(fileName As String) As List(Of TubeItem)
            Using probe As New StreamReader(fileName, Encoding.UTF8)
                Dim head(4095) As Char
                If Not New String(head, 0, probe.ReadBlock(head, 0, head.Length)).Contains(HeaderMark) Then Return Nothing
            End Using
            Dim text = File.ReadAllText(fileName, Encoding.UTF8).Replace(vbCrLf, vbLf)
            Dim first = text.IndexOf("FILE_DESCRIPTION((", StringComparison.Ordinal), last = If(first < 0, -1, text.IndexOf("),'2;1');", first, StringComparison.Ordinal)), body = text.IndexOf(vbLf & "DATA;" & vbLf, StringComparison.Ordinal)
            If last < 0 OrElse body < last Then Return Nothing
            Dim words = text.Substring(first + 18, last - first - 18).Split(","c).Select(Function(word) word.Trim().Trim("'"c)).ToList()
            Dim at = words.IndexOf(HeaderMark)
            If at < 0 OrElse at + 2 >= words.Count OrElse words(at + 1) <> Checksum(text.Substring(body + 7)) Then Return Nothing
            Dim result = String.Concat(words.Skip(at + 2)).Split("/"c).Select(AddressOf TubeItem.FromText).ToList()
            Return If(result.Any(Function(item) item Is Nothing), Nothing, result)
        End Function

        Private Shared Function Checksum(text As String) As String
            Using maker = Security.Cryptography.SHA256.Create()
                Return Convert.ToHexString(maker.ComputeHash(Encoding.UTF8.GetBytes(text))).Substring(0, 24)
            End Using
        End Function

        ' ---- tipud ja servad ----

        Private Function VertexOf(p As Vec3) As Integer
            ' Sama tipp võib tulla kahest arvutusest: naaberruudud vaadatakse ka üle.
            Dim kx = CLng(Math.Round(p.X * 100000)), ky = CLng(Math.Round(p.Y * 100000)), kz = CLng(Math.Round(p.Z * 100000))
            For dx = -1 To 1
                For dy = -1 To 1
                    For dz = -1 To 1
                        Dim found As Integer
                        If vertexIds.TryGetValue((kx + dx, ky + dy, kz + dz), found) Then Return found
                    Next
                Next
            Next
            vertices.Add(p)
            vertexIds((kx, ky, kz)) = vertices.Count - 1
            Return vertices.Count - 1
        End Function

        Private Shared Function Minus(a As Vec3, b As Vec3) As Vec3
            Return New Vec3(a.X - b.X, a.Y - b.Y, a.Z - b.Z)
        End Function
        Private Shared Function Plus(a As Vec3, b As Vec3, Optional factor As Double = 1) As Vec3
            Return New Vec3(a.X + b.X * factor, a.Y + b.Y * factor, a.Z + b.Z * factor)
        End Function
        Private Shared Function Dot(a As Vec3, b As Vec3) As Double
            Return a.X * b.X + a.Y * b.Y + a.Z * b.Z
        End Function
        Private Shared Function Cross(a As Vec3, b As Vec3) As Vec3
            Return New Vec3(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X)
        End Function
        Private Shared Function Size(a As Vec3) As Double
            Return Math.Sqrt(Dot(a, a))
        End Function
        Private Shared Function Unit(a As Vec3) As Vec3
            Dim length = Size(a)
            Return New Vec3(a.X / length, a.Y / length, a.Z / length)
        End Function

        Private Function Straight(a As Vec3, b As Vec3) As Integer
            edges.Add(New EdgeInfo With {.V0 = VertexOf(a), .V1 = VertexOf(b)})
            Return edges.Count - 1
        End Function

        ''' <summary>Serv kõvera P(t) järgi, t = 0…1: sirge, teadaoleva keskpunktiga ringikaar või splain.</summary>
        Private Function Along(curve As Func(Of Double, Vec3), Optional centre As Vec3? = Nothing) As Integer
            Dim a = curve(0), b = curve(1), m = curve(0.5)
            If centre.HasValue Then
                Dim axis = Cross(Minus(a, centre.Value), Minus(m, centre.Value))
                edges.Add(New EdgeInfo With {.V0 = VertexOf(a), .V1 = VertexOf(b), .Kind = 1, .Centre = centre.Value, .Axis = Unit(axis), .Reference = Unit(Minus(a, centre.Value)), .Radius = Size(Minus(a, centre.Value))})
                Return edges.Count - 1
            End If
            Dim span = Size(Minus(b, a))
            If span > 0.000001 AndAlso {0.13, 0.37, 0.5, 0.71, 0.9}.All(Function(t) Size(Cross(Minus(curve(t), a), Minus(b, a))) / span < 0.0000005) Then Return Straight(a, b)
            Dim control As New List(Of Vec3) From {a}
            AddSpline(curve, 0, 1, 0, control)
            edges.Add(New EdgeInfo With {.V0 = VertexOf(a), .V1 = VertexOf(b), .Kind = 2, .Control = control})
            Return edges.Count - 1
        End Function

        ' Hermite'i tükk [low, high]; kui keskkoht erineb liiga palju, jagatakse pooleks.
        Private Shared Sub AddSpline(curve As Func(Of Double, Vec3), low As Double, high As Double, depth As Integer, control As List(Of Vec3))
            Dim a = curve(low), b = curve(high), width = high - low
            Dim slope = Function(t As Double) As Vec3
                            Dim h = 0.00001
                            Dim from = Math.Max(low, t - h), till = Math.Min(high, t + h)
                            If t - h < low Then
                                ' Ühepoolne teise järgu valem: naabertükk võib olla teise kujuga (murdekoht).
                                Return Slope3(curve(low), curve(low + h), curve(low + 2 * h), h)
                            ElseIf t + h > high Then
                                Dim back = Slope3(curve(high), curve(high - h), curve(high - 2 * h), h)
                                Return New Vec3(-back.X, -back.Y, -back.Z)
                            End If
                            Dim d = Minus(curve(till), curve(from))
                            Return New Vec3(d.X / (till - from), d.Y / (till - from), d.Z / (till - from))
                        End Function
            Dim c1 = Plus(a, slope(low), width / 3), c2 = Plus(b, slope(high), -width / 3)
            Dim worst = 0.0
            For Each s In {0.25, 0.5, 0.75}
                Dim u = 1 - s
                Dim p As New Vec3(u * u * u * a.X + 3 * u * u * s * c1.X + 3 * u * s * s * c2.X + s * s * s * b.X, u * u * u * a.Y + 3 * u * u * s * c1.Y + 3 * u * s * s * c2.Y + s * s * s * b.Y,
                                  u * u * u * a.Z + 3 * u * u * s * c1.Z + 3 * u * s * s * c2.Z + s * s * s * b.Z)
                worst = Math.Max(worst, Size(Minus(p, curve(low + width * s))))
            Next
            If (worst > SplineError OrElse depth < 2) AndAlso depth < 14 Then
                AddSpline(curve, low, (low + high) / 2, depth + 1, control)
                AddSpline(curve, (low + high) / 2, high, depth + 1, control)
                Return
            End If
            control.Add(c1) : control.Add(c2) : control.Add(b)
        End Sub

        Private Shared Function Slope3(a As Vec3, b As Vec3, c As Vec3, h As Double) As Vec3
            Return New Vec3((-3 * a.X + 4 * b.X - c.X) / (2 * h), (-3 * a.Y + 4 * b.Y - c.Y) / (2 * h), (-3 * a.Z + 4 * b.Z - c.Z) / (2 * h))
        End Function

        ' ---- pinnad ----

        Private Sub Build()
            Dim part = section.Part
            Dim skins = {section.Outer, section.Inner}
            Dim startEdges(1) As List(Of Integer), finishEdges(1) As List(Of Integer)
            ' Iga pinna osa suunatud servad (pealtvaates vastupäeva, välisnormaali poolt vaadates).
            Dim used(1) As List(Of List(Of (Edge As Integer, Forward As Boolean)))
            ' Ava seina iga tüki servad mõlemal pinnal: (ava, pool, tükk) → servad.
            Dim holeSides = part.Holes.SelectMany(Function(hole) If(hole.Through, {False, True}, {False}).Select(Function(back) (Hole:=hole, Frame:=TubeSection.DrillFrame(hole, back)))).ToList()
            Dim pieces = holeSides.Select(Function(item) PiecesOf(item.Hole, item.Frame.Offset)).ToList()
            Dim holeEdges(1)() As List(Of List(Of Integer))

            For layer = 0 To 1
                Dim skin = skins(layer)
                Dim count = skin.Count
                used(layer) = Enumerable.Range(0, count).Select(Function(k) New List(Of (Edge As Integer, Forward As Boolean))).ToList()
                startEdges(layer) = New List(Of Integer) : finishEdges(layer) = New List(Of Integer)
                For k = 0 To count - 1
                    Dim stretch = skin(k)
                    startEdges(layer).Add(EndEdge(stretch, part.StartCut, AddressOf section.Start))
                    finishEdges(layer).Add(EndEdge(stretch, part.EndCut, AddressOf section.Finish))
                    used(layer)(k).Add((startEdges(layer)(k), True))
                    used(layer)(k).Add((finishEdges(layer)(k), False))
                Next
                ' Avad.
                Dim current = layer
                holeEdges(layer) = New List(Of List(Of Integer))(holeSides.Count - 1) {}
                ' Osade piiril (k = osa algus) olevad avaga kaetud vahemikud.
                Dim gaps = Enumerable.Range(0, count).Select(Function(k) New List(Of (Low As Double, High As Double))).ToList()
                For h = 0 To holeSides.Count - 1
                    Dim frame = holeSides(h).Frame, hole = holeSides(h).Hole
                    Dim half = TubeSection.HalfWidth(hole)
                    Dim crossing As New List(Of Double)
                    For k = 0 To count - 1
                        Dim p = skin(k).At(0), before = skin((k + count - 1) Mod count).NormalAt(1), after = skin(k).NormalAt(0)
                        If before.Y * frame.NY + before.Z * frame.NZ < 0.000001 AndAlso after.Y * frame.NY + after.Z * frame.NZ < 0.000001 Then Continue For
                        Dim w = p.Y * frame.WY + p.Z * frame.WZ
                        If Math.Abs(w - frame.Offset) >= half - 0.000001 Then Continue For
                        crossing.Add(w)
                        Dim reach = TubeSection.HalfLength(hole, w - frame.Offset)
                        gaps(k).Add((hole.X - reach, hole.X + reach))
                    Next
                    crossing.Sort()
                    Dim perPiece As New List(Of List(Of Integer))
                    For Each piece In pieces(h)
                        Dim ids As New List(Of Integer)
                        Dim item = piece
                        Dim place = Function(t As Double) As Vec3
                                        Dim q = item.At(t), at = 0, f = 0.0
                                        TubeSection.Locate(skin, frame, q.W, at, f)
                                        Dim p = skin(at).At(f)
                                        Return New Vec3(q.X, p.Y, p.Z)
                                    End Function
                        Dim cuts As New List(Of Double) From {0}
                        If piece.Role < 2 Then cuts.AddRange(crossing.Where(Function(w) w > item.At(0).W + 0.000001 AndAlso w < item.At(1).W - 0.000001).Select(Function(w) item.TimeOf(w)))
                        cuts.Add(1)
                        For c = 0 To cuts.Count - 2
                            Dim low = cuts(c), high = cuts(c + 1)
                            Dim middle = piece.At((low + high) / 2), index = 0, spot = 0.0
                            TubeSection.Locate(skin, frame, middle.W, index, spot)
                            Dim stretch = skin(index)
                            Dim centre As Vec3? = Nothing
                            If piece.IsArc Then
                                Dim normal = stretch.NormalAt(0)
                                If Not stretch.IsArc AndAlso normal.Y * frame.NY + normal.Z * frame.NZ > 1 - 0.000000000001 Then
                                    Dim level = stretch.AY * frame.NY + stretch.AZ * frame.NZ
                                    centre = New Vec3(piece.CentreX, frame.NY * level + frame.WY * piece.CentreW, frame.NZ * level + frame.WZ * piece.CentreW)
                                End If
                            ElseIf piece.Role < 2 AndAlso stretch.IsArc Then
                                centre = New Vec3(piece.X0, stretch.CY, stretch.CZ)
                            End If
                            Dim edge = Along(Function(t) place(low + (high - low) * t), centre)
                            ids.Add(edge)
                            used(current)(index).Add((edge, piece.Role = 1 OrElse piece.Role = 2))
                        Next
                        perPiece.Add(ids)
                    Next
                    holeEdges(layer)(h) = perPiece
                Next
                ' Osade piirjooned piki toru.
                For k = 0 To count - 1
                    Dim p = skin(k).At(0)
                    Dim x = section.Start(p.Y, p.Z), finish = section.Finish(p.Y, p.Z)
                    For Each gap In gaps(k).OrderBy(Function(item) item.Low).Concat({(finish, finish)})
                        Dim edge = Straight(New Vec3(x, p.Y, p.Z), New Vec3(gap.Item1, p.Y, p.Z))
                        used(layer)(k).Add((edge, False))
                        used(layer)((k + count - 1) Mod count).Add((edge, True))
                        x = gap.Item2
                    Next
                Next
                For k = 0 To count - 1
                    AddSkinFace(skin(k), used(layer)(k), layer = 1)
                Next
            Next

            For h = 0 To holeSides.Count - 1
                AddWalls(holeSides(h).Hole, holeSides(h).Frame, pieces(h), holeEdges(0)(h), holeEdges(1)(h))
            Next
            AddEnd(part.StartCut, False, startEdges)
            AddEnd(part.EndCut, True, finishEdges)
        End Sub

        Private Shared Function PiecesOf(hole As TubeHole, offset As Double) As List(Of Piece)
            Dim result As New List(Of Piece)
            Dim half = TubeSection.HalfWidth(hole), quarter = Math.PI / 2
            For role = 0 To 1
                Dim sign = If(role = 0, -1, 1)
                If hole.Kind = TubeHoleKind.Round OrElse hole.Kind = TubeHoleKind.Slot AndAlso hole.Length >= hole.Width Then
                    result.Add(New Piece With {.Role = role, .IsArc = True, .CentreX = hole.X + sign * (hole.Length / 2 - half), .CentreW = offset, .Radius = half, .T0 = -quarter, .T1 = quarter})
                ElseIf hole.Kind = TubeHoleKind.Square Then
                    result.Add(New Piece With {.Role = role, .X0 = hole.X + sign * hole.Length / 2, .W0 = offset - half, .X1 = hole.X + sign * hole.Length / 2, .W1 = offset + half})
                Else
                    Dim r = hole.Length / 2, flat = half - r
                    result.Add(New Piece With {.Role = role, .IsArc = True, .CentreX = hole.X, .CentreW = offset - flat, .Radius = r, .T0 = -quarter, .T1 = 0})
                    result.Add(New Piece With {.Role = role, .X0 = hole.X + sign * r, .W0 = offset - flat, .X1 = hole.X + sign * r, .W1 = offset + flat})
                    result.Add(New Piece With {.Role = role, .IsArc = True, .CentreX = hole.X, .CentreW = offset + flat, .Radius = r, .T0 = 0, .T1 = quarter})
                End If
            Next
            Dim side = TubeSection.HalfLength(hole, half)
            If side > 0.000001 Then
                result.Add(New Piece With {.Role = 2, .X0 = hole.X - side, .W0 = offset - half, .X1 = hole.X + side, .W1 = offset - half})
                result.Add(New Piece With {.Role = 3, .X0 = hole.X - side, .W0 = offset + half, .X1 = hole.X + side, .W1 = offset + half})
            End If
            Return result
        End Function

        Private Function EndEdge(stretch As TubeSection.Stretch, side As TubeEnd, level As Func(Of Double, Double, Double)) As Integer
            Dim place = Function(f As Double) As Vec3
                            Dim p = stretch.At(f)
                            Return New Vec3(level(p.Y, p.Z), p.Y, p.Z)
                        End Function
            If stretch.IsArc AndAlso (side.Kind = TubeEndKind.Straight OrElse side.Kind = TubeEndKind.Miter AndAlso side.Angle = 0) Then Return Along(place, New Vec3(place(0).X, stretch.CY, stretch.CZ))
            Return Along(place)
        End Function

        ''' <summary>Servad ringideks: igast tipust läheb pinnal välja täpselt üks serv.</summary>
        Private Function Chain(parts As List(Of (Edge As Integer, Forward As Boolean))) As List(Of List(Of (Edge As Integer, Forward As Boolean)))
            Dim nextFrom As New Dictionary(Of Integer, (Edge As Integer, Forward As Boolean))
            For Each item In parts
                Dim origin = If(item.Forward, edges(item.Edge).V0, edges(item.Edge).V1)
                If nextFrom.ContainsKey(origin) Then Throw New InvalidDataException("Toru pinna servad ristuvad: muuda ava kohta või mõõtu veidi.")
                nextFrom(origin) = item
            Next
            Dim result As New List(Of List(Of (Edge As Integer, Forward As Boolean)))
            While nextFrom.Count > 0
                Dim first = nextFrom.Keys.First(), at = first
                Dim ring As New List(Of (Edge As Integer, Forward As Boolean))
                Do
                    Dim item As (Edge As Integer, Forward As Boolean) = Nothing
                    If Not nextFrom.TryGetValue(at, item) Then Throw New InvalidDataException("Toru pinna serv jäi lahti: muuda ava kohta või mõõtu veidi.")
                    nextFrom.Remove(at)
                    ring.Add(item)
                    at = If(item.Forward, edges(item.Edge).V1, edges(item.Edge).V0)
                Loop While at <> first
                result.Add(ring)
            End While
            Return result
        End Function

        Private Shared Function Reversed(ring As List(Of (Edge As Integer, Forward As Boolean))) As List(Of (Edge As Integer, Forward As Boolean))
            Return Enumerable.Reverse(ring).Select(Function(item) (item.Edge, Not item.Forward)).ToList()
        End Function

        Private Sub AddSkinFace(stretch As TubeSection.Stretch, parts As List(Of (Edge As Integer, Forward As Boolean)), inside As Boolean)
            ' Välimine kontuur on see, mis ulatub kõige kaugemale piki toru.
            Dim rings = Chain(parts).OrderByDescending(Function(ring) ring.Max(Function(item) Math.Max(vertices(edges(item.Edge).V0).X, vertices(edges(item.Edge).V1).X))).ToList()
            Dim n = stretch.NormalAt(0.5)
            Dim face As New FaceInfo
            If stretch.IsArc Then
                face.IsCylinder = True
                face.Origin = New Vec3(0, stretch.CY, stretch.CZ) : face.Axis = New Vec3(1, 0, 0) : face.Reference = New Vec3(0, n.Y, n.Z) : face.Radius = stretch.Radius
                face.SameSense = Not inside
            Else
                Dim sign = If(inside, -1, 1)
                face.Origin = New Vec3(0, stretch.AY, stretch.AZ) : face.Axis = New Vec3(0, sign * n.Y, sign * n.Z) : face.Reference = New Vec3(1, 0, 0)
            End If
            face.Loops.AddRange(If(inside, rings.Select(Function(ring) Reversed(ring)), rings))
            faces.Add(face)
        End Sub

        Private Sub AddWalls(hole As TubeHole, frame As (NY As Double, NZ As Double, WY As Double, WZ As Double, Offset As Double), pieces As List(Of Piece), outer As List(Of List(Of Integer)), inner As List(Of List(Of Integer)))
            Dim across As New Dictionary(Of (Integer, Integer), Integer)
            Dim link = Function(a As Integer, b As Integer) As Integer
                           Dim found As Integer
                           If across.TryGetValue((a, b), found) Then Return found
                           edges.Add(New EdgeInfo With {.V0 = a, .V1 = b})
                           across((a, b)) = edges.Count - 1
                           Return edges.Count - 1
                       End Function
            For k = 0 To pieces.Count - 1
                Dim piece = pieces(k)
                Dim outA = edges(outer(k)(0)).V0, outB = edges(outer(k)(outer(k).Count - 1)).V1, inA = edges(inner(k)(0)).V0, inB = edges(inner(k)(inner(k).Count - 1)).V1
                Dim ring As New List(Of (Edge As Integer, Forward As Boolean))
                ring.AddRange(outer(k).Select(Function(edge) (edge, True)))
                ring.Add((link(outB, inB), True))
                ring.AddRange(Enumerable.Reverse(inner(k)).Select(Function(edge) (edge, False)))
                ring.Add((link(outA, inA), False))
                ' Välispind kasutab alumist tükki ja w1 külge tagurpidi, ülemist ja w0 külge edaspidi; sein vastupidi.
                If piece.Role = 1 OrElse piece.Role = 2 Then ring = Reversed(ring)
                Dim face As New FaceInfo
                If piece.IsArc Then
                    face.IsCylinder = True
                    face.Origin = New Vec3(piece.CentreX, frame.WY * piece.CentreW, frame.WZ * piece.CentreW) : face.Axis = New Vec3(0, frame.NY, frame.NZ) : face.Reference = New Vec3(1, 0, 0)
                    face.Radius = piece.Radius : face.SameSense = False
                Else
                    face.Origin = vertices(outA)
                    face.Axis = If(piece.Role = 0, New Vec3(1, 0, 0), If(piece.Role = 1, New Vec3(-1, 0, 0), If(piece.Role = 2, New Vec3(0, frame.WY, frame.WZ), New Vec3(0, -frame.WY, -frame.WZ))))
                    face.Reference = New Vec3(0, frame.NY, frame.NZ)
                End If
                face.Loops.Add(ring)
                faces.Add(face)
            Next
        End Sub

        Private Sub AddEnd(side As TubeEnd, atEnd As Boolean, parts As List(Of Integer)())
            Dim outer = parts(0).Select(Function(edge) (edge, True)).ToList(), inner = Reversed(parts(1).Select(Function(edge) (edge, True)).ToList())
            Dim face As New FaceInfo
            Dim turn = side.Turn * Math.PI / 180, sign = If(atEnd, 1, -1)
            If side.Kind = TubeEndKind.Saddle Then
                Dim lean = side.MateAngle * Math.PI / 180
                face.IsCylinder = True : face.SameSense = False : face.Radius = side.MateDiameter / 2
                face.Axis = New Vec3(sign * Math.Cos(lean), Math.Sin(lean) * Math.Cos(turn), Math.Sin(lean) * Math.Sin(turn))
                face.Origin = New Vec3(section.MateAxis(atEnd), -Math.Sin(turn) * side.MateOffset, Math.Cos(turn) * side.MateOffset)
                face.Reference = New Vec3(-sign, 0, 0)
            Else
                Dim slope = If(side.Kind = TubeEndKind.Miter, Math.Tan(side.Angle * Math.PI / 180), 0)
                face.Axis = Unit(New Vec3(sign, Math.Cos(turn) * slope, Math.Sin(turn) * slope))
                face.Origin = vertices(edges(parts(0)(0)).V0) : face.Reference = New Vec3(0, -Math.Sin(turn), Math.Cos(turn))
            End If
            face.Loops.Add(If(atEnd, outer, Reversed(outer)))
            face.Loops.Add(If(atEnd, inner, Reversed(inner)))
            faces.Add(face)
        End Sub

        Private Sub CheckClosed()
            Dim forward(edges.Count - 1) As Integer, back(edges.Count - 1) As Integer
            For Each item In faces.SelectMany(Function(face) face.Loops).SelectMany(Function(ring) ring)
                If item.Forward Then forward(item.Edge) += 1 Else back(item.Edge) += 1
            Next
            For k = 0 To edges.Count - 1
                If forward(k) <> 1 OrElse back(k) <> 1 Then Throw New InvalidDataException("Toru tahkis ei ole suletud (serv " & k.ToString(CultureInfo.InvariantCulture) & "). Muuda ava kohta või mõõtu veidi.")
            Next
        End Sub

        ' ---- STEP ----

        Private Function Emit(add As Func(Of String, String), point As Func(Of Vec3, String), direction As Func(Of Vec3, String), placement As Func(Of Vec3, Vec3, Vec3, String), name As String) As String
            Dim vertexRefs = vertices.Select(Function(p) add("VERTEX_POINT(''," & point(p) & ")")).ToList()
            Dim edgeRefs As New List(Of String)
            For Each edge In edges
                Dim curve As String
                Select Case edge.Kind
                    Case 1 : curve = add("CIRCLE(''," & placement(edge.Centre, edge.Axis, edge.Reference) & "," & Num(edge.Radius) & ")")
                    Case 2
                        Dim count = (edge.Control.Count - 1) \ 3
                        Dim controls = edge.Control.Select(Function(p) point(p)).ToList()
                        curve = add("B_SPLINE_CURVE_WITH_KNOTS('',3,(" & String.Join(",", controls) & "),.UNSPECIFIED.,.F.,.F.,(" & String.Join(",", Enumerable.Range(0, count + 1).Select(Function(k) If(k = 0 OrElse k = count, "4", "3"))) & "),(" &
                                    String.Join(",", Enumerable.Range(0, count + 1).Select(Function(k) Num(k))) & "),.UNSPECIFIED.)")
                    Case Else
                        Dim d = Minus(vertices(edge.V1), vertices(edge.V0))
                        curve = add("LINE(''," & point(vertices(edge.V0)) & "," & add("VECTOR(''," & direction(d) & "," & Num(Size(d)) & ")") & ")")
                End Select
                edgeRefs.Add(add("EDGE_CURVE(''," & vertexRefs(edge.V0) & "," & vertexRefs(edge.V1) & "," & curve & ",.T.)"))
            Next
            Dim faceRefs As New List(Of String)
            For Each face In faces
                Dim surface = If(face.IsCylinder, add("CYLINDRICAL_SURFACE(''," & placement(face.Origin, face.Axis, face.Reference) & "," & Num(face.Radius) & ")"), add("PLANE(''," & placement(face.Origin, face.Axis, face.Reference) & ")"))
                Dim bounds As New List(Of String)
                For k = 0 To face.Loops.Count - 1
                    Dim oriented = face.Loops(k).Select(Function(item) add("ORIENTED_EDGE('',*,*," & edgeRefs(item.Edge) & "," & If(item.Forward, ".T.", ".F.") & ")")).ToList()
                    bounds.Add(add(If(k = 0, "FACE_OUTER_BOUND", "FACE_BOUND") & "(''," & add("EDGE_LOOP('',(" & String.Join(",", oriented) & "))") & ",.T.)"))
                Next
                faceRefs.Add(add("ADVANCED_FACE('',(" & String.Join(",", bounds) & ")," & surface & "," & If(face.SameSense, ".T.", ".F.") & ")"))
            Next
            Dim shell = add("CLOSED_SHELL('',(" & String.Join(",", faceRefs) & "))")
            Return add("MANIFOLD_SOLID_BREP('" & name & "'," & shell & ")")
        End Function

        Private Shared Function Num(value As Double) As String
            If Math.Abs(value) < 0.0000000001 Then Return "0."
            Dim text = value.ToString("0.0#########", CultureInfo.InvariantCulture)
            Return text
        End Function

        Private Shared Sub WriteFile(builders As List(Of TubeSolid), fileName As String, partName As String)
            Dim name = New String(partName.Replace("⌀", "D").Replace("×", "x").Where(Function(ch) AscW(ch) >= 32 AndAlso AscW(ch) < 127 AndAlso ch <> "'"c AndAlso ch <> "\"c).ToArray()).Trim()
            If name = "" Then name = "Toru"
            Dim lines As New List(Of String)
            Dim add = Function(text As String) As String
                          lines.Add("#" & (lines.Count + 1).ToString(CultureInfo.InvariantCulture) & "=" & text & ";")
                          Return "#" & lines.Count.ToString(CultureInfo.InvariantCulture)
                      End Function
            Dim placedNow As TubeItem = Nothing
            Dim point = Function(p As Vec3) As String
                            If placedNow IsNot Nothing Then
                                Dim q = placedNow.Place({p.X, p.Y, p.Z})
                                p = New Vec3(q(0), q(1), q(2))
                            End If
                            Return add("CARTESIAN_POINT('',(" & Num(p.X) & "," & Num(p.Y) & "," & Num(p.Z) & "))")
                        End Function
            Dim direction = Function(d As Vec3) As String
                                If placedNow IsNot Nothing Then
                                    Dim q = placedNow.Direct({d.X, d.Y, d.Z})
                                    d = New Vec3(q(0), q(1), q(2))
                                End If
                                Dim u = Unit(d)
                                Return add("DIRECTION('',(" & Num(u.X) & "," & Num(u.Y) & "," & Num(u.Z) & "))")
                            End Function
            Dim placement = Function(origin As Vec3, axis As Vec3, reference As Vec3) As String
                                Dim z = Unit(axis), x = Plus(reference, z, -Dot(reference, z))
                                If Size(x) < 0.000001 Then x = Cross(If(Math.Abs(z.X) < 0.9, New Vec3(1, 0, 0), New Vec3(0, 1, 0)), z)
                                Return add("AXIS2_PLACEMENT_3D(''," & point(origin) & "," & direction(z) & "," & direction(x) & ")")
                            End Function
            Dim context = add("APPLICATION_CONTEXT('configuration controlled 3d designs of mechanical parts and assemblies')")
            add("APPLICATION_PROTOCOL_DEFINITION('international standard','config_control_design',1994," & context & ")")
            Dim mechanical = add("MECHANICAL_CONTEXT('none'," & context & ",'mechanical')")
            Dim product = add("PRODUCT('" & name & "','" & name & "','',(" & mechanical & "))")
            add("PRODUCT_RELATED_PRODUCT_CATEGORY('part',$,(" & product & "))")
            Dim formation = add("PRODUCT_DEFINITION_FORMATION('',$," & product & ")")
            Dim design = add("DESIGN_CONTEXT(''," & context & ",'design')")
            Dim definition = add("PRODUCT_DEFINITION('',$," & formation & "," & design & ")")
            Dim shape = add("PRODUCT_DEFINITION_SHAPE('',$," & definition & ")")
            Dim millimetre = add("(LENGTH_UNIT()NAMED_UNIT(*)SI_UNIT(.MILLI.,.METRE.))")
            Dim radian = add("(NAMED_UNIT(*)PLANE_ANGLE_UNIT()SI_UNIT($,.RADIAN.))")
            Dim steradian = add("(NAMED_UNIT(*)SI_UNIT($,.STERADIAN.)SOLID_ANGLE_UNIT())")
            Dim uncertainty = add("UNCERTAINTY_MEASURE_WITH_UNIT(LENGTH_MEASURE(0.001)," & millimetre & ",'distance_accuracy_value','')")
            Dim space = add("(GEOMETRIC_REPRESENTATION_CONTEXT(3)GLOBAL_UNCERTAINTY_ASSIGNED_CONTEXT((" & uncertainty & "))GLOBAL_UNIT_ASSIGNED_CONTEXT((" & millimetre & "," & radian & "," & steradian & "))REPRESENTATION_CONTEXT('',''))")
            Dim solids As New List(Of String)
            For Each builder In builders
                placedNow = builder.placed
                solids.Add(builder.Emit(add, point, direction, placement, name))
            Next
            placedNow = Nothing
            Dim root = placement(New Vec3(0, 0, 0), New Vec3(0, 0, 1), New Vec3(1, 0, 0))
            Dim representation = add("ADVANCED_BREP_SHAPE_REPRESENTATION('',(" & root & "," & String.Join(",", solids) & ")," & space & ")")
            add("SHAPE_DEFINITION_REPRESENTATION(" & shape & "," & representation & ")")
            ' Kirjeldus päises on kuni 200 märgi kaupa (STEP-i päise tekst on piiratud) ja kehtib ainult koos sama kujuga: kontrollsumma.
            Dim content = String.Join(vbLf, lines) & vbLf & "ENDSEC;" & vbLf & "END-ISO-10303-21;" & vbLf
            Dim described = String.Join("/", builders.Select(Function(builder) builder.placed.ToText()))
            Dim chunks = Enumerable.Range(0, (described.Length + 199) \ 200).Select(Function(k) "'" & described.Substring(k * 200, Math.Min(200, described.Length - k * 200)) & "'")
            Using writer As New StreamWriter(fileName, False, New UTF8Encoding(False))
                writer.NewLine = vbLf
                For Each line In {"ISO-10303-21;", "HEADER;", "FILE_DESCRIPTION(('Toru','" & HeaderMark & "','" & Checksum(content) & "'," & String.Join("," & vbLf, chunks) & "),'2;1');",
                                  "FILE_NAME('" & name & "','" & DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture) & "',('Lehemeister'),(''),'Lehemeister','Lehemeister','');", "FILE_SCHEMA(('CONFIG_CONTROL_DESIGN'));", "ENDSEC;", "DATA;"}
                    writer.WriteLine(line)
                Next
                writer.Write(content)
            End Using
        End Sub
    End Class
End Namespace
