' 1.37.0: kontuurid – mis elemendid on otstest koos, kas kontuur on kinni, kus on lahtised otsad, pindala ja samakaugus.
Namespace Drafting

    ''' <summary>Joonise punkt, kus elementide otsad kokku saavad. Count 1 = lahtine ots, 2 = kinni, rohkem = kahtlane koht.</summary>
    Public Structure DraftJoint
        Public Place As DPoint
        Public Count As Integer
    End Structure

    Public Module DraftContours
        ''' <summary>Sellest lähemal olevad otsad on koos (mm).</summary>
        Public Const Touch As Double = 0.005

        Private NotInheritable Class JointMap
            Private ReadOnly cells As New Dictionary(Of (Long, Long), List(Of Integer))
            Public ReadOnly Places As New List(Of DPoint)
            Public ReadOnly Users As New List(Of List(Of Integer))
            Private ReadOnly size As Double

            Public Sub New(tolerance As Double)
                size = Math.Max(tolerance, 0.000001)
            End Sub

            Public Function Join(p As DPoint, user As Integer) As Integer
                Dim cx = CLng(Math.Floor(p.X / size)), cy = CLng(Math.Floor(p.Y / size))
                For dx = -1L To 1L
                    For dy = -1L To 1L
                        Dim list As List(Of Integer) = Nothing
                        If Not cells.TryGetValue((cx + dx, cy + dy), list) Then Continue For
                        For Each index In list
                            If Places(index).DistanceTo(p) <= size Then
                                Users(index).Add(user)
                                Return index
                            End If
                        Next
                    Next
                Next
                Places.Add(p)
                Users.Add(New List(Of Integer) From {user})
                Dim mine As List(Of Integer) = Nothing
                If Not cells.TryGetValue((cx, cy), mine) Then
                    mine = New List(Of Integer)
                    cells((cx, cy)) = mine
                End If
                mine.Add(Places.Count - 1)
                Return Places.Count - 1
            End Function
        End Class

        Private Function Map(curves As IList(Of DraftCurve), tolerance As Double, ends As (Integer, Integer)()) As JointMap
            Dim joints As New JointMap(tolerance)
            For index = 0 To curves.Count - 1
                Dim item = curves(index)
                If item.IsCircle AndAlso item.A.DistanceTo(item.B) < tolerance AndAlso item.Endless = False Then
                    ends(index) = (-1, -1)
                    Continue For
                End If
                ends(index) = (joints.Join(item.A, index), joints.Join(item.B, index))
            Next
            Return joints
        End Function

        ''' <summary>Kõik otspunktid ja mitu elementi seal kokku saab (täisringil otsi ei ole).</summary>
        Public Function Joints(curves As IList(Of DraftCurve), Optional tolerance As Double = Touch) As List(Of DraftJoint)
            Dim ends(Math.Max(0, curves.Count - 1)) As (Integer, Integer)
            Dim found = Map(curves, tolerance, ends)
            Dim result As New List(Of DraftJoint)
            For index = 0 To found.Places.Count - 1
                result.Add(New DraftJoint With {.Place = found.Places(index), .Count = found.Users(index).Count})
            Next
            Return result
        End Function

        ''' <summary>Elemendid jagatud otstest koos olevateks kontuurideks (numbrid nimekirjas curves).</summary>
        Public Function Groups(curves As IList(Of DraftCurve), Optional tolerance As Double = Touch) As List(Of List(Of Integer))
            Dim result As New List(Of List(Of Integer))
            If curves.Count = 0 Then Return result
            Dim ends(curves.Count - 1) As (Integer, Integer)
            Dim found = Map(curves, tolerance, ends)
            Dim seen(curves.Count - 1) As Boolean
            For start = 0 To curves.Count - 1
                If seen(start) Then Continue For
                Dim group As New List(Of Integer)
                Dim queue As New Queue(Of Integer)
                queue.Enqueue(start)
                seen(start) = True
                While queue.Count > 0
                    Dim index = queue.Dequeue()
                    group.Add(index)
                    For Each joint In {ends(index).Item1, ends(index).Item2}
                        If joint < 0 Then Continue For
                        For Each other In found.Users(joint)
                            If seen(other) Then Continue For
                            seen(other) = True
                            queue.Enqueue(other)
                        Next
                    Next
                End While
                result.Add(group)
            Next
            Return result
        End Function

        ''' <summary>Kontuur, kuhu element index kuulub.</summary>
        Public Function GroupOf(curves As IList(Of DraftCurve), index As Integer, Optional tolerance As Double = Touch) As List(Of Integer)
            Return Groups(curves, tolerance).First(Function(group) group.Contains(index))
        End Function

        ''' <summary>
        ''' Kinnise kontuuri elemendid läbimise järjekorras, iga element algab eelmise lõpust. Nothing, kui kontuur ei ole kinni või hargneb.
        ''' </summary>
        Public Function Ordered(curves As IList(Of DraftCurve), Optional tolerance As Double = Touch) As List(Of DraftCurve)
            If curves.Count = 0 Then Return Nothing
            If curves.Count = 1 Then
                Return If(curves(0).IsArc AndAlso curves(0).A.DistanceTo(curves(0).B) <= tolerance, New List(Of DraftCurve) From {curves(0)}, Nothing)
            End If
            If Joints(curves, tolerance).Any(Function(joint) joint.Count <> 2) Then Return Nothing
            Return Chain(curves, tolerance, True)
        End Function

        ''' <summary>Lahtise või kinnise ahela elemendid järjekorras (lahtisel algab ahel lahtisest otsast). Nothing, kui ahel hargneb.</summary>
        Public Function Chain(curves As IList(Of DraftCurve), Optional tolerance As Double = Touch, Optional closed As Boolean = False) As List(Of DraftCurve)
            Dim left = curves.ToList()
            Dim result As New List(Of DraftCurve)
            Dim current As DraftCurve = Nothing
            If Not closed Then
                Dim joints = DraftContours.Joints(curves, tolerance)
                If joints.Any(Function(joint) joint.Count > 2) Then Return Nothing
                Dim open = joints.Where(Function(joint) joint.Count = 1).ToList()
                If open.Count > 0 Then
                    current = left.First(Function(item) item.A.DistanceTo(open(0).Place) <= tolerance OrElse item.B.DistanceTo(open(0).Place) <= tolerance)
                    left.Remove(current)
                    If current.A.DistanceTo(open(0).Place) > tolerance Then current = current.Reversed()
                End If
            End If
            If current Is Nothing Then
                current = left(0)
                left.RemoveAt(0)
            End If
            result.Add(current)
            While left.Count > 0
                Dim tip = current.B
                Dim found = left.FirstOrDefault(Function(item) item.A.DistanceTo(tip) <= tolerance OrElse item.B.DistanceTo(tip) <= tolerance)
                If found Is Nothing Then Return Nothing
                left.Remove(found)
                current = If(found.A.DistanceTo(tip) <= tolerance, found, found.Reversed())
                result.Add(current)
            End While
            Return result
        End Function

        ''' <summary>Pindala märgiga (vastupäeva pluss); elemendid peavad olema järjekorras.</summary>
        Public Function SignedArea(ordered As IEnumerable(Of DraftCurve)) As Double
            Dim sum = 0.0
            For Each item In ordered
                sum += item.A.Cross(item.B) / 2
                If item.IsArc Then sum += item.Radius * item.Radius / 2 * (item.Sweep - Math.Sin(item.Sweep))
            Next
            Return sum
        End Function

        ''' <summary>Kas punkt on kinnise kontuuri sees.</summary>
        Public Function Contains(ordered As IEnumerable(Of DraftCurve), p As DPoint) As Boolean
            Dim inside = False
            For Each item In ordered
                Dim points = item.Outline(Math.PI / 90)
                For index = 0 To points.Length - 2
                    Dim a = points(index), b = points(index + 1)
                    If (a.Y > p.Y) <> (b.Y > p.Y) AndAlso p.X < (b.X - a.X) * (p.Y - a.Y) / (b.Y - a.Y) + a.X Then inside = Not inside
                Next
            Next
            Return inside
        End Function

        ''' <summary>
        ''' Samakauguskontuur: iga element nihutatakse distance võrra (vasakule pluss) ja naabrid viiakse uuesti kokku. Nothing, kui mõni osa kaoks.
        ''' </summary>
        Public Function Offset(ordered As IList(Of DraftCurve), distance As Double, closed As Boolean) As List(Of DraftCurve)
            Dim moved = ordered.Select(Function(item) item.Offset(distance)).ToList()
            If moved.Any(Function(item) item Is Nothing) Then Return Nothing
            If closed AndAlso moved.Count = 1 Then Return moved
            Dim result = moved.ToList()
            Dim joins = If(closed, moved.Count, moved.Count - 1)
            Dim bridges As New Dictionary(Of Integer, DraftCurve)
            For index = 0 To joins - 1
                Dim following = (index + 1) Mod moved.Count
                If result(index).B.DistanceTo(result(following).A) < 0.000001 Then Continue For
                Dim corner = ordered(index).B
                Dim place = DraftGeometry.Closest(DraftGeometry.SupportCrossings(moved(index), moved(following)), corner)
                If place.HasValue AndAlso place.Value.DistanceTo(corner) <= 20 * Math.Abs(distance) Then
                    result(index) = EndAt(result(index), place.Value)
                    result(following) = StartAt(result(following), place.Value)
                    If result(index) Is Nothing OrElse result(following) Is Nothing Then Return Nothing
                Else
                    bridges(index) = DraftCurve.ArcBetween(corner, moved(index).B, moved(following).A, distance < 0)
                End If
            Next
            Dim complete As New List(Of DraftCurve)
            For index = 0 To result.Count - 1
                complete.Add(result(index))
                Dim bridge As DraftCurve = Nothing
                If bridges.TryGetValue(index, bridge) Then complete.Add(bridge)
            Next
            Return complete
        End Function

        Private Function EndAt(item As DraftCurve, p As DPoint) As DraftCurve
            Dim t = NearPlace(item, p, 1)
            Return If(t <= 0.0000001, Nothing, item.Part(0, t))
        End Function

        Private Function StartAt(item As DraftCurve, p As DPoint) As DraftCurve
            Dim t = NearPlace(item, p, 0)
            Return If(t >= 1 - 0.0000001, Nothing, item.Part(t, 1))
        End Function

        ' Kaarel on sama punkt mitmel kohal t (täisringi võrra nihkes): võetakse see, mis on otsale lähim.
        Private Function NearPlace(item As DraftCurve, p As DPoint, expected As Double) As Double
            Dim t = item.Locate(p)
            If Not item.IsArc Then Return t
            Dim full = DraftCurve.TwoPi / Math.Abs(item.Sweep)
            Return If(Math.Abs(t - full - expected) < Math.Abs(t - expected), t - full, t)
        End Function
    End Module
End Namespace
