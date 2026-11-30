Namespace Bending

    ' Käsitsi joonistatud ristlõige (murdjoon) → ääred Painde kontrolli tabelisse. Punktid on matemaatilises teljestikus (+Y üles).
    ' Pööre vasakule = paine üles (sama mis BendGeometry.BuildProfile), nii et 3D-vaade tuleb joonisega sama kujuga.
    ' Pikkused on visandi omad (ümardatud lengthStep-ini) ja mõeldud tabelis üle kirjutamiseks; nurgad ümardatakse angleStep-ini.
    Public Module BendSketch
        Public Function ToFlanges(points As IList(Of SimPoint), Optional angleStep As Double = 5, Optional lengthStep As Double = 5) As List(Of BendFlange)
            Dim flanges As New List(Of BendFlange)
            If points Is Nothing Then Return flanges
            ' Kattuvad punktid välja.
            Dim clean As New List(Of SimPoint)
            For Each p In points
                If clean.Count = 0 OrElse Math.Sqrt((p.X - clean(clean.Count - 1).X) ^ 2 + (p.Y - clean(clean.Count - 1).Y) ^ 2) > 0.5 Then clean.Add(p)
            Next
            If clean.Count < 2 Then Return flanges
            Dim lengths As New List(Of Double), headings As New List(Of Double)
            For i = 1 To clean.Count - 1
                Dim dx = clean(i).X - clean(i - 1).X, dy = clean(i).Y - clean(i - 1).Y
                Dim heading = Math.Atan2(dy, dx) * 180 / Math.PI
                If headings.Count > 0 Then
                    Dim turn = Normalize(heading - headings(headings.Count - 1))
                    ' Peaaegu sirge jätk loetakse samaks ääreks.
                    If Math.Abs(turn) < Math.Max(angleStep, 1) / 2 Then
                        lengths(lengths.Count - 1) += Math.Sqrt(dx * dx + dy * dy)
                        Continue For
                    End If
                End If
                lengths.Add(Math.Sqrt(dx * dx + dy * dy))
                headings.Add(heading)
            Next
            For i = 0 To lengths.Count - 1
                Dim flange As New BendFlange With {.Length = Snap(lengths(i), lengthStep)}
                If i < lengths.Count - 1 Then
                    Dim turn = Normalize(headings(i + 1) - headings(i))
                    flange.BendAngle = Math.Min(179, Math.Max(1, Snap(Math.Abs(turn), angleStep)))
                    flange.Up = turn > 0
                End If
                flanges.Add(flange)
            Next
            Return flanges
        End Function

        Private Function Normalize(degrees As Double) As Double
            While degrees > 180 : degrees -= 360 : End While
            While degrees <= -180 : degrees += 360 : End While
            Return degrees
        End Function

        Private Function Snap(value As Double, gridStep As Double) As Double
            If Not (gridStep > 0) Then Return value
            Return Math.Max(gridStep, Math.Round(value / gridStep) * gridStep)
        End Function
    End Module
End Namespace
