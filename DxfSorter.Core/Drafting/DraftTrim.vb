' 1.39.0 (Jüri 25.12.2026: "see trimmimine võiks töötada nagu AutoCAD-il, vajadusel ava minu arvutis ja vaata, kuidas seal töötab"):
' tema AutoCAD LT 2023 käsk TRIM kiires režiimis, seal läbi proovitud. Kõik jooned on lõikeservad; klõpsatud elemendist kaob osa, mis on
' klõpsatud koha kahe lähima lõikumise (või otsa) vahel. Kui element millegagi ei lõiku, kaob see tervikuna. Pikendamine (Shift):
' klõpsatud poole ots läheb järgmise jooneni.
Namespace Drafting

    ''' <summary>Mis elemendist kaob ja mis alles jääb.</summary>
    Public NotInheritable Class TrimCut
        Public Property Removed As DraftCurve
        Public Property Kept As New List(Of DraftCurve)
        ''' <summary>Lõikumisi ei ole: kaob terve element.</summary>
        Public ReadOnly Property Whole As Boolean
            Get
                Return Kept.Count = 0
            End Get
        End Property
    End Class

    ' Klass, mitte Module: Module'i avalikud nimed (Cut, Reach …) oleksid nähtavad kogu tuumas ja varjaksid kohalikke nimesid.
    Public NotInheritable Class DraftTrim
        Private Sub New()
        End Sub

        Private Const Tolerance As Double = 0.0001
        ''' <summary>Nii lühikesi jääke elementidest alles ei jäeta (mm).</summary>
        Private Const Crumb As Double = 0.01
        ''' <summary>Puutuja võib joonisel olla nii palju mööda või sees (mm): see on puutepunkt, mitte kaks lõikumist ega möödaminek.</summary>
        Private Const TouchGap As Double = 0.001

        ' Puutepunkt kahe elemendi kandvatel joontel; Nothing, kui need ei puutu.
        Private Shared Function TouchPlace(item As DraftCurve, edge As DraftCurve, ByRef radius As Double) As DPoint?
            If item.IsArc AndAlso edge.IsArc Then
                Dim apart = edge.Center - item.Center
                Dim d = apart.Size
                If d < TouchGap Then Return Nothing
                radius = Math.Min(item.Radius, edge.Radius)
                If Math.Abs(d - item.Radius - edge.Radius) < TouchGap Then Return item.Center + item.Radius * apart.Unit()
                If Math.Abs(d - Math.Abs(item.Radius - edge.Radius)) >= TouchGap Then Return Nothing
                ' Seest puutuv: suurema ringi keskpunktist läbi väiksema keskpunkti.
                If item.Radius >= edge.Radius Then Return item.Center + item.Radius * apart.Unit()
                radius = item.Radius
                Return item.Center - item.Radius * apart.Unit()
            End If
            If Not item.IsArc AndAlso Not edge.IsArc Then Return Nothing
            Dim straight = If(item.IsArc, edge, item), round = If(item.IsArc, item, edge)
            If straight.Length < Crumb Then Return Nothing
            Dim u = straight.Heading(0)
            Dim foot = straight.A + (round.Center - straight.A).Dot(u) * u
            Dim gap = foot.DistanceTo(round.Center)
            If Math.Abs(gap - round.Radius) >= TouchGap OrElse gap < TouchGap Then Return Nothing
            radius = round.Radius
            Return If(item.IsArc, round.Center + round.Radius * (foot - round.Center).Unit(), foot)
        End Function

        ' Kohad, kus lõikeserv elementi lõikab või puudutab.
        Private Shared Function Meetings(item As DraftCurve, edge As DraftCurve) As List(Of DPoint)
            Dim radius = 0.0
            Dim touch = TouchPlace(item, edge, radius)
            If Not touch.HasValue Then Return DraftGeometry.Crossings(item, edge, Tolerance)
            ' Nii kaugele puutepunktist võib ligikaudse puutuja tegelik ots sattuda.
            Dim slack = Math.Sqrt(2 * radius * TouchGap) + TouchGap
            Dim result As New List(Of DPoint)
            Dim place = touch.Value
            If Not edge.IsCircle AndAlso Not edge.Endless Then
                Dim near = If(edge.A.DistanceTo(place) <= edge.B.DistanceTo(place), edge.A, edge.B)
                If near.DistanceTo(place) <= slack Then
                    ' Ühine ots (ümardus läheb sirgeks üle) ei ole lõikumine.
                    If Not item.IsCircle AndAlso (item.A.DistanceTo(near) <= Crumb OrElse item.B.DistanceTo(near) <= Crumb) Then Return result
                    place = item.At(item.Locate(near))
                End If
            End If
            If edge.Covers(place, 2 * TouchGap) AndAlso item.Covers(place, 2 * TouchGap) Then result.Add(place)
            Return result
        End Function

        ''' <summary>Kohad elemendil (0 … 1), kus mõni lõikeserv seda lõikab või puudutab; otsad ise ei loe.</summary>
        Private Shared Function Places(item As DraftCurve, edges As IEnumerable(Of DraftCurve)) As List(Of Double)
            Dim least = Crumb / Math.Max(item.Length, Crumb)
            Dim result As New List(Of Double)
            Dim box = item.Outline(Math.PI / 8)
            Dim room = TouchGap + If(item.IsArc, item.Radius * 0.02, 0)
            Dim left = box.Min(Function(p) p.X) - room, right = box.Max(Function(p) p.X) + room, bottom = box.Min(Function(p) p.Y) - room, top = box.Max(Function(p) p.Y) + room
            For Each edge In edges
                If Apart(edge, left, right, bottom, top) Then Continue For
                For Each spot In Meetings(item, edge)
                    Dim t = item.Locate(spot)
                    If Not item.IsCircle AndAlso (t <= least OrElse t >= 1 - least) Then Continue For
                    If Not result.Any(Function(known) Math.Abs(known - t) < least) Then result.Add(t)
                Next
            Next
            result.Sort()
            Return result
        End Function

        ' Kiire väljasõelumine: element on tervikuna ristkülikust väljas.
        Private Shared Function Apart(edge As DraftCurve, left As Double, right As Double, bottom As Double, top As Double) As Boolean
            If edge.Endless Then Return False
            If edge.IsArc Then Return edge.Center.X + edge.Radius < left OrElse edge.Center.X - edge.Radius > right OrElse edge.Center.Y + edge.Radius < bottom OrElse edge.Center.Y - edge.Radius > top
            Return Math.Max(edge.A.X, edge.B.X) < left OrElse Math.Min(edge.A.X, edge.B.X) > right OrElse Math.Max(edge.A.Y, edge.B.Y) < bottom OrElse Math.Min(edge.A.Y, edge.B.Y) > top
        End Function

        Private Shared Function PickedPlace(item As DraftCurve, pick As DPoint) As Double
            Dim t = item.Locate(pick)
            If item.IsArc AndAlso t > 1 Then t = If(pick.DistanceTo(item.A) <= pick.DistanceTo(item.B), 0.0, 1.0)
            Return Math.Max(0.0, Math.Min(1.0, t))
        End Function

        ''' <summary>Klõpsatud osa eemaldamine. edges ei tohi sisaldada elementi ennast.</summary>
        Public Shared Function Cut(item As DraftCurve, pick As DPoint, edges As IEnumerable(Of DraftCurve)) As TrimCut
            Dim found = Places(item, edges)
            Dim t = PickedPlace(item, pick)
            If item.IsCircle Then
                ' Ringi saab lõigata ainult siis, kui seda lõigatakse vähemalt kahes kohas.
                If found.Count < 2 Then Return New TrimCut With {.Removed = item}
                Dim before = found.Where(Function(place) place <= t).DefaultIfEmpty(found(found.Count - 1) - 1).Max()
                Dim after = found.Where(Function(place) place > t).DefaultIfEmpty(found(0) + 1).Min()
                Return New TrimCut With {.Removed = item.Part(before, after), .Kept = New List(Of DraftCurve) From {item.Part(after, before + 1)}}
            End If
            Dim lower = found.Where(Function(place) place <= t).DefaultIfEmpty(0.0).Max()
            Dim upper = found.Where(Function(place) place > t).DefaultIfEmpty(1.0).Min()
            Dim result As New TrimCut With {.Removed = If(lower = 0.0 AndAlso upper = 1.0, item, item.Part(lower, upper))}
            If lower > 0 Then result.Kept.Add(item.Part(0, lower))
            If upper < 1 Then result.Kept.Add(item.Part(upper, 1))
            Return result
        End Function

        ''' <summary>
        ''' Pikendab klõpsatud poole otsa järgmise jooneni. Nothing: selles suunas ei ole midagi või elemendil ei ole otsi.
        ''' Added = juurde tulev osa (eelvaate jaoks).
        ''' </summary>
        Public Shared Function Reach(item As DraftCurve, pick As DPoint, edges As IEnumerable(Of DraftCurve), ByRef added As DraftCurve) As DraftCurve
            added = Nothing
            If item.IsCircle OrElse item.Endless OrElse item.Length < Tolerance Then Return Nothing
            Dim least = Tolerance / item.Length
            Dim atEnd = PickedPlace(item, pick) >= 0.5
            Dim full = If(item.IsArc, DraftCurve.TwoPi / Math.Abs(item.Sweep), 0.0)
            Dim best = Double.MaxValue
            For Each edge In edges
                For Each spot In DraftGeometry.SupportCrossings(item, edge)
                    If Not edge.Covers(spot, Tolerance) Then Continue For
                    Dim t = item.Locate(spot)
                    Dim beyond As Double
                    If item.IsArc Then
                        If t <= 1 + least Then Continue For
                        beyond = If(atEnd, t - 1, full - t)
                    Else
                        beyond = If(atEnd, t - 1, -t)
                    End If
                    If beyond > least AndAlso beyond < best Then best = beyond
                Next
            Next
            If best = Double.MaxValue Then Return Nothing
            added = If(atEnd, item.Part(1, 1 + best), item.Part(-best, 0))
            Return If(atEnd, item.Part(0, 1 + best), item.Part(-best, 1))
        End Function

        ''' <summary>Kohad, kus lõikejoon (hiirega tõmmatud murdjoon) elementi läbib.</summary>
        Public Shared Function Struck(item As DraftCurve, fence As IList(Of DPoint)) As List(Of DPoint)
            Dim result As New List(Of DPoint)
            For index = 1 To fence.Count - 1
                If fence(index - 1).DistanceTo(fence(index)) < 0.000000001 Then Continue For
                For Each spot In DraftGeometry.Crossings(DraftCurve.Line(fence(index - 1), fence(index)), item, Tolerance)
                    If Not result.Any(Function(known) known.DistanceTo(spot) < Tolerance) Then result.Add(spot)
                Next
            Next
            Return result
        End Function

        ''' <summary>
        ''' Kõik osad, mida lõikejoon läbib, korraga ära: lõikumised loetakse algsest joonisest. Nothing: lõikejoon elementi ei läbi.
        ''' </summary>
        Public Shared Function CutAll(item As DraftCurve, struckAt As IEnumerable(Of DPoint), edges As IList(Of DraftCurve)) As TrimCut
            Dim places = struckAt.ToList()
            If places.Count = 0 Then Return Nothing
            Dim left As New List(Of DraftCurve) From {item}
            Dim last As TrimCut = Nothing
            For Each spot In places
                Dim at = spot
                Dim index = left.FindIndex(Function(piece) piece.Covers(at, Tolerance))
                ' See osa läks juba eelmise läbimisega.
                If index < 0 Then Continue For
                last = Cut(left(index), spot, edges)
                left.RemoveAt(index)
                left.InsertRange(index, last.Kept)
            Next
            Return New TrimCut With {.Removed = last.Removed, .Kept = left}
        End Function
    End Class
End Namespace
