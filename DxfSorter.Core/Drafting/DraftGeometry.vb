' 1.37.0: lõikumised, puutujad ja ringid Joonestuse käskudele. Kui lahendeid on mitu, valitakse see, mis on klõpsatud kohale kõige lähemal
' (nagu tema 2D CAD-is: "ligikaudne puutepunkt").
Namespace Drafting

    Public Module DraftGeometry
        Private Const Tiny As Double = 0.000000001

        ''' <summary>Kahe elemendi kandvate sirgete või ringide lõikepunktid (otsad ei piira).</summary>
        Public Function SupportCrossings(first As DraftCurve, second As DraftCurve) As List(Of DPoint)
            Dim result As New List(Of DPoint)
            If Not first.IsArc AndAlso Not second.IsArc Then
                Dim u = first.B - first.A, v = second.B - second.A
                Dim area = u.Cross(v)
                If u.Size < Tiny OrElse v.Size < Tiny OrElse Math.Abs(area) < 0.000000001 * u.Size * v.Size Then Return result
                result.Add(first.A + ((second.A - first.A).Cross(v) / area) * u)
            ElseIf first.IsArc AndAlso second.IsArc Then
                Dim apart = second.Center - first.Center
                Dim d = apart.Size
                If d < Tiny OrElse d > first.Radius + second.Radius + 0.0000001 OrElse d < Math.Abs(first.Radius - second.Radius) - 0.0000001 Then Return result
                Dim along = (d * d + first.Radius * first.Radius - second.Radius * second.Radius) / (2 * d)
                Dim high = Math.Sqrt(Math.Max(0.0, first.Radius * first.Radius - along * along))
                Dim middle = first.Center + along * apart.Unit()
                AddPair(result, middle, high, apart.Unit().Left())
            Else
                Dim straight = If(first.IsArc, second, first), round = If(first.IsArc, first, second)
                Dim u = (straight.B - straight.A).Unit()
                Dim foot = straight.A + (round.Center - straight.A).Dot(u) * u
                Dim gap = foot.DistanceTo(round.Center)
                If (straight.B - straight.A).Size < Tiny OrElse gap > round.Radius + 0.0000001 Then Return result
                AddPair(result, foot, Math.Sqrt(Math.Max(0.0, round.Radius * round.Radius - gap * gap)), u)
            End If
            Return result
        End Function

        Private Sub AddPair(result As List(Of DPoint), middle As DPoint, reach As Double, along As DPoint)
            If reach < 0.0000001 Then
                result.Add(middle)
            Else
                result.Add(middle + reach * along)
                result.Add(middle - reach * along)
            End If
        End Sub

        ''' <summary>Lõikepunktid, mis on mõlemal elemendil endal.</summary>
        Public Function Crossings(first As DraftCurve, second As DraftCurve, Optional tolerance As Double = 0.0001) As List(Of DPoint)
            Return SupportCrossings(first, second).Where(Function(p) first.Covers(p, tolerance) AndAlso second.Covers(p, tolerance)).ToList()
        End Function

        Public Function Closest(points As IEnumerable(Of DPoint), place As DPoint) As DPoint?
            Dim best As DPoint? = Nothing
            For Each p In points
                If Not best.HasValue OrElse p.DistanceTo(place) < best.Value.DistanceTo(place) Then best = p
            Next
            Return best
        End Function

        ''' <summary>
        ''' Lühendab või pikendab elementi kuni teise elemendi (või selle pikenduse) lõikepunktini. Alles jääb pool, millel klõpsati; kui
        ''' lõikepunkt on elemendist väljas, pikeneb lähem ots. Nothing, kui elemendid ei lõiku. Täisring saab lõikepunktist algavaks kaareks.
        ''' </summary>
        Public Function TrimTo(item As DraftCurve, pick As DPoint, reference As DraftCurve) As DraftCurve
            Dim found = Closest(SupportCrossings(item, reference), pick)
            If Not found.HasValue Then Return Nothing
            Return TrimAt(item, pick, found.Value)
        End Function

        Public Function TrimAt(item As DraftCurve, pick As DPoint, place As DPoint) As DraftCurve
            Dim t = item.Locate(place)
            If item.IsCircle Then Return Opening(item, place)
            If item.IsArc AndAlso t > 1 Then
                ' Kaare pikendus: lühemat teed pidi kas lõpust edasi või algusest tagasi.
                Dim full = DraftCurve.TwoPi / Math.Abs(item.Sweep)
                If t - 1 <= full - t Then Return item.Part(0, t)
                Return item.Part(t - full, 1)
            End If
            Dim inside = t > 0.0000001 AndAlso t < 1 - 0.0000001
            If inside Then
                Dim chosen = item.Locate(pick)
                If item.IsArc AndAlso chosen > 1 Then chosen = If(pick.DistanceTo(item.A) <= pick.DistanceTo(item.B), 0.0, 1.0)
                Return If(chosen <= t, item.Part(0, t), item.Part(t, 1))
            End If
            If t <= 0.0000001 Then Return item.Part(t, 1)
            Return item.Part(0, t)
        End Function

        ' Ring lahti selles punktis.
        Private Function Opening(item As DraftCurve, place As DPoint) As DraftCurve
            Dim result = DraftCurve.Arc(item.Center, item.Radius, (place - item.Center).Angle, item.Sweep)
            result.Opened = True
            Return result
        End Function

        ''' <summary>Element kaheks. Täisringist saab üks täiskaar, mis algab selles punktis.</summary>
        Public Function SplitAt(item As DraftCurve, place As DPoint) As List(Of DraftCurve)
            Dim result As New List(Of DraftCurve)
            If item.IsCircle Then
                result.Add(Opening(item, place))
                Return result
            End If
            Dim t = item.Locate(place)
            If t <= 0.0000001 OrElse t >= 1 - 0.0000001 Then
                result.Add(item)
                Return result
            End If
            result.Add(item.Part(0, t))
            result.Add(item.Part(t, 1))
            Return result
        End Function

        ''' <summary>Kaks samal sirgel või samal ringil olevat puutuvat elementi üheks. Nothing, kui neid ühendada ei saa.</summary>
        Public Function Combine(first As DraftCurve, second As DraftCurve, Optional tolerance As Double = 0.001) As DraftCurve
            If first.IsArc <> second.IsArc Then Return Nothing
            If Not first.IsArc Then
                Dim ends = New DPoint() {first.A, first.B, second.A, second.B}
                Dim u = If(first.Length >= second.Length, first.B - first.A, second.B - second.A)
                If u.Size < Tiny Then Return Nothing
                u = u.Unit()
                Dim base = If(first.Length >= second.Length, first.A, second.A)
                If ends.Any(Function(p) Math.Abs((p - base).Cross(u)) > tolerance) Then Return Nothing
                If Not Touch(first, second, tolerance) AndAlso Not Overlap(first, second, u, base) Then Return Nothing
                Dim ordered = ends.OrderBy(Function(p) (p - base).Dot(u)).ToArray()
                Dim joined = DraftCurve.Line(ordered(0), ordered(3))
                Return If((first.B - first.A).Dot(u) < 0, joined.Reversed(), joined)
            End If
            If first.Center.DistanceTo(second.Center) > tolerance OrElse Math.Abs(first.Radius - second.Radius) > tolerance Then Return Nothing
            If first.IsCircle OrElse second.IsCircle Then Return DraftCurve.Circle(first.Center, first.Radius)
            Dim left = If(first.Sweep >= 0, first, first.Reversed()), right = If(second.Sweep >= 0, second, second.Reversed())
            Dim joinA = left.B.DistanceTo(right.A) <= tolerance, joinB = right.B.DistanceTo(left.A) <= tolerance
            If joinA AndAlso joinB Then Return DraftCurve.Circle(first.Center, first.Radius)
            If joinA Then Return DraftCurve.Arc(left.Center, left.Radius, left.StartAngle, left.Sweep + right.Sweep)
            If joinB Then Return DraftCurve.Arc(left.Center, left.Radius, right.StartAngle, left.Sweep + right.Sweep)
            Return Nothing
        End Function

        Private Function Touch(first As DraftCurve, second As DraftCurve, tolerance As Double) As Boolean
            Return first.A.DistanceTo(second.A) <= tolerance OrElse first.A.DistanceTo(second.B) <= tolerance OrElse
                first.B.DistanceTo(second.A) <= tolerance OrElse first.B.DistanceTo(second.B) <= tolerance
        End Function

        Private Function Overlap(first As DraftCurve, second As DraftCurve, u As DPoint, base As DPoint) As Boolean
            Dim a0 = (first.A - base).Dot(u), a1 = (first.B - base).Dot(u), b0 = (second.A - base).Dot(u), b1 = (second.B - base).Dot(u)
            Return Math.Max(Math.Min(a0, a1), Math.Min(b0, b1)) <= Math.Min(Math.Max(a0, a1), Math.Max(b0, b1))
        End Function

        ' ---------- puutujad ----------

        ''' <summary>Puutepunkt ringil sirgele, mis läbib punkti p. Nothing, kui p on ringi sees.</summary>
        Public Function TangentPoint(round As DraftCurve, near As DPoint, p As DPoint) As DPoint?
            Dim apart = p - round.Center
            Dim d = apart.Size
            If d < round.Radius - 0.0000001 Then Return Nothing
            If d <= round.Radius + 0.0000001 Then Return p
            Dim open = Math.Acos(round.Radius / d)
            Dim points = {round.Center + DPoint.Polar(apart.Angle + open, round.Radius), round.Center + DPoint.Polar(apart.Angle - open, round.Radius)}
            Return Closest(points, near)
        End Function

        ''' <summary>Ühine puutuja kahele ringile: puutepunktid klõpsatud kohtade lähedal. Nothing, kui sellist ei ole.</summary>
        Public Function CommonTangent(first As DraftCurve, nearFirst As DPoint, second As DraftCurve, nearSecond As DPoint) As DraftCurve
            Dim best As DraftCurve = Nothing
            Dim bestValue = Double.MaxValue
            Dim apart = second.Center - first.Center
            Dim d = apart.Size
            If d < Tiny Then Return Nothing
            For Each side In {1.0, -1.0}
                For Each cross In {1.0, -1.0}
                    ' Normaal n: n·(c2-c1) = r1 - cross*r2 …  mõlemad puutepunktid on samal normaalil.
                    Dim cosine = (first.Radius - cross * second.Radius) / d
                    If Math.Abs(cosine) > 1 Then Continue For
                    Dim n = DPoint.Polar(apart.Angle + side * Math.Acos(cosine))
                    Dim a = first.Center + first.Radius * n, b = second.Center + (cross * second.Radius) * n
                    Dim value = a.DistanceTo(nearFirst) + b.DistanceTo(nearSecond)
                    If value < bestValue AndAlso a.DistanceTo(b) > Tiny Then
                        bestValue = value
                        best = DraftCurve.Line(a, b)
                    End If
                Next
            Next
            Return best
        End Function

        ' ---------- ringid ----------

        ''' <summary>Ring läbi kolme punkti. Nothing, kui punktid on ühel sirgel.</summary>
        Public Function CircleThrough(p1 As DPoint, p2 As DPoint, p3 As DPoint) As DraftCurve
            Dim u = p2 - p1, v = p3 - p1
            Dim area = 2 * u.Cross(v)
            If Math.Abs(area) < 0.000000001 * Math.Max(0.000001, u.Size * v.Size) Then Return Nothing
            Dim uu = u.Dot(u), vv = v.Dot(v)
            Dim center = p1 + New DPoint((v.Y * uu - u.Y * vv) / area, (u.X * vv - v.X * uu) / area)
            Return DraftCurve.Circle(center, center.DistanceTo(p1))
        End Function

        ''' <summary>Kaar alguspunktist lõpp-punkti läbi kolmanda punkti (alati vastupäeva, nagu tema 2D CAD-is). Sirgel olevate punktide korral Nothing.</summary>
        Public Function ArcThrough(first As DPoint, last As DPoint, via As DPoint) As DraftCurve
            Dim round = CircleThrough(first, last, via)
            If round Is Nothing Then Return Nothing
            Dim candidate = DraftCurve.ArcBetween(round.Center, first, last, True)
            If candidate.Locate(via) <= 1 Then Return candidate
            Return DraftCurve.ArcBetween(round.Center, last, first, True)
        End Function

        ''' <summary>Kaks ringi läbi kahe punkti antud raadiusega; kohale side lähem. Nothing, kui raadius on liiga väike.</summary>
        Public Function CircleTwoPoints(p1 As DPoint, p2 As DPoint, radius As Double, side As DPoint) As DraftCurve
            Dim half = p1.DistanceTo(p2) / 2
            If half < Tiny OrElse radius < half - 0.0000001 Then Return Nothing
            Dim middle = 0.5 * (p1 + p2)
            Dim n = (p2 - p1).Unit().Left()
            Dim high = Math.Sqrt(Math.Max(0.0, radius * radius - half * half))
            Dim chosen = Closest({middle + high * n, middle - high * n}, side)
            Return DraftCurve.Circle(chosen.Value, radius)
        End Function

        ''' <summary>Tingimus ringile: läbib punkti või puudutab elementi klõpsatud koha juures.</summary>
        Public NotInheritable Class CircleRule
            Public Property Through As DPoint
            Public Property Touches As DraftCurve

            Public Shared Function Pass(p As DPoint) As CircleRule
                Return New CircleRule With {.Through = p}
            End Function

            Public Shared Function Tangent(item As DraftCurve, near As DPoint) As CircleRule
                Return New CircleRule With {.Touches = item, .Through = near}
            End Function

            ' Tingimuse viga ja selle tuletised (keskpunkt x, y ja raadius). side: kummal pool sirget või ringi sees/väljas.
            Friend Sub Weigh(cx As Double, cy As Double, r As Double, side As Double, ByRef miss As Double, slope As Double())
                Dim c = New DPoint(cx, cy)
                If Touches Is Nothing Then
                    Dim away = c - Through
                    Dim d = Math.Max(away.Size, 0.000000000001)
                    miss = d - r
                    slope(0) = away.X / d : slope(1) = away.Y / d : slope(2) = -1
                ElseIf Not Touches.IsArc Then
                    Dim n = (Touches.B - Touches.A).Unit().Left()
                    miss = (c - Touches.A).Dot(n) - side * r
                    slope(0) = n.X : slope(1) = n.Y : slope(2) = -side
                Else
                    Dim away = c - Touches.Center
                    Dim d = Math.Max(away.Size, 0.000000000001)
                    ' side = 1: väljast puutuv, -1: üks teise sees. Seest puutumisel kumb iganes suurem.
                    If side > 0 Then
                        miss = d - (Touches.Radius + r)
                        slope(0) = away.X / d : slope(1) = away.Y / d : slope(2) = -1
                    Else
                        Dim bigger = If(r >= Touches.Radius, 1.0, -1.0)
                        miss = d - bigger * (r - Touches.Radius)
                        slope(0) = away.X / d : slope(1) = away.Y / d : slope(2) = -bigger
                    End If
                End If
            End Sub

            ''' <summary>Kus ring seda tingimust puudutab.</summary>
            Friend Function ContactOn(round As DraftCurve) As DPoint
                If Touches Is Nothing Then Return Through
                If Not Touches.IsArc Then Return Touches.At(Touches.Locate(round.Center))
                Dim direction = (round.Center - Touches.Center).Unit()
                Dim outside = Touches.Center + Touches.Radius * direction, inside = Touches.Center - Touches.Radius * direction
                Return If(Math.Abs(outside.DistanceTo(round.Center) - round.Radius) <= Math.Abs(inside.DistanceTo(round.Center) - round.Radius), outside, inside)
            End Function
        End Class

        ''' <summary>
        ''' Ring, mis täidab kolm tingimust (punktid ja puutujad suvalises segus), või kaks tingimust ja etteantud raadius.
        ''' Lahend otsitakse klõpsatud kohtadest alates; mitme võimaliku ringi seast jääb see, mille puutepunktid on klõpsudele lähemal.
        ''' </summary>
        Public Function CircleByRules(rules As IList(Of CircleRule), Optional fixedRadius As Double = 0) As DraftCurve
            Dim places = rules.Select(Function(rule) rule.Through).ToList()
            Dim starts As New List(Of DPoint)
            Dim centroid = New DPoint(places.Average(Function(p) p.X), places.Average(Function(p) p.Y))
            starts.Add(centroid)
            If places.Count >= 3 Then
                Dim first = CircleThrough(places(0), places(1), places(2))
                If first IsNot Nothing AndAlso first.Radius < 1000000.0 Then starts.Add(first.Center)
            End If
            Dim spread = Math.Max(0.001, places.Max(Function(p) p.DistanceTo(centroid)))
            If fixedRadius > 0 Then spread = Math.Max(spread, fixedRadius)
            For turn = 0 To 7
                starts.Add(centroid + DPoint.Polar(turn * Math.PI / 4, spread * 0.8))
            Next
            Dim best As DraftCurve = Nothing
            Dim bestValue = Double.MaxValue
            For Each start In starts
                For pattern = 0 To (1 << rules.Count) - 1
                    Dim found = Solve(rules, pattern, start, If(fixedRadius > 0, fixedRadius, Math.Max(0.001, places.Average(Function(p) p.DistanceTo(start)))), fixedRadius > 0)
                    If found Is Nothing Then Continue For
                    Dim value = 0.0
                    For index = 0 To rules.Count - 1
                        value += rules(index).ContactOn(found).DistanceTo(rules(index).Through)
                    Next
                    If value < bestValue - 0.0000001 Then
                        bestValue = value
                        best = found
                    End If
                Next
            Next
            Return best
        End Function

        Private Function Solve(rules As IList(Of CircleRule), pattern As Integer, start As DPoint, radius As Double, fixedRadius As Boolean) As DraftCurve
            Dim x = start.X, y = start.Y, r = radius
            Dim unknowns = If(fixedRadius, 2, 3)
            If rules.Count <> unknowns Then Return Nothing
            Dim slope(2) As Double
            Dim row(unknowns - 1, unknowns) As Double
            Dim scale = 1.0
            For round = 1 To 60
                Dim worst = 0.0
                For index = 0 To unknowns - 1
                    Dim miss As Double
                    rules(index).Weigh(x, y, r, If((pattern >> index And 1) = 0, 1.0, -1.0), miss, slope)
                    worst = Math.Max(worst, Math.Abs(miss))
                    For column = 0 To unknowns - 1
                        row(index, column) = slope(column)
                    Next
                    row(index, unknowns) = -miss
                Next
                scale = Math.Max(1.0, Math.Max(Math.Abs(r), Math.Max(Math.Abs(x), Math.Abs(y))))
                ' Täpselt puutuv lahend (kaks lahendit ühes kohas) läheneb aeglaselt: otsitakse nii kaugele, kui arvutäpsus lubab.
                If worst < 0.0000000000001 * scale OrElse (round = 60 AndAlso worst < 0.00000001 * scale) Then
                    If r <= 0.000001 OrElse r > 10000000.0 Then Return Nothing
                    Return DraftCurve.Circle(New DPoint(x, y), r)
                End If
                Dim answer = Gauss(row, unknowns)
                If answer Is Nothing Then Return If(worst < 0.00000001 * scale AndAlso r > 0.000001 AndAlso r < 10000000.0, DraftCurve.Circle(New DPoint(x, y), r), Nothing)
                Dim size = Math.Sqrt(answer.Sum(Function(value) value * value))
                Dim limit = 4 * Math.Max(Math.Abs(r), 1.0)
                Dim pace = If(size > limit, limit / size, 1.0)
                x += pace * answer(0)
                y += pace * answer(1)
                If Not fixedRadius Then
                    Dim wanted = r + pace * answer(2)
                    r = If(wanted <= 0, r / 4, wanted)
                End If
                If Not Double.IsFinite(x) OrElse Not Double.IsFinite(y) OrElse Not Double.IsFinite(r) Then Return Nothing
            Next
            Return Nothing
        End Function

        Private Function Gauss(row As Double(,), size As Integer) As Double()
            For pivot = 0 To size - 1
                Dim best = pivot
                For index = pivot + 1 To size - 1
                    If Math.Abs(row(index, pivot)) > Math.Abs(row(best, pivot)) Then best = index
                Next
                If Math.Abs(row(best, pivot)) < 0.000000000001 Then Return Nothing
                If best <> pivot Then
                    For column = pivot To size
                        Dim keep = row(pivot, column)
                        row(pivot, column) = row(best, column)
                        row(best, column) = keep
                    Next
                End If
                For index = 0 To size - 1
                    If index = pivot Then Continue For
                    Dim factor = row(index, pivot) / row(pivot, pivot)
                    If factor = 0 Then Continue For
                    For column = pivot To size
                        row(index, column) -= factor * row(pivot, column)
                    Next
                Next
            Next
            Dim answer(size - 1) As Double
            For index = 0 To size - 1
                answer(index) = row(index, size) / row(index, index)
            Next
            Return answer
        End Function

        ''' <summary>Kaar, mis jätkab puutujana suunda heading punktist first punkti last. Sirgel edasi minnes Nothing.</summary>
        Public Function TangentArc(first As DPoint, heading As DPoint, last As DPoint) As DraftCurve
            Dim chord = last - first
            Dim n = heading.Unit().Left()
            Dim high = chord.Dot(n)
            If chord.Size < Tiny OrElse Math.Abs(high) < 0.0000001 * chord.Size Then Return Nothing
            Dim r = chord.Dot(chord) / (2 * high)
            Return DraftCurve.ArcBetween(first + r * n, first, last, r > 0)
        End Function

        ' ---------- venitamine ----------

        ''' <summary>Venitamine: raami sisse jäävad otspunktid nihkuvad. Kaar hoiab oma kesknurga; ring nihkub, kui keskpunkt on raamis.</summary>
        Public Function Stretch(item As DraftCurve, inside As Func(Of DPoint, Boolean), by As DPoint) As DraftCurve
            If item.IsCircle Then Return If(inside(item.Center), item.Moved(DraftMove.Shift(by)), item)
            Dim first = inside(item.A), last = inside(item.B)
            If Not first AndAlso Not last Then Return item
            If first AndAlso last Then Return item.Moved(DraftMove.Shift(by))
            Dim a = If(first, item.A + by, item.A), b = If(last, item.B + by, item.B)
            If Not item.IsArc Then Return DraftCurve.Line(a, b)
            Dim half = a.DistanceTo(b) / 2
            Dim sine = Math.Sin(Math.Abs(item.Sweep) / 2)
            If half < Tiny OrElse sine < 0.000001 Then Return item
            Dim r = half / sine
            Dim middle = 0.5 * (a + b)
            Dim high = r * Math.Cos(Math.Abs(item.Sweep) / 2)
            Dim n = (b - a).Unit().Left()
            Dim center = middle + (If(item.Sweep >= 0, 1.0, -1.0) * high) * n
            Return DraftCurve.ArcBetween(center, a, b, item.Sweep >= 0)
        End Function
    End Module
End Namespace
