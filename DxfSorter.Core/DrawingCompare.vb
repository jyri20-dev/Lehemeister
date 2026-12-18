Imports System.Globalization
Imports DxfSorter.Laser

' Kahe joonise võrdlus (1.13.12, ABVieweri 2. etapp): jooned, kaared ja ringid, mis on mõlemas joonises samas kohas (tolerants 0,01),
' ainult esimeses või ainult teises. Kui joonised on teineteise suhtes nihkes (teine nullpunkt), proovitakse ümbriste vasak alumine
' nurk kokku viia ja kasutatakse seda, kui nii kattub rohkem. Sama joon eri tükeldusega (üks sirge vs kaks järjestikust) loetakse
' erinevuseks. Tekstid võrreldakse sisu ja koha järgi.
Public Class SceneDifference
    Public ReadOnly Property Common As New List(Of LaserCurve)
    Public ReadOnly Property OnlyFirst As New List(Of LaserCurve)
    ' Teise joonise kõverad esimese joonise koordinaatides (nihe juba rakendatud).
    Public ReadOnly Property OnlySecond As New List(Of LaserCurve)
    Public ReadOnly Property TextsOnlyFirst As New List(Of SceneText)
    Public ReadOnly Property TextsOnlySecond As New List(Of SceneText)
    Public Property ShiftX As Double
    Public Property ShiftY As Double

    Public ReadOnly Property Same As Boolean
        Get
            Return OnlyFirst.Count = 0 AndAlso OnlySecond.Count = 0 AndAlso TextsOnlyFirst.Count = 0 AndAlso TextsOnlySecond.Count = 0
        End Get
    End Property

    Public Function Describe(Optional units As String = "mm") As String
        Dim text = If(Same, "Joonised on samad", "Joonised erinevad") & $" · ühiseid jooni {Common.Count}"
        text &= $" · ainult selles joonises {OnlyFirst.Count} ({DrawingScene.Number(OnlyFirst.Sum(Function(c) c.Length()))} {units}, punane)"
        text &= $" · ainult teises {OnlySecond.Count} ({DrawingScene.Number(OnlySecond.Sum(Function(c) c.Length()))} {units}, roheline)"
        If TextsOnlyFirst.Count + TextsOnlySecond.Count > 0 Then text &= $" · erinevaid tekste {TextsOnlyFirst.Count} / {TextsOnlySecond.Count}"
        If Math.Abs(ShiftX) > 0.000001 OrElse Math.Abs(ShiftY) > 0.000001 Then text &= $" · teine joonis nihutati ({DrawingScene.Number(ShiftX)}; {DrawingScene.Number(ShiftY)})"
        Return text
    End Function
End Class

