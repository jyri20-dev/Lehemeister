' 1.37.0: nurgad ja sälgud. Mõõdud ja kuju on samad mis tema 2D CAD-is (seal päriselt läbi proovitud 25.12.2026):
'   nurga väljalõige A × B  esimeselt klõpsatud elemendilt läheb ära A, teiselt B; soovi korral vabastusring sisenurgas
'   faas a × b               a mööda esimest, b mööda teist elementi
'   leevendus                kaar läbimõõduga d, keskpunkt nurgas
'   sälk serval              ristkülik (kõrgus, laius) või kolmnurk (kõrgus, tipunurk), keskkoht klõpsatud kohas
Namespace Drafting

    ''' <summary>Nurga töötluse tulemus: mis jääb kahest elemendist järele ja mis tuleb juurde. Problem on tühi, kui kõik õnnestus.</summary>
    Public NotInheritable Class CornerResult
        Public Property First As DraftCurve
        Public Property Second As DraftCurve
        Public ReadOnly Property Added As New List(Of DraftCurve)
        Public Property Vertex As DPoint
        Public Property Problem As String = ""

        Friend Shared Function Failed(text As String) As CornerResult
            Return New CornerResult With {.Problem = text}
        End Function
    End Class

    Public Module DraftCorners
        Private Const Tiny As Double = 0.000001

        ''' <summary>
        ''' Nurk kahe elemendi vahel: elemendid lühendatakse või pikendatakse lõikepunktini (alles jääb klõpsatud pool) ja pööratakse nii,
        ''' et mõlemad algavad nurgast. Problem, kui elemendid ei lõiku.
        ''' </summary>
        Public Function FindCorner(first As DraftCurve, pickFirst As DPoint, second As DraftCurve, pickSecond As DPoint) As CornerResult
            Dim middle = 0.5 * (pickFirst + pickSecond)
            Dim place As DPoint? = Nothing
            ' Ühine otspunkt on alati nurk; muidu lähim lõikepunkt.
            Dim shared1 = New DPoint() {first.A, first.B}.Where(Function(p) (Not first.IsCircle) AndAlso (Not second.IsCircle) AndAlso
                Math.Min(p.DistanceTo(second.A), p.DistanceTo(second.B)) < 0.001)
            place = DraftGeometry.Closest(shared1, middle)
            If Not place.HasValue Then place = DraftGeometry.Closest(DraftGeometry.SupportCrossings(first, second), middle)
            If Not place.HasValue Then Return CornerResult.Failed("Elemendid ei lõiku: nurka ei ole.")
            Dim result As New CornerResult With {.Vertex = place.Value}
            result.First = FromVertex(first, pickFirst, place.Value)
            result.Second = FromVertex(second, pickSecond, place.Value)
            If result.First Is Nothing OrElse result.Second Is Nothing OrElse result.First.Length < Tiny OrElse result.Second.Length < Tiny Then
                Return CornerResult.Failed("Nurgast ei jää elemendist midagi järele.")
            End If
            Return result
        End Function

        Private Function FromVertex(item As DraftCurve, pick As DPoint, vertex As DPoint) As DraftCurve
            Dim kept = item
            ' Juba nurgas lõppevat elementi ei muudeta (ümardusviga ei tohi seda nihutada).
            If item.IsCircle OrElse (item.A.DistanceTo(vertex) > Tiny AndAlso item.B.DistanceTo(vertex) > Tiny) Then kept = DraftGeometry.TrimAt(item, pick, vertex)
            If kept.IsCircle OrElse kept.Opened Then
                ' Täiskaar algab ja lõpeb nurgas: pool, kus klõpsati, algab nurgast.
                Return If(kept.Locate(pick) <= 0.5, kept, kept.Reversed())
            End If
            Return If(kept.A.DistanceTo(vertex) <= kept.B.DistanceTo(vertex), kept, kept.Reversed())
        End Function

        ' Koht elemendil, mis on nurgast distance mm kaugusel mööda elementi.
        Private Function Along(item As DraftCurve, distance As Double) As Double
            Return distance / item.Length
        End Function

        ''' <summary>
        ''' Nurga taastamine pärast ümarduse, faasi või sälgu kustutamist: naabrid (nende vabad otsad on tipFirst ja tipSecond) pikenevad
        ''' oma lõikepunktini. Kui mõlemad on samal sirgel või ringil (sälk serval), saab neist üks element: siis on Second tühi.
        ''' </summary>
        Public Function Restore(first As DraftCurve, tipFirst As DPoint, second As DraftCurve, tipSecond As DPoint) As CornerResult
            Dim from = If(first.A.DistanceTo(tipFirst) <= first.B.DistanceTo(tipFirst), first.Reversed(), first)
            Dim into = If(second.A.DistanceTo(tipSecond) <= second.B.DistanceTo(tipSecond), second, second.Reversed())
            If from.IsArc AndAlso into.IsArc AndAlso from.Center.DistanceTo(into.Center) < 0.001 AndAlso Math.Abs(from.Radius - into.Radius) < 0.001 Then
                If from.B.DistanceTo(into.A) < Tiny Then Return CornerResult.Failed("Elemendid ei lõiku: nurka ei ole.")
                Return New CornerResult With {.First = DraftCurve.ArcBetween(from.Center, from.A, into.B, from.Sweep >= 0), .Vertex = 0.5 * (tipFirst + tipSecond)}
            End If
            If Not from.IsArc AndAlso Not into.IsArc Then
                Dim u = (from.B - from.A).Unit()
                If Math.Abs((into.A - from.A).Cross(u)) < 0.001 AndAlso Math.Abs((into.B - from.A).Cross(u)) < 0.001 Then
                    If (into.B - into.A).Dot(u) <= 0 OrElse (into.A - from.B).Dot(u) < -0.001 Then Return CornerResult.Failed("Elemendid ei lõiku: nurka ei ole.")
                    Return New CornerResult With {.First = DraftCurve.Line(from.A, into.B), .Vertex = 0.5 * (tipFirst + tipSecond)}
                End If
            End If
            Dim best As CornerResult = Nothing
            Dim bestValue = Double.MaxValue
            For Each place In DraftGeometry.SupportCrossings(from, into)
                Dim one = Longer(from, place), two = Longer(into.Reversed(), place)
                If one Is Nothing OrElse two Is Nothing Then Continue For
                Dim value = one.Length - from.Length + two.Length - into.Length
                If value >= bestValue Then Continue For
                bestValue = value
                best = New CornerResult With {.First = one, .Second = two.Reversed(), .Vertex = place}
            Next
            Return If(best, CornerResult.Failed("Elemendid ei lõiku: nurka ei ole."))
        End Function

        ' Element, mille lõpp pikeneb punktini. Nothing, kui punkt jääb lõpust tahapoole (element läheks lühemaks).
        Private Function Longer(item As DraftCurve, place As DPoint) As DraftCurve
            If Not item.IsArc Then
                Dim u = (item.B - item.A).Unit()
                If (place - item.B).Dot(u) < -0.001 Then Return Nothing
                Return DraftCurve.Line(item.A, place)
            End If
            Dim turn = (place - item.Center).Angle - item.StartAngle
            Dim wanted = If(item.Sweep >= 0, DraftCurve.Wrap(turn), -DraftCurve.Wrap(-turn))
            If Math.Abs(wanted) < Math.Abs(item.Sweep) - 0.001 / item.Radius Then Return Nothing
            Return DraftCurve.Arc(item.Center, item.Radius, item.StartAngle, wanted)
        End Function

        Private Function TooLong(item As DraftCurve, distance As Double) As Boolean
            Return distance > item.Length + Tiny
        End Function

        ''' <summary>Faas: a mööda esimest, b mööda teist elementi.</summary>
        Public Function Bevel(first As DraftCurve, pickFirst As DPoint, second As DraftCurve, pickSecond As DPoint, a As Double, b As Double) As CornerResult
            If a <= 0 OrElse b <= 0 Then Return CornerResult.Failed("Mõõt peab olema suurem kui 0.")
            Dim result = FindCorner(first, pickFirst, second, pickSecond)
            If result.Problem <> "" Then Return result
            If TooLong(result.First, a) OrElse TooLong(result.Second, b) Then Return CornerResult.Failed("Mõõt on elemendist pikem.")
            Dim t1 = Along(result.First, a), t2 = Along(result.Second, b)
            result.Added.Add(DraftCurve.Line(result.First.At(t1), result.Second.At(t2)))
            result.First = result.First.Part(t1, 1)
            result.Second = result.Second.Part(t2, 1)
            Return result
        End Function

        ''' <summary>Leevendus: kaar läbimõõduga d ümber nurga, nurk ise lõigatakse ära.</summary>
        Public Function Relief(first As DraftCurve, pickFirst As DPoint, second As DraftCurve, pickSecond As DPoint, diameter As Double) As CornerResult
            If diameter <= 0 Then Return CornerResult.Failed("Mõõt peab olema suurem kui 0.")
            Dim result = FindCorner(first, pickFirst, second, pickSecond)
            If result.Problem <> "" Then Return result
            Dim round = DraftCurve.Circle(result.Vertex, diameter / 2)
            Dim p1 = Meet(result.First, round), p2 = Meet(result.Second, round)
            If Not p1.HasValue OrElse Not p2.HasValue Then Return CornerResult.Failed("Mõõt on elemendist pikem.")
            Dim turn = DraftCurve.Wrap((p2.Value - result.Vertex).Angle - (p1.Value - result.Vertex).Angle)
            result.Added.Add(DraftCurve.ArcBetween(result.Vertex, p1.Value, p2.Value, turn <= Math.PI))
            result.First = result.First.Part(result.First.Locate(p1.Value), 1)
            result.Second = result.Second.Part(result.Second.Locate(p2.Value), 1)
            Return result
        End Function

        ' Esimene koht nurgast alates, kus element ringi lõikab.
        Private Function Meet(item As DraftCurve, round As DraftCurve) As DPoint?
            Dim best As DPoint? = Nothing
            Dim bestT = Double.MaxValue
            For Each p In DraftGeometry.SupportCrossings(item, round)
                Dim t = item.Locate(p)
                If t < -Tiny OrElse t > 1 + Tiny OrElse t >= bestT Then Continue For
                bestT = t
                best = p
            Next
            Return best
        End Function

        ''' <summary>Ümardus raadiusega r: kaar puudutab mõlemat elementi.</summary>
        Public Function Fillet(first As DraftCurve, pickFirst As DPoint, second As DraftCurve, pickSecond As DPoint, radius As Double) As CornerResult
            If radius <= 0 Then Return CornerResult.Failed("Mõõt peab olema suurem kui 0.")
            Dim result = FindCorner(first, pickFirst, second, pickSecond)
            If result.Problem <> "" Then Return result
            Dim best As DraftCurve = Nothing
            Dim bestValue = Double.MaxValue
            Dim fits = False
            For Each s1 In {radius, -radius}
                For Each s2 In {radius, -radius}
                    Dim o1 = result.First.Offset(s1), o2 = result.Second.Offset(s2)
                    If o1 Is Nothing OrElse o2 Is Nothing Then Continue For
                    For Each center In DraftGeometry.SupportCrossings(o1, o2)
                        Dim t1 = result.First.Locate(center), t2 = result.Second.Locate(center)
                        If t1 <= Tiny / result.First.Length OrElse t2 <= Tiny / result.Second.Length Then Continue For
                        Dim touch1 = result.First.At(t1), touch2 = result.Second.At(t2)
                        If touch1.DistanceTo(touch2) < Tiny Then Continue For
                        Dim value = touch1.DistanceTo(result.Vertex) + touch2.DistanceTo(result.Vertex)
                        Dim suits = t1 <= 1 + Tiny AndAlso t2 <= 1 + Tiny
                        If (fits AndAlso Not suits) OrElse (fits = suits AndAlso value >= bestValue - Tiny) Then Continue For
                        bestValue = value
                        fits = suits
                        ' Kaar algab esimese elemendi suunas nurga poole: nii on üleminek sujuv.
                        Dim back = -1.0 * result.First.Heading(t1)
                        Dim ccw = (touch1 - center).Left().Dot(back) > 0
                        best = DraftCurve.ArcBetween(center, touch1, touch2, ccw)
                    Next
                Next
            Next
            If best Is Nothing Then Return CornerResult.Failed("Selle raadiusega ümardus siia ei mahu.")
            If Not fits Then Return CornerResult.Failed("Raadius on elemendist suurem.")
            result.First = result.First.Part(result.First.Locate(best.A), 1)
            result.Second = result.Second.Part(result.Second.Locate(best.B), 1)
            result.Added.Add(best)
            Return result
        End Function

        ''' <summary>Nurga väljalõige: a esimesel, b teisel elemendil; undercut on vabastusringi läbimõõt sisenurgas (0 = ilma).</summary>
        Public Function Notch(first As DraftCurve, pickFirst As DPoint, second As DraftCurve, pickSecond As DPoint, a As Double, b As Double, Optional undercut As Double = 0) As CornerResult
            If a <= 0 OrElse b <= 0 Then Return CornerResult.Failed("Mõõt peab olema suurem kui 0.")
            Dim result = FindCorner(first, pickFirst, second, pickSecond)
            If result.Problem <> "" Then Return result
            If TooLong(result.First, a) OrElse TooLong(result.Second, b) Then Return CornerResult.Failed("Mõõt on elemendist pikem.")
            If a > result.First.Length - Tiny OrElse b > result.Second.Length - Tiny Then Return CornerResult.Failed("Väljalõige võtaks kogu elemendi ära.")
            Dim t1 = Along(result.First, a), t2 = Along(result.Second, b)
            Dim p1 = result.First.At(t1), p2 = result.Second.At(t2)
            Dim inner = p1 + (p2 - result.Vertex)
            Dim path = Undercuts({p1, inner, p2}, undercut)
            If path Is Nothing Then Return CornerResult.Failed("Vabastusring on sälgu jaoks liiga suur.")
            result.Added.AddRange(path)
            result.First = result.First.Part(t1, 1)
            result.Second = result.Second.Part(t2, 1)
            Return result
        End Function

        ''' <summary>
        ''' Murdjoon läbi punktide; igas sisemises tipus on soovi korral ring läbimõõduga undercut, millest jääb alles sälgust väljapoole
        ''' (materjali sisse) jääv kaar. Nothing, kui ring ei mahu.
        ''' </summary>
        Private Function Undercuts(points As DPoint(), undercut As Double) As List(Of DraftCurve)
            Dim result As New List(Of DraftCurve)
            Dim r = undercut / 2
            Dim from = points(0)
            For index = 1 To points.Length - 1
                Dim corner = points(index)
                Dim last = index = points.Length - 1
                If last OrElse r <= 0 Then
                    result.Add(DraftCurve.Line(from, corner))
                    from = corner
                    Continue For
                End If
                If r > from.DistanceTo(corner) - Tiny OrElse r > corner.DistanceTo(points(index + 1)) - Tiny Then Return Nothing
                Dim inTo = corner + r * (from - corner).Unit(), outOf = corner + r * (points(index + 1) - corner).Unit()
                result.Add(DraftCurve.Line(from, inTo))
                Dim turn = DraftCurve.Wrap((outOf - corner).Angle - (inTo - corner).Angle)
                result.Add(DraftCurve.ArcBetween(corner, inTo, outOf, turn > Math.PI))
                from = outOf
            Next
            Return result
        End Function

        ''' <summary>Sälk elemendi serval. Tulemuses First ja Second on elemendi allesjäänud osad (täisringil ainult First).</summary>
        Private Function CutSide(item As DraftCurve, center As DPoint, inward As DPoint, halfWidth As Double, outline As Func(Of DPoint, DPoint, DPoint, DPoint()), undercut As Double) As CornerResult
            Dim place = item.Locate(center)
            If Not item.IsCircle AndAlso (place < -Tiny OrElse place > 1 + Tiny) Then Return CornerResult.Failed("Sälgu keskkoht ei ole elemendil.")
            Dim m = item.At(place)
            Dim round As List(Of DPoint)
            Dim p1, p2 As DPoint
            If item.IsArc Then
                If halfWidth >= item.Radius Then Return CornerResult.Failed("Sälk on elemendist laiem.")
                ' Kaarel mõõdetakse laius kõõluna.
                Dim open = Math.Asin(halfWidth / item.Radius) / Math.Abs(item.Sweep)
                If Not item.IsCircle AndAlso (place - open < Tiny OrElse place + open > 1 - Tiny) Then Return CornerResult.Failed(If(2 * open >= 1, "Sälk on elemendist laiem.", "Sälk ulatub elemendi otsani: tee see nurga väljalõikega."))
                p1 = item.At(place - open)
                p2 = item.At(place + open)
                round = New List(Of DPoint) From {p1, p2}
            Else
                Dim open = halfWidth / item.Length
                If place - open < Tiny OrElse place + open > 1 - Tiny Then Return CornerResult.Failed(If(2 * open >= 1, "Sälk on elemendist laiem.", "Sälk ulatub elemendi otsani: tee see nurga väljalõikega."))
                p1 = item.At(place - open)
                p2 = item.At(place + open)
            End If
            Dim result As New CornerResult With {.Vertex = m}
            Dim path = Undercuts(outline(p1, m, p2), undercut)
            If path Is Nothing Then Return CornerResult.Failed("Vabastusring on sälgu jaoks liiga suur.")
            result.Added.AddRange(path)
            If item.IsCircle Then
                result.First = DraftCurve.ArcBetween(item.Center, p2, p1, item.Sweep >= 0)
            Else
                Dim head = item.Part(0, item.Locate(p1)), tail = item.Part(item.Locate(p2), 1)
                If head.Length > Tiny Then result.First = head
                If tail.Length > Tiny AndAlso item.Locate(p2) < 1 Then result.Second = tail
            End If
            Return result
        End Function

        ''' <summary>Ristkülikusälk serval: kõrgus sissepoole, laius mööda elementi; inward näitab, kummale poole.</summary>
        Public Function SideNotch(item As DraftCurve, center As DPoint, inward As DPoint, height As Double, width As Double, Optional undercut As Double = 0) As CornerResult
            If height <= 0 OrElse width <= 0 Then Return CornerResult.Failed("Mõõt peab olema suurem kui 0.")
            Dim n = Side(item, center, inward)
            Return CutSide(item, center, n, width / 2, Function(p1, m, p2) {p1, p1 + height * n, p2 + height * n, p2}, undercut)
        End Function

        ''' <summary>Kolmnurksälk serval: kõrgus sissepoole ja tipunurk kraadides.</summary>
        Public Function TriangleNotch(item As DraftCurve, center As DPoint, inward As DPoint, height As Double, degrees As Double, Optional undercut As Double = 0) As CornerResult
            If height <= 0 OrElse degrees <= 0 OrElse degrees >= 180 Then Return CornerResult.Failed("Kõrgus peab olema üle 0 ja nurk 0 ja 180 kraadi vahel.")
            Dim n = Side(item, center, inward)
            Return CutSide(item, center, n, height * Math.Tan(degrees * Math.PI / 360), Function(p1, m, p2) {p1, m + height * n, p2}, undercut)
        End Function

        ' Elemendi normaal klõpsatud kohas, suunatud punkti inward poole.
        Private Function Side(item As DraftCurve, center As DPoint, inward As DPoint) As DPoint
            Dim t = item.Locate(center)
            Dim n = item.Heading(t).Left()
            Return If((inward - item.At(t)).Dot(n) < 0, -1.0 * n, n)
        End Function
    End Module
End Namespace
