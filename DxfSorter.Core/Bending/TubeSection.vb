Namespace Bending

    ''' <summary>
    ''' Toru ristlõige ja pinnad (1.43.0). Välis- ja sisepind on kumbki rida osi (tasane külg või silinder), mis käivad ümber X-telje
    ''' vastupäeva (+Y → +Z). Otsad on pinnad x = Start(y, z) ja x = Finish(y, z); avad on puuritud sirgelt, seega on ava serv välis- ja
    ''' sisepinnal erinev. Kogu lõikegeomeetria on täpne; punktideks tehakse alles joonistamisel.
    ''' </summary>
    Public NotInheritable Class TubeSection
        Friend Const Tiny As Double = 0.0000001

        ''' <summary>Pinna osa: tasane külg A → B või silinder (keskpunkt, raadius, nurgad).</summary>
        Public NotInheritable Class Stretch
            Public IsArc As Boolean
            Public AY As Double, AZ As Double, BY As Double, BZ As Double
            Public CY As Double, CZ As Double, Radius As Double
            Public First As Double, Last As Double

            Public Function At(f As Double) As (Y As Double, Z As Double)
                If Not IsArc Then Return (AY + (BY - AY) * f, AZ + (BZ - AZ) * f)
                Dim angle = First + (Last - First) * f
                Return (CY + Radius * Math.Cos(angle), CZ + Radius * Math.Sin(angle))
            End Function

            ''' <summary>Välisnormaal.</summary>
            Public Function NormalAt(f As Double) As (Y As Double, Z As Double)
                If IsArc Then
                    Dim angle = First + (Last - First) * f
                    Return (Math.Cos(angle), Math.Sin(angle))
                End If
                Dim dy = BY - AY, dz = BZ - AZ, size = Math.Sqrt(dy * dy + dz * dz)
                Return (dz / size, -dy / size)
            End Function

            Public ReadOnly Property Extent As Double
                Get
                    Return If(IsArc, Radius * Math.Abs(Last - First), Math.Sqrt((BY - AY) ^ 2 + (BZ - AZ) ^ 2))
                End Get
            End Property
        End Class

        Public ReadOnly Part As TubePart
        Public ReadOnly Outer As List(Of Stretch)
        Public ReadOnly Inner As List(Of Stretch)
        Private ReadOnly startShift As Double
        Private ReadOnly endShift As Double

        Public Sub New(source As TubePart)
            Part = source.Copy()
            Dim splits = RoundSplits()
            Outer = MakeSkin(0, splits)
            Inner = MakeSkin(source.Thickness, splits)
            Part.Holes = source.Holes.Select(Function(hole) OffBorder(hole)).ToList()
            startShift = Highest(source.StartCut)
            endShift = Highest(source.EndCut)
        End Sub

        ''' <summary>Toru poollaius suunas turn (kraadides): välispinna kaugeim punkt teljest.</summary>
        Public Shared Function Reach(part As TubePart, turn As Double) As Double
            If part.Shape = TubeShape.Round Then Return part.Width / 2
            Dim angle = turn * Math.PI / 180
            Return Math.Abs(Math.Cos(angle)) * (part.Width / 2 - part.Corner) + Math.Abs(Math.Sin(angle)) * (part.Height / 2 - part.Corner) + part.Corner
        End Function

        ' Ümartoru silinder tehakse vähemalt kahest osast. Sadula murdekoht (vastastoru külg) peab olema osade piiril; muidu valitakse
        ' piirid nii, et ükski ava serv ei langeks täpselt piirile.
        Private Function RoundSplits() As List(Of Double)
            If Part.Shape = TubeShape.Box Then Return Nothing
            Dim result As New List(Of Double)
            For Each side In {Part.StartCut, Part.EndCut}
                If side.Kind <> TubeEndKind.Saddle Then Continue For
                For Each turn In {side.Turn - 90, side.Turn + 90}
                    AddSplit(result, turn)
                Next
            Next
            If result.Count > 0 Then Return result
            Dim edges As New List(Of Double)
            For Each hole In Part.Holes
                For Each radius In {Part.Width / 2, Part.Width / 2 - Part.Thickness}
                    For Each lateral In {hole.Offset - HalfWidth(hole), hole.Offset + HalfWidth(hole)}
                        Dim away = Math.Asin(Math.Clamp(lateral / radius, -1, 1)) * 180 / Math.PI
                        edges.Add(hole.Turn + away)
                        If hole.Through Then edges.Add(hole.Turn + 180 - away)
                    Next
                Next
            Next
            Dim best = 45.0, bestGap = -1.0
            For k = 0 To 35
                Dim candidate = 45 + k * 5.0 + 0.37 * (k Mod 7)
                Dim gap = If(edges.Count = 0, 90, edges.Min(Function(edge) Math.Min(Apart(edge, candidate), Apart(edge, candidate + 180))))
                If gap > bestGap + 0.001 Then best = candidate : bestGap = gap
                If gap > 8 Then Exit For
            Next
            Return New List(Of Double) From {Wrap(best), Wrap(best + 180)}.OrderBy(Function(angle) angle).ToList()
        End Function

        ' Ava serv täpselt tasase külje ja nurgaraadiuse piiril (nt ava on sama lai kui külje tasane osa) teeks pinnale kaks eraldi tükki.
        ' Selline ava tehakse 0,01 mm kitsam: see on laseri täpsusest palju väiksem.
        Private Function OffBorder(source As TubeHole) As TubeHole
            Dim hole = source.Copy()
            For attempt = 1 To 5
                Dim half = HalfWidth(hole), hit = False
                For Each back In If(hole.Through, {False, True}, {False})
                    Dim frame = DrillFrame(hole, back)
                    For Each skin In {Outer, Inner}
                        For Each piece In skin
                            Dim p = piece.At(0)
                            If p.Y * frame.NY + p.Z * frame.NZ < 0 Then Continue For
                            If Math.Abs(Math.Abs(p.Y * frame.WY + p.Z * frame.WZ - frame.Offset) - half) < 0.003 Then hit = True
                        Next
                    Next
                Next
                If Not hit OrElse half < 0.1 Then Exit For
                If hole.Kind = TubeHoleKind.Round Then hole.Length -= 0.01 Else hole.Width -= 0.01
            Next
            Return hole
        End Function

        Private Shared Sub AddSplit(list As List(Of Double), turn As Double)
            Dim angle = Wrap(turn)
            If Not list.Any(Function(other) Apart(other, angle) < 0.001) Then list.Add(angle)
            list.Sort()
        End Sub

        Private Shared Function Wrap(angle As Double) As Double
            Dim result = angle Mod 360
            Return If(result < 0, result + 360, result)
        End Function

        Private Shared Function Apart(a As Double, b As Double) As Double
            Dim gap = Wrap(a - b)
            Return Math.Min(gap, 360 - gap)
        End Function

        Private Function MakeSkin(depth As Double, splits As List(Of Double)) As List(Of Stretch)
            Dim result As New List(Of Stretch)
            If Part.Shape = TubeShape.Round Then
                For k = 0 To splits.Count - 1
                    Dim first = splits(k) * Math.PI / 180, last = splits((k + 1) Mod splits.Count) * Math.PI / 180
                    If last <= first Then last += 2 * Math.PI
                    result.Add(New Stretch With {.IsArc = True, .Radius = Part.Width / 2 - depth, .First = first, .Last = last})
                Next
                Return result
            End If
            ' Sisenurk on külmvormitud torul väliskaarega samakeskne; pressitud (terava nurgaga) torul väike oma ümardus.
            Dim w = Part.Width / 2 - depth, h = Part.Height / 2 - depth, r = If(depth = 0, Part.Corner, Math.Max(Part.Corner - depth, TubePart.LeastCorner)), c = r
            Dim corners = {(w - c, h - c), (-(w - c), h - c), (-(w - c), -(h - c)), (w - c, -(h - c))}
            For k = 0 To 3
                Dim here = corners(k), following = corners((k + 1) Mod 4)
                Dim first = k * Math.PI / 2, last = (k + 1) * Math.PI / 2
                result.Add(New Stretch With {.IsArc = True, .CY = here.Item1, .CZ = here.Item2, .Radius = r, .First = first, .Last = last})
                result.Add(New Stretch With {.AY = here.Item1 + r * Math.Round(Math.Cos(last)), .AZ = here.Item2 + r * Math.Round(Math.Sin(last)),
                                             .BY = following.Item1 + r * Math.Round(Math.Cos(last)), .BZ = following.Item2 + r * Math.Round(Math.Sin(last))})
            Next
            Return result
        End Function

        ' ---- otsad ----

        ' Otsa kuju ilma nihketa: 0 = kõige kaugemale ulatuv koht pärast nihet (Highest).
        Private Function Shape(side As TubeEnd, y As Double, z As Double) As Double
            If side.Kind = TubeEndKind.Straight Then Return 0
            Dim angle = side.Turn * Math.PI / 180
            Dim v = y * Math.Cos(angle) + z * Math.Sin(angle)
            If side.Kind = TubeEndKind.Miter Then Return -v * Math.Tan(side.Angle * Math.PI / 180)
            Dim u = -y * Math.Sin(angle) + z * Math.Cos(angle) - side.MateOffset
            Dim lean = side.MateAngle * Math.PI / 180, radius = side.MateDiameter / 2
            Return v / Math.Tan(lean) - Math.Sqrt(Math.Max(0, radius * radius - u * u)) / Math.Sin(lean)
        End Function

        Private Function Highest(side As TubeEnd) As Double
            If side.Kind = TubeEndKind.Straight Then Return 0
            If side.Kind = TubeEndKind.Miter Then Return Reach(Part, side.Turn) * Math.Tan(Math.Abs(side.Angle) * Math.PI / 180)
            ' Sadul: välispinna kõige kaugem punkt otsitakse arvuliselt (jaotus ja kuldlõige iga osa sees).
            Dim best = Double.MinValue
            For Each piece In Outer
                Dim value = Function(f As Double) As Double
                                Dim p = piece.At(f)
                                Return Shape(side, p.Y, p.Z)
                            End Function
                Const Steps As Integer = 48
                Dim top = Enumerable.Range(0, Steps + 1).OrderByDescending(Function(k) value(k / Steps)).First()
                Dim low = Math.Max(0, (top - 1) / Steps), high = Math.Min(1, (top + 1) / Steps)
                For k = 1 To 80
                    Dim a = low + (high - low) * 0.381966, b = low + (high - low) * 0.618034
                    If value(a) > value(b) Then high = b Else low = a
                Next
                best = Math.Max(best, Math.Max(value((low + high) / 2), Math.Max(value(0), value(1))))
            Next
            Return best
        End Function

        ''' <summary>Toru alguse pinna x selles ristlõike punktis (0 = kõige kaugemale ulatuv serv).</summary>
        Public Function Start(y As Double, z As Double) As Double
            Return startShift - Shape(Part.StartCut, y, z)
        End Function

        ''' <summary>Toru lõpu pinna x selles ristlõike punktis (pikkus = kõige kaugemale ulatuv serv).</summary>
        Public Function Finish(y As Double, z As Double) As Double
            Return Part.Length - endShift + Shape(Part.EndCut, y, z)
        End Function

        ''' <summary>Vastastoru telje koht sadula otsas (x toru teljel).</summary>
        Public Function MateAxis(atEnd As Boolean) As Double
            Return If(atEnd, Part.Length - endShift, startShift)
        End Function

        Public Function ShortestLength() As Double
            Dim best = Double.MaxValue
            For Each list In {Outer, Inner}
                For Each piece In list
                    For k = 0 To 90
                        Dim p = piece.At(k / 90)
                        best = Math.Min(best, Finish(p.Y, p.Z) - Start(p.Y, p.Z))
                    Next
                Next
            Next
            Return best
        End Function

        ' ---- maht (massi arvutamiseks) ----

        ''' <summary>Seina ristlõike pindala.</summary>
        Public Function WallArea() As Double
            Return WallSum(Function(y, z) 1)
        End Function

        ''' <summary>Materjali maht mm³ (arvuline, tavaliselt viga alla 0,03 %, äärmuslikul sadulal kuni 0,5 %): toru ilma avadeta miinus avad.</summary>
        Public Function Volume() As Double
            Dim result = WallSum(Function(y, z) Finish(y, z) - Start(y, z))
            For Each hole In Part.Holes
                For Each back In If(hole.Through, {False, True}, {False})
                    Dim frame = DrillFrame(hole, back)
                    Dim half = HalfWidth(hole)
                    Const Steps As Integer = 720
                    For k = 0 To Steps - 1
                        ' w = half · sin(φ): ümara serva juures tihedam.
                        Dim angle = Math.PI * ((k + 0.5) / Steps - 0.5), w = half * Math.Sin(angle)
                        Dim levels(1) As Double
                        For layer = 0 To 1
                            Dim skin = If(layer = 0, Outer, Inner), at = 0, f = 0.0
                            If Not Locate(skin, frame, frame.Offset + w, at, f) Then Continue For
                            Dim p = skin(at).At(f)
                            levels(layer) = p.Y * frame.NY + p.Z * frame.NZ
                        Next
                        result -= 2 * HalfLength(hole, w) * (levels(0) - levels(1)) * half * Math.Cos(angle) * Math.PI / Steps
                    Next
                Next
            Next
            Return result
        End Function

        ' Integraal üle seina ristlõike: välispinna sisse jääv ala miinus sisepinna sisse jääv ala. Ala jagatakse toru teljest kiirteks
        ' (Gaussi 8 punkti kiirel, tihe jaotus piki pinda).
        Private Function WallSum(value As Func(Of Double, Double, Double)) As Double
            Dim places = {0.0198550718, 0.1016667613, 0.2372337950, 0.4082826788, 0.5917173212, 0.7627662050, 0.8983332387, 0.9801449282}
            Dim weights = {0.0506142681, 0.1111905172, 0.1568533229, 0.1813418917, 0.1813418917, 0.1568533229, 0.1111905172, 0.0506142681}
            Dim total = 0.0
            For Each skin In {Outer, Inner}
                Dim sum = 0.0
                For Each piece In skin
                    Dim steps = If(piece.IsArc, 360, 180)
                    For k = 0 To steps - 1
                        Dim p = piece.At((k + 0.5) / steps), n = piece.NormalAt((k + 0.5) / steps)
                        ' Kiirte vahele jääv ala piirijoone tüki kohta: (p · n) · ds / 2, kiirel kasvab see võrdeliselt kaugusega.
                        Dim whole = (p.Y * n.Y + p.Z * n.Z) * piece.Extent / steps
                        For g = 0 To places.Length - 1
                            sum += weights(g) * places(g) * whole * value(p.Y * places(g), p.Z * places(g))
                        Next
                    Next
                Next
                total += If(skin Is Outer, sum, -sum)
            Next
            Return total
        End Function

        ' ---- avad ----

        Public Shared Function HalfWidth(hole As TubeHole) As Double
            Return If(hole.Kind = TubeHoleKind.Round, hole.Length, hole.Width) / 2
        End Function

        ''' <summary>Ava poolpikkus piki toru kohas, mis on ava keskjoonest küljele nihutatud (w = 0 … HalfWidth).</summary>
        Public Shared Function HalfLength(hole As TubeHole, w As Double) As Double
            w = Math.Abs(w)
            Select Case hole.Kind
                Case TubeHoleKind.Round : Return Math.Sqrt(Math.Max(0, hole.Length * hole.Length / 4 - w * w))
                Case TubeHoleKind.Square : Return hole.Length / 2
            End Select
            Dim r = Math.Min(hole.Length, hole.Width) / 2
            If hole.Length >= hole.Width Then Return hole.Length / 2 - r + Math.Sqrt(Math.Max(0, r * r - w * w))
            Dim straight = hole.Width / 2 - r
            Return If(w <= straight, r, Math.Sqrt(Math.Max(0, r * r - (w - straight) ^ 2)))
        End Function

        ''' <summary>Puurimise suund ja külgsuund ristlõikes. back = teine sein (ava läbi mõlema seina).</summary>
        Public Shared Function DrillFrame(hole As TubeHole, back As Boolean) As (NY As Double, NZ As Double, WY As Double, WZ As Double, Offset As Double)
            Dim angle = (hole.Turn + If(back, 180, 0)) * Math.PI / 180
            Return (Math.Cos(angle), Math.Sin(angle), -Math.Sin(angle), Math.Cos(angle), If(back, -hole.Offset, hole.Offset))
        End Function

        ''' <summary>Pinna koht, kus külgkaugus puurimise teljest on w (selle seina poolel). False: pind nii laiale ei ulatu.</summary>
        Public Shared Function Locate(skin As List(Of Stretch), frame As (NY As Double, NZ As Double, WY As Double, WZ As Double, Offset As Double), w As Double, ByRef index As Integer, ByRef f As Double) As Boolean
            For k = 0 To skin.Count - 1
                Dim piece = skin(k)
                If piece.IsArc Then
                    Dim ratio = (w - (piece.CY * frame.WY + piece.CZ * frame.WZ)) / piece.Radius
                    If Math.Abs(ratio) > 1 Then Continue For
                    Dim angle = Math.Atan2(frame.NZ, frame.NY) + Math.Asin(ratio)
                    While angle < piece.First - 0.000000001
                        angle += 2 * Math.PI
                    End While
                    While angle > piece.Last + 0.000000001
                        angle -= 2 * Math.PI
                    End While
                    If angle < piece.First - 0.000000001 Then Continue For
                    index = k : f = Math.Clamp((angle - piece.First) / (piece.Last - piece.First), 0, 1)
                    Return True
                End If
                Dim normal = piece.NormalAt(0)
                If normal.Y * frame.NY + normal.Z * frame.NZ < 0.000001 Then Continue For
                Dim from = piece.AY * frame.WY + piece.AZ * frame.WZ, till = piece.BY * frame.WY + piece.BZ * frame.WZ
                If w < from - 0.000000001 OrElse w > till + 0.000000001 Then Continue For
                index = k : f = Math.Clamp((w - from) / (till - from), 0, 1)
                Return True
            Next
            Return False
        End Function

        Public Function HoleProblem(index As Integer) As String
            Dim hole = Part.Holes(index)
            If Not (hole.Length > 0) OrElse hole.Kind <> TubeHoleKind.Round AndAlso Not (hole.Width > 0) Then Return "mõõdud peavad olema nullist suuremad."
            If Math.Min(hole.Length, 2 * HalfWidth(hole)) < 0.5 Then Return "ava peab olema vähemalt 0,5 mm lai."
            Dim half = HalfWidth(hole)
            For Each back In If(hole.Through, {False, True}, {False})
                Dim frame = DrillFrame(hole, back)
                ' Sisepind on kitsam: kui ava sinna mahub, mahub ta ka välispinnale. Serv ei tohi olla puutuja lähedal.
                Dim room = Inner.Max(Function(piece) Enumerable.Range(0, 25).Max(Function(k)
                                                                                     Dim p = piece.At(k / 24)
                                                                                     Return p.Y * frame.WY + p.Z * frame.WZ
                                                                                 End Function))
                If Math.Abs(frame.Offset) + half > room - 0.2 Then Return "ava on toru jaoks liiga lai (kõrvale mahub sisepinnal kuni " & room.ToString("0.#", Globalization.CultureInfo.CurrentCulture) & " mm teljest)."
                For k = -24 To 24
                    Dim w = frame.Offset + half * k / 24, reachX = HalfLength(hole, half * k / 24)
                    For Each skin In {Outer, Inner}
                        Dim at = 0, f = 0.0
                        If Not Locate(skin, frame, w, at, f) Then Return "ava ei mahu toru seinale."
                        Dim p = skin(at).At(f)
                        If hole.X - reachX < Start(p.Y, p.Z) + TubePart.LeastBridge OrElse hole.X + reachX > Finish(p.Y, p.Z) - TubePart.LeastBridge Then Return "ava ulatub toru otsani."
                    Next
                Next
            Next
            For other = 0 To index - 1
                If Touching(hole, Part.Holes(other)) Then Return "ava kattub avaga nr " & (other + 1).ToString(Globalization.CultureInfo.CurrentCulture) & "."
            Next
            Return ""
        End Function

        ' Kas kaks ava saavad samal pinnal kokku: võrreldakse kohti, kus mõlemad on.
        Private Function Touching(one As TubeHole, two As TubeHole) As Boolean
            If Math.Abs(one.X - two.X) > (one.Length + two.Length) / 2 + TubePart.LeastBridge Then Return False
            For Each skin In {Outer, Inner}
                For Each backOne In If(one.Through, {False, True}, {False})
                    Dim first = DrillFrame(one, backOne)
                    For Each backTwo In If(two.Through, {False, True}, {False})
                        Dim second = DrillFrame(two, backTwo)
                        For k = -60 To 60
                            Dim offset = HalfWidth(one) * k / 60, at = 0, f = 0.0
                            If Not Locate(skin, first, first.Offset + offset, at, f) Then Continue For
                            Dim p = skin(at).At(f)
                            If p.Y * second.NY + p.Z * second.NZ <= 0 Then Continue For
                            Dim w = p.Y * second.WY + p.Z * second.WZ - second.Offset
                            If Math.Abs(w) > HalfWidth(two) + TubePart.LeastBridge Then Continue For
                            If Math.Abs(one.X - two.X) < HalfLength(one, offset) + HalfLength(two, Math.Min(Math.Abs(w), HalfWidth(two))) + TubePart.LeastBridge Then Return True
                        Next
                    Next
                Next
            Next
            Return False
        End Function
    End Class
End Namespace
