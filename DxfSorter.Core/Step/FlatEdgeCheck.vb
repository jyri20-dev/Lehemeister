Imports System.Globalization
Imports DxfSorter.Bending

Namespace StepImport
    ''' <summary>Paindejoone töövaru väliskontuurini, mõõdetuna joonega risti. Tulemus on operaatori hoiatus.</summary>
    Public Module FlatEdgeCheck
        Public Function ForProfile(result As FlatResult, setup As BendSetup) As List(Of String)
            Dim notes As New List(Of String)
            For i = 0 To Math.Min(result.Angles.Length, result.BendLines.Length) - 1
                If result.Angles(i) <= 0 Then Continue For
                Dim x = result.BendLines(i)
                Dim note = Risk(i + 1, Math.Min(x, result.FlatLength - x), result.Angles(i), setup)
                If note IsNot Nothing Then notes.Add(note)
            Next
            Return notes
        End Function

        Public Function ForPattern(pattern As FlatPattern, setup As BendSetup) As List(Of String)
            Dim notes As New List(Of String)
            If pattern Is Nothing OrElse Not pattern.IsMerged Then Return notes
            Dim loops = pattern.Contours.Select(Function(loopItem) loopItem.ToPoints(0.1)).ToList()
            Return Scan(loops, pattern.BendLines, setup)
        End Function

        Public Function ForBlank(blank As FlatBlank, marks As IEnumerable(Of DrawingBendMark), setup As BendSetup) As List(Of String)
            If blank Is Nothing Then Return New List(Of String)
            Dim outline = FlatBlank.Outline(blank.Contour).Select(Function(point) New FlatVertex(point.X, point.Y)).ToList()
            Dim lines = marks.Select(Function(mark, i) New FlatBendLine With {.X1 = mark.X1, .Y1 = mark.Y1, .X2 = mark.X2,
                .Y2 = mark.Y2, .Angle = mark.Angle, .BendIndex = i})
            Return Scan(New List(Of List(Of FlatVertex)) From {outline}, lines, setup)
        End Function

        Private Function Scan(loops As List(Of List(Of FlatVertex)), lines As IEnumerable(Of FlatBendLine), setup As BendSetup) As List(Of String)
            Dim notes As New List(Of String)
            Dim number = 0
            For Each group In lines.GroupBy(Function(line) line.BendIndex).OrderBy(Function(item) item.Key)
                number += 1
                Dim minGap = Double.PositiveInfinity, angle = 0.0
                For Each bend In group
                    If bend.IsRolled OrElse ClosedHem.IsHem(bend.Angle) OrElse bend.Angle <= 0 OrElse bend.Length < 0.1 Then Continue For
                    angle = bend.Angle
                    Dim nx = -(bend.Y2 - bend.Y1) / bend.Length, ny = (bend.X2 - bend.X1) / bend.Length
                    For sample = 1 To 9
                        Dim x = bend.X1 + (bend.X2 - bend.X1) * sample / 10
                        Dim y = bend.Y1 + (bend.Y2 - bend.Y1) * sample / 10
                        Dim hits = RayDistances(loops, x, y, nx, ny)
                        If hits.Positive < Double.PositiveInfinity AndAlso hits.Negative < Double.PositiveInfinity Then
                            minGap = Math.Min(minGap, Math.Min(hits.Positive, hits.Negative))
                        End If
                    Next
                Next
                Dim note = Risk(number, minGap, angle, setup)
                If note IsNot Nothing Then notes.Add(note)
            Next
            Return notes
        End Function

        Private Function RayDistances(loops As List(Of List(Of FlatVertex)), x As Double, y As Double, nx As Double, ny As Double) As (Positive As Double, Negative As Double)
            Dim right = Double.PositiveInfinity, left = Double.PositiveInfinity
            For Each contour In loops
                For i = 0 To contour.Count - 1
                    Dim a = contour(i), b = contour((i + 1) Mod contour.Count)
                    Dim ax = a.X - x, ay = a.Y - y, bx = b.X - x, by = b.Y - y
                    Dim at = ax * ny - ay * nx, bt = bx * ny - by * nx
                    If (at > 0) = (bt > 0) Then Continue For
                    Dim fraction = at / (at - bt)
                    Dim hit = (ax + (bx - ax) * fraction) * nx + (ay + (by - ay) * fraction) * ny
                    If hit > 0.01 Then right = Math.Min(right, hit)
                    If hit < -0.01 Then left = Math.Min(left, -hit)
                Next
            Next
            Return (right, left)
        End Function

        Private Function Risk(number As Integer, gap As Double, angle As Double, setup As BendSetup) As String
            If Not Double.IsFinite(gap) OrElse Not (angle > 0 AndAlso angle < 179) OrElse setup?.Die Is Nothing Then Return Nothing
            Dim support = BendSimulation.MinimumSupportedFlange(setup.Die.OpeningWidth, setup.Die.OpeningRadius, setup.Die.OpeningAngle, angle)
            If Math.Abs(angle - 90) < 0.01 AndAlso setup.Inventory IsNot Nothing Then
                support = Math.Max(support, setup.Inventory.RightAngleEdge(setup.Machine, setup.Die.Name))
            End If
            Dim margin = Math.Max(2, setup.Thickness)
            If gap >= support + margin Then Return Nothing
            Return "Paine " & number.ToString(CultureInfo.InvariantCulture) & " on serva lähedal · servani " & Fmt(gap) &
                   " mm, toe hinnang " & Fmt(support) & " mm. Küsi operaatorilt üle."
        End Function

        Private Function Fmt(value As Double) As String
            Return value.ToString("0.#", CultureInfo.CurrentCulture)
        End Function
    End Module
End Namespace