Public NotInheritable Class DrawingCompare
    Private Shared Function Close(a As Double, b As Double, tolerance As Double) As Boolean
        Return Math.Abs(a - b) <= tolerance
    End Function

    Private Shared Function SameCurve(a As LaserCurve, b As LaserCurve, tolerance As Double) As Boolean
        If a.Kind <> b.Kind Then Return False
        Dim forward = Close(a.X1, b.X1, tolerance) AndAlso Close(a.Y1, b.Y1, tolerance) AndAlso Close(a.X2, b.X2, tolerance) AndAlso Close(a.Y2, b.Y2, tolerance)
        Dim backward = Close(a.X1, b.X2, tolerance) AndAlso Close(a.Y1, b.Y2, tolerance) AndAlso Close(a.X2, b.X1, tolerance) AndAlso Close(a.Y2, b.Y1, tolerance)
        Select Case a.Kind
            Case LaserCurveKind.Line
                Return forward OrElse backward
            Case LaserCurveKind.Circle
                Return Close(a.CX, b.CX, tolerance) AndAlso Close(a.CY, b.CY, tolerance) AndAlso Close(a.Radius, b.Radius, tolerance)
            Case Else
                If Not (Close(a.CX, b.CX, tolerance) AndAlso Close(a.CY, b.CY, tolerance) AndAlso Close(a.Radius, b.Radius, tolerance)) Then Return False
                Return (forward AndAlso a.Ccw = b.Ccw) OrElse (backward AndAlso a.Ccw <> b.Ccw)
        End Select
    End Function

    Private Shared Function Anchor(curve As LaserCurve) As (X As Double, Y As Double)
        If curve.Kind = LaserCurveKind.Circle Then Return (curve.CX, curve.CY)
        Return curve.PointAt(0.5)
    End Function

    Private Shared Function Shifted(curve As LaserCurve, dx As Double, dy As Double) As LaserCurve
        If dx = 0 AndAlso dy = 0 Then Return curve
        Return curve.Scaled(1, -dx, -dy)
    End Function

    Private Shared Sub Match(first As List(Of LaserCurve), second As List(Of LaserCurve), tolerance As Double, result As SceneDifference)
        Dim cell = Math.Max(1.0, tolerance * 10)
        Dim grid As New Dictionary(Of (Long, Long), List(Of Integer))
        Dim used(first.Count - 1) As Boolean
        For i = 0 To first.Count - 1
            Dim p = Anchor(first(i))
            Dim key = (CLng(Math.Floor(p.X / cell)), CLng(Math.Floor(p.Y / cell)))
            Dim bucket As List(Of Integer) = Nothing
            If Not grid.TryGetValue(key, bucket) Then
                bucket = New List(Of Integer)
                grid(key) = bucket
            End If
            bucket.Add(i)
        Next
        For Each curve In second
            Dim p = Anchor(curve)
            Dim gx = CLng(Math.Floor(p.X / cell)), gy = CLng(Math.Floor(p.Y / cell))
            Dim found = -1
            For ix = gx - 1 To gx + 1
                For iy = gy - 1 To gy + 1
                    Dim bucket As List(Of Integer) = Nothing
                    If found >= 0 OrElse Not grid.TryGetValue((ix, iy), bucket) Then Continue For
                    For Each index In bucket
                        If Not used(index) AndAlso SameCurve(first(index), curve, tolerance) Then
                            found = index
                            Exit For
                        End If
                    Next
                Next
            Next
            If found >= 0 Then
                used(found) = True
                result.Common.Add(first(found))
            Else
                result.OnlySecond.Add(curve)
            End If
        Next
        For i = 0 To first.Count - 1
            If Not used(i) Then result.OnlyFirst.Add(first(i))
        Next
    End Sub

    Private Shared Function Corner(curves As List(Of LaserCurve)) As (X As Double, Y As Double)
        Dim boxes = curves.Select(Function(c) c.Bounds()).ToList()
        Return (boxes.Min(Function(b) b.MinX), boxes.Min(Function(b) b.MinY))
    End Function

    ''' <summary>Võrdleb kahe joonise nähtavaid jooni ja tekste. Teise joonise erinevused on tulemuses esimese koordinaatides.</summary>
    Public Shared Function Compare(first As DrawingScene, second As DrawingScene, Optional hidden As ICollection(Of String) = Nothing, Optional tolerance As Double = 0.01) As SceneDifference
        If first Is Nothing Then Throw New ArgumentNullException(NameOf(first))
        If second Is Nothing Then Throw New ArgumentNullException(NameOf(second))
        Dim a = first.Visible(hidden).SelectMany(Function(e) e.Curves).ToList()
        Dim b = second.Visible(hidden).SelectMany(Function(e) e.Curves).ToList()
        Dim result As New SceneDifference
        Match(a, b, tolerance, result)
        If a.Count > 0 AndAlso b.Count > 0 AndAlso result.Common.Count < Math.Min(a.Count, b.Count) Then
            Dim ca = Corner(a), cb = Corner(b)
            Dim dx = ca.X - cb.X, dy = ca.Y - cb.Y
            If Math.Abs(dx) > tolerance OrElse Math.Abs(dy) > tolerance Then
                Dim moved As New SceneDifference With {.ShiftX = dx, .ShiftY = dy}
                Match(a, b.Select(Function(c) Shifted(c, dx, dy)).ToList(), tolerance, moved)
                If moved.Common.Count > result.Common.Count Then result = moved
            End If
        End If
        ' Tekstid: sama sisu samas kohas (pool millimeetrit; nihe arvestatud).
        Dim textTolerance = Math.Max(0.5, tolerance)
        Dim others = second.VisibleTexts(hidden).ToList()
        Dim taken(Math.Max(others.Count - 1, 0)) As Boolean
        For Each item In first.VisibleTexts(hidden)
            Dim found = -1
            For i = 0 To others.Count - 1
                If Not taken(i) AndAlso others(i).Value = item.Value AndAlso Close(others(i).X + result.ShiftX, item.X, textTolerance) AndAlso Close(others(i).Y + result.ShiftY, item.Y, textTolerance) Then
                    found = i
                    Exit For
                End If
            Next
            If found >= 0 Then taken(found) = True Else result.TextsOnlyFirst.Add(item)
        Next
        For i = 0 To others.Count - 1
            If Not taken(i) Then result.TextsOnlySecond.Add(New SceneText With {.Kind = others(i).Kind, .Layer = others(i).Layer, .Height = others(i).Height, .Angle = others(i).Angle,
                .Value = others(i).Value, .X = others(i).X + result.ShiftX, .Y = others(i).Y + result.ShiftY})
        Next
        Return result
    End Function
End Class
