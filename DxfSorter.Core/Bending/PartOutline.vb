Imports DxfSorter.StepImport

Namespace Bending

    ''' <summary>Detaili tegelik väliskontuur painde simulatsioonis (1.15.0, kasutaja 22.12.2026: "võiks ikka realselt näha ... kas detail
    ''' jääb ilusti kandma"). Lahtilaotuse väliskontuur (sälgud, astmed, kaared, eri pikkusega ääred) volditakse sama ristlõike järgi,
    ''' millega simulatsioon painutab ja kokkupõrget kontrollib. Eraldi avasid ei joonistata. Ainult pilt: kokkupõrke kontroll käib
    ''' endiselt ristlõike järgi.</summary>
    Public NotInheritable Class PartOutline

        ' Kontuuri ja tabeli mõõtude lubatud erinevus: 4 mm või 5 % lõigust (suurem neist). Muidu näidatakse vana ristlõike pilti.
        Private Const MinTolerance As Double = 4
        Private Const RelativeTolerance As Double = 0.05

        ' Lame kujutis: S = tee risti paindejoontega (0 = tabeli esimese ääre serv), V = paindejoone suunas.
        Private Structure Flat
            Public S As Double
            Public V As Double
            Public Sub New(s As Double, v As Double)
                Me.S = s : Me.V = v
            End Sub
        End Structure

        Private ReadOnly triangles As New List(Of Flat())
        Private ReadOnly walls As New List(Of (A As Flat, B As Flat))
        ' Tükid järjest: äär 0, paine 0, äär 1, … (2n+1); start(i) = tüki algus S-teljel.
        Private starts As Double()
        Private lengths As Double()
        ' Iga paindejoone keskkoht V-teljel ja kontuuri suurim kaugus sellest.
        Private middles As Double()
        Private halves As Double()
        Private bendCount As Integer

        Private Sub New()
        End Sub

        ''' <summary>Kontuuri suurim kaugus painde keskkohast piki paindejoont (mm).</summary>
        Public Function HalfWidth(bend As Integer) As Double
            Return If(bend >= 0 AndAlso bend < bendCount, halves(bend), 0)
        End Function

        ''' <summary>Nothing (ja põhjus), kui lahtilaotus ei ole üks kontuur või ei klapi tabeli mõõtudega.</summary>
        Public Shared Function TryCreate(result As FlatResult, pattern As FlatPattern, ByRef reason As String) As PartOutline
            reason = Nothing
            If result Is Nothing OrElse pattern Is Nothing OrElse result.BendCount < 1 Then reason = "Lahtilaotust ei ole." : Return Nothing
            If Not pattern.IsMerged OrElse pattern.Contours.Count <> 1 Then reason = "Lahtilaotuse väliskontuur ei ole üks tervik." : Return Nothing
            If pattern.BendLines.Count = 0 Then reason = "Lahtilaotusel ei ole paindejooni." : Return Nothing
            Dim outline = pattern.Contours(0).ToPoints(0.2).Select(Function(p) (X:=p.X, Y:=p.Y)).ToList()
            If outline.Count < 3 Then reason = "Kontuur on liiga lühike." : Return Nothing

            ' Paindejoonte ühine suund d ja sellega risti n; iga joone asukoht risti suunas.
            Dim longest = pattern.BendLines.OrderByDescending(Function(l) l.Length).First()
            If longest.Length < 0.001 Then reason = "Paindejoon on tühi." : Return Nothing
            Dim dx = (longest.X2 - longest.X1) / longest.Length, dy = (longest.Y2 - longest.Y1) / longest.Length
            Dim nx = -dy, ny = dx
            For Each line In pattern.BendLines
                If line.Length > 0.001 AndAlso Math.Abs(((line.X2 - line.X1) * dy - (line.Y2 - line.Y1) * dx) / line.Length) > 0.01 Then reason = "Paindejooned ei ole paralleelsed." : Return Nothing
            Next
            ' Samal sirgel olevad joonetükid (sälguga paine) on üks paine.
            Dim groups As New List(Of List(Of FlatBendLine))
            Dim last = Double.NaN
            For Each line In pattern.BendLines.OrderBy(Function(l) (l.X1 + l.X2) / 2 * nx + (l.Y1 + l.Y2) / 2 * ny)
                Dim at = (line.X1 + line.X2) / 2 * nx + (line.Y1 + line.Y2) / 2 * ny
                If groups.Count = 0 OrElse at - last > 1 Then groups.Add(New List(Of FlatBendLine))
                groups(groups.Count - 1).Add(line)
                last = at
            Next
            Dim n = result.BendCount
            If groups.Count <> n Then reason = "Lahtilaotusel on " & groups.Count.ToString() & " paindejoont, tabelis " & n.ToString() & "." : Return Nothing

            ' Profiili tükkide pikkused nagu BendGeometry.BuildProfile.
            Dim lengths(2 * n) As Double
            Dim starts(2 * n) As Double
            Dim total = 0.0
            For i = 0 To 2 * n
                Dim bend = i \ 2
                If i Mod 2 = 0 Then
                    Dim setbacks = If(bend > 0, result.SetbackAt(bend - 1), 0) + If(bend < n, result.SetbackAt(bend), 0)
                    lengths(i) = Math.Max(result.OuterSegments(bend) - setbacks, 0.01)
                Else
                    lengths(i) = Math.Max(result.Angles(bend) * Math.PI / 180 * (Math.Max(result.RadiusAt(bend), 0.05) + result.KFactor * result.Thickness), 0.01)
                End If
                starts(i) = total
                total += lengths(i)
            Next
            Dim centres = Enumerable.Range(0, n).Select(Function(k) starts(2 * k + 1) + lengths(2 * k + 1) / 2).ToArray()

            ' Kumb ots on tabeli esimene äär: proovitakse mõlemat suunda, valitakse mõõtudega klappiv.
            Dim best As Integer = 0
            Dim bestScore = Double.MaxValue
            Dim bestSheet = 1
            For Each sign In {1, -1}
                Dim ordered = If(sign > 0, groups, groups.AsEnumerable().Reverse().ToList())
                Dim sheet = If(ordered(0)(0).Up = result.Ups(0), 1, -1)
                Dim matches = True
                For k = 0 To n - 1
                    Dim side = k
                    If ordered(k).Any(Function(l) (l.Up = result.Ups(side)) <> (sheet = 1)) Then matches = False : Exit For
                Next
                If Not matches Then Continue For
                Dim lines = ordered.Select(Function(g) g.Average(Function(l) sign * ((l.X1 + l.X2) / 2 * nx + (l.Y1 + l.Y2) / 2 * ny))).ToArray()
                Dim umin = outline.Min(Function(p) sign * (p.X * nx + p.Y * ny)), umax = outline.Max(Function(p) sign * (p.X * nx + p.Y * ny))
                Dim score = 0.0
                Dim fits = True
                For k = 0 To n
                    Dim actual = If(k = 0, lines(0) - umin, If(k = n, umax - lines(n - 1), lines(k) - lines(k - 1)))
                    Dim expected = If(k = 0, centres(0), If(k = n, total - centres(n - 1), centres(k) - centres(k - 1)))
                    Dim difference = Math.Abs(actual - expected)
                    If difference > Math.Max(MinTolerance, RelativeTolerance * expected) Then fits = False
                    score += difference
                Next
                ' Võrdsete äärtega detaili korral otsustavad suuna painde nurgad.
                For k = 0 To n - 1
                    score += Math.Abs(ordered(k)(0).Angle - result.Angles(k))
                Next
                If fits AndAlso score < bestScore Then bestScore = score : best = sign : bestSheet = sheet
            Next
            If best = 0 Then reason = "Lahtilaotuse mõõdud või painde suunad ei klapi tabeliga." : Return Nothing

            Dim created As New PartOutline With {.starts = starts, .lengths = lengths, .bendCount = n}
            ' u = risti paindejoontega tabeli suunas; v = u × lehe ülemine külg (paremakäeline nagu masina teljestik).
            Dim ux = best * nx, uy = best * ny
            Dim vx = bestSheet * uy, vy = -bestSheet * ux
            Dim chosen = If(best > 0, groups, groups.AsEnumerable().Reverse().ToList())
            Dim knots = chosen.Select(Function(g) g.Average(Function(l) (l.X1 + l.X2) / 2 * ux + (l.Y1 + l.Y2) / 2 * uy)).ToArray()
            created.middles = New Double(n - 1) {}
            created.halves = New Double(n - 1) {}
            Dim across = outline.Select(Function(p) New Flat(p.X * ux + p.Y * uy, p.X * vx + p.Y * vy)).ToList()
            For k = 0 To n - 1
                Dim ends = chosen(k).SelectMany(Function(l) {l.X1 * vx + l.Y1 * vy, l.X2 * vx + l.Y2 * vy}).ToList()
                Dim middle = (ends.Min() + ends.Max()) / 2
                created.middles(k) = middle
                created.halves(k) = across.Max(Function(p) Math.Abs(p.V - middle))
            Next

            ' Laotuse u → profiili S: äärmised ääred 1:1 (tegelik kuju), paindejoonte vahel lineaarselt.
            Dim toProfile = Function(u As Double) As Double
                                If u <= knots(0) Then Return centres(0) + (u - knots(0))
                                For k = 1 To n - 1
                                    If u <= knots(k) Then Return centres(k - 1) + (u - knots(k - 1)) * (centres(k) - centres(k - 1)) / (knots(k) - knots(k - 1))
                                Next
                                Return centres(n - 1) + (u - knots(n - 1))
                            End Function
            Dim ring As New List(Of Double())
            For i = 0 To across.Count - 1
                Dim a = across(i), b = across((i + 1) Mod across.Count)
                ring.Add({toProfile(a.S), a.V})
                For Each knot In knots.OrderBy(Function(value) (value - a.S) * Math.Sign(b.S - a.S))
                    If (a.S - knot) * (b.S - knot) < 0 Then ring.Add({toProfile(knot), a.V + (b.V - a.V) * (knot - a.S) / (b.S - a.S)})
                Next
            Next
            ring = BentModelBuilder.Dedupe(ring, 0.01)
            If ring.Count < 3 Then reason = "Kontuur on liiga lühike." : Return Nothing
            Dim area = 0.0
            For i = 0 To ring.Count - 1
                Dim a = ring(i), b = ring((i + 1) Mod ring.Count)
                area += a(0) * b(1) - b(0) * a(1)
            Next
            If area < 0 Then ring.Reverse()

            ' Lõikejooned: tükkide piirid ja painde kaare jaotised (samad kui ristlõikes, 15° kaupa).
            Dim cuts As New List(Of Double)
            For i = 1 To 2 * n
                cuts.Add(starts(i))
            Next
            For k = 0 To n - 1
                Dim slices = Math.Max(2, CInt(Math.Ceiling(result.Angles(k) / BendGeometry.ArcStepDegrees)))
                For j = 1 To slices - 1
                    cuts.Add(starts(2 * k + 1) + lengths(2 * k + 1) * j / slices)
                Next
            Next
            cuts.Sort()

            Dim raw = BentModelBuilder.EarClip(ring)
            Dim pieces As New List(Of List(Of Flat))
            For i = 0 To raw.Count - 1 Step 6
                pieces.Add(New List(Of Flat) From {New Flat(raw(i), raw(i + 1)), New Flat(raw(i + 2), raw(i + 3)), New Flat(raw(i + 4), raw(i + 5))})
            Next
            For Each cut In cuts
                Dim nextPieces As New List(Of List(Of Flat))
                For Each piece In pieces
                    If Not (piece.Min(Function(p) p.S) < cut - 0.0000001 AndAlso piece.Max(Function(p) p.S) > cut + 0.0000001) Then
                        nextPieces.Add(piece)
                        Continue For
                    End If
                    For Each keepBelow In {True, False}
                        Dim half = Clip(piece, cut, keepBelow)
                        If half.Count >= 3 Then nextPieces.Add(half)
                    Next
                Next
                pieces = nextPieces
            Next
            For Each piece In pieces
                For i = 1 To piece.Count - 2
                    Dim a = piece(0), b = piece(i), c = piece(i + 1)
                    If Math.Abs((b.S - a.S) * (c.V - a.V) - (b.V - a.V) * (c.S - a.S)) > 0.000001 Then created.triangles.Add({a, b, c})
                Next
            Next
            For i = 0 To ring.Count - 1
                Dim a = New Flat(ring(i)(0), ring(i)(1)), b = New Flat(ring((i + 1) Mod ring.Count)(0), ring((i + 1) Mod ring.Count)(1))
                Dim points As New List(Of Flat) From {a}
                For Each cut In cuts.OrderBy(Function(value) (value - a.S) * Math.Sign(b.S - a.S))
                    If (a.S - cut) * (b.S - cut) < -0.000000000001 Then points.Add(Intersection(a, b, cut))
                Next
                points.Add(b)
                For j = 1 To points.Count - 1
                    created.walls.Add((points(j - 1), points(j)))
                Next
            Next
            If created.triangles.Count = 0 Then reason = "Kontuuri ei saanud kolmnurkadeks jagada." : Return Nothing
            Return created
        End Function

        ' Sama serva lõikepunkt peab mõlemalt poolt tulema täpselt sama: arvutatakse alati väiksemast otsast.
        Private Shared Function Intersection(a As Flat, b As Flat, cut As Double) As Flat
            If a.S > b.S OrElse (a.S = b.S AndAlso a.V > b.V) Then
                Dim swap = a : a = b : b = swap
            End If
            Return New Flat(cut, a.V + (b.V - a.V) * (cut - a.S) / (b.S - a.S))
        End Function

        Private Shared Function Clip(polygon As List(Of Flat), cut As Double, keepBelow As Boolean) As List(Of Flat)
            Dim result As New List(Of Flat)
            For i = 0 To polygon.Count - 1
                Dim a = polygon(i), b = polygon((i + 1) Mod polygon.Count)
                Dim keepA = If(keepBelow, a.S <= cut + 0.0000001, a.S >= cut - 0.0000001)
                Dim keepB = If(keepBelow, b.S <= cut + 0.0000001, b.S >= cut - 0.0000001)
                If keepA Then result.Add(a)
                If keepA <> keepB AndAlso Math.Abs(a.S - cut) > 0.0000001 AndAlso Math.Abs(b.S - cut) > 0.0000001 Then result.Add(Intersection(a, b, cut))
            Next
            Return result
        End Function

        ''' <summary>1.41.0: pinna kolmnurki. Faces annab neist igaühe kohta kõigepealt alumise, siis pealmise tahu ja lõpuks lõigatud servad.</summary>
        Public ReadOnly Property TriangleCount As Integer
            Get
                Return triangles.Count
            End Get
        End Property

        ''' <summary>Detaili tahud simulatsiooni kaadri asendis (masina teljestik). Nothing, kui kaader ei ole selle kontuuriga kooskõlas.</summary>
        Public Function Faces(frame As SimulationFrame) As List(Of Vec3())
            If frame Is Nothing OrElse frame.SegmentBend Is Nothing OrElse frame.Part Is Nothing Then Return Nothing
            Dim count = (frame.Part.Length - 1) \ 2
            If frame.SegmentBend.Count <> count - 1 OrElse frame.BendIndex < 0 OrElse frame.BendIndex >= bendCount Then Return Nothing
            ' Iga tüki esimene ja viimane ristlõike punkt.
            Dim first(2 * bendCount) As Integer, final(2 * bendCount) As Integer
            For i = 0 To first.Length - 1
                first(i) = -1
            Next
            Dim passed = 0
            For i = 0 To frame.SegmentBend.Count - 1
                Dim bend = frame.SegmentBend(i)
                Dim piece = If(bend >= 0, 2 * bend + 1, 2 * passed)
                If bend >= 0 Then passed = bend + 1
                If piece >= first.Length Then Return Nothing
                If first(piece) < 0 Then first(piece) = i
                final(piece) = i + 1
            Next
            If first.Any(Function(index) index < 0) Then Return Nothing

            ' Pööramine (alla-paine) ja otste vahetus on jäigad liigutused: koos ristlõike peegeldusega peegeldub ka Z.
            Dim zSign = If(frame.Flipped, -1.0, 1.0) * If(frame.Turned, -1.0, 1.0)
            Dim middle = middles(frame.BendIndex)
            Dim map = Function(point As Flat, lowerSide As Boolean) As Vec3
                          Dim piece = 0
                          While piece < 2 * bendCount AndAlso point.S > starts(piece + 1)
                              piece += 1
                          End While
                          Dim at = first(piece) + (point.S - starts(piece)) / lengths(piece) * (final(piece) - first(piece))
                          Dim i = Math.Clamp(CInt(Math.Floor(at)), first(piece), final(piece) - 1)
                          Dim weight = at - i
                          Dim a = frame.Part(If(lowerSide, i, 2 * count - 1 - i)), b = frame.Part(If(lowerSide, i + 1, 2 * count - 2 - i))
                          Return New Vec3(a.X + (b.X - a.X) * weight, a.Y + (b.Y - a.Y) * weight, zSign * (point.V - middle))
                      End Function

            Dim result As New List(Of Vec3())(triangles.Count * 2 + walls.Count)
            For Each triangle In triangles
                result.Add({map(triangle(0), True), map(triangle(1), True), map(triangle(2), True)})
                result.Add({map(triangle(0), False), map(triangle(1), False), map(triangle(2), False)})
            Next
            For Each wall In walls
                result.Add({map(wall.A, True), map(wall.B, True), map(wall.B, False), map(wall.A, False)})
            Next
            Return result
        End Function
    End Class
End Namespace
