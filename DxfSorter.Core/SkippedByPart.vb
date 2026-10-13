Imports System.Globalization

Public Partial Class Drawing
    ' Välja jäetud objektid (külmutatud/väljalülitatud/Defpoints kiht, duplikaat) koos põhjusega. Üldkokkuvõte (ReportSkipped) kirjeldab kogu
    ' joonist; pärast detailide sidumist ütleb ReportSkippedByPart, millise detaili kontuuris need olid, et operaator teaks, mida CAD-is vaadata.
    Private ReadOnly skippedEntities As New List(Of (Item As Entity, Reason As String))
    Private Const MaxPartLines As Integer = 10

    Private Sub NoteSkipped(e As Entity, reason As String)
        skippedEntities.Add((e, reason))
    End Sub

    ' Objekti asukoht detailidega sidumiseks: joone, kaare, ringi ja polüjoone piirkasti keskpunkt, muu objekti esimene punkt. NaN, kui asukohta pole.
    Private Shared Function SkippedAnchor(e As Entity) As Point
        Try
            Dim box As Box
            If {"LINE", "ARC", "CIRCLE", "LWPOLYLINE"}.Contains(e.Kind) Then
                box = e.Bounds()
                If box.MinX <= box.MaxX Then Return New Point((box.MinX + box.MaxX) / 2, (box.MinY + box.MaxY) / 2)
            Else
                Dim points = e.PointList()
                If points.Count > 0 Then Return points(0)
            End If
        Catch ex As FormatException
        End Try
        Return New Point(Double.NaN, Double.NaN)
    End Function

    ' Üks hoiatus detaili kohta (kuni MaxPartLines detaili, seejärel kokkuvõtte rida): "Detail X: 3 objekti jäeti välja (põhjused)".
    ' Objekt kuulub väikseima kastiga detailile, mille kontuuri kasti keskpunkt jääb; detailidest väljapoole jäävaid eraldi ei nimetata.
    Private Sub ReportSkippedByPart()
        Dim items = skippedEntities.ToList()
        skippedEntities.Clear()
        If items.Count = 0 Then Return
        Dim anchors = items.Select(Function(x) SkippedAnchor(x.Item)).ToList()
        Dim grid As New PointGrid(anchors)
        Dim owner = Enumerable.Repeat(-1, items.Count).ToArray()
        For k = 0 To Parts.Count - 1
            Dim box = Parts(k).Bounds
            If box Is Nothing Then Continue For
            For Each i In grid.Near(box)
                If Not box.Contains(anchors(i)) Then Continue For
                If owner(i) < 0 OrElse box.Area < Parts(owner(i)).Bounds.Area Then owner(i) = k
            Next
        Next
        Dim byPart = Enumerable.Range(0, items.Count).Where(Function(i) owner(i) >= 0).GroupBy(Function(i) owner(i)).OrderBy(Function(g) g.Key).ToList()
        For Each group In byPart.Take(MaxPartLines)
            Dim reasons As New List(Of String)
            For Each reason In group.GroupBy(Function(i) items(i).Reason).Where(Function(g) g.Key <> "duplikaat")
                reasons.Add(reason.Key & ", " & reason.Count().ToString(CultureInfo.InvariantCulture) & " tk")
            Next
            Dim duplicates = group.Count(Function(i) items(i).Reason = "duplikaat")
            If duplicates > 0 Then reasons.Add(duplicates.ToString(CultureInfo.InvariantCulture) & If(duplicates = 1, " duplikaat", " duplikaati"))
            Dim total = group.Count()
            Warnings.Add("Detail " & Parts(group.Key).Name & ": " & total.ToString(CultureInfo.InvariantCulture) & If(total = 1, " objekt", " objekti") & " jäeti välja (" & String.Join("; ", reasons) & "). Kontrolli seda detaili CAD-is.")
        Next
        If byPart.Count > MaxPartLines Then Warnings.Add("Veel " & (byPart.Count - MaxPartLines).ToString(CultureInfo.InvariantCulture) & " detaili, mille kontuuris jäeti objekte välja.")
    End Sub
End Class
