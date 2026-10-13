Public Partial Class Drawing
    ' Kokkupuutuvad detailid: mitme sildi väikseim rühm on sama ühendatud kontuur (ühine serv või ühine punkt). Selline kontuur ei ole
    ' lihtne silmus, aga "lahtine ots või harunev ühendus" oleks eksitav: viga on selles, et detaile ei saa üksteisest eraldada.
    Private ReadOnly touchingByGroup As New Dictionary(Of Integer, List(Of String))

    ' Tõene, kui rühma väikseim-rühma-sildid on mitu: detail jäetakse eraldi hoiatuse jaoks meelde ja lahtise otsa hoiatust ei anta.
    Private Function NoteTouching(group As Integer, labelCount As Integer, name As String) As Boolean
        If labelCount <= 1 Then Return False
        Dim names As List(Of String) = Nothing
        If Not touchingByGroup.TryGetValue(group, names) Then
            names = New List(Of String)
            touchingByGroup(group) = names
        End If
        names.Add(name)
        Return True
    End Function

    Private Sub ReportTouching()
        For Each entry In touchingByGroup
            Warnings.Add("Detailid " & String.Join(", ", entry.Value) & " asuvad ühes ühendatud kontuuris (kokkupuutuvad detailid või topeltsilt): neid ei saa üksteisest eraldada. Lahuta detailid CAD-is või kustuta liigne silt.")
        Next
        touchingByGroup.Clear()
    End Sub
End Class
