Imports System.Globalization

Namespace StepImport

    ''' <summary>Ava, mis on paindejoonele liiga lähedal või lõikub sellega.</summary>
    Public Class FlatHoleIssue
        ''' <summary>Indeks <see cref="FlatPattern.Holes"/>-is.</summary>
        Public Property HoleIndex As Integer
        ''' <summary>Painde number kasutajale (1, 2, …) samas järjekorras mis "Paine N" teadetes.</summary>
        Public Property BendNumber As Integer
        ''' <summary>Ava serva lühim kaugus paindejoonest, mm; 0 = ava lõikub paindejoonega.</summary>
        Public Property Distance As Double
        Public Property Limit As Double
        Public Property Message As String = ""
    End Class

    ''' <summary>
    ''' Kas lõikefaili avad jäävad pärast painutamist kujule: ava, mille serv on paindejoonele lähemal kui
    ''' max(V/2, 2 × paksus + siseraadius), läheb matriitsi õlale või painderaadiusesse ja venib.
    ''' Kontrollitakse ainult avasid, mis paindejoone pikkuses selle kõrval asuvad; valtsitud osi ei kontrollita.
    ''' </summary>
    Public Module FlatHoleCheck
        Private Const Slack As Double = 0.01

        Public Function MinimumDistance(thickness As Double, innerRadius As Double, dieOpening As Double) As Double
            Return Math.Max(If(dieOpening > 0, dieOpening / 2, 0), 2 * thickness + Math.Max(0, innerRadius))
        End Function

        Public Function Check(pattern As FlatPattern, thickness As Double, dieOpening As Double) As List(Of FlatHoleIssue)
            Dim found As New List(Of FlatHoleIssue)
            If pattern Is Nothing OrElse pattern.Holes.Count = 0 OrElse Not (thickness > 0) Then Return found
            Dim numbers = pattern.BendLines.Select(Function(b) b.BendIndex).Distinct().OrderBy(Function(i) i).ToList()
            Dim bends = pattern.BendLines.Where(Function(b) Not b.IsRolled AndAlso b.Length > Slack).ToList()
            For holeIndex = 0 To pattern.Holes.Count - 1
                Dim points = pattern.Holes(holeIndex).ToPoints(0.01)
                If points.Count < 2 Then Continue For
                Dim worst As FlatHoleIssue = Nothing
                For Each bend In bends
                    Dim limit = MinimumDistance(thickness, bend.Radius, dieOpening)
                    Dim gap = HoleGap(points, bend)
                    If Double.IsNaN(gap) OrElse gap >= limit - Slack Then Continue For
                    If worst Is Nothing OrElse gap / limit < worst.Distance / worst.Limit Then
                        worst = New FlatHoleIssue With {.HoleIndex = holeIndex, .BendNumber = numbers.IndexOf(bend.BendIndex) + 1, .Distance = gap, .Limit = limit}
                    End If
                Next
                If worst Is Nothing Then Continue For
                Dim f = Function(value As Double) value.ToString("0.#", CultureInfo.CurrentCulture)
                worst.Message = If(worst.Distance <= Slack,
                    "Ava " & (holeIndex + 1).ToString(CultureInfo.InvariantCulture) & " lõikub painde " & worst.BendNumber.ToString(CultureInfo.InvariantCulture) & " joonega: ava venib painutamisel. Kui see on tahtlik vabastus, võib hoiatuse jätta tähelepanuta.",
                    "Ava " & (holeIndex + 1).ToString(CultureInfo.InvariantCulture) & " serv on paindejoonest " & worst.BendNumber.ToString(CultureInfo.InvariantCulture) & " " & f(worst.Distance) &
                    " mm kaugusel (vähemalt " & f(worst.Limit) & " mm: pool matriitsi avast või 2 × paksus + siseraadius). Ava võib painutamisel venida.")
                found.Add(worst)
            Next
            Return found
        End Function

        ' Ava lühim kaugus paindejoonest; NaN, kui ava ei asu paindejoone pikkuses (on selle otsast väljas).
        Private Function HoleGap(points As List(Of FlatVertex), bend As FlatBendLine) As Double
            Dim length = bend.Length
            Dim ux = (bend.X2 - bend.X1) / length, uy = (bend.Y2 - bend.Y1) / length
            Dim along = points.Select(Function(p) (p.X - bend.X1) * ux + (p.Y - bend.Y1) * uy).ToList()
            If along.Max() < -Slack OrElse along.Min() > length + Slack Then Return Double.NaN
            Dim best = Double.MaxValue
            For i = 0 To points.Count - 1
                Dim a = points(i), b = points((i + 1) Mod points.Count)
                best = Math.Min(best, SegmentGap(a.X, a.Y, b.X, b.Y, bend.X1, bend.Y1, bend.X2, bend.Y2))
                If best <= 0 Then Return 0
            Next
            Return best
        End Function

        Private Function SegmentGap(ax As Double, ay As Double, bx As Double, by As Double, cx As Double, cy As Double, dx As Double, dy As Double) As Double
            If Crosses(ax, ay, bx, by, cx, cy, dx, dy) Then Return 0
            Return Math.Min(Math.Min(PointGap(ax, ay, cx, cy, dx, dy), PointGap(bx, by, cx, cy, dx, dy)),
                            Math.Min(PointGap(cx, cy, ax, ay, bx, by), PointGap(dx, dy, ax, ay, bx, by)))
        End Function

        Private Function PointGap(px As Double, py As Double, ax As Double, ay As Double, bx As Double, by As Double) As Double
            Dim vx = bx - ax, vy = by - ay
            Dim lengthSquared = vx * vx + vy * vy
            Dim t = If(lengthSquared > 0, Math.Clamp(((px - ax) * vx + (py - ay) * vy) / lengthSquared, 0, 1), 0)
            Return Math.Sqrt((px - ax - t * vx) ^ 2 + (py - ay - t * vy) ^ 2)
        End Function

        Private Function Crosses(ax As Double, ay As Double, bx As Double, by As Double, cx As Double, cy As Double, dx As Double, dy As Double) As Boolean
            Dim d1 = Side(cx, cy, dx, dy, ax, ay), d2 = Side(cx, cy, dx, dy, bx, by)
            Dim d3 = Side(ax, ay, bx, by, cx, cy), d4 = Side(ax, ay, bx, by, dx, dy)
            Return ((d1 > 0 AndAlso d2 < 0) OrElse (d1 < 0 AndAlso d2 > 0)) AndAlso ((d3 > 0 AndAlso d4 < 0) OrElse (d3 < 0 AndAlso d4 > 0))
        End Function

        Private Function Side(ax As Double, ay As Double, bx As Double, by As Double, px As Double, py As Double) As Double
            Return (bx - ax) * (py - ay) - (by - ay) * (px - ax)
        End Function
    End Module
End Namespace
