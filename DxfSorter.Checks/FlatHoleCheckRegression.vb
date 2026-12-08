Imports DxfSorter.StepImport

' Lõikefaili kontroll (1. etapp): ava paindele liiga lähedal. Sünteetiline laotus 120 × 100, paine x = 50 (y 0…100), t 2, r 2, V16 → piir max(8, 6) = 8 mm.
Friend Module FlatHoleCheckRegression
    Public Sub Run()
        If FlatHoleCheck.MinimumDistance(2, 2, 16) <> 8 OrElse FlatHoleCheck.MinimumDistance(3, 4, 16) <> 10 Then Throw New Exception("Ava ja painde vahe piir on vale.")

        Dim pattern = Blank()
        pattern.Holes.Add(Round(60, 30, 3))    ' serv 7 mm paindest → hoiatus
        pattern.Holes.Add(Round(70, 60, 3))    ' serv 17 mm → korras
        pattern.Holes.Add(Round(52, 150, 3))   ' paindejoone otsast väljas → ei kontrollita
        pattern.Holes.Add(Slot(45, 80, 55, 86)) ' lõikub paindejoonega
        pattern.Holes.Add(Round(41, 10, 1))    ' teisel pool, serv 8 mm → täpselt piiril, korras
        Dim found = FlatHoleCheck.Check(pattern, 2, 16)
        If Not found.Select(Function(issue) issue.HoleIndex).SequenceEqual({0, 3}) Then
            Throw New Exception("Paindele liiga lähedal avad: oodati 1 ja 4, leiti " & String.Join(", ", found.Select(Function(issue) issue.HoleIndex + 1)))
        End If
        If Math.Abs(found(0).Distance - 7) > 0.05 OrElse found(0).BendNumber <> 1 OrElse Not found(0).Message.Contains("Ava 1") Then
            Throw New Exception("Ava 1 kaugus või teade on vale: " & found(0).Message)
        End If
        If found(1).Distance <> 0 OrElse Not found(1).Message.Contains("lõikub") Then Throw New Exception("Paindejoont lõikav ava ei saanud õiget teadet: " & found(1).Message)

        ' Valtsitud osa ja avadeta laotus ei anna hoiatust.
        Dim rolled = Blank()
        rolled.BendLines(0).IsRolled = True
        rolled.Holes.Add(Round(52, 30, 1))
        If FlatHoleCheck.Check(rolled, 2, 16).Count <> 0 OrElse FlatHoleCheck.Check(Blank(), 2, 16).Count <> 0 Then
            Throw New Exception("Valtsitud osa või avadeta laotus andis ava hoiatuse.")
        End If
        Console.WriteLine("PASS: lõikefaili kontroll — ava paindele liiga lähedal (V/2 ja 2t + r), paindejoont lõikav ava, paindejoone otsast väljas ava ja valtsitud osa.")
    End Sub

    Private Function Blank() As FlatPattern
        Dim pattern As New FlatPattern With {.Thickness = 2, .MinX = 0, .MinY = 0, .MaxX = 120, .MaxY = 100, .IsMerged = True}
        Dim outline As New FlatLoop
        For Each corner In {(0.0, 0.0), (120.0, 0.0), (120.0, 100.0), (0.0, 100.0)}
            outline.Vertices.Add(New FlatVertex(corner.Item1, corner.Item2))
        Next
        pattern.Contours.Add(outline)
        pattern.BendLines.Add(New FlatBendLine With {.X1 = 50, .Y1 = 0, .X2 = 50, .Y2 = 100, .Angle = 90, .Up = True, .Radius = 2, .BendIndex = 0})
        Return pattern
    End Function

    Private Function Round(x As Double, y As Double, radius As Double) As FlatLoop
        Dim hole As New FlatLoop
        hole.Vertices.Add(New FlatVertex(x - radius, y, 1))
        hole.Vertices.Add(New FlatVertex(x + radius, y, 1))
        Return hole
    End Function

    Private Function Slot(x1 As Double, y1 As Double, x2 As Double, y2 As Double) As FlatLoop
        Dim hole As New FlatLoop
        For Each corner In {(x1, y1), (x2, y1), (x2, y2), (x1, y2)}
            hole.Vertices.Add(New FlatVertex(corner.Item1, corner.Item2))
        Next
        Return hole
    End Function
End Module
