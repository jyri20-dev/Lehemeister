Imports System.Collections.Generic
Imports System.Linq

' 1.40.0: detailid joonisel. Üks detail on väline kinnine kontuur koos kõigega, mis selle sees on (avad, väljalõiked, paindejooned).
' Joonestus kasutab seda kolmes kohas: paindejoon lõpeb kontuuri servas, Painutusse läheb korraga üks detail ja imporditud joonisest
' jäetakse alles üks vaade.
Namespace Drafting

    Public NotInheritable Class DraftPart
        ''' <summary>Väline kontuur läbimise järjekorras.</summary>
        Public Property Outer As List(Of DraftCurve)
        ''' <summary>Detaili elementide järjekorranumbrid lähteloendis (väline kontuur, avad ja sees olevad lahtised jooned).</summary>
        Public ReadOnly Property Members As New List(Of Integer)
        Public Property Area As Double

        Public Function Holds(p As DPoint, Optional tolerance As Double = DraftContours.Touch) As Boolean
            Return DraftContours.Contains(Outer, p) OrElse Outer.Any(Function(side) side.Distance(p) <= tolerance)
        End Function
    End Class

    Public Module DraftParts

        ''' <summary>Detailid suuruse järjekorras. Elemendid, mis ei ole ühegi detaili sees, on loendis loose.</summary>
        Public Function Find(curves As IList(Of DraftCurve), Optional loose As List(Of Integer) = Nothing, Optional tolerance As Double = DraftContours.Touch) As List(Of DraftPart)
            Dim result As New List(Of DraftPart)
            Dim rest As New List(Of List(Of Integer))
            Dim loops As New List(Of (Ring As List(Of DraftCurve), Area As Double, Group As List(Of Integer)))
            For Each group In DraftContours.Groups(curves, tolerance)
                Dim ring = DraftContours.Ordered(group.Select(Function(index) curves(index)).ToList(), tolerance)
                If ring Is Nothing Then rest.Add(group) Else loops.Add((ring, Math.Abs(DraftContours.SignedArea(ring)), group))
            Next
            For Each item In loops.OrderByDescending(Function(one) one.Area)
                Dim probe = item.Ring(0).At(0.5)
                Dim home = result.FirstOrDefault(Function(part) part.Holds(probe, tolerance))
                If home Is Nothing Then
                    home = New DraftPart With {.Outer = item.Ring, .Area = item.Area}
                    result.Add(home)
                End If
                home.Members.AddRange(item.Group)
            Next
            For Each group In rest
                For Each index In group
                    Dim probe = curves(index).At(0.5)
                    Dim home = result.FirstOrDefault(Function(part) part.Holds(probe, tolerance))
                    If home IsNot Nothing Then
                        home.Members.Add(index)
                    ElseIf loose IsNot Nothing Then
                        loose.Add(index)
                    End If
                Next
            Next
            Return result
        End Function

        ''' <summary>Sirge osa, mis jääb kontuuri sisse ja on punktile near kõige lähemal. Nothing, kui sirge detaili ei läbi.</summary>
        Public Function Across(outer As IEnumerable(Of DraftCurve), line As DraftCurve, near As DPoint) As DraftCurve
            Dim u = line.Heading(0)
            Dim sides = outer.ToList()
            Dim reach = 1 + sides.Max(Function(side) Math.Max(side.A.DistanceTo(line.A), side.B.DistanceTo(line.A)) + If(side.IsArc, 2 * side.Radius, 0))
            Dim whole = DraftCurve.Line(line.A - reach * u, line.A + reach * u)
            Dim places As New List(Of Double)
            For Each side In sides
                For Each spot In DraftGeometry.Crossings(whole, side)
                    places.Add((spot - line.A).Dot(u))
                Next
            Next
            places.Sort()
            Dim spans As New List(Of (From As Double, Upto As Double))
            For index = 1 To places.Count - 1
                If places(index) - places(index - 1) < 0.0001 Then Continue For
                If Not DraftContours.Contains(sides, line.A + (places(index) + places(index - 1)) / 2 * u) Then Continue For
                If spans.Count > 0 AndAlso Math.Abs(spans(spans.Count - 1).Upto - places(index - 1)) < 0.0002 Then
                    spans(spans.Count - 1) = (spans(spans.Count - 1).From, places(index))
                Else
                    spans.Add((places(index - 1), places(index)))
                End If
            Next
            If spans.Count = 0 Then Return Nothing
            Dim at = (near - line.A).Dot(u)
            Dim best = spans.OrderBy(Function(span) If(at < span.From, span.From - at, If(at > span.Upto, at - span.Upto, 0.0))).First()
            Return DraftCurve.Line(line.A + best.From * u, line.A + best.Upto * u)
        End Function
    End Module
End Namespace
